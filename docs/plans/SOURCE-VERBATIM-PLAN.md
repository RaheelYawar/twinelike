# Source, verbatim and collapse macros

Plan, 2026-12-01, revised after Gemini 4 Neon's reviews and with what the build measured, and built the same day. Measured afterwards, 327 of the 337 `source` snippets match real 3.3.9 (the nine listed below differ, plus one where the recorder doesn't mark CSS bold), as do all 28 `clicks4` and 5 `live6` cases, and the reference spec suite went from 4,920 to 5,081 passing checks under the 3.3.9 profile. The last slice of the overnight queue's "cheap macros" item: `(source:)` and `(collapse:)`, which the queue named, plus the verbatim family, which is how Harlowe shows source: `(verbatim:)`, `(verbatim-print:)` and `(verbatim-source:)`, with their `v6m` aliases.

## Why

`(source:)` turns any value into the Harlowe code that makes it, the usual way to debug a story or show a value in a debug footer, and `(verbatim-source:)` prints that code without running it as markup. `(verbatim:)` and `(verbatim-print:)` show text, such as a player's typed name, without rendering markup inside it. `(collapse:)` is the collapsing-whitespace markup `{…}` as a changer, so it can be stored, composed and given to `(enchant:)`.

## How reference does it

From `ts/macrolib/values.ts`, `ts/macrolib/commands.ts`, `ts/macrolib/stylechangers.ts` and `ts/utils/operationutils.ts`, with 287 snippets recorded on real 3.3.9:

- **`(source: Any)`** is `toSource(val)`. An object with its own `toSource` uses it. Arrays become `(a:…)`, maps `(dm:…)` "sorted with `mapEntriesSorter`", sets `(ds:…)` sorted with `NaturalSort`, and what remains goes through `JSON.stringify`. Measured:
  - No spaces anywhere it builds source: `(a:1,"b",(a:2))`, `(text-style:"bold")+(text-colour:red)`.
  - Strings as `JSON.stringify` writes them: `"line\none"`, `"a\\b"`, `"a\u0001b"`, with U+2028 and DEL left raw.
  - Numbers as JavaScript prints them: `0.30000000000000004`, `1e+21`, `1.23e-18`. Minus zero is `0` and Infinity is `null`.
  - Changers and commands use their canonical name, the first in reference's registration array (`addCommand`'s `firstName`), with arguments as they're stored: `(colour: red)` gives `(text-colour:red)`, `(t8n: …)` gives `(transition:…)`, `(v6m-print: "a")` gives `(verbatim-print:"a")`, `(live: 2s)` gives `(live:2000)` and spread arguments arrive spread. A composed changer joins its calls with `+`, and a command's hook-name argument prints as `?a`.
  - Lambdas keep the source as written, trimmed (`this.source = source.trim()` in `ts/datatypes/lambda.ts`), so `_x   where   _x>1` keeps its spacing.
  - Code hooks keep their text, and so do custom macros' bodies: `(macro:num-type _a,[(output: _a)])`.
  - Colours, from `Colour.toSource`:
    - `transparent` when alpha is 0.
    - `white`, `black` or `gray` for those lightnesses.
    - One of ten named hues when lightness is 0.5 and saturation is in [0.8, 0.804).
    - Otherwise `(hsl:h,s,l)` with the hue rounded, plus `,a` when alpha isn't 1. A gray that isn't one of those has hue `0`: `(rgb: 100, 100, 100)` is `(hsl:0,0,0.39215686274509803)`.
    - A named colour drops its alpha: `(rgba: 230, 25, 25, 0.5)` gives `red`.
  - Datatypes print by name. Hook names, typed variables and `(set:)` operations are refused by the signature: "The (source:) macro's 1st value, the hook name ?a, is not valid data for this macro."
  - `(align:)` prints its CSS object as JSON, `(align:{"text-align":"center",…})`, where 4.0's source prints the argument.
- **`(verbatim:)`** is `d => {d.verbatim = true}`. `ChangeDescriptor` then renders `this.verbatim ? $(verbatim(source)) : exec(source)`, where `verbatim()` "converts "verbatim" hooks' source into text nodes, EXCEPT newlines, which become raw <br>s". On a command it shows the command's own source: `(print:)`'s is `printBuiltinValue(val)`, and `(display:)`'s is the passage. Measured:
  - `(verbatim:)[''bold'' $x (print: 1)]` shows exactly that text, and `(verbatim:)[a]   (verbatim:)[ b ]` keeps every space.
  - It composes with styles.
  - Its text nodes aren't printed output, so `(verbatim:) + (collapse:)[a   b]` collapses to `a b`.
  - `(verbatim: 1)[x]` errors and the hook then renders normally.
  - `{(verbatim:)[a   b]}` throws inside 3.3.9 itself.
- **`(verbatim-print: Any)`** is `assign(cd, { verbatim:true, source: printBuiltinValue(val) })`. `printBuiltinValue` gives:
  - **Built-in descriptions:** a value's own `print()`, such as ``"`[A (text-style:) changer]`"`` (a composed changer gives its first name), ``"`[A (print:) command]`"``, ``"`[A lambda]`"``, ``"`[the num datatype]`"`` and ``"`[a custom macro (with num-type _a and str-type _b)]`"``. Verbatim shows the backticks.
  - **Colours:** `<tw-colour style='background-color:rgba(230,25,25,1);'></tw-colour>`.
  - **Datamaps:** ``<table class=datamap><tr><td>`a`</td><td>`1`</td></tr>…</table>``.
  - **Collections and code hooks:** arrays and datasets joined with commas, a dataset in the order it was made, and a code hook's code.
- **`(verbatim-source: Any)`** is `{ verbatim:true, source: printBuiltinValue(toSource(val)) }`.
- **`(collapse:)`** is `d.attr.push({ collapsing: true })`, and `collapse()` in `ts/utils/renderutils.ts` treats "`tw-collapsed,[collapsing=true]`" alike. Measured:
  - Runs of whitespace become one space, and the ends are trimmed: `x (collapse:)[ a ] y` is `x a y`.
  - Printed output inside keeps its whitespace: `(collapse:)[a  (print: "b    c")  d]` is `a b    c d`.
  - A print the changer is attached to collapses: `(collapse:)(print: "a   b")` is `a b`.
  - `(enchant:)` and `(change:)` collapse their target.
  - `<br>` survives.
  - `(collapse: 1)` errors and the hook renders uncollapsed.

## Design

1. **Display source** lives in `Runtime/DisplaySource.cs`, a walker separate from `HarloweValue.ToSource`.
   - **Why separate:** `ToSource` is the save format, which must round-trip exactly. It writes `(rgb:…)` and keeps alpha, where 3.3.9's form drops alpha from named colours. Saves are pinned to `HarloweProfile.SaveFormat`, so the display form leaves them alone.
   - **Strings and datamap names** go through a `JSON.stringify`-style escaper: `\"`, `\\`, `\b`, `\f`, `\n`, `\r`, `\t`, other controls below U+0020 as `\u00xx`, and lone surrogates as `\udxxx`.
   - **Numbers** print as JavaScript does, and non-finite ones as `null`.
   - **Collections** use the save path's orderings (`Datasets.SpreadOrder` and the datamap order).
   - **Colours** follow `Colour.toSource`'s predicates exactly:
     - `transparent` when alpha is 0.
     - `white` when l is 1 and s is 0; `black` when l is 0 and s is 0.
     - `gray` when l is in [0.5, 0.5334) and s is 0.
     - A hue from the ten-name table when l is 0.5 and s is in [0.8, 0.804), so `aqua` comes out as `cyan` and `fuchsia` as `magenta`.
     - Otherwise `(hsl:h,s,l[,a])` from `ColourValue.ToHsl`, whose gray hue of 0 matches 3.3.9. 4.0's `RGBtoHSL` starts gray hues at `NaN`.
   - **Hook names** nested in a changer's or command's arguments use their save source, `?a`, which is the same text.
   - **Typed variables and custom macros** are walked here too, parameters, body and `(partial:)`'s filled arguments included, so `(partial: "text-colour", red)` shows `red`.
   - **A command a custom macro made** (`CommandKind.Hook`) has no display form here. It's an in-prose error, and a divergence, where reference prints the call.
   - **Depth and work:** past `ToSource`'s depth cap the walk errors, and the output is charged to the render's work budget.
2. **Changers remember their calls.** `Changer` gains an internal list of calls, each a canonical name with its argument values.
   - The evaluator records a call where it stamps `Source`, before and independently of the save-source check, so a changer holding `1e400` still has a display form.
   - `Changer.Compose` joins the lists itself, so every compose site keeps them.
   - `FromBakedConditional` records `else` or `elseif` with the computed boolean, as reference's ``new Changer(`else`, [section.stackTop.lastHookShown === false])`` does, while `Source` keeps `(if:…)` for saves.
   - Arguments are recorded as reference stores them: insensitive names for `(text-style:)`, `(transition:)`, `(transition-depart:)`, `(transition-arrive:)` and `(hook:)` (``new Changer(`text-style`, styleNames.map(insensitiveName))``), and `(live:)` without a 0 delay.
   - `DisplaySource` falls back to `Source` for a changer without calls.
3. **Canonical names.** These go into the two tables that exist; no third is added.
   - `MacroNames.CanonicalChangerName` gains the groups it lacks, such as `link` for `link-replace`, `link-reveal` for `link-append` and `verbatim` for `v6m`.
   - `BuiltinCommands` gains `verbatim-print`/`v6m-print` and `verbatim-source`/`v6m-source` as `CommandRole.Takes` commands. Aliases map to their main name, so a command keeps the canonical `BuiltinName`, and `(v6m-print: "a") is (verbatim-print: "a")`.
   - `(link-goto:)` records whether it was given one argument, so `(link-goto: "a")` prints as `(link-goto:"a")`.
4. **Lambda source.** `LambdaNode` gains `Source`: the trimmed passage text from the lambda's first token to the token after it.
   - The start is taken before `ParseBinary`'s `ParseUnary`, which parses a lambda's parameter before the keyword shows up.
   - A trailing 4.0 `--` comment stays in, since a comment also removes the token after it.
   - Without passage text, `MarkupPrinter` prints it.
5. **Hook source.** `HookNode` gains `Source`, the text between its brackets.
   - The body parser slices it from token positions, with an empty hook giving `""` rather than null.
   - An unclosed hook such as `[=` gets its contents in a post-pass with no token positions, so its `Source` stays null and `MarkupPrinter` prints the children instead.
   - `CaptureOutput` passes the hook's text to the custom command's `CodeHookValue`, so a command keeps its source as written. 3.3.9 shows a custom command under `(verbatim:)` with its brackets: `[''x'']`.
6. **Printed form.** `PrintedText.Of(value)` returns `printBuiltinValue`'s string for each kind, written on its own rather than through `ToHarloweString`:
   - Datamaps and datasets in the order they were made.
   - Backticked descriptions as measured, a changer's using its first call's canonical name.
   - Colours as `<tw-colour style='background-color:rgba(r,g,b,a);'></tw-colour>`.
   - The same depth cap and work budget as the display source.
7. **The macros**, in `Runtime/Macros/SourceMacros.cs`:
   - `SourceMacro` returns the display source as a string.
   - `VerbatimMacro` makes a changer whose patch sets `HookDescriptor.Verbatim`, and `CollapseMacro` one that sets `HookDescriptor.Collapses`. Both are exposed on `Changer` as properties, like `Live`.
   - `VerbatimPrintMacro` and `VerbatimSourceMacro` make builtin commands. Run in prose, they print `PrintedText.Of(value)` or the display source as plain text, and they take attached changers.
8. **Views of a hook.** Rather than wrapping each callback handed to `Changer.Apply`, the renderer gives that path different children: `ViewChildren` in `BodyRenderer`.
   - **What changes:** with `(verbatim:)`, the children become one plain text node holding `HookNode.Source`, or nothing for an empty hook. With `(collapse:)`, they're wrapped in a `CollapsedNode`, which renders exactly as `{…}` written inside the hook would: `BeginSpan`, `_collapseDepth` raised, `UsesCollapsedWhitespace` set, and a local tree that collapses and replays on a plain sink. With both, the text sits inside the span.
   - **Every path:** every render path copies a hook's children, so the views reach `(for:)`, revisions, clicks, `(after:)`/`(live:)` renders and a hidden hook armed by a click. Each already handles `{…}` inside a hook.
   - **Later renders don't collapse by the hook's own `(collapse:)`.** Measured on 3.3.9, `(collapse:) + (link: "go")[a   b]`, `(collapse:) + (after: 100ms)[a   b]` and `|t>[t](collapse:) + (click: ?t)[a   b]` all keep `a   b`, because reference collapses `[collapsing=true]` elements as the passage ends and a later render looks at the hook's parents alone. So the collapse view is left off for an interaction or `(live:)` path, while a `(collapse:)` written inside a later render still collapses. A hook hidden by a false condition or `(hidden:)` with `(collapse:)`, and one a `(collapse:)` on `(show:)` reveals, collapse when revealed while the passage renders.
   - **Hidden hooks stay as written.** A hook that `(hidden:)` or a false condition plants keeps its own children, because reference stores the source without `(verbatim:)`, so `(show:)` renders it as usual.
   - **Not printed output:** the verbatim text isn't printed output, so `(verbatim:) + (collapse:)[a   b]` collapses to `a b`, as measured. `{(verbatim:)[a   b]}` throws in 3.3.9; here it collapses.
   - **Newlines:** prose newlines already reach hosts as `"\n"` text, so verbatim newlines need no special handling.
9. **Commands.**
   - **`(verbatim:)` on `(print:)`** runs `(verbatim-print:)` on the same value, which writes `PrintedText.Of(value)` as literal text through `BeginPrintedOutput`, so `{a   (verbatim:)(print: "b    c")   d}` keeps `b    c`, as measured.
   - **`(verbatim:)` on `(display:)`** writes the passage's `RawBody`, once `FindPassage` finds it; otherwise `(display:)` runs and reports the missing passage.
   - **`(verbatim:)` on a custom command** shows its hook's bracketed source.
   - **`(verbatim:)` and `(collapse:)` on `(show:)`** show the revealed hook as written, or collapsed while the passage renders, as in 3.3.9, through `HiddenHookContent.RenderView`. A hook a link reveals later doesn't collapse.
   - **`(collapse:)` on a command** renders it in a `CollapsedNode`, with `BeginPrintedOutput` off on that renderer while the command runs, the call `InvokeBuiltin` makes included, because reference marks the `<tw-expression>` itself `[collapsing=true]`, so the command's own printed text collapses. A command an interaction shows later doesn't collapse, as in 3.3.9, and a collapsing command inside a later render is collapsed by that render's own hook.
   - **Printed markup is where the print is written.** Review found, and 3.3.9 measured, that a hook in markup printed inside a collapsing span collapses where it lands, at any depth: `|t>[old]{(print: "(replace: ?t)[a   b]")}` is `a b` there, which this engine got wrong before. So the renderers made for printed markup, a printed code hook or a displayed passage start inside the span whenever their parent is, through `BodyRenderer.InsideCollapse` and, for `(display:)`, `MacroContext.RendersInsideCollapse`. Custom macro bodies and hidden hooks revealed from elsewhere don't, as measured.
   - **Deferred:** `(collapse:)` through `(enchant:)` and `(change:)`, which needs collapsing to run after the enchantment pass and a decision for `?page`. Measured to collapse their target in 3.3.9; divergence #48.
10. **Profiles.**
    - **HSL rounding (found here):** 3.3.9 truncates each HSL-to-RGB component, so `(hsl: 0, 0.8, 0.5)'s r` is 229 there and 230 here, as 4.0's `HSLToRGB` rounds. That's a reference bugfix between majors, kept under every profile, and recorded as a Non-switch row in `COMPATIBILITY.md`.
    - **`(align:)`'s source:** 3.3.9 prints its CSS object as JSON, which isn't Harlowe; 4.0 prints the argument. Every profile takes 4.0's form, as another Non-switch.
    - **`toCSSString` and `RGBtoHSL`:** 4.0 writes `rgba(230, 25, 25, 1)` where 3.3.9 writes `rgba(230,25,25,1);`. 4.0 also computes saturation as `(maxVal - l) / min(l, 1 - l)` where 3.3.9 uses `d / (2 - max - min)` or `d / (max + min)`, which differ in float tails: `#abc` shows `0.25000000000000017` in 3.3.9. Neither is a fix, so `ColourValue.ToHsl` and `PrintedText` take 3.3.9's forms under every profile, and the 4.0 profile's difference is divergence #50.
11. **Out of scope, both in `TODO.md`:** two parse gaps that predate this slice and show in the bench.
    - `(verbatim:)[a (b: c]`: an unclosed macro inside a hook takes the hook's `]`.
    - `each _x where _x is 1`: `ParseEachLambda` takes no clause.

## Tests

- **`SourceMacroTests`:**
  - Each kind as measured, nested values included.
  - Aliases print their canonical names.
  - Normalized arguments: `(text-style: "Upside-Down")` and `(live: 0)`.
  - `(link-goto:)` with one argument and with two.
  - Lambdas keep their spacing.
  - Every colour predicate: `grey` → `gray`, `aqua` → `cyan`, `fuchsia` → `magenta`, a mid gray, alpha dropped and kept.
  - Infinity as `null`.
  - Hook names, typed variables and custom commands refused.
  - `(v6m-print: "a") is (verbatim-print: "a")`.
  - The depth cap and the budget.
  - A colour with alpha still saves exactly.
- **`VerbatimMacroTests`:**
  - Hooks show as written, empty and unclosed hooks included.
  - Composed with `(hidden:)`, `(live:)`, `(link:)`, `(click:)`, `(for:)` and a style.
  - Attached to `(print:)` of a string, colour, datamap, changer and lambda, to `(display:)`, and to a custom command.
  - `(verbatim-print:)` for each kind, and `(verbatim-source:)`.
  - Inside `{…}`.
  - Stored and printed twice.
- **`CollapseMacroTests`:**
  - The measured cases, through a plain sink and a render tree.
  - Composed with `(for:)`, `(click:)` and `(live:)`.
  - `(collapse:)(v6m-print: "a   b")` inside `{…}`.
- **Bench:** a `source` set in the macros suite, 337 snippets recorded on real 3.3.9, a `clicks4` set of 28 click cases and a `live6` set of 5 timed ones, for collapsing and verbatim hooks rendered later.
  - **Left out:**
    - The two that throw inside 3.3.9.
    - One holding raw control characters, which 3.3.9 errors on and the tokenizer accepts.
    - The ones using macros we don't have: `(lch:)`, `(gradient:)`, `(p:)`, `(css:)`, `(link-reveal-goto:)` and `(cycling-link:)`.
    - A `(link:)` inside `(collapse:)`, since the probe never marks a `(link:)` changer's link, collapsed or not.
  - **Bold cases rewritten:** three cases that combined `(text-style: "bold")` now use `(text-colour:)`, because the recorder doesn't mark CSS bold and the probe does.
  - **Expected to differ (nine):**
    - The three `(hsl:)` sources.
    - `(align:)`.
    - `"back\slash"`, where the tokenizer keeps the backslash.
    - The two parse gaps above.
    - The two `(enchant:)`/`(change:)` collapses.

## Docs

- `CHANGELOG.md`, under Added.
- `ARCHITECTURE.md`: display source next to save source.
- `README.md` rows.
- `MACRO-DIVERGENCES.md`: `(collapse:)` through `(enchant:)` and `(change:)`, a custom command's source, and the 4.0 profile's `toCSSString`.
- `COMPATIBILITY.md`: Non-switch rows for HSL rounding and `(align:)`'s source.
- `TODO.md`:
  - Drop `(startcase:)`, which neither 3.3.9 nor reference registers.
  - Drop the `(source:)` family.
  - Add the deferred collapse and the two parse gaps.
- `CLAUDE.md`: the test count.
