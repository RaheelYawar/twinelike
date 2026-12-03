# Story JavaScript and stylesheet, and small host additions

Plan, 2026-12-03, revised after Gemini 4 Neon's review, and built the same day. Measured afterwards, 40 new tests pass, walks of `early-in-the-morning` match real 3.3.9 at all 370 steps, and every bench suite and spec count is unchanged. A host that plays stories outside a browser needs to know about a story's JavaScript and stylesheet, even though it can't run them. Twinelike loses both today:
- From Twine HTML, both are dropped.
- From Twee, a passage tagged `script` or `stylesheet` becomes an ordinary, playable passage.

The same slice adds three small host-facing members.

## What the specs and compilers do

- **Twee 3 spec, "Special Tags":**
  - `script` "Signifies that the passage's contents are JavaScript code. Maps to the `<script type="text/twine-javascript">` node."
  - `stylesheet` "Signifies that the passage's contents are CSS style rules. Maps to the `<style type="text/twine-css">` node."
- **Twine 2 HTML output spec:**
  - The Story JavaScript "is kept within a single `<script>` element with its `type` attribute set to `text/twine-javascript`. Historically, the `id` attribute was set to the value `twine-user-script` and `role` attribute set to the value `script`".
  - The stylesheet is the matching `<style type="text/twine-css">`, historically `id="twine-user-stylesheet"` and `role="stylesheet"`.
  - Twine writes both elements in every export, empty when the author wrote nothing.
- **Tweego, compiling** (`storyout.go`):
  - Passages tagged `script` go into the one `<script>` element, and those tagged `stylesheet` into the one `<style>` element. A passage with both tags counts as a script.
  - Two or more are joined, each headed by a comment such as `/* twine-user-script #1: "name" */`.
  - None of them is written as a `<tw-passagedata>`: the loop skips `p.tagsHasAny("script", "stylesheet", "Twine.private")`.
- **Tweego, decompiling HTML** (`storyload.go`):
  - A non-empty element becomes a passage, `Story Stylesheet` tagged `stylesheet` or `Story JavaScript` tagged `script`.
  - Elements empty after trimming are skipped, "because most (all?) versions of Twine 2 habitually append newlines to the nodes".
- **Extwee** (`Story.js`): `passages` "Does not include `StoryData`, `StoryTitle`, or `script`/`stylesheet`-tagged passages". Their text is appended to `storyJavaScript` and `storyStylesheet` instead.

## Design

### Story JavaScript and stylesheet

- **The model.** The story keeps its code passages internally. Each has a kind, script or stylesheet, decided once: `script` wins when a block has both tags. Each also records whether it came from Twee, so the writer can tell preserved blocks from ones it has to name.
- **The properties.** `HarloweStory.StoryJavaScript` and `StoryStylesheet` join their kind's code passages with `\n`, leaving out any that are empty or only whitespace. So they never invent a newline, and they're empty when there's no code.
- **The setters.**
  - Setting a property replaces its kind's code passages, and only that kind's, with one passage made from the value.
  - `null`, an empty string or whitespace clears the kind, so it reads back empty.
- **`HasStoryJavaScript` and `HasStoryStylesheet`** say whether the property is non-empty. Hosts use them to warn that the code won't apply.
- **HTML.** The loader walks the direct children of the story's `<tw-storydata>`, as the HTML output spec and Tweego place them.
  - A `<script>` counts if its `type` is `text/twine-javascript`, its `id` is `twine-user-script`, or its `role` is `script`. A `<style>` counts the same way for CSS.
  - `type` and `role` are compared ignoring ASCII case. `id` matches exactly, as HTML ids do. Each element is taken once.
  - The element's raw `InnerHtml` is taken, not entity-decoded, as a browser treats script and style content.
  - Elements that are only whitespace are left out, as Tweego leaves them out, so Twine's habitual `<script>\n</script>` gives no code.
  - A `<tw-passagedata tags="script">` stays an ordinary passage, as it is in Harlowe.
- **Twee.**
  - `TweeReader` checks `StoryTitle` and `StoryData` by name first, as now.
  - A block tagged `script`, or else `stylesheet`, then becomes a code passage, keeping its name, tags, position and text, in source order. It stays out of the playable passages, as in Tweego and Extwee.
  - Matching is by tag only. A passage named `Story JavaScript` without the tag stays an ordinary passage.
  - Code passages share the passage namespace: a name used twice, code or not, is the `HarloweParseException` a duplicate name is today.
  - A `[script startup]` block is code and never runs as a startup passage. A `StoryData` `start` naming a code passage leaves the start unresolved.
- **Writing Twee.**
  - `TweeWriter` writes the code passages after `StoryData` and before the story's passages. A preserved block goes out unchanged, through the same name, tag, metadata and body escaping as a passage, empty bodies included.
  - A code passage made from HTML or a setter is written as `Story Stylesheet` tagged `stylesheet`, or `Story JavaScript` tagged `script`, which are Tweego's names. When a passage already has that name, it gets ` 2`, ` 3` and so on.
- **Caveats, in the docs:**
  - The Twee 3 spec defines no escape for content lines that start with `::`. CSS can start a line that way (`::selection`). Twinelike's own `\::` escape round-trips through Twinelike, but Tweego and Extwee would keep the backslash.
  - A passage tagged `script` or `stylesheet` through `AddPassage` or an HTML `tw-passagedata` stays playable, but becomes code when written to Twee and read back.
- **Editing API.** `AddPassage` is unchanged. Only `TweeReader`, the HTML loader and the two setters make code passages.
- **What changes for stories.** A Twee story's code passages leave `Passages`, `PassageCount`, `GetBrokenLinks()`, `GetParseErrors()`, `(passages:)`, visits, startup passages and pid numbering. That matches Harlowe, which never sees them as passages.

### Story count for HTML

`HarloweStory.CountStoriesInHtml(string html)` is a static method returning how many `<tw-storydata>` elements the parsed document holds: 0 for anything that isn't a Twine story, more than 1 for an archive. It counts elements, so a comment or a script that mentions `tw-storydata` doesn't count. A null argument throws `ArgumentNullException`, as every public method's does; an empty string is 0. It lets a host tell a non-Twine page or an archive apart from a broken story without parsing HTML itself; HtmlAgilityPack is internal to the merged `twinelike.dll`.

### Undo and redo availability

`StorySession.CanUndo` and `CanRedo` are true exactly when `Undo()` and `Redo()` would succeed: `_past.Count > 0` and `_future.Count > 0`, the checks `Move` makes. A host can show its back and forward buttons enabled or disabled without changing state.

### Bench walks for `early-in-the-morning`

The pinned story gets `"walks"` in `tools/pins.json`, recorded on real 3.3.9, with `expected.json` updated. It's a branching story with no macros, so its walks check plain passages and links end to end.

## Tests

- **HTML:**
  - elements matched by `type` and `role` in any case and by `id` exactly, each only once, and only as direct children;
  - empty and whitespace-only elements give no code, and neither do several of them together;
  - an empty element beside one with code;
  - an archive, where only the first story's elements count;
  - raw text kept, with `&amp;` and `</` inside strings;
  - `HasStory*`;
  - `<tw-passagedata tags="script">` stays playable.
- **Twee:**
  - code blocks kept out of `Passages`, `PassageCount`, `GetBrokenLinks()`, `GetParseErrors()` and `(passages:)`;
  - `[script stylesheet]` counts as a script;
  - matching by tag, not name;
  - `StoryTitle` and `StoryData` win over the tags;
  - consecutive pids;
  - duplicate names between code and playable passages throw;
  - `[script startup]` doesn't run;
  - a `start` naming a code passage is unresolved.
- **Setters:**
  - `null`, empty and whitespace clear;
  - setting one kind leaves the other alone, including a `[script stylesheet]` block.
- **Round-trip:**
  - Twee to Twee keeps code passages' names, tags, positions, empty bodies and text, escaped names and tags included;
  - CSS with a line starting `::selection` comes back whole;
  - HTML to Twee writes the two Tweego-named passages only when they have code;
  - a playable passage already named `Story JavaScript` makes the written code passage `Story JavaScript 2`, and the result reads back.
- **`CountStoriesInHtml`:**
  - null throws;
  - 0 for empty and non-Twine HTML, and for a page that only mentions `<tw-storydata>` in a comment or script;
  - 1 for a story, including `TestFiles/testFile.html`;
  - 3 for an archive.
- **`CanUndo` and `CanRedo`:**
  - before and after the first render;
  - after a goto, an undo and a redo;
  - after a goto clears the redo future;
  - a `(goto:)` redirect within the first turn;
  - a refused `Goto`, which changes neither;
  - `LoadGame` succeeding and failing.
- **Bench:** `verify --walks` with the new walks recorded, and every suite at or above its recorded count.

## Docs

- **ARCHITECTURE:**
  - "Host-facing state", which now lists more than two additions;
  - "Editing the story object model";
  - "Two-layer parsing";
  - the file map.
- **XML docs:** `TweeWriter`'s emit order, and `AddPassage`'s note on code tags.
- **README:**
  - "Quick start" and "Storage" cover `StoryJavaScript`, `StoryStylesheet`, `HasStory*`, `CountStoriesInHtml`, `CanUndo` and `CanRedo`;
  - "Errors are inline" notes that code isn't run.
- **CHANGELOG:**
  - Added: the properties, the story count, and `CanUndo`/`CanRedo`.
  - Fixed: Twee code passages were playable passages, and an HTML story's JavaScript and stylesheet were lost on Twee export.
- **CLAUDE.md:** the test count.
