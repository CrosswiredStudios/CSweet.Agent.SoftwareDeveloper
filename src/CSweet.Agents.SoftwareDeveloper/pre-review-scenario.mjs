// Runtime-owned probe. Each fault runs against a disposable copy of the built page.
import { mkdtemp, readFile, writeFile, cp, rm } from 'node:fs/promises';
import { spawnSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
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
const [checkpoint, snapshot] = process.argv.slice(2);
if (!/^(?:[a-f0-9]{40}|[a-f0-9]{64})$/.test(checkpoint ?? '') ||
    (snapshot !== undefined && !/^pre-review-[a-f0-9]{32}$/.test(snapshot))) throw Error('Invalid source checkpoint');
const scratch = await mkdtemp(join(tmpdir(), 'csweet-pre-review-'));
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
  function npm(args) {
    const run = spawnSync(process.platform === 'win32' ? 'npm.cmd' : 'npm', args, {
      cwd:scratch,encoding:'utf8',timeout:90000,windowsHide:true,shell:process.platform === 'win32' });
    if (run.status !== 0) throw Error('Pre-review '+args.join(' ')+' failed: '+(run.error?.message || run.stderr || run.stdout || '').slice(-500));
  }
  npm(['ci','--offline','--no-audit','--no-fund']);
  await rm(join(scratch,'dist'),{recursive:true,force:true});
  npm(['run','build']);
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
} finally { await rm(scratch,{recursive:true,force:true}); }
