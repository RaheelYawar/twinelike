# `(box:)`

Plan, 2026-11-30, revised after Gemini 4 Neon's review, and built 2026-12-01 as planned. Measured afterwards, all 65 of the bench's `(box:)` snippets match real 3.3.9, and so does the one reference spec check that uses it. The first slice of an overnight run. `(float-box:)` and `(button:)` follow, reusing the sizing-line parser and the style shape settled here.

## Why

`(box:)` is the most-used macro we lack: 27 of the 156 public Harlowe 3.3 stories the test bench surveyed call it. It stops egg.exe at its first passage, Files-005 calls it 6 times, and Sand-dancer uses it too. Today it's an unknown macro, so each call shows an error.

## How reference does it

From the 3.3.9 build (`macrolib/stylechangers` in `harlowe-3.3.9/format.js`), with measurements on it in Chromium. The 4.0 branch's `ts/macrolib/stylechangers.ts` (the ``for (const name of [`box`,`float-box`])`` loop) differs in the height, which takes a Measurement there, and in `overflow-y`, which there is a callback that keeps a 4.0 `(scrollbar:)` setting.

- The signature is `[String, optional(positiveInteger)]`, checked before the sizing line, so `(box: "XX", 0)` errors about the 0. `positiveInteger` passes a number that isn't NaN, is at least 1, and whose JavaScript string has no `.`. So `2.5`, `0`, `-0`, `-1` and `1.5e21` (`"1.5e+21"`) fail, and `1e21` and Infinity pass.
- The string is a *sizing line*. `geomStringRegExp = /^(=*)([^=]+)=*$/` must match it, and a line longer than one character must contain `=`. Otherwise: ``The (box:) macro requires a sizing line("==X==", "==X", "=XXXX=" etc.) be provided, not "…".`` So `"XX"`, `""`, `"="`, `"X=X"` and `"=X=\n"` are errors, and `"X"`, `" "` and `"\n"` are full width. Lengths are JavaScript's, in UTF-16 code units, so `"😀"` errors and `"=😀="` is a quarter margin and half width.
- `geomParse` gives `marginLeft = left.length/length*100` and `size = inner.length/length*100`, where `left` is the leading run of `=` and `inner` the box characters. The trailing `=` only count toward `length`.
- The hook gets `display:block`, `width` and `max-width` of `size%`, `margin-left` of `marginLeft%` and `overflow-y:auto`, and with a height `n`, `height` of `1.5*n+2` em. A tick later it gets `padding:1em`, unless it already has padding, because 3.3.9 applies function-valued styles in a `setTimeout`. Measured: `"==X"` is `width: 33.3333%; margin-left: 66.6667%` as Chrome prints them, a height of 1 is `3.5em` and 3 is `6.5em`, `1e21` writes `1.5e+21em`, which the browser clamps, and Infinity writes CSS the browser drops, leaving no height.
- An erroring `(box:)` still renders its hook, unattached it errors, and `(print:)` shows `[A (box:) changer]`.
- `(enchant: ?passage, (box: …))` wraps the passage in the box, and also zeroes the story's 20% side padding, so the box is measured against the window.

## Design

1. **`SizingLine`**, a new internal helper in `Runtime/Macros/`. `TryParse(string, out double marginLeftPercent, out double sizePercent)` applies the regex and the one-character rule. It counts `string.Length`, UTF-16 code units, as JavaScript does, not code points as most string macros here do. The regex ends in `\z`, not `$`, because .NET's `$` also matches before a final newline and would accept `"=X=\n"`. The percentages are computed in reference's order, so the doubles match bit for bit.
2. **`StyleSpec` gains `BoxSpec Box`**, null unless the layer is a box. `BoxSpec` is a new immutable class with `double WidthPercent`, `double MarginLeftPercent` (both percentages of the container's width: the passage, or the hook around it) and `int? HeightLines` (null to fit the text), set by its constructor, with value equality. A box can't be half set, and `Clone` can share it. `Box` takes part in `IsEmpty`, `Equals`, `GetHashCode` and `Clone`. Its docs say what a box implies: a block, 1em of padding, and a vertical scroll bar when the text is taller than the box. Hosts map lines to their own line height. The next slices add `FloatBoxSpec FloatBox` (window-relative position and size) and `ButtonSpec Button` the same way, so no host reading `Box` sees another macro's layout.
3. **`BoxMacro`**, registered as `box`, takes one or two arguments and checks them in 3.3.9's order: a string first, then a height passing the `positiveInteger` test above (number formatting through `HarloweValue.FormatNumber`, which prints as JavaScript does), then the sizing line. A failure is an in-prose error, and the hook still renders. A height past `int.MaxValue` becomes `int.MaxValue`, and Infinity no height, which is what a browser makes of the CSS 3.3.9 writes for them, so no error and no divergence.
4. **`HtmlRenderOutput`**: `TagsFor` counts `Box` as a value field, and `BuildSpanTag` writes, through `AppendCss`, `display: block; width: …%; max-width: …%; margin-left: …%; overflow-y: auto;`, then `height: …em` when there's a height, then `padding: 1em;`. Numbers go through `HarloweValue.FormatNumber`, so they're invariant and JavaScript-shaped.
5. **Profiles.** No switch: the 4.0 side needs Measurements, which aren't implemented, so a 4.0 story gets the 3.3.9 reading, as with `(text-size:)`. Row 10's "Ours" becomes "V3 for `(text-size:)` and `(box:)`", and the macro's docstring says the same.

Three things stay as they are, and get recorded:

- **Composed changers nest layers.** Every changer here is its own `StyleSpec` layer, where reference applies a composition's styles to one element, the later winning. So `(box: "==X", 2)+(box: "X")` is a full-width box inside a third-width one here, where 3.3.9 shows one full-width box 2 lines tall. In `HtmlRenderOutput` a background never fills a box it's composed with: `(box: "=XX=")+(bg: blue)` colours only behind the text, and `(bg: blue)+(box: "=XX=")` wraps the box in an inline span that paints nothing behind it. And `(box:)` combined with `(align:)` nests two blocks. Merging a composition's layers is a change to every styling changer, so it goes in `TODO.md` rather than this slice.
- **Changer equality is structural**, as for every style changer, so `(box: "=XX=") is (box: "==XXXX==")` is true here and false in reference, which compares macro names and arguments. That's a new `MACRO-DIVERGENCES.md` entry, #46, since it's user-visible and not yet recorded. The bench leaves that case out.
- **The story's side padding** isn't modelled for `?passage`. A host decides what the passage's box is measured against.

## Tests

- **`BoxMacroTests`:**
  - The documented examples, and the margin and width for `"X"`, `"=XX="`, `"==X"`, `"XXX="`, `"=XxxxXxxxXxxxX="`, `" "`, `"\n"`, `"=X\n"`, `"= ="` and `"=😀="`.
  - Each invalid line: `"XX"`, `""`, `"="`, `"=="`, `"X=X"`, `"=X=X="`, `"=X=\n"` and `"😀"`.
  - Heights 1, 3, `3.0`, `2147483647`, `2147483648` (clamped), `1e21`, Infinity (none), and `2.5`, 0, `-0`, -1, `-Infinity`, NaN, `1.5e21`, a string and a boolean (errors). Also `(box: "XX", 0)` errors about the height, and a non-string first argument and wrong argument counts error too.
  - An erroring box still renders its hook, an unattached one errors, and `(print:)` shows `[A (box:) changer]`.
  - Composition with `(text-colour:)`, `(text-style: "none")` either side of it, and `(if: false)+(box:)` (no style pushed). A box stored in a variable, one attached to a link, a command and a `(link:)` label, and `(enchant: ?passage, …)` and `(enchant: ?h, …)`.
  - `is` both ways, and a save round trip of a stored two-argument box.
- **`HtmlRenderOutputTests`:** the CSS for a box alone, with a height (1 is `3.5em`, 2 is `5em`), folded with `Bold`, with third-width percentages printed as JavaScript prints them, and under a comma-decimal culture.
- **`StyleSpecTests`:** a reflection test that setting any one public field (adding to `Effects`, which is read-only) makes a spec non-empty, unequal to a default one and differently hashed, and that its `Clone` is equal with the same hash. `BoxSpec` equality gets its own tests.
- **Bench:** a `box` set in the macros suite, 65 snippets measured on real 3.3.9: the argument cases, attachment forms, composition and `is`. It compares text and errors, so it checks validation and attachment, and the layout numbers rest on the unit tests. `(enchant: ?passage, …)` stays out because it wraps the `tw-passage` the recorder looks for, and `(css:)` because we don't have it yet.

## Docs

- `CHANGELOG.md` (under Added, with a note for hosts on `StyleSpec.Box`).
- `ARCHITECTURE.md` (the semantic-style paragraph and the file map).
- `COMPATIBILITY.md` row 10.
- `MACRO-DIVERGENCES.md` #46 and its Counts summary, and the active count in `CLAUDE.md` and `TODO.md`, where it's stale at 21.
- `TODO.md`: merging a composed changer's style layers.
- The test count in `CLAUDE.md`.
- `tools/cases/suites.json`, the new `box` case files and `tools/cases/expected.json`.

This plan moves to `docs/plans/` when the slice lands.
