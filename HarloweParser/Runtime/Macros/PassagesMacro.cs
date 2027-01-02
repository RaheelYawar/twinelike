using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(passages:)</c> or <c>(passages: where its tags contains "x")</c> → an
  /// array of every passage's <c>(passage:)</c> datamap, or those the lambda
  /// keeps, sorted by name in natural order. Every passage counts, including
  /// <c>startup</c> and <c>header</c> ones. Reference's entry in
  /// <c>ts/macrolib/datastructures.ts</c>, whose signature is
  /// <c>[optional(Lambda.TypeSignature(`where`))]</c>: an <c>each _p</c> lambda,
  /// with no clause, keeps everything.
  /// </summary>
  public class PassagesMacro : IMacro
  {
    public string Name => "passages";
    public int MinArgs => 0;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      LambdaValue lambda = null;
      if (args.Count == 1)
      {
        if (!IsFilter(args[0]))
          return HarloweValue.OfError($"The (passages:) macro's 1st value is {args[0].ObjectName}, but should be (optional) a \"where ...\" lambda.");
        lambda = args[0].AsLambda;
      }

      var items = new List<HarloweValue>();
      var kept = Keep(lambda, context, items, out var error);
      if (error != null) return error;

      var names = new string[kept.Count];
      for (int i = 0; i < names.Length; i++) names[i] = kept[i].Name;
      var order = NaturalOrder.SortedIndices(names);
      var result = new List<HarloweValue>(order.Length);
      for (int i = 0; i < order.Length; i++) result.Add(items[order[i]]);
      return HarloweValue.OfArray(result);
    }

    /// <summary>Whether a value is a lambda that only picks items: a <c>where</c>, or an <c>each</c> with no clause.</summary>
    internal static bool IsFilter(HarloweValue value)
    {
      var node = value.Kind == HarloweValueKind.Lambda ? value.AsLambda.Node : null;
      return node != null && node.ViaClause == null && node.WhenClause == null && node.MakingName == null;
    }

    /// <summary>
    /// The passages <paramref name="lambda"/> keeps, or every one when it's
    /// null, in story order, which <c>pos</c> counts by. Their datamaps go in
    /// <paramref name="items"/>, unless that's null.
    /// </summary>
    internal static List<HarlowePassage> Keep(LambdaValue lambda, MacroContext context, List<HarloweValue> items, out HarloweValue error)
    {
      error = null;
      var kept = new List<HarlowePassage>();
      int pos = 0;
      if (context.AllPassages != null)
        foreach (var passage in context.AllPassages())
        {
          pos++;
          var item = lambda != null || items != null ? PassageMacro.Describe(passage, context) : null;
          // Every lambda filters, as 3.3.9's lambda.filter runs each one: a
          // bare `each` still checks a typed variable and sets `it`.
          if (lambda != null)
          {
            var verdict = LambdaInvoker.EvalPredicate(lambda, item, pos, context);
            if (verdict.IsError)
            {
              error = verdict;
              return null;
            }
            if (!verdict.AsBool) continue;
          }
          kept.Add(passage);
          items?.Add(item);
        }
      return kept;
    }
  }
}
