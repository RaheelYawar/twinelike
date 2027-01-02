using System.Collections.Generic;
using Harlowe.Ast.Body;
using Harlowe.Ast.Expression;
using Harlowe.Runtime.Macros;

namespace Harlowe.Runtime
{
  /// <summary>
  /// What the story's passages say about themselves with <c>(storylet:)</c>,
  /// <c>(urgency:)</c>, <c>(exclusivity:)</c> and <c>(metadata:)</c>, which
  /// <c>(passage:)</c> and the storylet macros read. They run once, before the
  /// story starts, when every variable is unset (<c>loadMetadata</c> in
  /// reference's <c>ts/passages.ts</c>).
  /// </summary>
  internal sealed class PassageMetadata
  {
    /// <summary>What a storylet's condition is called in the errors for what it can't use.</summary>
    internal const string StoryletPlace = "a (storylet:) macro";

    private static readonly List<KeyValuePair<DataName, HarloweValue>> None = new List<KeyValuePair<DataName, HarloweValue>>();

    private readonly Dictionary<HarlowePassage, List<KeyValuePair<DataName, HarloweValue>>> _of = new Dictionary<HarlowePassage, List<KeyValuePair<DataName, HarloweValue>>>();

    private readonly List<KeyValuePair<HarlowePassage, PassageBody>> _readFrom = new List<KeyValuePair<HarlowePassage, PassageBody>>();

    /// <summary>What went wrong, each naming its passage. Reference lists them in a dialog as the story starts.</summary>
    public readonly List<string> Errors = new List<string>();

    /// <summary>A passage's data names and values, in the order they were added. Never null.</summary>
    public List<KeyValuePair<DataName, HarloweValue>> Of(HarlowePassage passage) => _of.TryGetValue(passage, out var found) ? found : None;

    /// <summary>Whether these are still the passages it was read from, which a host can change while the story runs.</summary>
    public bool IsOf(IEnumerable<HarlowePassage> passages)
    {
      int at = 0;
      foreach (var passage in passages)
      {
        if (at == _readFrom.Count || _readFrom[at].Key != passage || _readFrom[at].Value != passage.Ast) return false;
        at++;
      }
      return at == _readFrom.Count;
    }

    /// <summary>
    /// Runs the macros of every passage of <paramref name="passages"/> in
    /// <paramref name="context"/>, whose variables are the story's before it
    /// starts. A macro can read what the passages before its own declared.
    /// </summary>
    public void Load(IEnumerable<HarlowePassage> passages, MacroRegistry registry, MacroContext context)
    {
      context.Metadata = this;
      foreach (var passage in passages)
      {
        _readFrom.Add(new KeyValuePair<HarlowePassage, PassageBody>(passage, passage.Ast));
        var declared = Declarations.Collect(passage.Ast);
        for (int i = 0; i < declared.Count; i++)
        {
          string error = declared[i].Error;
          if (error == null)
          {
            error = Run(passage, declared[i], registry, context);
            if (declared[i].HoldsRefused) error = null;
          }
          if (error != null) Errors.Add($"In \"{passage.Name}\": {error}");
        }
      }
    }

    private string Run(HarlowePassage passage, Declaration declared, MacroRegistry registry, MacroContext context)
    {
      var call = declared.Call;
      var args = new List<HarloweValue>();
      var evaluator = new ExpressionEvaluator(context.Store, context.EvaluationContext, registry, context.Rng, context.Profile);
      context.EvaluatingOnly = $"a ({declared.Name}:) macro";
      HarloweValue result;
      using (context.Store.PushIsolatedTempScope())
        result = evaluator.EvaluateMacroArguments(call.Name, call.Arguments ?? new List<IExpressionNode>(), args)
          ?? registry.Invoke(call.Name, args, context);
      if (result.IsError) return result.ErrorMessage;
      if (declared.Name != "metadata") return Add(passage, declared.Name, args[0]);
      // The macro has checked the names against each other.
      var empty = HarloweValue.OfDatamap(new Dictionary<DataName, HarloweValue>());
      string error = null;
      for (int i = 0; i < args.Count; i += 2)
      {
        ExpressionEvaluator.CheckDataName(empty, args[i], out var name);
        error = Add(passage, name, args[i + 1]) ?? error;
      }
      return error;
    }

    private string Add(HarlowePassage passage, DataName name, HarloweValue value)
    {
      if (!_of.TryGetValue(passage, out var data)) _of[passage] = data = new List<KeyValuePair<DataName, HarloweValue>>();
      bool taken = name == "name" || name == "source" || name == "tags";
      for (int i = 0; i < data.Count && !taken; i++) taken = data[i].Key == name;
      if (taken) return $"This passage's datamap already has a \"{name.Text}\" data name.";
      data.Add(new KeyValuePair<DataName, HarloweValue>(name, value));
      return null;
    }

    /// <summary>A passage's call of one of the four macros, or why it doesn't count.</summary>
    private sealed class Declaration
    {
      public string Name;
      public MacroNode Call;
      public string Error;

      /// <summary>True when it holds another of the macros, whose error its own would only repeat.</summary>
      public bool HoldsRefused;
    }

    /// <summary>
    /// Finds a passage's declarations, by the rules of <c>preprocess</c> in
    /// reference's <c>ts/passages.ts</c>: each of the macros can be there once,
    /// outside other macros, before every macro of another kind. A second one,
    /// or one in the wrong place, cancels the first too. Text, hooks and
    /// formatting may come before them or around them.
    /// </summary>
    private sealed class Declarations : BodyWalker
    {
      private readonly List<Declaration> _found = new List<Declaration>();
      private bool _afterOthers;
      private int _insideMacros;
      private bool _refused;

      public static List<Declaration> Collect(PassageBody ast)
      {
        var walker = new Declarations();
        walker.Walk(ast);
        return walker._found;
      }

      public override void Visit(MacroNode node)
      {
        string name = MetadataMacro.NameOf(node.Name);
        if (name == null) _afterOthers = true;
        else if (_insideMacros > 0) Refuse(name, $"The ({name}:) macro can't be inside another macro.");
        else if (_afterOthers) Refuse(name, $"The ({name}:) macro can't come after macros of other kinds.");
        else Declare(name, node);
        bool refused = _refused;
        _refused = false;
        _insideMacros++;
        VisitArguments(node.Arguments);
        _insideMacros--;
        if (_refused) for (int i = 0; i < _found.Count; i++) if (_found[i].Call == node) _found[i].HoldsRefused = true;
        _refused |= refused;
        node.AttachedHook?.Accept(this);
      }

      public override void Visit(MacroCallNode node)
      {
        string name = MetadataMacro.NameOf(node.Name);
        if (name == null) _afterOthers |= _insideMacros == 0;
        else Refuse(name, $"The ({name}:) macro can't be inside another macro.");
        _insideMacros++;
        base.Visit(node);
        _insideMacros--;
      }

      private void Declare(string name, MacroNode call)
      {
        var earlier = Find(name);
        if (earlier == null) _found.Add(new Declaration { Name = name, Call = call });
        else if (earlier.Error == null) earlier.Error = $"There's more than one ({name}:) macro in this passage.";
      }

      private void Refuse(string name, string error)
      {
        _refused = true;
        var earlier = Find(name);
        if (earlier == null) _found.Add(new Declaration { Name = name, Error = error });
        else if (earlier.Error == null) earlier.Error = error;
      }

      private Declaration Find(string name)
      {
        for (int i = 0; i < _found.Count; i++) if (_found[i].Name == name) return _found[i];
        return null;
      }
    }

    /// <summary>The state of a story that hasn't started, for what the macros read as they run.</summary>
    internal sealed class BeforeStart : IEvaluationContext
    {
      public HarloweValue Time => HarloweValue.OfNumber(0);
      public HarloweValue Visits => HarloweValue.OfNumber(0);
      public HarloweValue Passage => HarloweValue.OfDatamap(new Dictionary<DataName, HarloweValue> { { "name", HarloweValue.OfString(string.Empty) }, { "tags", HarloweValue.OfArray(new List<HarloweValue>()) } });
      public HarloweValue History => HarloweValue.OfArray(new List<HarloweValue>());
      public HarloweValue Turns => HarloweValue.OfNumber(0);
    }
  }
}
