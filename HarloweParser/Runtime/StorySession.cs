using System;
using System.Collections.Generic;
using Harlowe.Runtime.Macros;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Top-level engine surface. Wraps a parsed <see cref="HarloweStory"/> story and
  /// drives it through the runtime layer: variable store, macro registry, body
  /// renderer, and visit tracking. Implements <see cref="IEvaluationContext"/>
  /// so the evaluator can resolve <c>time</c>, <c>visits</c>, and
  /// <c>passage</c> against live session state.
  ///
  /// <para>
  /// <b>Navigation model.</b> <see cref="Goto"/> transitions to a new passage
  /// (snapshots current state for undo, clears passage-scoped variables,
  /// increments visit count) and returns the rendered result.
  /// <see cref="Render"/> re-renders the current passage without changing
  /// navigation state — call it for the initial render and after
  /// <see cref="Undo"/>. Both methods automatically follow any
  /// <c>(goto:)</c> macros encountered during render; up to
  /// <see cref="MaxGotoDepth"/> consecutive redirects are followed before an
  /// error entry is emitted.
  /// </para>
  ///
  /// <para>
  /// <b>Undo/redo.</b> Multi-step: every <see cref="Goto"/> finalises the live
  /// turn into the past timeline (and clears the redo future); <see cref="Undo"/>
  /// moves the present back one turn (onto the future) and restores its passage,
  /// variable store, and visit counts, while <see cref="Redo"/> re-applies the
  /// most recently undone turn. After either returns <c>true</c>, call
  /// <see cref="Render"/> to redisplay. <see cref="Undo"/> returns <c>false</c>
  /// at the first turn; <see cref="Redo"/> returns <c>false</c> with nothing
  /// undone. The timeline is unbounded.
  /// </para>
  ///
  /// <para>
  /// <b>Display.</b> <c>(display:)</c> macros inline-render another passage
  /// using the current variable store and macro context. In body position
  /// (the common case) the passage renders directly into the active output
  /// so Link/Error/Style events propagate; in expression position
  /// (e.g. <c>(set: $x to (display: "P"))</c>) the rendered text is captured
  /// and returned as a String value. (display:) does not affect navigation
  /// state or visit counts.
  /// </para>
  /// </summary>
  public partial class StorySession : IEvaluationContext
  {
    private readonly HarloweStory _story;
    private readonly MacroRegistry _registry;
    private readonly Saving.ISaveStorage _storage;
    private readonly HarloweVariableStore _store;
    private string _currentPassage;
    // Timeline: completed turns (_past), the live turn (_present), and undone
    // turns available to redo (_future). Goto finalises _present into _past and
    // clears _future; Undo/Redo move the present between _past and _future.
    private readonly List<Moment> _past;
    private Moment _present;
    private readonly List<Moment> _future;
    // The session's clock, in milliseconds, which only the host moves, through
    // Tick. `time` and (live:) both read it, so a story's timing follows the
    // host's frames and a replay is exact.
    private double _clockMs;
    private double _passageStartMs;

    // One RNG for the whole session, threaded into every MacroContext so every
    // (random:)/(either:) draw forms a single continuous stream (a fresh instance
    // per render leg would restart the stream). Its (Seed, SeedIter) state is the
    // serialisable RNG position the save model records; undo/redo restore it to
    // the restored turn's start (see RestoreRng) so a re-render reproduces that
    // turn's draws.
    private readonly IRng _rng;

    // RNG position at the start of the live turn — lets FinalizePresent tell
    // whether the present turn drew or reseeded (and so whether to record its
    // SeedIter and Seed).
    private int _turnStartIter;
    private string _turnStartSeed;

    // The seed the first turn starts from, which RestoreRng falls back to when
    // no earlier turn records one. The first Moment's Seed is the seed at the
    // end of that turn, which a (seed:) in it replaces.
    private string _initialSeed;

    // Whether the host chose the seed, which a (restart:) then starts from again.
    private readonly bool _isSeeded;
    private readonly string _firstSeed;

    // The turns (forget-undos:) erased from the start of the timeline, flattened;
    // null until it erases one. Everything derived from the timeline starts here.
    private ForgottenTurns _forgotten;

    // True when the live store/RNG sit at the present turn's START (set by undo/redo
    // restore, cleared once a render rebuilds the turn's end-state). Lets Goto tell
    // whether an undo/redo happened with no intervening render and must therefore
    // rebuild the previous turn's end-state before starting a new turn.
    private bool _liveAtTurnStart;

    // True from a load until the loaded present turn renders. A save usually holds
    // that turn as its passage alone, and a render replays it, so a navigation that
    // comes first plays it to rebuild its end-state (PlayLoadedPresent).
    private bool _loadedPresentUnplayed;

    // When restoring into a multi-passage redirect turn, the entry passage the next
    // render replays from (Moment.Visits[0]); null otherwise. Kept separate from
    // _currentPassage so CurrentPassage still reports the turn's resting passage
    // between Undo() and the replay Render().
    private string _replayFrom;

    // Entry state of the current top-level render, captured at depth 0 so a
    // (goto:) chain that hits MaxGotoDepth can be rolled back. Each hop commits
    // RecordRedirect + EnterPassage before recursing, so by the time the ceiling
    // check fires every hop is already in the present turn's Visits trail and
    // _currentPassage is stranded mid-loop — state that visits/(history:) derive
    // from and SaveGame persists. The abort restores both to the turn's entry.
    private string _renderEntryPassage;
    private List<string> _renderEntryVisits;

    // True while rendering a just-loaded passage. Armed by InstallTimeline; cleared on
    // any navigation to a NEW turn — a host Goto, or the undo/redo/load restore path
    // (RestoreToPresent), which InstallTimeline re-arms right after. An in-passage
    // (goto:) is an intra-turn redirect and deliberately keeps it armed. Seeded into
    // each render's MacroContext so (load-game:) errors on a re-load from inside the
    // loaded passage — the infinite-loop guard.
    private bool _loadedGame;

    // False until the first render. Startup passages belong to the first turn,
    // but a host that navigates before ever rendering still needs them to run.
    private bool _startupHasRun;

    // The live render-tree state for the most recent main render. Kept alive
    // across renders so DispatchEvent can mutate it, re-flush, and return an
    // updated RenderResult without re-rendering the whole passage. Both reset
    // at the start of each main render.
    private Rendering.RenderRoot _liveRoot;
    private MacroContext _liveContext;

    // Session-wide region-id counter. Each render's MacroContext starts from it
    // and hands its advanced value back, so a region id is never reused within
    // the session: a late event the host delivers for an earlier render's
    // region (a mouseout fired as the old passage is torn down, a queued click
    // after an undo) finds no handler instead of firing whatever now holds
    // the same id.
    private int _nextRegionIndex;

    // Session-wide source of hook transition ids, set on each page's tree, so
    // a new rendering's id is never one an earlier page or turn had.
    private readonly Rendering.TransitionIdSource _transitionIds = new Rendering.TransitionIdSource();

    private const int MaxGotoDepth = 20;

    // Default ceiling on (display:) recursion. A passage displaying itself
    // (or a cycle through several passages) would otherwise blow the .NET
    // stack before any author-visible error appeared. Mirrors MaxGotoDepth so
    // the two navigation-shaped macros have a consistent default ceiling, but
    // authors building modular UIs out of nested displays can raise the
    // ceiling via the public setter at construction time.
    private const int DefaultMaxDisplayDepth = MacroContext.DefaultMaxRenderDepth;

    // Absolute ceiling, regardless of consumer configuration: the shared limit
    // on open hooks and nested renders. Exceeding the real stack throws
    // StackOverflowException, which is uncatchable and crashes the host
    // process, violating the no-throws runtime contract.
    private const int AbsoluteMaxDisplayDepth = MacroContext.MaxRenderNesting;

    // Asked for by (open-url:) and (goto-url:), and not yet given to the host.
    private readonly List<UrlRequest> _urls = new List<UrlRequest>();

    // Whether the player has used a (link-fullscreen:) since the last result.
    private bool _togglesFullscreen;

    private HostSettings _settings = new HostSettings(false, DefaultMaxDisplayDepth, string.Empty, FullscreenState.Unavailable);

    // Those story code runs under. They change as a render, click or tick
    // starts, so a turn played again after a dialog has the ones it had.
    private HostSettings _settingsInForce;

    /// <summary>
    /// Maximum nesting depth of (display:) calls and printed markup, which share
    /// one limit because either can recurse through the other. A change applies
    /// from the next render, click or tick. Values are clamped to
    /// <c>[1, 128]</c>: under 1 would refuse a single (display:) call (the
    /// documented baseline); above 128 risks a StackOverflowException, which
    /// terminates the host process and bypasses the in-prose error contract.
    /// </summary>
    public int MaxDisplayDepth
    {
      get => _settings.MaxDisplayDepth;
      set
      {
        if (value < 1) value = 1;
        else if (value > AbsoluteMaxDisplayDepth) value = AbsoluteMaxDisplayDepth;
        _settings = new HostSettings(_settings.DebugMode, value, _settings.PageUrl, _settings.Fullscreen);
      }
    }

    /// <summary>
    /// Which optional output features appear directly in
    /// <see cref="RenderResult.Entries"/>, for hosts that walk that list. The
    /// default, <see cref="OutputFeatures.None"/>, holds only core channels: a
    /// structured link label arrives as a flat link followed by any errors from
    /// inside it. Hosts replaying through an adapter only need this for
    /// <see cref="OutputFeatures.Dialogs"/>, since
    /// <see cref="RenderResult.ReplayTo"/> follows the adapter's type for the
    /// rest. Applies to results built after it is set. Saves don't depend on it.
    /// </summary>
    public OutputFeatures OutputFeatures { get; set; }

    /// <summary>
    /// The game's own macros, or null for none. Set it before the first render
    /// and before loading a save: a passage that calls a macro the session
    /// doesn't have shows an error, as for any unknown macro, and a save that
    /// holds one doesn't load.
    /// </summary>
    public HostMacros HostMacros
    {
      get => _registry.Host;
      set => _registry.Host = value;
    }

    /// <summary>What the passages declare about themselves. Null until the first render, which reads it, as a later one does when a passage has changed.</summary>
    private PassageMetadata _metadata;

    /// <summary>The storylet whose condition is running, whose visits <see cref="Visits"/> counts. Null otherwise.</summary>
    private string _visitsOf;

    /// <summary>True while story code may be running, and with it the game's own macros.</summary>
    private bool _running;

    /// <summary>Whether the turn being rendered had played before, which an exception from one of the game's macros puts back.</summary>
    private bool _playedBefore;

    /// <summary>The past as it was before this turn's first <c>(forget-undos:)</c>, which an exception puts back too. Null when the turn has run none.</summary>
    private List<Moment> _pastBeforeForget;

    /// <summary>With <see cref="_pastBeforeForget"/>: what earlier turns had already erased.</summary>
    private ForgottenTurns _forgottenBefore;

    /// <summary>Refuses to move the story from inside one of the game's macros, which would pull the page from under the render that called it.</summary>
    private void RefuseWhileRunning(string method)
    {
      if (_running)
        throw new InvalidOperationException($"{method} can't be called while a macro runs. Call it once the session method that's running the macro returns.");
    }

    /// <summary>Name of the passage currently loaded into the session.</summary>
    public string CurrentPassage => _currentPassage;

    /// <summary>
    /// Builds a session from a parsed story. The session starts at the passage
    /// whose pid matches <see cref="HarloweStory.StartNode"/>; call
    /// <see cref="Render"/> to obtain its content.
    /// </summary>
    public StorySession(HarloweStory story) : this(story, new MulberryRng(), false, new Saving.InMemorySaveStorage()) { }

    /// <summary>
    /// Builds a session with a fixed RNG seed, so <c>(random:)</c>/<c>(either:)</c>
    /// produce a reproducible sequence across the whole session — useful for
    /// tests and replays.
    /// </summary>
    public StorySession(HarloweStory story, int seed) : this(story, new MulberryRng(seed), true, new Saving.InMemorySaveStorage()) { }

    /// <summary>
    /// Builds a session with a host-supplied save backend. Pass <c>null</c> to
    /// disable saving (<c>(save-game:)</c> then returns false); the storage-free
    /// constructors use a session-lifetime <see cref="Saving.InMemorySaveStorage"/>.
    /// </summary>
    public StorySession(HarloweStory story, Saving.ISaveStorage storage) : this(story, new MulberryRng(), false, storage) { }

    /// <summary>Seeded session with a host-supplied save backend (pass null to disable saving).</summary>
    public StorySession(HarloweStory story, int seed, Saving.ISaveStorage storage) : this(story, new MulberryRng(seed), true, storage) { }

    private StorySession(HarloweStory story, IRng rng, bool isSeeded, Saving.ISaveStorage storage)
    {
      if (story == null) throw new ArgumentNullException(nameof(story));
      _story = story;
      _storage = storage;
      _registry = new MacroRegistry();
      StandardMacros.RegisterAll(_registry);
      _store = new HarloweVariableStore();
      _past = new List<Moment>();
      _future = new List<Moment>();
      _rng = rng;
      _isSeeded = isSeeded;

      var startPassage = story.GetStartPassage();
      var startName = startPassage != null ? startPassage.Name : string.Empty;
      // The first Moment carries the session's initial seed — the baseline the
      // save model and undo/redo reconstruct the RNG from.
      _initialSeed = _firstSeed = _rng.Seed;
      _present = new Moment { PassageName = startName, Seed = _rng.Seed };
      _turnStartIter = _rng.SeedIter;
      _turnStartSeed = _rng.Seed;
      EnterPassage(startName);
    }

    // IEvaluationContext ---------------------------------------------------

    /// <summary>Milliseconds of <see cref="Tick(double)"/> time since the current passage was entered. 0 while it first renders, as in reference.</summary>
    public HarloweValue Time => HarloweValue.OfNumber(_clockMs - _passageStartMs);

    /// <summary>
    /// How many times the current passage has been entered this session, including
    /// the current visit. Derived by counting the passage across every turn's
    /// entered sequence (the resting passage, or the full redirect trail) — the
    /// present plus all past turns, those <c>(forget-undos:)</c> erased included,
    /// but not those whose visits <c>(forget-visits:)</c> forgot, plus the
    /// visits <c>(mock-visits:)</c> made up. In a <c>(storylet:)</c>'s condition
    /// they're those of the storylet's own passage.
    /// </summary>
    public HarloweValue Visits
    {
      get
      {
        string passage = _visitsOf ?? _currentPassage;
        if (string.IsNullOrEmpty(passage)) return HarloweValue.OfNumber(0);
        var all = EnteredSinceForgetting();
        int count = 0;
        for (int i = 0; i < all.Count; i++) if (all[i] == passage) count++;
        var mock = CurrentMockVisits();
        if (mock != null)
          for (int i = 0; i < mock.Count; i++) if (mock[i] == passage) count++;
        return HarloweValue.OfNumber(count);
      }
    }

    /// <summary>
    /// Total number of turns this session, counting the current one. <c>_past</c>
    /// holds one Moment per completed turn (and excludes the redo <c>_future</c>),
    /// so the count plus the current-turn-is-live bit gives the total — it drops
    /// after an <see cref="Undo"/>. Turns <c>(forget-undos:)</c> erased still count,
    /// and so do the turns <c>(mock-turns:)</c> made up.
    /// </summary>
    public HarloweValue Turns =>
      HarloweValue.OfNumber(ForgottenCount + _past.Count + (string.IsNullOrEmpty(_currentPassage) ? 0 : 1) + CurrentMockTurns());

    /// <summary>
    /// Passage names in visit order, oldest first, excluding the current passage.
    /// Backs the <c>(history:)</c> macro. Derived by flattening every turn's entered
    /// sequence — each turn contributes its resting passage, or its full
    /// auto-<c>(goto:)</c> redirect trail — across the turns <c>(forget-undos:)</c>
    /// erased, <c>_past</c> and the present, then dropping the final entry (the
    /// current passage). The turns whose visits <c>(forget-visits:)</c> forgot
    /// are left out, and the passages <c>(mock-visits:)</c> named come first, as
    /// reference's <c>reconstructHistory</c> puts them.
    /// </summary>
    public HarloweValue History
    {
      get
      {
        var all = EnteredSinceForgetting();
        if (all.Count > 0) all.RemoveAt(all.Count - 1);   // exclude the current passage
        var mock = CurrentMockVisits();
        var list = new List<HarloweValue>(all.Count + (mock?.Count ?? 0));
        if (mock != null)
          for (int i = 0; i < mock.Count; i++) list.Add(HarloweValue.OfString(mock[i]));
        for (int i = 0; i < all.Count; i++) list.Add(HarloweValue.OfString(all[i]));
        return HarloweValue.OfArray(list);
      }
    }

    /// <summary>Datamap describing the current passage. Contains <c>name</c> (String) and <c>tags</c> (Array of String).</summary>
    public HarloweValue Passage
    {
      get
      {
        var map = new Dictionary<DataName, HarloweValue>();
        map["name"] = HarloweValue.OfString(_currentPassage ?? string.Empty);
        map["tags"] = HarloweValue.OfArray(BuildTags());
        return HarloweValue.OfDatamap(map);
      }
    }

    /// <summary>
    /// Runs the passages' metadata macros, as 3.3.9 does before a story starts:
    /// with every variable unset, even when a save is loaded first. Their random
    /// numbers are their own, so they don't change the ones the story draws.
    /// </summary>
    private PassageMetadata LoadMetadata()
    {
      var metadata = new PassageMetadata();
      var ctx = new MacroContext
      {
        Store = new HarloweVariableStore(),
        EvaluationContext = new PassageMetadata.BeforeStart(),
        Invoker = _registry,
        Rng = new MulberryRng(_firstSeed),
        Profile = _story.Profile,
        PassageExists = name => _story.GetPassage(name) != null,
        FindPassage = name => _story.GetPassage(name),
        AllPassages = () => _story.Passages,
        DebugMode = () => _settingsInForce.DebugMode,
        PageUrl = () => _settingsInForce.PageUrl,
        Now = _now,
        SavedGames = SavedGames,
      };
      var prior = _registry.Context;
      _registry.Context = ctx;
      try { metadata.Load(_story.Passages, _registry, ctx); }
      finally { _registry.Context = prior; }
      return metadata;
    }

    private List<HarloweValue> BuildTags()
    {
      var list = new List<HarloweValue>();
      if (string.IsNullOrEmpty(_currentPassage)) return list;
      var passage = _story.GetPassage(_currentPassage);
      if (passage == null || passage.Tags == null) return list;
      for (int i = 0; i < passage.Tags.Count; i++) list.Add(HarloweValue.OfString(passage.Tags[i]));
      return list;
    }

    // Public API -----------------------------------------------------------

    /// <summary>
    /// Renders the current passage and returns the result. Does not change
    /// navigation state or visit counts. Automatically follows any
    /// <c>(goto:)</c> macros (updating <see cref="CurrentPassage"/> as a side
    /// effect if a redirect fires). Call this for the initial render and after
    /// <see cref="Undo"/>. While a dialog is open, it takes the turn back to its
    /// start, so the story asks again.
    /// </summary>
    public RenderResult Render()
    {
      RefuseWhileRunning(nameof(Render));
      if (OpenDialog != null) RewindTurn();
      return RenderInternal(0);
    }

    /// <summary>
    /// Navigates to <paramref name="passageName"/>, records the leaving turn's
    /// variable delta as an undo entry, increments the target's visit count,
    /// clears passage-scoped variables, and returns the rendered result. Any
    /// <c>(goto:)</c> macros in the target passage are followed automatically.
    ///
    /// <para>An unknown passage is <em>refused</em>: the current view comes back
    /// with an error entry appended and not one byte of session state is touched
    /// — no turn is finalised, no Moment is pushed, <see cref="CurrentPassage"/>
    /// doesn't move. This is load-bearing, not defensive. The timeline is what
    /// <see cref="SaveGame"/> serialises and what <c>LoadGame</c> validates
    /// passage-by-passage, so letting a nonexistent name into it means the save
    /// written afterwards can never be loaded again. (The renderer no longer
    /// hands the host a link to a missing passage, but the host can pass any
    /// string here, and a passage can be removed through the editing API between
    /// render and click.)</para>
    /// </summary>
    public RenderResult Goto(string passageName)
    {
      RefuseWhileRunning(nameof(Goto));
      return GoTo(passageName, null);
    }

    /// <summary><see cref="Goto"/> with the transitions of the command that asked for it, or null when the host did.</summary>
    private RenderResult GoTo(string passageName, PassageMove move)
    {
      if (_story.GetPassage(passageName) == null)
      {
        // Mirrors DispatchEvent's failed-undo branch: a navigation that didn't
        // happen returns the unchanged live view rather than blanking it.
        var refused = BuildResultFromLiveTree(true);
        refused.Entries.Add(new BufferedRenderOutput.Entry
        {
          Kind = BufferedRenderOutput.Kind.Error,
          Content = MacroContext.MissingPassageMessage("go to", passageName)
        });
        return refused;
      }

      PlayLoadedPresent();
      // A host-driven navigation to a new turn ends the just-loaded state, re-permitting
      // (load-game:) (reference clears section.loadedGame on the next showPassage).
      _loadedGame = false;
      // A session whose start node never resolved has no current turn to
      // finalise — the present Moment is nameless. Pushing it would bake a
      // passage-less turn into the timeline (and from there into a save that
      // can never be loaded); the first real navigation replaces it instead.
      if (!string.IsNullOrEmpty(_currentPassage))
      {
        // A restored turn that has been re-rendered since is live again: the
        // player may have chosen differently this time (a click, a (link:)), so
        // its recorded delta and RNG position no longer describe what happened.
        // Recapture both from the dirty set and RNG, which the restore reset to
        // the turn's start. Without a re-render the record still stands.
        if (!_liveAtTurnStart)
        {
          _present.StoreDelta = null;
          _present.TypeDelta = null;
          _present.SeedIter = null;
          _present.Seed = null;
        }
        FinalizePresent();
        _past.Add(_present);
      }
      _future.Clear();
      _present = new Moment { PassageName = passageName };
      // A fresh forward turn never replays from a restored entry. Clear any pending
      // replay marker (set by an undo/redo into a redirect turn) so it can't hijack
      // this turn's render when no render intervened between the undo/redo and here.
      _replayFrom = null;
      // A new turn starts where the previous one *ended*. Normally the live store
      // and RNG already sit there (the previous turn just rendered), so we only note
      // the RNG position. But after an undo/redo with no intervening render the live
      // state still sits at the restored turn's *start* — rebuild it to the previous
      // turn's end first, or the new turn starts from stale state and disagrees with
      // what a later undo reconstructs. FlattenStore() == flatten(_past), the
      // start-of-present-turn state, which for the new (empty) present is exactly the
      // previous turn's end.
      if (_liveAtTurnStart)
      {
        _store.ResetStoryVars(FlattenStore(), FlattenTypes());
        RestoreRng();
      }
      else
      {
        _turnStartIter = _rng.SeedIter;
        _turnStartSeed = _rng.Seed;
      }
      EnterPassage(passageName);
      return RenderInternal(0, move: move);
    }

    /// <summary>
    /// Moves the present back one turn: finalises the live turn onto the redo
    /// future, pops the most recent past Moment as the new present, and restores
    /// its passage name, story-variable state (reconstructed from the per-turn
    /// deltas), and visit counts. Returns <c>true</c> if a past turn was available;
    /// <c>false</c> at the first turn. After <c>true</c>, call <see cref="Render"/>
    /// to display the restored passage. May be called repeatedly to walk back
    /// through every <see cref="Goto"/>; <see cref="Redo"/> walks forward again.
    ///
    /// <para>
    /// The live render tree, click-handler registry, and enchantment list are
    /// torn down — they belonged to the turn we left, not the one we're returning
    /// to. A <see cref="DispatchEvent"/> call made between <see cref="Undo"/> and
    /// the next <see cref="Render"/> is a no-op rather than firing handlers against
    /// a stale tree. The next <see cref="Render"/> rebuilds both the tree and the
    /// handler/enchantment state from passage source, so anything the restored
    /// passage's <c>(click:)</c>/<c>(enchant:)</c> macros register gets
    /// re-registered fresh.
    /// </para>
    /// </summary>
    public bool Undo()
    {
      RefuseWhileRunning(nameof(Undo));
      return UndoTurn();
    }

    private bool UndoTurn() => Move(_past, _future);

    /// <summary>Alias for <see cref="Undo"/> (reference Harlowe's <c>rewind</c>).</summary>
    public bool Rewind() => Undo();

    /// <summary>
    /// Re-applies the most recently undone turn: finalises the present back into
    /// <c>_past</c>, pops the last <c>_future</c> Moment as the new present, and
    /// restores its passage and variable state. Returns <c>false</c> when there is
    /// nothing to redo — a <see cref="Goto"/> clears the redo future, so redo is
    /// available only immediately after one or more <see cref="Undo"/>s. After
    /// <c>true</c>, call <see cref="Render"/> to redisplay; the live tree is rebuilt
    /// on that render exactly as for undo.
    /// </summary>
    public bool Redo()
    {
      RefuseWhileRunning(nameof(Redo));
      return Move(_future, _past);
    }

    /// <summary>Alias for <see cref="Redo"/> (reference Harlowe's <c>fastForward</c>).</summary>
    public bool FastForward() => Redo();

    /// <summary>
    /// Whether <see cref="Undo"/> would go back a turn: true exactly when it
    /// would return true. Reading it changes nothing, so a host can enable or
    /// disable a back button with it.
    /// </summary>
    public bool CanUndo => _past.Count > 0;

    /// <summary>
    /// Whether <see cref="Redo"/> would go forward a turn: true exactly when it
    /// would return true, which is only after an <see cref="Undo"/> with no
    /// <see cref="Goto"/> since. Reading it changes nothing.
    /// </summary>
    public bool CanRedo => _future.Count > 0;

    /// <summary>
    /// Whether the story runs in debug mode, reference Harlowe's
    /// <c>options.debug</c>, which Twine sets when it tests a story. Debug mode
    /// lets <c>(mock-visits:)</c> and <c>(mock-turns:)</c> run; outside it they
    /// are in-prose errors. False unless the host sets it. A change applies from
    /// the next render, click or tick. Twine's test builds mark it with an <c>options="debug"</c>
    /// attribute on <c>tw-storydata</c>, which the Twine 2 HTML spec doesn't
    /// define and the loaders don't read, so a host that wants it sets it here.
    /// What a mock call already did stays when debug mode is turned off, and a
    /// save keeps it either way, as in reference.
    /// </summary>
    public bool DebugMode
    {
      get => _settings.DebugMode;
      set => _settings = new HostSettings(value, _settings.MaxDisplayDepth, _settings.PageUrl, _settings.Fullscreen);
    }

    /// <summary>
    /// What <c>(page-url:)</c> gives the story: in a browser, the address of its
    /// page, which stories mostly look through for a <c>#name</c> or a
    /// <c>?name=value</c>. Empty unless the host sets it. A change applies from
    /// the next render, click or tick.
    /// </summary>
    public string PageUrl
    {
      get => _settings.PageUrl;
      set => _settings = new HostSettings(_settings.DebugMode, _settings.MaxDisplayDepth, value ?? throw new ArgumentNullException(nameof(value)), _settings.Fullscreen);
    }

    /// <summary>How the game's window is, as <see cref="SetFullscreen"/> was last told.</summary>
    public FullscreenState Fullscreen => _settings.Fullscreen;

    /// <summary>
    /// Tells the story how the game's window is, for its
    /// <c>(link-fullscreen:)</c>s and <c>(checkbox-fullscreen:)</c>s. Call it
    /// before the first page, and whenever the window changes, whoever changed
    /// it. Until then the story can't ask for a change
    /// (<see cref="FullscreenState.Unavailable"/>). Returns the page when that
    /// changed something on it, or null. While a dialog is open, the page
    /// changes once it's answered.
    /// </summary>
    public RenderResult SetFullscreen(FullscreenState state)
      => Guarded(nameof(SetFullscreen), () =>
      {
        if (state == _settings.Fullscreen) return null;
        _settings = new HostSettings(_settings.DebugMode, _settings.MaxDisplayDepth, _settings.PageUrl, state);
        if (OpenDialog != null || _liveRoot == null || _liveContext == null) return null;
        return Play(new PageEvent { Play = () =>
        {
          _liveContext.PageChanged = false;
          ResetBudgets();
          _liveContext.FullscreenChanged();
          return _liveContext.PageChanged ? FinishEvent() : null;
        } });
      });

    private Func<DateTime> _now = () => DateTime.Now;

    /// <summary>
    /// The clock that <c>(current-date:)</c>, <c>(current-time:)</c>,
    /// <c>(weekday:)</c> and <c>(monthday:)</c> read: the system's local time
    /// unless the host sets another, such as the time in the game's world. It's
    /// asked each time one of them runs, and timed hooks don't use it.
    /// </summary>
    public Func<DateTime> Now
    {
      get => _now;
      set => _now = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// <c>(forget-undos:)</c>: erases turns from the start of the timeline, so
    /// they can't be undone to, as reference's <c>State.forgetUndos</c> does. A
    /// positive <paramref name="count"/> erases that many, and a negative one
    /// all but that many less one, counting the present: -1 erases every past
    /// turn. The present is never erased. What the erased turns did stays, in
    /// <see cref="_forgotten"/>. Does nothing in a turn that was undone to,
    /// with a redo ahead, as in reference. Returns true when it erased the
    /// last past turn, so nothing can be undone now.
    /// </summary>
    private bool ForgetUndos(double count)
    {
      if (_future.Count > 0) return false;
      double index = count < 0 ? _past.Count + 1 + count : count;
      int erase = index >= _past.Count ? _past.Count : index <= 0 ? 0 : (int)index;
      if (erase == 0) return false;

      if (_pastBeforeForget == null)
      {
        _pastBeforeForget = new List<Moment>(_past);
        _forgottenBefore = _forgotten;
      }
      var forgotten = _forgotten == null ? new ForgottenTurns() : _forgotten.Copy();
      for (int i = 0; i < erase; i++)
      {
        var moment = _past[i];
        if (moment.StoreDelta != null)
          foreach (var kv in moment.StoreDelta)
          {
            if (kv.Value == null) forgotten.Store.Remove(kv.Key);
            else forgotten.Store[kv.Key] = kv.Value;
          }
        if (moment.TypeDelta != null)
          foreach (var kv in moment.TypeDelta) forgotten.Types[kv.Key] = kv.Value;
        if (moment.Seed != null) forgotten.Seed = moment.Seed;
        if (moment.SeedIter.HasValue) forgotten.SeedIter = moment.SeedIter;
        if (moment.ForgetVisits > forgotten.ForgetVisits) forgotten.ForgetVisits = moment.ForgetVisits.Value;
        if (moment.MockVisits != null) forgotten.MockVisits = moment.MockVisits;
        if (moment.MockTurns.HasValue) forgotten.MockTurns = moment.MockTurns;
        var entered = new List<string>();
        AppendEntered(entered, moment);
        forgotten.Visits.Add(entered);
        forgotten.Count++;
      }
      _past.RemoveRange(0, erase);
      // Visits the erased turns had forgotten can't come back now.
      int gone = forgotten.ForgetVisits - (forgotten.Count - forgotten.Visits.Count);
      if (gone > 0) forgotten.Visits.RemoveRange(0, Math.Min(gone, forgotten.Visits.Count));
      _forgotten = forgotten;
      return _past.Count == 0;
    }

    /// <summary>
    /// <c>(forget-visits:)</c>: forgets the visits of the turns before the one
    /// <paramref name="count"/> names, as reference's <c>State.forgetVisits</c>
    /// does. A positive count names that many turns from the start of the game,
    /// and a negative one counts back from the end of the timeline that can still
    /// be undone and redone: -1 forgets every turn before the present. It can't
    /// forget the present turn's own visits or later ones, and never brings
    /// forgotten visits back. Recorded on the present turn, so undoing that turn
    /// undoes it.
    /// </summary>
    /// <remarks>
    /// 3.3.9 compares against the current turn only once a <c>(forget-undos:)</c>
    /// has run, because its <c>Current.turns</c> is undefined until then, so it
    /// can forget the present turn's visits once that turn is over. 4.0 initialises
    /// it, and this follows 4.0 under every profile.
    /// </remarks>
    private void ForgetVisits(double count)
    {
      double index = count < 0 ? _past.Count + 1 + _future.Count + count : count;
      int pastTurns = ForgottenCount + _past.Count;
      int forget = index >= pastTurns ? pastTurns : index <= 0 ? 0 : (int)index;
      int effective = Math.Max(ForgetVisitsCount(), forget);
      if (effective > 0) _present.ForgetVisits = effective;
    }

    // ----- Host-facing state: turn data and variable reads -----
    //
    // Additive host extensions, invisible to story code: none of Harlowe's macros
    // or expressions reads turn data, and nothing here writes story state, so
    // Harlowe semantics are untouched whether or not a host uses them.

    /// <summary>
    /// Opaque host data attached to the present turn, or null if none. The runtime
    /// never reads it and story code can't see it; it exists so a host can keep its
    /// own per-turn record (whatever it showed or derived that turn) in step with the
    /// timeline. Set it any time after the turn starts; setting null clears it.
    ///
    /// <para>It travels with its turn. After <see cref="Undo"/>/<see cref="Redo"/> this
    /// reports the restored turn's data. <see cref="Goto"/> starts the new turn with
    /// none, and when it discards the redo future the abandoned turns' data goes with
    /// them. <see cref="SaveGame"/>/<see cref="LoadGame"/> round-trip it, the present
    /// turn's included. A save carrying any turn data is stamped
    /// <see cref="Saving.SaveBlobVersion.TurnData"/>; a session that never sets it
    /// writes the same blobs as builds without the feature.</para>
    /// </summary>
    public string TurnData
    {
      get => _present.TurnData;
      set => _present.TurnData = value;
    }

    /// <summary>
    /// The timeline as a list of turns, oldest first, ending with the present turn —
    /// the completed turns plus the live one, excluding the redo future (the same span
    /// <see cref="SaveGame"/> writes). Each <see cref="TurnRecord"/> carries the turn's
    /// resting passage and its <see cref="TurnData"/>. A fresh snapshot per call;
    /// modifying it doesn't touch the session.
    /// </summary>
    public List<TurnRecord> GetTimeline()
    {
      var turns = new List<TurnRecord>(_past.Count + 1);
      for (int i = 0; i < _past.Count; i++)
        turns.Add(new TurnRecord { PassageName = _past[i].PassageName, TurnData = _past[i].TurnData });
      // The live turn's Moment.PassageName is only finalised when the turn ends, so
      // report the resting passage the session is actually on.
      turns.Add(new TurnRecord { PassageName = _currentPassage ?? string.Empty, TurnData = _present.TurnData });
      return turns;
    }

    /// <summary>
    /// Reads a story (<c>$</c>) variable without changing anything.
    /// <paramref name="name"/> may be given with or without its leading <c>$</c>.
    /// Returns <c>false</c> (and a null <paramref name="value"/>) when no story
    /// variable by that name is set. Temp (<c>_</c>) variables are hook-scoped render
    /// state and aren't readable here.
    ///
    /// <para>The value is a deep copy: mutating its arrays or datamaps can't alter the
    /// story's state. Reads have no side effects — they don't touch <c>it</c>, the
    /// turn's variable delta, or the RNG — so state changes stay with the story's own
    /// macros and the game's commands (<see cref="MacroCall.SetVariable"/>), where undo
    /// and saving can see them.</para>
    ///
    /// <para>Reads the live store. After <see cref="Render"/>, <see cref="Goto"/>, or
    /// <see cref="DispatchEvent"/> that's the state the player is looking at. Between an
    /// <see cref="Undo"/>/<see cref="Redo"/>/<see cref="LoadGame"/> and the next
    /// <see cref="Render"/> it's the restored turn's <em>start</em>, before that
    /// turn's own <c>(set:)</c>s replay.</para>
    /// </summary>
    public bool TryGetVariable(string name, out HarloweValue value)
    {
      value = null;
      if (string.IsNullOrEmpty(name)) return false;
      if (name[0] == '$') name = name.Substring(1);
      var stored = _store.Get(name, false);
      if (stored == null) return false;
      value = HarloweVariableStore.DeepCopyValue(stored);
      return true;
    }

    /// <summary>
    /// The names of every story (<c>$</c>) variable currently set, without the
    /// <c>$</c>, in ordinal order — pair with <see cref="TryGetVariable"/> to read them
    /// all. A fresh list per call. Reflects the live store at the same point in the
    /// turn as <see cref="TryGetVariable"/>.
    /// </summary>
    public List<string> GetVariableNames() => _store.StoryVariableNames();

    // ----- Save / load -----

    /// <summary>
    /// Why the most recent <see cref="SaveGame"/> or <see cref="SaveGameToString"/>
    /// failed, or null if it succeeded — so a host (or <c>(save-game:)</c>) can report
    /// a no-backend / unsaveable-value / write-rejected reason rather than a bare
    /// false. A rejected write carries the backend's reason when it's an
    /// <see cref="Saving.IReportingSaveStorage"/>.
    /// </summary>
    public string LastSaveError { get; private set; }

    /// <summary>
    /// Why the most recent <see cref="LoadGame"/>, <see cref="LoadGameFromString"/> or
    /// <c>(load-game:)</c> failed (empty slot, unreadable or corrupt save, vanished
    /// passage, …), or null on success. A slot an
    /// <see cref="Saving.IReportingSaveStorage"/> couldn't read reads "the save in slot
    /// '…' can't be read: " and the backend's reason; one with no reason reads "there
    /// is no saved game in slot '…'".
    /// </summary>
    public string LastLoadError { get; private set; }

    /// <summary>
    /// Serialise the current timeline (completed turns + the live turn, excluding the
    /// redo future) to the configured <see cref="Saving.ISaveStorage"/> under
    /// <paramref name="slot"/>, with an optional display <paramref name="filename"/>,
    /// empty when null, as in Harlowe. The slot is IFID-namespaced internally
    /// (<see cref="Saving.SaveKeys"/>). Returns false — setting
    /// <see cref="LastSaveError"/> — if saving is disabled (null backend), the state
    /// holds an unsaveable value (a changer holding infinity, or an unstamped one), a
    /// timeline passage no longer exists in the story (the resulting blob could never
    /// pass <c>LoadGame</c>'s validation), or the backend refuses the write.
    ///
    /// <para><b>Fidelity boundary.</b> The live present turn is saved by passage +
    /// timeline; its variable state is rebuilt by <em>re-rendering</em> that passage
    /// on load (start-of-turn store + replay — the same model as undo). Top-level
    /// <c>(set:)</c>s reproduce exactly, but a variable changed by a click, a hover
    /// or a control on the current passage (with no navigation) is
    /// <em>not</em> recaptured — re-render rebuilds the interaction but doesn't
    /// re-fire it. So a save taken after such an in-place choice loses that change.
    /// This is the delta+replay timeline model's trade-off (reference's full-variable
    /// snapshot would capture it); navigating before saving finalises the turn into
    /// the timeline and persists its effect. The in-passage <c>(save-game:)</c> macro
    /// is largely unaffected, since clicks fire after the render.</para>
    /// </summary>
    public bool SaveGame(string slot, string filename = null)
    {
      LastSaveError = null;
      if (_storage == null) { LastSaveError = "saving is disabled (no storage backend)"; return false; }

      string blob = SerialiseForSave();
      if (blob == null) return false;

      string key = Saving.SaveKeys.ToStorageKey(_story?.Ifid, slot);
      if (!_storage.TryWrite(key, blob, filename ?? string.Empty))
      {
        string reason = BackendError();
        LastSaveError = reason == null
          ? "the storage backend rejected the save"
          : "the storage backend rejected the save: " + reason;
        return false;
      }
      return true;
    }

    /// <summary>
    /// The save <see cref="SaveGame"/> would write, as a string, for a host that keeps
    /// saves itself: a cloud save, an encrypted file, its own save format. Needs no
    /// storage backend, so it works with saving disabled. Returns null — setting
    /// <see cref="LastSaveError"/> — for the reasons <see cref="SaveGame"/> gives
    /// other than the backend's.
    ///
    /// <para>The string doesn't say which story it belongs to, so a host keeps the
    /// story's IFID beside it and checks it before
    /// <see cref="LoadGameFromString"/>: another story's save may load into this one
    /// if its passage names happen to match.</para>
    /// </summary>
    public string SaveGameToString()
    {
      LastSaveError = null;
      return SerialiseForSave();
    }

    /// <summary>
    /// The timeline as a save blob, or null with <see cref="LastSaveError"/> set.
    /// Shared by <see cref="SaveGame"/> and <see cref="SaveGameToString"/>, so the
    /// string is exactly what a backend would have been given.
    /// </summary>
    private string SerialiseForSave()
    {
      // A timeline naming a passage that no longer resolves (removed through
      // the editing API mid-session, or a session started on a dangling
      // StartNode) would serialise fine and then fail DeserialiseTimeline's
      // passage check on every load — a save that can never be opened. Refuse
      // here, where the caller gets an actionable error and no blob is written.
      string missing = FirstUnresolvedTimelinePassage();
      if (missing != null)
      { LastSaveError = $"this game visited the passage '{missing}', which no longer exists in the story"; return null; }

      string blob = Saving.SaveSerializer.SerialiseTimeline(_past, _present, _initialSeed, _forgotten);
      if (blob == null) LastSaveError = "the story state holds a value that can't be saved";
      return blob;
    }

    /// <summary>The backend's reason for its last failed call, or null when it has none or can't give one.</summary>
    private string BackendError()
    {
      string reason = (_storage as Saving.IReportingSaveStorage)?.LastError;
      return string.IsNullOrEmpty(reason) ? null : reason;
    }

    /// <summary>
    /// Restore the timeline saved under <paramref name="slot"/>, replacing the current
    /// timeline and positioning the session at the saved present turn (the next
    /// <see cref="Render"/> shows it). Returns false — setting
    /// <see cref="LastLoadError"/> and leaving session state untouched — if saving is
    /// disabled, the slot is empty, or the blob is corrupt / references a passage that
    /// no longer exists (deserialisation is atomic). Story variables and the RNG
    /// restore to the loaded present's start so the re-render reproduces it.
    ///
    /// <para>This is the host-facing load; the <c>(load-game:)</c> macro layers the
    /// in-passage navigation + infinite-loop guard atop the same install.</para>
    /// </summary>
    public bool LoadGame(string slot)
    {
      RefuseWhileRunning(nameof(LoadGame));
      var result = PrepareLoad(slot);
      if (!result.Ok) return false;
      InstallTimeline(result);
      return true;
    }

    /// <summary>
    /// Load a save <see cref="SaveGameToString"/> made, as <see cref="LoadGame"/>
    /// loads a slot: atomically, positioned at the saved present turn for the next
    /// <see cref="Render"/>, with the <c>(load-game:)</c> loop guard armed. Needs no
    /// storage backend. Returns false — setting <see cref="LastLoadError"/> and
    /// leaving session state untouched — if the save is corrupt, from a newer
    /// version, or visited a passage the story no longer has.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="save"/> is null.</exception>
    public bool LoadGameFromString(string save)
    {
      if (save == null) throw new ArgumentNullException(nameof(save));
      RefuseWhileRunning(nameof(LoadGameFromString));
      LastLoadError = null;
      var result = Saving.SaveSerializer.DeserialiseTimeline(save, _story, _registry, NewSaveContext());
      if (!result.Ok) { LastLoadError = result.Error; return false; }
      InstallTimeline(result);
      return true;
    }

    /// <summary>
    /// Read and deserialise the save in <paramref name="slot"/> <em>without</em>
    /// installing it — the validating half of a load, shared by the host
    /// <see cref="LoadGame"/> (which installs immediately) and the deferred
    /// <c>(load-game:)</c> macro (which stages the result and lets the session install
    /// after the render). Returns a failed <see cref="Saving.DeserialiseResult"/> —
    /// also setting <see cref="LastLoadError"/> — when saving is disabled, the slot is
    /// empty, or the blob is corrupt / references a vanished passage.
    /// </summary>
    private Saving.DeserialiseResult PrepareLoad(string slot)
    {
      LastLoadError = null;
      if (_storage == null)
      { LastLoadError = "saving is disabled (no storage backend)"; return new Saving.DeserialiseResult { Error = LastLoadError }; }

      string key = Saving.SaveKeys.ToStorageKey(_story?.Ifid, slot);
      if (!_storage.TryRead(key, out var blob))
      {
        string reason = BackendError();
        LastLoadError = reason == null
          ? $"there is no saved game in slot '{slot}'"
          : $"the save in slot '{slot}' can't be read: {reason}";
        return new Saving.DeserialiseResult { Error = LastLoadError };
      }

      var result = Saving.SaveSerializer.DeserialiseTimeline(blob, _story, _registry, NewSaveContext());
      result.IsSpoiled = !result.Ok;
      if (!result.Ok) LastLoadError = result.Error;
      return result;
    }

    /// <summary>
    /// The saved games for this story as slot → display filename. Filters the
    /// backend's contents to this story's IFID namespace and strips the prefix, so a
    /// backend shared across stories lists only this one's saves. Backs
    /// <c>(saved-games:)</c>.
    /// </summary>
    public IReadOnlyDictionary<string, string> SavedGames()
    {
      var games = new Dictionary<string, string>();
      if (_storage == null) return games;
      string ifid = _story?.Ifid;
      foreach (var info in _storage.Enumerate())
        if (Saving.SaveKeys.TryGetSlot(ifid, info.Key, out var slot))
          games[slot] = info.Filename;
      return games;
    }

    /// <summary>
    /// Install a freshly-loaded timeline and position the session at its present turn,
    /// reusing the undo/redo restore path (<see cref="RestoreToPresent"/>) to rebuild
    /// the store, RNG, and passage from the loaded moments. Shared by
    /// <see cref="LoadGame"/> and (later) the <c>(load-game:)</c> macro.
    /// </summary>
    private void InstallTimeline(Saving.DeserialiseResult loaded)
    {
      var past = loaded.Past;
      string initialSeed = loaded.InitialSeed;
      _past.Clear();
      if (past != null) _past.AddRange(past);
      _future.Clear();
      _present = loaded.Present;
      _present.Played = true;
      for (int i = 0; i < _past.Count; i++) _past[i].Played = true;
      _forgotten = loaded.Forgotten;
      // Each turn's seed is the one at its end, so the seed the first turn
      // started from is the first turn's own unless a (seed:) there changed it,
      // when the save records it apart. A hand-made save with neither keeps
      // this session's seed, as reference's setPRNG(undefined) seeds from the
      // clock; a save this library writes always has one.
      var first = _past.Count > 0 ? _past[0] : _present;
      if (initialSeed != null) _initialSeed = initialSeed;
      else if (first.Seed != null) _initialSeed = first.Seed;
      // A loaded game's past already holds what its startup passages did.
      _startupHasRun = true;
      RestoreToPresent();
      _loadedPresentUnplayed = true;
      // The upcoming render shows a just-loaded passage; arm the loop guard so a
      // (load-game:) within it errors rather than reloading forever. RestoreToPresent
      // (called just above) cleared it; re-arm here. Cleared again by the next
      // navigation to a new turn (a host Goto, or another restore).
      _loadedGame = true;
    }

    /// <summary>
    /// A context for re-evaluating saved value source during a load (deserialise
    /// dispatches collection/changer macros through the registry). Sandboxed — a
    /// throwaway store and RNG, not the live ones — so a tampered blob's source
    /// (a <c>$x to 5</c> assignment, a <c>(random:)</c> draw) can't mutate session
    /// state or advance the shared stream, keeping a failed load truly atomic.
    /// Legitimate saved source never needs the live store: <see cref="HarloweValue.ToSource()"/>
    /// emits only self-contained literals and macro calls.
    ///
    /// <para><b>Pinned to <see cref="HarloweProfile.SaveFormat"/>, not the
    /// story's profile</b> — deliberately differing from the render context.
    /// Saved value source is engine-emitted by <see cref="HarloweValue.ToSource()"/>,
    /// so author compatibility policy has no bearing on it; following the
    /// story would silently re-lex existing saves under different rules the
    /// moment an author bumped <c>format-version</c> in Twine.</para>
    /// </summary>
    private MacroContext NewSaveContext()
      => new MacroContext
      {
        Store = new HarloweVariableStore(),
        EvaluationContext = this,
        Invoker = _registry,
        Rng = new MulberryRng(),
        Profile = HarloweProfile.SaveFormat,
        IsRestoringSave = true
      };

    /// <summary>
    /// Shared body of <see cref="Undo"/>/<see cref="Redo"/>: finalise the live
    /// turn, move it onto <paramref name="to"/>, pop the most recent
    /// <paramref name="from"/> Moment as the new present, and restore its state.
    /// Returns <c>false</c> when <paramref name="from"/> is empty. Kept as one body
    /// so undo and redo cannot silently drift apart as the timeline grows.
    /// </summary>
    private bool Move(List<Moment> from, List<Moment> to)
    {
      if (from.Count == 0) return false;
      PlayLoadedPresent();
      FinalizePresent();
      to.Add(_present);
      _present = from[from.Count - 1];
      from.RemoveAt(from.Count - 1);
      RestoreToPresent();
      return true;
    }

    /// <summary>
    /// Captures a freshly-played turn's state into <c>_present</c> before it leaves
    /// the present slot: resting passage, the forward delta of story vars changed
    /// this turn (<see cref="HarloweVariableStore.TakeStoryDelta"/>), and the visit
    /// counts. <b>Only a live turn is captured.</b> A Moment restored from the
    /// timeline by <see cref="Move"/> already holds its real delta and is treated
    /// as immutable: re-capturing it would read the dirty-set that
    /// <see cref="RestoreToPresent"/> just cleared and overwrite the delta with an
    /// empty one, losing that turn's variables on a later undo/redo. A non-null
    /// <see cref="Moment.StoreDelta"/> marks an already-finalised Moment (a fresh
    /// turn starts null), so it doubles as the "is this turn live?" signal — which
    /// is why <see cref="Goto"/> nulls it on a restored turn that has been
    /// re-rendered, making it live again. (The redirect trail is built during the
    /// render, not here; visit counts are derived from it rather than snapshotted.)
    /// </summary>
    private void FinalizePresent()
    {
      if (_present.StoreDelta != null) return;
      _present.PassageName = _currentPassage;
      _present.StoreDelta = _store.TakeStoryDelta();
      _present.TypeDelta = _store.TakeTypeDelta();
      // Sparse RNG recording: stamp SeedIter only if the turn drew or reseeded,
      // so a turn that did neither stays compressible (SeedIter null). The
      // shared stream's live position is this turn's end, since its draws are
      // the most recent. Seed is the seed at the turn's end, reference's
      // present.seed when the turn ends: set when a (seed:) changed it, and
      // otherwise only on the first Moment, which holds the initial seed.
      bool reseeded = _rng.Seed != _turnStartSeed;
      if (reseeded || _rng.SeedIter != _turnStartIter)
        _present.SeedIter = _rng.SeedIter;
      if (reseeded) _present.Seed = _rng.Seed;
      else if (_past.Count == 0 && ForgottenCount == 0) _present.Seed = _turnStartSeed;
      else _present.Seed = null;
    }

    /// <summary>
    /// Installs the Moment now in the present slot after a <see cref="Move"/>:
    /// reconstructs the story-var state and RNG to the restored turn's <em>start</em>
    /// (<see cref="FlattenStore"/> / <see cref="RestoreRng"/>), sets the passage to
    /// the turn's resting passage, and tears down the live tree (it belonged to the
    /// turn we left). The next <see cref="Render"/> rebuilds the end-state by
    /// re-running the turn — re-applying its <c>(set:)</c>s and reproducing its draws
    /// exactly once (so an accumulating set like <c>$x to $x + 1</c> isn't doubled).
    ///
    /// <para>The replay starts from <see cref="_replayFrom"/>: for a multi-passage
    /// (auto-<c>(goto:)</c> redirect) turn that's the entry passage
    /// (<see cref="Moment.Visits"/>[0]) so the whole chain replays; for a
    /// single-passage turn it's null and the render runs the resting passage
    /// directly. <see cref="CurrentPassage"/> stays the resting passage throughout,
    /// even before the replay render.</para>
    /// </summary>
    private void RestoreToPresent()
    {
      _store.ResetStoryVars(FlattenStore(), FlattenTypes());   // start-of-turn store; the replay re-applies the turn's sets
      RestoreRng();                            // start-of-turn RNG; the replay reproduces the turn's draws
      _currentPassage = _present.PassageName;
      _replayFrom = _present.Visits != null && _present.Visits.Count > 0
        ? _present.Visits[0]
        : null;
      _liveAtTurnStart = true;
      // Any restore (undo/redo/load) ends the just-loaded state; InstallTimeline
      // re-arms it immediately for a load. Keeps the loop guard consistent across
      // every navigation, not only Goto.
      _loadedGame = false;
      _liveRoot = null;
      _liveContext = null;
      _log.Begin(null);
      _passageStartMs = _clockMs;
    }

    /// <summary>
    /// Takes the present turn back to its start after an exception, which only
    /// the game's own macros throw, so rendering it again does nothing twice.
    /// Its <see cref="TurnData"/> stays, as it's the game's own, and a macro that
    /// sees <see cref="MacroCall.IsReplay"/> may need it.
    /// </summary>
    private void RewindTurn()
    {
      TakeBackForgetUndos();
      RestoreToPresent();
    }

    /// <summary>Brings back the turns this turn's <c>(forget-undos:)</c> erased.</summary>
    private void TakeBackForgetUndos()
    {
      if (_pastBeforeForget == null) return;
      _past.Clear();
      _past.AddRange(_pastBeforeForget);
      _forgotten = _forgottenBefore;
      _pastBeforeForget = null;
    }

    /// <summary>
    /// Positions the RNG at the <em>start</em> of the turn now in the present slot
    /// — whether freshly entered (a <see cref="Goto"/>, whose new turn starts where
    /// the previous one ended) or restored by undo/redo (so a re-render reproduces
    /// that turn's draws instead of advancing past them). <see cref="Moment.Seed"/>
    /// and <see cref="Moment.SeedIter"/> are each taken from the most recent turn
    /// recording one <em>strictly before</em> the present, the end of the previous
    /// turn that reseeded or drew, as reference's <c>reconstruct()</c> flattens the
    /// timeline before the present. With none, the turns <c>(forget-undos:)</c>
    /// erased supply them, and failing those the stream starts at
    /// <see cref="_initialSeed"/>, position 0. (The present's own values describe
    /// its end, so using them would re-roll differently, and a <c>(seed:)</c>
    /// during the turn would take effect before the draws ahead of it.) Multi-passage
    /// redirect turns reproduce too: <see cref="RestoreToPresent"/> restores to the
    /// entry passage, so the whole chain replays from this start position.
    /// </summary>
    private void RestoreRng()
    {
      int? seedIter = null;
      for (int i = _past.Count - 1; i >= 0; i--)
        if (_past[i].SeedIter.HasValue) { seedIter = _past[i].SeedIter.Value; break; }
      if (seedIter == null) seedIter = _forgotten?.SeedIter ?? 0;

      string seed = null;
      for (int i = _past.Count - 1; i >= 0; i--)
        if (_past[i].Seed != null) { seed = _past[i].Seed; break; }
      if (seed == null) seed = _forgotten?.Seed ?? _initialSeed;

      _rng.SetSeed(seed, seedIter.Value);
      _turnStartIter = _rng.SeedIter;
      _turnStartSeed = _rng.Seed;
    }

    /// <summary>
    /// Reconstructs the story-variable state at the <em>start</em> of the present
    /// turn: the cumulative effect of every <em>past</em> turn's forward delta, in
    /// chronological order, last write winning. The present turn's own delta is
    /// <em>excluded</em> — the re-render re-runs that turn's <c>(set:)</c>s, so
    /// including it would double a relative set (<c>$x to $x + 1</c>) on undo. For a
    /// freshly-created present (a new <see cref="Goto"/> turn, delta still null) this
    /// is exactly the previous turn's end. It starts from what the turns
    /// <c>(forget-undos:)</c> erased left. (The redo <c>_future</c> is excluded; it
    /// lies ahead of the present.) The returned dictionary holds references into the
    /// deltas; the caller deep-copies on install.
    /// </summary>
    private Dictionary<string, HarloweValue> FlattenStore()
    {
      var flat = _forgotten == null
        ? new Dictionary<string, HarloweValue>()
        : new Dictionary<string, HarloweValue>(_forgotten.Store);
      for (int j = 0; j < _past.Count; j++)
      {
        var delta = _past[j].StoreDelta;
        if (delta == null) continue;
        foreach (var kv in delta)
        {
          if (kv.Value == null) flat.Remove(kv.Key);
          else flat[kv.Key] = kv.Value;
        }
      }
      return flat;
    }

    /// <summary>The story-variable type restrictions at the start of the present turn: every past turn's, as with <see cref="FlattenStore"/>.</summary>
    private Dictionary<string, HarloweValue> FlattenTypes()
    {
      var flat = _forgotten == null
        ? new Dictionary<string, HarloweValue>()
        : new Dictionary<string, HarloweValue>(_forgotten.Types);
      for (int j = 0; j < _past.Count; j++)
      {
        var delta = _past[j].TypeDelta;
        if (delta == null) continue;
        foreach (var kv in delta) flat[kv.Key] = kv.Value;
      }
      return flat;
    }

    /// <summary>
    /// Starts the story over, as <c>(restart:)</c> does, and returns its first
    /// page. Saves stay. A session made with a seed plays the same game again,
    /// and one without gets a new seed.
    /// </summary>
    public RenderResult Restart()
    {
      RefuseWhileRunning(nameof(Restart));
      StartOver();
      var result = RenderInternal(0);
      result.Restarted = true;
      return result;
    }

    private void StartOver()
    {
      _past.Clear();
      _future.Clear();
      _forgotten = null;
      _startupHasRun = false;
      _loadedPresentUnplayed = false;
      if (!_isSeeded) _initialSeed = new MulberryRng().Seed;
      else _initialSeed = _firstSeed;
      _present = new Moment { PassageName = _story.GetStartPassage()?.Name ?? string.Empty, Seed = _initialSeed };
      RestoreToPresent();
    }

    // Private helpers ------------------------------------------------------

    private void EnterPassage(string passageName)
    {
      _currentPassage = passageName ?? string.Empty;
      _store.BeginPassage();
      _passageStartMs = _clockMs;
    }

    /// <summary>
    /// Renders a loaded present turn that hasn't rendered yet, discarding the
    /// output, so leaving it records what it does. A save holds a live present
    /// turn as its passage alone (its sets and draws are made when it renders),
    /// so without this a navigation straight after a load would lose them. A
    /// present saved after an undo keeps its record, which a navigation reads as
    /// it does after an undo, so it isn't played: playing it would run its
    /// <c>(save-game:)</c> and the like again.
    /// </summary>
    private void PlayLoadedPresent()
    {
      if (!_loadedPresentUnplayed) return;
      _loadedPresentUnplayed = false;
      if (_present.StoreDelta == null) RenderInternal(0, followUndo: false);
    }

    /// <summary>
    /// <paramref name="move"/> is how the story came to this passage: a command's
    /// transitions, or null when the host moved it. <paramref name="isRedirect"/>
    /// is for a <c>(redirect:)</c> from a click or a timed hook, which renders
    /// another passage of a turn that's under way.
    /// </summary>
    private RenderResult RenderInternal(int depth, bool followUndo = true, PassageMove move = null, bool isRedirect = false)
    {
      bool prior = _running;
      _running = true;
      bool finished = false;
      try
      {
        var result = RenderTurn(depth, followUndo, move, isRedirect);
        finished = true;
        return result;
      }
      finally
      {
        _running = prior;
        if (!finished)
        {
          RewindTurn();
          _present.Played = _playedBefore;
        }
      }
    }

    private RenderResult RenderTurn(int depth, bool followUndo, PassageMove move, bool isRedirect)
    {
      bool loadedInRender = _loadedGame;
      bool restarted = false;
      bool replay = false;
      _move = move;
      while (true)
      {
        _arrived = true;
        bool startsTurn = depth == 0 && !isRedirect, isSecondRender = false;
        bool playsAgain = startsTurn && _playingAgain;
        _playingAgain = false;
        if (depth == 0) _loadedPresentUnplayed = false;
        if (playsAgain)
        {
          replay = _playedBefore;
          loadedInRender = _log.Start.LoadedInRender;
        }
        else if (startsTurn)
        {
          _pastBeforeForget = null;
          isSecondRender = _present.Played && !_liveAtTurnStart;
          replay = _playedBefore = _present.Played;
          _present.Played = true;
        }
        // Reset live state at the start of each top-level render. If this
        // render fails (missing passage, goto-depth exceeded), there is no
        // tree for DispatchEvent to mutate — and dispatching into a stale
        // tree from a previous passage under the new passage name would be a
        // correctness bug. The success path sets _liveRoot/_liveContext
        // again below. Redirect hops pass depth > 0 and skip the reset so the
        // outer-most clear stays authoritative.
        if (depth == 0)
        {
          _liveRoot = null;
          _liveContext = null;
          _registry.EvaluationDepth = 0;
          if (startsTurn && !playsAgain) _settingsInForce = _settings;
          // A replay of a restored turn starts from its entry passage and rebuilds
          // the redirect trail from scratch — seeded with the entry so the derived
          // `visits` counts it mid-replay (a restored Moment's PassageName is the
          // *resting* passage, which would undercount the entry by one and e.g.
          // skip a `(if: visits is 1)`-gated redirect on replay). A plain re-render
          // keeps the existing trail: the resting passage doesn't re-fire the
          // entry's redirects, so resetting it here would silently drop the trail
          // from visits/(history:)/saves.
          if (_replayFrom != null)
          {
            _currentPassage = _replayFrom;
            _present.Visits = new List<string> { _replayFrom };
            _replayFrom = null;
          }
          // From here the render rebuilds the present turn's end-state, so the live
          // store/RNG are no longer at the turn start. A restored turn's own
          // (forget-visits:) count and mock calls go with it, as its variables do,
          // until the render runs the macros again.
          if (_liveAtTurnStart)
          {
            _present.ForgetVisits = null;
            _present.MockVisits = null;
            _present.MockTurns = null;
          }
          _liveAtTurnStart = false;
          // Snapshot the turn's entry so an aborted redirect chain can roll back.
          // Visits is copied — RecordRedirect appends to the live list in place.
          _renderEntryPassage = _currentPassage;
          _renderEntryVisits = _present.Visits == null ? null : new List<string>(_present.Visits);
          if (startsTurn && !playsAgain) _log.Begin(StartOfTurn(isSecondRender, loadedInRender));
        }

        if (string.IsNullOrEmpty(_currentPassage))
          return EmptyResult(_currentPassage, false);

        var passage = _story.GetPassage(_currentPassage);
        if (passage == null)
          return EmptyResult(_currentPassage, false);

        var ctx = new MacroContext
        {
          Store = _store,
          EvaluationContext = this,
          Invoker = _registry,
          Rng = _rng,
          // Author-facing semantics follow the story's declared major. Note the
          // save context (NewSaveContext) deliberately does NOT — see there.
          Profile = _story.Profile,
          NextRegionIndex = _nextRegionIndex
        };
        ctx.RenderPassage = (name, output) => InlineDisplayPassage(name, output, ctx);
        ctx.MaxRenderDepth = () => _settingsInForce.MaxDisplayDepth;
        ctx.PassageExists = name => _story.GetPassage(name) != null;
        ctx.FindPassage = name => _story.GetPassage(name);
        ctx.AllPassages = () => _story.Passages;
        if (_metadata == null || !_metadata.IsOf(_story.Passages)) _metadata = LoadMetadata();
        ctx.Metadata = _metadata;
        ctx.VisitsOf = name => _visitsOf = name;
        ctx.CanUndo = () => _past.Count > 0;
        ctx.ForgetUndos = ForgetUndos;
        ctx.ForgetVisits = ForgetVisits;
        ctx.DebugMode = () => _settingsInForce.DebugMode;
        ctx.PageUrl = () => _settingsInForce.PageUrl;
        ctx.Now = () => _log.Recall(_now);
        ctx.RequestUrl = request => _log.Recall(() => { _urls.Add(request); return true; });
        ctx.Fullscreen = () => _settingsInForce.Fullscreen;
        ctx.ToggleFullscreen = () => _log.Recall(() => _togglesFullscreen = true);
        ctx.RequestScroll = call => _log.Recall(() => { ctx.Scrolls.Add(call); return true; });
        ctx.MockVisits = names => _present.MockVisits = names;
        ctx.MockTurns = count => _present.MockTurns = count;
        ctx.Log = _log;
        ctx.ShowDialog = request => ShowDialog(request, ctx);
        ctx.SaveGame = (s, fn) => _log.Recall(() => SaveGame(s, fn));
        ctx.SavedGames = () => _log.Recall(SavedGames);
        ctx.PrepareLoad = slot => _log.Recall(() => PrepareLoad(slot));
        ctx.DeleteSave = slot => _log.Recall(() => _storage.TryDelete(Saving.SaveKeys.ToStorageKey(_story?.Ifid, slot)));
        ctx.LoadedGame = _loadedGame;
        ctx.IsReplay = replay;
        _registry.Context = ctx;

        // Render into a tree, then flush the finished tree to the buffer the
        // RenderResult is built from. The tree is kept alive on the session so
        // DispatchEvent can mutate it (render click-deferred content, re-run
        // enchantments) without re-rendering the whole passage.
        var builder = new Rendering.RenderTreeBuilder();
        builder.Root.TransitionIds = _transitionIds;
        _transitionIds.MarkRendered(builder.Root);
        ctx.LiveRoot = builder.Root;
        var renderer = new BodyRenderer(builder, _registry, ctx);
        // While the passage renders, a (hide: ?passage) waits for it to finish,
        // and revisions only reach what's before them.
        Rendering.RenderNodes.StartBuilding(builder.Root, builder);
        ctx.RenderingPassage = true;
        var parts = new PageParts { StartupsReplay = _startupHasRun, UnclosedMarkupRunsOn = _story.Profile.UnclosedMarkupRunsOn };
        bool isFirstTurn = _past.Count == 0 && ForgottenCount == 0;
        // Not again when the player undoes back to it.
        if (isFirstTurn && _future.Count == 0 && (depth == 0 || isRedirect))
          for (int i = 0; i < _metadata.Errors.Count; i++) builder.Error(_metadata.Errors[i]);
        if ((depth == 0 || isRedirect) && (isFirstTurn || !_startupHasRun)) AddTagged("startup", parts, isStartup: true);
        AddTagged("header", parts);
        parts.Add(passage.Ast, isIncluded: false);
        AddTagged("footer", parts);
        renderer.RenderPage(parts);
        _startupHasRun = true;
        ctx.RenderingPassage = false;
        builder.FinishBase();
        // Before any early return below: an abandoned render's ids stay spent.
        _nextRegionIndex = ctx.NextRegionIndex;

        if (ctx.Dialog != null)
        {
          InteractionPass.ShowLinks(builder.Root);
          _liveRoot = builder.Root;
          _liveContext = ctx;
          return Arrival(restarted);
        }

        ctx.FollowUsedLink();

        // A staged (load-game:) replaces the whole timeline and shows the loaded
        // passage. Install after the body render (not mid-macro), then render the
        // loaded present from scratch — depth resets to 0, a fresh navigation. The
        // loop guard (LoadedGame) keeps that render from re-loading forever.
        if (ctx.PendingLoad != null)
        {
          var loaded = ctx.PendingLoad;
          ctx.PendingLoad = null;
          InstallTimeline(loaded);
          _move = MoveOn(PassageMove.Plain);
          loadedInRender = true;
          depth = 0;
          isRedirect = false;
          continue;
        }

        if (ctx.PendingRestart)
        {
          ctx.PendingRestart = false;
          StartOver();
          _move = MoveOn(PassageMove.Plain);
          restarted = true;
          depth = 0;
          isRedirect = false;
          continue;
        }

        // An (undo:) returns to the previous turn, which renders afresh, as
        // reference's Engine.goBack shows the passage the rewind lands on.
        // (undo:) only asks when there is a turn to undo, so Undo succeeds.
        // Handled in the loop so chained undos stay O(1) on the call stack, and
        // skipped when PlayLoadedPresent is only replaying the turn to leave it.
        if (ctx.PendingUndo)
        {
          ctx.PendingUndo = false;
          if (followUndo && UndoTurn())
          {
            // Keep the load-game loop guard armed if this render already loaded
            // a game, so a load -> (undo:) -> (load-game:) cycle reports an
            // error rather than looping forever.
            if (loadedInRender) _loadedGame = true;
            _move = MoveOn(ctx.PendingMove);
            depth = 0;
            isRedirect = false;
            continue;
          }
        }

        if (ctx.PendingGoto != null)
        {
          // After the player has answered a dialog, it starts a turn, as from a
          // click: an undo comes back to the question.
          if (ctx.PlayerActed && !ctx.PendingIsRedirect) return GoTo(ctx.PendingGoto, ctx.PendingMove);
          if (depth >= MaxGotoDepth)
          {
            // Roll the turn back to its entry: every hop already committed
            // RecordRedirect + EnterPassage, so without this the aborted loop's
            // hops pollute visits/(history:) and get persisted by SaveGame,
            // with _currentPassage stranded wherever the loop was cut. The
            // session rests at the entry passage as if the turn had just begun
            // (a re-render re-runs the chain and errors again, reproducibly).
            _present.Visits = _renderEntryVisits;
            EnterPassage(_renderEntryPassage);
            var errEntries = new List<BufferedRenderOutput.Entry>();
            errEntries.Add(new BufferedRenderOutput.Entry
            {
              Kind = BufferedRenderOutput.Kind.Error,
              Content = "too many (goto:) redirects"
            });
            return new RenderResult { PassageName = _currentPassage, Text = string.Empty, Entries = errEntries, Depart = _move?.Depart, Arrive = _move?.Arrive };
          }
          RecordRedirect(ctx.PendingGoto);
          EnterPassage(ctx.PendingGoto);
          _move = MoveOn(ctx.PendingMove);
          isRedirect = ctx.PendingIsRedirect;
          depth++;
          continue;
        }

        // Re-resolve interactions ((click:)/(mouseover:)) then enchantments over
        // the finished tree. By now every later-declared hook is in the tree and
        // every revision mutation has happened, so the first pass catches
        // everything — including forward-referenced (click: ?b) targets that the
        // old eager apply-time resolution missed. Both passes are idempotent
        // (strip + re-apply), so DispatchEvent re-runs them after click-driven
        // mutations without double-wrapping. Interactions first so enchantment
        // restylings layer outside the interactive wraps, matching prior nesting.
        // Whitespace collapses before both, because reference finishes collapsing
        // before it runs updateEnchantments, so string targets see collapsed text.
        if (ctx.UsesCollapsedWhitespace) Rendering.WhitespaceCollapser.Apply(builder.Root);
        ctx.CollapseEachRender = true;
        ctx.FinishChanges();
        InteractionPass.Update(builder.Root, ctx.Interactions, ctx.ClickHandlers, ctx);
        EnchantmentPass.Update(builder.Root, ctx.Enchantments, ctx);
        _nextRegionIndex = ctx.NextRegionIndex;

        // What a click or a timed hook runs from here on is new.
        ctx.IsReplay = false;

        // Remember the live tree + context for DispatchEvent.
        _liveRoot = builder.Root;
        _liveContext = ctx;

        return Arrival(restarted);
      }
    }

    /// <summary>The page a render came to. After an answer it can be the page the host already has.</summary>
    private RenderResult Arrival(bool restarted)
    {
      var result = BuildResultFromLiveTree(!_arrived);
      result.Depart = _move?.Depart;
      result.Arrive = _move?.Arrive;
      result.Restarted = restarted;
      return result;
    }

    /// <summary>
    /// Adds every passage with the tag to the page, in reference's
    /// natural name order (<see cref="NaturalOrder"/>), and then, in debug mode,
    /// those with its <c>debug-</c> tag. They share the frame of the passage they
    /// run around, so each can read the temp variables set before it. A
    /// <c>startup</c> passage, which only runs in the first turn, is where stories
    /// usually define their custom macros.
    /// </summary>
    private void AddTagged(string tag, PageParts parts, bool isStartup = false)
    {
      List<HarlowePassage> tagged = null;
      foreach (var candidate in _story.Passages)
      {
        if (candidate.Tags == null || !candidate.Tags.Contains(tag)) continue;
        if (tagged == null) tagged = new List<HarlowePassage>();
        tagged.Add(candidate);
      }
      if (tagged != null)
      {
        tagged.Sort((a, b) =>
        {
          int order = NaturalOrder.Compare(a.Name, b.Name);
          return order != 0 ? order : string.CompareOrdinal(a.Name, b.Name);
        });
        for (int i = 0; i < tagged.Count; i++) parts.Add(tagged[i].Ast, isIncluded: true, isStartup: isStartup);
      }
      if (_settingsInForce.DebugMode && !tag.StartsWith("debug-", StringComparison.Ordinal)) AddTagged("debug-" + tag, parts, isStartup);
    }

    /// <summary>
    /// Report a user interaction (click, hover-enter, hover-leave) reported
    /// by the host engine for one of the regions the most recent
    /// <see cref="RenderResult"/> exposed. The session fires the registered
    /// handler — rendering the deferred prose (wrapped in its composed styles)
    /// and either <em>revealing</em> it at the macro's own position (plain
    /// <c>(click:)</c>-family macros fill their planted anchor, reference's
    /// hidden attached-hook model) or rendering it into the targeted nodes the
    /// way <c>(replace:)</c> does (the
    /// <c>-replace</c>/<c>-append</c>/<c>-prepend</c> combos) — then re-runs
    /// the interaction + enchantment passes and returns a fresh
    /// <see cref="RenderResult"/> reflecting the updated live tree. Single-use
    /// (the fired interaction is dropped, its targets disenchanted by the next
    /// pass) unless it came from <c>(click-rerun:)</c>, which stays armed and
    /// re-renders per activation.
    ///
    /// <para>
    /// On a host without <see cref="IControlOutput"/>, a region also stands for
    /// each checkbox and dropdown, with the <see cref="InputControl.Id"/>. It
    /// ticks or unticks the one, and chooses the other's next option.
    /// </para>
    ///
    /// <para>
    /// A click on a region in a checkbox's label ticks or unticks the checkbox
    /// too, as in a browser. So a host whose label already passes clicks on to
    /// its checkbox, as an HTML <c>&lt;label&gt;</c> does, has to stop it there.
    /// </para>
    ///
    /// <para>
    /// An unknown <paramref name="regionId"/> (one the engine reports for a
    /// region that has already fired, or that never existed) is a no-op —
    /// the current view is returned unchanged. A deferred hook that runs
    /// <c>(goto:)</c> transitions to the new passage via <see cref="Goto"/>; one
    /// that runs <c>(load-game:)</c> installs the save and shows its passage.
    /// A region armed by a <c>(click-goto:)</c>/<c>(click-undo:)</c>-family
    /// command navigates directly — no content is revealed or spliced.
    /// </para>
    /// </summary>
    public RenderResult DispatchEvent(string regionId)
    {
      return Guarded(nameof(DispatchEvent), () =>
      {
        if (OpenDialog != null) return DispatchInDialog(regionId);
        if (_liveRoot == null || _liveContext == null) return EmptyResult(_currentPassage, true);
        if (regionId == null || !_liveContext.ClickHandlers.ContainsKey(regionId) && !_liveContext.Controls.ContainsKey(regionId))
          return BuildResultFromLiveTree(true);
        return Play(new PageEvent { Play = () => Dispatch(regionId) });
      });
    }

    private RenderResult Dispatch(string regionId)
    {
      if (_liveContext.Controls.TryGetValue(regionId, out var control) && IsInReach(control, _liveRoot))
      {
        ResetBudgets();
        control.Activate();
        return FinishEvent();
      }
      if (!_liveContext.ClickHandlers.TryGetValue(regionId, out var fired) || fired.Inert)
        return BuildResultFromLiveTree(true);

      // Command variants ((click-goto:)/(click-undo:) and the hover mirrors):
      // the event navigates instead of filling anything — reference's
      // enchantDesc goto/undo branches skip the target fill and call
      // Engine.goToPassage/goBack. Goto starts a fresh turn through the same
      // path a deferred-hook (goto:) takes below; undo restores the previous
      // turn (tearing down this live tree) and re-renders it. Branching before
      // the consume block keeps the rare failed-undo path — unreachable while
      // the macro rejects first-turn registration, but guarded — a true no-op
      // with the region still armed.
      if (fired.GotoPassage != null)
        return GoTo(fired.GotoPassage, fired.Move);
      if (fired.Undo)
        return UndoTurn() ? RenderInternal(0, move: fired.Move) : BuildResultFromLiveTree(true);

      // Reference's clickLinkEvent: "If a link's body contains a <tw-error>,
      // then don't allow it to be clicked anymore".
      if (fired.LabelTarget && Rendering.RenderNodes.LabelHasError(_liveRoot, regionId))
        return BuildResultFromLiveTree(true);

      // Each dispatch gets its own nested-render budget. Sharing the render's
      // would let a long-lived passage run out after enough clicks. The target
      // lookups in Fire aren't charged to it: an event makes a fixed few of them
      // however the story is written, unlike the macros its hook runs.
      ResetBudgets();
      Fire(fired, _liveContext, _liveRoot);
      return FinishEvent();
    }

    /// <summary>Runs the hook of an interaction on <paramref name="root"/>, the page or a dialog's message.</summary>
    private void Fire(Interaction fired, MacroContext context, Rendering.RenderRoot root)
    {
      if (fired.TogglesFullscreen)
      {
        context.ToggleFullscreen();
        return;
      }
      string regionId = fired.RegionId;
      // Consume — single-use unless (click-rerun:). Remove the fired
      // interaction from the persistent list so the interaction pass below
      // won't re-wrap or re-register it. (The handler dictionary is rebuilt
      // from the list by the pass, so there is no separate registry entry to
      // remove.)
      if (fired.Once)
        context.Interactions.Remove(fired);
      var checkbox = (fired.ArmChanger?.Action ?? fired.Kind) == InteractionKind.Click ? CheckboxAround(regionId, context, root) : null;

      // A link's label is plain text, or gone, before anything renders or a
      // revision looks for its target, as reference's clickLinkEvent has it.
      fired.Links?.Remove(fired);
      Rendering.IRenderContainer labelled = null;
      var label = fired.LabelTarget ? TakeOutLabel(fired, root, out labelled) : null;
      var hooks = new List<Rendering.RenderNode>();
      if (fired.LabelTarget || fired.Revisions == null || fired.Links?.Count > 0)
        Rendering.RenderNodes.CollectWhere(root,
          n => n is Rendering.RenderHookNode h && h.RevealRegionId == (fired.HookRegionId ?? regionId), hooks);

      if (fired.Links?.Count > 0) ShowNextLink(fired, hooks, context, root);
      else RenderWaiting(fired, hooks, context, root);

      if (label != null) labelled.Children.Insert(0, label);
      if (fired.HiddenOnceUsed != null && !fired.KeepsLabel && fired.Once && fired.Links.Count == 0)
        for (int i = 0; i < hooks.Count; i++) ((Rendering.RenderHookNode)hooks[i]).Hidden = fired.HiddenOnceUsed;

      if (fired.ThenGoto != null) context.ThenGoto = fired;

      // A browser passes a click anywhere in a label on to its checkbox, after
      // what was clicked has run.
      if (checkbox != null && !context.NavigationHalt && IsInReach(checkbox, root)) checkbox.Activate();
    }

    /// <summary>
    /// Shows the first link of a changer that hasn't been used in the place of
    /// what its hook held: the next one when a link was used, and the same one
    /// again when <paramref name="fired"/> is a click it's composed with.
    /// </summary>
    private static void ShowNextLink(Interaction fired, List<Rendering.RenderNode> hooks, MacroContext context, Rendering.RenderRoot root)
    {
      var next = fired.Links[0];
      if (fired.LabelTarget && !fired.KeepsLabel) context.Interactions.Remove(fired);
      var places = new List<Changer.RevisionTarget>();
      for (int i = 0; i < hooks.Count; i++)
      {
        ((Rendering.RenderHookNode)hooks[i]).Hidden = null;
        places.Add(new Changer.RevisionTarget((Rendering.IRenderContainer)hooks[i], RevisionMode.Replace));
      }
      Rendering.RenderHookNode label = null;
      using (next.TempScopes != null ? context.Store.EnterScopeChain(next.TempScopes) : null)
        Changer.RenderInPlace(places, null, output => label = BodyRenderer.PlantLink((Rendering.RenderTreeBuilder)output, next.RegionId, next.Label, context, next.LabelIsVerbatim), root, context);
      if (label != null) BodyRenderer.CollapseLabel(label, context, collapses: null);
      if (!context.Interactions.Contains(next)) context.Arm(next);
    }

    /// <summary>
    /// Renders the hook an interaction was waiting to show into each place it
    /// goes, using the live context, so inner (click:)/(enchant:)/(replace:)
    /// calls register against the live session state and its content is on the
    /// page while its macros run, as reference renders into the target. The
    /// composed style layers wrap each rendering: (b)+(click: ?a)[x] bolds the
    /// revealed x. <paramref name="hooks"/> is the hook the changer is on.
    /// </summary>
    private static void RenderWaiting(Interaction fired, List<Rendering.RenderNode> hooks, MacroContext context, Rendering.RenderRoot root)
    {
      // A loop over nothing leaves its targets as they are.
      bool empty = fired.Loops != null && Changer.RunNoPasses(fired.Loops);
      if (fired.LabelTarget && fired.RevealMode == RevisionMode.Replace && (fired.Revisions != null || fired.ShowsNothing))
        for (int i = 0; i < hooks.Count; i++) ((Rendering.IRenderContainer)hooks[i]).Children.Clear();
      if (fired.ShowsNothing || empty && fired.Revisions != null) return;
      var places = new List<Changer.RevisionTarget>();
      if (fired.Revisions != null)
      {
        FindTargets(fired, places, root, context, isFirst: true);
      }
      else
      {
        // Plain macro or (link:)-family changer: the deferred hook shows in the
        // hook the changer is on. The interaction's RevealMode decides how:
        // Append accumulates (plain click, (link-reveal:), (link-repeat:)), and
        // Replace overwrites the previous run ((click-rerun:), (link-rerun:)) or
        // the label ((link-replace:)). A hook that has left the page still gets
        // its content, out of sight, as reference renders into the detached
        // hook, so its macros still run.
        for (int i = 0; i < hooks.Count; i++)
        {
          var hook = (Rendering.RenderHookNode)hooks[i];
          // It's hidden still, to a (hide:) or (show:), unless this replaces it.
          if (fired.RevealMode == RevisionMode.Replace && !fired.KeepsLabel) hook.Hidden = null;
          places.Add(new Changer.RevisionTarget(hook, fired.RevealMode));
        }
        if (places.Count == 0)
          places.Add(new Changer.RevisionTarget(new Rendering.RenderHookNode(), fired.RevealMode));
      }

      // The hook runs with the temp variables it could see when it was armed,
      // and what it sets is there for the next one written in the same place.
      using (fired.TempScopes != null ? context.Store.EnterScopeChain(fired.TempScopes, newScope: false) : null)
      {
        bool again = false, refused = false;
        void Fill(System.Action<IRenderOutput> render)
        {
          // Each pass of a loop looks for its targets anew, so it finds what the last one wrote.
          if (again && !refused)
          {
            refused = !context.TrySpendOnTargetWalk(root);
            if (refused) context.ShowTargetWalkRefusal(root);
            else FindTargets(fired, places, root, context, isFirst: false);
          }
          if (refused) return;
          again = fired.Revisions != null;
          var filled = new List<Changer.RevisionTarget>(places);
          Changer.NameTargets(filled, fired.HookName);
          Changer.StyleTargets(filled, fired.Styles, fired.Revisions == null, root, context);
          Changer.RenderInPlace(filled, fired.InnerEnchantments, render, root, context);
          if (fired.Revisions != null) Changer.FinishTargets(filled, fired.Styles, root, context);
        }
        if (fired.Loops?.Count > 0 && fired.Revisions != null) Changer.RunPasses(fired.Loops, Fill, fired.RenderDeferredHook, context);
        else if (!empty) Fill(fired.RenderDeferredHook);
      }
    }

    /// <summary>
    /// Fills <paramref name="places"/> with the targets of a
    /// <c>(click-replace:)</c> or its kin, and of the revisions composed with it,
    /// as the page is now: a hook-name query is re-resolved fresh, matching
    /// Harlowe's "?name is a query" rule. The <paramref name="isFirst"/> time, the
    /// string occurrences that were armed are found by their region-id tag, and
    /// one that left the tree (e.g. replaced by a via-lambda error) is simply not
    /// found. The consumed region's leftover wrap is harmless: the interaction
    /// pass strips all wraps next.
    /// </summary>
    private static void FindTargets(Interaction fired, List<Changer.RevisionTarget> places, Rendering.RenderRoot root, MacroContext context, bool isFirst)
    {
      places.Clear();
      for (int r = 0; r < fired.Revisions.Count; r++)
      {
        var revision = fired.Revisions[r];
        // Past the first, each is one more search of the page.
        if (r > 0 && !context.TrySpendOnTargetWalk(root))
        {
          context.ShowTargetWalkRefusal(root);
          return;
        }
        var targets = new List<Rendering.RenderNode>();
        if (revision.HookTarget != null)
          targets.AddRange(Rendering.HookResolver.Resolve(root, revision.HookTarget, context));
        else if (isFirst && revision.StringTarget == fired.StringTarget)
          Rendering.RenderNodes.CollectWhere(root,
            n => n is Rendering.RenderHookNode h && h.SourceRegionId == fired.RegionId, targets);
        else
          targets.AddRange(Rendering.TextOccurrenceFinder.FindAndWrap(root, revision.StringTarget, null));
        for (int i = 0; i < targets.Count; i++)
          if (targets[i] is Rendering.IRenderContainer container)
            places.Add(new Changer.RevisionTarget(container, revision.Mode));
      }
    }

    /// <summary>
    /// What a click does to its own label before its hook runs, as reference's
    /// <c>clickEvent</c> in <c>ts/macrolib/links.ts</c> does. The label of a
    /// link that works once is plain text from now on: it loses the tag, so
    /// <c>?link</c> doesn't match it and no pass arms it again. A
    /// <c>(link-rerun:)</c>'s label, which this returns, is off the page while
    /// the hook is replaced, and goes back first in <paramref name="from"/>.
    /// </summary>
    private static Rendering.RenderNode TakeOutLabel(Interaction fired, Rendering.RenderRoot root, out Rendering.IRenderContainer from)
    {
      from = null;
      if (!fired.Once && !fired.KeepsLabel) return null;
      var labels = new List<Rendering.RenderNode>();
      Rendering.RenderNodes.CollectWhere(root,
        n => n is Rendering.RenderHookNode h && h.LabelRegionId == fired.RegionId, labels);
      if (labels.Count == 0) return null;
      var label = (Rendering.RenderHookNode)labels[0];
      var parents = new Rendering.NodeParents(root);
      if (!fired.KeepsLabel)
      {
        Rendering.TargetWraps.TakeOffOwn(parents, label);
        label.LabelRegionId = null;
        InteractionPass.Disarm(label, fired.RegionId);
        return null;
      }
      var anchors = new List<Rendering.RenderNode>();
      Rendering.RenderNodes.CollectWhere(root,
        n => n is Rendering.RenderHookNode h && h.RevealRegionId == (fired.HookRegionId ?? fired.RegionId), anchors);
      if (anchors.Count == 0) return null;
      from = (Rendering.IRenderContainer)anchors[0];
      return Rendering.TargetWraps.TakeOut(parents, label);
    }

    /// <summary>
    /// The end of anything that happens on the page after its render: the
    /// passes, then the navigation that story code asked for, else the page as
    /// it is now.
    /// </summary>
    private RenderResult FinishEvent()
    {
      if (_liveContext.Dialog != null)
      {
        // The page stays as it is under the dialog.
        InteractionPass.ShowLinks(_liveRoot);
        _nextRegionIndex = _liveContext.NextRegionIndex;
        return BuildResultFromLiveTree(true);
      }

      _liveContext.ForgetLostControls();
      // Re-run both passes (strip + re-apply — idempotent). The interaction
      // pass strips every interactive wrap (including the consumed region's)
      // and re-wraps the surviving interactions, re-registering their handlers;
      // then enchantments re-layer.
      //
      // Ordering invariant: both passes run BEFORE the PendingGoto check below.
      // Both take the context (enchant via-lambdas and armed-region lambdas
      // need the store and invoker) but sandbox every lambda evaluation with a
      // side-effect guard that rolls back navigation, the registration lists,
      // and RNG position, so pass-time macro execution cannot clobber the
      // click's queued navigation (nor grow the lists being iterated or desync
      // the RNG); EnchantmentPassCannotMutatePendingGoto in the test suite
      // guards that. The revealed content has already collapsed, each render on
      // its own as it finished, as in reference, so the rest of the page keeps
      // its spacing.
      _liveContext.FinishChanges();
      InteractionPass.Update(_liveRoot, _liveContext.Interactions, _liveContext.ClickHandlers, _liveContext);
      EnchantmentPass.Update(_liveRoot, _liveContext.Enchantments, _liveContext);
      // The deferred hook may have armed nested interactions; keep their ids
      // spent before any navigation below starts a new render.
      _nextRegionIndex = _liveContext.NextRegionIndex;
      _liveContext.FollowUsedLink();

      // A (load-game:) inside the deferred hook installs its timeline now and
      // renders the loaded passage — the dispatch-time analogue of the staged-
      // load branch in RenderInternal, checked first with the same precedence.
      // Always consumed: a stale stage would keep NavigationHalt true on this
      // context and blank every later dispatch on the passage.
      if (_liveContext.PendingLoad != null)
      {
        var loaded = _liveContext.PendingLoad;
        _liveContext.PendingLoad = null;
        InstallTimeline(loaded);
        return RenderInternal(0, move: PassageMove.Plain);
      }

      if (_liveContext.PendingRestart)
      {
        _liveContext.PendingRestart = false;
        StartOver();
        var first = RenderInternal(0, move: PassageMove.Plain);
        first.Restarted = true;
        return first;
      }

      // An (undo:) inside the deferred hook undoes the turn now.
      if (_liveContext.PendingUndo)
      {
        _liveContext.PendingUndo = false;
        var move = _liveContext.PendingMove;
        if (UndoTurn()) return RenderInternal(0, move: move);
      }

      // A (goto:) inside the deferred hook navigates now, and a (redirect:)
      // shows its passage as part of this turn.
      if (_liveContext.PendingGoto != null)
      {
        var target = _liveContext.PendingGoto;
        _liveContext.PendingGoto = null;
        if (!_liveContext.PendingIsRedirect) return GoTo(target, _liveContext.PendingMove);
        RecordRedirect(target);
        EnterPassage(target);
        return RenderInternal(0, move: _liveContext.PendingMove, isRedirect: true);
      }

      return BuildResultFromLiveTree(true);
    }

    /// <summary>Whether the player can use <paramref name="control"/>: it's on <paramref name="root"/>, and not hidden.</summary>
    private static bool IsInReach(PageControl control, Rendering.RenderRoot root) => control.IsUsable && CountOf(root, node => ReferenceEquals(node, control.Place)) > 0;

    private static int CountOf(Rendering.IRenderContainer container, System.Func<Rendering.RenderNode, bool> match)
    {
      var found = new List<Rendering.RenderNode>();
      Rendering.RenderNodes.CollectWhere(container, match, found);
      return found.Count;
    }

    /// <summary>The checkbox whose label everything clicked with <paramref name="regionId"/> is in, or null.</summary>
    private static PageControl CheckboxAround(string regionId, MacroContext context, Rendering.RenderRoot root)
    {
      if (context.Controls.Count == 0) return null;
      Rendering.RenderControlNode around = null;
      bool found = false, shared = true;
      Search(root, null);
      return shared && around != null && context.Controls.TryGetValue(around.Control.Id, out var checkbox) ? checkbox : null;

      void Search(Rendering.IRenderContainer container, Rendering.RenderControlNode checkboxHere)
      {
        for (int i = 0; i < container.Children.Count && shared; i++)
        {
          var child = container.Children[i];
          if (child is Rendering.RenderInteractiveNode wrap && wrap.Region?.Id == regionId)
          {
            shared = checkboxHere != null && (!found || ReferenceEquals(around, checkboxHere));
            around = checkboxHere;
            found = true;
          }
          if (child is Rendering.IRenderContainer inner)
            Search(inner, child is Rendering.RenderControlNode control && control.Control?.Kind == InputControlKind.Checkbox ? control : checkboxHere);
        }
      }
    }

    /// <summary>
    /// The player changed the text of an <c>(input:)</c> or <c>(input-box:)</c>
    /// to <paramref name="text"/>, all of it, which its variable is set to. Call
    /// it at every change. A <c>(force-input:)</c> shows as much of its own text
    /// as there is of <paramref name="text"/>.
    ///
    /// <para>Returns null when the control now shows <paramref name="text"/> and
    /// nothing else on the page changed, so there's nothing to draw: redrawing
    /// at each key could take the keyboard away from the control. Otherwise it's
    /// the page as it is now, as from <see cref="DispatchEvent"/>, with the
    /// control's <see cref="InputControl.Id"/> unchanged if it's still there. Draw
    /// it into the widgets that are there already, by that id, without setting off
    /// their change events. An id that isn't on the page changes nothing and
    /// returns the page.</para>
    /// </summary>
    public RenderResult EnterText(string controlId, string text)
    {
      if (text == null) throw new System.ArgumentNullException(nameof(text));
      return UseControl(nameof(EnterText), controlId, control => control.EnterText(text), text);
    }

    /// <summary>The player ticked or unticked a <c>(checkbox:)</c>. Returns what <see cref="EnterText"/> does.</summary>
    public RenderResult SetChecked(string controlId, bool isChecked)
      => UseControl(nameof(SetChecked), controlId, control => control.SetChecked(isChecked));

    /// <summary>The player chose the option at <paramref name="index"/> in a <c>(dropdown:)</c>'s <see cref="InputControl.Options"/>. Returns what <see cref="EnterText"/> does. A separator can't be chosen.</summary>
    public RenderResult ChooseOption(string controlId, int index)
      => UseControl(nameof(ChooseOption), controlId, control => control.Choose(index));

    private RenderResult UseControl(string method, string controlId, System.Func<PageControl, bool> use, string text = null)
      => Guarded(method, () =>
      {
        if (OpenDialog != null) return UseInDialog(controlId, use, text);
        if (_liveRoot == null || _liveContext == null) return EmptyResult(_currentPassage, true);
        if (controlId == null || !_liveContext.Controls.ContainsKey(controlId)) return BuildResultFromLiveTree(true);
        return Play(new PageEvent { Play = () => UseControl(controlId, use) });
      });

    private RenderResult UseControl(string controlId, System.Func<PageControl, bool> use)
    {
      if (!_liveContext.Controls.TryGetValue(controlId, out var control) || !IsInReach(control, _liveRoot))
        return BuildResultFromLiveTree(true);
      _liveContext.PageChanged = false;
      ResetBudgets();
      bool showsIt = use(control);
      if (_liveContext.PageChanged) return FinishEvent();
      return showsIt ? null : BuildResultFromLiveTree(true);
    }

    /// <summary>Gives a dispatch or live render its own budgets, rather than what's left of the render's. With <paramref name="keepsRefusal"/>, an error about them stays on the page.</summary>
    private void ResetBudgets(bool keepsRefusal = false)
    {
      _log.Spend(_liveContext.NestedRenderCost);
      _liveContext.NestedRenderCost = 0;
      _liveContext.FollowersTold = 0;
      if (keepsRefusal) _liveContext.TargetWalkCost = 0;
      else _liveContext.ResetTargetWalk(_liveRoot);
      _liveContext.RenderNesting = 0;
      _liveContext.DisplayDepth = 0;
      _registry.EvaluationDepth = 0;
    }

    /// <summary>True while the passage has a <c>(live:)</c>, <c>(after:)</c>, <c>(event:)</c> or <c>(more:)</c> hook waiting, which only <see cref="Tick(double, bool)"/> moves on.</summary>
    public bool HasLiveHooks => _liveContext != null && _liveContext.LiveHooks.Count > 0;

    /// <summary>One frame with no key or button held. See <see cref="Tick(double, bool)"/>.</summary>
    public RenderResult Tick(double elapsedMilliseconds) => Tick(elapsedMilliseconds, false);

    /// <summary>
    /// Moves the story's clock on by <paramref name="elapsedMilliseconds"/>, as
    /// a host's frame loop does each frame. <c>time</c> reads this clock, so it
    /// only advances here, and it's 0 while a passage first renders, as in
    /// reference. A time that isn't a finite number of 0 or more counts as 0.
    ///
    /// <para>Each call is one frame for the passage's <c>(live:)</c> and
    /// <c>(after:)</c> hooks, as each animation frame is for reference's
    /// <c>runLiveHook</c>. A <c>(live:)</c> hook starts counting on the first
    /// frame after it's made, and once its delay has passed it renders,
    /// replacing what it showed, and starts counting again, so it renders at
    /// most once a frame. A render that runs <c>(stop:)</c> ends it. An
    /// <c>(after:)</c> hook renders once, on the first frame after it's made
    /// that <c>time</c> is past its delay. Pass <paramref name="inputHeld"/>
    /// when the player holds any key, mouse button or touch during the frame,
    /// which takes an <c>(after:)</c> hook's second number off its delay, as
    /// reference's <c>anyInputDown</c> does. An <c>(event:)</c> or
    /// <c>(more:)</c> hook renders once, on the first frame after it's made that
    /// its condition is true, which is checked on every frame.</para>
    ///
    /// <para>A live hook whose node was replaced keeps rendering off the page,
    /// as reference's does, so its macros still run. Returns the page after the
    /// renders, or null when no hook rendered. A <c>(goto:)</c>, <c>(undo:)</c>
    /// or <c>(load-game:)</c> in a live hook navigates, and returns that page.</para>
    ///
    /// <para>As with <see cref="DispatchEvent"/>, what a live render changes
    /// isn't part of a save, which reproduces the turn by rendering it again.</para>
    /// </summary>
    public RenderResult Tick(double elapsedMilliseconds, bool inputHeld)
    {
      return Guarded(nameof(Tick), () => RunLiveHooks(elapsedMilliseconds, inputHeld));
    }

    private RenderResult RunLiveHooks(double elapsedMilliseconds, bool inputHeld)
    {
      if (double.IsNaN(elapsedMilliseconds) || double.IsInfinity(elapsedMilliseconds) || elapsedMilliseconds < 0)
        elapsedMilliseconds = 0;
      _clockMs += elapsedMilliseconds;
      if (!HasLiveHooks || _liveRoot == null || OpenDialog != null) return null;

      List<int> due = null;
      var live = _liveContext.LiveHooks;
      for (int i = 0; i < live.Count; i++)
      {
        var hook = live[i];
        if (hook.Stopped) continue;
        if (hook.Check != null)
        {
          // Checked when its turn comes, since a hook before it can change the answer.
        }
        else if (hook.After != null)
        {
          // Reference's (after:) event filter, run every frame: a held key or
          // button takes the skip off the delay, then the hook fires once time
          // is past it.
          if (inputHeld && hook.Skip > 0) hook.After -= hook.Skip;
          if (!(_clockMs - _passageStartMs > hook.After.Value)) continue;
        }
        else
        {
          if (!hook.Started) hook.Started = true;
          else hook.Remaining -= elapsedMilliseconds;
          if (hook.Remaining > 0) continue;
          hook.Remaining = hook.Delay;
        }
        if (due == null) due = new List<int>();
        due.Add(i);
      }
      if (due == null) return null;
      if (!SameHooks(due, _lastDue)) _lastDue = due;
      var mark = _log.Mark();
      long writes = _store.StoryWrites;
      int drawn = _rng.SeedIter;
      var result = Play(new PageEvent { Due = _lastDue });
      if (result == null && _store.StoryWrites == writes && _rng.SeedIter == drawn) _log.WasIdle(mark);
      return result;
    }

    private List<int> _lastDue;

    private static bool SameHooks(List<int> a, List<int> b)
    {
      if (b == null || a.Count != b.Count) return false;
      for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
      return true;
    }

    /// <summary>
    /// Renders the hooks at these places in the list, or checks those that wait
    /// for a condition. Those made by this frame's renders wait for the next
    /// frame, as a new animation frame request does. Returns null when nothing
    /// rendered.
    /// </summary>
    private RenderResult RenderLiveHooks(List<int> due)
    {
      var live = new List<LiveHook>(_liveContext.LiveHooks);
      _liveContext.PageChanged = false;
      bool rendered = false;
      for (int i = 0; i < due.Count && due[i] < live.Count && !_liveContext.NavigationHalt; i++)
      {
        var hook = live[due[i]];
        if (hook.Check != null)
        {
          ResetBudgets(keepsRefusal: true);
          var verdict = hook.Check();
          if (_liveContext.NavigationHalt) break;
          if (verdict.IsError)
          {
            hook.Stopped = true;
            _liveContext.LiveHooks.Remove(hook);
            rendered |= Rendering.RenderNodes.InsertBefore(_liveRoot, hook.Node, new Rendering.RenderErrorNode { Message = verdict.ErrorMessage });
            _liveRoot.ErrorShown?.Invoke();
            continue;
          }
          if (!verdict.AsBool) continue;
        }
        rendered = true;
        ResetBudgets();
        int stopsBefore = _liveContext.StopsRun;
        // The node it was planted as, on the page or off it: a revision never
        // copies it, since each target renders its own.
        hook.Node.Hidden = null;
        hook.Node.Children.Clear();
        hook.Render(hook.Node, _liveRoot);
        // It hasn't finished, and the answer finds it where it was in the list.
        if (_liveContext.Dialog != null) break;
        if (hook.After != null || hook.Check != null || _liveContext.StopsRun != stopsBefore)
        {
          hook.Stopped = true;
          _liveContext.LiveHooks.Remove(hook);
        }
      }
      return rendered || _liveContext.PageChanged || _liveContext.NavigationHalt ? FinishEvent() : null;
    }

    /// <summary>
    /// The first passage name on the timeline (past + present, redirect trails
    /// included) that no longer resolves, or null when every turn's passage
    /// still exists — the save-side mirror of <c>DeserialiseTimeline</c>'s
    /// per-moment passage check.
    /// </summary>
    private string FirstUnresolvedTimelinePassage()
    {
      if (_forgotten != null)
      {
        for (int i = 0; i < _forgotten.Visits.Count; i++)
          for (int j = 0; j < _forgotten.Visits[i].Count; j++)
            if (_story.GetPassage(_forgotten.Visits[i][j]) == null) return _forgotten.Visits[i][j];
        if (_forgotten.MockVisits != null)
          for (int i = 0; i < _forgotten.MockVisits.Count; i++)
            if (_story.GetPassage(_forgotten.MockVisits[i]) == null) return _forgotten.MockVisits[i];
      }
      for (int i = 0; i <= _past.Count; i++)
      {
        var moment = i < _past.Count ? _past[i] : _present;
        if (_story.GetPassage(moment.PassageName) == null) return moment.PassageName ?? string.Empty;
        if (moment.Visits != null)
          for (int j = 0; j < moment.Visits.Count; j++)
            if (_story.GetPassage(moment.Visits[j]) == null) return moment.Visits[j];
        if (moment.MockVisits != null)
          for (int j = 0; j < moment.MockVisits.Count; j++)
            if (_story.GetPassage(moment.MockVisits[j]) == null) return moment.MockVisits[j];
      }
      return null;
    }

    /// <summary>Re-flush the live tree into a fresh <see cref="RenderResult"/>, marked <paramref name="inPlace"/>. Returns an empty result when there is no live tree yet (no render has run).</summary>
    private RenderResult BuildResultFromLiveTree(bool inPlace)
    {
      // A step on the way to the page the host gets.
      if (_liveRoot == null || _log.HasMore) return EmptyResult(_currentPassage, inPlace);
      var result = ResultFrom(_liveRoot, inPlace);
      if (_urls.Count > 0) result.Urls = _urls.ToArray();
      _urls.Clear();
      result.TogglesFullscreen = _togglesFullscreen;
      _togglesFullscreen = false;
      if (OpenDialog != null) result.Dialog = DialogFor(result);
      return result;
    }

    private RenderResult ResultFrom(Rendering.RenderRoot root, bool inPlace)
    {
      var flat = new BufferedRenderOutput();
      var result = new RenderResult { PassageName = _currentPassage, InPlace = inPlace };
      if (!ReferenceEquals(root, _liveRoot) || _liveContext.Scrolls.Count == 0)
      {
        Rendering.RenderTreeFlusher.Flush(root, flat);
        Fill(result, flat);
        return result;
      }
      var finder = new Rendering.ScrollFinder(root, _liveContext.Scrolls, _liveContext, flat);
      _liveContext.Scrolls.Clear();
      Rendering.RenderTreeFlusher.Flush(root, flat, finder);
      var places = new int[flat.Entries.Count];
      Fill(result, flat, places);
      result.Scrolls = finder.Requests(places);
      return result;
    }

    /// <summary>Gives a result its output, in the channels the host asked for. The place of each flushed entry in <see cref="RenderResult.Entries"/> goes in <paramref name="places"/>.</summary>
    private void Fill(RenderResult result, BufferedRenderOutput flat, int[] places = null)
    {
      for (int i = 0; places != null && i < places.Length; i++) places[i] = i;
      var withControls = (OutputFeatures & OutputFeatures.LinkLabels) != 0 ? flat.Entries : OutputFeatureAdapter.LowerEntries(flat.Entries, places);
      var entries = withControls;
      if ((OutputFeatures & OutputFeatures.Controls) == 0)
      {
        var then = places == null ? null : new int[withControls.Count];
        entries = OutputFeatureAdapter.LowerControls(withControls, then);
        for (int i = 0; places != null && i < places.Length; i++) places[i] = then[places[i]];
      }
      result.Text = flat.Text;
      result.Entries = entries;
      result.WithControls = ReferenceEquals(entries, withControls) ? null : withControls;
    }

    /// <summary>
    /// Renders the named passage into <paramref name="output"/>, which the
    /// caller picked: <see cref="DisplayMacro"/> hands in the active body
    /// render sink for in-prose use (so Link/Error/Style events propagate),
    /// or a private buffer for expression-position use (so the rendered text
    /// can be returned as a String). Returns an Error value if the passage
    /// isn't found, if <see cref="MaxDisplayDepth"/> nested renders would be
    /// exceeded, or if this render has used up its nested-render budget;
    /// otherwise returns an empty String — the work is the side-effect on
    /// <paramref name="output"/>.
    /// </summary>
    private HarloweValue InlineDisplayPassage(string name, IRenderOutput output, MacroContext ctx)
    {
      var passage = _story.GetPassage(name);
      if (passage == null) return HarloweValue.OfError($"passage '{name}' not found");
      var refusal = ctx.EnterNestedRender(passage.RawBody?.Length ?? 0);
      if (refusal == NestedRenderRefusal.TooDeep)
        return HarloweValue.OfError($"(display:) recursion limit reached at '{name}'");
      if (refusal == NestedRenderRefusal.OverBudget)
        return HarloweValue.OfError($"(display:) stopped at '{name}': {MacroContext.OverBudgetMessage}");

      // A displayed passage is its own stack frame in reference's renderInto:
      // a fresh (else:) pairing and a child temp-variable scope.
      var priorConditional = ctx.LastConditional;
      ctx.LastConditional = null;
      // Shown by a collapsing command into its own output, the passage starts in
      // its span; anything it runs makes renderers of its own.
      bool insideCollapse = ctx.RendersInsideCollapse && ReferenceEquals(output, ctx.Output);
      bool inPrintedOutput = insideCollapse && ctx.RendersInPrintedOutput;
      bool priorInside = ctx.RendersInsideCollapse, priorPrinted = ctx.RendersInPrintedOutput;
      ctx.RendersInsideCollapse = false;
      ctx.RendersInPrintedOutput = false;
      try
      {
        using (ctx.Store.PushTempScope())
          new BodyRenderer(output, _registry, ctx, insideCollapse, inPrintedOutput).Render(passage.Ast);
      }
      finally
      {
        ctx.LastConditional = priorConditional;
        ctx.RendersInsideCollapse = priorInside;
        ctx.RendersInPrintedOutput = priorPrinted;
        ctx.ExitNestedRender();
      }
      return HarloweValue.OfString(string.Empty);
    }

    private static RenderResult EmptyResult(string passageName, bool inPlace)
      => new RenderResult
      {
        PassageName = passageName,
        InPlace = inPlace,
        Text = string.Empty,
        Entries = new List<BufferedRenderOutput.Entry>()
      };

    /// <summary>
    /// Records one auto-<c>(goto:)</c> redirect into the present turn's
    /// <see cref="Moment.Visits"/> trail — the ordered passages entered this turn.
    /// The first redirect seeds the trail with the departing (entry) passage before
    /// appending the target, so <c>Visits</c> reads entry-first and ends at the
    /// resting passage. Null while the turn is single-passage, keeping such a Moment
    /// compressible in a save blob.
    /// </summary>
    private void RecordRedirect(string target)
    {
      if (_present.Visits == null) _present.Visits = new List<string> { _currentPassage };
      _present.Visits.Add(target);
    }

    /// <summary>The number of turns <c>(forget-undos:)</c> erased.</summary>
    private int ForgottenCount => _forgotten?.Count ?? 0;

    /// <summary>
    /// How many turns from the start of the game have their visits forgotten:
    /// the largest count any turn up to the present recorded, as reference's
    /// <c>flatten</c> takes the largest <c>forgetVisits</c>.
    /// </summary>
    private int ForgetVisitsCount()
    {
      int count = _forgotten?.ForgetVisits ?? 0;
      for (int i = 0; i < _past.Count; i++)
        if (_past[i].ForgetVisits > count) count = _past[i].ForgetVisits.Value;
      if (_present.ForgetVisits > count) count = _present.ForgetVisits.Value;
      return count;
    }

    /// <summary>
    /// The passages the latest <c>(mock-visits:)</c> named, up to the present
    /// turn, or null when none ran: reference's <c>flatten</c> lets the latest
    /// turn's <c>mockVisits</c> stand.
    /// </summary>
    private List<string> CurrentMockVisits()
    {
      if (_present.MockVisits != null) return _present.MockVisits;
      for (int i = _past.Count - 1; i >= 0; i--)
        if (_past[i].MockVisits != null) return _past[i].MockVisits;
      return _forgotten?.MockVisits;
    }

    /// <summary>The count the latest <c>(mock-turns:)</c> gave, up to the present turn, or 0 when none ran.</summary>
    private double CurrentMockTurns()
    {
      if (_present.MockTurns.HasValue) return _present.MockTurns.Value;
      for (int i = _past.Count - 1; i >= 0; i--)
        if (_past[i].MockTurns.HasValue) return _past[i].MockTurns.Value;
      return _forgotten?.MockTurns ?? 0;
    }

    /// <summary>
    /// Every passage entered, oldest first, through the present, leaving out the
    /// turns whose visits <c>(forget-visits:)</c> forgot. A turn's number counts
    /// the erased turns first, and the erased turns whose visits are gone for
    /// good have none left to leave out.
    /// </summary>
    private List<string> EnteredSinceForgetting()
    {
      int forget = ForgetVisitsCount();
      var all = new List<string>();
      int turn = 0;
      if (_forgotten != null)
      {
        turn = _forgotten.Count - _forgotten.Visits.Count;
        for (int i = 0; i < _forgotten.Visits.Count; i++, turn++)
          if (turn >= forget) all.AddRange(_forgotten.Visits[i]);
      }
      for (int i = 0; i < _past.Count; i++, turn++)
        if (turn >= forget) AppendEntered(all, _past[i]);
      AppendEntered(all, _present);
      return all;
    }

    /// <summary>Appends a Moment's entered sequence — its <see cref="Moment.Visits"/> trail, or just its resting <see cref="Moment.PassageName"/> when single-passage — to <paramref name="dst"/>. Backs the derived <c>(history:)</c>.</summary>
    private static void AppendEntered(List<string> dst, Moment m)
    {
      if (m.Visits != null) dst.AddRange(m.Visits);
      else dst.Add(m.PassageName ?? string.Empty);
    }

  }
}
