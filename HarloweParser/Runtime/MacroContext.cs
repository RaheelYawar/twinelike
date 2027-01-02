using System;
using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Shared state passed to every <see cref="IMacro.Invoke"/> call. Carries the
  /// variable store (so <c>(set:)</c>/<c>(put:)</c> can write), the evaluation
  /// context (so a macro can re-evaluate sub-expressions if v2 needs it), the
  /// macro invoker (so a macro can call sibling macros), an RNG (seeded for
  /// test determinism), and per-render mutable flags for navigation and
  /// passage display.
  ///
  /// <para>
  /// Concrete class with public fields rather than an interface: this is a
  /// plain DTO and the project style favours public fields for DTOs. If a
  /// future test needs to mock it, an interface can be extracted then.
  /// </para>
  /// </summary>
  public class MacroContext
  {
    /// <summary>Variable store mutated by assignment-flavoured macros. Required.</summary>
    public IVariableStore Store;

    /// <summary>Read-only session view used for built-in identifiers. Optional.</summary>
    public IEvaluationContext EvaluationContext;

    /// <summary>Macro dispatcher used by the evaluator when a value-returning macro call is nested inside an expression (e.g. <c>(set: $r to (random: 1, 6))</c>). Optional.</summary>
    public IMacroInvoker Invoker;

    /// <summary>RNG used by <c>random</c>/<c>either</c>. A session-shared <see cref="IRng"/> (default <see cref="MulberryRng"/>, time-seeded); a seeded session or tests overwrite it.</summary>
    public IRng Rng = new MulberryRng();

    /// <summary>
    /// The compatibility profile runtime behaviour follows — the major the
    /// story declared. Defaults to <see cref="HarloweProfile.V3"/>, the same
    /// choice <see cref="HarloweProfile.Resolve"/> makes for an undeclared
    /// version; <see cref="StorySession"/> overwrites it with the story's own
    /// profile. Printed markup is lexed under it; other parse-time switches
    /// are applied by the loaders' tokenizer and never reach here.
    /// </summary>
    public HarloweProfile Profile = HarloweProfile.V3;

    /// <summary>
    /// Renders the named passage into the given output. Returns
    /// <see cref="HarloweValue.OfString(string)"/> with an empty payload on
    /// success, or an <see cref="HarloweValueKind.Error"/> value if the
    /// passage doesn't exist. Set by <see cref="StorySession"/> before each
    /// render; null in standalone evaluator/renderer tests, in which case
    /// <c>(display:)</c> emits an in-prose error rather than crashing.
    /// </summary>
    public Func<string, IRenderOutput, HarloweValue> RenderPassage;

    /// <summary>
    /// True if a passage with the given name exists in the story. Set by
    /// <see cref="StorySession"/> so <c>(goto:)</c> can validate its target
    /// before navigating (reference Harlowe's <c>Passages.hasValid</c> check).
    /// Null in standalone evaluator/renderer tests with no story behind them —
    /// go through <see cref="MissingPassageError"/>, which centralizes the
    /// null-check-skips-validation convention those tests rely on.
    /// </summary>
    public Func<string, bool> PassageExists;

    /// <summary>
    /// Looks up a passage by name for <c>(passage:)</c>. Set by
    /// <see cref="StorySession"/>; null in standalone tests with no story, where
    /// the macro reports that the passage doesn't exist.
    /// </summary>
    public Func<string, HarlowePassage> FindPassage;

    /// <summary>Every passage in the story, in story order. Backs <c>(passages:)</c>.</summary>
    public Func<IEnumerable<HarlowePassage>> AllPassages;

    /// <summary>What the passages declare about themselves, for <c>(passage:)</c> and the storylet macros. Null with no story.</summary>
    internal PassageMetadata Metadata;

    /// <summary>Makes <c>visits</c> count those of another passage, until it's given null.</summary>
    internal Action<string> VisitsOf;

    /// <summary>True while a storylet's condition runs, in a custom macro it calls too.</summary>
    internal bool InStorylet;

    /// <summary>
    /// The in-prose error for a navigation target that doesn't exist, or null
    /// when <paramref name="passageName"/> is fine — the shared gate every
    /// navigation site (<c>(goto:)</c>, <c>(link-goto:)</c>, the
    /// <c>(click-goto:)</c> family, <c>[[…]]</c> rendering) checks before
    /// committing a target. Null (no error) when <see cref="PassageExists"/> is
    /// unwired, so standalone renders skip validation. <paramref name="how"/>
    /// is the verb phrase — <c>"link to"</c>, <c>"(goto:)"</c> — spliced into
    /// the one shared sentence.
    /// </summary>
    public HarloweValue MissingPassageError(string how, string passageName)
    {
      if (PassageExists == null || PassageExists(passageName)) return null;
      return HarloweValue.OfError(MissingPassageMessage(how, passageName));
    }

    /// <summary>The sentence <see cref="MissingPassageError"/> wraps, for callers outside a macro context (<see cref="StorySession.Goto"/>).</summary>
    public static string MissingPassageMessage(string how, string passageName)
      => $"I can't {how} the passage '{passageName}' because it doesn't exist.";

    /// <summary>
    /// True when a past turn exists to undo to. Set by <see cref="StorySession"/>
    /// so the <c>(click-undo:)</c>-family commands can reject first-turn use
    /// (reference Harlowe's <c>State.pastLength &lt; 1</c> check). Null in
    /// standalone tests with no session — callers skip the check, same
    /// convention as <see cref="PassageExists"/>.
    /// </summary>
    public Func<bool> CanUndo;

    /// <summary>
    /// Runs <c>(forget-undos:)</c> on the session's timeline, returning true when
    /// it erased the last turn that could be undone. Null outside a session,
    /// where there is no timeline and the macro does nothing.
    /// </summary>
    public Func<double, bool> ForgetUndos;

    /// <summary>Runs <c>(forget-visits:)</c> on the session's timeline. Null outside a session, where the macro does nothing.</summary>
    public Action<double> ForgetVisits;

    /// <summary>
    /// Whether the session is in debug mode, reference's <c>options.debug</c>,
    /// which <c>(mock-visits:)</c> and <c>(mock-turns:)</c> need
    /// (<see cref="StorySession.DebugMode"/>). Null outside a session, which is
    /// never in debug mode.
    /// </summary>
    public Func<bool> DebugMode;

    /// <summary>Runs <c>(mock-visits:)</c> on the present turn. Null outside a session, where the macro does nothing.</summary>
    public Action<List<string>> MockVisits;

    /// <summary>Runs <c>(mock-turns:)</c> on the present turn. Null outside a session, where the macro does nothing.</summary>
    public Action<double> MockTurns;

    /// <summary>
    /// The active body-position render sink. <see cref="BodyRenderer"/> sets
    /// this around each macro dispatch and clears it on the way out; the
    /// expression evaluator never sets it. Command macros like
    /// <c>(display:)</c> consult it to decide whether to render directly into
    /// the parent output (preserving Link/Error/Style events) or to capture
    /// into a private buffer and return the rendered text as a String value
    /// (for expression-position use such as <c>(set: $x to (display: "P"))</c>).
    /// </summary>
    public IRenderOutput Output;

    /// <summary>
    /// Set by <c>(goto:)</c>. The body renderer reads this after each macro to
    /// decide whether to abort further node processing and signal a navigation
    /// to the session. <c>null</c> means no goto requested.
    /// </summary>
    public string PendingGoto;

    /// <summary>Whether <see cref="PendingGoto"/> is a <c>(redirect:)</c>, which stays in the same turn even from a click.</summary>
    internal bool PendingIsRedirect;

    /// <summary>
    /// Staged by a successful <c>(load-game:)</c>: the deserialised timeline to
    /// install. Like <see cref="PendingGoto"/> it halts the body render; the session
    /// installs it and navigates to the loaded passage after the render. Set by
    /// <see cref="StorySession"/> per render. Null = no load pending.
    /// </summary>
    public Saving.DeserialiseResult PendingLoad;

    /// <summary>
    /// Set by <c>(undo:)</c> when there is a turn to undo. Like
    /// <see cref="PendingGoto"/> it halts the body render; the session then
    /// undoes the turn and renders the one it returns to.
    /// </summary>
    public bool PendingUndo;

    /// <summary>Set by <c>(restart:)</c>. It halts the render as <see cref="PendingGoto"/> does, and the session then starts the story over.</summary>
    internal bool PendingRestart;

    /// <summary>The transitions of the navigation asked for with <see cref="RequestGoto"/> or <see cref="RequestUndo"/>, from the changer attached to the command.</summary>
    internal PassageMove PendingMove = PassageMove.Plain;

    /// <summary>The transitions attached to the command that's running. Plain without any.</summary>
    internal PassageMove AttachedMove = PassageMove.Plain;

    /// <summary>The transition fields of the changer attached to the running command, or null.</summary>
    internal StyleSpec AttachedTransition;

    /// <summary>True when story code should stop and hand control back to the session: a <c>(goto:)</c>, <c>(undo:)</c>, <c>(load-game:)</c> or <c>(restart:)</c> is pending, or a dialog is open.</summary>
    public bool NavigationHalt => HasPendingMove || Dialog != null;

    /// <summary>True when a command has asked to go to another passage, undo, load or restart.</summary>
    internal bool HasPendingMove => PendingGoto != null || PendingUndo || PendingLoad != null || PendingRestart;

    /// <summary>
    /// The dialog waiting for an answer, or null. All story code stops there. When
    /// the player answers, the session plays the turn again from its start, with
    /// the answer, so nothing has to carry on from this context.
    /// </summary>
    internal PageDialog Dialog;

    /// <summary>The messages of the dialogs being played, the innermost last. Controls in one are in reach, as those on the page are.</summary>
    internal readonly List<RenderRoot> DialogRoots = new List<RenderRoot>();

    /// <summary>Shows a dialog and gives the player's answer, or null, when the dialog is now open or the error says why it can't be. Null outside a session.</summary>
    internal Func<DialogRequest, DialogAnswer> ShowDialog;

    /// <summary>What the session notes about the turn. Null outside a session.</summary>
    internal TurnLog Log;

    /// <summary>What an expression comes to when a dialog in it is waiting. It's never shown, since the page shows no errors then.</summary>
    internal static readonly HarloweValue Waiting = HarloweValue.OfError("This is waiting for the player to answer a dialog.");

    /// <summary>True once the player has done something in a dialog during this render, which makes a <c>(goto:)</c> after it a turn of its own.</summary>
    internal bool PlayerActed;

    // A level takes several times the stack of a nested print.
    private const int MaxDialogDepth = 16;

    private int _guards;

    /// <summary>Asks the player. Without an answer, <paramref name="error"/> is the macro's result, which <see cref="Waiting"/> is while the dialog's open.</summary>
    internal DialogAnswer Ask(DialogRequest request, out HarloweValue error)
    {
      error = EvaluatingOnly != null ? HarloweValue.OfError($"I can't use a dialog macro in {EvaluatingOnly}.")
        : _guards > 0 ? HarloweValue.OfError("I can't use a dialog macro in a lambda that runs again each time the page changes.")
        : ShowDialog == null ? HarloweValue.OfError("A dialog can only be shown in a story session.")
        : DialogRoots.Count == MaxDialogDepth ? HarloweValue.OfError("There are too many dialogs inside each other, which may have trapped me in an infinite loop.")
        : Log.IsFull ? HarloweValue.OfError("Too much has happened in this passage for it to show a dialog now.")
        : null;
      if (error != null) return null;
      var answer = ShowDialog(request);
      if (answer == null) error = Waiting;
      return answer;
    }

    /// <summary>The custom macro whose body is running, or null. Each call saves and restores the one it interrupts.</summary>
    internal CustomMacroFrame CurrentCustomMacro;

    /// <summary>True when the renderer should stop: a navigation is pending, or the running custom macro has produced its output.</summary>
    internal bool RenderBlocked => NavigationHalt || (CurrentCustomMacro != null && CurrentCustomMacro.Done);

    /// <summary>
    /// What's being worked out, such as "a link's passage name", while markup
    /// renders only for its text, where a changer or command is an error. Null
    /// otherwise. Reference's <c>evaluateOnly</c>.
    /// </summary>
    internal string EvaluatingOnly;

    /// <summary>The <c>(link-reveal-goto:)</c> the player has used, whose passage comes once its hook, and whatever else is rendering, is finished.</summary>
    internal Interaction ThenGoto;

    /// <summary>Goes to the passage of <see cref="ThenGoto"/> now, unless story code has moved the story itself.</summary>
    internal void FollowUsedLink()
    {
      var used = ThenGoto;
      ThenGoto = null;
      if (used == null || HasPendingMove) return;
      RequestGoto(used.ThenGoto);
      PendingMove = used.Move;
    }

    /// <summary>Passes an <c>(open-url:)</c>'s address on to the host. Null outside a session.</summary>
    internal Action<UrlRequest> RequestUrl;

    /// <summary>How the game's window is. Null outside a session.</summary>
    internal Func<FullscreenState> Fullscreen;

    /// <summary>Asks the host to fill the screen, or to stop. Null outside a session.</summary>
    internal Action ToggleFullscreen;

    private readonly List<IFollowsFullscreen> _fullscreenFollowers = new List<IFollowsFullscreen>();

    /// <summary>Tells <paramref name="follower"/> when the window changes while this passage lasts.</summary>
    internal void FollowFullscreen(IFollowsFullscreen follower)
    {
      if (!_fullscreenFollowers.Contains(follower)) _fullscreenFollowers.Add(follower);
    }

    /// <summary>The window has changed. One that's hidden or gone from the page stays as it is, as with a variable.</summary>
    internal void FullscreenChanged()
    {
      foreach (var follower in _fullscreenFollowers.ToArray())
      {
        if (RenderBlocked) return;
        if (follower.Place == null || !IsOnPage(follower.Place)) continue;
        PageChanged = true;
        follower.FullscreenChanged();
      }
    }

    /// <summary>Keeps a <c>(scroll:)</c> for when the page is done. Null outside a session.</summary>
    internal Action<ScrollCall> RequestScroll;

    /// <summary>The <c>(scroll:)</c>s whose hooks are still to be found.</summary>
    internal readonly List<ScrollCall> Scrolls = new List<ScrollCall>();

    /// <summary>The time story code sees. Null outside a session, where it's the system's.</summary>
    internal Func<DateTime> Now;

    /// <summary>What <c>(page-url:)</c> gives. Null outside a session.</summary>
    internal Func<string> PageUrl;

    /// <summary>True while the passage renders for a turn that has played before. See <see cref="MacroCall.IsReplay"/>.</summary>
    internal bool IsReplay;

    /// <summary>True in the sandbox context a save is read back through, the only place the engine's own <c>(custom-command:)</c> macro runs.</summary>
    internal bool IsRestoringSave;

    /// <summary>
    /// True while rendering a just-loaded passage (set by <see cref="StorySession"/>
    /// from its session-held flag, cleared on the next navigation). <c>(load-game:)</c>
    /// reads it to no-op a re-load from within the loaded passage — the infinite-loop
    /// guard, mirroring reference's per-<c>showPassage</c> <c>section.loadedGame</c>.
    /// </summary>
    public bool LoadedGame;

    /// <summary>Save the current timeline to a slot (+ optional filename); returns success. Wired to <see cref="StorySession.SaveGame"/>; null in standalone tests (then <c>(save-game:)</c> is false).</summary>
    public Func<string, string, bool> SaveGame;

    /// <summary>List this story's saves (slot → filename). Wired to <see cref="StorySession.SavedGames"/>; null in standalone tests (then <c>(saved-games:)</c> is empty).</summary>
    public Func<IReadOnlyDictionary<string, string>> SavedGames;

    /// <summary>Read + deserialise a slot's blob without installing it (the deferred half of a load). Wired to <see cref="StorySession"/>; null in standalone tests.</summary>
    public Func<string, Saving.DeserialiseResult> PrepareLoad;

    /// <summary>Deletes the save in a slot.</summary>
    internal Action<string> DeleteSave;

    /// <summary>
    /// The conditional pairing flag — reference's per-frame <c>lastHookShown</c>.
    /// Written only at hook-application time by
    /// <see cref="BodyRenderer"/> (never by the conditional macros themselves):
    /// a shown attached hook — changer or boolean — sets true; a hidden one
    /// sets false only for attached booleans and expressions whose front macro
    /// name is <c>if</c>/<c>unless</c>/<c>else</c> (an <c>(else-if:)</c> hide,
    /// or one from a stored changer in a variable, preserves the prior value).
    /// Read by <c>(else:)</c>/<c>(else-if:)</c> at call time to bake their
    /// decision; null when nothing pairable has rendered in the current hook
    /// scope.
    /// </summary>
    public bool? LastConditional;

    /// <summary>
    /// Persistent restylings registered by <c>(enchant:)</c>. The session runs
    /// <see cref="EnchantmentPass.Update"/> over the finished render tree once
    /// the passage's main render completes, so an enchantment catches hooks
    /// declared after the macro and content rewritten by revision macros.
    /// Fresh per render — each <see cref="StorySession"/> render pass starts
    /// with an empty list.
    /// </summary>
    public List<Enchantment> Enchantments = new List<Enchantment>();

    /// <summary>
    /// Persistent interactions registered by the <c>(click:)</c>/<c>(mouseover:)</c>
    /// family. The session runs <see cref="InteractionPass.Update"/> over the
    /// finished tree after the main render and after every dispatch, so an
    /// interaction catches hooks declared after the macro and content spliced in
    /// by a click — the analogue of <see cref="Enchantments"/>. Fresh per render.
    /// </summary>
    public List<Interaction> Interactions = new List<Interaction>();

    private long _wrapOrders;

    /// <summary>The next in the one order enchantments, interactions and <c>(change:)</c>s are applied in, which decides how their wraps nest (<see cref="Rendering.TargetWraps"/>).</summary>
    internal long NextWrapOrder() => ++_wrapOrders;

    /// <summary>The first of the next <paramref name="count"/> in that order, all taken.</summary>
    internal long NextWrapOrders(int count)
    {
      long first = _wrapOrders + 1;
      _wrapOrders += count;
      return first;
    }

    /// <summary>Set once any node has <see cref="Rendering.RenderNode.InnerEnchantments"/>, so that other pages aren't searched for them.</summary>
    internal bool HasInnerEnchantments;

    /// <summary>The controls on the page, by <see cref="InputControl.Id"/>, and perhaps some that have left it.</summary>
    internal readonly Dictionary<string, PageControl> Controls = new Dictionary<string, PageControl>();

    /// <summary>Set when something on the page changes while the player uses a control, other than what they did to it.</summary>
    internal bool PageChanged;

    // What follows each story variable and each temp variable, by name.
    private readonly Dictionary<string, List<Follower>> _storyFollowers = new Dictionary<string, List<Follower>>();
    private readonly Dictionary<string, List<Follower>> _tempFollowers = new Dictionary<string, List<Follower>>();

    /// <summary>What follows a variable, and for a temp variable its scope: another hook can have its own of the same name.</summary>
    private struct Follower
    {
      public IFollowsVariable Target;
      public object Scope;
    }

    /// <summary>Tells <paramref name="follower"/> of every write to the variable <paramref name="bind"/> is in while this passage lasts.</summary>
    internal void Follow(VarBindValue bind, IFollowsVariable follower)
    {
      var byName = bind.Root.IsTemporary ? _tempFollowers : _storyFollowers;
      if (!byName.TryGetValue(bind.Root.Name, out var followers)) byName[bind.Root.Name] = followers = new List<Follower>();
      object scope = null;
      if (bind.Root.IsTemporary)
        // A stored command can show somewhere with another variable of that name.
        using (bind.Scopes != null ? Store.EnterScopeChain(bind.Scopes, newScope: false) : null) scope = Store.ScopeOf(bind.Root.Name);
      followers.Add(new Follower { Target = follower, Scope = scope });
      _followerCount++;
    }

    private int _followerCount;

    /// <summary>How many times one render or dispatch tells something of a write: a story can put thousands of links on a page and write to their variable thousands of times.</summary>
    private const int MaxFollowersTold = 1000000;

    /// <summary>How many it has told so far.</summary>
    internal int FollowersTold;

    /// <summary>Adds an interaction to the page, after the ones and the enchantments there.</summary>
    internal void Arm(Interaction waiting)
    {
      waiting.Order = NextWrapOrder();
      Interactions.Add(waiting);
    }

    /// <summary>
    /// Forgets the controls and links that left the page for good, which a
    /// <c>(live:)</c> hook that shows one would otherwise pile up. Only for
    /// between events, when nothing is half built.
    /// </summary>
    internal void ForgetLostControls()
    {
      if (Controls.Count + _followerCount + Interactions.Count < _controlsToSearch) return;
      var kept = new HashSet<Rendering.RenderNode>();
      Rendering.RenderNodes.CollectKept(LiveRoot, kept);
      _followerCount = 0;
      KeepOnly(_storyFollowers, kept);
      KeepOnly(_tempFollowers, kept);
      var lost = new List<string>();
      foreach (var control in Controls)
        if (!kept.Contains(control.Value.Place)) lost.Add(control.Key);
      for (int i = 0; i < lost.Count; i++) Controls.Remove(lost[i]);
      _fullscreenFollowers.RemoveAll(follower => !kept.Contains(follower.Place));

      // A link is on the page in its label, or in the place what it shows goes.
      var regions = new HashSet<string>();
      foreach (var node in kept)
        if (node is Rendering.RenderHookNode hook)
        {
          if (hook.LabelRegionId != null) regions.Add(hook.LabelRegionId);
          if (hook.RevealRegionId != null) regions.Add(hook.RevealRegionId);
        }
      Interactions.RemoveAll(link => link.LabelTarget && !regions.Contains(link.RegionId));
      _controlsToSearch = Math.Max(MinControlsToSearch, 2 * (Controls.Count + _followerCount + Interactions.Count));
    }

    private void KeepOnly(Dictionary<string, List<Follower>> byName, HashSet<Rendering.RenderNode> kept)
    {
      foreach (var followers in byName.Values)
      {
        followers.RemoveAll(follower => follower.Target.Place == null || !kept.Contains(follower.Target.Place));
        _followerCount += followers.Count;
      }
    }

    private const int MinControlsToSearch = 64;
    private int _controlsToSearch = MinControlsToSearch;

    /// <summary>A variable was written to, whole or in part. Reference's <c>VarRef.on("set")</c>, which its <c>2bind</c>s listen to.</summary>
    internal void VariableWritten(string name, bool isTemporary)
    {
      if (!(isTemporary ? _tempFollowers : _storyFollowers).TryGetValue(name, out var followers)) return;
      object scope = isTemporary ? Store.ScopeOf(name) : null;
      // One that's added while these catch up already has the new value.
      int count = followers.Count;
      for (int i = 0; i < count && !NavigationHalt; i++)
      {
        if (!ReferenceEquals(followers[i].Scope, scope)) continue;
        if (FollowersTold >= MaxFollowersTold)
        {
          ShowTargetWalkRefusal(LiveRoot);
          return;
        }
        FollowersTold++;
        followers[i].Target.VariableWritten();
      }
    }

    /// <summary>
    /// Whether <paramref name="builder"/> writes on the page or in a dialog. A custom macro's
    /// body renders out of sight, and only what it gives <c>(output:)</c> gets
    /// to the page, so a control made there isn't one a player can use.
    /// </summary>
    internal bool IsPage(Rendering.RenderTreeBuilder builder)
      => LiveRoot != null && (ReferenceEquals(builder.Root, LiveRoot) || DialogRoots.Contains(builder.Root));

    /// <summary>Whether <paramref name="node"/> is on the page now, not hidden or replaced. Searching costs as much as finding a macro's targets, and shows the same error once the budget for that is spent.</summary>
    internal bool IsOnPage(Rendering.RenderNode node)
    {
      if (!TrySpendOnTargetWalk(LiveRoot))
      {
        ShowTargetWalkRefusal(LiveRoot);
        return false;
      }
      var found = new List<Rendering.RenderNode>();
      Rendering.RenderNodes.CollectWhere(LiveRoot, n => ReferenceEquals(n, node), found);
      for (int i = 0; i < DialogRoots.Count && found.Count == 0; i++)
        Rendering.RenderNodes.CollectWhere(DialogRoots[i], n => ReferenceEquals(n, node), found);
      return found.Count > 0;
    }

    /// <summary>
    /// Runs <paramref name="render"/>, which writes somewhere else on the page,
    /// in the middle of whatever story code is running, which carries on after
    /// it as if it hadn't happened. <paramref name="tempScopes"/> are the temp
    /// variables it sees.
    /// </summary>
    internal void RenderAside(object tempScopes, Action render)
    {
      var output = Output;
      var macro = CurrentCustomMacro;
      var conditional = LastConditional;
      string evaluating = EvaluatingOnly;
      bool inside = RendersInsideCollapse, printed = RendersInPrintedOutput;
      var it = Store?.It;
      Output = null;
      CurrentCustomMacro = null;
      LastConditional = null;
      EvaluatingOnly = null;
      RendersInsideCollapse = RendersInPrintedOutput = false;
      PageChanged = true;
      using (tempScopes != null ? Store.EnterScopeChain(tempScopes) : null) render();
      Store?.SetIt(it);
      Output = output;
      CurrentCustomMacro = macro;
      LastConditional = conditional;
      EvaluatingOnly = evaluating;
      RendersInsideCollapse = inside;
      RendersInPrintedOutput = printed;
    }

    /// <summary>The passage's waiting <c>(live:)</c>, <c>(after:)</c>, <c>(event:)</c> and <c>(more:)</c> hooks, which <see cref="StorySession.Tick(double, bool)"/> renders as time passes. Fresh per render.</summary>
    internal List<LiveHook> LiveHooks = new List<LiveHook>();

    /// <summary>The page's <c>(after-error:)</c> hooks that have yet to show.</summary>
    internal readonly List<LiveHook> ErrorHooks = new List<LiveHook>();

    /// <summary>Shows the <see cref="ErrorHooks"/> on the page, each once. An error in one shows the rest.</summary>
    internal void ShowErrorHooks()
    {
      while (ErrorHooks.Count > 0)
      {
        var hook = ErrorHooks[0];
        ErrorHooks.RemoveAt(0);
        if (!Rendering.RenderNodes.Holds(LiveRoot, hook.Node)) continue;
        // After what something else has put in it meanwhile, as in 3.3.9.
        hook.Node.Hidden = null;
        if (EnterNestedRender(0) != NestedRenderRefusal.None)
        {
          hook.Node.Children.Add(new Rendering.RenderErrorNode { Message = CustomMacroRunner.TooDeepMessage });
          continue;
        }
        hook.Render(hook.Node, LiveRoot);
        ExitNestedRender();
      }
    }

    private List<Action> _atRenderEnd;

    /// <summary>Runs <paramref name="action"/> once the render that's going on ends.</summary>
    internal void AtRenderEnd(Action action) => (_atRenderEnd ?? (_atRenderEnd = new List<Action>())).Add(action);

    /// <summary>How many of those hooks one passage can have waiting. Reference sets no limit, but each one runs every frame, and a live hook that makes another each time would make them without end.</summary>
    internal const int MaxLiveHooks = 500;

    /// <summary>How many <c>(stop:)</c> commands have run, which tells a live render whether one ran in it.</summary>
    internal int StopsRun;

    /// <summary>
    /// The armed interactions keyed by <see cref="InteractiveRegion"/> id — a
    /// pure index into <see cref="Interactions"/> holding only the entries
    /// whose target matched something this pass (an unmatched interaction has
    /// no region to fire). Rebuilt by <see cref="InteractionPass.Update"/> each
    /// pass; consumed by <see cref="StorySession.DispatchEvent"/>, which the
    /// host calls with the region id the user activated. Shared with the
    /// session — the same dictionary is reused across the main render and any
    /// subsequent dispatch re-renders.
    /// </summary>
    public Dictionary<string, Interaction> ClickHandlers = new Dictionary<string, Interaction>();

    /// <summary>
    /// The live render tree the session is building or has built. Macros that
    /// target rendered content (<c>(replace:)</c>, <c>(change:)</c>,
    /// <c>(click:)</c>, …) resolve against this rather than the current
    /// renderer's output, so a custom macro's body, whose own
    /// <see cref="IRenderOutput"/> is a sealed builder, still targets the
    /// passage's live tree. Null when there is no render tree (a plain
    /// <see cref="BufferedRenderOutput"/> in a standalone unit test).
    /// </summary>
    public RenderRoot LiveRoot;

    /// <summary>
    /// True while the passage itself renders, startup and header passages
    /// included, and false for clicks, live hooks and anything else after it.
    /// Reference renders a passage detached from the page, and while it is, a
    /// revision only reaches targets before its own hook.
    /// </summary>
    internal bool RenderingPassage;

    /// <summary>
    /// Resolves the render tree that tree-targeting macros (<c>(replace:)</c>,
    /// <c>(change:)</c>, <c>(click:)</c>, …) operate on: the session's
    /// <see cref="LiveRoot"/> if set, otherwise the root of
    /// <paramref name="output"/> when it is itself a
    /// <see cref="RenderTreeBuilder"/>. Preferring <see cref="LiveRoot"/> lets a
    /// custom macro's body (whose own output is a sealed builder) still target
    /// the passage's live tree. Null-safe in <paramref name="ctx"/> so a
    /// pure revision changer may pass a null context; returns null when there
    /// is no tree to target (a plain buffer). Centralized here so every
    /// tree-targeting path shares one rule.
    /// </summary>
    public static RenderRoot ResolveLiveRoot(MacroContext ctx, IRenderOutput output)
      => ctx?.LiveRoot ?? (output as RenderTreeBuilder)?.Root;

    /// <summary>
    /// Counter for generating fresh <see cref="InteractiveRegion"/> ids
    /// (rendered as <c>"r-N"</c>). <see cref="StorySession"/> seeds it from a
    /// session-wide counter and takes the advanced value back after each render
    /// and dispatch, so ids never repeat within a session.
    /// </summary>
    public int NextRegionIndex;

    /// <summary>
    /// Number of nested renders currently on the stack: <c>(display:)</c> calls
    /// and printed strings rendered as markup, both managed by
    /// <see cref="EnterNestedRender"/>. Bounds runaway recursion from a passage
    /// that displays itself or a variable that prints itself. Lives here so
    /// the count survives across the fresh <see cref="BodyRenderer"/> each
    /// nested render creates.
    /// </summary>
    public int DisplayDepth;

    /// <summary>The nesting ceiling used when no session has wired <see cref="MaxRenderDepth"/>.</summary>
    internal const int DefaultMaxRenderDepth = 20;

    /// <summary>
    /// The current nesting ceiling. <see cref="StorySession"/> wires this to
    /// <see cref="StorySession.MaxDisplayDepth"/>; null in standalone renders,
    /// which use <see cref="DefaultMaxRenderDepth"/>.
    /// </summary>
    public Func<int> MaxRenderDepth;

    /// <summary>
    /// The most nested-render work one render or dispatch may do, measured in
    /// characters of expanded source plus <see cref="NestedRenderOverhead"/>
    /// per render. A depth limit alone can't stop a passage that displays
    /// itself twice, because the work doubles at every level. Four million
    /// is far beyond any real page and keeps that worst case to a fraction of
    /// a second.
    /// </summary>
    internal const int NestedRenderBudget = 4000000;

    /// <summary>The fixed cost of one nested render, so that tiny passages can't recurse almost for free.</summary>
    internal const int NestedRenderOverhead = 256;

    /// <summary>What one pass of a <c>(for:)</c> loop costs. A render can make a quarter of a million of them, which covers one loop over the longest <c>(range:)</c>.</summary>
    internal const int LoopIterationCost = 16;

    /// <summary>Budget spent so far. <see cref="StorySession"/> resets it at the start of each dispatch; each render has a fresh context.</summary>
    internal int NestedRenderCost;

    /// <summary>
    /// The most hooks and nested renders that may be open at once. Each level
    /// costs real call stack, and a stack overflow kills the host process with
    /// no chance to report it. One passage can nest 128 hooks, so a recursive
    /// display or print would otherwise multiply that by its own depth. At
    /// this limit the worst case, with a macro attached to every hook and the
    /// parser running on top for a printed string, fits a 512 KB stack, the
    /// smallest default among common host threads.
    /// </summary>
    internal const int MaxRenderNesting = 128;

    /// <summary>Hooks and nested renders currently open, compared against <see cref="MaxRenderNesting"/>.</summary>
    internal int RenderNesting;

    /// <summary>
    /// Admits one nested render of <paramref name="sourceLength"/> characters,
    /// or says why it can't run. On <see cref="NestedRenderRefusal.None"/> the
    /// caller must pair this with <see cref="ExitNestedRender"/>.
    /// </summary>
    internal NestedRenderRefusal EnterNestedRender(int sourceLength)
    {
      int maxDepth = MaxRenderDepth != null ? MaxRenderDepth() : DefaultMaxRenderDepth;
      if (DisplayDepth >= maxDepth || RenderNesting >= MaxRenderNesting) return NestedRenderRefusal.TooDeep;

      // Compared by subtraction so a huge source length can't overflow.
      int remaining = NestedRenderBudget - NestedRenderCost;
      if (sourceLength > remaining - NestedRenderOverhead) return NestedRenderRefusal.OverBudget;

      NestedRenderCost += sourceLength + NestedRenderOverhead;
      DisplayDepth++;
      RenderNesting++;
      return NestedRenderRefusal.None;
    }

    /// <summary>
    /// Admits a custom macro's body of <paramref name="sourceLength"/> characters.
    /// It counts toward <see cref="MaxRenderNesting"/> and the nested-render
    /// budget but not <see cref="MaxRenderDepth"/>, which limits displays and
    /// printed markup to 20 levels where real Harlowe runs custom macros
    /// hundreds deep. On <see cref="NestedRenderRefusal.None"/> pair with
    /// <see cref="ExitCustomMacro"/>.
    /// </summary>
    internal NestedRenderRefusal EnterCustomMacro(int sourceLength)
    {
      if (RenderNesting >= MaxRenderNesting) return NestedRenderRefusal.TooDeep;
      int remaining = NestedRenderBudget - NestedRenderCost;
      if (sourceLength > remaining - NestedRenderOverhead) return NestedRenderRefusal.OverBudget;
      NestedRenderCost += sourceLength + NestedRenderOverhead;
      RenderNesting++;
      return NestedRenderRefusal.None;
    }

    /// <summary>Closes a body admitted by <see cref="EnterCustomMacro"/>.</summary>
    internal void ExitCustomMacro() => RenderNesting--;

    /// <summary>
    /// Charges <paramref name="cost"/> units, such as the size of one
    /// revision target's rendering (see <see cref="Rendering.RenderNodes.SpliceCost"/>),
    /// to the same budget, or returns false when it doesn't fit. Without this, a passage that displays
    /// itself inside an <c>(append:)</c> stays within the render count while
    /// its tree grows exponentially.
    /// </summary>
    internal bool TrySpendOnSplice(long cost)
    {
      if (cost > NestedRenderBudget - NestedRenderCost) return false;
      NestedRenderCost += (int)cost;
      return true;
    }

    /// <summary>How much of <see cref="NestedRenderBudget"/> this render has left.</summary>
    internal int RemainingRenderBudget => NestedRenderBudget - NestedRenderCost;

    /// <summary>Charges work that has already been done, up to what's left of the budget.</summary>
    internal void SpendUpTo(long cost)
      => NestedRenderCost += (int)Math.Min(cost, RemainingRenderBudget);

    /// <summary>The in-prose error for a render that has used up <see cref="NestedRenderBudget"/> or <see cref="TargetWalkBudget"/>.</summary>
    internal const string OverBudgetMessage = "this render has displayed or printed too much nested content";

    /// <summary>
    /// The most page-walking one render or dispatch may do to resolve macro
    /// targets, in characters of text plus <see cref="TargetWalkNodeCost"/> per
    /// node. Every <c>(replace:)</c>, <c>(enchant:)</c> or <c>(click:)</c>
    /// searches the whole page, and a passage that displays itself can run
    /// thousands of them over a page that keeps growing. This still allows
    /// hundreds of walks of a very large page.
    /// </summary>
    internal const long TargetWalkBudget = 100000000;

    /// <summary>What visiting one render node costs, since it's slower than scanning one character.</summary>
    internal const int TargetWalkNodeCost = 8;

    /// <summary>Walk budget spent so far in this render or dispatch.</summary>
    internal long TargetWalkCost;

    /// <summary>How many times a line or matched text has gathered several nodes, or an enchantment's error has taken one's place. Either can take a hook into or out of a <c>{…}</c> span, and change which characters come before one.</summary>
    internal int LinesMoved;

    /// <summary>What the <c>(change:)</c>s run in this render still have to style, or null when none has run.</summary>
    internal LaterChanges LaterChanges;

    /// <summary>Styles what was written after the <c>(change:)</c>s that reach it, as the render ends.</summary>
    internal void FinishChanges()
    {
      var changes = LaterChanges;
      LaterChanges = null;
      changes?.Apply(this);
      var checks = _atRenderEnd;
      _atRenderEnd = null;
      for (int i = 0; checks != null && i < checks.Count; i++) checks[i]();
    }

    private Rendering.RenderErrorNode _targetWalkRefusal;

    /// <summary>
    /// How deeply the page may nest before targeting macros stop adding to it.
    /// Each <c>(enchant:)</c>, <c>(change:)</c> or <c>(click:)</c> wraps its
    /// targets in a new layer and every later walk recurses through those
    /// layers, so enough of them would overflow the host's stack. Far deeper
    /// than any real page.
    /// </summary>
    internal const int MaxTargetedTreeDepth = 512;

    /// <summary>
    /// Charges one walk of <paramref name="root"/>, or returns false once the
    /// budget is used up or the page is at <see cref="MaxTargetedTreeDepth"/>.
    /// Measuring is bounded by both, because a refused macro adds nothing.
    /// <c>?page</c> is measured too even though finding it is instant, since
    /// wrapping the whole page is the easiest way to add depth. With
    /// <paramref name="also"/>, it's another tree in the same search as the last one,
    /// and it's <paramref name="above"/> levels down when it isn't a whole page.
    /// </summary>
    internal bool TrySpendOnTargetWalk(Rendering.RenderNode root, bool also = false, int above = 0)
    {
      if (TargetWalkCost >= TargetWalkBudget) return false;
      int height = 0;
      long cost = Rendering.RenderNodes.WalkCost(root, 0, ref height);
      _lastTargetWalkCost = also ? _lastTargetWalkCost + cost : cost;
      TargetWalkCost += cost;
      return height + above < MaxTargetedTreeDepth;
    }

    private long _lastTargetWalkCost;

    /// <summary>Charges <paramref name="count"/> more walks like the last one, for a hook name that takes several.</summary>
    internal void SpendOnMoreTargetWalks(int count) => TargetWalkCost += count * _lastTargetWalkCost;

    /// <summary>Shows the budget error once at the end of the page, for a pass with no position of its own to report at.</summary>
    internal void ShowTargetWalkRefusal(Rendering.IRenderContainer root)
    {
      if (_targetWalkRefusal != null) return;
      _targetWalkRefusal = new Rendering.RenderErrorNode { Message = OverBudgetMessage };
      root.Children.Add(_targetWalkRefusal);
      PageChanged = true;
    }

    /// <summary>Gives a dispatch a fresh walk budget and clears the last refusal's error, which the passes show again if it still applies.</summary>
    internal void ResetTargetWalk(Rendering.IRenderContainer root)
    {
      TargetWalkCost = 0;
      if (_targetWalkRefusal == null) return;
      Rendering.RenderNodes.RemoveDescendant(root, _targetWalkRefusal);
      _targetWalkRefusal = null;
      PageChanged = true;
    }

    /// <summary>Closes a render admitted by <see cref="EnterNestedRender"/>.</summary>
    internal void ExitNestedRender()
    {
      DisplayDepth--;
      RenderNesting--;
    }

    /// <summary>
    /// Set once a <c>{…}</c> span has rendered, so
    /// <see cref="StorySession"/> only runs
    /// <see cref="Rendering.WhitespaceCollapser"/> on passages that need it.
    /// </summary>
    internal bool UsesCollapsedWhitespace;

    /// <summary>
    /// True while a built-in command written inside a collapsing span, a <c>{…}</c>
    /// or a command with <c>(collapse:)</c> attached, runs its macro. A passage it
    /// displays into its own output is written there, so it starts inside the
    /// span: a hook in it collapses where it lands, and what it prints keeps its
    /// whitespace, as reference's <c>collapse()</c> keeps an inner
    /// <c>&lt;tw-expression&gt;</c>'s. The displayed passage clears it for anything
    /// it runs itself.
    /// </summary>
    internal bool RendersInsideCollapse;

    /// <summary>With <see cref="RendersInsideCollapse"/>: the displayed passage is printed output, which keeps its whitespace, rather than a collapsing command's own.</summary>
    internal bool RendersInPrintedOutput;

    /// <summary>
    /// Set once the passage has rendered and had its whole-page collapse, for
    /// the clicks and live ticks that render on the same context afterwards.
    /// Each of those renders collapses on its own as it finishes, as reference's
    /// <c>Section.execute</c> does, and the rest of the page is left as it is.
    /// </summary>
    internal bool CollapseEachRender;

    /// <summary>Sets <see cref="PendingGoto"/>, with the passage transitions attached to the command: the session goes there once the render halts.</summary>
    public void RequestGoto(string passageName)
    {
      PendingGoto = passageName;
      PendingIsRedirect = false;
      PendingMove = AttachedMove;
    }

    /// <summary>Sets <see cref="PendingUndo"/>, with the passage transitions attached to the command: the session undoes the turn once the render halts.</summary>
    public void RequestUndo()
    {
      PendingUndo = true;
      PendingMove = AttachedMove;
    }

    /// <summary>Pull and consume the next unique region id for an interactive wrap. Format <c>"r-N"</c>.</summary>
    public string AllocateRegionId() => "r-" + NextRegionIndex++;

    /// <summary>
    /// Snapshot the session-owned mutable state that a pass-time expression
    /// evaluation must not leak — pending navigation
    /// (<see cref="PendingGoto"/>/<see cref="PendingUndo"/>/<see cref="PendingLoad"/>), the persistent
    /// <see cref="Enchantments"/>/<see cref="Interactions"/> registration lists,
    /// and the <see cref="Rng"/> stream position — and restore it on dispose.
    /// Used to sandbox <c>via</c>-lambda evaluation inside
    /// <see cref="EnchantmentPass"/>: a lambda's only job is to produce a
    /// changer, but our evaluator runs command macros in expression position
    /// (a documented divergence), so a clause reaching a <c>(goto:)</c>,
    /// <c>(enchant:)</c>, or <c>(random:)</c> would otherwise clobber a queued
    /// navigation, grow the very list the pass is iterating, or desync the
    /// reproducible RNG the save model records. The variable store is
    /// deliberately not snapshotted — a per-match deep copy would be a hot-path
    /// cost, and a <c>(set:)</c> reached this way already surfaces as a "not a
    /// changer" error.
    /// </summary>
    public IDisposable PushSideEffectGuard() => new SideEffectGuard(this);

    private sealed class SideEffectGuard : IDisposable
    {
      private readonly MacroContext _ctx;
      private readonly string _pendingGoto;
      private readonly bool _pendingIsRedirect;
      private readonly bool _pendingUndo;
      private readonly bool _pendingRestart;
      private readonly PassageMove _pendingMove;
      private readonly Saving.DeserialiseResult _pendingLoad;
      private readonly int _enchantments;
      private readonly int _interactions;
      private readonly bool _hasRng;
      private readonly string _seed;
      private readonly int _seedIter;

      public SideEffectGuard(MacroContext ctx)
      {
        _ctx = ctx;
        ctx._guards++;
        _pendingGoto = ctx.PendingGoto;
        _pendingIsRedirect = ctx.PendingIsRedirect;
        _pendingUndo = ctx.PendingUndo;
        _pendingRestart = ctx.PendingRestart;
        _pendingMove = ctx.PendingMove;
        _pendingLoad = ctx.PendingLoad;
        _enchantments = ctx.Enchantments?.Count ?? 0;
        _interactions = ctx.Interactions?.Count ?? 0;
        _hasRng = ctx.Rng != null;
        _seed = _hasRng ? ctx.Rng.Seed : null;
        _seedIter = _hasRng ? ctx.Rng.SeedIter : 0;
      }

      public void Dispose()
      {
        _ctx._guards--;
        _ctx.PendingGoto = _pendingGoto;
        _ctx.PendingIsRedirect = _pendingIsRedirect;
        _ctx.PendingUndo = _pendingUndo;
        _ctx.PendingRestart = _pendingRestart;
        _ctx.PendingMove = _pendingMove;
        _ctx.PendingLoad = _pendingLoad;
        Truncate(_ctx.Enchantments, _enchantments);
        Truncate(_ctx.Interactions, _interactions);
        // Restore the stream position only when a draw actually advanced it —
        // SetSeed re-derives the generator state in O(1) from (seed, iter).
        if (_hasRng && _ctx.Rng != null
            && (_ctx.Rng.Seed != _seed || _ctx.Rng.SeedIter != _seedIter))
          _ctx.Rng.SetSeed(_seed, _seedIter);
      }

      private static void Truncate<T>(List<T> list, int count)
      {
        if (list != null && list.Count > count) list.RemoveRange(count, list.Count - count);
      }
    }
  }

  /// <summary>One running custom macro: reference's stack frame with an <c>output</c> function.</summary>
  internal sealed class CustomMacroFrame
  {
    /// <summary>What <c>(output:)</c>, <c>(output-data:)</c> or <c>(error:)</c> produced.</summary>
    public HarloweValue Output;

    /// <summary>True once one of those has run, which stops the rest of the body.</summary>
    public bool Done;
  }

  /// <summary>Why <see cref="MacroContext.EnterNestedRender"/> turned a nested render away.</summary>
  internal enum NestedRenderRefusal
  {
    /// <summary>The render may proceed.</summary>
    None,

    /// <summary>Nesting has reached <see cref="MacroContext.MaxRenderDepth"/>.</summary>
    TooDeep,

    /// <summary>This render or dispatch has used up <see cref="MacroContext.NestedRenderBudget"/>.</summary>
    OverBudget,
  }
}
