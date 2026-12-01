# The rest of the (show:) family: (hook:), (link-show:) and (rerun:)

Plan, 2026-12-01, revised after Gemini 4 Neon's reviews and with what the build measured, and built the same day. Measured afterwards, 61 of the 62 `show2` snippets match real 3.3.9 (the other is the recorder's unmarked CSS bold), as do all 22 `clicks5` cases, and the reference spec suite went from 5,081 to 5,107 passing checks under the 3.3.9 profile. The overnight queue's last item. `(show:)` and `(hide:)` shipped on 2026-11-23. This adds the three that remain: `(hook:)` names a hook from a computed string, `(link-show:)` is a link that reveals hidden hooks, and `(rerun:)` re-renders visible hooks from their source. Sand-dancer calls `(link-show:)` about as often as `(show:)`.

## How reference does it

From `ts/macrolib/stylechangers.ts`, `ts/macrolib/links.ts` and `ts/macrolib/commands.ts`, with 73 cases recorded on real 3.3.9, 21 of them with clicks.

- **`(hook: String) -> Changer`.** Its check:
  - Errors on an empty string, with "The string given to (hook:) was empty.".
  - Errors on a name with only dashes and underscores, with `The string given to (hook:), "--", contained only dashes and underscores.`.
  - Otherwise makes ``new Changer(`hook`, [newName])`` with `newName = insensitiveName(name)`, and its effect is `d.attr.push({name})`.

  Measured:
  - `(hook: "a")[x](replace: ?a)[y]` is `y`, and `(hook: "My-Hook")` answers to `?myhook`.
  - It replaces a written name: `(hook: "a")|b>[x]` answers to `?a` and no longer to `?b`.
  - It composes, `(hook: "a") + (hidden:)[x](show: ?a)` is `x`, and it works stored in a variable.
  - On a command it names nothing: `(hook: "a")(print: "x")(replace: ?a)[y]` is `x`.
  - `(source:)` shows `(hook:"myhook")`, and `(print:)` shows `[A (hook:) changer]`.
- **`(link-show: String, ...HookName) -> Command`.** It sets `cd.data.clickEvent`. On a click it calls `link.contents().unwrap()`, so the label stays as plain text, and then reveals each hook exactly as `(show:)` does: only hidden ones, restoring a `(hide:)`'s content as it was and otherwise rendering the hook's source with its temp variables.
  - **Errors:** an empty label is "Links can't have empty strings for their displayed text.", and it needs at least one hook name.
  - **`?page`** is accepted and does nothing.
  - **Measured:**
    - `|a)[x](link-show: "go", ?a)` shows `go`, then `xgo`.
    - A visible target changes nothing but the label.
    - Attached changers style the link.
    - It can be stored and printed later.
    - After a `(hide:)` it puts the content back.
- **`(rerun: ...HookName) -> Command`.** It shares `(show:)`'s registration: ``(data !== undefined) === (name === `rerun`)`` means `(rerun:)` skips hidden hooks. For each visible one it renders `elem.data('originalSource')` into the hook with `append: 'replace'`, with its `tempVariables`.
  - **Errors:** `?page` errors as "You can't (hide:) the ?page. Sorry.".
  - **`?passage`:** 4.0 re-renders the passage, and 3.3.9 throws a JavaScript error.
  - **Measured:**
    - `(set: $n to 0)|a>[(set: $n to it + 1)$n](rerun: ?a)` is `2`, and twice is `3`.
    - It restores what a `(replace:)` changed.
    - A hidden hook stays hidden.
    - The temp variables are the scope's as they are now: `(set: _t to 5)|a>[_t](set: _t to 6)(rerun: ?a)` is `6`.
    - `?a's 1st` reruns one hook.
    - `(link-rerun: "r")[(rerun: ?a)]` counts up on each click.
    - A hook can rerun itself from a link inside it.

## Design

1. **`(hook:)`.**
   - **The macro:** `HookMacro` checks its string and makes a changer with a `HookNamePatch`, which sets `HookDescriptor.HookName` to the insensitive name. The last `(hook:)` composed wins, as measured. `Changer.HookName` reads it from the descriptor whether or not the changer is enabled. `ChangerCall` already stores the name insensitively for `(source:)`, and `(hook: "My-Hook") is (hook: "myhook")`.
   - **Renaming:** `ApplyChangerHook` swaps in a shallow copy of the hook with the new name before anything else looks at it. The AST is shared by `(for:)`, `(display:)` and every session, so it's never changed. The hidden path uses the renamed copy, so `(hook: "a") + (hidden:)` plants `?a`.
   - **Commands:** no command is named, built-in or custom. Reference's command target is the `<tw-expression>`, which `?a` doesn't match, and 3.3.9 shows `x` for `(hook: "a")($m:)(replace: ?a)[y]`.
2. **`(link-show:)`.**
   - **The macro:** `LinkShowMacro` takes hook names (`ITakesHookNames`) and has `MinArgs` 2.
     - **Its check** validates the label with `LinkMacroSupport.ValidateText` and the rest as hook names, `?page` allowed, as measured.
     - **It guards** like `(link-undo:)` when there's no output or no render tree.
   - **In prose:**
     - It plants the label with `PlantLinkLabel`, then an anchor with `PlantAnchor`, so an error from the reveal shows by the spent label rather than being lost.
     - Then it adds a single-use `Interaction` that targets the label. Its `RenderDeferredHook` first takes the label's region off, as reference's `link.contents().unwrap()` runs before the reveal, so a revealed `(replace: ?link)` doesn't find it. Then it calls `ShowMacro.Reveal` on the hook names.
   - **Attached changers:** reference uses the attached changer twice: on the link with `transitionDeferred: true`, and on each revealed hook with `transitionDeferred: false`. So `FromValue` gives `(link-show:)` its own attach path. The label is drawn through `ApplyToCommand` with the changer less its transitions (`Changer.WithoutTransitions`), inside `BeginPrintedOutput` as the command's own run is, and the whole changer is handed to the reveal. A changer with `(output:)` takes the ordinary path, so the custom command it captures keeps its source.
3. **`(rerun:)`.**
   - **What each hook keeps:** an `Original` on `RenderHookNode`, a `HiddenHookContent` that renders the hook as written, in the temp scope chain where it was written. The scope chain is captured before the hook's own scope is pushed. The content's size is measured only when it's rerun.
     - **`Visit(HookNode)`** sets it for every named hook. It builds it from the written hook, not a `(verbatim:)` or `(collapse:)` view: the view records the hook it came from (`HookNode.ViewOf`) and whether it collapses. 3.3.9 reruns `(verbatim:)|a>[$x]` as `2`, rendered, and `(collapse:)|a>[ $x   y ]` as `2 y`, collapsed, while the passage renders.
     - **`PlantHiddenHook` and `ApplyToHiddenHook`** set it too, so a hook `(show:)` or `(link-show:)` reveals can be rerun, as measured. A hook a `(link:)` hid reruns as its reveal does, link and all: 3.3.9 shows `go` again for `(link: "go")|a)[$x]` once shown, clicked and rerun.
     - **`PlantLiveHook` doesn't.** 3.3.9 leaves an `(after:)` hook alone: `(after: 1ms)|a>[$x](link: "r")[(set: $x to 5)(rerun: ?a)]` still shows `1`.
   - **The macro:** `RerunMacro` takes hook names. Its check is `HookArgs.Check`, the `?page` error included.
   - **Attached changers:** `(rerun:)` is `CommandRole.Reveals`, and `RevealWith` now dispatches on the command's name, to `ShowMacro.Reveal` or `RerunMacro.Rerun`, so attached changers reach the right one. `(if: false)(rerun: ?a)` does nothing, as measured.
   - **Each target:** for each one that's visible, has an `Original`, isn't hidden and isn't pending a hide:
     - It moves the hook aside from a builder still writing it, as `Changer.RenderInPlace` does, and then lets the rerun's own builder own the hook. Its style layer and the hook its content renders in count as that builder's layers, since reference renders straight into the hook. So a hook rerun from inside itself shows `xy`, and one rerun again from inside the rerun, with an `(append:)` after, shows 3.3.9's `xZ`.
     - A `(verbatim:)` or `(collapse:)` attached to `(rerun:)` applies, as for `(show:)`: 3.3.9 shows `$x` and `a b`.
     - It clears every child, as reference's `append: 'replace'` does. Unlike `(show:)`, it doesn't keep click anchors, so a rerun hook with a `(link:)` shows one link, as measured.
     - It renders the original into the hook under the attached changer's styles, within the nested-render budget `(show:)` charges.
     - It drops the empty anonymous wrapper a render that wrote nothing leaves, and any empty style layer around it, so the hook still counts as empty for enchantments and clicks.
   - **The temp scopes are live references**, so a later `(set: _t …)` shows, as measured.
   - **`?passage`** is an in-prose error when the command runs, "(rerun:) can't rerun ?passage here", recorded as a divergence. A stored `(rerun: ?passage)` is fine, as measured. 3.3.9 throws there, so no 3.3.9 story depends on it, and 4.0's re-render of the whole passage is a larger change.
4. **Limits.** A hook that reruns itself on every render, such as `|a>[(rerun: ?a)]`, is stopped by the nested-render budget and depth limit `(show:)` and `(display:)` use.
5. **Saves.** These macros' values are an ordinary changer and ordinary commands, so they save through `ToSource` as any other: `(hook:"a")`, `(link-show:"go",?a)`, `(rerun:?a)`.
6. **Profiles.** No differences between 3.3.9 and 4.0 found besides `(rerun: ?passage)`.

## Tests

- **`HookMacroTests`:**
  - The measured cases.
  - Errors.
  - The last of two composed wins.
  - Equality.
  - With `(hidden:)` and `(show:)`.
  - Stored in a variable.
  - Inside `(for:)` with a computed name, the AST left unchanged.
  - Built-in and custom commands not named.
  - `(source:)` and `(print:)` of it.
  - A save round trip.
- **`LinkShowMacroTests`:**
  - The click cases.
  - The errors and `?page`.
  - A visible target.
  - After `(hide:)`.
  - The spent label not matched by `?link`.
  - A changer styling both the label and the revealed hook, with a transition only on the hook.
  - Stored.
  - A save round trip.
- **`RerunMacroTests`:**
  - The measured cases:
    - Counting, temp variables, and restoring after `(replace:)`.
    - Hidden and hide-pending hooks.
    - From inside the hook and from a link inside it.
    - With `(link:)` and `(link-reveal:)` inside.
    - `(verbatim:)`, `(collapse:)` and `(after:)` hooks.
    - After `(show:)` and `(link-show:)`.
    - `(if: false)` and a style attached.
    - `?a's 1st`.
  - `?page` and `?passage`.
  - Stored.
  - A hook rerunning itself stopping at the budget.
- **Bench:** a `show2` set of 62 snippets in the macros suite and a `clicks5` set of 22 click cases.

## Docs

- `CHANGELOG.md`, under Added.
- `README.md` rows.
- `TODO.md`: drop the `(show:)` family entry.
- `MACRO-DIVERGENCES.md`: `(rerun: ?passage)`.
- `ARCHITECTURE.md`: a hook's `Original`, beside `Hidden`.
- `CLAUDE.md`: the test count.
