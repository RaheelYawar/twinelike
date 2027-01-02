# Where macros differ from Harlowe

What an author or player can see differ between Twinelike and real Harlowe 3.3.9, in macros and syntax that work in both. Missing macros and bugs worth fixing are in `TODO.md`. Differences between Harlowe's own majors are in `COMPATIBILITY.md`, so ask which major a behaviour belongs to before adding it here.

**52 active, all low severity: 32 deliberate, one partly (#55).** Numbers are permanent, because code, tests and other docs cite them. A fixed entry moves to the [table at the end](#fixed), and #27 was never used.

## What a host will notice

Most entries need an unusual passage to show. These affect the game around the story:

| | |
|---|---|
| Runaway stories | End in an in-prose error rather than hanging or crashing the game (#28, #35) |
| Time | `time` moves only when the host calls `Tick` (#39) |
| Scripts | A story's JavaScript never runs (#53) |
| Text | A stray `<name\|` shows as text (#45), and `"\0"` is a NUL character, which can cut a string short in native code (#55) |
| Printed values | A datamap is `name:value` text in name order, not a table (#26) |
| Clicks | A `(cycling-link:)` changes at each click whatever is attached to it (#69) |
| Input controls | Their text isn't page text, so `(replace:)` can't change it (#70) |
| Dialogs | Nothing on the page under one works until it's answered (#71) |
| Styles | A transition on `?page` plays once (#67), `(enchant:)` can't `(collapse:)` (#48), and four combinations of styles come out differently (#68) |

## Active

### 17. `(load-game:)` after an in-passage `(goto:)` is refused

A passage that was just loaded can't load again, in both, which stops an endless loop. Here a `(goto:)` in that passage stays in the same turn (#64), so a `(load-game:)` it leads to is refused too. In 3.3.9 `(go-to:)` shows a new passage, which clears `section.loadedGame`, and the load works. Following a link, undoing or redoing lifts the refusal in both.

### 21. Setting a position past an array's end is an error (deliberate)

`(set: $arr to (a: 1, 2, 3))(set: $arr's 5th to 9)` leaves a hole at the 4th in 3.3.9, because `objectOrMapSet` in `ts/internaltypes/varref.ts` is a plain `obj[prop] = value`. Reading a hole is an error there, and saving one fails. Here `ExpressionEvaluator.ResolveWritePath` refuses to make one. The position after the last works in both, and so do several that leave no hole: `(set: $arr's (a: 5, 4) to (a: 8, 9))` gives `1,2,3,9,8`.

### 23. A `via` lambda in `(enchant:)` draws the same random value for every match (deliberate)

`(enchant: ?x, via (text-colour: (either: "red", "blue")))` colours each match separately in 3.3.9, and all of them alike here. The enchantment and click passes run again after every render and dispatch, so `EnchantmentPass.EvaluateViaLambda` rewinds the RNG after each match. Without that, undo and load couldn't repeat a turn's random numbers. Varying them safely means deriving each match's draw from the seed and its `pos`.

### 24. `even` and `odd` match only numbers (deliberate)

`"2" is a even` and `true is a odd` are true in 3.3.9, because those two entries of `typeIndex` in `ts/datatypes/datatype.ts` don't check the type first. Reference's own Datatype article says they match numbers, so both are false here (`DatatypeValue.IsTypeOf`), an exception to following the released build.

### 25. `lowercase` and `uppercase` skip letters whose case changes their length (deliberate)

`"ß" is a lowercase` is true in 3.3.9, because its capital is `SS`. .NET Standard 2.0 has no full case mapping, so `ß`, `ﬁ` (U+FB01) and `ŉ` (U+0149) are neither here, in step with `(uppercase:)` and `(lowercase:)`. If those ever gain it, change both together.

### 26. A printed array renders each item on its own (deliberate)

3.3.9 joins an array's items and then renders them, so `(print: (a: "''x", "y''"))` is a bold `x,y`. Here `BodyRenderer.EmitPrinted` renders each alone, giving `''x,y''`, so a datatype or changer in an array is never read as markup. A datamap is an HTML table there, in the order its names were added, and `name:value` text here: `(print: (dm: "b", 1, "a", 2))` is `a:2,b:1`. Names are sorted, numbers first, because a `Dictionary`'s order isn't guaranteed.

### 28. Custom macro recursion stops sooner (deliberate)

3.3.9 recurses until JavaScript's stack runs out, about 450 calls for a simple macro. Here a call counts toward the 128-level nesting limit, with a second limit on open expressions, and past either it's the same in-prose "infinite loop" error. .NET can't catch a stack overflow, so one would end the game. The limits fit a 512 KB stack even where the runtime has no stack check.

### 29. `(partial:)` doesn't copy the target's signature (deliberate)

`(partial: "text-style", "bold")` called with nothing is an error in 3.3.9, which trims the target's signature and still wants a value for its rest. Here the target checks the combined values itself, so the call works.

### 30. `(for:)+(output:)` works (deliberate)

In a custom macro, `(for: each _a, 1, 2)+(output:)[_a]` gives `12` here, as Harlowe's own spec asserts. 3.3.9 stops with an internal JavaScript error, so no story depends on it.

### 31. Markup in a code hook can't pair with markup outside the macro (deliberate)

3.3.9 lexes a passage with one stack of open markers, so a closer in a code hook can close something opened before the macro and turn the call into prose: `''(print: [ a'' ])''` is a bold `(print: [ a` and then ` ])''`. Here a code hook has its own markers, so that prints ` a'' ` in bold. A code hook with no `]`, as in `(print: [ )z`, is prose there, and here an error that takes the rest of the line. Only malformed calls are affected.

### 32. A revision in a macro body does nothing to a later target

`(set: $m to (macro: [(replace: ?a)[new](output-data: 1)]))($m:)|a>[x]` is `1newx` in 3.3.9, which prints the new hook beside the call although `?a` isn't on the page yet. Here it's `1x`, as the same `(replace:)` outside a macro is in both.

### 33. A revision, `(for:)` or link changer before `(show:)` has no effect

A changer before `(show:)` styles the hook it reveals, and a false condition stops it, in both. 3.3.9 passes on the rest of the changer too, so `|a)[_i](for: each _i, 1, 2)(show: ?a)` shows `2`, the last pass, and `(click-replace: ?c)(show: ?a)` arms a click. Here the hook is shown once, with no loop variable and no click.

### 34. Sorting differs for accents, hex and dates

Spread datasets, `(sorted:)`, `(passages:)`, `startup` passages and the `(dm-names:)` family sort with `NaturalOrder`. 3.3.9 uses the browser's English collator, so `(sorted: "é", "e", "z")` is `e,é,z` there and `e,z,é` here, where other letters come after `z`. It also reads hex and dates as numbers: `(sorted: "0x10", "0xF")` is `0xF,0x10` there and the reverse here, and it puts `"2/1/2008"` before `"1/2/2009"`. Other ASCII text sorts the same.

### 35. Limits on runaway stories (deliberate)

3.3.9 sets none, so a runaway story hangs the tab or fails with a JavaScript error: its `(range:)` worked at 100,000 numbers and failed at 150,000. Here that would hang or crash the game, so going past one of these is an in-prose error:

| What | Limit |
|---|---|
| `(for:)` passes in one render | 250,000 |
| Values made by `(range:)`, `(repeated:)`, `(interlaced:)` or `(split:)`, or lists by `(permutations:)`, so eight values to permute | 200,000 |
| Parts and characters in a string pattern, and patterns inside one another | 20,000 and 100 |
| Parts in a changer, which is ten doublings of one added to itself | 1,024 |
| `(live:)` hooks running in a passage | 500 |
| Levels a value can print | 256 |
| `(count:)`, `(joined:)`, `(split:)`, `(trimmed:)`, `(str-replaced:)`, matching a string pattern, those array macros, and comparisons with a determiner | The render's work budget |

### 36. A run of spaces in a hand-edited `tags` attribute adds no empty tags

3.3.9 splits `tags` at every whitespace character, so `tags="a  b"` gives `(passage:)` three tags, one of them empty. Here it's two, because `HarlowePassage.Tags` promises hosts no empty entries. Twine doesn't write such an attribute. An untagged passage has one empty tag in both.

### 38. A hook that hides itself can come back different

3.3.9 renders a hook's text before running its macros, so a `(hide:)` inside the hook it names takes all of it out at once. Here the hook is hidden when it finishes, and a macro after the `(hide:)` still sees the text: `|a>[x(hide: ?a)(replace: "x")[y]](show: ?a)` is `xy` there and `y` here. Copies made by a revision differ too (#41): after `|o>[]|q>[](append: ?o, ?q)[|a>[x](hide: ?a)]`, a click's `(show: ?a's 1st)` shows `xx` there and `x` here, and `(show: ?a)` the other way round.

### 39. `time` moves by frames

`time` reads the clock that `StorySession.Tick` moves, so it stands still between frames. A click 6 ms after a frame reads the frame's time here and its own in 3.3.9.

### 41. A revision's later copies aren't there while an earlier one runs

3.3.9 puts a revision's content into every target before running any of it. Here each copy renders in turn, so a later one is still empty: `|a>[x]|a>[y](link: 'go')[(replace: ?a)[|c>[w](append: ?c)[q]]]` is `wqqqwq` there after the click and `wqqwq` here. It only shows after the passage has rendered, or with macros that aren't revisions. Matching it means rendering every copy's text before running any copy's macros, which the renderer can't separate.

### 44. A list inside `{…}` or formatting keeps the rest of its item

3.3.9's renderer closes one more list level than it opened. So `* {` / `* b` / `} c` shows ` c` after the whole list there, and `* a {x` / `* b` / `} c` / `* d` leaves `d` outside any list. Here the tags balance and both stay in it.

### 45. A `<name|` with nothing beside it shows as text

`]<n|a` prints as written here. 3.3.9 builds its page as HTML, so the browser takes `<n|` as the start of a tag and drops it, with any text up to the next `>`, and shows `]`. A stray `|name>` is text in both. The bench's snippet suite leaves these cases out.

### 46. Changers that give the same styling are equal (deliberate)

`(box: "=XX=") is (box: "==XXXX==")` is false in 3.3.9, which compares macro names and values, and true here, because `StyleSpec` equality compares the styling itself. So is `(text-style: "underline", "strike") is (text-style: "strike")`, where the strike replaces the underline.

### 48. `(collapse:)` through `(enchant:)` or `(change:)` does nothing

`(enchant: ?a, (collapse:))|a>[a   b]` shows `a b` in 3.3.9, and goes on collapsing what's added later. Here whitespace collapses before the enchantment pass, which only applies styles. Fixing it means collapsing the target after every pass, and deciding what `?page` does. `(collapse:)` on a hook or command works.

### 49. `(source:)` of a command from a custom macro is an error

3.3.9 shows the call that made the command. Here the command doesn't keep it, so `(source:)` and `(verbatim-source:)` say they can't show it, or a value holding it.

### 50. Under the 4.0 profile, colours print and convert as in 3.3.9

4.0 writes a colour as `rgba(230, 25, 25, 1)` where 3.3.9 writes `rgba(230,25,25,1);`, which only `(verbatim-print:)` shows. Its `RGBtoHSL` also gives `#abc's s` as 0.25 rather than 0.25000000000000017. Neither is a fix, so every profile takes 3.3.9's form.

### 51. `(rerun: ?passage)` is an error

4.0 renders the passage again without counting a visit or a turn. 3.3.9 throws a JavaScript error, so no 3.x story uses it. Here the command is an in-prose error when it runs.

### 53. A `<script>` in a passage doesn't run (deliberate)

A story's JavaScript never runs here, so a script can't change a variable or the page. Two of reference's specs fail for it: "errors if a non-Harlowe value is assigned to a Harlowe variable" and "errors if a Harlowe-only value is accessed from Javascript".

### 55. String escapes differ (partly deliberate)

3.3.9 hands a string literal to JavaScript. `HarloweTokenizer.DecodeEscape` reads the common escapes the same way, and differs on these:

| Written | 3.3.9 | Here |
|---|---|---|
| `"C:\Users"` | `C:Users` | `C:\Users`. Deliberate: Twee from other tools holds literal backslashes, as in Windows paths |
| `"\0"` | The digit `0` | A NUL character. Deliberate |
| `"\u{41}"` | `A` | Not decoded |
| `"\x4"`, `"\1"` | An internal error | As written |

### 56. `(modulo:)` exists only here

Harlowe's remainder is the `%` operator, in 3.3.9 and 4.0 alike, so a story that uses `(modulo: a, b)` won't run there.

### 57. `(lowerfirst:)` and `(upperfirst:)` change only the first letter (deliberate)

3.3.9 lowercases the rest of the first word too, so `(lowerfirst: "ABC")` is `abc` there and `aBC` here, and `(upperfirst: "aBC")` is `Abc` there and `ABC` here. Names like `McDonald` survive here (`CaseFirst` in `StringFnMacro`).

### 58. Some calls 3.3.9 rejects work here

- `(str-nth: 1.5)` is `1st`. 3.3.9 wants a whole number.
- `(put: 1 into $f into $g)` puts 1 into both variables, because the inner `1 into $f` runs as an assignment that gives its value. 3.3.9 says a `to` or `into` expression can't be stored.

`(custom-command: 1)` is an error in both, but says here that it needs three values, and there that it doesn't exist. Only a save's restore can call it.

### 62. A rest in a pattern works on a variable's array (deliberate)

`(set: $s to (a: 1, 2, 3))(unpack: $s into (a: _a, ..._rest))` sets `_rest` to `(a: 2, 3)` here, and `(move:)` also takes the values out of `$s`. In 3.3.9 any rest is an error when the source is a variable, because its `destructure` names the slice with a `{first, last}` property that its own `VarRef` refuses. 4.0-unstable's takes it.

### 63. Writes to positions that 3.3.9 garbles (deliberate)

With `$a` as `(a: 5, 6, 7)` and `$s` as `"abc"`:

| Written | 3.3.9 | Here |
|---|---|---|
| `(set: $a's (a: 1, 2) to (a: 8))` | `8,undefined,7`, which breaks later reads and saves | Error, and `$a` is unchanged |
| `(set: $s's 1st to "😀")` | Error: the length is counted in UTF-16 units | `😀bc` |
| `(set: $s's (a: 1, 2) to "😀")` | `😀c`, with an `undefined` inside | Error |
| `$a's ("00th")`, `$a's ("00thlast")` | The last item, and the first | Error, as `0th` is |
| `$a's (a: 1, "some")` | A list holding the determiner itself | Error |

### 64. A `(goto:)` in a passage is part of the turn it's in (deliberate)

In 3.3.9 a `(go-to:)` that runs as a passage renders starts a new turn, so undoing lands on the passage that holds it and goes straight forward again. Its manual warns of this and suggests `(redirect:)` instead. Here an in-passage `(goto:)` acts as that `(redirect:)`, reference's `State.redirect()`: the passages on the way count in `visits` and `(history:)` but make one turn, and an undo goes back past them. After `test` and then `b`, which goes to `c`, `turns` is 3 there and 2 here (the bench's `nav/undo` set). In a click's hook a `(goto:)` is a new turn in both. Once the player has answered a dialog in the passage, a `(goto:)` after it is a new turn in both.

### 65. A spread parameter given a determiner before its last value is unset

3.3.9 fills a custom macro's spread parameter one value at a time and checks only the last. So `(macro: ...any-type _x, …)` given `some of $a, 5` leaves `_x` an array holding the determiner. No array can hold one here, so `CustomMacroRunner.BindParameters` leaves `_x` unset, and reading it is an error.

### 66. A copied lambda still `is` the original

Lambdas compare by identity in both, but most of reference's data-structure macros clone what they store. So `(set: $f to _x where true)(set: $d to (dm: "a", $f))(print: $d's a is $f)` is false in 3.3.9 and true here, and the same goes for `(ds:)`, `(reversed:)`, `(shuffled:)` and others. `(a:)`, `(set:)` and `(put:)` keep the lambda itself in both.

### 67. A transition on `?page` plays once

`(enchant: ?page, (t8n: "dissolve"))` plays again after every click or timed hook that renders in 3.3.9. An enchantment's transition is cut short by the time since its target was rendered into, and nothing renders into `<tw-story>`, which is `?page`. Here `?page` and `?passage` are one node, so the `TransitionId` stays the same and a host plays it once. Fixing it means telling the two apart in the enchantment pass and giving a `?page` match a new id each time.

### 68. Four combinations of styles come out differently (deliberate)

A composition's styles go on one element, the later winning property by property, in both (`StyleMerge`). In these four, 3.3.9's CSS adds up to an accident, or to something `StyleSpec` has no field for.

- **A shadow after a style that hides its text.** `(text-style: "blur")+(text-style: "shadow")` shows nothing in 3.3.9, because `blur`, `blurrier`, `smear` and `outline` change the text's colour, and the shadow is drawn in it. Here the shadow shows.
- **A flip, turn or indent beside a block.** `mirror`, `upside-down`, `(text-rotate:)` and `(text-indent:)` set `display: inline-block`, which undoes the block of an `(align:)` or `(box:)` before them, and of a `(button:)` on either side. Here the block stays.
- **A box's height after a float box.** `(float-box: "X", "X=")+(box: "X", 2)` makes the panel two lines tall there. `FloatBoxSpec` measures against the window, so here the panel keeps its own height.
- **A size before a superscript or subscript.** `(text-size: 2)+(text-style: "superscript")` keeps the size's line height there, so its line is 72 pixels tall instead of 44. Here nothing says how tall the line was.

### 69. `(cycling-link:)` with another macro's changer keeps working (deliberate)

3.3.9 builds each label as HTML and looks for its click on the element around it, so some changers on a `(cycling-link:)` or `(seq-link:)` break it. Here the link changes at each click, as it does without them.

| Attached | 3.3.9 |
|---|---|
| `(verbatim:)` | The page shows `<tw-link>//a//</tw-link>`, which can't be clicked |
| `(click: ?h)` and the like | The link it shows does nothing |
| `(append: ?h)`, `(prepend: ?h)` | Each click adds the next string beside the last |
| `(link-repeat:)`, `(link-rerun:)` | The first click of one or other link removes the repeated link for good |

The input controls also work with `(verbatim:)`, `(append:)`, `(prepend:)` and `(replace:)` attached, which break some of them there.

`(source:)` of a link bound to several positions writes `bind $a's (1,2)` there, which Harlowe can't read, and `bind $a's (a:1,2)` here.

### 70. Input controls are the host's, not HTML (deliberate)

3.3.9 writes them as form elements, and reads the page's text and the macro's strings back through HTML.

| Written | 3.3.9 | Here |
|---|---|---|
| `(input-box: bind $v, "St")(replace: "St")[x]` | Changes the text in the box, and the same for a dropdown's options | Only a label is page text |
| `(input-box: bind $v, 5, "text")`, a height with no sizing line | Two lines tall, and the text is dropped, as it reads the wrong argument. 4.0 fixed the height | Five lines, with the text |
| `(dropdown: bind $v, "(print: 'a')", "b")` | The option is a syntax error's text: quotes are escaped before it's read | `a` |
| `(dropdown: 2bind $v, "a", "//St//")`, then the story sets `$v` to `"//St//"` | No option is shown chosen | `St` is |
| `(force-input: 2bind $v, "a😀b")`, then the story sets `$v` to `"xy"` | `a` and half of the emoji, as it counts UTF-16 units | `a😀` |
| `(force-input: "a\nb")` | Stops at `a`, since the field can't show the line break that comes next | `ab` |

### 71. Dialogs work where 3.3.9's break (deliberate)

| Written | 3.3.9 | Here |
|---|---|---|
| `(if: false)(alert: "q")`, or `(hidden:)` | An empty dialog | No dialog |
| `(append: ?h)(alert: "q")`, or another revision | The message goes into the hook, and the dialog is empty | A normal dialog |
| `(click: ?h)(alert: "q")` | An empty dialog at once | Opens on the click |
| `(link: "go")(alert: "q")`, a dialog in a custom macro, one from a dialog's message | Harlowe crashes, at once or after the answer | They work |
| `(altered: via (prompt: it, "p"), "a", "b")` | An error, or 0 for the second value | Asks for each |
| `(dialog: [(goto: "b")])` | An empty dialog, then `0` | Goes to `b` |
| A link or control on the page under a dialog | Still works | Does nothing until the answer |
| `(alert: "q")(append: ?h)[u]\|h>[v]` | `uv`, though `v` without the dialog | `v` |

While a dialog waits, the page shows no errors, where 3.3.9 shows one for a custom macro that's waiting. Two things are refused: a dialog in a `via` lambda that runs again each time the page changes, such as `(enchant:)`'s, and the seventeenth dialog inside another. A passage whose timed hooks have rendered a million times, hours of one that renders every frame, can't open one either.

### 72. `exits` counts what the player could use now (deliberate)

It matches 3.3.9 in `(event:)` and `(more:)`, and differs in three corners:

| Written | 3.3.9 | Here |
|---|---|---|
| `|a>[(set: $x to 1)](click: ?a)[y]`, a click area with nothing in it to see | 1, so a `(more:)` never shows | 0 |
| `(click: ?a)[y](print: exits)|a>[x]`, read while the passage renders | 1: the hook after it is there already, and areas on text or links aren't yet | 0: what's before it, as for links |
| `xx(click: "x")[y](click: "xx")[z]`, an area across others | 4, counting each piece | 3 |

### 73. Lines, characters and ranges of hooks (deliberate)

- **What counts.** 3.3.9 counts the sidebar's arrows in `?page's chars` and `?passage's chars`, and a macro that shows nothing, such as a `(set:)` alone on its line, as a line. So its `pos`, and positions after them, are higher. 4.0-unstable leaves the sidebar out of `lines`.
- **Moved text.** A line that runs across hooks is gathered into the first of them, as in 3.3.9. There it happens even to lines a later step leaves out: `|a>[x]`, a line break, `|a>[y…](append: ?a's lines's 2nd)[*]` moves the `y` too.
- **Ranges past the end**, such as `?a's 2ndto5th` with two hooks, pick what's there. 3.3.9 often does, but `(append:)` to one crashes the passage and a further step can come up empty.
- **The same line twice**, as in `?a's lines + ?a's lines`, counts once. 3.3.9 wraps it twice. Lines of a hook inside another of the same name can also divide differently.
- **`(rerun:)`** leaves lines, characters and links alone, where 3.3.9 empties them.
- **`(source:)`** writes `(?a + ?b)'s 1st` with its brackets, and `?a's (a: 1, 2)` and `?a's (1.5)` with their numbers. 3.3.9 writes `?a + ?b's 1st`, `(a:0,1)` and `1.5th`, which read back as something else.

### 74. Styles for what's in a hook: `(char-style:)` and its kin (deliberate)

For `(char-style:)`, `(line-style:)`, `(link-style:)` and `(enchant-in:)`:

- **Repeats.** When a `(live:)` hook, a `(link-repeat:)` or a repeated `(append:)` gives a hook one it has, the new one takes the old one's place. 3.3.9 keeps both, so sizes multiply and the page slows down.
- **Dialogs.** On a dialog, they style the message. 3.3.9 styles the buttons too.
- **Hidden text.** A styled hook that's hidden and shown again has its text. 3.3.9 loses it.
- **`(enchant: ?a's chars, (char-style: …))`** styles each character. In 3.3.9 a character holds none, so it does nothing.
- **Crashes.** `(char-style: (for: …))` and `it is "a"` in the lambda stop the passage in 3.3.9.

### 75. Hooks whose changers come after other macros (deliberate)

- **`(enchant: ?a, (bg: red))(text-size: 2)|a>[x]`** has both styles. In 3.3.9 any `(enchant:)`, `(change:)` or `(click:)` that names a hook first puts its wrap between the hook and its own changer, which then fails with an error.
- **`(enchant: ?link, …)` on a `(link-rerun:)`** stays after a click. 3.3.9 puts the link back without it until something else renders.
- **`(replace:)` twice with a `(t8n:)`** plays the second one's transition. 3.3.9 nests the first around it if it's still playing.

### 76. Infinity and NaN survive a save (deliberate)

Both come from overflow, such as `1e308 * 10`. 3.3.9 writes them into a save as `null`, so reading the variable after a load is an error. Here they're written as `1e999` and `(1e999 - 1e999)`, which a load reads back as they were. That goes for variables, and for values in arrays, datamaps and datasets. A changer, command or data name holding one still fails the save, with the reason in `LastSaveError`.

### 77. `(action: "click")` leaves a passage link as it is (deliberate)

In 3.3.9, `(action: "click")[[x->b]]` and the same on `(link-goto:)` only follow the link on a double click. The macro's article calls `"click"` the normal behaviour of a link, so that looks like a mistake, and here a click works.

### 78. Links and clicks that share a hook with something else (deliberate)

Changers added together behave as in 3.3.9 except where its hook ends up out of the player's reach:

- **Timed.** A link in an `(after:)` or `(live:)` hook, as in `(after: 2s)+(link: "p")[x]`, never shows its hook there. And `(after: 2s)+(click: ?a)[x]` shows `x` when the time comes, clicked or not, and again on a click. Here the hook waits for both.
- **After a `(link-rerun:)`.** In `(link-rerun: "p")+(link: "q")[x]`, a second click on `p` acts on `q` there, as both labels sit in one hook. Here it shows `q` again.

### 79. A styled hook keeps its own changer (deliberate)

With `(change: ?a, (bg: red))` or `(enchant: ?a, (bg: red))` before it, `(if: $x)|a>[text]` is an error in 3.3.9 and shows its text whatever `$x` is, since the style's element comes between the changer and its hook. Here the changer works and the hook is red. In 3.3.9 that also keeps a `(change:)` off a later hook that `(hook:)` names, and here it doesn't.

### 80. Testing macros among links and clicks (deliberate)

- **`(after-error:)` with a link or click** keeps everything back until an error shows. In 3.3.9 `(after-error:)+(link: "p")[x]` shows the link at once, and using it never shows `x`.
- **`(test-true:)` after a click.** `(click: ?a)+(test-true:)[x]` shows `x` at once in 3.3.9, and again on a click. Here it waits for the click.
- **Errors `(after-error:)` doesn't hear.** One in the `via` lambda of an `(enchant:)` sets it off in 3.3.9 and not here.
- **`(assert-exists: ?link)`** doesn't see a `[[link]]` after it in 3.3.9. Here it does, as with hooks.

### 81. Storylets that are commented out (deliberate)

In 3.3.9 a `(storylet:)` or other metadata macro inside an HTML comment or verbatim text still counts, so `<!-- (storylet: when true) -->` makes its passage a storylet. Here it does nothing, as the author meant; 4.0 began ignoring commented ones too. Also, a macro holding one of these, as `(metadata: "a", (urgency: 1))` does, is an error that adds nothing to the passage, where 3.3.9 reports it and adds the value all the same.

### 82. String patterns that 3.3.9 breaks (deliberate)

These work here, as the manual says they should:

- **`(trimmed: whitespace, " a ")`** is a JavaScript error in 3.3.9. 4.0 fixed it.
- **A pattern as the type of a custom macro's parameter**, like `(macro: (p: "a", digit)-type _v, […])`. 3.3.9 refuses every value given for it.
- **Typed variables in `(str-replaced:)`.** A spread one, like `...digit-type _d`, is an error in the lambda in 3.3.9, and so is one in a pattern inside `(p-ins:)` that matched the other case. A temp variable with the same name as one also keeps its value here, where 3.3.9 leaves the last match in it.
- **A typed variable whose part of the pattern wasn't used** is `""` in `(str-find:)`'s datamaps, where 3.3.9 gives an undefined value.

A pattern that tries too many ways to split a string, as `(p: ...(p-many: "a"), "b")` does with a long run of `a`, stops with an error instead of freezing the page.

### 83. `(stripes:)` is written as `(stripes:)` (deliberate)

3.3.9's `(source:)`, and so its saves, write `(stripes: 45, 10, red, white)` as `(gradient:45,0,red,10,red,10,white,20,white)`. A `(gradient:)` takes places from 0 to 1, so that's an error, and a save with stripes in a variable can't be read back. 4.0 does the same. Here it's written as the call that made it.

## Fixed

The full write-ups are in git: `git show 22b445c:MACRO-DIVERGENCES.md`. All dates are 2026 unless they give a year.

| # | What was wrong | Fixed |
|---|---|---|
| 1 | `(goto:)` didn't check that its target exists | 06-01 |
| 2 | `(else-if:)` was missing | 06-01 |
| 3 | `(if:)` and `(unless:)` gave a Boolean, not a changer | 07-03 |
| 4 | `(change:)` and `(enchant:)` refused strings and `via` lambdas | 07-04 |
| 5 | The `(click:)` family refused strings and a second changer | 07-07 |
| 6 | A stray `(else:)` was silent | 06-01 |
| 7 | Sizes compounded when nested. The rest was a 4.0 difference, now `COMPATIBILITY.md` row 10 | 12-10 |
| 8 | `(dm:)` overwrote duplicate names | 06-01 |
| 9 | `(text:)` took one value, and `(string:)` was missing | 06-01 |
| 10 | `(for:)` needed an item, and `(loop:)` was missing | 06-01 |
| 11 | `(replace:)`, `(append:)` and `(prepend:)` took one target | 07-15 |
| 12 | `(num:)` accepted a number, and `(number:)` was missing | 06-01 |
| 13 | `(align:)` knew only four arrows | 06-02 |
| 14 | `(sorted:)` refused numbers mixed with strings | 07-11 |
| 15 | `(folded:)` ignored `where` | 07-15 |
| 16 | `(random:)` refused fractions | 06-02 |
| 18 | Stacked clicks on one hook nested in reverse | 12-08 |
| 19 | A link to a missing passage could be followed, and ruined the save. It's now a label with an error, not 3.3.9's broken link | 07-12 |
| 20 | A string target didn't match across formatting | 07-15 |
| 22 | `(set: … into …)` and `(put: … to …)` were accepted | 07-18 |
| 37 | A hook revising itself kept its later content | 11-24 |
| 40 | A revision's own content couldn't revise its target | 11-24 |
| 47 | `(text-style: "none")` cleared a `(button:)` before it | 12-22 |
| 52 | A save that couldn't load was an error, not a dialog offering to delete it | 2027-01-01 |
| 54 | `(for:)` refused `where` | 12-11 |
| 59 | A position named by a string was an error | 12-11 |
| 60 | `(unpack:)` refused an untyped rest | 12-11 |
| 61 | Bare `each` lambdas, `each … where` and `making` without an item were errors | 12-11 |
| 43 | `(for:)` with a click, hover or link changer was an error | 2027-01-01 |
| 42 | `(replace: "x", ?a)` ran its content for the `x` that emptying `?a` had removed | 2027-01-01 |

## Checked, and the same

These matched in their arguments, types, errors and edge cases, so audit them again only if they change: `(set:)`, `(put:)`, `(print:)`, `(a:)`, `(either:)`, `%`, `(opacity:)`, `(font:)`, `(text-colour:)`, `(text-style:)` with its `"none"` and unknown names, `(history:)`, and the arguments and `pos` of the macros that take lambdas.

A few look like gaps and aren't: in 3.3.9 too, a bare URL stays text, a CSS name such as `papayawhip` is an error outside a string, `$a 's 1st` is an error, and `(num: "0x10")` is 16.
