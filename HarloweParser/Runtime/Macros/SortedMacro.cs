using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(sorted: [via-lambda], values...)</c>. Returns a new array of the
  /// given values in ascending natural order, reference's <c>EnSort</c>
  /// (<c>NaturalSort('en')</c> in <c>ts/macrolib/datastructures.ts</c>), which
  /// <see cref="NaturalOrder"/> models: each value is compared as its string
  /// form, split into runs of digits and text, so <c>"a9"</c> sorts before
  /// <c>"a10"</c>, letters sort regardless of case with lowercase first
  /// (<c>a,A,b,B</c>), and a number sorts among numeric strings
  /// (<c>(sorted: 3, "2", 1)</c> is <c>1,2,3</c>). The mixed-value example in
  /// the reference's documentation holds: <c>(sorted: ...$a)</c> over
  /// <c>(a:'A','C','E','G',2,1)</c> produces <c>(a:1,2,"A","C","E","G")</c>.
  /// Zero values produce an empty array (reference's "As of 3.3.0" note).
  ///
  /// <para>
  /// An optional leading <c>via</c> lambda translates each value into the
  /// number-or-string key it sorts by (<c>(sorted: via its name, ...$maps)</c>),
  /// so any value kind is sortable through a lambda; without one, only
  /// numbers and strings are accepted. Equal-keyed values keep their given
  /// order — reference documents the lambda sort as stable.
  /// </para>
  ///
  /// <para>
  /// <see cref="NaturalOrder"/> spells the English collation out rather than
  /// asking the host's culture data, so the order is the same on every
  /// platform. It covers ASCII exactly; other letters sort after <c>z</c> by
  /// code point, where reference's collator puts <c>é</c> beside <c>e</c>.
  /// </para>
  ///
  /// <para>
  /// An array is given with <c>...</c>: <c>(sorted: ...$list)</c>. A spread of
  /// an empty array sorts to an empty array.
  /// </para>
  /// </summary>
  public class SortedMacro : IMacro
  {
    public string Name => "sorted";
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      // Optional leading key-lambda. Reference rejects anything but a pure
      // `via` lambda here ("must be a 'via' lambda" in datastructures.ts).
      LambdaValue lambda = null;
      int startIndex = 0;
      if (args.Count > 0 && args[0].Kind == HarloweValueKind.Lambda)
      {
        lambda = args[0].AsLambda;
        var node = lambda == null ? null : lambda.Node;
        if (node == null || node.ViaClause == null || node.WhereClause != null
            || node.WhenClause != null || node.MakingName != null)
          return HarloweValue.OfError("the optional lambda given to (sorted:) must be a 'via' lambda");
        startIndex = 1;
      }

      var items = LambdaArgs.Items(args, startIndex);
      if (items.Count == 0)
        return HarloweValue.OfArray(new List<HarloweValue>());

      // One sort key per item: the item itself, or the via-lambda's product.
      var keys = new HarloweValue[items.Count];
      for (int i = 0; i < items.Count; i++)
      {
        var item = items[i];
        if (item.IsError) return item;
        var key = lambda == null ? item : LambdaInvoker.EvalTransform(lambda, item, i + 1, context);
        if (key.IsError) return key;
        if (key.Kind != HarloweValueKind.Number && key.Kind != HarloweValueKind.String)
          return HarloweValue.OfError(lambda == null
            ? $"if (sorted:) isn't given a 'via' lambda, it must be given only numbers and strings, got {key.Kind}"
            : $"the 'via' lambda given to (sorted:) must produce a number or string for every value, got {key.Kind}");
        keys[i] = key;
      }

      // Every key is compared as its string form, as reference's NaturalSort
      // compares String(value). SortedIndices keeps equal keys in their given
      // order, as JavaScript's sort does.
      var keyText = new string[items.Count];
      for (int i = 0; i < keyText.Length; i++)
        keyText[i] = keys[i].Kind == HarloweValueKind.Number
          ? HarloweValue.FormatNumber(keys[i].AsNumber)
          : keys[i].AsString;
      var order = NaturalOrder.SortedIndices(keyText);

      var sorted = new List<HarloweValue>(items.Count);
      for (int i = 0; i < order.Length; i++) sorted.Add(items[order[i]]);
      return HarloweValue.OfArray(sorted);
    }
  }
}
