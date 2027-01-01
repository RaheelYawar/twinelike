using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>Shared helper for macros that take a run of items.</summary>
  internal static class LambdaArgs
  {
    /// <summary>
    /// The items of a variadic macro: every argument from
    /// <paramref name="startIndex"/> on. A <c>...</c> spread has already been
    /// expanded by the evaluator, so an array that arrives here is one item,
    /// as in reference: <c>(for: each _x, $list)</c> loops once.
    /// </summary>
    public static List<HarloweValue> Items(List<HarloweValue> args, int startIndex)
      => args.GetRange(startIndex, args.Count - startIndex);

    /// <summary>
    /// The error 3.3.9 gives when a macro's lambda has the wrong clauses, or
    /// null when it has the right ones or isn't a lambda (the macro's own
    /// check covers that). Each of <paramref name="shapes"/> is one set of
    /// clauses the macro takes, like <c>"where"</c> or <c>"where via"</c>,
    /// reference's <c>Lambda.TypeSignature</c>; a lambda fits one when it has
    /// exactly those of <c>where</c>, <c>when</c>, <c>making</c> and <c>via</c>, with
    /// <c>each</c> counting as <c>where</c>, as 3.3.9's type check in
    /// <c>macros</c> counts it. So <c>(find: each _x, …)</c> and
    /// <c>(altered: each _x via _x + 1, …)</c> work, and
    /// <c>(find: _x where _x &gt; 1 via _x, …)</c> doesn't.
    /// </summary>
    internal static HarloweValue CheckClauses(string macro, List<HarloweValue> args, int index, params string[] shapes)
    {
      if (index >= args.Count || args[index].Kind != HarloweValueKind.Lambda) return null;
      var node = args[index].AsLambda.Node;
      if (node == null) return null;
      bool where = node.WhereClause != null || node.IsEach;
      bool making = node.MakingName != null;
      bool via = node.ViaClause != null;
      bool when = node.WhenClause != null;
      for (int i = 0; i < shapes.Length; i++)
      {
        string shape = " " + shapes[i] + " ";
        if (when == shape.Contains(" when ") && where == shape.Contains(" where ") && making == shape.Contains(" making ") && via == shape.Contains(" via "))
          return null;
      }

      string nth = (index + 1) + MacroRegistry.OrdinalSuffix(index + 1);
      if (shapes.Length > 1)
      {
        // 3.3.9 names a choice of shapes by their type names.
        var names = new List<string>(shapes.Length);
        for (int i = 0; i < shapes.Length; i++) names.Add("a \"" + string.Join(" ...", shapes[i].Split(' ')) + " ...\" lambda");
        return HarloweValue.OfError($"The ({macro}:) macro's {nth} value is {LambdaInvoker.Describe(node)}, but should be {string.Join(" or ", names)}.");
      }
      var expected = new List<string>();
      var given = new List<string>();
      foreach (var clause in new[] { "where", "when", "making", "via" })
      {
        if ((" " + shapes[0] + " ").Contains(" " + clause + " ")) expected.Add("a '" + clause + "' clause");
        bool has = clause == "where" ? node.WhereClause != null : clause == "when" ? when : clause == "making" ? making : via;
        if (has) given.Add("a '" + clause + "' clause");
      }
      return HarloweValue.OfError($"The ({macro}:) macro's {nth} value (a lambda) should have {AndList(expected)}, not {AndList(given)}.");
    }

    /// <summary>Reference's <c>andList</c>: <c>a</c>, <c>a and b</c>, <c>a, b and c</c>.</summary>
    private static string AndList(List<string> items)
    {
      if (items.Count == 0) return "nothing";
      if (items.Count == 1) return items[0];
      return string.Join(", ", items.GetRange(0, items.Count - 1)) + " and " + items[items.Count - 1];
    }
  }
}
