using System;
using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// What has happened in the present turn, from the outside: what the player did,
  /// when, and what the game's own macros and its storage gave. Rendering the turn
  /// from its start with the same log comes out the same, which is how the story
  /// carries on after a dialog: <see cref="StorySession"/> renders in one call, so
  /// it can't wait in the middle of one for the answer.
  /// </summary>
  internal sealed class TurnLog
  {
    /// <summary>The most entries kept. A page with a timed hook that renders on every frame makes one each time.</summary>
    internal const int MaxEntries = 1000000;

    /// <summary>The most rendering the log may stand for, in the units of <see cref="MacroContext.NestedRenderBudget"/>, since an answer does it all again.</summary>
    internal const long MaxWork = 250L * MacroContext.NestedRenderBudget;

    private readonly List<object> _entries = new List<object>();
    private int _next;
    private long _work;
    private LogMark _idleStart;
    private int _idleEnd;

    /// <summary>The turn as it was before its first render. Null when nothing has rendered since the turn was entered.</summary>
    public TurnStart Start { get; private set; }

    /// <summary>True once the turn is too long to play again. It then has no entries, and dialogs can't open.</summary>
    public bool IsFull { get; private set; }

    /// <summary>True while the turn is being played again and there's more of it to come.</summary>
    public bool HasMore => _next < _entries.Count;

    /// <summary>Starts a new log at <paramref name="start"/>.</summary>
    public void Begin(TurnStart start)
    {
      _entries.Clear();
      _next = 0;
      _work = 0;
      _idleEnd = -1;
      IsFull = false;
      Start = start;
    }

    /// <summary>Goes back to the start, to play the turn again.</summary>
    public void Rewind()
    {
      _next = 0;
      _work = 0;
    }

    /// <summary>Notes what's happening now, which isn't noted again while the turn is played again. An answer to a dialog never finds the log full, or the dialog could never close.</summary>
    public void Add(object entry)
    {
      if (IsFull) return;
      if ((_entries.Count >= MaxEntries || _work > MaxWork) && !(entry is DialogEvent))
      {
        _entries.Clear();
        _next = 0;
        IsFull = true;
        return;
      }
      _entries.Add(entry);
      _next = _entries.Count;
    }

    /// <summary>Where the log ends now.</summary>
    public LogMark Mark() => new LogMark { Entries = _entries.Count, Work = _work };

    /// <summary>
    /// What was noted since <paramref name="mark"/> was a frame that changed
    /// nothing, so it takes the place of another such frame right before it. An
    /// <c>(event:)</c> hook is checked every frame, and can wait for hours.
    /// </summary>
    public void WasIdle(LogMark mark)
    {
      if (IsFull || HasMore || mark.Entries > _entries.Count) return;
      if (_idleEnd == mark.Entries)
      {
        _entries.RemoveRange(_idleStart.Entries, mark.Entries - _idleStart.Entries);
        _next = _entries.Count;
        _work -= mark.Work - _idleStart.Work;
      }
      else _idleStart = mark;
      _idleEnd = _entries.Count;
    }

    /// <summary>Notes how much the turn has rendered since the last time this was called.</summary>
    public void Spend(int cost) => _work += cost;

    /// <summary>
    /// The next entry while the turn is played again, or null when it's all been
    /// played. Should the story have taken another way this time, which only a
    /// change from outside the session can cause, the rest is dropped.
    /// </summary>
    public T Next<T>() where T : class
    {
      if (!HasMore) return null;
      if (_entries[_next] is T entry)
      {
        _next++;
        return entry;
      }
      _entries.RemoveRange(_next, _entries.Count - _next);
      return null;
    }

    /// <summary>What <paramref name="ask"/> gave when this was first played, or what it gives now. Nothing outside the story is asked twice.</summary>
    public T Recall<T>(Func<T> ask)
    {
      var known = Next<Recalled<T>>();
      if (known != null) return known.Value;
      // A game's macro can set a variable that a meter follows, whose label asks for
      // more. The next time, the variable is set after the macro's place is passed.
      var asked = new Recalled<T>();
      Add(asked);
      asked.Value = ask();
      return asked.Value;
    }

    private sealed class Recalled<T>
    {
      public T Value;
    }
  }

  /// <summary>A place in a <see cref="TurnLog"/>, and the work noted up to it.</summary>
  internal struct LogMark
  {
    public int Entries;
    public long Work;
  }

  /// <summary>What a host can set on a session that changes what story code does.</summary>
  internal sealed class HostSettings
  {
    public readonly bool DebugMode;
    public readonly int MaxDisplayDepth;
    public readonly string PageUrl;
    public readonly FullscreenState Fullscreen;

    public HostSettings(bool debugMode, int maxDisplayDepth, string pageUrl, FullscreenState fullscreen)
    {
      DebugMode = debugMode;
      MaxDisplayDepth = maxDisplayDepth;
      PageUrl = pageUrl;
      Fullscreen = fullscreen;
    }
  }

  /// <summary>Something that happened on the page: a click, the use of a control, or a tick in which a timed hook rendered.</summary>
  internal sealed class PageEvent
  {
    /// <summary>The session's clock at the time.</summary>
    public double ClockMs;

    /// <summary>The host's settings at the time.</summary>
    public HostSettings Settings;

    /// <summary>What happened, or null for a tick.</summary>
    public Func<RenderResult> Play;

    /// <summary>The places in the list of the timed hooks that rendered, or had their condition checked, in a tick. One list serves all ticks alike, because there can be one every frame.</summary>
    public List<int> Due;
  }

  /// <summary>Something that happened in a dialog.</summary>
  internal sealed class DialogEvent
  {
    public double ClockMs;
    public HostSettings Settings;

    /// <summary>What happened to the message, or null for an <see cref="Answer"/>.</summary>
    public Action<PageDialog> Play;

    public DialogAnswer Answer;

    /// <summary>What was in the dialog's text field at the time.</summary>
    public string FieldText;

    // Ids given since are still out there, in the page and the dialog a host has drawn.
    public int NextRegionIndex;
    public long LastTransitionId;

    /// <summary>Each of the page's timed hooks. Frames in which none rendered aren't in the log.</summary>
    public LiveHookState[] LiveHooks;
  }

  /// <summary>How far a <see cref="LiveHook"/> has counted.</summary>
  internal struct LiveHookState
  {
    public bool Started;
    public double Remaining;
    public double? After;

    public static LiveHookState[] Of(List<LiveHook> hooks)
    {
      var states = new LiveHookState[hooks.Count];
      for (int i = 0; i < states.Length; i++)
        states[i] = new LiveHookState { Started = hooks[i].Started, Remaining = hooks[i].Remaining, After = hooks[i].After };
      return states;
    }

    public static void Restore(LiveHookState[] states, List<LiveHook> hooks)
    {
      for (int i = 0; i < states.Length && i < hooks.Count; i++)
      {
        hooks[i].Started = states[i].Started;
        hooks[i].Remaining = states[i].Remaining;
        hooks[i].After = states[i].After;
      }
    }
  }

  /// <summary>Everything a render of a turn starts from, as it was when it began.</summary>
  internal sealed class TurnStart
  {
    /// <summary>A snapshot of the variables, or null when they're what the earlier turns left.</summary>
    public object Variables;

    public HostSettings Settings;
    public string Seed;
    public int SeedIter;
    public string Passage;
    public List<string> Visits;
    public int? ForgetVisits;
    public List<string> MockVisits;
    public double? MockTurns;
    public double ClockMs;
    public double PassageStartMs;
    public bool StartupHasRun;
    public bool LoadedGame;
    public bool LoadedInRender;
    public bool PlayedBefore;
    public int NextRegionIndex;
    public long LastTransitionId;
    public long CurrentRender;
  }
}
