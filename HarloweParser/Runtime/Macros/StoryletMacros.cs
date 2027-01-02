using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(storylet: when $season is "winter")</c>, <c>(urgency: Number)</c>,
  /// <c>(exclusivity: Number)</c> and <c>(metadata: "name", value, …)</c>, which
  /// add names to their passage's <c>(passage:)</c> datamap before the story
  /// starts (<see cref="PassageMetadata"/>). In the passage itself they only
  /// check their values, and show nothing. Reference's
  /// <c>ts/macrolib/metadata.ts</c>.
  /// </summary>
  public class MetadataMacro : IMacro
  {
    private static readonly string[] Names = { "storylet", "urgency", "exclusivity", "metadata" };
    private static readonly DmMacro Pairs = new DmMacro("metadata");

    private readonly string _name;

    public MetadataMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => _name == "metadata" ? 0 : 1;
    public int MaxArgs => _name == "metadata" ? -1 : 1;

    /// <summary>The macro's own spelling of <paramref name="written"/> when it's one of these, or null.</summary>
    internal static string NameOf(string written)
    {
      if (written == null || MacroNames.IsCustomCall(written)) return null;
      for (int i = 0; i < Names.Length; i++) if (MacroNames.SameName(written, Names[i])) return Names[i];
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (_name == "metadata")
      {
        var map = Pairs.Invoke(args, context);
        return map.IsError ? map : null;
      }
      if (_name == "storylet")
      {
        var node = args[0].Kind == HarloweValueKind.Lambda ? args[0].AsLambda.Node : null;
        bool isWhen = node != null && node.WhenClause != null && node.WhereClause == null && node.ViaClause == null && node.MakingName == null && node.ParameterName == null;
        return isWhen ? null : HarloweValue.OfError($"The (storylet:) macro's 1st value is {args[0].ObjectName}, but should be a \"when ...\" lambda.");
      }
      return args[0].Kind == HarloweValueKind.Number ? null
        : HarloweValue.OfError($"The ({_name}:) macro's 1st value is {args[0].ObjectName}, but should be a number.");
    }
  }

  /// <summary>
  /// <c>(open-storylets:)</c> or <c>(open-storylets: where its tags contains "x")</c>
  /// → the <c>(passage:)</c> datamaps of the storylets the player can visit
  /// now, the most urgent first and then by name. Only those with the highest
  /// <c>(exclusivity:)</c> count as open. As in 3.3.9, the lambda picks among
  /// every passage of the story before any condition runs, so it sees passages
  /// that aren't storylets, and can't read an <c>urgency</c> that some lack.
  /// Reference's <c>getStorylets</c> in <c>ts/passages.ts</c>.
  /// </summary>
  public class OpenStoryletsMacro : IMacro
  {
    public string Name => "open-storylets";
    public int MinArgs => 0;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      LambdaValue filter = null;
      if (args.Count == 1)
      {
        if (!PassagesMacro.IsFilter(args[0]))
          return HarloweValue.OfError($"The (open-storylets:) macro's 1st value is {args[0].ObjectName}, but should be (optional) a \"where ...\" lambda.");
        filter = args[0].AsLambda;
      }
      var open = Find(filter, "(open-storylets:)", context, out var error);
      if (error != null) return error;
      var result = new List<HarloweValue>(open.Count);
      for (int i = 0; i < open.Count; i++) result.Add(PassageMacro.Describe(open[i], context));
      return HarloweValue.OfArray(result);
    }

    /// <summary>The open storylets among the passages <paramref name="filter"/> keeps, or every one when it's null. Null with <paramref name="error"/> set when one of the lambdas fails.</summary>
    internal static List<HarlowePassage> Find(LambdaValue filter, string macro, MacroContext context, out HarloweValue error)
    {
      // A condition that asked for the open storylets would run itself. It
      // could through a custom macro, which can otherwise do what it likes.
      if (context.EvaluatingOnly != null || context.InStorylet)
      {
        error = HarloweValue.OfError($"{macro} can't be used in {context.EvaluatingOnly ?? PassageMetadata.StoryletPlace}.");
        return null;
      }
      var passages = PassagesMacro.Keep(filter, context, null, out error);
      if (error != null) return null;

      var open = new List<HarlowePassage>();
      double highest = double.NegativeInfinity;
      for (int i = 0; i < passages.Count; i++)
      {
        var condition = Value(passages[i], "storylet", context);
        if (condition == null || condition.Kind != HarloweValueKind.Lambda) continue;
        var verdict = Check(condition.AsLambda, passages[i], context);
        if (verdict.IsError)
        {
          error = HarloweValue.OfError($"There's an error in the storylet passage \"{passages[i].Name}\": {verdict.ErrorMessage}");
          return null;
        }
        if (!verdict.AsBool) continue;
        open.Add(passages[i]);
        highest = System.Math.Max(highest, NumberOf(passages[i], "exclusivity", context));
      }

      var names = new List<string>();
      var urgencies = new List<double>();
      var kept = new List<HarlowePassage>();
      for (int i = 0; i < open.Count; i++)
      {
        if (NumberOf(open[i], "exclusivity", context) != highest) continue;
        kept.Add(open[i]);
        names.Add(open[i].Name);
        urgencies.Add(NumberOf(open[i], "urgency", context));
      }
      var byName = NaturalOrder.SortedIndices(names.ToArray());
      var order = new List<int>(byName.Length);
      for (int i = 0; i < byName.Length; i++) order.Add(i);
      order.Sort((a, b) =>
      {
        int byUrgency = urgencies[byName[b]].CompareTo(urgencies[byName[a]]);
        return byUrgency != 0 ? byUrgency : a.CompareTo(b);
      });
      var sorted = new List<HarlowePassage>(order.Count);
      for (int i = 0; i < order.Count; i++) sorted.Add(kept[byName[order[i]]]);
      return sorted;
    }

    // Runs a storylet's condition, where "visits" are those of its own passage
    // and temp variables aren't seen. (metadata: "storylet", where …) works too.
    private static HarloweValue Check(LambdaValue condition, HarlowePassage passage, MacroContext context)
    {
      if (condition.Node.WhenClause == null && condition.Node.WhereClause == null) return HarloweValue.OfBool(false);
      context.EvaluatingOnly = PassageMetadata.StoryletPlace;
      context.InStorylet = true;
      context.VisitsOf?.Invoke(passage.Name);
      try
      {
        using (context.Store.PushIsolatedTempScope()) return LambdaInvoker.EvalWhen(condition, context);
      }
      finally
      {
        context.EvaluatingOnly = null;
        context.InStorylet = false;
        context.VisitsOf?.Invoke(null);
      }
    }

    private static HarloweValue Value(HarlowePassage passage, DataName name, MacroContext context)
    {
      var data = context.Metadata?.Of(passage);
      if (data != null)
        for (int i = 0; i < data.Count; i++) if (data[i].Key == name) return data[i].Value;
      return null;
    }

    private static double NumberOf(HarlowePassage passage, DataName name, MacroContext context)
    {
      var value = Value(passage, name, context);
      return value != null && value.Kind == HarloweValueKind.Number ? value.AsNumber : 0;
    }
  }

  /// <summary>
  /// <c>(link-storylet: [text], number or lambda, [text when there's none])</c>.
  /// A link to the open storylet with that number, counted from the last when
  /// it's negative, or to the first the <c>where</c> lambda keeps. Its text is
  /// the passage's name unless one is given. With no such storylet, it shows
  /// its last string, or nothing. Which storylet it is is worked out each time
  /// the command is shown. Reference's <c>link-storylet</c> in
  /// <c>ts/macrolib/links.ts</c>.
  /// </summary>
  public class LinkStoryletMacro : IMacro, ICommandCheck
  {
    public string Name => "link-storylet";
    public int MinArgs => 1;
    public int MaxArgs => 3;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Check(args);

    private static HarloweValue Check(List<HarloweValue> args)
    {
      for (int i = 0; i < args.Count; i++)
      {
        bool isNumber = args[i].Kind == HarloweValueKind.Number && args[i].AsNumber == System.Math.Floor(args[i].AsNumber) && !double.IsInfinity(args[i].AsNumber);
        bool fits = args[i].Kind == HarloweValueKind.String || (i < 2 && (isNumber || PassagesMacro.IsFilter(args[i])));
        if (!fits)
          return HarloweValue.OfError($"The (link-storylet:) macro's {i + 1}{MacroRegistry.OrdinalSuffix(i + 1)} value is {args[i].ObjectName}, but should be {(i < 2 ? "a whole number, a string or a \"where ...\" lambda" : "a string")}.");
      }
      var which = Which(args);
      return which.Kind == HarloweValueKind.String || (which.Kind == HarloweValueKind.Number && which.AsNumber == 0)
        ? HarloweValue.OfError("(link-storylet:) should be given one number other than 0, or one 'where' lambda, after the optional link text.")
        : null;
    }

    private static HarloweValue Which(List<HarloweValue> args) => args.Count == 1 || args[0].Kind != HarloweValueKind.String ? args[0] : args[1];

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var refused = Check(args);
      if (refused != null) return refused;
      var which = Which(args);
      bool byLambda = which.Kind == HarloweValueKind.Lambda;
      var open = OpenStoryletsMacro.Find(byLambda ? which.AsLambda : null, "(link-storylet:)", context, out var error);
      if (error != null) return error;
      double at = byLambda ? 0 : which.AsNumber < 0 ? open.Count + which.AsNumber : which.AsNumber - 1;
      if (at >= 0 && at < open.Count)
      {
        string name = open[(int)at].Name;
        var link = CommandValue.ForLink(args[0].Kind == HarloweValueKind.String && args[0].AsString.Length > 0 ? args[0].AsString : name, name);
        link.Link.TargetIsName = true;
        return HarloweValue.OfCommand(link);
      }
      var last = args[args.Count - 1];
      return last != which && last.Kind == HarloweValueKind.String ? last : null;
    }
  }
}
