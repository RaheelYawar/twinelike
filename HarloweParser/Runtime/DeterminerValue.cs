using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A determiner, the value of <c>some of $a</c>, <c>all of $a</c>,
  /// <c>start of $a</c> or <c>end of $a</c>: reference's <c>Determiner</c> in
  /// <c>ts/internaltypes/varref.ts</c>. It stands for the values of an array,
  /// a string's characters or a dataset's values in a comparison, so
  /// <c>some of $a is 3</c> asks whether any of them is 3 and
  /// <c>start of $s is "ab"</c> whether <c>$s</c> starts with "ab". It means
  /// nothing anywhere else: it can't be stored, printed or given to a macro.
  /// </summary>
  public sealed class DeterminerValue
  {
    /// <summary>The determiner as written: <c>some</c>, <c>any</c>, <c>all</c>, <c>start</c> or <c>end</c>.</summary>
    public readonly string Determiner;

    /// <summary>The array, string or dataset it was taken from.</summary>
    public readonly HarloweValue Determined;

    private List<HarloweValue> _items;

    /// <summary>
    /// The values it stands for: an array's or dataset's values, or a
    /// string's characters, by code point. Built when first asked for, since
    /// a <c>start</c> or <c>end</c> of a string is compared without them.
    /// </summary>
    internal List<HarloweValue> Items => _items ?? (_items = ItemsOf(Determined));

    internal DeterminerValue(string determiner, HarloweValue determined)
    {
      Determiner = determiner;
      Determined = determined;
    }

    private static List<HarloweValue> ItemsOf(HarloweValue determined)
    {
      switch (determined.Kind)
      {
        case HarloweValueKind.String:
          var characters = CodePoints.Split(determined.AsString);
          var items = new List<HarloweValue>(characters.Count);
          for (int i = 0; i < characters.Count; i++) items.Add(HarloweValue.OfString(characters[i]));
          return items;
        case HarloweValueKind.Dataset:
          return new List<HarloweValue>(determined.AsDataset);
        default:
          return new List<HarloweValue>(determined.AsArray);
      }
    }

    /// <summary>True for <c>start</c> and <c>end</c>, which stand for the runs at either end rather than single values.</summary>
    internal bool IsStartOrEnd => Determiner == "start" || Determiner == "end";

    /// <summary>
    /// 3.3.9's name for it, <c>"some values" of</c>: plural but for
    /// <c>any</c>. (4.0-unstable makes <c>some</c> the singular one, having
    /// dropped <c>any</c>.)
    /// </summary>
    private string Prefix => "\"" + Determiner + " value" + (Determiner == "any" ? "" : "s") + "\" of ";

    /// <summary>Reference's <c>objectName</c>, like <c>"some values" of an array (with the number 1)</c>.</summary>
    internal string ObjectName => Prefix + Determined.ObjectName;

    /// <summary>Reference's <c>TwineScript_TypeName</c>, like <c>"some values" of a data structure</c>.</summary>
    internal string TypeName => Prefix + "a data structure";

    /// <summary>What printing one would show, reference's <c>print()</c>, though nothing prints one.</summary>
    internal string PrintedName => "[" + TypeName + "]";

    /// <summary>Source form, like <c>some of (a:1,2)</c>, or null when the determined value has none.</summary>
    internal string ToSource(int depth)
    {
      string determined = Determined.ToSource(depth);
      return determined == null ? null : Determiner + " of " + determined;
    }
  }
}
