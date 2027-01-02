# Twinelike

[![CI](https://github.com/RaheelYawar/twinelike/actions/workflows/ci.yml/badge.svg)](https://github.com/RaheelYawar/twinelike/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Twinelike.svg)](https://www.nuget.org/packages/Twinelike/)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](https://github.com/RaheelYawar/twinelike/blob/main/LICENSE)

A C# library for parsing and running [Twine/Harlowe](https://twinery.org/) interactive fiction, designed to embed inside game engines — Unity, Godot, anything that runs .NET, Mono, or IL2CPP.

It accepts Twine 2 HTML exports and Twee 3 source, parses the full Harlowe markup language, evaluates author-written macros at runtime, and surfaces rendered content through an engine-agnostic `IRenderOutput` interface — plain text, navigation links, semantic styles, and interactive regions. Implement that interface against your engine's text renderer (TextMeshPro, RichTextLabel, raw HTML, plain console) and you have a working interactive story.

**Status:** Targets `netstandard2.0`, which Unity 2018.1+, Godot 3 & 4, .NET Framework 4.6.1+, .NET 5+, Mono, and Xamarin can all load. It's tested on .NET 10, .NET Framework 4.8 and a Windows Unity IL2CPP player, and [`TODO.md`](https://github.com/RaheelYawar/twinelike/blob/main/TODO.md) has what each engine still needs. Tracks Harlowe 3.3.9 semantics, audited against the 4.0 development branch; when 4.0 ships, a story keeps the semantics of the major version it declares (see `COMPATIBILITY.md`).

---

## Quick start

```csharp
using Harlowe;
using Harlowe.Runtime;
using Harlowe.Twee; // only needed if you're loading Twee 3 source

// Load a Twine 2 HTML export, or use new TweeReader().Read(tweeText) instead.
var story = new HarloweStory(File.ReadAllText("story.html"));

// Wrap it in a session — this is the stateful object you drive.
var session = new StorySession(story);

// Render the current passage. Every navigation method returns one of these.
var result = session.Render();

Console.WriteLine(result.Text);
// Output:
//   You stand in a clearing. There is a path north.

// The player clicked a link in your UI; advance.
var next = session.Goto("Forest");

// Or, they clicked an interactive region — pass the id back:
var after = session.DispatchEvent(regionIdFromYourUi);

// Every frame, move the story's clock on. (live:), (after:), (event:) and
// `time` only advance here. A non-null result means a timed hook changed the page.
var ticked = session.Tick(deltaMilliseconds);
if (ticked != null) Redraw(ticked);

// Roll back to the previous passage:
if (session.Undo()) {
  session.Render();
}

// Enable back and forward buttons. Reading these changes nothing.
backButton.Enabled = session.CanUndo;
forwardButton.Enabled = session.CanRedo;

// In a development build, let the story use Harlowe's debug-only macros,
// (mock-visits:) and (mock-turns:). Off by default.
session.DebugMode = true;
```

A story's JavaScript and stylesheet are kept, not run or applied: `story.StoryJavaScript` and `story.StoryStylesheet` hold them, and `HasStoryJavaScript` and `HasStoryStylesheet` say whether there's any, so a host can warn. `HarloweStory.CountStoriesInHtml(html)` says how many stories an HTML file holds: 0 for a page that isn't a Twine story, and more than 1 for an archive, of which the first loads.

`RenderResult` carries the rendered content as both a flat `.Text` string and a list of typed `.Entries` (Text, Link, PushStyle, BeginInteractive, …). Walk the entries in your engine's renderer, or call `result.ReplayTo(output)` to stream them through an adapter implementing the `IRenderOutput` interface below.

Use a session from one thread at a time. Sessions share no mutable state, so separate sessions can run on separate threads, even over one `HarloweStory`, as long as nothing edits that story while they play.

## Engine integration

Implement `IRenderOutput` against whatever your engine uses to display text. The interface is small and frozen, so a new release won't add a member your adapter lacks:

```csharp
public interface IRenderOutput
{
  // Prose text — already entity-decoded, post-macro evaluation.
  void Text(string content);

  // Raw HTML: what the author wrote inline (e.g. <b>hello</b>), plus the
  // structure the library emits itself — <hr> for ---, and <ul>/<ol>/<li>
  // for lists, one tag per event. Pass author HTML through, escape or drop
  // it, but map the structural tags to line breaks and bullets, or list
  // items run together.
  void Html(string rawHtml);

  // A passage navigation link. Wire your UI's click handler to
  // session.Goto(target).
  void Link(string text, string target);

  // An in-prose error (bad expression, type mismatch, unknown macro).
  // The runtime never throws on the render hot path — errors come
  // through this channel instead.
  void Error(string message);

  // Bracketing semantic styles. StyleSpec carries flags (Bold, Italic,
  // Underline, Strikethrough, Superscript), value fields (Color, BackgroundColor,
  // BackgroundImage, BackgroundGradient, FontFamily, FontSize, Opacity, Alignment), layout
  // (Box, FloatBox, Button, ColumnCount and Column), borders, corners and padding,
  // TextIndent, Rotations, what Hover changes, the LinkAction that follows a link
  // besides a click, the raw Css of (css:), and a list of named Effects
  // (Mark, Outline, Shadow, Blur, Shudder, Blink, ...).
  // PushStyle is always paired with a matching PopStyle; nesting is
  // well-formed.
  void PushStyle(StyleSpec style);
  void PopStyle();

  // Bracketing interactive regions. region.Id is opaque — pass it back
  // to session.DispatchEvent() when the user interacts. region.Kind is
  // Click / MouseOver / MouseOut / DoubleClick.
  void BeginInteractive(InteractiveRegion region);
  void EndInteractive();
}
```

New output channels arrive as optional interfaces, so an adapter only receives what it opted into. Implement `ILinkLabelOutput` (`BeginLink(target)`/`EndLink()`) and `result.ReplayTo(output)` delivers a link whose label carries styling, an image or other structure as a bracket around ordinary events. Without it, that link arrives as a plain `Link` with flattened text, or its target's name if it only has HTML such as an image, and still navigates. If you walk `Entries` instead of replaying them, set `session.OutputFeatures = OutputFeatures.LinkLabels` to see the brackets there.

Implement `IControlOutput` (`BeginControl(control)`/`EndControl()`), or set `OutputFeatures.Controls`, to receive text fields, dropdowns, checkboxes and meters. Each `InputControl` says what to draw, and when the player uses one, tell the session:

```csharp
var page = session.EnterText(control.Id, field.Text);   // or SetChecked(id, ticked), ChooseOption(id, index)
if (page != null) Show(page);                           // null: nothing else changed, so leave the field alone
```

Without it, a checkbox or dropdown is a click region, a meter is text, and a text field is an error.

With `OutputFeatures.Dialogs`, a story's `(prompt:)`, `(confirm:)`, `(alert:)` or `(dialog:)` is in `RenderResult.Dialog`, and the story waits for the answer. Draw it over the page, and pass the id of the button the player presses to `DispatchEvent`, which returns the page carried on from there:

```csharp
if (page.Dialog != null) ShowDialog(page.Dialog);   // its Message, Field and Buttons
// …
Show(session.DispatchEvent(button.Id));             // after EnterText(Field.Id, text), if there's a field
```

Without it, the dialog comes as a page of its own, with its buttons as click regions, so every host can play the story.

### Mapping to common engines

The bracketing primitives (`PushStyle`/`PopStyle`, `BeginInteractive`/`EndInteractive`) intentionally line up with how inline-tag rich-text systems already work:

| Engine | `PushStyle` (Bold) | `Link` and `BeginInteractive` | Finding what was clicked |
|---|---|---|---|
| Unity TextMeshPro | `<b>...</b>` | `<link="id">...</link>` | `TMP_TextUtilities.FindIntersectingLink(text, position, camera)` gives an index, or -1, and `text.textInfo.linkInfo[index].GetLinkID()` the id |
| Godot RichTextLabel | `[b]...[/b]` | `[url=id]...[/url]` | the `meta_clicked` signal carries the id |
| HTML / web, through the built-in `HtmlRenderOutput` | `<b>...</b>` | a region is `<a data-region-id="id">...</a>`, and a link goes to your own `Link` | your page's click handler |
| CLI / plain text | ANSI bold | numbered hotkey | manual prompt |

A passage link goes to `session.Goto(target)` and a region to `session.DispatchEvent(region.Id)`, but an engine reports both as one kind of link. So make the id say which it is, and look a target up by number rather than writing a passage name into a tag, since a name can hold quotes or brackets. Story text can hold tags too, so wrap it in `<noparse>` for TextMeshPro and write `[` as `[lb]` in Godot's BBCode.

Regions can nest. Harlowe fires the outermost region of a kind around the point of an event, so a click on an engine's innermost link may need to go to an outer region; `ARCHITECTURE.md`'s output contract gives the rule.

For web/HTML consumers, replay a render through the built-in `HtmlRenderOutput` (`result.ReplayTo(html)`) and it translates styles and regions into HTML tags automatically, leaving only passage links to map.

### A complete minimal adapter

```csharp
public class ConsoleOutput : IRenderOutput
{
  public void Text(string content)             => Console.Write(content);
  public void Html(string rawHtml)             => Console.Write(rawHtml);
  public void Link(string text, string target) => Console.Write($"[{text} -> {target}]");
  public void Error(string message)            => Console.Write($"<<error: {message}>>");

  public void PushStyle(StyleSpec style) {
    if (style.Bold)   Console.Write("\x1b[1m");
    if (style.Italic) Console.Write("\x1b[3m");
  }
  public void PopStyle() => Console.Write("\x1b[0m");

  public void BeginInteractive(InteractiveRegion region) => Console.Write("[");
  public void EndInteractive()                           => Console.Write("]");
}
```

### Reading state and keeping per-turn data

A host can read story variables, and keep its own data for each turn in step with the timeline. Neither is visible to story code, so a story behaves the same whether or not the host uses them.

```csharp
// Read story ($) variables — with or without the $. Values are copies; reads change nothing.
if (session.TryGetVariable("health", out var health))
  hud.SetHealth(health.AsNumber);
foreach (var name in session.GetVariableNames()) { /* … */ }

// Attach your own data to the present turn: any string (plain text, JSON, …).
session.TurnData = textShownThisTurn;

// It travels with its turn: undo shows the earlier turn's data again, a new branch
// after undo discards the abandoned turns' data, and save/load round-trips it.
session.Undo();
var earlier = session.TurnData;
foreach (var turn in session.GetTimeline())  // oldest first, ending with the present
  Console.WriteLine($"{turn.PassageName}: {turn.TurnData}");
```

A save blob is stamped with the lowest format version that can represent it, so a session that never sets turn data writes blobs that builds without the feature can still load.

### Giving stories your own macros

A story can call macros your game adds, for sound, an inventory or a text effect, as it calls Harlowe's:

```csharp
var macros = new HostMacros();

// (play-sound: "bell") or (play-sound: "bell", 0.5)
macros.AddCommand("play-sound", "str, num?", call =>
{
  double volume = call.Values.Count > 1 ? call.Values[1].AsNumber : 1;
  if (!call.IsReplay) audio.Play(call.Values[0].AsString, volume);
});

// (if: (has-item: "rope"))[You climb down.]
macros.AddValue("has-item", "str", call =>
  HarloweValue.OfBool(inventory.Contains(call.Values[0].AsString)));

// (wave: 3)[Hello] arrives as style.HostStyles: the name "wave" and the value 3
macros.AddChanger("wave", "num?");

var session = new StorySession(story) { HostMacros = macros };
```

The second argument lists the values the macro takes, as Harlowe datatypes: `?` marks one that may be left out, `...str`, last in the list, takes any number, and `""` is for a macro that takes none. A call with other values shows an error in the prose, and your code doesn't run.

- **Commands** run where they appear in the prose, so one in a link's hook waits for the click, and one in a variable waits until the variable is shown. Return a value to print it, as `(print:)` would, markup included, or `HarloweValue.OfError` to report a mistake in the story.
- **Undo, redo and loading play a turn again**, commands included. Keep what should follow the story in its own variables, with `call.SetVariable`. For the rest, `call.IsReplay` is true while a turn replays: its documentation says what to skip and what not to.
- **A macro can't move the story.** `Goto`, `Undo`, `LoadGame` and the like throw while one runs, so start a battle or a scene change from the macro, and move on once `Render`, `DispatchEvent` or `Tick` has returned.
- **An exception in your code** comes out of the session method that was running it, and the turn goes back to its start, so call `Render` to play it again.

## Supported Harlowe features

A story keeps the semantics of the Harlowe major it declares. `format-version` selects a compatibility profile at load — so a 3.x story gets 3.x behaviour even where Harlowe 4 changed the language — and a host can override it: `new HarloweStory(html, HarloweProfile.V3)` or `new TweeReader(HarloweProfile.V3)`. `story.GetCompatibilityNotices()` reports anything unusual about the declared version.

✓ shipped &middot; ⚠ partial &middot; ✗ not yet

### Language

| Feature | Status |
|---|---|
| Variables (`$story`, `_temp`) and full expression grammar | ✓ |
| Colour values: `red`, `#a4e`, `(rgb:)`/`(hsl:)`, `+` mixing, `'s r`/`'s h` data names | ✓ |
| Every operator from the Harlowe 3.3.9 precedence table | ✓ |
| Property access (`'s`, `of`, `its`) | ✓ |
| Ordinal indexing (`1st`, `last`, `Nthlast`) and ranges (`2ndto4th`, `1sttolast`); computed positions (`$a's (-1)`, `$a's ("last")`) and arrays of positions (`$a's (a: 1, 3)`, `$a's (range: 2, 3)`) | ✓ |
| Hooks: anonymous `[…]`, `\|name>[…]`, `[…]<name\|`, unclosed `[=` | ✓ |
| Twine links: `[[text->target]]`, `[[text\|target]]`, `[[target<-text]]`, bare `[[name]]`, with markup, variables and images in the label, and targets worked out from markup such as `[[Go->$next]]` | ✓ |
| Inline text styling: `''bold''`, `//italic//`, `~~strike~~`, `^^sup^^`, `*em*`, `**strong**` | ✓ |
| Verbatim text in backticks, horizontal rules (`---`) | ✓ |
| Bulleted and numbered lists (`* item`, `0. item`), sent as `Html` events | ✓ |
| Headings (`# Heading`), alignment (`==>`, `=><=`), columns (`=\|=`), and `\` at a line's end to join lines | ✓ |
| Lambdas: `where`, `via`, `making`, `each` (incl. implicit `it`), also stored in a variable (`(set: $f to via it + 1)`) | ✓ |
| Hook references: `?name`, `?passage`, `?page`, `?link`, `?a + ?b`, `(hooks-named:)`, positions and ranges of them (`?a's 1st`, `?a's 2ndtolast`, `?a's (a: 1, 3)`), and their `chars`, `lines`, `links` and `visited` (`?sidebar` pending) | ✅ |
| `(goto:)` with multi-step undo & redo | ✓ |
| Inline `<html>` passthrough in passage bodies | ✓ |
| Collapsing whitespace: `{…}`, `{=` | ✓ |
| `...` spread of arrays, strings and datatypes (`(a: num, ...num)`; a bare `3 matches ...num` pending) | ⚠ |
| Printed strings and variables render as markup | ✓ |
| String escape sequences (`\n`/`\r`/`\t`/`\\`/`\"`/`\xHH`/`\uHHHH`, etc.; `\u{…}`, `\0` and unknown escapes differ, see `MACRO-DIVERGENCES.md` #55) | ⚠ |
| `when` lambda clause | ✓ |
| `startup`, `header` and `footer` passages | ✓ |

### Macros

| Macro family | Status |
|---|---|
| `(set:)`, `(put:)`, `(move:)`, `(print:)`, `(display:)` — incl. property assignment (`(set: $arr's 1st to 5)`, `'s`/`of` chains, computed accessors, the `random` data name) | ✓ |
| `(unpack:)` — array/datamap destructuring, nested patterns, datatype and typed-variable positions, typed and untyped rest (`...num-type _r`, `..._r`), `(move:)` pattern destinations, string patterns with typed variables | ✓ |
| `(if:)`, `(unless:)`, `(else-if:)`, `(else:)` | ✓ |
| `(random:)`, `(either:)`, `(history:)` | ✓ |
| `(save-game:)`, `(load-game:)`, `(saved-games:)` | ✓ |
| `(undo:)`, `(forget-undos:)`, `(forget-visits:)` | ✓ |
| `(mock-visits:)`, `(mock-turns:)` — in debug mode (`StorySession.DebugMode`) | ✓ |
| `(a:)` / `(array:)`, `(dm:)` / `(datamap:)`, `(ds:)`, `(range:)`, `(text:)`, `(num:)`, `(cond:)` | ✓ |
| `(modulo:)` — an extra of this library, in no Harlowe (use `%`; `MACRO-DIVERGENCES.md` #56) | ✓ |
| `(dm-names:)`, `(dm-values:)`, `(dm-entries:)`, `(passage:)`, `(passages:)` | ✓ |
| `(rgb:)`, `(rgba:)`, `(hsl:)`, `(hsla:)`, `(lch:)`, `(lcha:)`, `(mix:)`, `(complement:)`, `(palette:)` | ✓ |
| `(gradient:)`, `(stripes:)` | ✓ |
| `(sqrt:)`, `(pow:)`, `(exp:)`, `(log:)`, `(log2:)`, `(log10:)`, `(sin:)`, `(cos:)`, `(tan:)` | ✓ |
| `(round:)`, `(min:)`, `(max:)`, `(floor:)`, `(ceil:)`, `(trunc:)`, `(abs:)`, `(sign:)` | ✓ |
| `(uppercase:)`, `(lowercase:)`, `(upperfirst:)`, `(lowerfirst:)`, `(substring:)`, `(words:)`, `(str-reversed:)`, `(str-repeated:)`, `(str-nth:)` | ✓ |
| `(joined:)`, `(plural:)` | ✓ |
| `(split:)`, `(trimmed:)`, `(str-replaced:)`, `(str-find:)`, `(digit-format:)` | ✓ |
| String patterns: `(p:)`, `(p-either:)`, `(p-opt:)`, `(p-many:)`, `(p-not:)`, `(p-before:)`, `(p-not-before:)`, `(p-start:)`, `(p-end:)`, `(p-ins:)` | ✓ |
| `(source:)`, `(verbatim:)`, `(verbatim-print:)`, `(verbatim-source:)` (with `v6m` aliases) | ✓ |
| `(find:)`, `(all-pass:)` / `(pass:)`, `(some-pass:)`, `(none-pass:)`, `(altered:)` | ✓ |
| `(for:)` / `(loop:)`, `(folded:)`, `(rotated-to:)`, `(sorted:)` | ✓ |
| `(dm-altered:)` / `(datamap-altered:)` | ✓ |
| `(subarray:)`, `(reversed:)`, `(shuffled:)`, `(rotated:)`, `(repeated:)`, `(interlaced:)`, `(permutations:)`, `(unique:)`, `(count:)`, `(nth:)` | ✓ |
| `(text-style:)` — full name set incl. mark, outline, shadow, blur, mirror, shudder, blink, fade-in-out, … (variadic, with `"none"` reset) | ✓ |
| `(text-color:)` / `(text-colour:)` / `(color:)` / `(colour:)` | ✓ |
| `(background:)` / `(bg:)` — colour value, gradient, hex string, or image url | ✓ |
| `(font:)`, `(text-size:)` / `(size:)`, `(opacity:)`, `(box:)`, `(float-box:)`, `(button:)` | ✓ |
| `(align:)` | ✓ |
| `(border:)`, `(border-colour:)`, `(border-size:)`, `(corner-radius:)`, `(text-indent:)`, `(text-rotate:)` and its `-x`, `-y` and `-z` | ✓ |
| `(css:)`, as a string for hosts that can use CSS | ✓ |
| `(hover-style:)` | ✓ |
| `(line-style:)`, `(char-style:)`, `(link-style:)`, `(enchant-in:)` | ✓ |
| `(animate:)` | ✓ |
| `(replace:)`, `(append:)`, `(prepend:)`, `(append-with:)`, `(prepend-with:)`, `(replace-with:)` | ✓ |
| `(change:)`, `(enchant:)` — hook-name or string targets, `via`-lambdas | ✓ |
| `(click:)` / `-replace` / `-append` / `-prepend` / `(click-rerun:)` / `(click-goto:)` / `(click-undo:)` | ✓ |
| `(doubleclick-replace:)` and `-append`/`-prepend`/`-goto`/`-undo` variants, `(action:)` | ✓ |
| `(mouseover:)` and `-replace`/`-append`/`-prepend`/`-goto`/`-undo` variants | ✓ |
| `(mouseout:)` and `-replace`/`-append`/`-prepend`/`-goto`/`-undo` variants | ✓ |
| `(link:)`, `(link-replace:)`, `(link-reveal:)`, `(link-append:)`, `(link-repeat:)`, `(link-rerun:)`, `(link-goto:)`, `(link-reveal-goto:)`, `(link-undo:)` | ✓ |
| `(cycling-link:)`, `(seq-link:)` / `(sequence-link:)`, with `bind` and `2bind` | ✓ |
| `(live:)`, `(stop:)`, `(after:)`, `(event:)`, `(more:)` — on the host's clock, through `StorySession.Tick` | ✓ |
| `time`, `visits`, `turns`, `exits` | ✓ |
| `(hidden:)`, `(show:)`, `(hide:)`, `(rerun:)`, `(link-show:)`, `(hook:)` | ✓ |
| `(collapse:)` (not yet through `(enchant:)` or `(change:)`) | ⚠ |
| `(transition:)` / `(t8n:)`, `(transition-time:)`, `-delay`, `-skip`, `-depart`, `-arrive` | ✓ |
| Custom macros: `(macro:)`, `(output:)`, `(output-data:)`, `(error:)`, `(partial:)`, `($name:)` calls, typed variables, code hooks, `startup` passages | ✓ |
| Macros the host game adds (`HostMacros`) | ✓ |
| Input: `(input:)`, `(input-box:)`, `(force-input:)`, `(force-input-box:)`, `(dropdown:)`, `(checkbox:)`, `(meter:)` | ✓ |
| Dialogs: `(prompt:)`, `(confirm:)`, `(alert:)`, `(dialog:)` | ✓ |
| `(redirect:)`, `(restart:)` / `(reload:)`, `(visited:)` | ✓ |
| `(open-url:)`, `(goto-url:)`, which the host opens, and `(page-url:)` | ✓ |
| `(scroll:)`, `(link-fullscreen:)`, `(checkbox-fullscreen:)`, which the host carries out | ✓ |
| `(current-date:)`, `(current-time:)`, `(weekday:)`, `(monthday:)`, on a clock the host can set (`StorySession.Now`) | ✓ |
| Testing: `(test-true:)`, `(test-false:)`, `(ignore:)`, `(assert:)`, `(assert-exists:)`, `(after-error:)`, `(debug:)`, which does nothing | ✓ |
| Storylets: `(storylet:)`, `(urgency:)`, `(exclusivity:)`, `(open-storylets:)`, `(link-storylet:)`, and `(metadata:)` | ✓ |
| Sidebar icons, full screen, `(scroll:)` | ✗ |

### Storage

| Feature | Status |
|---|---|
| Twine 2 HTML import | ✓ |
| Twee 3 read & write | ✓ |
| Story JavaScript and stylesheet kept, not run: from Twine HTML and from Twee's `script` and `stylesheet` passages, written back to Twee (`StoryJavaScript`, `StoryStylesheet`) | ✓ |
| Programmatic editing (`AddPassage`/`RemovePassage`/`RenamePassage` with inbound-link rewrite) | ✓ |
| Broken-link report (`GetBrokenLinks()` — `[[…]]` *and* `(goto:)`/`(display:)`/… targets, with line + column) | ✓ |
| Parse-error report (`GetParseErrors()` — every passage that didn't parse, with line + column) | ✓ |
| Lazy reserialization — clean passages round-trip byte-for-byte | ✓ |
| Save / load via pluggable `ISaveStorage` backend (IFID-namespaced slots), or to a string the host keeps | ✓ |
| Reproducible `(random:)`/`(either:)`/`(shuffled:)` across undo, redo, and save/load (seedable RNG), and `(seed:)` | ✓ |
| Host per-turn data (`TurnData`) carried through undo, redo, and save/load; host variable reads (`TryGetVariable`) | ✓ |

Story writers: a story that uses only ✓ features will play unchanged. ⚠ rows work except for what they name. ✗ macros produce an in-prose error rather than crashing — surrounding content keeps rendering. [`TODO.md`](https://github.com/RaheelYawar/twinelike/blob/main/TODO.md) lists every missing macro and what comes next.

## Twee 3 example

A minimal story this library happily parses and runs:

```
:: StoryTitle
The Clearing

:: StoryData
{
  "ifid": "00000000-0000-0000-0000-000000000001",
  "format": "Harlowe",
  "format-version": "3.3.9",
  "start": "Clearing"
}

:: Clearing
You stand in a |spot>[clearing]. There is a path north.
(click: ?spot)[A breeze stirs the grass.]

[[Go north->Forest]]

:: Forest
The forest is dark and full of |secret>[secrets].
(enchant: ?secret, (text-style: "italic"))

[[Back->Clearing]]
```

Loaded with:

```csharp
var story = new TweeReader().Read(File.ReadAllText("clearing.tw"));
var session = new StorySession(story);
```

## Build & test

```sh
dotnet build Twinelike.sln
dotnet test  Twinelike.sln
```

Library targets `netstandard2.0`. Test project multi-targets `net48` + `net10.0` (xUnit). Both TFMs exercise the same code; CI runs `net10.0` on Linux, and the bench below. `node tools/bench/verify.mjs` compares the runtime with real Harlowe 3.3.9 over the recorded cases (see [`tools/README.md`](https://github.com/RaheelYawar/twinelike/blob/main/tools/README.md)).

To produce the distributable DLL:

```sh
# Release build merges HtmlAgilityPack into twinelike.dll via ILRepack
# (Debug builds skip the merge for fast dev cycles).
dotnet build Twinelike.sln -c Release
# → bin/Release/netstandard2.0/twinelike.dll  (self-contained, ~650 KB)
#   and twinelike.xml, the doc comments for your IDE

# Or for a clean publish folder:
dotnet publish Twinelike.csproj -c Release -o ./dist/Twinelike
# → dist/Twinelike/twinelike.dll

# Or for the NuGet package:
dotnet pack Twinelike.csproj -c Release -o ./dist
# → dist/Twinelike.<version>.nupkg
```

Drop the produced `twinelike.dll` into Unity's `Assets/Plugins/` or reference it from any .NET project — no other DLLs required. Put `twinelike.xml` beside it to get the doc comments in your IDE.

## Architecture

Two parsing layers, then a runtime. Briefly:

- **Layer 1 — host.** Either `HarloweStory(htmlText)` (HtmlAgilityPack pulls `<tw-storydata>` / `<tw-passagedata>` and HTML-entity-decodes the inner text) or `TweeReader().Read(tweeText)` (header splits on `:: Name [tags] {position}` at column 0). Both produce the same `HarloweStory` story object.
- **Layer 2 — Harlowe markup.** Shared between both front-ends: `HarloweTokenizer` → `HarloweBodyParser` (which hands off to `HarloweExpressionParser` at every macro) → `PassageBody` AST.
- **Runtime.** `StorySession` owns the variable store, macro registry, and render-tree state. `BodyRenderer` walks an AST into a `RenderTreeBuilder` (an `IRenderOutput`-shaped tree-of-nodes); `RenderTreeFlusher` replays the finished tree as the flat event stream your `IRenderOutput` receives. Revision macros (`(replace:)`, `(append:)`, `(prepend:)`) mutate the tree in place; enchantment macros (`(change:)`, `(enchant:)`) re-wrap matched nodes; interaction macros (`(click:)` family) wrap targets in `InteractiveRegion` brackets and register handlers that fire on `DispatchEvent`.

For implementation depth — file layout, the descriptor-patch changer model, design rationale, conventions — see [`ARCHITECTURE.md`](https://github.com/RaheelYawar/twinelike/blob/main/ARCHITECTURE.md).

## Dependencies

None at runtime. The shipped `twinelike.dll` is a single self-contained assembly — [HtmlAgilityPack](https://www.nuget.org/packages/HtmlAgilityPack) (used by the Twine 2 HTML loader) is merged into it at build time via ILRepack with its types internalized, so it doesn't propagate as a NuGet dependency and doesn't conflict if your project already references HAP for its own purposes. It also carries the HTML Standard's character reference table. Both licences are in [`THIRD-PARTY-NOTICES.txt`](https://github.com/RaheelYawar/twinelike/blob/main/THIRD-PARTY-NOTICES.txt), which ships with the package and must travel with the DLL.

## Errors are inline, not exceptional

The runtime never throws on the render hot path, and a story's JavaScript and stylesheet never run, so they can't throw either. A bad expression renders an inline error message at the spot it happened (delivered through `IRenderOutput.Error`) and the rest of the passage keeps rendering — mirroring Harlowe's authoring model, where one broken macro doesn't take down the whole story. Engine integrations don't need `try`/`catch` around every render call.

Loading is the one place that throws, and only when the file as a whole is unusable: `new HarloweStory(html)` throws `HarloweParseException` when there's no `<tw-storydata>` element or a passage has no `name` or `pid`, both loaders throw it when two passages share a name (or, in HTML, a pid), and `TweeReader` throws it when `:: StoryData` isn't a JSON object. A passage whose markup doesn't parse never throws.

### Catching problems before the player does

Inline errors only fire when the player *reaches* them. A typo'd passage name — or an outright syntax error — down an unplayed branch stays invisible right up until it ships. Three load-time reports find them all up front; call them once when you load the story and show the results to whoever is building it.

```csharp
var story = new HarloweStory(File.ReadAllText("story.html"));

foreach (var problem in story.GetParseErrors())
    Debug.LogError(problem.Message);
    // In passage 'Doomed' (line 1, column 15): use 'is' instead of 'eq'.
    // The whole passage failed to parse and won't render.

foreach (var problem in story.GetBrokenLinks())
    Debug.LogWarning(problem.Message);
    // In passage 'Start' (line 4, column 14): (goto:) points to
    // the passage 'Dragon Lair', which doesn't exist.

foreach (var notice in story.GetCompatibilityNotices())
    Debug.Log(notice.Message);
    // Compatibility: the declared format-version '5.2.0' is from a newer major
    // than this library implements, so the newest supported semantics are used;
    // running under Harlowe 4 semantics.
```

The DTOs also break out their fields — `PassageName` / `Line` / `Column` / `Detail` / `Target` / `Severity` / … — if you'd rather build an inspector row than print the message.

**`GetParseErrors()`** exists precisely *because* the loaders are tolerant: a passage that won't parse doesn't abort the load, it gets a synthetic error stub and keeps quiet. `IsWholePassage` tells you whether the whole passage is dead or the parser recovered around one bad construct and the rest still works.

**`GetBrokenLinks()`** covers both the `[[…]]` syntax and a literal passage name given to `(goto:)`, `(display:)`, `(link-goto:)`, `(link-reveal-goto:)`, or the `(click-goto:)` family — including calls nested in hooks and expressions, so a dead `(goto:)` inside an `(if:)` branch is found. A *computed* target (`(goto: $next)`) can't be checked statically and is skipped; those still surface as inline errors at render time.

**`GetCompatibilityNotices()`** is empty for a story declaring a Harlowe major this library implements. It speaks up when there's nothing to lock onto — no `format-version` at all, one too new to recognise, one that isn't a version number, or a pre-3.x one (clamped to Harlowe 3, the oldest major reproduced here) — and when a host override has set the story's own declaration aside.

Links themselves fail safe: a `[[…]]` whose target doesn't exist renders its label without a link around it, then an error, and emits **no link event at all**, so it can't be clicked into a passage that isn't there.

## License

[MIT](https://github.com/RaheelYawar/twinelike/blob/main/LICENSE). Use it in commercial games, open-source projects, anything — just keep the copyright notice with the source.
