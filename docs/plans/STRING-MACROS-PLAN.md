# String macros

Plan, 2026-12-01, revised after Gemini 4 Neon's review and with what the build measured, and built the same day. Measured afterwards, all 71 of the bench's string snippets match real 3.3.9, and the reference spec suite went from 4,884 to 4,920 passing checks under the 3.3.9 profile. The fourth slice of an overnight run, the second part of "cheap missing macros": `(joined:)`, `(plural:)`, `(split:)`/`(splitted:)`, `(trimmed:)` and `(str-replaced:)`/`(string-replaced:)`/`(replaced:)`, with literal-string patterns. `(source:)` and `(collapse:)` follow separately.

## Why

Authors split names, join lists, pluralise counts and replace words, and these are Harlowe 3.3's macros for it. Today each is an unknown macro. The reference specs have 46 checks that real 3.3.9 passes and we fail on these macros alone, but most of the ones for `(split:)`, `(trimmed:)` and `(str-replaced:)` use datatype or `(p:)` patterns, which need the Pattern value type `TODO.md` lists. This slice does the literal strings that stories mostly use, and leaves patterns to that slice.

## How reference does it

From the 3.3.9 build (`macrolib/values` and `macrolib/patterns` in `harlowe-3.3.9/format.js`), with the 4.0 branch's `ts/macrolib/values.ts` and `patterns.ts` noted where they differ. Each macro's type signature is checked before its body.

- **`(joined: rest(String))`** is `strings.join(joiner)`: the first string goes between the rest, so `(joined: ", ", "a", "b")` is `a, b` and the joiner alone gives `""`.
- **`(plural: parseInt, String, optional(String))`**: an empty noun or plural word errors (``The (plural:) macro can't be given empty strings.``), whatever the number. Otherwise it's the number as JavaScript prints it, a space, then the noun when the number's absolute value is 1, else the plural word, else the noun plus `s`: `(plural: 2, "apple")` is `2 apples`.
- **Patterns.** `(split:)`, `(trimmed:)` and `(str-replaced:)` build a pattern from a string or datatype. A string becomes a literal, every regular-expression character escaped, so the search is exact and case-sensitive. A datatype becomes a character class, and `(p:)` values their own patterns, both out of scope here.
- **`(split: either(String, Datatype), String)`**, alias `(splitted:)`:
  - After the types, the pattern is built. Then an empty string to split gives `(a: "")`, and an empty separator splits it into characters by code point.
  - Otherwise it loops: find the first match, push what's before it, continue after it, and finally push what's left only if it's non-empty. So `(split: ",", "a,,b,")` is `(a: "a", "", "b")`: a trailing separator leaves no empty last item, but a leading one leaves an empty first.
- **`(trimmed: either(String, Datatype), optional(String))`**:
  - With only a string it's JavaScript's `trim()`, whose whitespace is JavaScript's own, not .NET's: it includes U+FEFF and U+1680 and leaves U+0085 and U+180E.
  - With a pattern it replaces `^(p)*|(p)*$` globally with nothing, removing repeats of the pattern from each end, the leading ones first: `(trimmed: "aba", "ababa")` is `ba`. An empty pattern leaves the string as it is.
  - Given only a datatype, 3.3.9 calls `trim()` on the datatype and throws. 4.0 reports ``Only a trimming pattern, …, was given to (trimmed:)``, a reference bugfix applied here under both profiles. 3.3.9's two-argument `whitespace` branch has the same bug; datatypes are out of scope here anyway.
- **`(str-replaced: either(nonNegativeInteger, String, Datatype), either(Datatype, String, via), either(String, via), optional(String))`**, aliases `(string-replaced:)` and `(replaced:)`:
  - After the types, which make a count a non-negative whole number (measured: −1 and 1.5 error, 0 and Infinity don't, `1e-7` replaces once) and a lambda `via`-only even when nothing would match:
    - When the first value isn't a number there's no count, and four values error (``1 too many values were given to (str-replaced:).``).
    - When it is a number, three values error (``The (str-replaced:) macro needs 1 more value.``).
  - Then a datatype replacement errors (``The replacement value for (str-replaced:) must be a string or lambda, not …``), and so does a lambda as the final string or the search, in 3.3.9's wording, which 4.0-unstable inverts by mistake. Then the pattern is built.
  - An empty search returns the string unchanged. Otherwise matches are replaced left to right, without overlap, while the count is above 0, decrementing it each time.
  - The replacement is the string as given, with no `$&`-style substitutions, or a `via` lambda's result for each match, with the match as its value and `pos` counting from 1. A lambda that produces a non-string errors (``(str-replaced:)'s lambda must produce a string, but it produced … when given "…".``).

## Design

1. **`StringPatterns.Make`** turns a pattern argument into a `StringPattern`, a small class holding what the macros do with it: `IsEmpty`, `Find` and `Trim`. For now that's a string, matched exactly with ordinal comparison, which is what its escaped regular expression does. A datatype is an in-prose error naming the macro (``(split:) can't use datatype patterns yet; give it a string.``), and any other value the type error. When the Pattern type lands, `StringPattern` grows its cases without the macros changing.
2. **One class per macro** in `Runtime/Macros/StringMacros.cs`: `JoinedMacro`, `PluralMacro`, `SplitMacro` (registered as `split` and `splitted`), `TrimmedMacro`, and `StrReplacedMacro` (registered as `str-replaced`, `string-replaced` and `replaced`).
   - Each checks its arguments in 3.3.9's order: the signature, then the body's own checks, then the pattern.
   - `(plural:)`'s number goes through `WholeNumbers.IsWhole` and prints with `HarloweValue.FormatNumber`. `(str-replaced:)`'s count goes through `WholeNumbers.IsNonNegative` and stays a double.
   - Errors name the macro as it was called, as for the other aliased macros.
   - Lengths and positions are UTF-16 code units, as the JavaScript they mirror, apart from `(split:)`'s empty separator, which splits by code point.
3. **JavaScript's `trim()`** gets its own whitespace list, spelled out rather than read from .NET's Unicode tables, which in some runtimes still count U+180E as a space: tab, vertical tab, form feed, U+FEFF, the line terminators LF, CR, U+2028 and U+2029, and the space separators U+0020, U+00A0, U+1680, U+2000 to U+200A, U+202F, U+205F and U+3000.
4. **`(str-replaced:)`'s lambda** is checked to be `via`-only with the other types, before any matching, then run per match through `LambdaInvoker.EvalTransform`, as `(altered:)`'s is.
5. **Limits.** Through `ArrayMacroSupport.OverBudget`, each macro charges the render's work budget before working:
   - `(split:)` and `(trimmed:)` charge the length they scan.
   - `(joined:)` charges the length of its result, which a long joiner can multiply.
   - `(str-replaced:)` charges its scan, then each replacement it appends, and each run of a lambda as a `(for:)` pass costs.
   - `(split:)` also stops at 200,000 pieces, as the array macros do.

   So no input makes an unbounded string or array.
6. **Lambda recursion.** Review found that a lambda running itself through a macro, `(set: $f to _x via (altered: $f, _x))(altered: $f, 1)`, overflowed the stack and crashed the host, long before this slice; `(str-replaced:)` was one more way in. `LambdaInvoker` now starts every clause within a custom macro call's limits (`CustomMacroRunner.MaxEvaluationDepth` and `HasStackRoom()`), an in-prose error past them, and the bench's stack harness gains four lambda-recursion shapes.
7. **Profiles.** Both take the 3.3.9 reading, with 4.0's `(trimmed:)` report as a reference bugfix (`COMPATIBILITY.md` Non-switches).

## Tests

- **`StringMacroTests`:**
  - Each macro's documented examples.
  - `(split:)`: empty strings and separators, separators that lead, trail, repeat or overlap, regular-expression characters taken literally, and code points with an empty separator.
  - `(trimmed:)`: overlapping ends, JavaScript's whitespace (U+FEFF, U+2028, U+3000 and U+1680 trimmed, U+0085 and U+180E kept), and a datatype alone.
  - `(plural:)`: negative, zero, `-0`, `1e-7`, Infinity and NaN, and empty strings.
  - `(str-replaced:)`:
    - Its argument forms and their errors in order.
    - Counts of 0, 2, Infinity, `1e-7`, −1, 1.5 and NaN.
    - An empty search, overlapping matches, and literal `$` replacements.
    - `via` lambdas with `it`, `pos` and a named parameter, a lambda producing a non-string or an error, and non-`via` lambdas refused even when nothing would match.
  - The aliases, datatype patterns refused, and the work budget on huge and multiplied outputs.
- **`LambdaRecursionTests`:** `via`, `where` and `making` lambdas recursing through `(altered:)`, `(str-replaced:)`, `(find:)` and `(folded:)` stop with an error, and a lambda calling another still works.
- **Bench:** a `strings` set in the macros suite, 71 snippets recorded on real 3.3.9, with no datatype patterns, which reference handles and this slice doesn't.

## Docs

- `CHANGELOG.md` (the macros under Added, the recursion guard under Fixed).
- `ARCHITECTURE.md`'s file map and its limits paragraph.
- `COMPATIBILITY.md`'s Non-switches, for `(trimmed:)`.
- `MACRO-DIVERGENCES.md` #35.
- `TODO.md`'s string-macro entry, now that only `(startcase:)` and the patterns remain.
- `README.md`'s feature table: a ✓ row for `(joined:)` and `(plural:)`, and a ⚠ row for the three pattern macros.
- The test count in `CLAUDE.md`.
- `tools/cases/suites.json`, the new case files and `tools/cases/expected.json`.

This plan moves to `docs/plans/` when the slice lands.
