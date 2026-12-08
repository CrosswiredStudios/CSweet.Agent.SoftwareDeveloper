// Runtime-owned probe. Each fault runs against a disposable copy of the built page.
import { mkdtemp, readFile, writeFile, cp, rm, readdir, realpath } from 'node:fs/promises';
import { randomUUID } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { withBrowserPage } from './browser-record.mjs';

function inject(key, fault, wrappedReset, mediaPath) {
  if (fault === 'boot-media') void fetch('/sfx/boot-probe.ogg');
  let wrapped;
  Object.defineProperty(window,key,{configurable:true, get:() => wrapped, set(hook) {
    let reads=0;
    wrapped = new Proxy(Object.assign(Object.create(Object.getPrototypeOf(hook)),hook),{get(_,prop) {
      if (prop === 'getState') return (...args) => {
        const state = hook.getState(...args);
        if (fault === 'lost-events' && Array.isArray(state.events) && state.events.length) {
          window.__csweetPreReviewFaultHits++;
          return Object.freeze({...state,events:Object.freeze([])});
        }
        if (fault === 'unstable-seed' && typeof state.seed === 'number') {
          window.__csweetPreReviewFaultHits++;
          return Object.freeze({...state,seed:state.seed+(++reads)});
        }
        return state;
      };
      if (prop === 'reset' && fault === 'ignored-reset') return () => {
        window.__csweetPreReviewFaultHits++;
        return wrappedReset ? {ok:true,state:hook.getState()} : hook.getState();
      };
      if (prop === 'emit' && fault === 'late-media') return (...args) => {
        window.__csweetPreReviewFaultHits++;
        void fetch(mediaPath);
        return hook.emit(...args);
      };
      const value=Reflect.get(hook,prop);
      return typeof value==='function'?value.bind(hook):value;
    }});
    window.__csweetPreReviewHookInstalled = true;
    window.__csweetPreReviewFaultHits = 0;
  }});
}

const root = process.cwd();
const [checkpoint, ...options] = process.argv.slice(2);
const snapshot = options[0]?.startsWith('pre-review-') ? options.shift() : undefined;
const names = [];
let checkVerifier = options.length === 0;
while (options.length) {
  const option = options.shift();
  if (option === '--verifier') checkVerifier = true;
  else if (option === '--scenario' && /^[a-zA-Z0-9][a-zA-Z0-9_-]{0,79}$/.test(options[0] ?? '')) names.push(options.shift());
  else throw Error('Invalid pre-review option');
}
if (!/^(?:[a-f0-9]{40}|[a-f0-9]{64})$/.test(checkpoint ?? '') ||
    (snapshot !== undefined && !/^pre-review-[a-f0-9]{32}$/.test(snapshot))) throw Error('Invalid source checkpoint');
// Exercise the public CLI from an ordinary path that requires file-URL encoding.
const scratch = await mkdtemp(join(tmpdir(), names.length ? 'csweet scenario ' : 'csweet-pre-review-'));
const mediaPath = '/sfx/impact.wav?via=fixture';
const verifier = 'scripts/verify-scenario-harness.mjs';
const faults = ['clean-wrapper','unstable-seed','lost-events','ignored-reset','late-media','boot-media'];
try {
  // Rebuild in the disposable project using the lockfile and the dependency cache populated during submission.
  if (snapshot) {
    await cp(join(root,'.csweet',snapshot),scratch,{recursive:true});
  } else {
    function git(args) {
      const run = spawnSync('git',args,{cwd:scratch,encoding:'utf8',timeout:60000,windowsHide:true});
      if (run.status !== 0) throw Error('Could not read the acknowledged Git checkpoint: '+(run.stderr || run.error?.message || '').slice(-500));
      return run.stdout.trim();
    }
    git(['init','-q']);
    git(['fetch','-q','--depth=1',root,checkpoint]);
    if (git(['rev-parse','FETCH_HEAD']) !== checkpoint) throw Error('Pre-review Git object differs from the checkpoint');
    git(['checkout','-q','--detach',checkpoint]);
  }
  function runNpm(args, env = process.env) {
    const opts = {cwd:scratch,env,encoding:'utf8',timeout:90000,windowsHide:true};
    if (process.platform === 'win32') {
      const nodeBin = dirname(process.execPath);
      const pathKey = Object.keys(env).find(key => key.toUpperCase() === 'PATH') ?? 'Path';
      opts.env = {...env, PATHEXT:env.PATHEXT || '.COM;.EXE;.BAT;.CMD', [pathKey]:nodeBin + ';' + (env[pathKey] ?? '')};
      return spawnSync(process.execPath, [join(nodeBin,'node_modules/npm/bin/npm-cli.js'), ...args], opts);
    }
    return spawnSync('npm', args, opts);
  }
  function npm(args) {
    const run = runNpm(args);
    if (run.status !== 0) throw Error('Pre-review '+args.join(' ')+' failed: '+(run.error?.message || run.stderr || run.stdout || '').slice(-500));
  }
  const manifest = JSON.parse(await readFile(join(scratch,'package.json'), 'utf8'));
  const files = await readdir(scratch);
  if (checkVerifier || files.includes('package-lock.json') || files.includes('npm-shrinkwrap.json') ||
      Object.keys({...manifest.dependencies, ...manifest.devDependencies}).length) npm(['ci','--offline','--no-audit','--no-fund']);
  if (checkVerifier || manifest.scripts?.build) {
    await rm(join(scratch,'dist'),{recursive:true,force:true});
    npm(['run','build']);
  }
  for (const name of names) await verifyDispatch(name, manifest, runNpm);
  if (checkVerifier) await verifyBrowser(npm);
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
} finally { await rm(scratch,{recursive:true,force:true}); }

async function verifyBrowser(npm) {
  npm(['test']);
  const page = join(scratch, 'dist', 'index.html');
  const html = await readFile(page, 'utf8');
  if (!/<head(?:\s[^>]*)?>/i.test(html)) throw Error('The built page has no head for the verifier probe.');
  const { preview } = await import(pathToFileURL(resolve(scratch,'node_modules/vite/dist/node/index.js')));
  const options = {root:scratch,configFile:false,logLevel:'silent',preview:{host:'127.0.0.1',port:0}};
  const launchArgs = [...(process.platform === 'linux' ? ['--no-sandbox'] : []),'--use-angle=swiftshader','--enable-unsafe-swiftshader'];
  const address = server => 'http://127.0.0.1:'+server.httpServer.address().port;
  const baseline = await preview(options);
  let contract;
  try {
    contract = await withBrowserPage(address(baseline),async send => {
      const result = await send('Runtime.evaluate',{returnByValue:true,expression:`(() => {
        const keys=Object.getOwnPropertyNames(window).filter(key => {
          const value=Object.getOwnPropertyDescriptor(window,key)?.value;
          try { return value && ['getState','emit','reset','setFixture'].every(method => typeof value[method]==='function'); }
          catch { return false; }
        });
        if (keys.length!==1) throw Error('Expected a single public scenario hook');
        const hook=window[keys[0]];
        for (const event of ['wall-bounce',{type:'benchmark'},{kind:'collision'}]) {
          const reset=hook.reset(), count=hook.getState().events.length;
          try { hook.emit(event); } catch { continue; }
          if (hook.getState().events.length>count) return {key:keys[0], event, wrappedReset:reset?.ok===true && 'state' in reset};
        }
        throw Error('Could not exercise the public event queue');
      })()`});
      if (result.exceptionDetails || !result.result.value) throw Error('Could not establish the scenario hook and event contract on the clean page.');
      return result.result.value;
    },45000,'measuring the public scenario hook',launchArgs);
  } finally { await baseline.close(); }
  for (const fault of faults) {
    const args = JSON.stringify([contract.key,fault,contract.wrappedReset,mediaPath]).replaceAll('<','\\u003c');
    const tag = '<script>(' + inject.toString() + ')(...' + args + ')</script>';
    await writeFile(page, html.replace(/<head(?:\s[^>]*)?>/i, head => head + tag));
    let bootRequests = 0;
    const server = await preview({...options,
      plugins:[{name:'observe-pre-review',configurePreviewServer(server) {
        server.middlewares.use((req,res,next) => { if (req.url === '/sfx/boot-probe.ogg') bootRequests++; next(); });
      }}]});
    let reached;
    try {
      reached = await withBrowserPage(address(server), async send => {
        const result=await send('Runtime.evaluate', {returnByValue:true,expression:`(() => {
          if (!window.__csweetPreReviewHookInstalled) throw Error('Missing public scenario hook');
          const hook=window[${JSON.stringify(contract.key)}];
          hook.getState();
          hook.emit(${JSON.stringify(contract.event)});
          hook.getState(); hook.reset();
          return window.__csweetPreReviewFaultHits;
        })()`});
        if (result.exceptionDetails || !Number.isInteger(result.result.value)) throw Error('Could not exercise the public scenario hook.');
        return result.result.value;
      },45000,'checking the injected verifier fixture',launchArgs);
      if (fault === 'boot-media') reached = bootRequests;
    } finally { await server.close(); }
    const run=spawnSync(process.execPath,[verifier],{cwd:scratch,encoding:'utf8',timeout:60000,maxBuffer:1024*1024,windowsHide:true});
    const text = [run.stderr,run.stdout].filter(Boolean).join('\n');
    const expectedUrl = fault === 'late-media' ? mediaPath : fault === 'boot-media' ? '/sfx/boot-probe.ogg' : null;
    const reported = expectedUrl === null || text.includes(expectedUrl);
    const passed = fault === 'clean-wrapper' ? run.status === 0 : reached > 0 && run.status === 1 && reported;
    console.log(fault+' | observed hits='+reached+' | verifier exit='+run.status+(expectedUrl ? ' | reported '+expectedUrl+'='+reported : ''));
    if (!passed) throw Error('Verifier pre-review failed for '+fault);
  }
}

async function verifyDispatch(name, manifest, runNpm) {
  const alias = manifest.scripts?.['verify-' + name] ?? manifest.scripts?.['verify:' + name];
  const entry = alias === undefined ? 'scripts/verify-' + name + '.mjs'
    : /^node\s+(?:\.\/)?([\w./-]+\.(?:[cm]?js))$/.exec(alias)?.[1];
  if (!entry || entry.split('/').includes('..') || entry.startsWith('/')) {
    throw Error('Cannot identify the expected Node runner for scenario ' + name + ' from the package manifest.');
  }
  const root = await realpath(scratch);
  const runner = resolve(root, entry);
  if (await realpath(runner) !== runner) throw Error('Expected a regular scenario runner inside the checkpoint: ' + entry);
  const coverage = await mkdtemp(join(scratch, '.scenario-coverage-'));
  const args = ['run','scenario','--',name];
  const clean = runNpm(args, {...process.env, NODE_V8_COVERAGE:coverage});
  if (clean.status !== 0) throw Error('npm ' + args.join(' ') + ' failed: ' +
    (clean.error?.message || clean.stderr || clean.stdout || '').slice(-1200));
  const runnerUrl = pathToFileURL(runner).href;
  let reached = false;
  for (const file of await readdir(coverage)) {
    if (!/^coverage-.*\.json$/.test(file)) continue;
    const {result} = JSON.parse(await readFile(join(coverage, file), 'utf8'));
    if (result.some(script => script.url === runnerUrl && script.functions.some(fn =>
      fn.ranges.some(range => range.count > 0)))) { reached = true; break; }
  }
  if (!reached) throw Error('npm ' + args.join(' ') + ' exited 0 without executing ' + entry +
    '. Repair scenario selection and exercise it from a directory with spaces.');
  const original = await readFile(runner);
  const marker = 'scenario-failure-' + randomUUID();
  await rm(runner);
  try {
    await writeFile(runner, 'console.error(' + JSON.stringify(marker) + '); process.exitCode = 23;\n', {flag:'wx'});
    const fault = runNpm(args);
    if (fault.error || fault.status === null || fault.status === 0 || !(fault.stdout + fault.stderr).includes(marker))
      throw Error('npm ' + args.join(' ') + ' failed to propagate the selected runner failure (exit ' + fault.status + ').');
    console.log(name + ' | observed hits=1 | runner=' + entry + ' | clean exit=0 | injected exit=23 | dispatcher exit=' + fault.status);
  } finally {
    await rm(runner,{force:true});
    await writeFile(runner, original,{flag:'wx'});
  }
}
