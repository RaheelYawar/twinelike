using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(substring: "growl", 3, 5)</c> → <c>"owl"</c>. A code-point substring
  /// between two <em>inclusive</em> 1-based positions, mirroring reference
  /// Harlowe's <c>subset()</c> (<c>ts/utils/operationutils.ts</c>; the macro is
  /// registered in <c>ts/macrolib/values.ts</c> as <c>[String, parseInt, parseInt]</c>).
  ///
  /// <para>The positions must be whole numbers, reference's <c>parseInt</c>
  /// type (see <see cref="WholeNumbers"/>), so a fraction is an error and
  /// Infinity reaches the end. The rest is <see cref="Subset"/>: negative
  /// positions count from the end (<c>-1</c> = last), a descending range is
  /// swapped, and a <c>0</c> position is an error. The slice is over the
  /// code-point list, so an out-of-range start yields <c>""</c> rather than a
  /// clamped character.</para>
  /// </summary>
  public class SubstringMacro : IMacro
  {
    public string Name => "substring";
    public int MinArgs => 3;
    public int MaxArgs => 3;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var sv = args[0];
      if (sv.IsError) return sv;
      if (sv.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"(substring:) requires a String first argument, got {sv.Kind}");
      for (int i = 1; i < 3; i++)
        if (!WholeNumbers.IsWhole(args[i])) return ArrayMacroSupport.WrongValue(Name, i, "a whole number", args[i]);

      var cps = CodePoints.Split(sv.AsString);
      string error = Subset.TrySlice(args[1].AsNumber, args[2].AsNumber, cps.Count, "substring", out int start, out int end);
      if (error != null) return HarloweValue.OfError(error);
      if (start >= end) return HarloweValue.OfString(string.Empty);

      var sb = new StringBuilder();
      for (int i = start; i < end; i++) sb.Append(cps[i]);
      return HarloweValue.OfString(sb.ToString());
    }
  }
}
