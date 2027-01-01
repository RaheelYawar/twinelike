using System;
using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The macros a game gives its stories, such as <c>(play-sound: "bell")</c>,
  /// <c>(has-item: "rope")</c> or <c>(wave: 3)[text]</c>. Set it on
  /// <see cref="StorySession.HostMacros"/>, before the first render and before
  /// loading a save. Several sessions can share one.
  ///
  /// <para>They come in Harlowe's own three kinds: a value macro works
  /// something out, a command does something where it appears in the prose, and
  /// a changer alters the hook it's attached to. Story authors can use each
  /// wherever they can use Harlowe's: a command can sit in a link's hook or be
  /// kept in a variable, and a changer can be added to others or given to
  /// <c>(enchant:)</c>.</para>
  ///
  /// <para>Each is added with the values it takes, as Harlowe datatypes:
  /// <c>"str, num?"</c> is a string and then a number that may be left out, and
  /// <c>"...str"</c>, last in the list, is any number of strings. A call with
  /// other values is an error in the prose, so your code only gets values it
  /// can use.</para>
  ///
  /// <para>After a dialog, such as <c>(prompt:)</c>, the session plays the turn
  /// again from its start to carry on from there. Your code isn't called again for
  /// what it has already done: the story gets what it gave the first time.</para>
  ///
  /// <para>An exception your code throws isn't caught: it comes out of the
  /// session method that was running, with the page half made. To report a
  /// story's mistake, return <see cref="HarloweValue.OfError"/>.</para>
  /// </summary>
  public sealed class HostMacros
  {
    private readonly Dictionary<string, HostMacro> _macros = new Dictionary<string, HostMacro>();

    /// <summary>
    /// Adds a macro that gives a value, as <c>(random:)</c> does. It runs
    /// wherever a story uses it, which can be many times over in a lambda, so it
    /// should only read the game's state, and leave changing it to a command.
    /// </summary>
    /// <exception cref="ArgumentException">The name is taken or isn't one a story can call, or <paramref name="values"/> isn't a list of datatypes.</exception>
    public void AddValue(string name, string values, Func<MacroCall, HarloweValue> run)
      => Add(new HostMacro(HostMacroKind.Value, name, values, run ?? throw new ArgumentNullException(nameof(run))));

    /// <summary>
    /// Adds a command, which runs each time it appears in the prose, and not
    /// when it's only stored in a variable. What it returns is printed as
    /// <c>(print:)</c> would, and null prints nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The name is taken or isn't one a story can call, or <paramref name="values"/> isn't a list of datatypes.</exception>
    public void AddCommand(string name, string values, Func<MacroCall, HarloweValue> run)
      => Add(new HostMacro(HostMacroKind.Command, name, values, run ?? throw new ArgumentNullException(nameof(run))));

    /// <summary>Adds a command that prints nothing. See <see cref="AddCommand(string, string, Func{MacroCall, HarloweValue})"/>.</summary>
    /// <exception cref="ArgumentException">The name is taken or isn't one a story can call, or <paramref name="values"/> isn't a list of datatypes.</exception>
    public void AddCommand(string name, string values, Action<MacroCall> run)
    {
      if (run == null) throw new ArgumentNullException(nameof(run));
      Add(new HostMacro(HostMacroKind.Command, name, values, call =>
      {
        run(call);
        return null;
      }));
    }

    /// <summary>
    /// Adds a changer that marks its hook for the game to draw, such as a text
    /// effect Harlowe doesn't have. It has no code: the hook's
    /// <see cref="StyleSpec.HostStyles"/> gets the macro's name and values.
    /// A <c>(text-style: "none")</c> added after it takes it off, as it does
    /// Harlowe's own styles.
    /// </summary>
    /// <exception cref="ArgumentException">The name is taken or isn't one a story can call, or <paramref name="values"/> isn't a list of datatypes.</exception>
    public void AddChanger(string name, string values)
      => Add(new HostMacro(HostMacroKind.Changer, name, values, null));

    private void Add(HostMacro macro)
    {
      string key = MacroNames.Normalize(macro.Name);
      if (Macros.StandardMacros.Includes(key))
        throw new ArgumentException($"({macro.Name}:) is one of Harlowe's own macros.", "name");
      if (_macros.ContainsKey(key))
        throw new ArgumentException($"({macro.Name}:) has already been added.", "name");
      _macros[key] = macro;
    }

    internal bool TryGet(string normalizedName, out HostMacro macro) => _macros.TryGetValue(normalizedName, out macro);
  }

  internal enum HostMacroKind
  {
    Value,
    Command,
    Changer,
  }

  /// <summary>One of a game's macros: its kind, the values it takes, and its code.</summary>
  internal sealed class HostMacro : IMacro
  {
    public readonly HostMacroKind Kind;

    private readonly Func<MacroCall, HarloweValue> _run;
    private readonly List<DatatypeValue> _types = new List<DatatypeValue>();

    public string Name { get; }
    public int MinArgs { get; }
    public int MaxArgs { get; }

    public HostMacro(HostMacroKind kind, string name, string values, Func<MacroCall, HarloweValue> run)
    {
      if (name == null) throw new ArgumentNullException(nameof(name));
      if (values == null) throw new ArgumentNullException(nameof(values));
      if (!MacroNames.IsCallable(name))
        throw new ArgumentException($"A story can't call a macro named '{name}': a name is letters, digits, '-' and '_', and doesn't start with '_'.", nameof(name));

      Kind = kind;
      Name = name;
      _run = run;
      if (values.Trim().Length == 0) return;

      string[] parts = values.Split(',');
      for (int i = 0; i < parts.Length; i++)
      {
        string type = parts[i].Trim();
        bool rest = type.StartsWith("...", StringComparison.Ordinal);
        bool optional = !rest && type.EndsWith("?", StringComparison.Ordinal);
        if (rest) type = type.Substring(3);
        if (optional) type = type.Substring(0, type.Length - 1);

        var datatype = DatatypeValue.FromLexeme(type)
          ?? throw new ArgumentException($"'{type}' isn't a Harlowe datatype, such as str, num, bool or any.", nameof(values));
        if (rest && i < parts.Length - 1)
          throw new ArgumentException($"'...{type}' has to come last.", nameof(values));
        if (!rest && !optional && MinArgs < i)
          throw new ArgumentException($"'{type}' can't come after a value that may be left out.", nameof(values));

        _types.Add(datatype);
        if (!rest && !optional) MinArgs++;
        MaxArgs = rest ? -1 : MaxArgs + 1;
      }
    }

    /// <summary>
    /// The error for the first value of the wrong type, or null. The number of
    /// values has been checked. Unlike <c>matches</c>, a datatype isn't a value
    /// of its own type: <c>(double: num)</c> is an error.
    /// </summary>
    public HarloweValue CheckTypes(List<HarloweValue> args)
    {
      for (int i = 0; i < args.Count; i++)
      {
        var type = _types[Math.Min(i, _types.Count - 1)];
        if (!type.IsTypeOf(args[i]))
          return HarloweValue.OfError(
            $"The ({Name}:) macro's {i + 1}{MacroRegistry.OrdinalSuffix(i + 1)} value is {args[i].ObjectName}, but should be {HarloweValue.OfDatatype(type).ObjectName}.");
      }
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (Kind == HostMacroKind.Changer)
      {
        var style = new StyleSpec();
        style.HostStyles.Add(new HostStyle(Name, args));
        return HarloweValue.OfChanger(Changer.FromStyle(style));
      }

      var result = Run(args, context);
      if (Kind == HostMacroKind.Command)
        return result == null || result.IsError ? result : new Macros.PrintMacro().Invoke(new List<HarloweValue> { result }, context);

      if (result == null) return HarloweValue.OfError($"The ({Name}:) macro didn't give a value.");
      // One the game made in code has no macro call to save it as.
      if (MacroCall.IsUnwritten(result))
        return HarloweValue.OfError($"The ({Name}:) macro gave a changer, which only HostMacros.AddChanger can make.");
      return result;
    }

    /// <summary>Runs the code of a value macro or a command, and returns what it gave before it's printed: null for nothing.</summary>
    internal HarloweValue Run(List<HarloweValue> args, MacroContext context)
    {
      // The game's code may keep or change the lists it's given.
      var values = new List<HarloweValue>(args.Count);
      for (int i = 0; i < args.Count; i++) values.Add(HarloweVariableStore.DeepCopyValue(args[i]));

      // A save holds the values a story worked out, never the calls that did,
      // so only a save that has been changed by hand gets here.
      if (context.IsRestoringSave) return HarloweValue.OfError($"A save can't run the ({Name}:) macro.");

      var call = new MacroCall(values, context, Kind == HostMacroKind.Command);
      if (context.Log == null) return Run(call);
      // Once the player has answered a dialog, the turn plays again up to there, which the game isn't asked to do.
      bool isNew = false;
      var done = context.Log.Recall(() =>
      {
        isNew = true;
        return new HostResult { Value = Run(call), Writes = call.Writes };
      });
      if (!isNew) call.WriteAgain(done.Writes);
      return HarloweVariableStore.DeepCopyValue(done.Value);
    }

    /// <summary>What one call did, for the next time the turn is played.</summary>
    private sealed class HostResult
    {
      public HarloweValue Value;
      public List<KeyValuePair<string, HarloweValue>> Writes;
    }

    private HarloweValue Run(MacroCall call)
    {
      HarloweValue result;
      try
      {
        result = HarloweVariableStore.DeepCopyValue(_run(call));
      }
      finally
      {
        call.End();
      }
      // The game's own error says more than the one SetVariable left.
      if (result != null && result.IsError) return result;
      return call.Refusal ?? result;
    }
  }

  /// <summary>
  /// One call of a game's macro, given to its code. It's only good until that
  /// code returns.
  /// </summary>
  public sealed class MacroCall
  {
    private readonly MacroContext _context;
    private readonly bool _isCommand;
    private bool _ended;

    internal MacroCall(List<HarloweValue> values, MacroContext context, bool isCommand)
    {
      _isCommand = isCommand;
      Values = values;
      _context = context;
    }

    /// <summary>The values the story gave, of the types the macro was added with. They're copies, so changing one doesn't change the story.</summary>
    public IReadOnlyList<HarloweValue> Values { get; }

    /// <summary>
    /// The session the story is running in, for reading its state. It refuses
    /// to move the story while a macro runs: do that after the render returns.
    /// </summary>
    public StorySession Session => _context.EvaluationContext as StorySession;

    /// <summary>
    /// True while a turn that has played before plays again: on the render after
    /// <see cref="StorySession.Undo"/>, <see cref="StorySession.Redo"/> or a
    /// load, or on a second <see cref="StorySession.Render"/>. What a click or
    /// a timed hook runs later is new, so it's false there.
    ///
    /// <para>Undo, redo and saves only look after the story's own variables, so
    /// what else a command does needs thought:</para>
    /// <list type="bullet">
    /// <item>State that should follow the story, such as an inventory, is best
    /// kept in a story variable: see <see cref="SetVariable"/>.</item>
    /// <item>Something that happens once, such as an achievement or a sound,
    /// can be skipped on a replay.</item>
    /// <item>Something that lasts, such as music, should start on a replay too,
    /// since a load may be the first the game hears of it.</item>
    /// <item>A value that may come out differently next time, such as who won a
    /// battle, can be put in <see cref="StorySession.TurnData"/> the first time,
    /// and read back from there on a replay.</item>
    /// </list>
    /// </summary>
    public bool IsReplay => _context.IsReplay;

    /// <summary>
    /// Sets a story variable, named with or without its <c>$</c>, as
    /// <c>(set:)</c> would, so undo and saves follow it. Returns false when the
    /// story can't hold it, such as a string for a variable that only takes
    /// numbers. The reason then shows in the prose in place of what the macro
    /// returns, unless that's an error of its own.
    /// </summary>
    /// <exception cref="InvalidOperationException">The macro isn't a command, or its code has already returned.</exception>
    public bool SetVariable(string name, HarloweValue value)
    {
      if (name == null) throw new ArgumentNullException(nameof(name));
      if (value == null) throw new ArgumentNullException(nameof(value));
      if (_ended) throw new InvalidOperationException("SetVariable only works while the macro runs.");
      if (!_isCommand) throw new InvalidOperationException("Only a command can set a variable, not a macro that gives a value.");

      if (name.Length > 0 && name[0] == '$') name = name.Substring(1);
      var error = !HarloweVariableStore.IsVariableName(name) ? HarloweValue.OfError($"'{name}' isn't a variable name.")
        : value.IsError ? value
        : IsUnwritten(value) ? HarloweValue.OfError("A game can only store a changer that the story made.")
        : ExpressionEvaluator.StoreVariable(_context.Store, name, false, HarloweVariableStore.DeepCopyValue(value), _context);
      if (error != null)
      {
        Refusal = Refusal ?? error;
        return false;
      }
      if (Writes == null) Writes = new List<KeyValuePair<string, HarloweValue>>();
      Writes.Add(new KeyValuePair<string, HarloweValue>(name, HarloweVariableStore.DeepCopyValue(value)));
      return true;
    }

    /// <summary>The variables it has set, in order. Null for none.</summary>
    internal List<KeyValuePair<string, HarloweValue>> Writes { get; private set; }

    /// <summary>Sets the variables an earlier call set.</summary>
    internal void WriteAgain(List<KeyValuePair<string, HarloweValue>> writes)
    {
      if (writes == null) return;
      for (int i = 0; i < writes.Count; i++)
        ExpressionEvaluator.StoreVariable(_context.Store, writes[i].Key, false, HarloweVariableStore.DeepCopyValue(writes[i].Value), _context);
    }

    /// <summary>True for a changer the game made in code, which no macro call would make again, so it can't be saved.</summary>
    internal static bool IsUnwritten(HarloweValue value)
      => value.Kind == HarloweValueKind.Changer && value.AsChanger.Calls == null && value.AsChanger.Source == null;

    /// <summary>The first error from <see cref="SetVariable"/>, or null.</summary>
    internal HarloweValue Refusal { get; private set; }

    internal void End() => _ended = true;
  }

  /// <summary>
  /// A hook's mark from one of the game's own changers, added with
  /// <see cref="HostMacros.AddChanger"/>: <c>(wave: 3)</c> gives a name of
  /// <c>wave</c> and the value 3. Immutable, with value equality.
  /// </summary>
  public sealed class HostStyle
  {
    /// <summary>The macro's name, spelled as it was added.</summary>
    public readonly string Name;

    /// <summary>The values the story gave, of the types the macro was added with.</summary>
    public readonly IReadOnlyList<HarloweValue> Values;

    /// <summary>Takes a copy of <paramref name="values"/>.</summary>
    public HostStyle(string name, IReadOnlyList<HarloweValue> values)
    {
      Name = name ?? throw new ArgumentNullException(nameof(name));
      if (values == null) throw new ArgumentNullException(nameof(values));
      var copy = new HarloweValue[values.Count];
      for (int i = 0; i < copy.Length; i++) copy[i] = HarloweVariableStore.DeepCopyValue(values[i]);
      Values = Array.AsReadOnly(copy);
    }

    /// <summary>This mark for the game to draw with. Lists and maps can be changed, so it gets its own, and the changer a story has stored keeps what it was given.</summary>
    internal HostStyle Copy()
    {
      for (int i = 0; i < Values.Count; i++)
      {
        var kind = Values[i].Kind;
        if (kind == HarloweValueKind.Array || kind == HarloweValueKind.Datamap || kind == HarloweValueKind.Dataset)
          return new HostStyle(Name, Values);
      }
      return this;
    }

    public override bool Equals(object obj)
    {
      if (!(obj is HostStyle other) || Name != other.Name || Values.Count != other.Values.Count) return false;
      for (int i = 0; i < Values.Count; i++)
        if (!Values[i].Equals(other.Values[i])) return false;
      return true;
    }

    public override int GetHashCode()
    {
      int h = Name.GetHashCode();
      for (int i = 0; i < Values.Count; i++) h = (h * 397) ^ Values[i].GetHashCode();
      return h;
    }
  }
}
