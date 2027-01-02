# Architecture

How the library is put together. **Part 1** is for game-engine hosts using it, **Part 2** for contributors working inside it, and a glossary of Harlowe terms closes it. `CLAUDE.md` holds the working rules. `TODO.md`, `MACRO-DIVERGENCES.md` and `COMPATIBILITY.md` hold what's left to do and where behaviour differs from reference Harlowe, and `tools/README.md` describes the test bench that measures it.

---

## Top-level pipeline

```mermaid
flowchart TB
  subgraph in[Input]
    HTML[Twine 2 HTML export]
    TWEE[Twee 3 source]
  end

  subgraph lib[Twinelike library]
    direction TB
    LOAD[Loader<br/>HtmlAgilityPack / TweeReader]
    TOK[HarloweTokenizer]
    PAR[HarloweBodyParser<br/>+ HarloweExpressionParser]
    AST[(Passage AST<br/>per HarlowePassage)]
    RT[Runtime<br/>StorySession]
    WRITE[TweeWriter]
  end

  subgraph host[Host / engine]
    ADAPTER[IRenderOutput<br/><i>your code</i>]
    ENGINE[Unity / Godot / CLI / web]
  end

  HTML --> LOAD
  TWEE --> LOAD
  LOAD --> TOK --> PAR --> AST --> RT
  RT --> ADAPTER --> ENGINE
  AST --> WRITE -.-> TWEE
```

A story enters from one of two formats, gets parsed once into a passage AST, then gets *executed* on demand by the runtime — emitting events through your `IRenderOutput` adapter for the host engine to render. Twee 3 is the only output format (HTML emit is out of scope; Twine 2 is the natural HTML producer).

---

# Part 1 — Using the library

## Entry points

```csharp
// Load a story
var story = new HarloweStory(htmlText);            // Twine 2 HTML export
// or: var story = new TweeReader().Read(tweeText); // Twee 3 source

// Inspect / edit
foreach (var p in story.Passages) { ... }
story.AddPassage(new HarlowePassage { Name = "Foo", Body = "..." });
story.RenamePassage("Old", "New");

// Run it
var session = new StorySession(story);
var result = session.Render();                     // first passage
result = session.Goto("PassageName");              // result.Text / result.Entries
result = session.DispatchEvent(regionId);          // a click or hover the player made
result = session.Tick(elapsedMs);                  // once a frame; null when nothing rendered
session.Undo();
session.Redo();

// Persist a playthrough (host storage is pluggable — see ISaveStorage)
session.SaveGame("slot A", "My Save");
session.LoadGame("slot A");

// Save the story itself back to Twee
string twee = new TweeWriter().Write(story);
```

`StorySession` is the surface most consumers want. `HarloweStory` itself is the static story model (passages + metadata); the session adds runtime state (current passage, variable store, the undo/redo timeline, visit trails).

Use a session from one thread at a time. Sessions share no mutable state, so separate sessions can run on separate threads, even over one `HarloweStory`, as long as nothing edits that story while they play.

## The IRenderOutput contract

`IRenderOutput` is the pipeline's event vocabulary. Eight core channels — four flat, two bracket pairs — frozen, because adding a member breaks every host that implements it. `StorySession.Render()`/`Goto()`/`DispatchEvent()`/`Tick()` return the events materialised as `RenderResult.Entries` (each `BufferedRenderOutput.Entry.Kind` mirrors one output method); walk that list after each call to drive your engine's renderer, or stream it with `RenderResult.ReplayTo(output)`. Implement the interface itself when driving `BodyRenderer` directly or writing a translating adapter like the built-in `HtmlRenderOutput`.

```mermaid
flowchart LR
  R[BodyRenderer] -->|"Text(string)"| O[IRenderOutput]
  R -->|"Html(string)"| O
  R -->|"Link(text, target)"| O
  R -->|"Error(string)"| O
  R -->|"PushStyle(StyleSpec) / PopStyle()"| O
  R -->|"BeginInteractive(region) / EndInteractive()"| O
  O --> Y[Your adapter]
```

| Channel | What it carries | When emitted |
|---|---|---|
| `Text` | Plain prose, character references such as `&amp;` decoded, as Harlowe's browser decodes them | Always |
| `Html` | Raw author HTML in passage source, plus the tags of markup that has no channel of its own | When the author writes literal `<b>foo</b>`, one event per tag, except that a whole `<script>`, `<style>` or `<textarea>` element is one event, nothing inside read as Harlowe, and what the passage, a hook's contents or a printed string leaves open is closed at its end; for `---` (`<hr>`); for a heading, `<h1>` to `<h6>`, and for a list, `<ul>`/`<ol>`/`<li>`, with their closes, one event per tag, always balanced |
| `Link` | Text + target passage name | For `[[passage]]` links whose label is plain prose (the common case) |
| `Error` | Inline error message | Failed expression / unknown macro / arity mismatch |
| `PushStyle` / `PopStyle` | `StyleSpec` (semantic styling layer) | Changer macros entering / leaving scope |
| `BeginInteractive` / `EndInteractive` | `InteractiveRegion` (id, kind, `WholePage`, `IsLink`) | Click/hover macros arming a region — report the user's event back via `StorySession.DispatchEvent(regionId)` |
| `BeginLink` / `EndLink` (optional, `ILinkLabelOutput`) | Target passage name | Instead of `Link` when a link's label carries structure (styles, armed regions, HTML or errors, as in `[[''Go'' <img src="door.png">->Hall]]`) — the label arrives as ordinary events in between; render both shapes as the same navigable link |
| `BeginControl` / `EndControl` (optional, `IControlOutput`) | `InputControl` (id, kind, value, size) | `(input:)` and its kin, `(dropdown:)`, `(checkbox:)` and `(meter:)`. A checkbox's or meter's label arrives in between. Report what the player does via `StorySession.EnterText`, `SetChecked` or `ChooseOption` |

A dialog isn't an event but part of the result: `RenderResult.Dialog`, for a host that sets `OutputFeatures.Dialogs`. See "Dialogs" under the runtime.

**Layers and regions nest as Harlowe's elements do.** Around one hook, every `(change:)` is outermost, then the enchantments and click and hover regions in the order their macros ran, the first outermost, then the hook's own changer, so a host where the innermost layer wins, as in CSS, shows Harlowe's colours. A link's own changer is outside all of those instead. Each changer is one layer for its styles, however many it's composed of, as Harlowe puts a whole composition on one element, and at most one more inside that for its transition. Harlowe fires the outermost region of a kind around the point of an event, page-wide ones included, except that a passage link or a `(link:)` label acts alone. `WholePage` marks a region whose target is `?page` or `?passage`, which takes events anywhere on the page, blank space included, and `IsLink` marks a `(link:)`-family label. `RenderResult.InPlace` is true when a result is the page already shown, changed or not, and false when it renders a passage from its start, which a click, a tick or `Goto` can do for the passage already shown.

**Later channels are optional features.** Each is a capability interface plus a *lowering* to core channels, so a host only receives event kinds it opted into. An adapter opts in by implementing the interface; a host walking `Entries` has no adapter to inspect, so it sets `StorySession.OutputFeatures`. Without `ILinkLabelOutput`, a structured label flattens to one `Link`: its styling, armed regions and HTML are dropped and its errors move to just after the link. A label that's only an image has no text left, so its `Link` shows the target's name. Without `IControlOutput`, a checkbox or dropdown is a click region with the control's id, which `DispatchEvent` ticks or moves on, a meter is its label or a percentage, and a text field is an error. One internal `OutputFeatureAdapter` makes every forward-or-lower decision, because a wrapper per feature would hide a host's support for the others. For the same reason, a host's own wrapping adapter must implement and forward a capability interface, or the output behind it gets the lowered form.

**Style is semantic, not HTML.** A `StyleSpec` describes one styling layer with named flags (`Bold`/`Italic`/`Underline`/`Strikethrough`) and value fields (`Color`/`BackgroundColor`/`BackgroundGradient`/`FontFamily`/`FontSize`). You map it to whatever your renderer accepts — TextMeshPro tags for Unity, BBCode for Godot, ANSI for a terminal, HTML for a browser. The library never bakes in HTML. `(text-size:)` arrives as a `FontSize` in `rem`, a multiple of the story's base text size, as Harlowe sets it: unlike `em`, it doesn't compound in a sized hook. `WholePage` marks a layer around the whole page, from `(enchant:)` or `(change:)` on `?page` or `?passage` or a page-wide region's styling: Harlowe puts it on the page's own element, so a host may paint its background over the whole page, and it arrives even on a page with nothing else on it. A centred or justified `(align:)` is a block half its container's width, whose width and left margin are on `AlignBlock`. A `(box:)` arrives as `Box`, a `BoxSpec` with the block's width and left margin as percentages of its container's width and an optional height in lines. A `(float-box:)` arrives as `FloatBox`, a panel fixed to the window, and a `(button:)` as `Button`, which makes the links and click regions inside its layer buttons. One layer can hold several of these: a background and a button fill the box or panel beside them, and an animation or a flip moves or turns the whole block, as `StyleSpec`'s docs say. `BorderLines`, `BorderWidths`, `BorderColors` and `Padding` have a value for each side, `CornerRadius` one for each corner, and `Rotations` lists the turns of `(text-rotate:)` in order, all in CSS pixels or degrees. `Hover` is what a `(hover-style:)` changes while the pointer is over the layer, and `Hovered()` the layer as it is then. `Css` is `(css:)`'s own string, unread, which Harlowe applies over the rest of its layer.

**Transitions are the host's to play.** They arrive as the `Transition*` fields of a changer's innermost layer: the name of how the hook should appear, with times in milliseconds. Harlowe's last 800 ms unless the story sets a time. A layer that names a hook transition carries a `TransitionId`: play the transition when an id first appears, carry on across later results that still show it, and play none for 0. A hook gets a new id each time it renders anew. An `(enchant:)` or `(change:)` layer gets one only over what the same render made or wrote into, because Harlowe plays it expedited by the time since then, so over older text it's already over. A layer with `PassageLink` is on a passage link or `(link-undo:)`, or on something in its label, and also says how the passage leaves and the next arrives when that link is followed. Play the `TransitionDepart`, `TransitionArrive` and `TransitionTime` of the marked layers around the link and in its label, each from the last one pushed that sets it, or `instant`, `dissolve` and 800 ms. Harlowe reads them from nothing else, so a hook's transition around the link takes no part. A command that changes passage has no layer, so its transitions are on the result: `RenderResult.Depart` and `Arrive`, which are null when the host or a link moved the story. The page shown leaves by the first move and the last passage arrives by the last, since a passage that goes straight on to another never shows.

For browser hosts, `HtmlRenderOutput` is a built-in adapter that wraps an inner `IRenderOutput` and translates style events to HTML on the way through — replay a render's `Entries` into it, or use it as a reference impl when writing your own:

```csharp
var html = new HtmlRenderOutput(new MyStringSink());
session.Render().ReplayTo(html);   // dispatch each entry to its output method
```

`HtmlRenderOutput` escapes what `IRenderOutput` says is text — `Text`, a link's text and `Error` — and forwards `Html` and link targets raw. Bold, italic, underline and strike become short tags, and any value field becomes one `<span style="…">` with its values attribute-escaped, which for a button also carries Harlowe's `enchantment-button` class. An optional `interactiveHref` sets interactive regions' `href` (`javascript:void(0)` by default, empty to leave it out), and wrapping one `HtmlRenderOutput` in another throws, since that would escape everything twice.

## Errors are in-prose, never thrown

A bad expression (`(set: $x to "five" * 2)`, unknown macro, type mismatch) produces an `Error` event at the point it happened. The rest of the passage continues to render. No `try/catch` needed around `Render()` / `Goto()` for runtime errors. Parse-time failures are recovered too — the loaders catch `HarloweParseException` and substitute an in-prose error stub for the broken passage (or the broken node, with well-formed siblings still parsing). Loading throws only when the file as a whole is unusable: `HarloweParseException` for HTML with no `<tw-storydata>`, a `<tw-passagedata>` with no `name` or `pid`, two passages with one name or pid, or a `:: StoryData` that isn't a JSON object.

```
[story prose]      Text("You see ")
[bad expression]   Error("_missing is not set")
[continues]        Text(", and the door creaks.")
```

Engines decide what to do with errors — render them inline in red, log to console, silence in production builds.

## Variables, undo, and saving

Two namespaces: **story-scoped** (`$foo`, persists across passages) and **temporary** (`_foo`, belongs to the hook it's set in and ends with it). The session also tracks a per-passage visit count and an `it` slot for shorthand expressions, which, as in reference, is one slot per passage that nothing restores: a comparison sets it to its left side, `to` to the target's current value, `into` to a variable source, and a lambda to each item it runs on.

The session runs on a `Moment[]` timeline — completed turns behind, the live turn, undone turns ahead for `Redo()`. Each moment stores its turn's forward `$`-variable delta, its visit trail, and sparse RNG state; `visits`, `(history:)`, and `turns` are derived from the trails. `Undo`/`Redo` restore the store and RNG to the target turn's *start* and re-render it, so relative `(set:)`s aren't double-applied and `(random:)` reproduces. Memory grows linearly with turn count, fine for typical stories.

`SaveGame(slot, filename)` / `LoadGame(slot)` / `SavedGames()` persist that timeline through an `ISaveStorage` backend you supply at session construction (in-memory default; `null` disables saving; slot keys are IFID-namespaced so one backend can serve multiple stories). `SaveGameToString()` / `LoadGameFromString(save)` do the same with a string, for a host that keeps saves itself, and need no backend. Values serialise as re-evaluable Harlowe source; loading is atomic — a corrupt or version-newer blob returns `false` without touching live state. The author-facing `(save-game:)`/`(load-game:)`/`(saved-games:)` macros ride the same path. A save reproduces the present turn by rendering it again, so a `(set:)` that a click or a live hook ran on the current passage, with no navigation since, isn't part of it. A `Goto`, `Undo` or `Redo` straight after a load, with no render, plays that turn first, unless it was saved after an undo with its record.

### Host-facing state

These additive extensions let a host drive time, read state, keep its own per-turn data and add macros. None of them changes Harlowe semantics.

- **Time.** The story's clock moves only when the host calls `StorySession.Tick(elapsedMilliseconds, inputHeld)`, once a frame from a game loop, with `inputHeld` true while the player holds any key, mouse button or touch. `time` reads the clock, so it's 0 while a passage first renders, and each call is one frame for the passage's `(live:)` hooks, which render once their delay has passed, and its `(after:)` hooks, which render once `time` passes theirs, and its `(event:)` and `(more:)` hooks, which render once their condition is true. A held input speeds an `(after:)` up when it asks for that. A time that isn't a finite number of 0 or more counts as 0. `Tick` returns the page when one rendered and null otherwise, and `HasLiveHooks` says whether there's anything to tick for. What a live render changes isn't part of a save, as with a click. Inside `{…}`, a live render or a click's reveal collapses its own whitespace as it finishes and leaves the rest of the page as it was, as reference does, so it can leave a double or trailing space a browser would show as one.
- **Variable reads.** `TryGetVariable(name, out value)` (with or without the `$`) and `GetVariableNames()` read the story (`$`) namespace. Values are deep copies and reads have no side effects (no `it` update, no delta, no RNG draw). A host writes only from one of its own commands (`MacroCall.SetVariable`): a write from outside the story wouldn't be recorded as part of a turn, so undo and saves couldn't reproduce it. The reads see the live store — the state on screen after `Render`/`Goto`/`DispatchEvent`, and a restored turn's *start* between `Undo`/`Redo`/`LoadGame` and the next `Render`.
- **Macros.** `HostMacros` adds the game's own commands, values and changers, which a story calls as it does Harlowe's: see the README's example, and [Runtime composition](#runtime-composition) for how they work.
- **Undo availability.** `CanUndo` and `CanRedo` are true exactly when `Undo()` and `Redo()` would succeed, and reading them changes nothing, so a host can enable its back and forward buttons.
- **Turn data.** `TurnData` is an opaque string on the present turn's `Moment`, for whatever the host wants to remember about that turn; the runtime never reads it. Because it lives on the moment, the timeline carries it for free — undo/redo move it, a `Goto` after an undo discards the abandoned branch's data with the branch, and save/load round-trip it. `GetTimeline()` returns a detached list of every turn (resting passage + data), oldest first, excluding the redo future. Blobs are stamped with the lowest version that can represent them, so a session that uses none of turn data, a deleting `(move:)` or a typed variable writes byte-identical version-1 blobs that older builds still load.

## Editing the story object model

`HarloweStory` exposes mutation: `AddPassage`, `RemovePassage`, `RenamePassage` (re-keys the lookup; direct `passage.Name = "..."` mutation is a silent footgun), public setters for metadata. Assigning a passage's `Body`/`RawBody` re-parses it, so the runtime and the diagnostics below see the edit, and `TweeWriter` writes the new source as it is. `RenamePassage` edits the source of the passages linking in the same way. `HarlowePassage.IsDirty` is the flag for an edit made to the `Ast` instead: the library never sets it, and a passage carrying it is re-canonicalized through `MarkupPrinter` on write. Cross-tool diffs through Twee stay scoped to actually-edited passages.

A story's JavaScript and stylesheet live apart from its passages, in `StoryJavaScript` and `StoryStylesheet` (`CodePassage.cs`). From HTML they're the `<script>` and `<style>` children of `<tw-storydata>`, by `type`, `id` or `role`. From Twee they're the passages tagged `script` or `stylesheet`, which the Twee 3 spec maps to those elements; they never become playable passages, as in Tweego and Extwee. `TweeWriter` writes Twee code passages back unchanged, and names code from HTML or a setter as Tweego does. Setting either property replaces that kind. The library never runs or applies either; a host can warn that they won't apply.

### Load-time diagnostics

Three report APIs exist for the same reason: the engine is deliberately tolerant, so nothing *forces* an authoring mistake to surface. Inline errors only fire when a player reaches them, a broken passage doesn't abort a load, and an unrecognised format version still plays. A problem down an unplayed branch therefore stays invisible until it ships. All are meant to be called once at load by a host engine, which shows the results to whoever is building the story — so each entry carries a ready-to-print `Message` (the two passage-scoped ones also carry passage, line, and column).

- **`GetParseErrors()`** — every passage that didn't parse. `ParseError.IsWholePassage` distinguishes a dead passage (the loader substituted an error stub; nothing else in it will render) from one the body parser *recovered* inside (one bad construct, the rest still works). Errors nested in hooks are found.
- **`GetBrokenLinks()`** — every navigation reference pointing at a passage that doesn't exist: the `[[…]]` syntax *and* a literal passage name given to `(goto:)`, `(display:)`, `(link-goto:)`, `(link-reveal-goto:)`, or the `(click-goto:)` family, including calls nested in hooks and expressions. Also the answer to what `RemovePassage` leaves behind — deleting a passage silently orphans every reference into it. Computed targets (`(goto: $next)`) are undecidable statically and skipped.
- **`GetCompatibilityNotices()`** — how the story's declared `format-version` was interpreted. Empty when it names a Harlowe major this library implements; otherwise one notice saying which profile is running and why (no version declared, a major too new to recognise, an unparseable version, a pre-3.x version clamped to Harlowe 3, or a host override setting the declaration aside). `Info` for defensible defaults, `Warning` when the declared version couldn't be honoured as written.

Before loading HTML, `HarloweStory.CountStoriesInHtml(html)` says how many `<tw-storydata>` elements the parsed document holds: 0 for a page that isn't a story, and more than 1 for an archive, whose first story the constructor reads.

The first two walk the AST through internal visitors in `BodyVisitors.cs` (`ReferenceCollector`, `ParseErrorCollector`), which is why `LinkNode`, `MacroNode`, and `ParseErrorNode` carry source positions — the diagnostic has to be able to point at something. The third reads story metadata only.

Links fail safe at render time too: a `[[…]]` whose target is absent emits **no link event at all** (just its label as prose, plus an inline error), and `StorySession.Goto` refuses an unknown passage without touching session state — so a dead link can't strand the session on a nonexistent passage and write that name into a save the player could then never load.

---

# Part 2 — Internal architecture

## Five load-bearing decisions

Everything else is built on these. Work with them rather than around them.

- **Descriptor-patch changers** (matches reference). A `Changer` is a flat `List<IChangerPatch>` over a `HookDescriptor`. New changer kinds drop in as new patch types and descriptor fields, so `Apply` never grows a top-level branch you can't isolate.
- **A render tree between `BodyRenderer` and `IRenderOutput`.** An addressable, mutable representation of rendered content, so revision, enchantment and interaction macros have something concrete to target. `RenderTreeBuilder` *is* an `IRenderOutput`, which is why `Changer.Apply` retargets onto the tree for free.
- **Semantic event channels on `IRenderOutput`.** `PushStyle`/`PopStyle` and `BeginInteractive`/`EndInteractive` are the bracketing primitives engines map to native UI. The interface is frozen at its eight 0.2.0 members, because adding one breaks every host. A later channel is an optional feature: a capability interface (`ILinkLabelOutput` carries `BeginLink`/`EndLink`), an `OutputFeatures` flag for hosts walking `Entries`, and a lowering to core channels in the one internal `OutputFeatureAdapter`.
- **Hook-scoped temp variables** (matches reference's `ts/internaltypes/varscope.ts`). A stack of dictionaries pushed at every hook; `Set` writes to the nearest declaration. Story variables stay one flat namespace. `(for:)`, lambdas and nested hooks rely on this, and saves serialise only the story namespace.
- **The `Moment[]` timeline** (matches reference's `ts/state/moment.ts`). Each turn is a forward `$`-variable delta, a redirect trail and sparse RNG state, with `visits`, `(history:)` and `turns` derived from the trails. Undo, redo and load restore a turn's start and re-render it.

## Two-layer parsing

```
Layer 1 — Host                                    Layer 2 — Harlowe markup
─────────────────                                ──────────────────────────────
HTML  → HtmlAgilityPack → tw-passagedata bodies ─┐
                                                  ├──► HarloweTokenizer ─► Tokens
Twee  → TweeReader      → :: header bodies      ─┘                         │
                                                                            ▼
                                                                  HarloweBodyParser
                                                                            │
                                                                            ▼
                                                              (delegates macro args to)
                                                                            │
                                                                            ▼
                                                              HarloweExpressionParser
                                                                            │
                                                                            ▼
                                                                     PassageBody AST
```

Layer 1 has two front-ends; Layer 2 is shared. HtmlAgilityPack extracts `<tw-storydata>`/`<tw-passagedata>` and decodes entities with `HtmlEntity.DeEntitize`, so `->`/`<-`/quotes reach the tokenizer unencoded. `TweeReader` splits on `:: Name [tags] {position}` headers at column 0, reads `:: StoryTitle`/`:: StoryData` (a hand-rolled `JsonReader`, applied before any body is lexed because its `format-version` picks the profile), and synthesizes sequential pids. Both populate `HarlowePassage.RawBody`, so `TweeWriter` emits clean passages verbatim and re-canonicalizes only `IsDirty` ones through `MarkupPrinter`. `HarlowePassage.Body`/`Branches` are derived from the AST by visitors.

Neither front-end hands a story's JavaScript or stylesheet to Layer 2. The HTML loader takes the `<script>` and `<style>` children of `<tw-storydata>` raw, without `DeEntitize`, as a browser treats them, and `TweeReader` routes blocks tagged `script` or `stylesheet` to the same place. Both become `StoryJavaScript` and `StoryStylesheet`, never passages.

## Tokenizer

The tokenizer keeps a stack of `Frame { Mode, ParenDepth }`, Body or Expression with a paren depth per frame, so `)` is told apart as `ParenClose` or `MacroClose`. An `_inLink` flag suppresses macro and hook markup inside `[[…]]`.

```
   Body                       Expression
  ┌──────────────┐    "("    ┌──────────────────┐
  │ prose tokens │ ────────► │ operator/literal │
  │ macros, [    │ ◄──────── │ tokens, parens   │
  │ links [[     │    ")"    └──────────────────┘
  └──┬───────────┘
     │ "[[" sets _inLink (suppresses macro/hook recognition until "]]")
     ▼
   Link
```

It covers every `TokenType` and operator in the manual's precedence table. Multi-word operators (`is not`, `is in`, `is a`, `does not contain`, …) fuse at lex time, and so does any run of `is` and `is not` before `<`, `<=`, `>` or `>=`, which is one inequality as reference's `inequality` pattern makes it (`is not >=` means `<`); the whitespace-sensitive `'s`, the digit-leading `2bind`, the `-type` typed-variable suffix and the datatype names (`num`, `string`, `even`, …, case-insensitive, outranked by property-name position so `$dm's num` still reads a key) have dedicated scans. In body mode it also produces the inline-format delimiters (`''`, `//`, `~~`, `^^`, doubled only, plus `*` and `**`), whole `` `verbatim` `` spans, `---` rules, list markers, headings, arrows and column markers where a line may start, a `\` at either end of a line, a `scheme://…` URL token consumed whole so its slashes never become italics, and the comment tokens: `--` in both modes (suppressed inside links) and a whole `<!-- … -->` in body mode. A whole `<script>`, `<style>` or `<textarea>` element is one `HtmlTag` token, by reference's `scriptStyleTag` pattern: any case, no boundary after the name, to the first end tag of its name with nothing before its `>`. String literals are cooked at lex time with the JavaScript escape set. Lex-time mistakes (`gt`, `=>`, `#ff`) become a `TokenType.Error` token rather than throwing, so they recover per node like any parse error.

`MarkupFronts` is reference's `frontTokenStack`: it pairs hooks, `{…}`, inline formats and verbatim across the passage and records each pair in `Token.Partner`. A token with no partner is literal text, and surviving pairs always nest. A `[` in expression mode opens a **code hook**, a Body frame with its own `MarkupFronts`, so markup inside can't pair with markup outside.

## Parsers

Both parsers live in `Parsing/` and share a `TokenCursor`, which the body parser hands to the expression parser at every macro argument list. `HarloweExpressionParser` climbs precedence (a lower order binds tighter); binary operators are left-associative except `of`, and `and`/`or` share an order. A comparison with nothing on its left gets an `IdentifierNode` `it` marked `Implicit` (`(print: < 4)`, the `< 10` of `$a > 3 and < 10`), and a parenthesised operation is marked `Grouped`, the one place the AST remembers parentheses, because elided comparisons can't see into a group. Branch links take all three separators (`[[text->target]]`, `[[text|target]]`, `[[target<-text]]`) with reference's rule for several: the rightmost `->`/`|` wins, else the leftmost `<-`, and unchosen separators stay text. A lone `]` inside leaves only the form with no separators: `[[a]b->c]]` names the passage `a]b->c`. A target is markup, read when the link renders (`BodyRenderer.ResolveTarget`).

**A macro with no `)` is text.** The tokenizer only learns that at the end of the source, or at a `]` that closes the hook the macro is in, so it goes back to the macro's `(`, emits its opener as text and reads what follows as markup (`TryReadAsText`). The characters it may read again are limited, so a long hostile passage stays linear; past that the macro is a parse error.

**Parse errors recover.** Loaders (HTML, Twee, `AddPassage`) catch `HarloweParseException` and substitute a `ParseErrorNode` stub through `HarloweStory.MakeParseErrorAst`. The body parser also recovers per node: a failure in `ParseNodes` becomes a `ParseErrorNode`, then `TryAdvanceToResumePoint` moves to the next safe point — a newline at the same hook depth, or exactly the macro-close parens the failed node still owes (`TokenCursor.NetMacroDepthSince`) — so a well-formed sibling, even a macro right after the broken construct, still parses. `HarloweStory.DecorateParseErrors` prefixes nested errors with the passage name, and `TweeWriter.ResolveBody` round-trips a wholly-failed passage from `RawBody`.

## Two AST trees

Same `(name: ...)` syntax means different things in body position vs. argument position, so the AST splits.

```mermaid
classDiagram
  class IBodyNode {
    <<interface>>
    +Accept(IBodyVisitor)
  }
  class IExpressionNode {
    <<interface>>
    +Accept(IExpressionVisitor)
  }

  IBodyNode <|.. PassageBody
  IBodyNode <|.. TextNode
  IBodyNode <|.. NewlineNode
  IBodyNode <|.. VariableNode
  IBodyNode <|.. HtmlNode
  IBodyNode <|.. HookNode
  IBodyNode <|.. LinkNode
  IBodyNode <|.. MacroNode
  IBodyNode <|.. ChangerChainNode
  IBodyNode <|.. FormatNode
  IBodyNode <|.. CollapsedNode
  IBodyNode <|.. VerbatimNode
  IBodyNode <|.. HorizontalRuleNode
  IBodyNode <|.. ListNode
  IBodyNode <|.. HeadingNode
  IBodyNode <|.. AlignNode
  IBodyNode <|.. ColumnsNode
  IBodyNode <|.. CommentNode
  IBodyNode <|.. ParseErrorNode

  IExpressionNode <|.. LiteralNode
  IExpressionNode <|.. IdentifierNode
  IExpressionNode <|.. VariableRefNode
  IExpressionNode <|.. BinaryOpNode
  IExpressionNode <|.. UnaryOpNode
  IExpressionNode <|.. MacroCallNode
  IExpressionNode <|.. LambdaNode
  IExpressionNode <|.. HookRefNode
  IExpressionNode <|.. CodeHookNode

  MacroNode --> "*" IExpressionNode : Arguments
  MacroNode --> "0..1" HookNode : AttachedHook
  ChangerChainNode --> IExpressionNode : Expression
  ChangerChainNode --> "0..1" HookNode : AttachedHook
  HookNode --> "*" IBodyNode : Children
  PassageBody --> "*" IBodyNode : Children
```

- **Body nodes** describe rendered prose: text, hooks, links, macros that *do something* in body position (`(if:)`, `(set:)`, `(for:)`).
- **Expression nodes** describe macro arguments: literals, operators, nested calls, lambdas, `?hook` references with ordinal narrowing, code hooks. Collection literals `(a:)`/`(dm:)`/`(ds:)` are `MacroCallNode`s.
- A macro in body position is `MacroNode`; the same syntax in an arg list is `MacroCallNode`. Different lifecycle, different visitor.
- `FormatNode` is inline formatting: the body parser folds the tokenizer's paired delimiters into one node with an `InlineFormat`, and the renderer maps it to the same `StyleSpec` flag `(text-style:)` sets (`*` is italic, `**` bold).
- `ChangerChainNode` is `$var[hook]`, with the whitespace before the hook kept as `HookGap`. Inline composition, `(m1)+(m2)[hook]`, stays as sibling nodes, because only a changer joins a `+` and that isn't known until the macro runs.
- `HeadingNode` and `ListNode` hold whole lines, and each token on one is rendered alone, as reference's renderer does it, so an unclosed `[=` there is empty. `AlignNode` holds what follows its arrow, up to the next, and `ColumnsNode` a row of columns, each likewise. `SilentMarkupNode`, a `CommentNode`, is markup that shows nothing but has to print back: `<==` and `|==|`, which end an alignment or a row, and a `\` that joins lines.
- `LinkNode`, `MacroNode` and `ParseErrorNode` carry a 1-based `Line`/`Column` (0 when unknown) for the diagnostics. `CommentNode` and `ParseErrorNode` keep their `OriginalSource` so `MarkupPrinter` round-trips them; `ParseErrorNode` splits its printed `Message` from a structured `Detail`.

Both trees use the visitor pattern. Adding a new node type means a `Visit(NewNode)` method on its visitor interface, which forces every existing visitor to acknowledge it (compile-time enforcement, no missing-case bugs).

## Visitor implementations

| Visitor | Tree | Purpose |
|---|---|---|
| `BodyRenderer` | Body | Renders a passage into the render tree |
| `ExpressionEvaluator` | Expression | Reduces a tree to one `HarloweValue` |
| `MarkupPrinter` | Both | Canonical Harlowe-source emission for Twee write-out |
| `BranchCollector` (internal) | Body | Derives `HarlowePassage.Branches` from `LinkNode`s |
| `ReferenceCollector` (internal) | Both | Every passage reference, links and navigation-macro literals, for `GetBrokenLinks` |
| `ParseErrorCollector` (internal) | Body | Every `ParseErrorNode`, hooks included, for `GetParseErrors` |

The three internal collectors live in `BodyVisitors.cs`. When a new body node lands, every `IBodyVisitor` implementation needs a `Visit` override — usually a no-op or a recurse-into-children.

## Runtime composition

```mermaid
classDiagram
  class StorySession {
    +Render() RenderResult
    +Goto(name) RenderResult
    +DispatchEvent(regionId) RenderResult
    +EnterText(controlId, text) RenderResult
    +SetChecked(controlId, isChecked) RenderResult
    +ChooseOption(controlId, index) RenderResult
    +Tick(elapsedMs, inputHeld) RenderResult
    +Undo() bool
    +Redo() bool
    +SaveGame(slot, filename) bool
    +LoadGame(slot) bool
    +SaveGameToString() string
    +LoadGameFromString(save) bool
    +SavedGames() dict
    -_past/_present/_future Moments
  }
  class BodyRenderer
  class ExpressionEvaluator
  class MacroRegistry {
    +Register(IMacro)
    +Invoke(name, args)
  }
  class RenderTreeBuilder
  class IVariableStore {
    <<interface>>
  }
  class MacroContext {
    Store, EvaluationContext,
    Invoker, Rng,
    PendingGoto, LastConditional,
    Enchantments, Interactions
  }
  class IMacro {
    <<interface>>
    +Invoke(args, context)
  }

  StorySession --> BodyRenderer : owns
  StorySession --> MacroRegistry : owns
  StorySession --> IVariableStore : owns
  BodyRenderer --> ExpressionEvaluator : owns
  BodyRenderer --> RenderTreeBuilder : writes to
  BodyRenderer --> MacroRegistry : dispatches
  BodyRenderer --> MacroContext : reads/writes
  ExpressionEvaluator --> IVariableStore : reads/writes
  ExpressionEvaluator --> MacroRegistry : nested calls
  MacroRegistry --> "*" IMacro : holds
  MacroRegistry --> MacroContext : passes through
```

`MacroContext` is the per-render bag of state that crosses between the renderer, evaluator, and macros: the variable store, the RNG (seedable for deterministic tests), the passage-render callback for `(display:)`, the registered enchantments and interactions, the nesting budgets, and two short-lived flags:

- **`PendingGoto`** — `(goto:)` writes here; the renderer checks before each sibling and aborts mid-passage to follow the goto.
- **`LastConditional`** — the conditional pairing flag (reference's `lastHookShown`). Written only by `BodyRenderer` at hook-application time: a shown attached hook (changer or boolean) sets true; a hide sets false only for attached booleans and expressions fronted by `if`/`unless`/`else` (an `(else-if:)` hide, or one from a stored changer in a variable, preserves the prior value). `(else:)`/`(else-if:)` read it at call time to bake their decision. Each rendered hook is its own scope for it, so a conditional inside a hook can't pair with an `(else:)` outside.

**The game's own macros.** `StorySession.HostMacros` holds them, and `MacroRegistry` looks there after the built-ins. They follow reference's `addValue`, `addCommand` and `addChanger`. A value macro runs when evaluated. A command is a `CommandValue` with `(print:)`'s role, so it runs only when it reaches prose. A changer has no code: it puts a `HostStyle` (its name and values) on `StyleSpec.HostStyles`. That split settles saves: loading one makes commands and changers again without running the game's code, and a value macro, whose call a save never holds, is refused. A render of a turn whose `Moment` has already played, or came from a save, sets `MacroContext.IsReplay`. While a render, dispatch or tick runs, the session's own methods that move the story throw `InvalidOperationException`. An exception from the game's code isn't caught: it comes out of the session method, which first takes the turn back to its start as an undo does (`RestoreToPresent`), with no live page until the next `Render` plays it again.

`MacroRegistry` is a flat name-to-`IMacro` directory that also implements `IMacroInvoker`, so the evaluator can dispatch nested `MacroCallNode`s. Names are case-, dash- and underscore-insensitive. `StandardMacros.RegisterAll` wires up every built-in. `ExpressionEvaluator.EvaluateMacroArguments` expands a top-level `...` before arity checks, so an array given without one is a single item.

## Render sequence

```mermaid
sequenceDiagram
  actor App as Host app
  participant Session as StorySession
  participant Renderer as BodyRenderer
  participant Tree as RenderTreeBuilder
  participant Passes as Collapse / interaction / enchantment passes
  participant Output as RenderTreeFlusher → IRenderOutput

  App->>Session: Goto("Forest")
  Session->>Session: start a new Moment, count the visit
  Session->>Renderer: render startup (first turn) and header passages, the passage, then footers
  loop each node
    Renderer->>Tree: text, hooks, links, errors, styles
    Note over Renderer,Tree: macros evaluate; changers apply to their hooks;<br/>revisions render into earlier targets; (goto:) stops the render
  end
  Session->>Passes: collapse {…} whitespace, arm interactions, apply enchantments
  Session->>Output: flush the finished tree as events
  Session-->>App: RenderResult
```

A dispatch or a tick renders only what changed, into the live tree, then runs the passes and flushes again. The whole passage is never re-rendered.

## Evaluation and assignment

`ExpressionEvaluator` (an `IExpressionVisitor` producing `HarloweValue`) and `BodyRenderer` share the `MacroContext`. Errors propagate as `HarloweValue.Error`, every operator short-circuits on one, and they leave through `IRenderOutput.Error`, never thrown.

**Assignment.** `to`/`into` is handled by the evaluator, property chains included: `(set: $person's name to "Bob")`, `'s`/`of` chains, computed accessors evaluated once. The target path is resolved and checked *before* the right side runs, so an error makes no change; `to` sets `it` to the slot's current value, where it stays after the write; and the write rebuilds the chain **copy-on-write** (a shallow clone per level, reference's `#mutateRight`, siblings shared) then sets the root again, so the turn's delta sees it. The `random` data name resolves to a concrete position through the session RNG when the path resolves, which is why assigning through it is legal. `(set:)`/`(put:)`/`(move:)` are near no-ops: the work happens during argument evaluation, where `ValidateAssignmentOperators` (reference's type-check pre-pass) checks every argument's operator before any runs, so `(set: … into …)` errors with reference's wording and assigns nothing.

**Positions** follow reference's `compilePropertyIndex` in `ts/internaltypes/varref.ts`. `ResolveProperty` reads a computed string through `ResolveIdentifierAccessor`, as if the name were written out, and a number through `ResolveValueAccessor`, where `NumberPosition` makes a negative one count from the end. An array of positions goes to `ResolvePositions`, which reads each in turn and gives an array of the values, or a string's characters joined. On the write side, `ResolveWritePositions` and `ResolveWriteNames` turn the array into one `WriteStep` of kind `ArrayPositions`, `StringPositions` or `DatamapNames` holding every index or name, so the copy-on-write rebuild is unchanged: `ApplyWrite` zips the values onto them, and `FinishPropertyWrite` checks the count, the string's length and, through `LeftHole`, that an append leaves no gap. `(move:)` resolves the same steps in `ResolveSourcePositions`, and `ApplyDelete`'s `RemovePositions` follows reference's `delete()`: it sorts the distinct positions once, from the highest down, then removes each in turn, counting a from-end one against what's left, so `(a: -1, -2)` on three items removes the third and then the first. A string is split into code points once per step, so neither side is quadratic in the number of positions.

**`(move:)` and `(unpack:)`.** `EvaluateMacroArgument` routes a `(move:)` `into` through copy-then-delete: source read and delete share one frozen path, the destination is assigned first, then the source is deleted — a slot through `ApplyDelete` (array position spliced, datamap key removed, string code point excised), or a whole variable through `IVariableStore.Delete`, recorded as a null in the turn's delta. A deletion that can't happen, like `length`, is skipped silently, as reference ignores `src.delete()`'s result. `(unpack:)` destructures on the same path: its destination is a literal `(a:)`/`(dm:)` pattern walked as AST (`Destructure`), where variables and property chains bind, a rest (`...num-type _r`, or `..._r`, which is `...any-type _r` as in reference's runner) takes a run of values, every other position must `matches` the source, nested patterns recurse, and bindings run in reverse, which is what lets `(move:)` take the same patterns and delete each bound source slot from the end.

**Elided comparisons** are reference's `and`/`or` arm in `ts/twinescript/runner.ts`. A side is a comparison when its top operator is one, or it's an ungrouped `and`/`or` of the same kind with a comparison among its operands. With a comparison on the left only, each operand on the right is compared with `it`, which the left side's comparison has just set: `$a is 3 or 4` is `$a is 3 or it is 4`. With one on the right only, the comparison runs first with its sides swapped and its operator reversed (`3 and 4 < 5` runs `5 > 4`), then each operand of the left side is compared with its new left side. A boolean operand stands for itself, and an elided `is not` is reference's ambiguity error. `EvaluateLogicalChain` does all this over the same left spine as the plain chain loop, in loops: it finds each node's comparisons from the bottom, plans the steps from the top (a swapped comparison runs before anything below it), and combines them from the bottom, so a chain of thousands of operands needs no deeper stack.

**Determiners** are reference's `Determiner` class in `ts/internaltypes/varref.ts`. `some`, `all`, `start` and `end` as a data name of an array or string, and `some` and `all` of a dataset, make a `DeterminerValue` (`any` too, under `HarloweProfile.AnyDeterminer`); `some of $a` is the same read through `of`. It is unstorable, so `(set:)` refuses it, and `MacroRegistry.CheckCall` refuses it as any macro's argument, which leaves comparisons as its only use. `Apply` hands a comparison with a determiner on either side to `CompareDetermined`, 3.3.9's `comparisonOp` wrapper: `some`/`all` compare each value in its place and fold the answers with or/and, without stopping early, so a later value's error still wins; `start`/`end` compare each run at that end, shortest first, and stop at the first answer that differs from the negation's starting value. The runs of a string are cut by UTF-16 code unit, as 3.3.9's `slice` is, and the values of `some`/`all` by code point. Both are loops, so a long array needs no deeper stack.

**Conditionals are changers.** `(if:)`/`(unless:)`/`(else-if:)`/`(else:)` return changers whose `ConditionalPatch` ANDs into `HookDescriptor.Enabled`, so `(if: $x) + (text-style: "bold")` composes and stores like any changer, and a disabled descriptor applies nothing. An unattached changer in prose is an in-prose error, as in reference.

**Datatype comparisons** are reference's pair in `ts/utils/operationutils.ts`: `is a`/`is not a` demand a datatype on the right, while `matches`/`does not match` are structural equality in which a datatype on *either* side is satisfied by the other side being of that type. That's what makes a collection with datatypes in it a pattern, and it's the same walk `(unpack:)` uses.

**String patterns** are datatypes that hold what their macro was given (`PatternDefinition`). Harlowe turns one into a regular expression; here it becomes a small program (`PatternProgram`) that follows ECMAScript's matching rules. .NET's `Regex` differs on several of them, such as what `$` and `\d` match and how a repeat that matches nothing ends, and a story's pattern could keep it busy for hours with only a timeout exception to stop it. `PatternMatcher` keeps its open choices in a list, so a long string can't overflow the stack, and counts its steps against the render's work budget.

**Lambdas.** `LambdaNode` covers every clause shape (`where`/`via`/`making`/`each`/`when`, implicit `it`) through nullable clause fields, and `LambdaValue` wraps it as an opaque value. The parser takes only temp variables, optionally typed, as 3.3.9's does. Each consuming macro first checks the lambda's clauses against its shapes with `LambdaArgs.CheckClauses`, reference's lambda type signatures, in which `each` counts as `where`. `LambdaInvoker` is the one path every lambda-consuming macro then uses: it checks a typed variable's type, binds the parameter and the 1-based `pos` through `IDisposable` scope helpers, sets `it` to the item without restoring it afterwards, as reference's `apply()` does (a `making` lambda sets it to an error instead), and evaluates the clause with a fresh evaluator. An `each` lambda with no `where` accepts every item. `(for:)` filters through the same `EvalPredicate` in `Changer.FilterLoop`, each time the changer is applied. A typed variable's type is read once, when the lambda is made, into `LambdaValue`. Lambdas see the caller's store when they run; there's no closure capture.

**Datamap names** (`DataName`) are a string or a number, as in reference's JavaScript Maps; a string converts implicitly. `CheckDataName` is reference's `isValidDatamapName`: it refuses a string beside the number JavaScript reads it as, and the other way round. A number name can be read but not written or deleted through.

**Datasets** keep unique values in the order added, which is how they print. `...` and their save source sort them with `NaturalOrder`, and `is` ignores order (the 4.0 fix, applied to every profile).

## Changers

A `Changer` carries a flat list of `IChangerPatch`. Applying it builds a fresh `HookDescriptor` (enabled flag, styles, loops, revision targets, interactions, transition, live timing) by running every patch in order. First, once per application, `Changer.ForRun` runs each `(for:)`'s lambda over its values, in patch order, and an error there stops the run, as reference's `Changer.run` does: the patches after it are dropped, and the error shows only when the `(for:)` comes first. The renderer reads every flag it needs (live, verbatim, collapse, hook name) from that result, and a command `(output:)` makes keeps the changer as written, less the `(output:)`, as reference's `CustomCommand` does: it resolves it each time the command runs, and its first changer's error takes the command's place. Then it executes the descriptor: arm its `Interactions` if it has any, keeping the rest for when they're used; else run its `Loops` side by side, as often as the shortest, with any revision once per pass; else render into the targets if `Revisions` is non-empty; else push the styles, one render node holding them all, render the hook and pop. `(text-style:)` → `StylePatch`, `(for:)` → `IterationPatch` (a later loop over the same variable replaces the earlier), `(replace:)`/`(append:)`/`(prepend:)` → `RevisionPatch` (appending targets with a duplicate filter, reference's `newTargets`, so composed revisions accumulate), links, click and hover → `InteractionPatch`, the transitions → `TransitionPatch`. `Compose` concatenates patch lists, which is all `+` does. A story's `+` refuses past `Changer.MaxPatches` (1,024 patches), since a changer added to itself doubles; `Compose` itself doesn't check.

```mermaid
flowchart LR
  A["(text-style: 'bold')"] --> P1[StylePatch Bold]
  B["(if: $x)"] --> P2[ConditionalPatch]
  P1 --> C["Changer: [patches]"]
  P2 --> C
  C -->|Apply| D[HookDescriptor]
  D -->|disabled| N[nothing]
  D -->|styles| S["PushStyle … hook … PopStyle"]
  D -->|loops| L["hook once per pass"]
  D -->|revisions| R["render into each target"]
  D -->|interactions| I["armed regions, hook deferred"]
```

`Changer.Apply`'s render callback is an `Action<IRenderOutput>`: usually the live output, a placeholder's builder for each revision target, or stashed for an interaction. `EnchantmentPass.Apply` is the entry for `(change:)`/`(enchant:)`, wrapping an *already-rendered* target in the changer's style layers; the optional source tag lets the pass re-run idempotently. Once a changer's patches have run, `StyleMerge` folds their styles into one `StyleSpec`, since reference puts them all on one element: a later value replaces an earlier one, two `TextEffect`s that set the same CSS property leave the later (`PropertyOf`), and boxes, float boxes, buttons and alignments settle on the one shape the browser gives them. Transitions merge into another, the innermost layer, added only when it names a transition. On a passage link, or on something in its label (`TargetWraps.InPassageLink`), that layer is marked `PassageLink` and also carries the passage transition, for which a time on its own is enough. Each `Changer` carries the `Source` it was made from, stamped at macro calls and `+`, which is how it saves.

## Attachment and commands as values

The parser attaches a hook directly after a macro or variable and records the whitespace between as `HookGap`; the rest is decided at render (`BodyRenderer.FollowChanger`, reference's `runExpression`). Only a changer removes that gap. An error replaces the expression and a boolean shows or hides the hook, and both keep the gap; other values print, then the gap and the hook. A changer with no hook walks its siblings past whitespace, `<br>` and comments: a `+` and another expression compose (a `+` after a non-changer is prose), a hook or named hook takes it, and a command takes it at the command's own position. An expression that can't attach reports in the changer's place, and its own hook still renders. A named hook hidden by a false condition stays in the tree, empty, so a revision can still fill it.

In an expression a built-in command is a `CommandValue` (`[[…]]` is `(link-goto:)`), so `(set: $c to (go-to: "x"))` waits until `$c` reaches prose. `BuiltinCommands` records each one's 3.3.9 role: takes a changer, gives it to the hooks it reveals (`(show:)`), takes only its passage transitions (`(go-to:)` runs even under `(if: false)`), refuses one, or is an assignment, which runs when evaluated and can't be stored.

## Render tree

`Runtime/Rendering/` sits between `BodyRenderer` and `IRenderOutput`: an addressable, mutable picture of what's rendered, the analogue of reference's `<tw-hook>` DOM. `BodyRenderer` renders into a `RenderTreeBuilder`, which is an `IRenderOutput` plus `BeginHook`/`EndHook` and `BeginInteractive`/`EndInteractive`, and `RenderTreeFlusher` replays the finished tree as the flat event stream.

- `RenderHookNode` is the addressable unit (anonymous hooks get one with a null name). `RenderInteractiveNode` brackets a click or hover region. `RenderStyleNode` holds a changer's layers, its styles and then its transition, and carries `SourceEnchantment` and `SourceRegionId` tags so passes can find what they wrapped.
- `RenderLinkNode` is a container, the `<tw-link>` analogue: its label renders into it as printed markup does, macros included, and so does a `(link:)` label into its own hook. A `LinkNode` holds both halves as written. The target is markup too, rendered to a buffer for its text with changers and commands refused (`MacroContext.EvaluatingOnly`, reference's `evaluateOnly`), and `GetBrokenLinks()` checks one whose text can't change. Revisions render into the node and string targets match inside it, while styling and arming wrap *around* it, as reference's `<tw-enchantment>` does. It flushes as a flat `Link` while its label is plain prose, and as `BeginLink`/`EndLink` to an `ILinkLabelOutput` when the label carries structure.
- `HookResolver` is reference's `HookSet.hooks()`. It first works out what a reference picks without touching the page, and then wraps the characters and lines among the matches in anonymous hooks, moving a line's pieces together where it spans elements (`HookWraps`). A persistent pass tags its wraps and strips them next time, and any other macro takes them off when it's done. `TextOccurrenceFinder` wraps literal substring matches as addressable hooks, matching over the tree's flattened text so a match can cross container boundaries (reference's `findTextInNodes`), and moves every fragment of one match into a single wrap (`wrapAll`), so one match is always one node downstream.

## Revisions, hidden hooks, `(show:)` and `(hide:)`

**Revisions render in place** (`Changer.RenderInPlace`, reference's `ChangeDescriptor.render`): every target is resolved first, each gets an empty placeholder (its only child, the last or the first), and then each placeholder gets its own rendering of the hook, so side effects run once per target and a revision inside the content lands on top. A target still being written has what's written so far moved aside first (`RenderTreeBuilder.MoveAside`). The changer's styles go on the target's own element, merged into those it has (`Changer.StyleTargets`, `TargetWraps.StyleOwn`), so they style all it holds and stay there, while its transition is on the new content, or outside the styles when a `(replace:)` leaves nothing else. Matched text has no element, so it gets none. While the passage renders, a revision only reaches what's before it, after ordinals pick (`HookResolver.ResolveBefore`), and a changer written in a placeholder a revision has emptied does nothing (`WritesIntoCutContent`), as reference's orphaned expression can't find its hook. Clicks, live hooks, `(show:)` and `(rerun:)` render the same way. An `(append-with:)` changes no target: `ViewChildren` puts its parsed markup among the hook's own nodes, where `(verbatim:)` and `(collapse:)` also make their views. Once the passage has rendered, a revision's own layers come off its content (`TakeOffLayerHooks`), or a hook that revises the page for hours would nest it ever deeper.

**Hidden hooks.** `|name)[…]`, `[…](name|` and `|name)[=` set `HookNode.IsHidden`. A hidden hook, or a named one hidden by a false condition, is an empty `RenderHookNode` whose `Hidden` holds how to render it and the temp scopes it was written in. `(show:)` clears `Hidden` and renders into the node, looking in both the live tree and the one still being built, so a hook written in the same click's content can be shown. A changer written before `(show:)` styles the revealed hook, and a false one stops it. `(hide:)` moves a hook's rendered children into `Hidden.Detached`, and `(show:)` puts them back as they were. Hooks, links and the `RenderRoot` are `IHideable`; one still being built is hidden when it finishes, because reference renders a hook's content before running its macros.

## Enchantments and interactions

**Enchantments** are persistent restylings. `(enchant: target, changer)` takes a `?hook` or a string (each occurrence wrapped per pass) and a changer or a `via` lambda evaluated per non-empty match with a 1-based `pos`. The changer must be enchantable: `Changer.CanEnchant` refuses revisions (reference's `notRevisionChanger`), and a link or click in it does nothing. `?link` also picks what a `(click:)` is on, by its `RenderInteractiveNode`, once the interaction pass has run. It registers an `Enchantment`, and `EnchantmentPass.Update` runs over the finished tree after every render and dispatch (reference's `updateEnchantments()`). The pass is **idempotent**: it unwraps everything tagged with its source first, then re-applies. Lambda evaluation restores `PendingGoto`/`PendingLoad`, so pass-time macros can't clobber a dispatch's queued navigation. `(change:)` is the one-shot sibling: it applies at once through the same `EnchantmentPass.Apply`, untagged. In 3.3.9 the rest of its piece of source is on the page by then, so `LaterChanges` marks the hooks and text written after it there, and styles them when the render ends. `(enchant-in:)`, `(char-style:)` and the others that work inside one hook are changers: `EnchantmentPass.AddInner` puts their enchantments on the hook's node once it has rendered, so they go wherever the node goes, and the pass runs them among the page's, matching only what's inside (`HookResolver.ResolveInside`).

**Wraps nest as in 3.3.9** (`TargetWraps`). Reference wraps the target's own element each time and rewraps each persistent enchantment in turn, so around one target the wraps read, outermost first: every `(change:)` in the order they ran, then the enchantments and click and hover regions in the order their macros ran, then the styles on the hook's own element: its changer's, and those of whatever filled it since. A hook or link is wrapped node and all, so its contents stay its children and revisions and the empty-hook check see them unchanged; a link's own changer stays outside its wraps, as reference's `<tw-expression>` is outside its `<tw-link>`, and so does that of `(link-undo:)` or `(link-show:)`, whose label is a hook here. The page is wrapped inside, around its children, each new layer inside the page-wide ones there, whose layers get `StyleSpec.WholePage`. What's rendered after a page-wide `(change:)` moves inside it, as reference's wrap around `<tw-story>` holds it. Both passes skip an empty hook or link, as reference's `:empty` filter does, but never the page.

**Interactions** mirror enchantments. Click and hover macros take a `?hook` or a string target plus an optional changer or `via` lambda styling the *armed* region, and record an `Interaction` (target, styling, composed styles, deferred hook renderer, combo mode, once flag, kind, stable region id) rather than wrapping inline. The hook a changer is on always stands where it's written, with its name (`OwnHook`), even when a revision or a click renders its contents somewhere else. With a click or hover macro it's hidden, as in reference, and a plain macro's reveal anchor. `InteractionPass.Update` runs after the render and every dispatch: it strips every interactive wrap, re-resolves each interaction against the whole tree, wraps its matches in a `RenderInteractiveNode`, placed as above, and rebuilds the `ClickHandlers` registry. A `(link:)` label is its own region, as reference's `<tw-link>` is, so its region goes inside it. Re-resolving every pass is what makes a forward-referenced `(click: ?b)` and click chains work.

**Interactions added together** follow reference's `ChangeDescriptor`. A changer's links are one queue (`Interaction.Links`), each label taking the place of the one before, and all its clicks wait at once. Using the last link shows the hook, unless a click or a false condition holds it back. Using a click shows the next link, or the hook once none is left. What shows then goes through the changer's loops and into its revision targets, which the `-replace`/`-append`/`-prepend` combos add theirs to. `(hook:)` names what the hook renders into, so with a revision or a link it waits until then (`Changer.NameFor`).

**Dispatch.** The host reports an event with `StorySession.DispatchEvent(regionId)`. The fired interaction is dropped (single use, except `(click-rerun:)`), and its deferred hook renders in place through `RenderInPlace`, which puts the composed styles on what it fills, so `(b)+(click: ?a)[x]` reveals a bold `x`: into every reveal anchor for plain macros (found by `RenderHookNode.RevealRegionId`, a rerun replacing the last run), or into every revision target, found again at that moment (`FindTargets`). Then the passes run again and the tree flushes. A `(goto:)` in a deferred hook navigates after the dispatch. The `-goto`/`-undo` command variants register an interaction through `InteractionCommandMacro` whose dispatch navigates instead. The `(link:)` family plants its own armed label (`RenderHookNode.LabelRegionId`, also what `?link` matches) in the reveal anchor; `Interaction.RevealMode` picks how the reveal renders, a `(link-rerun:)`'s label is off the page meanwhile, and a single-use label reverts to prose first. `(link-goto:)` renders through the same `Visit(LinkNode)` as `[[…]]`. A `(link-reveal-goto:)` is a `(link-reveal:)` whose dispatch sets `MacroContext.ThenGoto`, which is followed once the event or render ends with no dialog open, unless story code has asked to move by then.

**What fires a region** is its `Kind`, which an `(action:)` in the styling changer replaces. Passage links and the links that commands show take a click whatever is attached, so there an `(action:)` adds a way: `StyleSpec.LinkAction` on the layer around the link.

**Addresses.** `(open-url:)` and `(goto-url:)` go through `TurnLog.Recall`, so playing a turn again after a dialog doesn't ask twice, and wait in the session for the next `RenderResult.Urls`. `(page-url:)` reads `StorySession.PageUrl`, a `HostSettings` value. The date macros read `StorySession.Now` through the log too, so a turn played again shows the times it first read.

**Scrolling.** A `(scroll:)` waits on its `MacroContext` for the page to be done, as 3.3.9 waits for the next animation frame, and goes with the page if the story moves on. `ScrollFinder` then finds its hooks, the flush tells it where each one begins, and the two lowerings say where that entry ends up, so `RenderResult.Scrolls` has places in the `Entries` the host gets. A number only scrolls the page or a hook that's a box itself, and an empty hook can't be scrolled to, both as measured.

**Full screen.** `(link-fullscreen:)` and `(checkbox-fullscreen:)` only ask, through `RenderResult.TogglesFullscreen`. What they show follows `StorySession.SetFullscreen`, a `HostSettings` value whose change is an event of the turn, so a turn played again sees the window change at the same place.

A deferred hook keeps the temp scopes it was armed in (`IVariableStore.CaptureScopeChain`) and renders in them with no scope of its own (`HookNode.SharesScope`), so what one link sets, the next one sees. Timed hooks do the same. Each `(for:)` pass does have its own scope, so a click finds its pass's value, and all the targets of one revision share one.

**Links bound to a variable.** `bind $v` evaluates to a `VarBindValue`: the variable, or its chain of data names with computed ones worked out, and for a temp variable the scopes in view where it was written. Only an `IControlMacro` or `(partial:)` takes one. Such a macro makes its control and sets the variable when the command runs, before a changer attached to it can hide the control (`CommandRole.Controls`), then shows it. `CyclingLinkMacro`'s label sits in a reveal anchor of its own, which each click renders the next string into. After every write to a variable `MacroContext.VariableWritten` tells the page's `2bind`s, which render again at once if they're still on the page.

**Input controls.** `TextFieldMacro`, `DropdownMacro`, `CheckboxMacro` and `MeterMacro` each plant a `PageControl`, whose `RenderControlNode` holds the `InputControl` the host draws, replaced by a new one at each change. Its label is a hook inside that node, rendered again when the variable changes. `EnterText`, `SetChecked` and `ChooseOption` write the variable, tell the followers, and finish as a dispatch does, except that they return null when the host's own control already shows everything that changed. `MacroContext.ForgetLostControls` drops the controls, followers and links that left the page, so a `(live:)` hook that makes one each time it renders doesn't pile them up.

**Dialogs.** A render runs to its end in one call, so it can't wait for the player. Instead the session plays the turn again from its start once there's an answer.

- `TurnLog` keeps what the turn started from (`TurnStart`) and everything from outside that happened in it, with the time: clicks, uses of controls, ticks in which a timed hook rendered, answers, and what the game's macros and its storage gave. Nothing outside the session is asked twice, and the random numbers start from the same place, so the turn comes out the same.
- A dialog macro calls `MacroContext.Ask`, which renders the message into its own `RenderRoot`. If the log has an answer next, it's the macro's value. If not, `MacroContext.Dialog` is set, which halts the render as a `(goto:)` does. Text after it still shows, as in 3.3.9, and every macro call gives `MacroContext.Waiting`, an error the page doesn't show.
- Pressing a button adds the answer to the log, and `StorySession.CarryOn` returns to the turn's start and plays the log. A click or a control in the message is logged and played the same way. Region and transition ids come out the same too, and none given since is used again, so a host's drawn page stays valid.
- The fuzzer plays each of its stories with and without a dialog after every step, and the two must match.

Anything new that story code can read from outside the session has to go through `TurnLog.Recall`, or an answer could change what came before it.

## Timed hooks

`(live:)`, `(after:)`, `(event:)` and `(more:)` set `HookDescriptor.Live`, and the renderer registers a `LiveHook` instead of rendering. Each `StorySession.Tick` is one frame, as each animation frame is for reference's `runLiveHook` in `ts/section.ts`: a `(live:)` hook starts counting on the first frame after it's made, renders once its delay has passed, replacing what it showed, and counts again, so it renders at most once a frame; a render that runs `(stop:)` ends it. An `(after:)` hook renders once, on the first frame after `time` passes its delay, and a held input takes its second number off the delay. An `(event:)` hook evaluates its `when` lambda on every frame, when its turn among the others comes, in the temp scopes it was written in, and renders once it's true. An error takes the macro's place and ends the event. A frame in which hooks were only checked returns null, and if it changed no variable and drew no random number, `TurnLog.WasIdle` keeps just the latest such frame, or a turn that waits would soon be too long to play again for a dialog. A hook whose node was replaced keeps rendering off the page, as reference's does, so its macros still run. `time` reads the clock `Tick` moves, reset when a passage is entered.

An `(after-error:)` hook is planted the same way, in `MacroContext.ErrorHooks`. `RenderTreeBuilder.Error` shows those already waiting, which is why an error before one doesn't count.

## Whitespace, printed markup and limits

`{…}`/`{=` parse to `CollapsedNode` and render as a `RenderHookNode` marked `WhitespaceMode.Collapse`; printed output inside is marked `Preserve`. `WhitespaceCollapser` runs over the page once the passage has rendered, before the interaction and enchantment passes. Reference collapses each hook as it ends, before the macros after it have printed, so a hook that would lose its last space there is marked as it renders (`BodyRenderer.NoteEnd`). After that, each later render — a click's reveal, a revision it runs, a live tick, `(show:)`, and every hook rendered inside one — collapses on its own as it finishes, through `WhitespaceCollapser.CollapseRendered`, and leaves the rest of the page alone, as reference's `Section.execute` collapses each render. A sentinel node marks where reference's first new node ends, since the before and after text it looks for are taken from there. A revision or deferred hook keeps the whitespace rule of where it was written. A named hook also keeps an `Original` on its `RenderHookNode`, its contents as written in the temp scope chain where it was written, which `(rerun:)` renders into it again through the same `ShowMacro.RenderInto` that reveals a hidden hook. `(after:)` and `(live:)` hooks get none, as 3.3.9 doesn't rerun them. Markup printed inside a span is written there too, so a renderer for printed markup, a printed code hook or a displayed passage starts inside the span, and a revision in it collapses where it lands, as 3.3.9 does. A `(collapse:)` changer renders its hook's contents in a `CollapsedNode`, as if `{…}` were written inside it, and a command it's attached to renders in one with its own printed text unmarked, since reference puts `[collapsing=true]` on the expression itself. That happens only while the passage renders: reference collapses `[collapsing=true]` elements as the passage ends, and a later render looks at a hook's parents alone, so a hook or command it shows after a click or a delay keeps its whitespace, as 3.3.9 measured. A revision a later render runs marks a target outside that render's content, so it doesn't collapse either (`RendersLater`). In printed output inside a span, a hook rendered in place keeps its whitespace when it renders later, while a revision written there collapses where it lands (`CollapsesWhenRendered`), and a span written in printed output collapses its own contents. The page walk that decides a later render's collapse treats printed output as outside the span, as `collapse()` skips text inside a `<tw-expression>`.

**Pieces of HTML.** Reference renders the passage, each hook's contents and each printed string as separate pieces of HTML, and a browser closes what a piece leaves open at its end. `HtmlPieces` does the same with the tags an author writes: each render a `BodyRenderer` starts and each hook's contents is a piece, and its end sends end tags for what it left open. A `{…}` continues its parent's piece. Void elements, self-closing tags, whole elements and `p` open nothing, an end tag closes the nearest of its name and what's inside it, and inside an open `script`, `style` or `textarea` other tags are text. The startup, header and footer passages around a passage are in its piece, each in reference's `<tw-include>` element, whose end tag a browser ignores when a special element such as `div` is open inside it, and otherwise closes everything there, reopening formatting elements such as `b` for what follows. Inside a `script`, `style` or `textarea` one leaves open, the next one's start tag is text, so that one carries on.

**Character references** decode as the HTML Standard's tokenizer decodes text, from a table `tools/character-references.mjs` generates from WHATWG's `entities.json` (`CharacterReferences`, public, so a host can decode attribute values too). Harlowe parses each piece with jQuery, which takes one with no `<` and nothing matching `&#?\w+;` as text without parsing it, so a piece of only text, with no line break, keeps a reference without its semicolon as written. Link labels are inside a link element, so they always decode; verbatim text, passage names, link targets, errors and `Html` never do. Decoding comes before `{…}` collapses whitespace, and string targets see decoded text.

**Printed markup.** A string printed into prose (`(print:)`, `$var`, any macro's string result) is tokenized and parsed under the story's profile and rendered in its own temp and conditional scope, as a `(display:)` is. Arrays print per item, and other values print literally (a changer through `HarloweValue.OfLiteralText`, which saves as its `(print:)` call). Hook markup with no partner stays literal, as in reference's front-token demotion, while `[=` is an unclosed hook running to the end of its container.

**Limits.** `MacroContext.EnterNestedRender` bounds `(display:)` and printed markup by depth and by a per-render budget of expanded source, which each revision target's rendering also spends. `MaxRenderNesting` (128) caps open hooks plus nested renders so a recursive story can't overflow the host's stack. `TrySpendOnTargetWalk` limits how much page-searching the targeting macros do per render or dispatch — each macro's search, and each hook a `(show:)` reveals, since finding its place is another search — and refuses them once the page is `MaxTargetedTreeDepth` (512) deep, because each one can add a wrapping layer every later walk recurses through. `(for:)` passes, the length of the arrays `(range:)`, `(repeated:)`, `(interlaced:)`, `(permutations:)` and `(split:)` make, print depth and a changer's size have limits of their own (`MACRO-DIVERGENCES.md` #35), and those array macros, `(count:)`, `(joined:)`, `(split:)`, `(trimmed:)` and `(str-replaced:)` also spend the per-render budget.

Flat source can build a deep tree too. The parser builds `a + b + c` in a loop, so the tree's left side is as deep as the chain is long, and the evaluator, `MarkupPrinter` and `BodyWalker` walk that side in a loop. A changer's styles are one layer, which shares a `RenderStyleNode` with its transition, so applying a changer adds one level to the render tree however long the chain is. Recursing per operator or per layer overflowed a 512 KB stack, the smallest default among common host threads and what the limits are measured against.

## Custom macros and typed variables

`Runtime/CustomMacroRunner.cs` and `Runtime/Macros/CustomMacroMacros.cs` follow reference's `ts/macrolib/custommacros.ts`. A code hook (`[` in argument position) parses into `CodeHookNode` and evaluates to a `CodeHookValue`. A hook read back from a save keeps only its source and parses on first use under the *story's* profile, because save values lex under `SaveFormat`. `(macro:)` builds a `CustomMacroValue` from `TypedVarValue` parameters; a name with a `$`/`_` sigil is a call (`MacroNames.IsCustomCall`, checked before `Normalize`, which would turn `(_a:)` into `(a:)`). The runner type-checks, binds the parameters in an isolated temp scope and renders the body into a throwaway tree, so its prose never shows, and any error in it becomes one summary error. `(output-data:)`/`(error:)` return a `CommandValue` that sets the `CustomMacroFrame` when it runs in prose, and `MacroContext.RenderBlocked` then stops the body. `(output:)` is a changer whose `OutputPatch` makes `BodyRenderer.CaptureOutput` keep the hook, changer and visible temps as a custom command instead of rendering it. Commands save through the engine-only `(custom-command:)` macro, which only a restoring context can run. Recursion is bounded by `MaxRenderNesting`, the runner's expression-depth limit and `EnsureSufficientExecutionStack`.

**Typed variables.** `-type` evaluates to a `TypedVarValue`, and `WriteVariable` is the one store-write path, applying reference's `canSet`. Story restrictions live on the store and ride the timeline as `Moment.TypeDelta`. A restricted variable can't lose a value to `(move:)` in 3.3.9.

## `startup`, `header` and `footer` passages

`PageParts` is the passages that make one page, in order: those tagged `startup` in the first turn, those tagged `header`, the passage, and those tagged `footer`. They share one temp scope, one frame and one piece of HTML. Under Harlowe 3 an unclosed `[=` or `{=` in one part takes in the parts after it, so a header can style or hide the whole page (`HarloweProfile.UnclosedMarkupRunsOn`). As in 3.3.9, the next part goes last among the nodes before it, so it also lands in the alignment, column, heading or list item they end in: `PageParts.NodesOf` copies the nodes along that path and adds a `RestOfPageNode`, which renders the remaining parts where it stands. A heading that no line break ends does the same under every version, so a header passage of only `# Title` puts the page in its `<h1>`, until a heading in the passage ends it.

## Storylets and metadata

`PassageMetadata` is what the passages declare with `(storylet:)`, `(urgency:)`, `(exclusivity:)` and `(metadata:)`. The session reads it in its first render, and again when a passage has changed. A walk of each body finds the calls and refuses the misplaced ones, and the rest run in a context of their own, with empty variables, no visits and random numbers the story doesn't share. `(passage:)` adds the result to its datamap. The errors go before the first page.

`OpenStoryletsMacro.Find` runs the conditions, for `(link-storylet:)` too. `MacroContext.EvaluatingOnly` makes what depends on the page an error in them, and `VisitsOf` makes `visits` count the storylet's own. `InStorylet` stays set in a custom macro a condition calls, so that none can look for storylets from inside one.

## Temp variable scoping

Temp variables (`_foo`) live in a stack of dictionaries inside `HarloweVariableStore`. Every `Visit(HookNode)` pushes a fresh scope that ends with the hook. `Set` walks inner to outer and writes to the nearest existing declaration (reference's parent-walking `set()` in `ts/internaltypes/varref.ts`: "inner hooks can modify outer hooks' values"), so a shadow takes the write; a fresh declaration lands innermost. A displayed passage is its own scope. Story variables share one flat dictionary.

## Save / load

The code is in `Runtime/Saving/`. `Goto` pushes present to past and clears the future; `Undo`/`Redo` move the present between them. Each `Moment` holds its turn's forward `$`-variable delta, its auto-`(goto:)` redirect trail and sparse RNG state `(Seed, SeedIter)`. Undo, redo and load restore the store and RNG to the turn's start and re-render it; `MulberryRng`, reference's mulberry32, makes `(random:)` reproduce. A Moment's `Seed` is the seed at its turn's end, set on the first turn and wherever `(seed:)` changed it, and `RestoreRng` starts a turn from the latest `Seed` and `SeedIter` recorded before it, or from the session's initial seed; so a replayed `(seed:)` takes effect where it stands. A save records that initial seed apart only when the first turn reseeded (blob version 5).

`(forget-undos:)` erases turns from the start of the timeline into `ForgottenTurns`, a base under the moments that remain: their variables, type restrictions and RNG state as the last erased turn left them, how many turns were erased, and the passages each entered, for `(history:)` and `visits`. Store and type rebuilds and `RestoreRng` start from it. `(forget-visits:)` records on the present `Moment` how many turns from the start of the game have their visits forgotten, counted with the erased ones; `(history:)` skips that many, taking the largest count any turn holds, so an undo undoes it. A restored turn's count is cleared before it re-renders, and its macros set it again. An erased turn whose visits are forgotten is dropped from `ForgottenTurns.Visits`, leaving its count. Erasing the last past turn turns each `(link-undo:)` on the page into its second string (`LinkUndoMacro.ShowAlternatives`).

The debug-only `(mock-visits:)` and `(mock-turns:)` run only when the host sets `StorySession.DebugMode`. Each records its value on the present `Moment`. The latest turn to set one decides, so `(history:)` starts with the mock visits, `visits` counts them, and `turns` adds the mock turns. A restored turn's mock calls are cleared before it re-renders, as its `(forget-visits:)` count is, and `ForgottenTurns` keeps the latest erased ones.

Serialisation is **source-based**, as in reference's `varscope.ts`: `HarloweValue.ToSource()` emits Harlowe source that `SaveSerializer` lexes and evaluates again on load, and a `Changer` carries the `Source` stamped when it was made. `SerialiseTimeline` writes a version-wrapped JSON moment array (an empty turn compresses to a bare passage name). `DeserialiseTimeline` is atomic and validating: a vanished passage, a corrupt value or a newer version is an error and nothing half-installs. `SaveBlobVersion` stamps each blob with the lowest version that can represent it (`TurnData` 2, `DeletedVariables` 3, `TypeRestrictions` 4, `Seeds` 5, `ForgottenTurns` 6, a root `forgotten` object and a moment's `forgetVisits`; `Mocks` 7, a moment's or the erased turns' `mockVisits` and `mockTurns`), pinned by a golden test that a session using none of them writes byte-identical version-1 blobs. Saves lex under `HarloweProfile.SaveFormat` and never follow the story's profile, because blob source is engine-written. What `(source:)` shows is a separate walk, `DisplaySource`, written as 3.3.9 writes it: it drops a named colour's alpha, for one, which a save can't. It shows a changer from the calls it was made from (`Changer.Calls`, canonical names with arguments as reference stores them), which are recorded even when a save source can't be. `PrintedText` is the markup `(print:)` makes of a value before rendering, which `(verbatim-print:)` shows.

`(load-game:)` stages `MacroContext.PendingLoad`, and the session installs the loaded timeline after the render; loading again from a just-loaded passage is refused by the `_loadedGame` loop guard, which any new-turn navigation clears. `LoadGame` and `LoadGameFromString` arm the same guard.

`ISaveStorage` is frozen at its four members, as `IRenderOutput` is at its eight. A backend that can say why a call failed also implements `IReportingSaveStorage`, whose `LastError` the session reads after a failed read or write: a read that fails with a reason is reported as a save that can't be read rather than an empty slot. A save's display name is empty unless the story or host gives one, as in Harlowe.

## Compatibility profiles

`HarloweProfile` carries one get-only `bool` per deliberate difference between Harlowe majors, with `V3`/`V4`/`Latest`/`SaveFormat` instances and `Resolve(formatVersion)` reading the leading major. `HarloweStory.Profile` computes from `FormatVersion` on each call, so it can't go stale, and a host override is passed to the loader (`new HarloweStory(html, profile)`, `new TweeReader(profile)`), because lexical switches are decided before any property could be set. The tokenizer reads parse-time switches and `MacroContext.Profile` runtime ones. `COMPATIBILITY.md` is the switch inventory, and `CompatibilityProfileTests` fails on any switch that changes nothing, because this class of bug drifts silently.

## HarloweValue tagged union

| Kind | Raw payload | Notes |
|---|---|---|
| `Number` | `double` | Prints as JavaScript does: plain digits from `0.000001` to `1e21`, exponents outside, `0` for negative zero. |
| `String` | `string` | Code-point aware: `length`, indexing and slicing treat astral characters as one. |
| `Bool` | `bool` | The only truthy kind; everything else is falsy regardless of contents. |
| `Array` | `List<HarloweValue>` | Deep-copied by the variable store on snapshot. |
| `Datamap` | `Dictionary<DataName, HarloweValue>` | Same. A `DataName` is a string or a number; a string converts implicitly. |
| `Dataset` | `List<HarloweValue>` | Unique values in the order added, which is how it prints. `...` sorts it, and `is` ignores order. |
| `Changer` | `Changer` | Patches plus the source it was made from. |
| `Lambda` | `LambdaValue` | The AST, compared by reference. |
| `HookName` | `HookNameValue` | A `?name` query resolved lazily against the tree. |
| `Colour` | `ColourValue` | Immutable sRGB plus alpha, reference's `ts/datatypes/colour.ts`. |
| `Datatype` | `DatatypeValue` | One interned instance per type name, reference's `ts/datatypes/datatype.ts`. A string pattern is one too, with its own `PatternDefinition`, reference's `ts/datatypes/pattern.ts`. |
| `CodeHook` | `CodeHookValue` | A `[markup]` value; prints as its markup and compares by source. |
| `TypedVar` | `TypedVarValue` | A `-type` binding, for `(macro:)` parameters and restricted assignment. |
| `VarBind` | `VarBindValue` | `bind $v` or `2bind $v`, for input macros. |
| `CustomMacro` | `CustomMacroValue` | What `(macro:)` returns. |
| `Command` | `CommandValue` | A built-in or custom command waiting to reach prose. |
| `Determiner` | `DeterminerValue` | `some of $a`, `all of $a`, `start of $a` or `end of $a`, for comparisons only; can't be stored or given to a macro. Compared by reference. |
| `Error` | `string` (message) | Short-circuits every operator; surfaces through `IRenderOutput.Error`. |

Equality is structural and recurses into collections. Errors propagate through every operator handler — the runtime hot path has no `try/catch`.

## Where to add things (contributor cheatsheet)

| Adding... | Touches |
|---|---|
| **A new value-producing macro** (e.g., `(upper:)`) | Subclass `IMacro` in `Runtime/Macros/`, register in `StandardMacros.RegisterAll`. |
| **A new changer macro** (e.g., `(text-color:)`) | Same, but return a `Changer.FromStyle(new StyleSpec { Color = ... })`. Engine integrations decide rendering. A transition field goes through `Changer.FromTransition` instead, so it merges into the one transition layer. A new `StyleSpec` field or `TextEffect` also needs its rule in `StyleMerge`, or `StyleMergeTests` fails. |
| **A new `HarloweValue` kind** | Extend `HarloweValueKind` enum, add factory + accessor on `HarloweValue`, update `Equals`/`GetHashCode`/`ToHarloweString`/`ToSource`/`IsTruthy`. |
| **A new body AST node** | Add the class under `Ast/Body/`, add `Visit` to `IBodyVisitor`, implement on every visitor (`BodyRenderer`, `MarkupPrinter` and the three collectors in `BodyVisitors.cs`). Body parser needs a recognizer. |
| **A new expression AST node** | Same, against `IExpressionVisitor` (`ExpressionEvaluator`, `MarkupPrinter`, `ReferenceCollector`). |
| **A new operator** | Add to `WordOperators` (or scanner) in `HarloweTokenizer`, add precedence entry to `HarloweExpressionParser.BinaryOps` / `UnaryPrefixOps`, handle in `ExpressionEvaluator.Apply` (binary) or `Visit(UnaryOpNode)`, mirror precedence in `MarkupPrinter`. A new comparison also goes in `ExpressionEvaluator.ComparisonOperators` and the parser's `ComparisonSpellings`, which make it set `it` and take part in elision. |
| **A new render channel** | Never add to `IRenderOutput`. Add a capability interface and an `OutputFeatures` flag, give `OutputFeatureAdapter` its forward-or-lower logic, add the `Kind` and `Entry.ReplayTo` case, implement on `BufferedRenderOutput`, `RenderTreeBuilder` and `HtmlRenderOutput`, and emit from wherever produces it. |
| **A difference between Harlowe majors** | A `HarloweProfile` switch, a `COMPATIBILITY.md` row, and a probe in `CompatibilityProfileTests`, by the steps in `COMPATIBILITY.md`. |

The visitor pattern's compile-time exhaustiveness is the safety net — adding a node type without updating every visitor is a build error, not a runtime surprise. A runtime change should also be checked against real Harlowe with `tools/bench/verify.mjs`.

## File map

All source is under `HarloweParser/`.

- `HarloweStory.cs` — the story: metadata, passage index, the story's JavaScript and stylesheet (with `CodePassage.cs`), loading, the editing API (`AddPassage`, `RemovePassage`, `RenamePassage` with inbound-link rewrite) and the three load-time diagnostics. `HarlowePassage.cs` (Pid, Name, Body/RawBody, Tags, Branches, Ast, Position, IsDirty) and `Branch.cs` (Text, Name) are the data models.
- `BrokenLink.cs`, `ParseError.cs`, `CompatibilityNotice.cs` — the diagnostics' entries, each with a printable `Message`. `BodyVisitors.cs` holds the visitors that collect them.
- `HarloweProfile.cs` — the compatibility profile. `HarloweParseException.cs` — the loader's one exception. `Ordinals.cs` — `1st`, `2ndlast`, `last` and ranges such as `2ndto4th`, shared by the tokenizer, the evaluator and the `?hook's 1st` fold.
- `NameLetters.cs` — the letters Harlowe allows in variable, property, hook and macro names.
- `Tokens/` — `HarloweTokenizer`, `Token`, `TokenType`, `MarkupFronts`.
- `Parsing/` — `TokenCursor`, `HarloweBodyParser`, `HarloweExpressionParser`.
- `Ast/Body/`, `Ast/Expression/` — the two trees and their visitor interfaces.
- `Twee/` — `TweeReader`, `TweeWriter`, `MarkupPrinter`, and the minimal `JsonReader`/`JsonWriter` that keep a JSON library out of consumers.
- `Runtime/` — the session and evaluation:
  - `StorySession` (the engine surface; dialogs are in `StorySession.Dialogs.cs`, with `TurnLog` and `PageDialog`), `Moment`, `TurnRecord`, `IRng`/`MulberryRng`, `IEvaluationContext`.
  - `HarloweValue`/`HarloweValueKind` and the value types (`ColourValue`, `DatatypeValue`, `DataName`, `LambdaValue`, `HookNameValue`, `CodeHookValue`, `TypedVarValue`, `CustomMacroValue`, `CommandValue`, `DeterminerValue`), `Datasets`, `NaturalOrder`, `CodePoints` (code-point string helpers).
  - `ExpressionEvaluator`, `LambdaInvoker`, `IVariableStore`/`HarloweVariableStore`, `IMacro`/`MacroContext`/`MacroRegistry`/`IMacroInvoker`, `BuiltinCommands`, `CustomMacroRunner`, `PassageMetadata`.
  - `BodyRenderer` (with `HtmlPieces`, the HTML each piece leaves open, and `PageParts`, the passages that make a page), `CharacterReferences` and its generated `CharacterReferenceTable`, `Changer`, `ChangerCall` (a call a changer was made from), `ChangerPatches` (every `IChangerPatch`), `HookDescriptor`, `StyleSpec`, `StyleMerge` (makes a composition's styles one layer), `BoxSpec`, `FloatBoxSpec`, `ButtonSpec`, `AlignBlockSpec`, `ColumnSpec`, `Sides` (with `BorderLine`, `CornerRadii` and `TextRotation`), `TextAlignment`, `PassageTransition` (and `PassageMove`, the two a command gives), `TextEffect`, `Enchantment`/`EnchantmentPass`, `Interaction`/`InteractionPass`, `InteractiveRegion`/`InteractionKind`, `LiveHook`.
  - `IRenderOutput`, `ILinkLabelOutput`, `IControlOutput`, `InputControl`/`InputControlKind`, `StoryDialog`/`DialogButton`, `OutputFeatures`/`OutputFeatureAdapter`, `BufferedRenderOutput`, `RenderResult`, `HtmlRenderOutput`.
- `Runtime/Rendering/` — the render tree: the node types, `RenderTreeBuilder`, `RenderTreeFlusher`, `HookResolver`, `TextOccurrenceFinder`, `WhitespaceCollapser`, `TargetWraps` (where an enchantment's, a `(change:)`'s or a region's wrap goes).
- `Runtime/Saving/` — `SaveSerializer`, `DeserialiseResult`, `SaveBlobVersion`, `ISaveStorage`/`IReportingSaveStorage`/`InMemorySaveStorage`, `SaveKeys`, `SavedGameInfo`.
- `Runtime/Macros/` — one class per macro or family, wired up by `StandardMacros.RegisterAll`. Shared helpers: `LambdaArgs` (a variadic macro's items and a lambda's clause check), `StyleValueValidator` (refuses CSS-structural characters in style values), `RevisionChangers`, `EnchantmentMacroSupport`, `InteractionChangers` (in `InteractionMacros.cs`, beside `InteractionMacro` and `InteractionCommandMacro`), `LinkMacroSupport`, `ColourArgs`, `SizingLine` (the `"=XX="` lines of `(box:)`, `(float-box:)` and `(button:)`), `WholeNumbers` (Harlowe's integer argument types), `Subset` (the positions `(substring:)` and `(subarray:)` share), and `ArrayMacroSupport` beside the array macros in `ArrayMacros.cs`. `StringPatterns` sits beside the string macros in `StringMacros.cs`. `(source:)`, the verbatim macros and `(collapse:)` are in `SourceMacros.cs`, over `DisplaySource` and `PrintedText` in `Runtime/`. The styling changers are `TextStyleMacro`, `TextColorMacro`, `BackgroundMacro`, `FontMacro`, `TextSizeMacro`, `OpacityMacro`, `AlignMacro`, `BoxMacro`, `FloatBoxMacro`, `ButtonMacro`, `BorderMacros` (with the corners, indent and rotations) and `TransitionMacros`.

Tests are in `HarloweParser.Tests/`, by area (`Runtime/`, `Runtime/Macros/`, `Runtime/Rendering/`, `Runtime/Saving/`, `Twee/`), including the idiom harness `TestFiles/feature-coverage.twee` + `FeatureCoverageTests`. `TestFiles/testFile.html` is an 8-passage sample story.

---

## Glossary

| Term | Meaning |
|---|---|
| **Passage** | A unit of content in a Twine story — typically a scene, a screen, or a node in a branching narrative. Identified by name. |
| **Hook** | A `[bracketed]` region of body content. Optionally named (`\|name>[content]` or `[content]<name\|`) for later targeting. Macros can attach to a hook to wrap or transform it. |
| **Link** | `[[display->target]]` — a passage-to-passage navigation. Four forms: `[[name]]` (self-targeting), `[[text->target]]` (canonical), `[[text\|target]]`, `[[target<-text]]`. |
| **Macro** | `(name: args...)` — Harlowe's function-call syntax. Acts as a command (`(set:)`, `(goto:)`), value producer (`(random:)`, `(a:)`), or changer (`(text-style:)`). |
| **Changer** | A value that wraps an attached hook in styling or behavior. Composes via `+`. Engine consumes as semantic events; built-in `HtmlRenderOutput` translates to HTML for the web. |
| **Lambda** | `_x where _x > 5` — a temp variable, optionally typed, with clauses (`where`/`via`/`making`/`each`; `when` deferred). Consumed by collection macros (`(find:)`, `(altered:)`, `(folded:)`, `(for:)`, etc.). |
| **TypedVar** | `num-type _x` — a typed parameter binding. The `-type` suffix is recognized at lex time. |
| **Story variable** | `$foo` — persists across passages; each turn records what it changed, for undo and saves. |
| **Temp variable** | `_foo` — belongs to the hook it's set in and ends with it. |
| **`it`** | The value being worked on: in `(set: $x to it + 1)`, `$x`'s current value; after `$a > 2`, `$a`. |
| **Twee** | Plain-text source format for Twine stories. Single file, `:: PassageName` headers at column 0. Git-friendly alternative to the HTML export. |
| **StoryData** | Special Twee passage carrying story-level metadata as JSON (`ifid`, `format`, `start`, etc.). |
| **`(goto:)` redirect** | Setting `MacroContext.PendingGoto` aborts the current render and follows the redirect. The session caps consecutive redirects at `MaxGotoDepth` to avoid loops. `(undo:)` halts the same way through `PendingUndo`, and the session then undoes the turn and renders the one before. |
| **Forgotten turns** | Turns `(forget-undos:)` erased from the start of the timeline. They can't be undone to, but they still count for `turns`, and their variables and visits stay, in `ForgottenTurns`. |
| **Debug mode** | Reference Harlowe's `options.debug`, which Twine sets when it tests a story. Here the host sets it, as `StorySession.DebugMode`. Only `(mock-visits:)` and `(mock-turns:)` depend on it. |
| **In-prose error** | A failed expression renders inline through `IRenderOutput.Error` rather than throwing. The rest of the passage continues. |
| **Profile** | The set of Harlowe-major behaviours a story runs under, chosen from its declared `format-version`. |
