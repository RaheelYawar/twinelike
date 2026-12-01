# Array macros

Plan, 2026-12-01, revised after Gemini 4 Neon's review and with what the build measured, and built the same day. Measured afterwards, all 124 of the bench's array snippets match real 3.3.9, and the reference spec suite went from 4,530 to 4,884 passing checks under the 3.3.9 profile. The third slice of an overnight run, the first half of "cheap missing macros": the long names `(array:)` and `(datamap:)`, and `(subarray:)`, `(reversed:)`, `(shuffled:)`, `(rotated:)`, `(repeated:)`, `(interlaced:)`, `(permutations:)`, `(unique:)`, `(count:)` and `(nth:)`. String macros, `(source:)` and `(collapse:)` follow separately.

## Why

Reference Harlowe's own specs have about 490 checks that real 3.3.9 passes and we fail only because one of these macros is unknown: the long names 96, `(shuffled:)` 73, `(rotated:)` 56, `(nth:)` 31, `(repeated:)` 28, `(reversed:)` 27, `(count:)` 12 and `(unique:)` 12, among others. They're small, and the spec suite checks them without new plumbing.

## How reference does it

All from the 3.3.9 build (`macrolib/datastructures` and `macrolib/values` in `harlowe-3.3.9/format.js`). The 4.0 branch's `ts/macrolib/datastructures.ts` and `values.ts` agree except where noted. Type names are 3.3.9's: `parseInt` passes a number that isn't NaN and whose JavaScript string has no `.`, so Infinity, `1e21` and `1e-7` pass and `1.5e21` doesn't. `nonNegativeInteger` adds at least 0 and `positiveInteger` at least 1. `rest(T)` needs at least one value and `zeroOrMore(T)` none, and neither accepts a typed variable, which only `(a:)` and `(dm:)` take.

- **`(a:)`/`(array:)`** and **`(datamap:)`/`(dm:)`** are one macro each, registered under both names. `(datamap:)` checks its complete pairs first and a leftover name last.
- **`(subarray: Array, parseInt, parseInt)`** is `subset`, which `(substring:)` also uses:
  - A 0 position errors (``The subarray index value must not be 0.``), negatives count from the end, clamped to 0, and Infinity reaches the end.
  - Swapped bounds swap by calling `subset` again, which checks for 0 again, so a negative end that clamps to 0 before a later start errors: `(subarray: (a: 1, 2, 3), 2, -10)`.
  - `(substring:)` is typed `parseInt` too, so a fraction errors there. Ours truncated it, which this slice fixes.
- **`(reversed: zeroOrMore(Any))`** reverses its values.
- **`(shuffled: zeroOrMore(Any))`** is `State.shuffled`, an inside-out Fisher–Yates drawing `State.random()` once per value, the first included: for value `n` (from 0), `r = random() * (n+1) | 0`, and either it's appended (`r === n`) or it takes position `r` and that value moves to the end.
- **`(rotated: parseInt, zeroOrMore(Any))`**: 0 errors (``I can't rotate these values by 0 positions.``), before anything else. Otherwise the shift is `abs(n) % length * sign(n)`, and the result is `values.slice(-shift).concat(values.slice(0, -shift))`, with JavaScript's `slice`, which truncates its index and treats NaN as 0. So `(rotated: 1, 1, 2, 3)` is `(a: 3, 1, 2)`, and no values, Infinity or `1e-7` leave the values as they were.
- **`(repeated: nonNegativeInteger, rest(Any))`** runs `while (number-- > 0)`, repeating the values `ceil(n)` times: 0 gives an empty array and `1e-7` one copy. It needs at least one value.
- **`(interlaced: Array, rest(Array))`** takes each array's first value, then each one's second, up to the shortest array's length.
- **`(permutations: zeroOrMore(Any))`** is Heap's algorithm, iterative, the input first, in reference's order. No values gives an empty array.
- **`(unique: zeroOrMore(Any))`** keeps a value where `findIndex(… is …)` finds it, so each first occurrence, and drops a NaN, or a collection holding one, since it isn't itself.
- **`(count: Any, rest(Any))`**:
  - With several values it sums each one's count.
  - A datamap or dataset errors (``(count:) shouldn't be given a datamap or dataset.``).
  - In a string it counts a string value's non-overlapping occurrences in UTF-16 code units, `split(value).length - 1`, and 0 for the empty string. A non-string value errors, with 3.3.9's double space in ``… can't contain  … because it isn't also a string.``
  - In an array it counts the items `is` the value.
  - Anything else errors (``… can't contain values, let alone ….``).
- **`(nth: parseInt, rest(Any))`**:
  - In 3.3.9, 0 or below errors (``(nth:)'s first value should be a positive whole number, not 0``). Otherwise it returns value `(n - 1) % count`, cycling.
  - A position its type lets through without being whole, `1e-7`, picks nothing. The 4.0 branch types the position `positiveInteger`, which refuses it.
  - An infinite position picks nothing in both, which 3.3.9 shows as `0`.
- **Clones.** `(subarray:)`, `(reversed:)`, `(shuffled:)`, `(rotated:)`, `(repeated:)` and `(interlaced:)` clone each value they place. `(a:)`, `(permutations:)`, `(unique:)` and `(nth:)` don't.

## Design

1. **`WholeNumbers`**, a new internal helper holding 3.3.9's three integer tests on a `HarloweValue` (`IsWhole`, `IsNonNegative`, `IsPositive`). `RangeMacro`, `BoxMacro` and `SubstringMacro` use it.
2. **`Subset`**, the `subset` arithmetic lifted out of `SubstringMacro`, with the re-check after clamping, shared by `(substring:)` and `(subarray:)`.
3. **Aliases.** `AMacro` and `DmMacro` take their name, keeping a parameterless constructor for the short one, so `StandardMacros` registers `a`/`array` and `dm`/`datamap`. `(data-map:)` normalises to `datamap`, so its errors name `(datamap:)`. `DmMacro` moves its odd-count check after the pairs.
4. **The macros** are ten classes in `ArrayMacros.cs`, beside an `ArrayMacroSupport` helper with the argument messages, the clone, JavaScript's `slice` index and the budget charge. Each checks its signature as above, then runs reference's body in doubles until a value is known to fit an `int`.
5. **Clones.** Collections here are copy-on-write, so sharing them is safe, but a custom macro takes the name of the variable it's first stored in. The six macros that clone in 3.3.9 copy a custom macro they place directly, so naming one slot's macro can't name another's. The copy is one level deep, as measured on 3.3.9: a macro inside an array that `(repeated:)` places twice stays one macro there, and `(a: $m, $m)` holds one macro twice.
6. **`(shuffled:)` draws from `context.Rng`**, as `(either:)` and `(random:)` do. It matches 3.3.9's generator draw for draw, so a seeded story shuffles as reference does, and undo and saves reproduce it.
7. **`(nth:)`**: every position below 1 errors, in 3.3.9's words, under both profiles, as a reference bugfix (`COMPATIBILITY.md` Non-switches). An infinite position gives 0, as 3.3.9 shows.
8. **`(unique:)`** is `Datasets.Unique`, the content-keyed deduplication `(ds:)` uses, so long lists stay linear. It now drops any value that isn't equal to itself, a collection holding NaN as well as NaN, which real 3.3.9 does in both `(unique:)` and `(ds:)`.
9. **Limits and budget.**
   - `(repeated:)`, `(interlaced:)` and `(permutations:)` refuse to make more than `RangeMacro.MaxLength` (200,000) items, the limit `(range:)` has, so permutations of nine or more values error before anything is built.
   - These three spend what they make from the render's work budget as `(range:)` does, and `(count:)` spends each pass over an array or string, so none can hang a host on huge inputs. The budget is checked before any cast, so no cost is too large to refuse.
   - All recorded with `MACRO-DIVERGENCES.md` #35.
10. **The bench recorder** reseeds Harlowe with `"42"` after each snippet's `State.reset()`, which otherwise reseeds from the clock, so snippets compare random results exactly, as the probe plays each one on a fresh session seeded 42.

## Tests

- **`ArrayMacroTests`:**
  - Each macro's documented examples and edge cases, with its type and count errors.
  - `subset`'s re-check, Infinity and `1e-7` positions and counts, and `(permutations:)` of four values, which reaches the odd-position swaps, and of repeated values.
  - `(unique:)` with NaN, `-0`, collections and many values, and `(count:)` with surrogate pairs, `ß` against `ss`, repeated values and its errors in order.
  - Clones into each slot, typed variables refused, the aliases (including `(unpack:)` with them), `(datamap:)`'s check order, the limits and the budget.
- **`(shuffled:)`:** a seeded session matches real 3.3.9's output for a seeded page exactly, and a save round trip reproduces a shuffle.
- **`SubstringMacroTests`:** whole-number positions, Infinity, `1e-7` and the re-check.
- **Bench:** an `arrays` set in the macros suite, 124 snippets recorded on real 3.3.9, seeded shuffles and custom-macro slot identity included, covering each macro's examples, errors and edge cases. The spec suite's counts are recorded in `tools/cases/expected.json`.

## Docs

- `CHANGELOG.md` (the macros under Added, `(substring:)` under Changed).
- `ARCHITECTURE.md`'s file map and its limits paragraph.
- `COMPATIBILITY.md`'s Non-switches, for `(nth:)`.
- `MACRO-DIVERGENCES.md` #35 and its Counts summary.
- `TODO.md`, which listed the long names as missing.
- `README.md`'s feature table and random-number row.
- The test count in `CLAUDE.md`.
- `tools/cases/suites.json`, the new case files, `tools/cases/expected.json` and `tools/bench/record.mjs`.

This plan moves to `docs/plans/` when the slice lands.
