# Harlowe Version Compatibility

Every point where Harlowe's majors deliberately differ, and which side Twinelike takes. Fourteen are known. Rows 1, 2 and 5 are switches that follow the story's declared `format-version`, or the profile a host gives the loader. The other eleven follow one major or wait for a feature, and matter only once Harlowe 4.0 is released. The policy behind this is the "Version policy" section of `CLAUDE.md`.

**Add a row the moment a version difference is found**, even if nothing is implemented on either side. A missing switch is invisible; an empty row is not.

## Rules

- **Append-only.** Existing rows are never rewritten to suit a new major — a new major adds a *column*, and every existing row gets an explicit value in it.
- **Per major, not per minor.** Twine binds a story to the newest version within its major, so V3 means "the last audited 3.x", currently **3.3.9**. A 3.2-authored story has been running under 3.3.9 rules in Twine for years.
- **Our own bugs are fixed under every profile.** Only differences reference *intended* between majors earn a switch. Reference's own bugfixes are not switches either (see Non-switches below) — the exception is a bug reference deliberately left unfixed in the older major for compatibility, which is a real behavioural difference.
- **New-in-N macros stay registered under older profiles.** Under real 3.x an unknown macro was an in-prose error, so no shipped 3.x story can depend on its absence, and lock-in promises unchanged *existing* behaviour, not withheld capability. Deliberate, and slightly more liberal than reference.
- **Baseline:** V3 = Harlowe 3.3.9 (last 3.x release). V4 = the pinned 4.0-unstable node in `CLAUDE.md`, re-pinned to 4.0 final on release.

## Adding a switch

1. Add its row below.
2. Add a get-only `bool` to `HarloweProfile`, with a value on every profile.
3. Read it where the majors part: in the tokenizer for syntax, or from `MacroContext.Profile` at run time. Syntax is settled as a passage loads, which is why a host's override goes to the loader.
4. Add a probe to `CompatibilityProfileTests`, which fails a switch that changes nothing, and pin what each profile gives. If several places read the switch, assert at their level too: undoing one of row 1's three guards changes the tokens and not the rendered text.
5. Leave `HarloweProfile.SaveFormat` alone. A save holds source the library wrote, so it never follows the story, and changing it needs a new `SaveBlobVersion`.

A new major is a new column here and a new profile with a value for every switch. `FeatureCoverageTests` runs under each profile, so add it there too.

## Switches

"Ours" is the side currently implemented. `—` means the feature is unimplemented here, so the switch costs nothing yet.

| # | Switch | V3 (≤3.3.9) | V4 | Ours | Reference |
|---|---|---|---|---|---|
| 1 | `--` comment markup | none: prose `--` is literal, `5--3` is `5 - (-3)` | comments out the next element | **both** (`HarloweProfile.CommentMarkup`) | `comment` rule, `ts/markup/patterns.ts` |
| 2 | Unset story variable read, and `it` with nothing bound | defaults to `0` | error | **both** (`HarloweProfile.UnsetReadsAsZero`) | `get` in `internaltypes/varref`; 4.0 Alterations → Coding |
| 3 | Colour `is` tolerance | RGB within 1e-3, alpha exact | all data values within 0.01 | **V3** | `colour.ts` `is()`; 4.0 Alterations → Macros |
| 4 | `'s` with surrounding spaces (`$a 's 1st`); `it's` as `its` synonym | rejected | accepted | see note | 4.0 Alterations → Coding |
| 5 | `any` array/dataset data name | works (renamed `some` in 3.3.0, alias kept) | removed, conflicts with the `any` datatype | **both** (`HarloweProfile.AnyDeterminer`) | 4.0 Compatibility; `objectOrMapGet` in `ts/internaltypes/varref.ts` |
| 6 | `(mix:)` colour model | LCH | OKLCH by default; optional leading model string | **V3** | 4.0 Alterations → Macros |
| 7 | `(complement:)` colour model | LCH | OKLCH | **V3** | 4.0 Alterations → Macros |
| 8 | `(lch:)` maximum C | 132 | 150 | **V3** | 4.0 Alterations → Macros |
| 9 | Colour `oklch` data name | absent | present, alongside `lch` | — | 4.0 Alterations → Coding |
| 10 | Measurement datatype in `(text-size:)`, `(border-size:)`, `(corner-radius:)`, `(text-indent:)`, `(box:)`, `(scroll:)`, … | number-based "scale" arguments | CSS-style measurements | **V3** for `(text-size:)`, `(border-size:)`, `(corner-radius:)`, `(text-indent:)` and `(box:)`'s height; rest unimplemented | 4.0 Additions → Coding; `MACRO-DIVERGENCES.md` #7 |
| 11 | Unclosed `[=` or `{=` in a `startup` or `header` passage, or in the passage before its footers | holds the passages after it too, kept "for compatibility reasons" | ends with its own passage | **both** (`HarloweProfile.UnclosedMarkupRunsOn`) | 4.0 Bugfixes → Macros |
| 12 | `(move:)` of a temp variable declared in an enclosing hook | the source stays readable | the source reads as deleted until that hook ends | **V3** | `delete` in `ts/internaltypes/varscope.ts` |
| 13 | `(move:)` out of a type-restricted variable | only copies, the source keeps its value | deletes | **V3** | `delete()` in `ts/internaltypes/varref.ts` passes `value ?? undefined` to `canSet` |
| 14 | A data pattern as a variable's type, `(a: num)-type $a` | restricts later writes | doesn't, only a plain datatype does | **V3** | `defineType` in `ts/datatypes/typedvar.ts` |
| 15 | `(log: 0)`, `(pow: 10, 400)` and other maths with an infinite result | infinity | error | **V3** | `mathFilter` in `ts/macrolib/values.ts` |

Row 5's `any` *datatype* shipped with the Datatype slice (2026-07-25) under both profiles, per the new-in-N rule; the row is about the array/dataset *data name*, which shipped with the rest of the determiners on 2026-12-11, withheld under V4. The two coexist because a word in property position never reaches the datatype rule (`$arr's any` lexes `any` as a data key). Under V4 `$arr's any` and `any of $arr` are the unknown-data-name error, as in 4.0-unstable; `some`, `all`, `start` and `end` work under both. 4.0-unstable also names `some` in the singular in messages (`"some value" of an array`) where 3.3.9 has `"some values"`; messages follow 3.3.9 under both profiles, wording not being behaviour.

Row 4 is two halves and **only one is a switch**, measured 2026-07-20. `it's` already lexes as `its` incidentally, in both profiles — `(print: it's 1st)` gives `Identifier(it)` + `Operator('s)`, because `TryScanPossessive` accepts a preceding `Identifier`. The spaced-`'s` half is not a boolean: the same whitespace check that rejects `$a 's 1st` doubles as the string-literal disambiguator, so today that input lexes `'s 1st)` as a **StringLiteral** which swallows the macro's closing paren (`(print: $a 's name')` likewise yields `StringLiteral(s name)`). Accepting spaced `'s` therefore needs a designed disambiguation rule — how to tell a possessive from a quote — not a flag. Recorded so nobody plans it as one.

Row 10 detail, for whenever it is implemented: units are `px`, `em`, `rem`, `Lh` (direct CSS equivalents) plus `w` and `h` (CSS percentages that also declare which dimension they apply to). Measurements support arithmetic — added and subtracted with each other (`2em - 10px`), multiplied and divided by numbers (`50px * 2`) — so the value type needs operator support, not just parsing. 4.0 also reads times as measurements, through its `cssMeasure` pattern, where 3.3.9's `cssTime` rule makes `2s` the number 2000. Both profiles read times the 3.3.9 way for now, so the switch belongs to this row when measurements land.

## Non-switches

Reference bugfixes between majors, fixed under **all** profiles per the rules above. Listed so nobody re-litigates them:

- `(print: < 4)` inferring a `0` on the left of a comparison (4.0 errors). Superseded 2026-12-11: elided comparisons made a comparison with nothing on its left compare `it`, as both majors do, and that `0` is an unset `it`, which is row 2. So it is true under V3 and an error under V4, through row 2's switch.
- `2 + ` not erroring with a missing right operand (4.0 errors): 3.3.9 adds `0`, so `1 + < 4` is `1 + 0 < 4` there.
- A comparison missing its right side, `(print: 3 <)`, comparing against `0` in 3.3.9, whose comparison arm builds the missing-side error without returning it (4.0 returns it). Elision reaches it: `3 and < 4` swaps its comparison to `4 >`, which 3.3.9 makes true, and `$a > 1 and < 5 or > 10` quietly drops its `> 10`. All of them are errors here. Measured 2026-12-11.
- Dataset `is` being order-dependent, so `(ds: 2, 3)` ≠ `(ds: 3) + (ds: 2)` (4.0 compares order-independently). Implemented with `(ds:)`: order is ignored under every profile, as the 3.3.9 manual also says.
- `(nth:)` picking no value for a position like `1e-7`, which passes 3.3.9's `parseInt` type because its JavaScript string has no `.` (4.0 types the position `positiveInteger` and errors). Every position below 1 errors here.
- `(trimmed:)` given only a datatype, which throws a JavaScript error in 3.3.9, calling `trim()` on the datatype (4.0 reports that only a trimming pattern was given). That report is the in-prose error here.
- `(hsl:)` and `(hsla:)` truncating each RGB component in 3.3.9, so `(hsl: 0, 0.8, 0.5)'s r` is 229 there (4.0's `HSLToRGB` rounds, giving 230). Found while building `(source:)`, where three `(hsl:)` snippets show the difference.
- `(dm-altered:)` storing a value its `via` lambda made that can't be stored, such as a hook name, determiner or typed variable name, in 3.3.9, where the datamap then prints it as junk (`xa[object Object]`). 4.0-unstable's `unstorableValue` check refuses it: "(dm-altered:)'s 'via' lambda produced …, which can't be stored in datamaps."
- `(forget-visits:)` forgetting the turn it runs on, once that turn is over, in 3.3.9: its clamp compares the count with `recent + Current.turns`, and `Current.turns` is undefined until a `(forget-undos:)` has run, so the comparison is with `NaN` and never clamps. After `(forget-visits: 2)` on the second turn, the third shows an empty `(history:)` there (4.0 initialises `turns`, so the count stops at the turn it runs on, and `(history:)` keeps that turn). Measured 2026-12-12, case 24 of `tools/cases/nav/forget.cases.json`.
- 3.3.9 rebuilding the visits of turns `(forget-undos:)` erased as one entry after an undo or a load: its `flatten` does `pastVisits.unshift(moment.pastVisits)`, nesting the array, so `(forget-visits:)` counts all the erased turns as one and forgets the turns after them too, and `visits` miscounts. 4.0 spreads it, `unshift(...moment.pastVisits)`, so an undo leaves `(history:)` as the forward turn showed it. Measured 2026-12-12, cases 28 and 31 of `tools/cases/nav/forget.cases.json`.
- `(source:)` of an `(align:)` changer printing its CSS object as JSON in 3.3.9, `(align:{"text-align":"center",…})`, which isn't Harlowe (4.0 prints the argument, `(align:"=><=")`).
- A lambda given `0`, `""` or `false` setting `it` to an error in 3.3.9, whose `apply()` sets `it` only for an item JavaScript counts as true, so `(find: where it is 0, 0, 1, 2)` is an error there (4.0 sets `it` to every item). Putting `it` back after the `where` clause stays true-items-only, as in both.
- `(folded:)` with a `where` clause first filtering the values after the total in 3.3.9, with positions counted from 1 and the total unset, and then folding the rest with positions from 2 (4.0 runs the clause inside the fold, with the total and the fold's positions). So `(folded: making _n via _n + 1 where pos > 1, 0, 1, 2)` is 1 there and 2 here, and a clause that reads the total is a JavaScript error there. Found in the PR #31 review.
- A changer whose first `(for:)` fails, attached to a built-in command, `(for: _x where "x", 1)(print: "a")`: 3.3.9 drops the error and runs the command, as its `addCommand`'s attach ignores what the changer's run returns, and shows only `a`. 4.0's `section.ts` puts the error in the command's place ("if run() returns an error, then that should be considered instead"), as both do for a custom command. Found in the PR #31 review.
- The order of a custom command's own changer, the one with its `(output:)`, and a changer attached to the command, `(text-colour: blue)($m:)`. 3.3.9 runs the attached one second (`TwineScript_Attach` in the build's `datatypes/customcommand`), so its colour wins, and 4.0-unstable's `runCommand` in `ts/datatypes/customcommand.ts` runs it first, so the macro's own wins. That code also makes `(output:)+(for:)` work, which its README lists as a fix, but neither the README nor the code's comments mention the order changing, so 3.3.9's holds under every profile. Measured 2026-12-22, in the bench's `custom/cm20` and `styles/written`.

## Watch items

Not switches, but 4.0 changes that touch subsystems large enough to need a plan before the profile slice:

- **Save files.** 4.0 rewrites save storage onto IndexedDB *specifically because it breaks backwards compatibility* (3.3.8 release note), and is likely to add save-file macros such as export-to-file. We are insulated from the storage half — `ISaveStorage` is host-backed and serialization is source-based, not localStorage-bound — but save *semantics* and the macro surface may move, and save/load is one of the larger subsystems here.
- **The `user` keyword** (4.0 addition): a datamap of browser/environment properties (`width`, `height`, `orientation`, `motion`, `contrast`, `hover`). Browser-shaped, so a game-engine host would need to supply the values; worth a deliberate decision rather than a default port.
