// The cases known not to match, kept in tools/cases/misses.json as
// { "<suite>/<set>": { "<why>": [case numbers] } }. Counts alone would let a
// case that starts to match hide one that stops. A miss nobody has explained
// yet has the reason "".

/** What this run adds to and takes from the recorded misses of one set. */
export function compareMisses(recorded, differ) {
  const known = new Set(Object.values(recorded ?? {}).flat()), now = new Set(differ);
  return { added: differ.filter(i => !known.has(i)), gone: [...known].filter(i => !now.has(i)) };
}

/** The misses to record, each keeping its reason. */
export function updateMisses(recorded, differ) {
  const why = new Map();
  for (const [reason, cases] of Object.entries(recorded ?? {})) for (const i of cases) why.set(i, reason);
  const byReason = {};
  for (const i of differ) (byReason[why.get(i) ?? ''] ??= []).push(i);
  return byReason;
}

/** One reason to a line, in the order of the suites, so a change shows as a short diff. */
export function writeMisses(misses) {
  const sets = Object.entries(misses).filter(([, reasons]) => Object.keys(reasons).length);
  const lines = sets.map(([set, reasons]) => `  ${JSON.stringify(set)}: {\n${Object.entries(reasons).sort(([a], [b]) => (a < b ? -1 : 1))
    .map(([why, cases]) => `    ${JSON.stringify(why)}: [${cases.join(', ')}]`).join(',\n')}\n  }`);
  return `{\n${lines.join(',\n')}\n}\n`;
}
