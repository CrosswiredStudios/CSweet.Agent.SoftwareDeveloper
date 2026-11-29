import { spawn } from 'node:child_process';
import { on, once } from 'node:events';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

// Return the JSON that this page actually emitted, using one browser and one wall-clock deadline.
export async function readBrowserRecord(pageUrl, elementId, timeoutMs = 45000) {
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
    '--user-data-dir=' + profile, 'about:blank'], { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
  const closed = new Promise(resolve => browser.once('close', resolve));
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
    const navigation = await command('Page.navigate', { url: pageUrl }, sessionId);
    if (navigation.errorText) throw new Error('Chromium navigation failed: ' + navigation.errorText);

    phase = 'waiting for a JSON record in #' + elementId;
    for (;;) {
      const evaluation = await command('Runtime.evaluate', {
        expression: 'document.getElementById(' + JSON.stringify(elementId) + ')?.textContent',
        returnByValue: true
      }, sessionId);
      if (evaluation.exceptionDetails) throw new Error('Chromium could not read the record element.');
      const value = evaluation.result.value;
      if (typeof value === 'string' && value.trim()) return JSON.parse(value);
      await delay(100, undefined, { signal });
    }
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
