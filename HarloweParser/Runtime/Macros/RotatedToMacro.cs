using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(rotated-to: where-lambda, items...)</c>. Rotates the sequence so the
  /// first item matching the lambda's <c>where</c> clause becomes the first
  /// element; items before it wrap around to the end. The lambda must carry a
  /// <c>where</c> clause; a <c>via</c>-only lambda errors out in-prose.
  /// Every item goes through the lambda, as reference's
  /// <c>lambda.filter</c> takes them, so a later item's error still shows
  /// and <c>it</c> ends at the last item.
  ///
  /// <para>
  /// If no item matches, the sequence is returned unchanged — a forgiving
  /// no-op rather than an error, consistent with the library's in-prose
  /// tolerance.
  /// </para>
  /// </summary>
  public class RotatedToMacro : IMacro
  {
    public string Name => "rotated-to";
    public int MinArgs => 2;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Lambda)
        return HarloweValue.OfError("(rotated-to:) first argument must be a lambda");
      var clauseError = LambdaArgs.CheckClauses(Name, args, 0, "where");
      if (clauseError != null) return clauseError;

      var lambda = args[0].AsLambda;
      var items = LambdaArgs.Items(args, startIndex: 1);

      int pivot = -1;
      for (int i = 0; i < items.Count; i++)
      {
        var item = items[i];
        if (item.IsError) return item;
        var verdict = LambdaInvoker.EvalPredicate(lambda, item, i + 1, context);
        if (verdict.IsError) return verdict;
        if (verdict.AsBool && pivot < 0) pivot = i;
      }

      if (pivot <= 0)
      {
        // No match, or the match is already first — nothing to rotate.
        return HarloweValue.OfArray(new List<HarloweValue>(items));
      }

      var rotated = new List<HarloweValue>(items.Count);
      for (int i = pivot; i < items.Count; i++) rotated.Add(items[i]);
      for (int i = 0; i < pivot; i++) rotated.Add(items[i]);
      return HarloweValue.OfArray(rotated);
    }
  }
}
