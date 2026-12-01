using System;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// Reference Harlowe's <c>subset()</c> arithmetic (<c>ts/utils/operationutils.ts</c>),
  /// shared by <c>(substring:)</c> and <c>(subarray:)</c>: two inclusive 1-based
  /// positions over a run of items. A 0 or NaN position is an error, a negative
  /// one counts from the end (<c>-1</c> is the last item) and is clamped to the
  /// start, and a descending pair is swapped, unless the clamping made its
  /// second position 0. The slice is reference's
  /// <c>slice(a &gt; 0 ? a-1 : a, b)</c>, clamped to the run.
  /// </summary>
  internal static class Subset
  {
    /// <summary>
    /// Works out the slice <c>[start, end)</c> of a run of <paramref name="count"/>
    /// items, empty when <c>start &gt;= end</c>. Returns null, or, for a 0 or NaN
    /// position, reference's error message, naming the first bad position as
    /// its <c>a &amp;&amp; b</c> does.
    /// </summary>
    internal static string TrySlice(double a, double b, int count, string noun, out int start, out int end)
    {
      start = 0;
      end = 0;
      bool aBad = double.IsNaN(a) || a == 0;
      bool bBad = double.IsNaN(b) || b == 0;
      if (aBad || bBad)
      {
        double bad = aBad ? a : b;
        return $"The {noun} index value must not be {(double.IsNaN(bad) ? "NaN" : HarloweValue.FormatNumber(bad))}.";
      }

      if (a < 0) a = Math.Max(0, count + a + 1);
      if (b < 0) b = Math.Max(0, count + b + 1);
      if (a > b)
      {
        // Reference swaps by calling itself again, which checks for 0 again, so
        // a negative second position that clamped to 0 errors after all:
        // (subarray: (a: 1, 2, 3), 2, -10).
        if (b == 0) return $"The {noun} index value must not be 0.";
        double swap = a;
        a = b;
        b = swap;
      }

      // Stays in double until clamped, so a huge or infinite position can't
      // overflow the int cast.
      double startD = a > 0 ? a - 1 : a;
      start = (int)Math.Max(0, Math.Min(count, startD));
      end = (int)Math.Max(0, Math.Min(count, b));
      return null;
    }
  }
}
