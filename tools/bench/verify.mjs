// Runs Twinelike on every committed case set and compares it with what real Harlowe 3.3.9 showed.
//
// usage: node verify.mjs [--only suite,…] [--show N] [--fuzz] [--stack] [--walks] [--specs] [--all]
//                        [--publish trimmed|aot] [--update] [--no-build]
//
// Each suite prints how many cases match. A suite that matches or compares
// fewer than tools/cases/expected.json records fails the run; --update records
// the new counts instead. Each run's output is kept in .cache/last, so the next
// run also says how many results changed, matching or not. --publish plays them
// on a probe with unused code stripped, or compiled ahead of time as well, as
// game engines ship, and fails if one result differs from the last normal run.
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { changedBetween, compareSet, describeCase } from './lib/compare.mjs';
import { ratchet } from './lib/ratchet.mjs';
import { CACHE, CASES, FEATURE_COVERAGE, PROBE_DLL, PROBE_PROJECT } from './lib/paths.mjs';

const args = process.argv.slice(2);
const flag = name => args.includes(name) || (args.includes('--all') && ['--fuzz', '--stack', '--walks', '--specs'].includes(name));
const valueOf = (name, fallback) => { const i = args.indexOf(name); return i >= 0 ? args[i + 1] : fallback; };
const only = valueOf('--only', null)?.split(',');
const show = Number(valueOf('--show', 3));

const readJson = f => JSON.parse(readFileSync(f, 'utf8').replace(/^﻿/, ''));
const section = title => console.log(`\n=== ${title} ===`);

const published = valueOf('--publish', null);
if (published && !['trimmed', 'aot'].includes(published)) { console.error('--publish takes trimmed or aot'); process.exit(2); }
const publishDir = join(CACHE, 'publish', published ?? '');
// Apart from a normal run's, so the three can run at once.
const oursDir = join(CACHE, published ? `ours-${published}` : 'ours');
const [host, ...hostArgs] = published ? [join(publishDir, process.platform === 'win32' ? 'Twinelike.Probe.exe' : 'Twinelike.Probe')] : ['dotnet', PROBE_DLL];

function probe(...probeArgs) {
  const r = spawnSync(host, [...hostArgs, ...probeArgs], { encoding: 'utf8', maxBuffer: 1 << 28 });
  if (r.status !== 0 && r.status !== 1) throw new Error(`probe ${probeArgs[0]} failed (${r.status}): ${r.stderr || r.stdout}`);
  return r;
}

if (!args.includes('--no-build')) {
  section('build');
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
const counts = {};
let failed = false;

section('case suites vs real Harlowe 3.3.9');
for (const suite of readJson(join(CASES, 'suites.json'))) {
  if (only && !only.includes(suite.suite)) continue;
  let compared = 0, matched = 0, skipped = 0, changed = 0;
  const lines = [];
  for (const set of suite.sets) {
    const casesFile = join(CASES, suite.suite, `${set}.cases.json`);
    const lastOnly = existsSync(join(CASES, suite.suite, `${set}.real-last.json`));
    const realFile = join(CASES, suite.suite, `${set}.real${lastOnly ? '-last' : ''}.json`);
    const outDir = join(oursDir, suite.suite), lastDir = join(CACHE, 'last', suite.suite);
    mkdirSync(outDir, { recursive: true });
    mkdirSync(lastDir, { recursive: true });
    const outFile = join(outDir, `${set}.json`), lastFile = join(lastDir, `${set}.json`);
    probe(suite.probe, casesFile, outFile, ...(suite.style ? [suite.style] : []));
    const cases = readJson(casesFile), real = readJson(realFile), ours = readJson(outFile);
    const r = compareSet(cases, real, ours, { ...suite, lastOnly });
    compared += r.compared; matched += r.matched; skipped += r.skipped;
    const delta = existsSync(lastFile) ? changedBetween(readJson(lastFile), ours) : null;
    if (delta) changed += delta;
    if (!published) copyFileSync(outFile, lastFile);
    else if (delta === null) throw new Error(`nothing to compare ${suite.suite} ${set} with: run without --publish first`);
    for (const i of r.differ) {
      if (lines.length >= show) break;
      lines.push(`   ${set} #${i} ${JSON.stringify(describeCase(cases[i])).slice(0, 160)}\n      real ${JSON.stringify(real[i]).slice(0, 200)}\n      ours ${JSON.stringify(ours[i]).slice(0, 200)}`);
    }
  }
  const verdict = ratchet(suite.suite, matched, compared, counts, expected);
  if (verdict.failed || (published && changed)) failed = true;
  const pct = compared ? ` (${(100 * matched / compared).toFixed(2)}%)` : '';
  console.log(`${suite.suite.padEnd(14)} ${matched} of ${compared} match${pct}${skipped ? `, ${skipped} not comparable` : ''}${changed ? `, ${changed} ${published ? 'DIFFERENT from a normal build' : 'changed since the last run'}` : ''}${verdict.note}`);
  for (const l of lines) console.log(l);
}

if (flag('--fuzz')) {
  section('fuzz');
  const extra = [];
  for (const suite of readdirSync(CASES, { withFileTypes: true })) {
    if (!suite.isDirectory()) continue;
    for (const f of readdirSync(join(CASES, suite.name)))
      // The thousands of generated styles would crowd out the rest.
      if ((f.endsWith('.cases.json') && !['snippets', 'nav', 'styles', 'link-t8n'].includes(suite.name)) || (suite.name === 'fuzz' && f.endsWith('.json'))) extra.push(join(CASES, suite.name, f));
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
  const shapes = probe('stack').stdout.split(/\r?\n/).filter(Boolean);
  // Trimming drops .NET's precompiled framework code, and its unoptimised replacement takes more stack than 160 KB.
  for (const kb of published ? [512, 256] : [512, 256, 160]) {
    let ok = 0;
    const bad = [];
    for (const shape of shapes) {
      const r = spawnSync(host, [...hostArgs, 'stack', shape, String(kb)], { encoding: 'utf8', timeout: 30000 });
      const out = (r.stdout || '').trim().split('\n').pop() ?? '';
      if (r.status === 0 && out.startsWith('ok')) ok++;
      else bad.push(`${shape}: ${r.error ? 'hung over 30 s' : `exit ${r.status}`} ${out.slice(0, 80)}`);
    }
    if (bad.length) failed = true;
    console.log(`${kb} KB: ${ok} of ${shapes.length} shapes finish with an in-prose error or none${bad.length ? '\n   ' + bad.join('\n   ') : ''}`);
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
  console.log(`\nrecorded the counts in ${expectedFile}`);
} else if (failed) {
  console.log('\nFAILED: a suite matches or compares fewer cases than recorded, or a fuzz, hang or stack check failed.');
}
process.exit(failed && !args.includes('--update') ? 1 : 0);
