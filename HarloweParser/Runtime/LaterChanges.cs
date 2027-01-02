using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// What the <c>(change:)</c>s run so far in one render have yet to reach. By
  /// the time 3.3.9 runs the macros in a piece of source, the rest of it is on
  /// the page already, with its hooks still empty. So
  /// <c>(change: ?a, (bg: red))|a>[x]</c> styles the hook, and
  /// <c>(change: "x", (bg: red))x</c> the text, but nothing inside a later hook
  /// or printed by a later macro (measured).
  ///
  /// <para>
  /// Here later source isn't on the page yet, so each hook and text it writes is
  /// marked with the changes that reach it, and <see cref="Apply"/> styles those
  /// when the render ends. Null on <see cref="MacroContext.LaterChanges"/> until
  /// a <c>(change:)</c> runs.
  /// </para>
  /// </summary>
  internal sealed class LaterChanges
  {
    /// <summary>The changes that reach something: <see cref="From"/> and after, and before <see cref="To"/>, of those in <see cref="In"/>.</summary>
    internal sealed class Reach
    {
      public LaterChanges In;
      public int From, To;
    }

    private readonly RenderRoot _root;
    private readonly List<Enchantment> _run = new List<Enchantment>();
    private readonly HashSet<string> _hooks = new HashSet<string>();
    private bool _hasText;

    // The place after the last one that can match text.
    private int _afterText;
    private Reach _current;

    /// <summary>How many had run when the piece of source being rendered began. Those don't reach what's written in it.</summary>
    public int Before;

    public int Count => _run.Count;

    public LaterChanges(RenderRoot root)
    {
      _root = root;
      root.LaterChanges = this;
    }

    public void Add(Enchantment change)
    {
      _run.Add(change);
      if (change.Target == null || change.Target.HasSteps || change.Target.Sum != null) _afterText = _run.Count;
    }

    /// <summary>What reaches a hook or text written now, or null for nothing.</summary>
    private Reach Current
    {
      get
      {
        if (Before == _run.Count) return null;
        if (_current == null || _current.From != Before || _current.To != _run.Count)
          _current = new Reach { In = this, From = Before, To = _run.Count };
        return _current;
      }
    }

    /// <summary>What reaches a hook called <paramref name="name"/> that's written now.</summary>
    public Reach OfHook(string name)
    {
      var reach = Current;
      if (reach != null) _hooks.Add(MacroNames.Normalize(name));
      return reach;
    }

    /// <summary>What reaches text that's written now. Null when only hooks could be reached, which keeps the text in one node.</summary>
    public Reach OfText()
    {
      var reach = _afterText > Before ? Current : null;
      _hasText |= reach != null;
      return reach;
    }

    /// <summary>Styles what was written after the macros that change it, and was marked.</summary>
    public void Apply(MacroContext context)
    {
      _root.LaterChanges = null;
      for (int i = 0; i < _run.Count; i++)
      {
        var change = _run[i];
        var target = change.Target;
        bool mayMatch = target == null ? _hasText
          : target.HasSteps || target.Sum != null ? _hasText || _hooks.Count > 0
          : _hooks.Contains(MacroNames.Normalize(target.Name));
        int index = i;
        if (mayMatch) EnchantmentPass.Apply(_root, change, context, null, node => Reaches(node, index));
      }
    }

    private bool Reaches(RenderNode node, int change)
    {
      // A match in the text is wrapped for now, and has the marks inside.
      while (node is RenderHookNode wrap && wrap.IsMatch) node = wrap.Children.Count > 0 ? wrap.Children[0] : null;
      var reach = node is RenderHookNode hook ? hook.Later : (node as RenderTextNode)?.Later;
      return reach != null && ReferenceEquals(reach.In, this) && reach.From <= change && change < reach.To;
    }
  }
}
