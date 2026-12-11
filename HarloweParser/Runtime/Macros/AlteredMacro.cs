using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(altered: via-lambda, items...)</c>. Map operation: runs the lambda's
  /// <c>via</c> clause once per item and returns an array of transformed
  /// values. The lambda must carry a <c>via</c> clause; a <c>where</c>-only
  /// lambda errors out in-prose. Zero items give an empty array.
  ///
  /// <para>A <c>where</c> clause alongside the <c>via</c> leaves each item it
  /// rejects unchanged, so <c>(altered: via it * -1 where it is an odd,
  /// 1,2,3)</c> is <c>-1,2,-3</c>: reference's <c>lambda.apply</c> yields null
  /// for that item and <c>(altered:)</c> pushes the item itself
  /// (<c>ts/macrolib/datastructures.ts</c>).</para>
  /// </summary>
  public class AlteredMacro : IMacro
  {
    public string Name => "altered";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Lambda)
        return HarloweValue.OfError("(altered:) first argument must be a lambda");
      var clauseError = LambdaArgs.CheckClauses(Name, args, 0, "via", "where via");
      if (clauseError != null) return clauseError;

      var lambda = args[0].AsLambda;
      var items = LambdaArgs.Items(args, startIndex: 1);
      var transformed = new List<HarloweValue>(items.Count);

      for (int i = 0; i < items.Count; i++)
      {
        var item = items[i];
        if (item.IsError) return item;
        if (lambda.Node?.WhereClause != null && lambda.Node.ViaClause != null)
        {
          var keep = LambdaInvoker.EvalPredicate(lambda, item, i + 1, context);
          if (keep.IsError) return keep;
          if (!keep.AsBool)
          {
            transformed.Add(item);
            continue;
          }
        }
        var mapped = LambdaInvoker.EvalTransform(lambda, item, i + 1, context);
        if (mapped.IsError) return mapped;
        transformed.Add(mapped);
      }

      return HarloweValue.OfArray(transformed);
    }
  }
}
