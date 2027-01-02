using System;
using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  // Dialogs, which stop the story until the player answers. A render can't wait
  // for that, so it stops, and the answer plays the turn again from its start
  // with everything that happened in it, which is in the log, and goes on.
  public partial class StorySession
  {
    private readonly TurnLog _log = new TurnLog();

    // Set while RenderTurn starts from the log's start, rather than starting a new one.
    private bool _playingAgain;

    // How the story came to the page the host gets next, and whether it's another
    // one than the page it has. An answer carries on with the page it has.
    private PassageMove _move;
    private bool _arrived;

    /// <summary>The dialog waiting for an answer, or null.</summary>
    private PageDialog OpenDialog => _liveContext?.Dialog;

    /// <summary>Runs something a host asked for, and takes the turn back to its start if one of the game's macros throws.</summary>
    private RenderResult Guarded(string method, Func<RenderResult> run)
    {
      RefuseWhileRunning(method);
      _running = true;
      bool finished = false;
      try
      {
        var result = run();
        finished = true;
        return result;
      }
      finally
      {
        _running = false;
        if (!finished) RewindTurn();
      }
    }

    /// <summary>Notes something that's happening on the page, and runs it.</summary>
    private RenderResult Play(PageEvent happening)
    {
      happening.ClockMs = _clockMs;
      happening.Settings = _settings;
      _log.Add(happening);
      return PlayAgain(happening);
    }

    private RenderResult PlayAgain(PageEvent happened)
    {
      _settingsInForce = happened.Settings;
      return happened.Due != null ? RenderLiveHooks(happened.Due) : happened.Play();
    }

    private TurnStart StartOfTurn(bool isSecondRender, bool loadedInRender) => new TurnStart
    {
      Variables = isSecondRender ? _store.Snapshot() : null,
      Settings = _settingsInForce,
      Seed = _rng.Seed,
      SeedIter = _rng.SeedIter,
      Passage = _currentPassage,
      Visits = _present.Visits == null ? null : new List<string>(_present.Visits),
      ForgetVisits = _present.ForgetVisits,
      MockVisits = _present.MockVisits,
      MockTurns = _present.MockTurns,
      ClockMs = _clockMs,
      PassageStartMs = _passageStartMs,
      StartupHasRun = _startupHasRun,
      LoadedGame = _loadedGame,
      LoadedInRender = loadedInRender,
      PlayedBefore = _playedBefore,
      NextRegionIndex = _nextRegionIndex,
      LastTransitionId = _transitionIds.Last,
      CurrentRender = _transitionIds.CurrentRender,
    };

    /// <summary>Puts everything back to where the turn's first render started.</summary>
    private void ReturnTo(TurnStart start)
    {
      TakeBackForgetUndos();
      if (start.Variables != null) _store.Restore(start.Variables);
      else _store.ResetStoryVars(FlattenStore(), FlattenTypes());
      _settingsInForce = start.Settings;
      _rng.SetSeed(start.Seed, start.SeedIter);
      _currentPassage = start.Passage;
      _present.Visits = start.Visits == null ? null : new List<string>(start.Visits);
      _present.ForgetVisits = start.ForgetVisits;
      _present.MockVisits = start.MockVisits;
      _present.MockTurns = start.MockTurns;
      _clockMs = start.ClockMs;
      _passageStartMs = start.PassageStartMs;
      _startupHasRun = start.StartupHasRun;
      _loadedGame = start.LoadedGame;
      _playedBefore = start.PlayedBefore;
      _nextRegionIndex = start.NextRegionIndex;
      _transitionIds.Rewind(start.LastTransitionId, start.CurrentRender);
    }

    /// <summary>Carries on from the open dialog, in which <paramref name="happened"/> has just happened.</summary>
    private RenderResult CarryOn(DialogEvent happened)
    {
      int givenRegions = _nextRegionIndex;
      long givenTransitions = _transitionIds.Last;
      try
      {
        return PlayOn(happened);
      }
      finally
      {
        // Playing again gives the same ids again. Should a macro throw on the way, the ones a host has stay spent.
        _nextRegionIndex = Math.Max(_nextRegionIndex, givenRegions);
        _transitionIds.SkipTo(givenTransitions);
      }
    }

    private RenderResult PlayOn(DialogEvent happened)
    {
      happened.ClockMs = _clockMs;
      happened.Settings = _settings;
      happened.FieldText = OpenDialog.FieldText;
      happened.NextRegionIndex = _nextRegionIndex;
      happened.LastTransitionId = _transitionIds.Last;
      happened.LiveHooks = LiveHookState.Of(_liveContext.LiveHooks);
      _log.Add(happened);

      ReturnTo(_log.Start);
      _log.Rewind();
      _playingAgain = true;
      var result = RenderInternal(0);
      while (OpenDialog == null)
      {
        var next = _log.Next<PageEvent>();
        if (next == null) break;
        _clockMs = next.ClockMs;
        result = PlayAgain(next);
      }
      return result ?? BuildResultFromLiveTree(true);
    }

    /// <summary>
    /// Story code wants an answer. It comes from the log if the player has given
    /// it, after whatever they did in the dialog first. Otherwise the dialog is
    /// open now, and null makes the story stop where it is.
    /// </summary>
    private DialogAnswer ShowDialog(DialogRequest request, MacroContext context)
    {
      var dialog = new PageDialog(request, context, new RenderRoot { TransitionIds = _transitionIds });
      context.DialogRoots.Add(dialog.Root);
      context.RenderAside(null, () =>
      {
        var inner = request.Attached?.InnerEnchantments;
        long order = context.NextWrapOrders(inner?.Count ?? 0);
        var builder = new RenderTreeBuilder(dialog.Root, dialog.Root);
        bool styled = builder.PushStyles(request.Attached?.GetStyleLayers());
        BodyRenderer.RenderMessage(request.Message, builder, context, request.IsPlainText || request.Attached != null && request.Attached.IsVerbatim);
        if (styled) builder.PopStyle();
        builder.FinishBase();
        EnchantmentPass.AddInner(inner, dialog.Root, order, context);
        FinishDialog(dialog, context);
      });

      while (!context.NavigationHalt)
      {
        var happened = _log.Next<DialogEvent>();
        if (happened == null)
        {
          context.Dialog = dialog;
          context.LiveRoot.IsWaiting = true;
          return null;
        }

        // The host has everything up to here, so the page it gets next only
        // arrives if the story moves on after this.
        _move = null;
        _arrived = false;
        _clockMs = happened.ClockMs;
        bool windowChanged = _settingsInForce.Fullscreen != happened.Settings.Fullscreen;
        _settingsInForce = happened.Settings;
        context.NextRegionIndex = Math.Max(context.NextRegionIndex, happened.NextRegionIndex);
        _transitionIds.SkipTo(happened.LastTransitionId);
        LiveHookState.Restore(happened.LiveHooks, context.LiveHooks);
        _log.Spend(context.NestedRenderCost);
        context.NestedRenderCost = 0;
        context.FollowersTold = 0;
        context.ResetTargetWalk(context.LiveRoot);
        context.PlayerActed = true;
        dialog.FieldText = happened.FieldText;
        if (windowChanged) context.FullscreenChanged();

        if (happened.Answer != null)
        {
          context.DialogRoots.Remove(dialog.Root);
          context.Interactions.RemoveAll(dialog.Links.Contains);
          return happened.Answer;
        }
        context.RenderAside(null, () =>
        {
          happened.Play(dialog);
          FinishDialog(dialog, context);
        });
      }
      return null;
    }

    /// <summary>Makes the links in a dialog's message work, and styles its characters and lines, after it has rendered or changed.</summary>
    private static void FinishDialog(PageDialog dialog, MacroContext context)
    {
      if (context.NavigationHalt) return;
      if (context.UsesCollapsedWhitespace) WhitespaceCollapser.Apply(dialog.Root);
      var labels = InteractionPass.LabelsIn(dialog.Root);
      dialog.Links = context.Interactions.FindAll(link => link.LabelTarget && labels.Contains(link.RegionId));
      InteractionPass.Update(dialog.Root, dialog.Links, dialog.ClickHandlers, context);
      EnchantmentPass.UpdateDialog(dialog.Root, context);
    }

    /// <summary>A click while a dialog is open, which only does something on one of its buttons or in its message.</summary>
    private RenderResult DispatchInDialog(string regionId)
    {
      var dialog = OpenDialog;
      int button = regionId == null ? -1 : Array.IndexOf(dialog.ButtonIds, regionId);
      if (button >= 0)
        return CarryOn(new DialogEvent { Answer = new DialogAnswer { Button = button, Text = dialog.FieldText } });
      if (regionId == null || !dialog.ClickHandlers.ContainsKey(regionId) && ControlIn(dialog, regionId) == null)
        return BuildResultFromLiveTree(true);
      var context = _liveContext;
      return CarryOn(new DialogEvent { Play = again => ClickInDialog(again, regionId) });
    }

    private void ClickInDialog(PageDialog dialog, string regionId)
    {
      var context = _registry.Context;
      var control = ControlIn(dialog, regionId);
      if (control != null)
      {
        control.Activate();
        return;
      }
      if (!dialog.ClickHandlers.TryGetValue(regionId, out var fired) || fired.Inert) return;
      if (fired.Undo)
      {
        if (_past.Count == 0) return;
        context.RequestUndo();
        context.PendingMove = fired.Move;
      }
      else if (!RenderNodes.LabelHasError(dialog.Root, regionId))
      {
        Fire(fired, context, dialog.Root);
      }
    }

    /// <summary>The player used a control while a dialog is open: its text field, or one in its message.</summary>
    private RenderResult UseInDialog(string controlId, Func<PageControl, bool> use, string text)
    {
      var dialog = OpenDialog;
      if (controlId != null && controlId == dialog.FieldId)
      {
        if (text == null) return BuildResultFromLiveTree(true);
        dialog.FieldText = Macros.TextFieldMacro.Fitting(text, false);
        return dialog.FieldText == text ? null : BuildResultFromLiveTree(true);
      }
      if (controlId == null || ControlIn(dialog, controlId) == null) return BuildResultFromLiveTree(true);

      bool showsIt = false;
      var page = CarryOn(new DialogEvent
      {
        Play = again =>
        {
          var control = ControlIn(again, controlId);
          if (control == null) return;
          var context = _registry.Context;
          context.PageChanged = false;
          showsIt = use(control) && !context.PageChanged;
        }
      });
      return showsIt ? null : page;
    }

    private PageControl ControlIn(PageDialog dialog, string controlId)
      => _registry.Context.Controls.TryGetValue(controlId, out var control) && IsInReach(control, dialog.Root) ? control : null;

    /// <summary>
    /// The move to report after <paramref name="next"/>, made by a command in the
    /// page that's rendering. If a dialog has shown that page, it leaves as the
    /// command says. Otherwise nobody saw it, and the one before leaves instead.
    /// Null for a link's move, whose layer has the transitions.
    /// </summary>
    private PassageMove MoveOn(PassageMove next) => next == null || !_arrived ? next : PassageMove.Then(_move, next);

    /// <summary>The open dialog for a host, or null when it gets a page.</summary>
    private StoryDialog DialogFor(RenderResult page)
    {
      var dialog = OpenDialog;
      var buttons = dialog.Buttons();
      if ((OutputFeatures & OutputFeatures.Dialogs) != 0)
        return new StoryDialog(ResultFrom(dialog.Root, page.InPlace), dialog.Field, buttons);

      // A page of the same things: the message, the field, and the buttons as click regions.
      var flat = new BufferedRenderOutput();
      RenderTreeFlusher.Flush(dialog.Root, flat);
      IRenderOutput output = flat;
      if (dialog.Field != null)
      {
        output.Text("\n");
        ((IControlOutput)flat).BeginControl(dialog.Field);
        ((IControlOutput)flat).EndControl();
      }
      for (int i = 0; i < buttons.Length; i++)
      {
        output.Text(i == 0 ? "\n" : " ");
        output.BeginInteractive(new InteractiveRegion { Id = buttons[i].Id, Kind = InteractionKind.Click, IsLink = true });
        output.Text(buttons[i].Label);
        output.EndInteractive();
      }
      Fill(page, flat);
      return null;
    }
  }
}
