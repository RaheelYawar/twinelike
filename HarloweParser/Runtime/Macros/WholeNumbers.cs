namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// Harlowe 3.3.9's integer types for macro arguments, from the type checks in
  /// its <c>macros</c> module (<c>singleTypeCheck</c> in reference's
  /// <c>ts/macros.ts</c>): <c>parseInt</c> passes a number that isn't NaN and
  /// whose JavaScript string has no <c>.</c>, and <c>nonNegativeInteger</c>
  /// and <c>positiveInteger</c> add a lower bound of 0 and 1. The string test
  /// is reference's own, so <c>1e21</c> and Infinity are whole and
  /// <c>1.5e21</c>, printed <c>1.5e+21</c>, isn't.
  /// </summary>
  internal static class WholeNumbers
  {
    /// <summary>Reference's <c>parseInt</c> type.</summary>
    internal static bool IsWhole(HarloweValue value)
      => value.Kind == HarloweValueKind.Number && IsWhole(value.AsNumber);

    /// <summary>Reference's <c>parseInt</c> test on a number.</summary>
    internal static bool IsWhole(double n)
      => !double.IsNaN(n) && HarloweValue.FormatNumber(n).IndexOf('.') < 0;

    /// <summary>Reference's <c>nonNegativeInteger</c> type.</summary>
    internal static bool IsNonNegative(HarloweValue value)
      => IsWhole(value) && value.AsNumber >= 0;

    /// <summary>Reference's <c>positiveInteger</c> type.</summary>
    internal static bool IsPositive(HarloweValue value)
      => IsWhole(value) && value.AsNumber >= 1;
  }
}
