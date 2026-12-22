# Composed changers and passage-link transitions

Fourth draft, 2026-12-22. Outside reviews covered the first and the third, and measuring mixed chains changed the second. The whole plan has also been tried as a scratch prototype: see "Tests". Two fixes to what a host receives, both open in `TODO.md`:

1. **A composed changer's styles merge into one layer.** `(box: "=XX=")+(bg: blue)[a]` sends one `StyleSpec` with a box and a colour, as Harlowe styles one element, where today it sends a colour layer inside a box layer.
2. **A passage link's own transition is marked**, so a host can tell it from the transition of a hook around the link.

They ship together because both change the layers hosts read, and hosts should have to adapt once.

Both apply under every profile. 4.0's `ChangeDescriptor.update` (`ts/internaltypes/changedescriptor.ts`) applies styles as 3.3.9's does.

## What 3.3.9 does

Measured on 2026-12-21 with the pinned `format.js` in the bench's browser: about 250 snippets by hand, 53,568 generated chains against the rules below, and 768 links followed against the rule for passage transitions. The only differences are the ones this plan lists. The scripts were throwaway ones, so step 1 records a proper suite.

**A composition styles one element.** `ChangeDescriptor.update` applies each changer's CSS to the hook's element in order, so a later one replaces an earlier one property by property. Properties whose values are functions are applied after all the others, in the same order.

| Source | 3.3.9's element | Sent here today |
|---|---|---|
| `(opacity: 0.5)+(opacity: 0.5)[x]` | opacity 0.5 | two layers, so 0.25 |
| `(opacity: 0.5)[(opacity: 0.5)[x]]` | two elements, so 0.25 | the same |
| `(opacity: 0.5)+(text-style: "fade-in-out")[x]`, either order | fades between 0 and 1 | between 0 and 0.5 |
| `(text-style: "underline")+(text-style: "strike")[x]` | struck through only | both lines |
| `(text-style: "underline", "strike")[x]` | struck through only | both lines, in one layer |
| `(text-style: "blink")+(text-style: "shudder")[x]` | shudders only | both |
| `(text-style: "fidget")+(text-style: "shudder")[x]`, either order | fidgets only | both |
| `(text-style: "mirror")+(text-style: "upside-down")[x]` | upside down only | both |
| `(text-style: "superscript")+(text-size: 2)[x]` | raised, 48px | raised, 48px |
| `(text-size: 2)+(text-style: "superscript")[x]` | raised, 0.83em of the text around it | raised, 0.83 of 48px |
| `(bg: "pic.png")+(bg: blue)[x]` | the image over the colour | the colour inside the image, covering it |
| `(box: "=XX=")+(bg: blue)[x]`, either order | the colour fills the box | the colour is behind the text, or outside the box |
| `(box: "==X", 2)+(box: "X")[x]` | one full-width box, 2 lines tall | a full-width box inside a third-width one |
| `(box: "=XX=")+(align: "=><==")[x]` | the box, moved to a 17% margin, its text centred | a half-width block inside the box |
| `(box: "==X")+(align: "=><=")+(button: "=XXX=")[x]` | one box, half as wide as the page, at a 20% margin | a button in a centred block in a box |
| `(float-box: "X", "X=")+(button: "=X=")[x]` | one panel, a third of the window wide, a third of the way across | a third-width button in a full-width panel |
| `(float-box: "=XX=", "=X=")+(text-style: "shudder")[x]`, either order | the panel at the window's left edge, shuddering | the panel in its place, its text shuddering |
| `(button: "=XXX=")+(text-style: "none")[x]` | a button, the page's whole width | no button |
| `(text-style: "bold", "none", "italic")[x]` | italic | bold and italic |
| `(text-style: "italic", "none")[x]` | plain | italic |

`TODO.md` says "Inline styles don't notice" the nesting. The opacity, line, animation and size rows show they do.

**A transition isn't one of those styles.** On a hook, a command, a `(link:)` or an `(append:)`, 3.3.9 puts `<tw-transition-container>` *inside* the styled element. So in `(bg: blue)+(t8n: "fade")+(t8n-delay: 1s)[x]` the blue shows at once and the text arrives after a second. One layer holding both would lose that, so the transition stays a layer of its own, as it is today.

**A passage transition comes only from the link.** The click handler in `macrolib/links` starts with the `passageT8n` data of the `<tw-expression>` around the link, then adds that of each `<tw-enchantment>` inside that expression, later ones winning. What it plays when the link is followed:

| Source | Depart | Time | Sent here today |
|---|---|---|---|
| `(t8n-depart: "slide-left")[[Next]]` | slides left | 800 ms | a depart layer |
| `(t8n-depart: "slide-left")(link-goto: "Next", "b")` | slides left | 800 ms | a depart layer |
| `(enchant: ?link, (t8n-depart: "slide-left"))[[Next]]` | slides left | 800 ms | a depart layer |
| `[[Next]](click: ?link, (t8n-depart: "slide-left"))[hi]`, or `(mouseover:)`: the styling of a region on the link | slides left | 800 ms | a depart layer |
| `(t8n-depart: "slide-left")(link-undo: "Back")`, or enchanted on it | slides left | 800 ms | a depart layer |
| `(enchant: ?link, (t8n-depart: "fade"))(t8n-depart: "slide-left")[[Next]]` | fades | 800 ms | the fade inside the slide |
| the same on `(link-undo: "Back")` | fades | 800 ms | the fade **outside** the slide |
| `(t8n-depart: "slide-left")[[[Next]]]` | at once | 800 ms | the same depart layer |
| `\|a>[[[Next]]](enchant: ?a, (t8n-depart: "slide-left"))` | at once | 800 ms | the same depart layer |
| `(enchant: ?page, (t8n-depart: "slide-left"))[[Next]]` | at once | 800 ms | the same depart layer |
| `(enchant: ?link, (t8n: "fade")+(t8n-time: 5s))[[Next]]` | at once | **5000 ms** | a fade layer with a time of 5000 |
| `(t8n: "fade")+(t8n-time: 5s)[[[Next]]]` | at once | **800 ms** | the same fade layer |
| `(enchant: "Next", (t8n-depart: "slide-left"))[[Next]]` | slides left | 800 ms | nothing |

The two rows with a time of 5 seconds send identical events, so no rule a host could follow tells them apart. Sending the depart and arrive names only around links would fix the three rows before them but not these. The layer needs a mark. `(link-undo:)` also needs its layers the other way round: see "Marking a passage link's layer". The last row is a gap of its own: see "Not in this slice".

## Design

### Merging

`Changer.BuildDescriptor` already runs every patch and then tidies the list with `OpacityFirst`, which moves opacity layers outermost so that an opacity fades the background it was composed with. That's a partial answer to the same nesting. A fold takes its place:

- **`StyleMerge`**, a small internal class, takes layers one at a time and gives back one new spec, by the rules below. `BuildDescriptor` runs `descriptor.Styles` through it when there are two or more, and leaves that one layer there. The transition layer is then added after it, as now. So a changer sends at most two layers.
- **`TextStyleMacro` uses the same class** for the names in one call, one at a time, so a call and a chain can't disagree. `"none"` drops the names before it in the call as well as earlier changers.
- **`"none"` leaves a button.** 3.3.9 keeps a button's frame in a class, which `"none"` doesn't clear, so `ClearStylesPatch` clears every layer and, if one had a `Button`, adds one with a `Button` at 100% and no margin. That closes #47, which was left open because it seemed to need a channel of its own.
- **Nothing else about the patches changes.** `StylePatch` still adds a layer, and a host's own `IChangerPatch` that adds one is merged too.
- **It never writes to a patch's spec**, which every changer composed from that patch shares, nor to its `Effects` list.
- **`OpacityFirst` goes.** One layer holds the opacity and the background together.
- **A changer attached to a custom command goes on after the command's own.** `(text-colour: blue)($m:)` is blue in 3.3.9 whatever colour the macro's `(output:)` hook has, and here it was the other way round. Merging would have spread the wrong winner from a few styles to all of them, so `RunCommand` now composes them in 3.3.9's order. 4.0-unstable's order differs, which `COMPATIBILITY.md` records. Found while building step 2.
- **Public types keep their shape.** `HookDescriptor.Styles` and `RenderStyleNode.Styles` stay lists, now of at most two.

Only changers joined with `+` merge. Nested hooks, a hook's own changer and an enchantment on it, and two enchantments on one target are separate elements in 3.3.9 and stay separate layers.

### The rules

"Earlier" and "later" are the order in the `+` chain. Where one field replaces another, the other is cleared, so a merged layer never leaves a host to choose between two.

| Fields | Rule |
|---|---|
| `Color`, `BackgroundImage`, `FontFamily` | the later one that's set |
| `Opacity` | the later one that's set, but `Blink` or `FadeInOut` in the result clears it, in either order: their keyframes set `opacity` themselves |
| `Bold`, `Italic` | set if either is |
| `Underline`, `Strikethrough` | one property, `text-decoration`: a later layer that sets either replaces both |
| `BackgroundColor` and `TextEffect.Mark` | one property: the later replaces the earlier |
| `TextEffect.Superscript` and `Subscript`, the `Superscript` flag, and `FontSize` | the later shift replaces the earlier one and clears an earlier size, as its own 0.83em is a size. A size after a shift is kept beside it, and means the text is raised at that size. One layer that holds both keeps both |
| `Condense`, `Expand` | the later |
| `Outline`, `Shadow`, `Emboss`, `Smear`, `Blur`, `Blurrier` | the later |
| `Mirror`, `UpsideDown` | the later |
| `Blink`, `FadeInOut`, `Shudder`, `Rumble`, `Sway`, `Buoy`, `Fidget` | the later, but `Fidget` wins in either order: it's the only one whose `animation` is a function |
| `Alignment` | the later |
| `Box`, `FloatBox`, `Button`, `AlignCenterOffsetPercent` | folded together: see "Shapes" |
| `Transition` and the other transition fields, `WholePage`, `PassageLink` | carried the same way as the value fields and flags above. Twinelike's own macros never put these on a layer that's merged: the transition is folded apart, and the passes mark `WholePage` afterwards. Carrying them means a host's own patch loses nothing. `TransitionId` is a plain number, so it's set when it isn't 0 |

That covers every field and all 20 effects. The style rows were compared with 3.3.9's computed styles, text colours aside, for all 36,689 chains and calls of up to three of its 25 style names, `(text-size:)` and `(bg:)`. Then the whole table, with the shapes below, was compared for 12,000 random chains of two to six that mix 50 changers of every kind, colours, opacity and moving styles included. That covers every CSS property those 50 set, a cap or an automatic margin through the place and width it gives. Every chain matched, but for the half-width alignments under "Shapes" and the deliberate differences below. Breaking any of nine rules on purpose made the comparison fail. The prototype's `StyleMerge` then gave the same layer as those rules for 60,000 chains, all 2,500 pairs included.

### Shapes

A box, a float box, a button and a centred `(align:)` all write the same few properties of one element: a width, a cap (`max-width`), a left margin and a height. So the fold keeps one of each, and every changer sets what it has and leaves the rest:

| Changer | Width | Cap | Left margin | Height | Also |
|---|---|---|---|---|---|
| `(box:)` | its own | its own | its own | its lines, if it has any | |
| `(float-box:)` | its own | its own | | its share of the window | fixed, with its left and top |
| `(button:)` | its own, or 100% | | its own, if it has a sizing line | | a button |
| `(align:)`, centred | | 50% | the arrow's, or "middle" | | |
| `(align:)`, justified | | 50% | | | |
| `(align:)`, left or right | | | | | |

Nothing but `"none"` undoes being fixed, and nothing undoes being a button. At the end, the width is the smaller of the width and the cap, and "middle" is half of what that leaves. Then:

- **With a float box anywhere in the chain**, the layer has a `FloatBox`: that width, the margin added to its left ("middle" adds nothing), its top and its height. A moving style in the result replaces its own left (`Shudder`, `Sway`, `Fidget`) or top (`Rumble`, `Buoy`, `Fidget`) with 0, in either order, because those keyframes animate `left` and `top` from 0. A margin is still added.
- **Otherwise, with a box**, it has a `Box`: that width and margin, and the lines.
- **Otherwise, with a button**, it has a `Button` of that width and margin. The margin stays `null` when nothing set one, as `(button:)` alone sends.
- **A button beside a float box or a box** is `Button` at 100% with no margin, since it fills them.
- **`AlignCenterOffsetPercent`** is set only when there's none of the three, from the last `(align:)`. Otherwise the shape already holds it. A host's own patch that sets it with no `Alignment` is carried like the value fields.

Run as a script, this fold gave the browser's own position, width and height for all 2,379 chains of up to three of thirteen such changers, and for 2,500 random chains of four to six.

A margin and a width can now add up to more than 100, as `(button: "=XXX=")+(button:)` gives 20 and 100. A float box's left can pass 100 by itself, as `(box: "==X")+(float-box: "==X", "X=")` gives 133. 3.3.9 lets both run past their container, and the fields' docs will say so.

Two results don't fit the fields. A box with lines after a float box sets the panel's height in lines, and `FloatBoxSpec` measures against the window, so the float box's own height stays: 70 of the 2,379. And `(align:)` alone, centred or justified, is half as wide in 3.3.9, which isn't sent today either: 110 of them, left out below.

### Deliberate differences

A new entry in `MACRO-DIVERGENCES.md`, low severity:

- **A shadow style after one that hides its text.** `(text-style: "blur")+(text-style: "shadow")` is invisible in 3.3.9: `blur` turns the text transparent, and `shadow` then reads that as its colour. The same goes for anything in the shadow group after `outline`, `smear`, `blur` or `blurrier`, itself included. Here the later style shows.
- **A box's height in lines after a float box**, as above.
- **The line height of a size before a superscript or subscript.** 3.3.9's `(text-size:)` also sets `line-height`, which the later shift doesn't replace. So `(text-size: 2)+(text-style: "superscript")[x]` makes its line 72px tall there, where a superscript alone makes it 44px. Here the size goes, and nothing says how tall the line was.
- **A flip after an `(align:)` or `(box:)`, or with a `(button:)`.** `mirror` and `upside-down` set `display: inline-block` in 3.3.9, which replaces the block's own `display`. So `(align: "==>")+(text-style: "mirror")[x]` isn't aligned there, and a box sits in the line with the text beside it. Here the block stays a block in either order, as today.

With #47 closed, that leaves 40 active, as now. Neither of this plan's two fixes was among them: both were only in `TODO.md`.

#46 gets a line: two `(text-style:)` calls that end in the same styling compare equal, so `(text-style: "underline", "strike") is (text-style: "strike")` becomes true. Changers still compare patch by patch, and `(source:)` and saves still write the calls as the author made them.

### Marking a passage link's layer

- **`StyleSpec.PassageLink`**, a `bool` like `WholePage`: true on the transition layer of a changer attached to a passage link or to `(link-undo:)`, enchanted onto one, or styling a click or hover region on one. It styles nothing, so `IsEmpty` ignores it, as it ignores `WholePage`. `Equals`, `GetHashCode` and `Clone` include it.
- **Set in `BuildDescriptor`**, from the `aroundLink` argument that already lets a time on its own through. The transition spec there is built fresh for each descriptor, so marking it can't reach a shared one.
- **`aroundLink` reaches two more places.** `InteractionPass` passes it for a region of any kind whose target is a passage link or a `(link-undo:)` label, as `EnchantmentPass` already does for passage links. And `(link-undo:)` counts as a passage link in `BodyRenderer`'s attach and in both passes. The passes need to know that a label belongs to `(link-undo:)`, so `LinkUndoMacro` sets an internal flag on the label's `RenderHookNode` when it plants it. `(link:)` and `(link-show:)` plant the same kind of label and leave it unset: 3.3.9 handles their clicks before it reads any passage transition.
- **A `(link-undo:)`'s own changer goes outside its enchantments.** 3.3.9 nests every link the same way: `<tw-expression>` with the link's own changer, then each `<tw-enchantment>`, then `<tw-link>`. Here `(link-undo:)` is the one that differs. Its label is a `RenderHookNode` and the only child of its changer's node, so `TargetWraps.Place` takes it for a hook with a changer of its own, and puts enchantments, click regions and `(change:)` outside. That's wrong for colours too: `(enchant: ?link, (text-colour: red))(text-colour: blue)(link-undo: "Back")` is blue here and red in 3.3.9. So `Place` leaves a hook with a `LabelRegionId` out of that rule. The winning colour was compared for 24 mixes on each of the eight kinds of link Twinelike has: only `(link-undo:)` differs today, in 11, and none do in the prototype.
- **A `(link-undo:)` with nothing to undo has no link**, found while building step 3, so its second string isn't marked and takes all of its changer, a `(transition:)` included. When `(forget-undos:)` puts the string in the link's place later, 3.3.9 renders it into the command's own element, so what was put on the link goes, and only the changer's styles stay. While the link shows, its own `(transition:)` isn't sent: 3.3.9 defers it, and it never plays there.
- **`TransitionDepart` and `TransitionArrive` are dropped where `aroundLink` is false**, since 3.3.9 does nothing with them there. They go before `BuildDescriptor` decides whether there's a layer to send, so `(t8n-depart: "slide-left")+(t8n-time: 5s)[x]` sends none, not one with only a time. Hosts and page scripts that look only at those two fields are then right without changing, and the fields' docs, which already say "around a passage link", become true.
- **The host's rule**, in the field's docs and `ARCHITECTURE.md`: following a link plays the depart, arrive and time from the marked layers around it, the innermost that sets each, or `instant`, `dissolve` and 800 ms. A marked layer's `Transition` is the link's own arrival, not the passage's.

The prototype's marks and that rule gave what 3.3.9 plays for all 768 mixes of a link's own changer, an enchantment before or after it, a click or hover region, a `(change:)` and a hook around it, on `[[links]]`, `(link-goto:)`, `(link-undo:)` and a `(link:)` that runs `(goto:)`. Without the change to `Place`, 118 of the 192 on `(link-undo:)` play the wrong one.

### The HTML adapter

`HtmlRenderOutput` already writes one span for one layer, so `(box:)+(bg:)` fills the box, and a button at 100% fills a box or panel, with no change. Three recipes need care, because they'd now share a span with what they undo:

- **A superscript or subscript** writes its own `font-size: 0.83em` after the layer's `FontSize`, for the two effects and for the `Superscript` flag. When `FontSize` is set, all three must leave it out.
- **A flip or a moving style** writes `display: inline-block` after the `display: block` of a box, float box, button or off-centre alignment. Beside one of those it must leave it out. 3.3.9 never sets it for a moving style at all.
- **A blur** hides the text and draws its shadow in `currentColor`, which is then transparent too. `(text-style: "blur")+(text-colour: red)` showed red only because the colour had a span of its own inside. In one span the shadow takes the layer's colour. Found while building step 2.

It also writes `data-passage-link` on the span of a marked layer, beside its `data-t8n-*` attributes, so a page's own script can follow the host's rule.

The colours, timings and shadows of the adapter's text styles are still not 3.3.9's, which `TODO.md` records and this slice leaves.

## Not in this slice

Found while measuring, and to be added to `TODO.md`:

- **A centred or justified `(align:)` on its own is half as wide** in 3.3.9, so its text wraps at half the page. Here it takes the whole width. An `(align:)` after one keeps that half width there, and an off-centre one's margin.
- **`(enchant: "Next", …)` doesn't reach a link's label.** In 3.3.9 it styles the label of `[[Next]]` and sets its passage transition. Here it does nothing.
- **An `(enchant:)`, `(change:)` or `(replace:)` puts its transition *outside* the styled element** in 3.3.9, so `|a>[x](enchant: ?a, (bg: blue)+(t8n: "fade"))` fades the blue in with the text. Here the transition is always the inner layer, so the blue shows at once.
- **`(append: ?a)+(bg: blue)[y]` colours the whole of `?a`** in 3.3.9, which styles the target's own element. Here only what's appended is coloured.
- **Passage transitions of `(goto:)`, `(undo:)`, `(click-goto:)` and the like** come from changers attached to the command, in 3.3.9. Nothing of theirs reaches a host here.
- **The HTML adapter writes a plain `(align:)` as `text-align` on an inline span**, where it does nothing. 3.3.9 also makes the hook a block.
- **A `(transition:)` on a `(link-undo:)` plays on its second string** in 3.3.9 even when `(forget-undos:)` shows it later. Here only when it shows from the start.
- **`(verbatim:)` on a link** prints the link's HTML in 3.3.9. Here it stays a link, which is better.

## Steps

1. **Record first.** Two new kinds in `tools/bench/record.mjs`, with matching probe commands and suites, before any change to the runtime:
   - **`styles`**: for each snippet, the elements around its text, outermost first, each as named values in Twinelike's terms, with a transition container as an element of its own. The recorder reads computed styles, and a shape as the browser's own left edge, width and height, in percentages of the page or window. The probe writes the same from the layers, working a shape out as a host would. Animations are paused at the start of a cycle, where `left` and `top` are 0, and the opacity is also read halfway through. The cases are the 2,379 chains of shapes, the 1,381 chains and calls of up to two styles, sizes and backgrounds, the 918 pairs of changers from two different kinds, 2,000 random chains of two to six from a fixed seed, and the hand-written ones above. Playing 12,000 chains took the browser about eight seconds.
   - **`link-t8n`**: for each snippet, the depart, arrive and time that following its first link plays, read from the outgoing and incoming containers. The probe applies the host's rule above. The cases are the passage-link table's and the 768 mixes above, which take the browser about ten seconds.
   - `verify.mjs --update` records today's counts, so steps 2 and 3 show their gains.
   - **What stays unmatched, by design:** the 70 and 110 shapes above, the chains in the other suites that end the same way, a flip that comes after a block or with a button, and a case each for the next three items under "Not in this slice" and for the `(link-undo:)` one. The suites' `about` lines say so. Two of the deliberate differences don't show there, so only the divergence entry records them: a shadow style is named by its offsets and not its colour, and a layer has no line height.
2. **Merge.** `StyleMerge`, the call in `BuildDescriptor`, `TextStyleMacro`, `ClearStylesPatch`, and the adapter's two rules. Only the unmatched cases above, and those step 3 fixes, are left.
3. **Mark.** `PassageLink`, the dropped fields, the interaction pass, and `(link-undo:)` with its nesting.
4. **Docs**, below. Then delete this plan.

Each of steps 1 to 3 is a commit that passes everything on its own.

## Tests

The prototype, with every rule here, failed 31 of the 6,790 tests on net8.0, and left the counts of all 13 suites that a plain `verify.mjs` runs as recorded. 29 of the 31 pin the nesting:

- **15 in `DeepTreeTests`** count one push per layer. The 1,024-patch limit stays, because doubling a changer thirty times would still make a billion patches, and its tests now expect one push. The small-stack tests keep their nested-hook cases, which are what still goes deep.
- **14 elsewhere** expect two or three layers: `ChangerTests` (2), `ChangerChainTests`, `StylingMacroTests` (2), `TextStyleMacroTests`, `EnchantMacroTests`, `BoxMacroTests`, `ButtonMacroTests`, `FloatBoxMacroTests`, `RenderTreeTests` (2) and `WrapNestingTests` (2). Each changes to the merged layer.

The other two:

- **`ButtonMacroTests.TextStyleNone_ClearsAButtonBeforeIt_ButNotAfter`** expects no style after `(button: "=XXX=")+(text-style: "none")`, which #47's fix changes.
- **`StyleSpecTests.EveryField_TakesPartInIsEmptyEqualsHashAndClone`** lets only `WholePage` be left out of `IsEmpty`, and `PassageLink` joins it.

New ones:

- **Every field and effect is covered.** A test reflects over `StyleSpec`'s fields, the transition fields and marks included, and over `TextEffect`'s values. It sets each on its own, merges it with an empty spec from either side, and expects the same spec back, a button with no margin included. A field or effect added later and forgotten in `StyleMerge` fails it. The prototype passes it.
- **What clears what, in both orders**: mark and background colour, underline and strike, shift and size, `Fidget` with each other animation, and an opacity with `Blink` and `FadeInOut`.
- **Shapes**: one test for each row and result above, each moving style on a float box in both orders, with and without a box's margin, and these chains of three: `(box: "==X")+(align: "=><=")+(button: "=XXX=")`, `(box: "=XX=")+(float-box: "X=", "X=")+(box: "X")` and `(align: "=><==")+(box: "=XX=")+(align: "==>")`. The recorded suite covers the rest.
- **No shared state**: a changer in a variable, composed twice and applied to two hooks, leaves the original as it was.
- **What stays apart**: nested hooks, a hook's changer and an enchantment, two enchantments, and a transition beside its styles.
- **`"none"`** in the middle of a chain and of a call, and after a button, alone and with a box after it.
- **The marks**: each row of the passage-link table, `(link:)` and `(link-show:)` labels not marked, no depart or arrive on an unmarked layer, and no layer for a time left on its own.
- **`(link-undo:)`'s nesting**: its own changer outside an enchantment, a click region and a `(change:)`, for a transition and for a colour.
- **The adapter**: `(box:)+(bg:)` and `(float-box:)+(bg:)` in one span, a button in a box and in a float box, a superscript with a size, by effect and by flag, and a box that shudders or is mirrored, still a block.

Before each commit: `dotnet build Twinelike.sln` with no warnings, `dotnet test Twinelike.sln` on net48 and net8.0, and `node tools/bench/verify.mjs`.

## Docs

- **`CHANGELOG.md`**, under Changed, with a **For hosts** note: a composed changer arrives as one style layer and at most one transition layer, a layer can now hold a box, a background, a button and a moving style together, and passage transitions are read from layers with `PassageLink`. The `(text-style:)` fixes go under Fixed, and so do the styles of an enchanted `(link-undo:)`.
- **`ARCHITECTURE.md`**: the host contract's two paragraphs on layers and on transitions, and the note that a changer's layers share one node.
- **Doc comments**: `StyleSpec`'s summary, the size, box, float box, button and transition fields, `HookDescriptor.Styles`, `RenderStyleNode.Styles`, `IRenderOutput.PushStyle` and `Changer.Apply`. They say what one layer now means:
  - a button beside a box or float box fills it;
  - a moving style or a flip beside a box, float box, button or alignment is the whole block's, so `(text-style: "mirror")+(align: "==>")` puts the text at the left edge, as turning the block over does;
  - a box's padding and lines, and how far a moving style goes, are in em at the layer's own size, so `(box: "X", 2)+(text-size: 2)` is 240px tall;
  - a margin and a width can add up to more than 100, and a float box's left can pass it alone.
- **`TODO.md`**: remove the two entries this closes, add those above, and drop the sentence about a changer of 1,024 layers from the resource limits, since it now sends one.
- **`MACRO-DIVERGENCES.md`**: the new entry, #46's line, #47 marked fixed, and the counts: 40 active and 9 fixed among the low ones. `CLAUDE.md`'s 40 stays.
- **`tools/README.md`**: the two new kinds.

## Risks

- **A host written around the nesting.** One that reads `Box` from one layer and expects its background in the next now finds both in one. One that takes a float box out of the page and then looks inside it for a button or a moving style now has to look on the float box's own layer. That's the point of the change, and pre-1.0 minor versions may break hosts, but the changelog must say it plainly.
- **Shapes are the fiddliest part**, for the rarest compositions. They're kept because the alternative, letting the layer hold two geometries, leaves every host to work out which applies, and because the rule is now one small fold that has been checked against the browser.
