import { spawn } from 'node:child_process';
import { on, once } from 'node:events';
import { writeSync } from 'node:fs';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

// Snapshot each case on its own loaded page. The caller asserts the returned application state
// and may persist all cases as one candidate artifact. A click or key is delivered through CDP.
export async function measureBrowserInputs(pageUrl, cases, snapshot, prepare = async () => {}) {
  const records = [];
  for (const { name, inputs } of cases) {
    records.push(await withBrowserPage(pageUrl, async send => {
      await prepare(send);
      const before = await snapshot(send);
      for (const input of inputs) {
        if (input.type === 'move' || input.type === 'click') {
          const point = { x: input.x, y: input.y };
          await send('Input.dispatchMouseEvent', { type: 'mouseMoved', ...point });
          if (input.type === 'click') {
            await send('Input.dispatchMouseEvent', { type: 'mousePressed', ...point, button: 'left', clickCount: 1 });
            await send('Input.dispatchMouseEvent', { type: 'mouseReleased', ...point, button: 'left', clickCount: 1 });
          }
        } else if (input.type === 'key') {
          const key = { key: input.key, code: input.code ?? input.key };
          await send('Input.dispatchKeyEvent', { type: 'keyDown', ...key });
          await send('Input.dispatchKeyEvent', { type: 'keyUp', ...key });
        } else throw new Error('Unknown browser input: ' + input.type);
      }
      return { name, before, after: await snapshot(send) };
    }));
  }
  return records;
}

// Return the JSON that this page actually emitted, using one browser and one wall-clock deadline.
export async function readBrowserRecord(pageUrl, elementId, timeoutMs = 45000) {
  return withBrowserPage(pageUrl, async (send, signal) => {
    for (;;) {
      const evaluation = await send('Runtime.evaluate', {
        expression: 'document.getElementById(' + JSON.stringify(elementId) + ')?.textContent',
        returnByValue: true
      });
      if (evaluation.exceptionDetails) throw new Error('Chromium could not read the record element.');
      const value = evaluation.result.value;
      if (typeof value === 'string' && value.trim()) return JSON.parse(value);
      await delay(100, undefined, { signal });
    }
  }, timeoutMs, 'waiting for a JSON record in #' + elementId);
}

// Each case owns its page, focus and event history. The caller supplies the actual assertions.
export async function withBrowserPage(pageUrl, run, timeoutMs = 45000, action = 'running browser assertions', launchArgs = []) {
  const executable = process.env.CHROMIUM_PATH || process.env.CHROME_BIN;
  if (!executable) throw new Error('Set CHROMIUM_PATH to the installed Chromium executable.');
  const profile = await mkdtemp(join(tmpdir(), 'csweet-record-'));
  const controller = new AbortController();
  const { signal } = controller;
  let phase = 'launching Chromium';
  const deadline = setTimeout(() => controller.abort(new Error('Browser record deadline while ' + phase)), timeoutMs);
  const browser = spawn(executable, ['--headless', '--no-first-run', '--remote-debugging-port=0',
    '--disable-dev-shm-usage', '--disable-background-timer-throttling',
    ...(process.platform === 'linux' && process.getuid?.() === 0 ? ['--no-sandbox'] : []),
    ...launchArgs, '--user-data-dir=' + profile, 'about:blank'], { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
  // A callback can terminate Node before finally runs. Only synchronous work is
  // possible at exit. The Linux command supervisor also reaps detached descendants.
  function stopOnExit() {
    if (!browser.pid || browser.exitCode !== null || browser.signalCode !== null) return;
    if (!process.exitCode) process.exitCode = 1;
    try { browser.kill('SIGKILL'); } catch { /* The browser may already have exited. */ }
    try { writeSync(2, 'Browser check exited before cleanup. Throw inside the callback and set process.exitCode after cleanup. Rerun this check.\n'); }
    catch { /* stderr may be closed. */ }
  }
  process.once('exit', stopOnExit);
  const closed = new Promise(resolve => browser.once('close', () => {
    process.off('exit', stopOnExit);
    resolve();
  }));
  browser.once('error', error => controller.abort(error));
  let stderr = '';
  browser.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-2000); });
  browser.once('close', (code, reason) => controller.abort(new Error(
    'Chromium exited (' + (reason || code) + ') while ' + phase + ': ' + stderr.trim())));
  let socket;
  try {
    let endpoint;
    while (!endpoint) {
      signal.throwIfAborted();
      try {
        const [port, path] = (await readFile(join(profile, 'DevToolsActivePort'), 'utf8')).trim().split(/\r?\n/);
        if (Number(port) > 0 && path?.startsWith('/devtools/browser/'))
          endpoint = 'ws://127.0.0.1:' + port + path;
      } catch (error) {
        // Chrome for Windows briefly holds an exclusive handle while publishing the port.
        const sharingViolation = process.platform === 'win32' && ['EBUSY', 'EPERM', 'EACCES'].includes(error.code);
        if (error.code !== 'ENOENT' && !sharingViolation) throw error;
      }
      if (!endpoint) await delay(75, undefined, { signal });
    }
    phase = 'opening the browser debugger WebSocket';
    socket = new WebSocket(endpoint);
    socket.addEventListener('error', () => controller.abort(new Error('Chromium WebSocket failed while ' + phase)), { once: true });
    socket.addEventListener('close', () => controller.abort(new Error('Chromium closed while ' + phase)), { once: true });
    await once(socket, 'open', { signal });

    let sequence = 0;
    async function command(method, params, sessionId) {
      signal.throwIfAborted();
      const id = ++sequence;
      const messages = on(socket, 'message', { signal });
      try {
        socket.send(JSON.stringify({ id, method, params, sessionId }));
        for await (const [event] of messages) {
          const reply = JSON.parse(event.data);
          if (reply.id !== id) continue; // CDP can send target events before the command reply.
          if (reply.error) throw new Error(method + ': ' + reply.error.message);
          return reply.result;
        }
      } finally {
        await messages.return();
      }
    }
    phase = 'creating the scenario tab';
    const { targetId } = await command('Target.createTarget', { url: 'about:blank' });
    phase = 'attaching to the scenario tab';
    const { sessionId } = await command('Target.attachToTarget', { targetId, flatten: true });
    phase = 'navigating the scenario tab';
    await command('Page.enable', {}, sessionId);
    const events = on(socket, 'message', { signal });
    try {
      const navigation = await command('Page.navigate', { url: pageUrl }, sessionId);
      if (navigation.errorText) throw new Error('Chromium navigation failed: ' + navigation.errorText);
      for await (const [event] of events) {
        const message = JSON.parse(event.data);
        if (message.sessionId === sessionId && message.method === 'Page.loadEventFired') break;
      }
    } finally { await events.return(); }
    phase = action;
    signal.throwIfAborted();
    const aborted = once(signal, 'abort').then(() => { throw signal.reason; });
    return await Promise.race([aborted, run((method, params = {}) => command(method, params, sessionId), signal)]);
  } catch (error) {
    throw signal.aborted ? signal.reason : error;
  } finally {
    clearTimeout(deadline);
    // Chromium owns the profile lock. Give it a bounded graceful exit before reaping it.
    if (socket?.readyState === WebSocket.OPEN) {
      try { socket.send(JSON.stringify({ id: -1, method: 'Browser.close' })); } catch { /* exiting */ }
      await Promise.race([closed, delay(750, undefined, { ref: false })]);
    }
    socket?.close();
    if (browser.exitCode === null && browser.signalCode === null) browser.kill('SIGKILL');
    await Promise.race([closed, delay(1500, undefined, { ref: false })]);
    await rm(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
  }
}
