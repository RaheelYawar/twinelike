using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// A single-argument maths macro wrapping one <c>System.Math</c> function:
  /// <c>(floor:)</c>, <c>(ceil:)</c>, <c>(trunc:)</c>, <c>(abs:)</c>,
  /// <c>(sign:)</c>, <c>(sqrt:)</c>, <c>(exp:)</c>, <c>(log:)</c>,
  /// <c>(log2:)</c>, <c>(log10:)</c>, <c>(sin:)</c>, <c>(cos:)</c>, and
  /// <c>(tan:)</c> (reference <c>values.ts</c>, each registered over a
  /// <c>Math.*</c> call). One Number in, one Number out; the transform is
  /// supplied at construction, and macros whose domain can yield <c>NaN</c>
  /// (3.3.9's <c>mathFilter</c> on <c>sqrt</c> and the <c>log*</c> family)
  /// opt into turning <c>NaN</c> into an in-prose error while preserving
  /// <c>±Infinity</c>.
  ///
  /// <para><c>(round:)</c> is deliberately not one of these — its half-up
  /// rounding needs a fractional-part comparison rather than a direct
  /// <c>Math.*</c> call, so it keeps its own <see cref="RoundMacro"/>.</para>
  /// </summary>
  public class MathMacro : IMacro
  {
    private readonly string _name;
    private readonly Func<double, double> _fn;
    private readonly bool _rejectNaN;

    /// <param name="name">The registered macro name (e.g. <c>floor</c>).</param>
    /// <param name="fn">The number→number transform (e.g. <c>Math.Floor</c>).</param>
    public MathMacro(string name, Func<double, double> fn) : this(name, fn, false) { }

    /// <param name="name">The registered macro name (e.g. <c>sqrt</c>).</param>
    /// <param name="fn">The number→number transform (e.g. <c>Math.Sqrt</c>).</param>
    /// <param name="rejectNaN">When true, a <c>NaN</c> result becomes an in-prose error.</param>
    public MathMacro(string name, Func<double, double> fn, bool rejectNaN)
    {
      _name = name;
      _fn = fn;
      _rejectNaN = rejectNaN;
    }

    public string Name => _name;
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var v = args[0];
      if (v.IsError) return v;
      if (v.Kind != HarloweValueKind.Number)
        return HarloweValue.OfError($"({_name}:) requires a Number, got {v.Kind}");
      double result = _fn(v.AsNumber);
      if (_rejectNaN && double.IsNaN(result))
        return HarloweValue.OfError($"({_name}:) doesn't compute for {HarloweValue.FormatNumber(v.AsNumber)}");
      return HarloweValue.OfNumber(result);
    }

    /// <summary>
    /// JS-compatible <c>Math.sign</c>: returns -1 / 0 / 1, and NaN for NaN.
    /// <see cref="Math.Sign(double)"/> can't be used directly — it returns an
    /// <c>int</c> and throws <see cref="ArithmeticException"/> on NaN, which
    /// would violate the no-throw render policy.
    /// </summary>
    public static double Sign(double x) => double.IsNaN(x) ? double.NaN : Math.Sign(x);

    /// <summary>
    /// Base-2 logarithm for <c>netstandard2.0</c>, which has no <c>Math.Log2</c>.
    /// </summary>
    public static double Log2(double x) => Math.Log(x, 2);
  }

  /// <summary>
  /// <c>(pow: base, exponent)</c> — raises the first number to the power of the
  /// second (reference <c>values.ts</c>'s <c>"pow"</c> entry, wrapped in
  /// <c>mathFilter</c>). Returns an in-prose error when the result is <c>NaN</c>
  /// (e.g. a negative base with a fractional exponent), while allowing
  /// <c>Infinity</c> as Harlowe 3.3.9 does.
  /// </summary>
  public class PowMacro : IMacro
  {
    public string Name => "pow";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].IsError) return args[0];
      if (args[1].IsError) return args[1];
      if (args[0].Kind != HarloweValueKind.Number || args[1].Kind != HarloweValueKind.Number)
        return HarloweValue.OfError("(pow:) requires two Number arguments");
      double result = Math.Pow(args[0].AsNumber, args[1].AsNumber);
      if (double.IsNaN(result))
        return HarloweValue.OfError("This mathematical expression doesn't compute!");
      return HarloweValue.OfNumber(result);
    }
  }
}
