# Test bench plan

What's left to test, game engines first. The bench compares Twinelike on desktop .NET with recordings of real Harlowe 3.3.9, and `tools/README.md` says how to use it.

## Where testing stands

| Measure | Result |
|---|---|
| Unit tests | 7,468 pass on .NET 8 and on .NET Framework 4.8 |
| Generated markup | 103,463 of 103,470 comparable snippets match 3.3.9 |
| Style layers | 6,566 of 6,753 match, and 185 of the misses are divergence #68 |
| Passage transitions | 1,187 of 1,200 match on links, and all 228 from commands |
| Recorded walks | Service Suspended, harlowe-demo and Early in the Morning match on all 1,449 steps, and so does Files-005 on its 108 |
| Reference's own specs | 5,780 of the 7,001 checks that need no browser pass. Real 3.3.9 passes 6,732 |
| `twinelike.dll`, fully trimmed or compiled with Native AOT | The same output as a normal build on every bench case and walk. `verify.mjs --publish trimmed` and `aot` check it |
| Unity 6000.5 on Windows, IL2CPP with stripping at High | The same output as .NET on every bench case and walk, and every kind of deep recursion ends cleanly on 320 KB and 512 KB stacks. Measured on 2027-01-01 through `verify.mjs --player` |

The other suites' counts are in `tools/cases/expected.json`.

## What to build, in order

### 1. The bench in CI (S)

CI builds and runs the unit tests, so a push can lose matches without failing. `node tools/bench/verify.mjs` needs no browser or network. Move CI and the tests to .NET 10 in the same change, because .NET 8 left support on 2026-11-10. The library stays on `netstandard2.0`, so no engine is affected.

The ratchet counts matches per suite, so one gain can hide one loss. Recording each case's result would catch that, with a reason beside each deliberate mismatch.

### 2. The rest of Unity (S)

A Windows IL2CPP player with managed stripping at High matches .NET (above). Two things are left:

1. Run the `--stack` shapes on a phone.
2. Once there's a TextMeshPro adapter, set the text, find a link with `TMP_TextUtilities.FindIntersectingLink`, and click it.

### 3. A Godot export (S)

A Godot project that plays the same suites headless and exits with a status code: first as an exported desktop build, then on Android, which Godot 4.7 calls experimental for C#. In CI, `chickensoft-games/setup-godot` installs the engine.

### 4. A story crawler (M)

Random walks of real stories, checking only what must always hold: nothing throws or hangs, and an undo, a redo and a save and load at every step bring back the same page. Real stories have never tested those four together. It also ranks missing macros by the passages they break. A throwaway version, 80 walks of up to 150 steps per story, gave this on 2026-12-28, before the input controls existed:

| Story | Passages | Reached | Without errors | What breaks the rest |
|---|---|---|---|---|
| Service Suspended | 41 | 41 | 41 | |
| Early in the Morning | 34 | 34 | 34 | |
| harlowe-demo | 8 | 5 | 5 | |
| Files-005 | 97 | 25 | 18 | `(input:)`, `(text-rotate-y:)`, `(text-rotate-z:)`, a variable name that starts with a digit |
| Ethics in Science | 19 | 13 | 7 | `(event:)`, `(visited:)` |
| Lamplight | 11 | 5 | 3 | `(css:)`, `(input-box:)`, `(restart:)` |
| egg.exe | 75 | 72 | 3 | `(track:)` on 69 passages, `(input-box:)`, `(dropdown:)` |
| Sand-dancer | 75 | 6 | 6 | Nothing yet: random walks circle its first passages |

Random walks rarely finish a story, so each needs a hand-written walkthrough of its main path too. `tools/pins.json` has each story's source and licence, and `tools/README.md` the rules for egg.exe and Sand-dancer.

### 5. A nightly run (S)

Walks, specs, fuzzing, stack checks and the engine benches, with one page ranking the failures by how many stories they block. A case that differs between two identical runs goes into quarantine rather than failing the run.

A web host, such as Phaser over .NET WebAssembly, comes after both engines. Godot 4.7 can't export C# to the web, so until then Unity's web build is the way to a browser.

## The story survey

`TODO.md` ranks missing macros by a count of macro calls in 156 public Harlowe 3.3 stories on GitHub, taken by pattern on 2026-11-21. The most used that are still missing: `(prompt:)` in 16 stories, `(css:)` in 11 and `(track:)` in 10.

## Decisions needed

1. **Unity version.** Unity 6000.5, or 6.3 LTS, which is supported until December 2027? I'd use the version the game will ship on.
2. **Unity in CI.** It needs Unity licence secrets on GitHub. I'd keep the bench local until it's stable.
