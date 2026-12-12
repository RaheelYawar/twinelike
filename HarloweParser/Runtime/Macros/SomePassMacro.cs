using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(some-pass: where-lambda, items...)</c>. True iff at least one item
  /// satisfies the predicate. Every item goes through the lambda, as reference's
  /// <c>lambda.filter</c> takes them, so a later item's error still shows
  /// and <c>it</c> ends at the last item. Empty input
  /// is <c>false</c> (Harlowe's "no items, no match" rule — the mirror of
  /// <c>(all-pass:)</c>'s vacuous truth).
  /// </summary>
  public class SomePassMacro : IMacro
  {
    public string Name => "some-pass";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Lambda)
        return HarloweValue.OfError("(some-pass:) first argument must be a lambda");
      var clauseError = LambdaArgs.CheckClauses(Name, args, 0, "where");
      if (clauseError != null) return clauseError;

      var lambda = args[0].AsLambda;
      var items = LambdaArgs.Items(args, startIndex: 1);

      bool any = false;
      for (int i = 0; i < items.Count; i++)
      {
        var item = items[i];
        if (item.IsError) return item;
        var verdict = LambdaInvoker.EvalPredicate(lambda, item, i + 1, context);
        if (verdict.IsError) return verdict;
        if (verdict.AsBool) any = true;
      }

      return HarloweValue.OfBool(any);
    }
  }
}
