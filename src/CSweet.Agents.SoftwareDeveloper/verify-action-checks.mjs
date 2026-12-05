// Project adapter owns the application entry point and public observation stream.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { create } from './csweet-action-adapter.mjs';

const { checks } = JSON.parse(await readFile(new URL('./action-checks.json', import.meta.url), 'utf8'));
const { actions, effects, contexts } = JSON.parse(await readFile(new URL('./csweet-action-contract.json', import.meta.url), 'utf8'));
const starts = contexts === undefined ? [undefined] : contexts;
assert.ok(Array.isArray(starts) && starts.length >= 1 && starts.length <= 16, 'Expected 1–16 starting contexts');
if (contexts !== undefined) assert.ok(starts.every(x => typeof x === 'string' && x.length > 0 && x.length <= 100)
  && new Set(starts).size === starts.length, 'Starting contexts must have distinct names');
assert.ok(Array.isArray(checks) && checks.length >= 1 && checks.length <= 128, 'Expected 1–128 action checks');
const remaining = new Set(actions);
for (const row of checks) {
  assert.ok(row && actions.includes(row.action), 'Unknown action in action-checks.json');
  assert.ok(Array.isArray(row.expectedNew) && row.expectedNew.every(e => effects.includes(e)), 'Unknown expected effect');
  remaining.delete(row.action);
}
assert.equal(remaining.size, 0, 'Missing declared actions: ' + [...remaining].join(', '));
const adapter = await readFile(new URL('./csweet-action-adapter.mjs', import.meta.url));
const receipt = {adapter: 'csweet-action-adapter.mjs',
  sha256: createHash('sha256').update(adapter).digest('hex'),
  adapterSource: adapter.length <= 1800 ? adapter.toString('utf8') : undefined,
  contexts: []};
for (const context of starts) {
  const instance = context === undefined ? await create() : await create(context);
  const run = {context, initialCount: (await instance.observe()).length, measurements: [], passed: 0};
  for (const [i, row] of checks.entries()) {
    const before = [...await instance.observe()];
    await instance.act(row.action);
    const after = [...await instance.observe()];
    assert.deepEqual(after.slice(0, before.length), before, 'Observation history changed at step ' + (i + 1));
    const observed = after.slice(before.length);
    if (JSON.stringify(observed) !== JSON.stringify(row.expectedNew)) {
      throw new Error('Context ' + (context ?? 'default') + ', step ' + (i + 1) + ' ' + row.action +
        ': expected ' + JSON.stringify(row.expectedNew) + ', observed ' + JSON.stringify(observed));
    }
    const measurement = {action: row.action, observed, total: after.length};
    if (JSON.stringify([...run.measurements, measurement]).length <= Math.floor(1800 / starts.length))
      run.measurements.push(measurement);
    run.passed++;
    run.finalCount = after.length;
  }
  receipt.contexts.push(run);
}
if (JSON.stringify(receipt).length > 5400) delete receipt.adapterSource;
if (JSON.stringify(receipt).length > 5400)
  for (const run of receipt.contexts) run.measurements = [];
console.log('ACTION_CHECKS_PASSED ' + JSON.stringify(receipt));
