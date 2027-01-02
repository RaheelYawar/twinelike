using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(digit-format: String, Number)</c>: the number written by a format in
  /// which <c>0</c> is a digit that's always there, <c>#</c> one that may be, and
  /// other characters are separators or the decimal point, so
  /// <c>(digit-format: "###,##0.00", 1234.5)</c> is <c>"1,234.50"</c>. Follows the
  /// 3.3.9 build's <c>macrolib/values</c> step by step: the rightmost separator is
  /// the decimal point, unless it's a comma and the leftmost is one too or there
  /// is no other, and digits the format has no room for are dropped rather than
  /// rounded, at either end.
  /// </summary>
  public class DigitFormatMacro : IMacro
  {
    public string Name => "digit-format";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.String) return ArrayMacroSupport.WrongValue(Name, 0, "a string", args[0]);
      if (args[1].Kind != HarloweValueKind.Number) return ArrayMacroSupport.WrongValue(Name, 1, "a number", args[1]);
      double number = args[1].AsNumber;
      if (double.IsNaN(number)) return HarloweValue.OfError("(digit-format:) can't write a number that isn't one.");
      if (Math.Abs(number) >= 1e21) return HarloweValue.OfError("The number given to (digit-format:) is too big.");
      string text = args[0].AsString;
      var spent = ArrayMacroSupport.OverBudget(Name, context, Math.Max(1, text.Length));
      if (spent != null) return spent;

      int right = -1;
      int left = -1;
      for (int i = 0; i < text.Length; i++)
      {
        if (IsDigit(text[i])) continue;
        if (left < 0) left = i;
        right = i;
      }
      var format = CodePoints.Split(text);
      bool hasPoint = right >= 0 && (text[right] != ',' || text[left] != ',');
      int point = hasPoint ? right : format.Count;

      string digits = Digits(Math.Abs(number));
      int whole = digits.IndexOf('.');
      if (whole < 0) whole = digits.Length;

      // Built from its end, as the separators passed shift the digits left of them.
      var pieces = new List<string>(format.Count);
      int passed = 0;
      for (int i = format.Count - 1; i >= 0; i--)
      {
        string piece = format[i];
        if (piece == "0" || piece == "#")
        {
          int at = whole - point + i + passed;
          if (at >= 0 && at < digits.Length) pieces.Add(digits[at].ToString());
          else if (piece == "0") pieces.Add("0");
        }
        else if (i < format.Count - 1 && i > 0)
        {
          pieces.Add(piece);
          if (i != point) passed++;
        }
      }
      var result = new StringBuilder(number < 0 ? "-" : string.Empty);
      for (int i = pieces.Count - 1; i >= 0; i--) result.Append(pieces[i]);
      return HarloweValue.OfString(result.ToString());
    }

    private static bool IsDigit(char c) => c == '0' || c == '#';

    /// <summary>
    /// JavaScript's <c>toFixed(16)</c> of a number that isn't negative, without
    /// the zeros at either end: <c>.5</c>, <c>12.</c> or nothing for 0. .NET
    /// Framework stops at 15 digits, so the digits are worked out exactly.
    /// </summary>
    private static string Digits(double number)
    {
      long bits = BitConverter.DoubleToInt64Bits(number);
      int exponent = (int)(bits >> 52) & 0x7FF;
      long fraction = bits & 0xFFFFFFFFFFFFFL;
      var scaled = new BigInteger(exponent == 0 ? fraction : fraction | 0x10000000000000L) * BigInteger.Pow(10, 16);
      int shift = (exponent == 0 ? 1 : exponent) - 1075;
      // Halfway rounds up, as toFixed does.
      if (shift >= 0) scaled <<= shift;
      else scaled = ((scaled >> (-shift - 1)) + 1) >> 1;

      string digits = scaled.ToString().PadLeft(17, '0');
      digits = digits.Substring(0, digits.Length - 16) + "." + digits.Substring(digits.Length - 16);
      return digits.TrimEnd('0').TrimStart('0');
    }
  }
}
