using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(all-pass: where-lambda, items...)</c> or <c>(pass:)</c>. True iff the lambda's
  /// <c>where</c> clause is <c>true</c> for every item. Empty input is
  /// vacuously true, matching Harlowe's documented behaviour.
  /// Every item goes through the lambda, as reference's
  /// <c>lambda.filter</c> takes them, so a later item's error still shows
  /// and <c>it</c> ends at the last item.
  /// </summary>
  public class AllPassMacro : IMacro
  {
    public AllPassMacro(string name) { Name = name; }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Lambda)
        return HarloweValue.OfError($"({Name}:) first argument must be a lambda");
      var clauseError = LambdaArgs.CheckClauses(Name, args, 0, "where");
      if (clauseError != null) return clauseError;

      var lambda = args[0].AsLambda;
      var items = LambdaArgs.Items(args, startIndex: 1);

      bool all = true;
      for (int i = 0; i < items.Count; i++)
      {
        var item = items[i];
        if (item.IsError) return item;
        var verdict = LambdaInvoker.EvalPredicate(lambda, item, i + 1, context);
        if (verdict.IsError) return verdict;
        if (!verdict.AsBool) all = false;
      }

      return HarloweValue.OfBool(all);
    }
  }
}
