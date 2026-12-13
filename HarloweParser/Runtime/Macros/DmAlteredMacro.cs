using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(dm-altered: _e via _e's value + 1, $map)</c>, also <c>(datamap-altered:)</c>:
  /// a copy of the datamap with each value replaced by what the <c>via</c>
  /// lambda makes of its entry, a <c>(dm: "name", …, "value", …)</c> as
  /// <c>(dm-entries:)</c> gives. With a <c>where</c> clause, an entry it
  /// rejects keeps its value. Reference's <c>dm-altered</c> in
  /// <c>ts/macrolib/datastructures.ts</c>: the entries run in the natural
  /// order of their names, the order <c>(dm-entries:)</c> uses, which is
  /// what <c>pos</c> counts, and each goes through the lambda's
  /// <c>apply()</c>, so the <c>via</c> clause runs for a rejected entry too,
  /// moving <c>it</c> and the random stream, and only its result is dropped.
  ///
  /// <para>A result that can't be stored, such as a hook name or a
  /// determiner, is an error, as 4.0-unstable's <c>unstorableValue</c> check
  /// makes it. 3.3.9 has no check and stores it, where it prints as junk, so
  /// no story depends on it: a reference bugfix, applied under every profile.</para>
  /// </summary>
  public class DmAlteredMacro : IMacro
  {
    private readonly string _name;

    public DmAlteredMacro(string name)
    {
      _name = name;
    }

    public string Name => _name;
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Lambda)
        return HarloweValue.OfError($"The ({_name}:) macro's 1st value is {args[0].ObjectName}, but should be a \"via ...\" lambda or a \"where ...via ...\" lambda.");
      var clauseError = LambdaArgs.CheckClauses(_name, args, 0, "via", "where via");
      if (clauseError != null) return clauseError;
      if (args[1].Kind != HarloweValueKind.Datamap)
        return HarloweValue.OfError($"The ({_name}:) macro's 2nd value is {args[1].ObjectName}, but should be a datamap.");

      var lambda = args[0].AsLambda;
      var map = args[1].AsDatamap;
      var names = NaturalOrder.DatamapNames(map, equalNamesReversed: true);
      var altered = new Dictionary<DataName, HarloweValue>(map.Count);
      for (int i = 0; i < names.Count; i++)
      {
        var name = names[i];
        var entryMap = new Dictionary<DataName, HarloweValue>(2);
        entryMap[DataName.Of("name")] = name.ToValue();
        entryMap[DataName.Of("value")] = map[name];
        var entry = HarloweValue.OfDatamap(entryMap);
        var value = LambdaInvoker.EvalWhereVia(lambda, entry, i + 1, context);
        if (value == null)
        {
          altered[name] = map[name];
          continue;
        }
        if (value.IsError) return value;
        var unstorable = ExpressionEvaluator.FindUnstorable(value);
        // Reference names the macro (dm-altered:) here whichever name was called.
        if (unstorable != null)
          return HarloweValue.OfError($"(dm-altered:)'s 'via' lambda produced {unstorable.ObjectName}, which can't be stored in datamaps.");
        altered[name] = value;
      }
      return HarloweValue.OfDatamap(altered);
    }
  }
}
