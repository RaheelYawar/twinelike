// Runs Twinelike on every committed case set and compares it with what real Harlowe 3.3.9 showed.
//
// usage: node verify.mjs [--only suite,…] [--show N] [--fuzz] [--stack] [--walks] [--specs] [--all]
//                        [--publish trimmed|aot] [--update] [--no-build]
//                        [--player <program> [-- <its own arguments>]]
//
// Each suite prints how many cases match. A suite that matches or compares
// fewer than tools/cases/expected.json records fails the run, and so does a case
// that doesn't match and isn't in tools/cases/misses.json; --update records the
// new counts and misses instead. Each run's output is kept in .cache/last, so the next
// run also says how many results changed, matching or not. --publish plays them
// on a probe with unused code stripped, or compiled ahead of time as well, as
// game engines ship, and fails if one result differs from the last normal run.
// --player does the same on a program you built, such as a game engine's player,
// which is given its own arguments and then the probe's.
import { spawn, spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { changedBetween, compareSet, describeCase } from './lib/compare.mjs';
import { compareMisses, updateMisses, writeMisses } from './lib/misses.mjs';
import { ratchet } from './lib/ratchet.mjs';
import { CACHE, CASES, FEATURE_COVERAGE, PROBE_DLL, PROBE_PROJECT } from './lib/paths.mjs';

const ownArgs = process.argv.indexOf('--');
const args = process.argv.slice(2, ownArgs < 0 ? undefined : ownArgs);
const flag = name => args.includes(name) || (args.includes('--all') && ['--fuzz', '--stack', '--walks', '--specs'].includes(name));
const valueOf = (name, fallback) => { const i = args.indexOf(name); return i >= 0 ? args[i + 1] : fallback; };
const only = valueOf('--only', null)?.split(',');
const show = Number(valueOf('--show', 3));

const readJson = f => JSON.parse(readFileSync(f, 'utf8').replace(/^﻿/, ''));
const section = title => console.log(`\n=== ${title} ===`);

const published = valueOf('--publish', null);
if (published && !['trimmed', 'aot'].includes(published)) { console.error('--publish takes trimmed or aot'); process.exit(2); }
const player = valueOf('--player', null);
if ((published || player) && args.includes('--update')) { console.error('--update records a normal run, not a published one or a player'); process.exit(2); }
// A build other than the normal one, which has to give the same results.
const other = player ? 'player' : published;
const publishDir = join(CACHE, 'publish', published ?? '');
// Apart from a normal run's, so the three can run at once.
const oursDir = join(CACHE, other ? `ours-${other}` : 'ours');
const [host, ...hostArgs] = player ? [player, ...(ownArgs < 0 ? [] : process.argv.slice(ownArgs + 1))]
  : published ? [join(publishDir, process.platform === 'win32' ? 'Twinelike.Probe.exe' : 'Twinelike.Probe')] : ['dotnet', PROBE_DLL];

function probe(...probeArgs) {
  const r = spawnSync(host, [...hostArgs, ...probeArgs], { encoding: 'utf8', maxBuffer: 1 << 28 });
  if (r.status !== 0 && r.status !== 1) throw new Error(`probe ${probeArgs[0]} failed (${r.status}): ${r.stderr || r.stdout}`);
  return r;
}

/** Runs the probe without waiting for others, and gives how it ended and what it wrote to standard error. */
const start = (probeArgs, timeout, env = {}) => new Promise(done => {
  const child = spawn(host, [...hostArgs, ...probeArgs], { env: { ...process.env, ...env }, stdio: ['ignore', 'ignore', 'pipe'] });
  let errors = '', hung = false;
  const timer = timeout && setTimeout(() => { hung = true; child.kill('SIGKILL'); }, timeout);
  const finish = end => { clearTimeout(timer); done({ end, errors }); };
  child.stderr.setEncoding('utf8').on('data', d => { errors += d; });
  child.on('error', e => finish(e.message));
  child.on('close', (code, signal) => finish(hung ? `still running after ${timeout / 1000} s` : signal ?? `exit ${code}`));
});

/** Runs `task` on every item, eight at a time. An error stops new ones from starting, and is thrown once the rest have finished. */
async function atOnce(items, task) {
  const waiting = [...items], failures = [];
  await Promise.all(Array.from({ length: 8 }, async () => {
    while (waiting.length && !failures.length) await task(waiting.shift()).catch(e => { failures.push(e); });
  }));
  if (failures.length) throw failures[0];
}

if (!player && !args.includes('--no-build')) {
  section('build');
  // A second publish into the same folders keeps the first one's list of assemblies, so start empty.
  if (published) for (const dir of [publishDir, join(CACHE, 'artifacts', published)]) rmSync(dir, { recursive: true, force: true });
  const how = !published ? ['build', PROBE_PROJECT, '-c', 'Release']
    // Its own folder for intermediate files, or the next normal build would start from these.
    : ['publish', PROBE_PROJECT, '-c', 'Release', '--use-current-runtime', '--self-contained', '-o', publishDir, '--artifacts-path', join(CACHE, 'artifacts', published), `-p:PublishProbe=${published}`];
  // The ahead-of-time compiler finds Visual Studio's linker with vswhere, which isn't on PATH by default.
  const env = { ...process.env };
  if (published === 'aot' && process.platform === 'win32') {
    const path = Object.keys(env).find(k => k.toUpperCase() === 'PATH') ?? 'PATH';
    env[path] = `${env[path] ?? ''};${join(env['ProgramFiles(x86)'] ?? 'C:\\Program Files (x86)', 'Microsoft Visual Studio', 'Installer')}`;
  }
  const r = spawnSync('dotnet', [...how, '-v', 'q', '-nologo'], { encoding: 'utf8', env });
  if (r.status !== 0) { console.log(r.stdout, r.stderr); process.exit(2); }
  // A warning here names code that may break once it's stripped.
  const warnings = published ? [...new Set(r.stdout.split(/\r?\n/).filter(l => /warning IL/.test(l)))] : [];
  for (const w of warnings) console.log(w);
  console.log(`probe ${published ? `published ${published}` : 'built'}`);
}

const expectedFile = join(CASES, 'expected.json');
const expected = existsSync(expectedFile) ? readJson(expectedFile) : {};
const missesFile = join(CASES, 'misses.json');
const recordedMisses = existsSync(missesFile) ? readJson(missesFile) : {};
const misses = {};
const counts = {};
let failed = false;

section('case suites vs real Harlowe 3.3.9');
const suites = readJson(join(CASES, 'suites.json')).filter(s => !only || only.includes(s.suite));
const filesOf = (suite, set) => ({ cases: join(CASES, suite.suite, `${set}.cases.json`), ours: join(oursDir, suite.suite, `${set}.json`) });
for (const suite of suites) mkdirSync(join(oursDir, suite.suite), { recursive: true });
await atOnce(suites.flatMap(suite => suite.sets.map(set => ({ suite, set }))), async ({ suite, set }) => {
  const { cases, ours } = filesOf(suite, set);
  rmSync(ours, { force: true });
  const { end, errors } = await start([suite.probe, cases, ours, ...(suite.style ? [suite.style] : [])]);
  if (end !== 'exit 0') throw new Error(`${suite.suite} ${set} failed (${end}): ${errors}`);
});
for (const suite of suites) {
  let compared = 0, matched = 0, skipped = 0, changed = 0;
  const lines = [], newLines = [], added = [];
  let gone = 0, unexplained = 0;
  for (const set of suite.sets) {
    const { cases: casesFile, ours: outFile } = filesOf(suite, set);
    const lastOnly = existsSync(join(CASES, suite.suite, `${set}.real-last.json`));
    const realFile = join(CASES, suite.suite, `${set}.real${lastOnly ? '-last' : ''}.json`);
    const lastDir = join(CACHE, 'last', suite.suite), lastFile = join(lastDir, `${set}.json`);
    mkdirSync(lastDir, { recursive: true });
    const cases = readJson(casesFile), real = readJson(realFile), ours = readJson(outFile);
    const r = compareSet(cases, real, ours, { ...suite, lastOnly });
    compared += r.compared; matched += r.matched; skipped += r.skipped;
    const delta = existsSync(lastFile) ? changedBetween(readJson(lastFile), ours) : null;
    if (delta) changed += delta;
    if (!other) copyFileSync(outFile, lastFile);
    else if (delta === null) throw new Error(`nothing to compare ${suite.suite} ${set} with: run without --publish or --player first`);
    const key = `${suite.suite}/${set}`, news = compareMisses(recordedMisses[key], r.differ);
    misses[key] = updateMisses(recordedMisses[key], r.differ);
    for (const i of news.added) added.push(`${set} #${i}`);
    gone += news.gone.length;
    unexplained += misses[key]['']?.length ?? 0;
    for (const i of r.differ) {
      const to = news.added.includes(i) ? newLines : lines;
      if (to.length >= show) continue;
      to.push(`   ${set} #${i} ${JSON.stringify(describeCase(cases[i])).slice(0, 160)}\n      real ${JSON.stringify(real[i]).slice(0, 200)}\n      ours ${JSON.stringify(ours[i]).slice(0, 200)}`);
    }
  }
  const verdict = ratchet(suite.suite, matched, compared, counts, expected);
  if (verdict.failed || added.length || (other && changed)) failed = true;
  const pct = compared ? ` (${(100 * matched / compared).toFixed(2)}%)` : '';
  console.log(`${suite.suite.padEnd(14)} ${matched} of ${compared} match${pct}${skipped ? `, ${skipped} not comparable` : ''}${changed ? `, ${changed} ${other ? 'DIFFERENT from a normal build' : 'changed since the last run'}` : ''}${verdict.note}`);
  if (added.length) console.log(`   NOT MATCHING, and not in misses.json: ${added.slice(0, 20).join(', ')}${added.length > 20 ? ` and ${added.length - 20} more` : ''}`);
  if (gone) console.log(`   recorded misses that match now: ${gone}`);
  if (unexplained) console.log(`   misses with no reason recorded: ${unexplained}`);
  for (const l of [...newLines, ...lines].slice(0, show)) console.log(l);
}

if (flag('--fuzz')) {
  section('fuzz');
  const extra = [];
  for (const suite of readdirSync(CASES, { withFileTypes: true })) {
    if (!suite.isDirectory()) continue;
    for (const f of readdirSync(join(CASES, suite.name)))
      // The thousands of generated styles would crowd out the rest.
      if ((f.endsWith('.cases.json') && !['snippets', 'nav', 'styles', 'hover', 'link-t8n'].includes(suite.name)) || (suite.name === 'fuzz' && f.endsWith('.json'))) extra.push(join(CASES, suite.name, f));
  }
  mkdirSync(join(CACHE, 'fuzz'), { recursive: true });
  for (const seed of [41, 20261124, 777, 90210]) {
    const report = join(CACHE, 'fuzz', `seed-${seed}.txt`);
    const r = probe('fuzz', FEATURE_COVERAGE, report, '200000', String(seed), ...extra);
    if (r.status !== 0) failed = true;
    console.log(`seed ${seed}: ${readFileSync(report, 'utf8').split('\n').slice(0, r.status === 0 ? 3 : 14).join('\n   ')}`);
  }
  section('the case that used to hang');
  const r = probe('timecase', join(CASES, 'fuzz', 'hang-case.txt'));
  if (r.status !== 0) failed = true;
  console.log(r.stdout.trim());
}

if (flag('--stack')) {
  section('deep recursion on small stacks');
  const stackDir = join(oursDir, 'stack');
  mkdirSync(stackDir, { recursive: true });
  const list = join(stackDir, 'shapes.txt');
  rmSync(list, { force: true });
  probe('stack', list);
  const shapes = readFileSync(list, 'utf8').replace(/^\uFEFF/, '').split(/\r?\n/).filter(Boolean);
  // The limits are set for 512 KB, and the smaller sizes show how much is spare.
  // A trimmed build has unoptimised framework code, and an IL2CPP player bigger
  // frames, where the deepest shape needs between 256 and 288 KB. At 160 KB the
  // runtime mustn't swap a method for an optimised one while it runs, since that
  // keeps both frames, at a moment that differs between runs.
  for (const kb of player ? [512, 320] : published ? [512, 256] : [512, 256, 160]) {
    const bad = [];
    // Each shape has a process of its own, since an overflow ends it.
    await atOnce(shapes, async shape => {
      const file = join(stackDir, `${shape}-${kb}.txt`);
      rmSync(file, { force: true });
      const { end } = await start(['stack', shape, String(kb), file], 30000, kb === 160 ? { DOTNET_TC_OnStackReplacement: '0' } : {});
      const out = existsSync(file) ? readFileSync(file, 'utf8') : '';
      if (end !== 'exit 0' || !out.startsWith('ok')) bad.push(`${shape}: ${end} ${out.slice(0, 80)}`);
    });
    if (bad.length) failed = true;
    console.log(`${kb} KB: ${shapes.length - bad.length} of ${shapes.length} shapes finish with an in-prose error or none${bad.length ? '\n   ' + bad.sort().join('\n   ') : ''}`);
  }
}

if (flag('--walks')) {
  section('story walks vs real Harlowe 3.3.9');
  const { verifyWalks } = await import('./lib/walks.mjs');
  if (!(await verifyWalks(probe, counts, expected, join(oursDir, 'walks')))) failed = true;
}

if (flag('--specs')) {
  section('reference specs');
  const { verifySpecs } = await import('./lib/specs.mjs');
  if (!(await verifySpecs(probe, counts, expected))) failed = true;
}

if (args.includes('--update')) {
  const merged = { ...expected, ...counts };
  writeFileSync(expectedFile, JSON.stringify(merged, null, 2) + '\n');
  const inOrder = {};
  for (const suite of readJson(join(CASES, 'suites.json')))
    for (const set of suite.sets) {
      const key = `${suite.suite}/${set}`;
      inOrder[key] = misses[key] ?? recordedMisses[key] ?? {};
    }
  writeFileSync(missesFile, writeMisses(inOrder));
  console.log(`\nrecorded the counts in ${expectedFile} and the misses in ${missesFile}`);
} else if (failed) {
  console.log('\nFAILED: a suite matches or compares fewer cases than recorded, a case stopped matching, or a fuzz, hang or stack check failed.');
}
process.exit(failed && !args.includes('--update') ? 1 : 0);
