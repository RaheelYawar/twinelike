# `(float-box:)` and `(button:)`

Plan, 2026-12-01, revised after Gemini 4 Neon's review, and built the same day as planned. Measured afterwards, all 60 of the bench's `(float-box:)` and `(button:)` snippets match real 3.3.9, and two more reference spec checks pass. The second slice of an overnight run, after `(box:)` (`docs/plans/BOX-PLAN.md`). Both macros take `(box:)`'s sizing lines, through the `SizingLine` helper it added, and reach hosts the way it does, as an immutable layout object on `StyleSpec`.

## Why

`(button:)` blocks Lamplight, and it's reference's way to make a passage's exit links look like the choices of other interactive fiction engines. `(float-box:)` is `(box:)`'s sibling, sharing its code in reference: a panel fixed to the window, for status readouts and asides. Today both are unknown macros, so each call shows an error.

## How reference does it

From the 3.3.9 build (`macrolib/stylechangers` in `harlowe-3.3.9/format.js`), with measurements on it in Chromium. The 4.0 branch (`ts/macrolib/stylechangers.ts`) is the same apart from `overflow-y`, which there keeps a 4.0 `(scrollbar:)` setting, and a `|| undefined` on the float box's background.

**`(float-box: String, String)`** runs the same body as `(box:)`, in the ``for (const name of [`box`,`float-box`])`` loop:

- Its type signature is `[String, String]`, checked first, so `(float-box: "XX", 3)` errors about the 3. Then both strings must be sizing lines, with the same rule as `(box:)`, and the error names the first bad one: ``The (float-box:) macro requires a sizing line("==X==", "==X", "=XXXX=" etc.) be provided, not "…".``
- The first line gives `left` and `width` as percentages of the window's width (`vw`), the second `top` and `height` as percentages of its height (`vh`).
- The hook gets `display:block`, `width` and `max-width`, `left`, `overflow-y:auto`, `height`, `position:fixed` and `top`. A tick later it gets `padding:1em`, unless it already has padding, and a background colour from `parentColours`. That walks up from the hook itself to the first background that isn't transparent (``/^\w+a\(.+?,\s*0\s*\)$|^transparent$/``), and falls back to black, so the panel hides the text behind it.
- Measured: `(float-box: "X====","Y====")` is `width: 20vw; left: 0vw; height: 20vh; top: 0vh`, `(float-box: "=XXX=","======Y")` is `width: 60vw; left: 20vw; height: 14.2857vh; top: 85.7143vh`, and inside `(bg: blue)[…]` its background is blue.

**`(button: [String])`**:

- With no string it's full width. A string must be a sizing line, the same rule again: ``The string given to (button:) should be a sizing line ("==X==", "==X", "=XXXX=" etc.), not "…".`` An empty string fails too.
- It puts the class `enchantment-button` in the changer's attributes and, in its styles, `margin-left` (only when there's a line) then `width`, the line's share or `100%`.
- Harlowe's stylesheet does the rest. `.enchantment-button` is `display:block`, and a link inside one, or a link that is one, gets `border-radius:16px; border-style:solid; border-width:2px; text-align:center; padding:0px 8px; display:block`. The border sets no colour, so it takes the link's.
- Measured: `(button:)[[b]]` puts the class on the expression around the link, and the link inside is the button. `(link: "go", (button:))` puts it on the link itself. On a hook without links, the hook is a full-width block and nothing looks like a button.
- `(text-style: "none")` clears a changer's styles but not its attributes, so `(button: "=XXX=")+(text-style: "none")` is still a button, at full width.

## Design

1. **`FloatBoxSpec`**, an immutable class like `BoxSpec`, on a new `StyleSpec.FloatBox`, constructed as `FloatBoxSpec(double leftPercent, double topPercent, double widthPercent, double heightPercent)`, the order of a host's rectangle. Left and width are percentages of the window's width, top and height of its height. Its docs say what a float box implies: fixed to the window, so it doesn't scroll with the page, 1em of padding, a vertical scroll bar when its text is taller, and an opaque background, the first non-transparent one from the layer outward, else black.
2. **`ButtonSpec`**, an immutable class on `StyleSpec.Button`, constructed as `ButtonSpec(double widthPercent, double? marginLeftPercent)`, as `BoxSpec` puts size first. Width is 100 and the margin null with no sizing line. Null means no line was given: a host treats it as no margin, and the distinction keeps `(button: "X") is (button:)` false as in reference. Its docs give the contract in `IRenderOutput` terms: inside a `PushStyle` layer carrying `Button`, draw each `Link`, each `BeginLink`/`EndLink` bracket and each click `BeginInteractive`/`EndInteractive` region as a button, a block of the layer's width with centred text and a rounded border in the link's colour. Plain text inside the layer isn't a button. They also note the one case where the layer lands inside the region, below.
3. **`FloatBoxMacro`** and **`ButtonMacro`**, registered as `float-box` and `button`, check arguments in 3.3.9's order, types first, then the sizing lines, and return `Changer.FromStyle`. `(box:)` and `(float-box:)` stay separate classes sharing `SizingLine`, since their arguments and spec types differ. `SizingLine`'s docs name all three macros.
4. **`HtmlRenderOutput`** writes reference's declarations, in its order:
   - A float box gets `display: block; width: …vw; max-width: …vw; left: …vw; overflow-y: auto; height: …vh; position: fixed; top: …vh; padding: 1em; background-color: …;`.
     - The background is the layer's own `BackgroundColor` if it isn't transparent, which `BuildSpanTag` has already written, so nothing more. Otherwise it's the nearest enclosing layer's non-transparent one, else `#000`, parentColours' fallback, since the adapter can't see the host page's background.
     - The adapter keeps a stack of the nearest non-transparent background, pushed and popped in step with its open tags, empty specs included, so a popped `(bg:)` never reaches a later sibling.
     - Transparent means reference's pattern, case-insensitively, which covers `(bg: transparent)`'s `rgba(0, 0, 0, 0)` and zero-alpha `(rgba:)`/`(hsla:)` colours.
     - A colour copied from an enclosing layer is attribute-escaped like any author value.
   - A button gets `class="enchantment-button"` and `display: block; margin-left: …%; width: …%;`, with no `margin-left` when it's null. The inline `display: block` is an addition, so the width applies on a page without Harlowe's stylesheet.
     - The border and centring belong to the links inside, which the adapter doesn't draw: passage links pass through to the inner output as `Link` events, and click regions are `<a data-interaction="Click">`, while hover regions are anchors too and aren't buttons. The docs give the rules a page needs: `.enchantment-button a[data-interaction="Click"]`, its own passage links inside `.enchantment-button`, and an anchor holding a `.enchantment-button` for the one-shot `(change:)` case below.
     - `ARCHITECTURE.md`'s adapter paragraph, which says value fields become one `<span style="…">`, gains the class.
5. **Both profiles** take the same reading, since 3.3.9 and 4.0 agree on everything implemented here.

These stay as they are, and get recorded:

- **`(text-style: "none")` clears a button here.** Our changers have no attribute channel apart from `StyleSpec`, so it clears the whole `Button`, where 3.3.9 keeps a full-width button. That's a new `MACRO-DIVERGENCES.md` entry, #47.
- **A one-shot `(change: ?link, (button:))` on a `(link:)` label** puts the `Button` layer inside the click region, because `(change:)` runs during the render, before `InteractionPass` wraps the label. `(enchant: ?link, …)` runs after it and puts the layer outside. The `ButtonSpec` docs say a `Button` layer holding a click region's whole label makes that region a button, and a test pins the order.
- **Composed changers still nest layers**, so `(float-box:)+(bg:)` and `(button:)+(button:)` nest, as the `TODO.md` entry from `(box:)` says, which gains these examples.
- **Changer equality stays structural** (divergence #46), so `(button: "X") is (button: " ")` is true here.

## Tests

- **`FloatBoxMacroTests`:**
  - The documented examples and the measured ones, sevenths included, and UTF-16 lines (`"=😀="`, `"😀"`).
  - Each bad line, with the error naming the first. `(float-box: "XX", 3)` errors about the 3, plus wrong types and argument counts. An erroring float box still renders its hook.
  - Unattached, `(print:)`, stored in a variable, `(if: false)+…`, `(text-style: "none")` either side, composition with `(text-colour:)`, and a link, a command and a `(link:)` label.
  - `(enchant: ?passage, …)` and `(enchant: ?h, …)`, `is`, and a save round trip.
- **`ButtonMacroTests`:**
  - No line, `"=XXX="`, `"X"`, `" "` and `"=😀="`. Each bad line, `""` and `"😀"`, plus wrong types and argument counts, and an erroring button still renders its link.
  - On a link, a command, a `(link-goto:)` and a `(link:)` label (with the event order a host sees), and on a hook with and without links.
  - `(enchant: ?link, …)` over passage links and over a `(link:)`, and `(change: ?link, …)` pinning its inside-the-region order.
  - Unattached, `(print:)`, stored in a variable, `(if: false)+…`, and `(text-style: "none")` either side (pinning #47).
  - `is` both ways, including `(button: "X") is (button:)` being false, and save round trips of `(button:)` (margin still null) and `(button: "=XXX=")`.
- **`HtmlRenderOutputTests`:**
  - Each spec's CSS and the button's class, with margins null, 0 and non-zero, and both under a comma-decimal culture and folded with `Bold`.
  - The float box's background: its own, an enclosing one, a transparent enclosing one skipped, a popped one not leaking to a sibling, none (`#000`), and an author colour escaped.
  - `(link: "go", (button:))` end to end.
- **`StyleSpecTests`:** the reflection test learns the two new types, and each spec's equality gets its own tests.
- **Bench:** `float-box` and `button` sets in the macros suite, recorded on real 3.3.9. They compare text and errors, so they check validation and attachment. `(enchant: ?passage, …)` stays out, since it wraps the `tw-passage` the recorder looks for, and so do `is` cases that hit divergence #46.

## Docs

- `CHANGELOG.md` (under Added, with notes for hosts).
- `ARCHITECTURE.md` (the semantic-style paragraph, the `HtmlRenderOutput` paragraph and the file map).
- `MACRO-DIVERGENCES.md` #47 and its Counts summary, and the active count in `CLAUDE.md` and `TODO.md`.
- `TODO.md`'s composed-changer entry.
- `README.md`'s feature table.
- The test count in `CLAUDE.md`.
- `tools/cases/suites.json`, the new case files and `tools/cases/expected.json`.

This plan moves to `docs/plans/` when the slice lands.
