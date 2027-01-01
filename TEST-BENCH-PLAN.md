# Test bench plan

What's left to test, game engines first. The bench compares Twinelike on desktop .NET with recordings of real Harlowe 3.3.9, and `tools/README.md` says how to use it.

## Where testing stands

| Measure | Result |
|---|---|
| Unit tests | 7,143 pass on .NET 8 and on .NET Framework 4.8 |
| Generated markup | 103,463 of 103,470 comparable snippets match 3.3.9 |
| Style layers | 6,165 of 6,753 match. 401 of the misses are the half-wide `(align:)`, and 185 are divergence #68 |
| Passage transitions on links | 1,187 of 1,200 match |
| Recorded walks | Service Suspended, harlowe-demo and Early in the Morning match on all 1,449 steps. Files-005 matches 22 of 28, parting where it asks for `(input:)` |
| Reference's own specs | 5,737 of the 7,001 checks that need no browser pass. Real 3.3.9 passes 6,732 |
| `twinelike.dll`, fully trimmed or compiled with Native AOT | The same output as a normal build on all 133,021 bench cases. Done by hand on 2026-12-28 |

The other suites' counts are in `tools/cases/expected.json`.

## What to build, in order

### 1. The bench in CI (S)

CI builds and runs the unit tests, so a push can lose matches without failing. `node tools/bench/verify.mjs` needs no browser or network. Move CI and the tests to .NET 10 in the same change, because .NET 8 left support on 2026-11-10. The library stays on `netstandard2.0`, so no engine is affected.

The ratchet counts matches per suite, so one gain can hide one loss. Recording each case's result would catch that, with a reason beside each deliberate mismatch.

### 2. A trimmed and Native AOT run (S)

Unity's IL2CPP and [Godot's iOS export](https://godotengine.org/article/platform-state-in-csharp-for-godot-4-2/), which uses Native AOT, strip unused code and compile ahead of time. .NET can do both on any desktop, so this is the cheapest warning that a change would break them. Add a flag to `verify.mjs` that publishes the probe each way and plays every suite. The probe has to stop reading its cases with reflection first, because that's what trimming breaks.

### 3. A Unity bench (M)

This is the proof the library needs before a Unity host is worth writing.

1. Move the case player out of `tools/Twinelike.Probe` into a small `netstandard2.0` library that takes and returns strings, so each engine only handles its own files.
2. Make a Unity project with the Release `twinelike.dll` in `Assets/Plugins`, copied by a script that checks its hash.
3. Build a Windows IL2CPP player with managed stripping at High. Run it with `-batchmode`, reading cases from `StreamingAssets` and writing results to a file. Edit-mode tests run on Mono, so they prove nothing about IL2CPP.
4. Compare its results with .NET's on the `clicks`, `nav`, `live`, `after`, `collapse`, `revisions` and `styles` suites, and on a Service Suspended walk.
5. Run the `--stack` shapes in the player and on a phone. The limits are measured on .NET against 512 KB, and IL2CPP's frames may be bigger.
6. Once there's a TextMeshPro adapter, set the text, find a link with `TMP_TextUtilities.FindIntersectingLink`, and click it.

### 4. A Godot export (S)

A Godot project that plays the same suites headless and exits with a status code: first as an exported desktop build, then on Android, which Godot 4.7 calls experimental for C#. In CI, `chickensoft-games/setup-godot` installs the engine.

### 5. A story crawler (M)

Random walks of real stories, checking only what must always hold: nothing throws or hangs, and an undo, a redo and a save and load at every step bring back the same page. Real stories have never tested those four together. It also ranks missing macros by the passages they break. A throwaway version, 80 walks of up to 150 steps per story, gave this on 2026-12-28:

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

### 6. A nightly run (S)

Walks, specs, fuzzing, stack checks and the engine benches, with one page ranking the failures by how many stories they block. A case that differs between two identical runs goes into quarantine rather than failing the run.

A web host, such as Phaser over .NET WebAssembly, comes after both engines. Godot 4.7 can't export C# to the web, so until then Unity's web build is the way to a browser.

## The story survey

`TODO.md` ranks missing macros by a count of macro calls in 156 public Harlowe 3.3 stories on GitHub, taken by pattern on 2026-11-21. The most used that are still missing: `(prompt:)` in 16 stories, `(css:)` in 11 and `(track:)` in 10.

## Decisions needed

1. **Unity version.** Unity 6000.5, or 6.3 LTS, which is supported until December 2027? I'd use the version the game will ship on.
2. **Unity in CI.** It needs Unity licence secrets on GitHub. I'd keep the bench local until it's stable.
