# What's left

What Twinelike still needs, in the order a Godot or Unity game would miss it. Finished work leaves this file, because `CHANGELOG.md` and git history keep it.

- `MACRO-DIVERGENCES.md` lists macros that work here but differ from real Harlowe.
- `COMPATIBILITY.md` lists where Harlowe's own majors differ. Its eleven unbuilt switches can wait until 4.0 is released.
- `TEST-BENCH-PLAN.md` covers testing inside the engines, and the survey of public stories counted here.

What 3.3.9 does was measured on the real build, on 2026-12-28 unless another date is given. Sizes are relative: **S** touches one macro or field, **M** one subsystem, and **L** needs a design first.

## Where the engines stand

The tests and the bench run on desktop .NET, and `TEST-BENCH-PLAN.md` has the steps for playing them inside each engine.

- **Godot:** [C# in Godot 4.7](https://docs.godotengine.org/en/4.7/tutorials/scripting/c_sharp/index.html#c-platform-support) runs on Windows, macOS and Linux, is experimental on Android and iOS, and can't export to the web.
- **Unity:** nothing has run there yet, so [that comes first](#unity), then the gaps below.
- **Stripped builds:** Unity's IL2CPP and Godot's iOS export remove unused code and compile ahead of time. The nearest evidence for both is good: the Release `twinelike.dll`, fully trimmed or compiled with .NET's Native AOT, gives the same output as a normal build on all 133,021 bench cases, with no warnings from the library.

## Library gaps any host hits

In suggested order.

### 1. Markup in link labels (M)

3.3.9 renders a link's label as markup. Here it's plain text, so the player reads the source:

| Written | 3.3.9 | Here |
|---|---|---|
| `[[<span class="k">go</span>->b]]` | `go` | `<span class="k">go</span>` |
| `[[''go'' //now//->b]]` | **go** *now* | `''go'' //now//` |
| `[[ask $name->b]]`, `(link: "ask $name")[…]` | `ask Bob` | `ask $name` |
| `[[<img src="door.png">->b]]` | an image link | the tag as text |

All 100 of egg.exe's links have a `<span>` label, and labels are 12 of the 20 generated snippets that still differ from 3.3.9. The output side is ready: `RenderLinkNode` is a container, and `ILinkLabelOutput` carries a structured label, which flattens to its text for a host without it. The fix is to render the label into that node as printed markup is rendered, macros included. `LinkNode.Text` stays as written, for `Branch`, Twee output and `GetBrokenLinks()`.

### 2. Macros from the host (M)

A session builds a private `MacroRegistry`, so a game can't give a story macros for sound, an inventory or a scene change. `(track:)`, from the Harlowe Audio Library, shows the cost: it's missing in 69 of the 72 egg.exe passages a random walk reaches, and the only error in at least 66 of them. 10 of 156 surveyed public stories call it.

`IMacro` and `MacroRegistry.Register` are already public. Still to design:

- **Registration:** macros go to the session before its first render, and can't take a built-in's name.
- **Replays:** undo, redo and load render a turn again, so a macro that gives an item or plays a sound has to be able to tell a replay from the first time.
- **Saves:** a saved value is Harlowe source, evaluated on load with the session's macros, and a changer is saved as the call that made it. So a host macro that makes a changer must run during a restore, and one with side effects mustn't. `MacroContext.IsRestoringSave` is internal today.

### 3. Passage transitions from commands (S)

A link tells the host how the page should change. The same `(transition-depart:)`, `(transition-arrive:)` or `(transition-time:)` on `(goto:)`, `(undo:)`, `(click-goto:)`, `(click-undo:)` or their mouse versions is lost: `(t8n-depart: "slide-left")(goto: "b")` reaches the host as plain text. A command has no layer to put it on, so it needs a field on `RenderResult`, read when `InPlace` is false.

### 4. `bind` and the input controls (L)

`(input-box:)`, `(input:)`, `(dropdown:)`, `(checkbox:)`, `(cycling-link:)`, `(seq-link:)` and `(meter:)`, with their `force-` and `-fullscreen` forms. Files-005, egg.exe and Lamplight use them. `bind` and `2bind` parse, but there's no `VarBind` value for them to make, so that comes first. Then:

1. `(cycling-link:)` and `(seq-link:)` need no new channel, as each is a click region whose label changes.
2. The rest need an optional output feature, built as `ARCHITECTURE.md` says ("A new render channel"): an event with the control's id, kind, value and options, and a session method that takes the player's value back. A `2bind` control also changes when the story sets its variable.

### 5. Dialogs that stop the passage (L)

`(prompt:)`, `(confirm:)`, `(alert:)` and `(dialog:)`. `(prompt:)` is the missing macro most surveyed stories use, 16 of 156. In 3.3.9 the passage stops at the call and carries on with the answer. A render here runs to its end in one call, and an engine can't wait inside a frame.

One way that fits: end the render at the dialog, let the host ask, then render the turn from its start with the answers so far, as undo and load already do. A dialog in a click or timed hook needs the page as it was before that hook ran, which nothing keeps yet. This also settles divergence #52, the offer to delete a save that can't load.

### 6. Smaller gaps

| Gap | 3.3.9 | Here | Size |
|---|---|---|---|
| `(align:)`, centred or justified | Half the page wide | Full width, except beside a box, float box or button. It's 401 of the 588 cases the bench's `styles` suite misses, and needs a width on the layer | S |
| `(restart:)`, `(reload:)` | Starts the story over | Error. A host can start a new `StorySession`, but a story can't ask for one | S |
| `(visited:)` | Says whether a passage was visited | Error | S |
| `(redirect:)` | Changes passage within the turn | Error. An in-passage `(goto:)` already does this here (#64) | S |
| `(css:)` | Applies raw CSS | Error, in 11 of 156 surveyed stories. A raw string on `StyleSpec` would let web hosts use it and others ignore it | S |
| `(event:)`, `(more:)`, `when` lambdas, `exits` | Render a hook when a condition holds | A `when` lambda is a parse error, which breaks 6 passages of Ethics in Science. `(after:)` is shorthand for `(event: when time > …)`, so `LiveSpec` and the frame check in `Tick` are most of `(event:)`. `(more:)` waits for `exits`, the count of things left to click, to reach 0 | M |
| `header` and `footer` passages | Run around every passage | Not run, though `startup` is. Enchantments that last across passages need them | M |
| Headings, `==>` alignment, `=\|=` columns, `\` at a line's end | Rendered | Shown as written | M |

A story's stylesheet is kept in `StoryStylesheet` but not applied, so a story that relies on it looks plain in any host.

## Unity

Nothing has run in Unity yet. In order:

1. **Prove the runtime in an IL2CPP player**, its stack use on a phone included: step 3 of `TEST-BENCH-PLAN.md`. The library has no reflection, `dynamic`, threads or `unsafe` code of its own, so it shouldn't need a `link.xml`. Add one only if this fails.
2. **Write the text adapter.** [TextMeshPro has tags](https://docs.unity3d.com/Packages/com.unity.ugui@2.0/manual/TextMeshPro/RichTextSupportedTags.html) for bold, italic, underline, strikethrough, superscript, colour, opacity, size, font, alignment, highlight and links. It has none for shadows, outlines, blurs, borders, boxes or lists, so those need objects of their own. It reads tags in prose too, so story text goes inside `<noparse>`.
3. **Write the host around it:** `Tick` from `Update`, in milliseconds; an `ISaveStorage` over `Application.persistentDataPath`; an importer for `.html` and `.twee`; and link ids that say whether a click goes to `Goto` or `DispatchEvent`.
4. **Package it** for the Package Manager, with `twinelike.dll`, `twinelike.xml` and `THIRD-PARTY-NOTICES.txt`.

Much of a host isn't engine code: which style wins, CSS colours, animation keyframes, box layout. Keep that part in plain C#, so that hosts for other engines can share it.

## Macros still missing

With those above, these are the 124 names 3.3.9 has and Twinelike lacks, aliases included. Each is an in-prose error today.

| Family | Macros | What it takes |
|---|---|---|
| Borders and layout | `(border:)`, `(border-size:)`, `(border-colour:)` and their `b4r` names, `(corner-radius:)`, `(text-indent:)`, `(text-rotate:)` and its `-x`, `-y` and `-z` | A `StylePatch` each. Borders take one to four values, as CSS does. Files-005 uses two of the rotations |
| Part of a hook | `(hover-style:)`, `(line-style:)`, `(char-style:)`, `(link-style:)`, `(animate:)` | A hover state on the layer, and a way to walk lines, characters and links |
| Colour | `(lch:)`, `(mix:)`, `(complement:)`, `(gradient:)`, `(stripes:)`, `(palette:)` | The LCH maths in `ts/datatypes/colour.ts`. Gradients need a value of their own and a background that isn't a URL, which would also let `(bg:)` take a CSS gradient string |
| Maths | `(sqrt:)`, `(pow:)`, `(exp:)`, `(log:)`, `(log2:)`, `(log10:)`, `(sin:)`, `(cos:)`, `(tan:)` | A line each in `MathMacro`, except the two-value `(pow:)`. Reference's `mathFilter` makes some non-finite results errors |
| String patterns | The `(p:)` family, `(str-find:)`, `(digit-format:)` | A `Pattern` value, which `(unpack:)` patterns and datatypes in `(split:)`, `(trimmed:)` and `(str-replaced:)` also wait for |
| Dates | `(current-date:)`, `(current-time:)`, `(monthday:)`, `(weekday:)` | A date the host can set, so replays and tests repeat |
| Links and pages | `(link-reveal-goto:)`, `(link-fullscreen:)`, `(goto-url:)`, `(open-url:)`, `(page-url:)`, `(scroll:)`, `(action:)`, `(hooks-named:)`, and `(doubleclick-replace:)`, `-append`, `-prepend`, `-goto`, `-undo` | Mostly small. URLs, scrolling and full screen are requests to the host |
| Sidebar | `(icon-undo:)`, `(icon-redo:)`, `(icon-restart:)`, `(icon-counter:)`, `(icon-fullscreen:)` | Low priority: a host draws its own buttons from `CanUndo` and `CanRedo` |
| Storylets | `(storylet:)`, `(open-storylets:)`, `(link-storylet:)`, `(exclusivity:)`, `(urgency:)`, `(metadata:)` | `when` lambdas, and reading each passage's declarations before the story starts |
| Revision | `(append-with:)`, `(prepend-with:)`, `(replace-with:)`, `(enchant-in:)` | The existing revision and enchantment passes |
| Testing | `(assert:)`, `(assert-exists:)`, `(debug:)`, `(after-error:)`, `(ignore:)`, `(test-true:)`, `(test-false:)`, `(pass:)` | Small, except `(debug:)`, which opens reference's debug panel |

Hook references only narrow to one position by name, such as `?a's 1st`. `?a's chars`, `?a's lines`, `?a's links`, `?a + ?b`, `2nd of ?a` and `?a's (2)` are errors. Reference's `ts/datatypes/hookset.ts` has the rest.

## Known bugs

Only the first is known to break a real story. Of the divergences, #43, #48 and #67 are the ones a player could notice that are worth fixing too.

| Written | 3.3.9 | Here |
|---|---|---|
| `(set: _5a to "q")_5a` | `q`: a name may start with a digit if it has a letter (`validPropertyName` in `ts/markup/patterns.ts`) | Parse error. Breaks a Files-005 passage, through `_005_OF_999` |
| `(set: $a to 5)(set: $a to 1, $b to $a + 1)$b` | `6`: every value is worked out before any is set | `2` |
| `(for: each _a, 1, 2)+(for: each _b, 3, 4, 5)[_a _b;]` | `1 3;2 4;`: loops run side by side, as often as the shortest | The later loop replaces the earlier, so `_a` is an error |
| `(for: each _i, 1, 2)\|a>[_i](append: ?a)[y]` | `12y`: one hook holds every pass | `1y2y` |
| `(for: each _i, 1, 2)[(move: _i into $k)_i]` | `_i` is an error once moved | `12` |
| `(for: each _i, 1, 2)($m: 5)`, where `$m` takes a parameter | Runs once | Runs twice, as both do for a macro with no parameters |
| `\|a>[x](enchant: ?a, (bg: blue)+(t8n: "fade"))` | The blue fades in with the text: `(enchant:)`, `(change:)` and `(replace:)` put the transition outside their styles | The blue shows at once |
| `\|a>[x](enchant: ?a, (if: false)+(text-colour: red))`, or with `(hidden:)` | Red: only a hook's own changer hides it | Plain, which `Enchant_ComposedWithFalseConditional_AppliesNoStyle` pins |
| `\|a>[x](append: ?a)+(bg: blue)[y]` | All of `?a` is blue | Only what's appended |
| `x(click: "x")[hi](enchant: ?link, (text-colour: red))` | Red: `?link` matches `(click:)`'s text | Plain. 12 cases of `link-t8n/labels` |
| `\|a>[x](enchant: ?a, (click: ?a))`, or with `(link: "q")` | Accepted, with no effect | Error |
| `(print: 3 matches ...num)`, `(set: $s to ...num)` | `true`; stores it | Error: a spread datatype only works inside an array |
| `{[a ](print: "b")}` | `ab` | `a b`: a hook's last space survives before a printed value |
| `a<br/>b` | Two line breaks | One |
| `(print: 1` with no `)` | Prints as text | Error, and inside a hook it takes the hook's `]` too |
| `[[a]b]]` | A link to `a]b` | The text `ab]` |
| `` `<!-- ` --> `` | `<!--  -->`: the verbatim wins | A stray grave: the comment wins |

`HtmlRenderOutput`, which only web hosts use, writes `text-align` on an inline span, where it does nothing, and its text styles aren't 3.3.9's. The timing of `blink`, `sway`, `buoy` and `fidget` differs, shadows are fixed black and white instead of the text's colour, and `blur` and `blurrier` can hide their text.

## Limits a hostile story can reach

The timings and stack sizes are from 2026-11-26 unless dated.

- Values that keep doubling aren't capped. Thirty doublings of a string throw `OutOfMemoryException` out of `Render`, the one way a story can still make it throw that we know of. Thirty of an array take eight seconds.
- About 110 nested hooks with a changer each overflow a 160 KB stack. The margin under the 512 KB target is thin too: 120 nested `(for:)` hooks around a printed string need about 390 KB in Release and 450 KB in Debug.
- Live hooks that print the passage's own source multiply. The fuzzer's `(range: 1, 200000)(live: 100ms)|a>[x(s(print: (passage:)'s source)top:)](show: ?a)` takes 15 seconds over its ticks (2026-12-01).
- An `IExpressionVisitor` outside the library, or a hand-built tree of left-nested `of`, recurses once per operator.

## Upkeep

- **Run the bench in CI, on .NET 10**, then add the trimmed and Native AOT run: steps 1 and 2 of `TEST-BENCH-PLAN.md`. .NET 8 left support on 2026-11-10.
- **Release.** `CHANGELOG.md` has everything since 0.3.0 (2026-11-26) waiting under Unreleased.
- **Pin a 3.3.9 source snapshot** beside the 4.0 one, since a Harlowe 3 bug report needs its own ground truth.
- **Mark broken links in every recorder.** `record.mjs`'s `clicks`, `nav` and `live` don't add the error that `markup` gives a broken link, so a case with one can't match. None is committed yet.

## Decisions to make

- **Saving infinity and NaN.** They come from overflow, such as `1e308 * 10`, and act as in 3.3.9 until a save. `(save-game:)` then fails here, with the reason in `LastSaveError`. 3.3.9 saves, and only reading that variable after a load is an error, which costs the player less.
- **Recursion limits.** 3.3.9 stops at about 50 levels of anything that renders, plain hooks included (`this.stack.length >= 50` in `ts/section.ts`). Ours are separate: 20 redirects, 20 displays (a host can raise it) and 128 nested renders. Separate limits say what ran away, but a story can stop at a different point here.
- **Typed errors.** Reference's `TwineError` has a kind, such as `syntax` or `datatype`, that `(assert:)` and debug mode use. Ours is a string.

## Not planned

- Running a story's JavaScript (#53), or sharing save files with Harlowe in a browser.
- Corners of `(link-undo:)` and `(link-show:)` where 3.3.9 does less: after a `(click:)` or `(link:)` around one, its link can stop working or outlive `(forget-undos:)`. And `(verbatim:)[[x->b]]`, which prints the link's HTML there and shows the link here.
