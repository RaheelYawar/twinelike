using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A Harlowe colour value (reference's <c>colour.ts</c>), stored as sRGB
  /// components <see cref="R"/>/<see cref="G"/>/<see cref="B"/> (0–255,
  /// possibly fractional — <c>(rgb:)</c> accepts fractional values) plus
  /// <see cref="A"/>lpha (0–1). Colours created in CIELAB LCH (via
  /// <c>(lch:)</c>, <c>(complement:)</c>, <c>(mix:)</c>, or <c>(palette:)</c>)
  /// also keep their canonical LCH components (<see cref="HasLch"/>,
  /// <see cref="LchL"/>/<see cref="LchC"/>/<see cref="LchH"/>) alongside their
  /// gamut-clamped sRGB equivalents, as reference stores <c>this.lch</c>.
  ///
  /// <para>Equality matches 3.3.9's <c>is()</c>: two LCH-backed colours compare
  /// LCH components within 1e-3 and exact alpha, two RGB-backed colours compare
  /// RGB components within 1e-3 and exact alpha, and one of each needs the very
  /// same RGB. Mixing via <c>+</c> matches
  /// reference's <c>"+"</c> method: <c>min(round((l + r) * 0.6), 255)</c> per
  /// channel, alpha averaged. HSL to RGB is the CSSWG algorithm reference
  /// quotes, rounding each component as 4.0 does, where 3.3.9 truncated. RGB to
  /// HSL takes 3.3.9's saturation formula, whose float tails a story can see.
  /// sRGB↔LCH follows reference's <c>sRGBtoLCH</c> / <c>LCHtoValidsRGB</c>.</para>
  /// </summary>
  public class ColourValue
  {
    public readonly double R;
    public readonly double G;
    public readonly double B;
    public readonly double A;
    public readonly bool HasLch;
    public readonly double LchL;
    public readonly double LchC;
    public readonly double LchH;

    /// <summary>
    /// Components are immutable, so a colour can be shared freely — stored,
    /// copied between variables, captured in a save — without any risk of an
    /// in-place edit aliasing through. (Reference clones on set precisely
    /// because its colours are mutable JS objects.)
    /// </summary>
    public ColourValue(double r, double g, double b, double a = 1)
    {
      R = r;
      G = g;
      B = b;
      A = a;
    }

    private ColourValue(double r, double g, double b, double a, double l, double c, double h)
    {
      R = r;
      G = g;
      B = b;
      A = a;
      HasLch = true;
      LchL = l;
      LchC = c;
      LchH = h;
    }

    /// <summary>
    /// The built-in named colours (reference's colour table in
    /// <c>ts/datatypes/colour.ts</c>'s doc block — hues of <c>hsl(h, 0.8, 0.5)</c>).
    /// Matched case-insensitively, as in reference markup.
    /// </summary>
    private static readonly Dictionary<string, (double r, double g, double b, double a)> Named =
      new Dictionary<string, (double, double, double, double)>(StringComparer.OrdinalIgnoreCase)
      {
        { "red",         (0xe6, 0x19, 0x19, 1) },
        { "orange",      (0xe6, 0x80, 0x19, 1) },
        { "yellow",      (0xe5, 0xe6, 0x19, 1) },
        { "lime",        (0x80, 0xe6, 0x19, 1) },
        { "green",       (0x19, 0xe6, 0x19, 1) },
        { "cyan",        (0x19, 0xe5, 0xe6, 1) },
        { "aqua",        (0x19, 0xe5, 0xe6, 1) },
        { "blue",        (0x19, 0x7f, 0xe6, 1) },
        { "navy",        (0x19, 0x19, 0xe6, 1) },
        { "purple",      (0x7f, 0x19, 0xe6, 1) },
        { "magenta",     (0xe6, 0x19, 0xe5, 1) },
        { "fuchsia",     (0xe6, 0x19, 0xe5, 1) },
        { "white",       (0xff, 0xff, 0xff, 1) },
        { "black",       (0x00, 0x00, 0x00, 1) },
        { "grey",        (0x88, 0x88, 0x88, 1) },
        { "gray",        (0x88, 0x88, 0x88, 1) },
        { "transparent", (0x00, 0x00, 0x00, 0) },
      };

    /// <summary>True iff <paramref name="word"/> is a built-in colour name (case-insensitive).</summary>
    public static bool IsNamed(string word) => word != null && Named.ContainsKey(word);

    /// <summary>
    /// Build a colour from a lexed literal: a built-in name (<c>red</c>) or a
    /// hex form (<c>#a4e</c> / <c>#691212</c>). Returns null for anything else
    /// — the tokenizer only emits valid forms, so null means a caller bug.
    /// </summary>
    public static ColourValue FromLexeme(string lexeme)
    {
      if (lexeme == null) return null;
      if (Named.TryGetValue(lexeme, out var n))
        return new ColourValue(n.r, n.g, n.b, n.a);
      if (lexeme.Length > 0 && lexeme[0] == '#') return FromHex(lexeme);
      return null;
    }

    /// <summary>
    /// Parse <c>#fff</c> or <c>#ffffff</c> (with leading <c>#</c>). Null when
    /// malformed — which is also how <c>(background:)</c> asks "is this author
    /// string hex-shaped?", so this validates rather than trusting its caller.
    /// </summary>
    public static ColourValue FromHex(string hex)
    {
      if (hex == null || hex.Length == 0 || hex[0] != '#') return null;
      string s = hex.Substring(1);
      if (s.Length == 3)
        s = new string(new[] { s[0], s[0], s[1], s[1], s[2], s[2] });
      if (s.Length != 6) return null;
      int val = 0;
      for (int i = 0; i < 6; i++)
      {
        int d = HexDigit(s[i]);
        if (d < 0) return null;
        val = (val << 4) | d;
      }
      return new ColourValue((val >> 16) & 0xFF, (val >> 8) & 0xFF, val & 0xFF);
    }

    /// <summary>
    /// The value of hex digit <paramref name="c"/>, or -1 if it isn't one. The
    /// single hex primitive in the codebase — the tokenizer scans both hex
    /// colour literals and <c>\xHH</c>/<c>\uHHHH</c> string escapes through it.
    /// </summary>
    public static int HexDigit(char c)
    {
      if (c >= '0' && c <= '9') return c - '0';
      if (c >= 'a' && c <= 'f') return c - 'a' + 10;
      if (c >= 'A' && c <= 'F') return c - 'A' + 10;
      return -1;
    }

    /// <summary>True iff <paramref name="c"/> is a hexadecimal digit.</summary>
    public static bool IsHexDigit(char c) => HexDigit(c) >= 0;

    /// <summary>
    /// Build from HSL (reference's <c>HSLToRGB</c>, the CSSWG hsl-to-rgb
    /// algorithm). <paramref name="h"/> is degrees (caller pre-wraps to
    /// 0–359), <paramref name="s"/>/<paramref name="l"/>/<paramref name="a"/>
    /// are 0–1 fractions.
    /// </summary>
    public static ColourValue FromHsl(double h, double s, double l, double a = 1)
    {
      double Component(double n)
      {
        double k = (n + h / 30) % 12;
        double m = s * Math.Min(l, 1 - l);
        return l - m * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1));
      }
      return new ColourValue(
        JsRound(Component(0) * 255),
        JsRound(Component(8) * 255),
        JsRound(Component(4) * 255),
        a);
    }

    /// <summary>
    /// JavaScript's <c>Math.round</c> — half toward +∞, which is what
    /// <c>floor(x + 0.5)</c> gives for both signs (a negative hue reaches this
    /// through <see cref="WrapHue"/>) — and which every rounding step in
    /// reference's <c>colour.ts</c> goes through. C#'s
    /// <see cref="Math.Round(double)"/> is banker's rounding, so it would
    /// disagree on an exact <c>.5</c> with an odd integer part (<c>126.5</c> →
    /// 126 rather than 127) and silently shift a component by one against
    /// reference.
    /// </summary>
    private static double JsRound(double x) => Math.Floor(x + 0.5);

    /// <summary>
    /// Round and wrap a hue angle into 0–359, reference's <c>(hsl:)</c> rule
    /// (<c>h = round(h) % 360</c>, then <c>+= 360</c> if negative): "you can give
    /// any kind of hue number to (hsl:) … a value of 380 will become 20. This
    /// allows you to cycle through hues easily by providing a steadily
    /// increasing variable."
    /// </summary>
    public static double WrapHue(double h)
    {
      h = JsRound(h) % 360;
      return h < 0 ? h + 360 : h;
    }

    /// <summary>
    /// This colour's HSL form, as 3.3.9's <c>RGBtoHSL</c> computes it: hue a
    /// whole number of degrees 0–359, saturation/lightness 0–1 fractions, and a
    /// gray's hue 0, where 4.0 starts it at NaN.
    /// </summary>
    public (double h, double s, double l) ToHsl()
    {
      double r = R / 255, g = G / 255, b = B / 255;
      double maxVal = Math.Max(r, Math.Max(g, b)), minVal = Math.Min(r, Math.Min(g, b));
      double h = 0, s = 0, l = (minVal + maxVal) / 2;
      double d = maxVal - minVal;
      if (d != 0)
      {
        // 3.3.9's formula. 4.0's RGBtoHSL has the CSSWG form, (maxVal - l) / min(l, 1 - l),
        // which agrees but for float tails: #abc's saturation is 0.25 there, 0.25000000000000017 here.
        s = l > 0.5 ? d / (2 - maxVal - minVal) : d / (maxVal + minVal);
        if (maxVal == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (maxVal == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h *= 60;
      }
      if (h >= 360) h -= 360;
      return (JsRound(h), s, l);
    }

    /// <summary>
    /// Build an LCH-backed colour (reference <c>colour.ts</c>'s <c>LCHtoValidsRGB</c>
    /// path): stores the canonical <paramref name="l"/> (0–1+),
    /// <paramref name="c"/> (0–132+), <paramref name="h"/> (degrees) and
    /// <paramref name="a"/> (0–1), and computes its gamut-clamped sRGB channels.
    /// </summary>
    public static ColourValue FromLch(double l, double c, double h, double a = 1)
    {
      var (r, g, b) = LchToValidSrgb(l, c, h);
      return new ColourValue(r, g, b, a, l, c, h);
    }

    // D50 white point and CSS Color 4 conversion matrices (reference `colour.ts`,
    // `sRGBtoXYZ`, `XYZtosRGB`, `D65toD50`, `D50toD65`, `kappa`, `epsilon`).
    private const double D50X = 0.9642956764295677;
    private const double D50Y = 1.0;
    private const double D50Z = 0.8251046025104602;
    private const double Kappa = 24389.0 / 27.0;
    private const double Epsilon = 216.0 / 24389.0;

    private static double Cbrt(double x)
    {
      if (x == 0) return x;
      return x < 0 ? -Math.Pow(-x, 1.0 / 3.0) : Math.Pow(x, 1.0 / 3.0);
    }

    private static double SrgbToLinear(double val)
      => val < 0.04045 ? val / 12.92 : Math.Pow((val + 0.055) / 1.055, 2.4);

    private static double LinearToSrgb(double val)
    {
      double abs = Math.Abs(val);
      if (abs > 0.0031308)
      {
        double s = val < 0 ? -1.0 : 1.0;
        return s * (1.055 * Math.Pow(abs, 1.0 / 2.4) - 0.055);
      }
      return 12.92 * val;
    }

    private static (double l, double c, double h) SrgbToLch(double r, double g, double b)
    {
      double lr = SrgbToLinear(r / 255.0);
      double lg = SrgbToLinear(g / 255.0);
      double lb = SrgbToLinear(b / 255.0);

      double x65 = 0.41239079926595934 * lr + 0.357584339383878 * lg + 0.1804807884018343 * lb;
      double y65 = 0.21263900587151027 * lr + 0.715168678767756 * lg + 0.07219231536073371 * lb;
      double z65 = 0.01933081871559182 * lr + 0.11919477979462598 * lg + 0.9505321522496607 * lb;

      double x50 = 1.0479298208405488 * x65 + 0.022946793341019088 * y65 - 0.05019222954313557 * z65;
      double y50 = 0.029627815688159344 * x65 + 0.990434484573249 * y65 - 0.01707382502938514 * z65;
      double z50 = -0.009243058152591178 * x65 + 0.015055144896577895 * y65 + 0.7518742899580008 * z65;

      double sx = x50 / D50X, sy = y50 / D50Y, sz = z50 / D50Z;
      double fx = sx > Epsilon ? Cbrt(sx) : (Kappa * sx + 16.0) / 116.0;
      double fy = sy > Epsilon ? Cbrt(sy) : (Kappa * sy + 16.0) / 116.0;
      double fz = sz > Epsilon ? Cbrt(sz) : (Kappa * sz + 16.0) / 116.0;

      double labL = 116.0 * fy - 16.0;
      double labA = 500.0 * (fx - fy);
      double labB = 200.0 * (fy - fz);

      double hue = Math.Atan2(labB, labA) * 180.0 / Math.PI;
      return (labL / 100.0, Math.Sqrt(labA * labA + labB * labB), hue >= 0 ? hue : hue + 360.0);
    }

    private static (double r, double g, double b) LchToSrgb(double l, double c, double h)
    {
      double labL = l * 100.0;
      double rad = h * Math.PI / 180.0;
      double labA = c * Math.Cos(rad);
      double labB = c * Math.Sin(rad);

      double f1 = (labL + 16.0) / 116.0;
      double f0 = labA / 500.0 + f1;
      double f2 = f1 - labB / 200.0;

      double f0Cubed = f0 * f0 * f0;
      double f2Cubed = f2 * f2 * f2;
      double x50 = (f0Cubed > Epsilon ? f0Cubed : (116.0 * f0 - 16.0) / Kappa) * D50X;
      double y50 = (labL > Kappa * Epsilon ? f1 * f1 * f1 : labL / Kappa) * D50Y;
      double z50 = (f2Cubed > Epsilon ? f2Cubed : (116.0 * f2 - 16.0) / Kappa) * D50Z;

      double x65 = 0.9554734527042182 * x50 - 0.023098536874261423 * y50 + 0.0632593086610217 * z50;
      double y65 = -0.028369706963208136 * x50 + 1.0099954580058226 * y50 + 0.021041398966943008 * z50;
      double z65 = 0.012314001688319899 * x50 - 0.020507696433477912 * y50 + 1.3303659366080753 * z50;

      double lr = 3.2409699419045226 * x65 - 1.537383177570094 * y65 - 0.4986107602930034 * z65;
      double lg = -0.9692436362808796 * x65 + 1.8759675015077202 * y65 + 0.04155505740717559 * z65;
      double lb = 0.05563007969699366 * x65 - 0.20397695888897652 * y65 + 1.0569715142428786 * z65;

      return (LinearToSrgb(lr) * 255.0, LinearToSrgb(lg) * 255.0, LinearToSrgb(lb) * 255.0);
    }

    // 3.3.9's gamut check keeps a 1e-5 margin inside 0..255 so the final
    // midpoint lands strictly inside sRGB rather than clipping to 0 or 255.
    private static bool IsValidSrgb(double r, double g, double b)
      => r >= 1e-5 && r <= 255.0 - 1e-5
      && g >= 1e-5 && g <= 255.0 - 1e-5
      && b >= 1e-5 && b <= 255.0 - 1e-5;

    private static double ClampChannel(double v) => Math.Min(255.0, Math.Max(0.0, v));

    /// <summary>
    /// Binary-searches chroma downward until the LCH colour fits inside sRGB
    /// 0–255, matching reference <c>colour.ts</c>'s <c>LCHtoValidsRGB</c>.
    /// </summary>
    private static (double r, double g, double b) LchToValidSrgb(double l, double c, double h)
    {
      var (r, g, b) = LchToSrgb(l, c, h);
      if (IsValidSrgb(r, g, b)) return (r, g, b);

      // Halving infinity would never end.
      double high = Math.Min(c, double.MaxValue);
      double low = 0;
      double curC = high / 2.0;
      while (high - low > 1e-5)
      {
        (r, g, b) = LchToSrgb(l, curC, h);
        if (IsValidSrgb(r, g, b)) low = curC;
        else high = curC;
        curC = (high + low) / 2.0;
      }
      (r, g, b) = LchToSrgb(l, curC, h);
      return (ClampChannel(r), ClampChannel(g), ClampChannel(b));
    }

    /// <summary>
    /// This colour's CIELAB LCH form: stored values when LCH-backed, otherwise
    /// converted from sRGB (reference <c>colour.ts</c>'s <c>toLCHA</c>).
    /// </summary>
    public (double l, double c, double h) ToLch()
      => HasLch ? (LchL, LchC, LchH) : SrgbToLch(R, G, B);

    /// <summary>
    /// Rotate this colour's LCH hue by <paramref name="degrees"/> (3.3.9's LCH
    /// counterpart to reference <c>colour.ts</c>'s <c>OKLCHRotate</c>). Used by
    /// <c>(complement:)</c> and <c>(palette:)</c>.
    /// </summary>
    public ColourValue LchRotate(double degrees)
    {
      if (degrees < 0) degrees = 360.0 + degrees;
      var (l, c, h) = ToLch();
      return FromLch(l, c, (h + degrees) % 360.0, A);
    }

    /// <summary>
    /// Mix two colours in CIELAB LCH with weights <paramref name="p1"/> and
    /// <paramref name="p2"/> (each 0–1), matching Harlowe 3.3.9's <c>(mix:)</c>
    /// (compare reference <c>colour.ts</c>'s <c>mixLCH</c>: 3.3.9 also divides
    /// the interpolated hue by the blended alpha).
    /// </summary>
    public static ColourValue MixLch(ColourValue c1, double p1, ColourValue c2, double p2)
    {
      double alphaMultiplier = 1.0;
      double total = p1 + p2;
      if (total != 1.0)
      {
        if (total < 1.0) alphaMultiplier = total;
        p1 /= total;
        p2 /= total;
      }

      var (l1, ch1, h1) = c1.ToLch();
      var (l2, ch2, h2) = c2.ToLch();
      double a1 = c1.A, a2 = c2.A;

      if (ch1 < 2.0 || l1 < 0.01 || l1 > 0.99) h1 = h2;
      else if (ch2 < 2.0 || l2 < 0.01 || l2 > 0.99) h2 = h1;

      l1 *= a1; ch1 *= a1;
      l2 *= a2; ch2 *= a2;

      if (h2 - h1 > 180.0) h1 += 360.0;
      else if (h2 - h1 < -180.0) h2 += 360.0;

      double newA = a1 * p1 + a2 * p2;
      double newL = (l1 * p1 + l2 * p2) / newA;
      double newC = (ch1 * p1 + ch2 * p2) / newA;
      double newH = (h1 * p1 + h2 * p2) / newA;
      return FromLch(newL, newC, newH, newA * alphaMultiplier);
    }

    /// <summary>
    /// Additive blend, reference's <c>"+"</c>: per-channel
    /// <c>min(round((l + r) * 0.6), 255)</c>, alpha averaged.
    /// </summary>
    public ColourValue Mix(ColourValue other) => new ColourValue(
      Math.Min(JsRound((R + other.R) * 0.6), 0xFF),
      Math.Min(JsRound((G + other.G) * 0.6), 0xFF),
      Math.Min(JsRound((B + other.B) * 0.6), 0xFF),
      (A + other.A) / 2);

    /// <summary>
    /// 3.3.9's <c>is()</c>: LCH-backed colours compare LCH within 1e-3,
    /// RGB-backed colours compare RGB within 1e-3, and one of each has to have
    /// the very same RGB, so <c>(lch: 0, 0, 0)</c> is <c>black</c> but
    /// <c>(lch: 1, 0, 0)</c>, a hair off, isn't <c>white</c>. Alpha is exact.
    /// </summary>
    public bool EqualsColour(ColourValue other)
    {
      if (other == null) return false;
      if (HasLch != other.HasLch)
        return other.R == R && other.G == G && other.B == B && other.A == A;
      if (HasLch)
      {
        return Math.Abs(other.LchL - LchL) < 1e-3
          && Math.Abs(other.LchC - LchC) < 1e-3
          && Math.Abs(other.LchH - LchH) < 1e-3
          && other.A == A;
      }
      return Math.Abs(other.R - R) < 1e-3
        && Math.Abs(other.G - G) < 1e-3
        && Math.Abs(other.B - B) < 1e-3
        && other.A == A;
    }

    /// <summary>
    /// Hashes on alpha alone. <see cref="EqualsColour"/> compares RGB with a
    /// 1e-3 tolerance, and tolerance-equality isn't transitive — 0 ≈ 0.0009 ≈
    /// 0.0018 ≈ … chains all the way to 255 — so <em>no</em> function of the RGB
    /// components can keep the "equal objects hash equally" contract. Alpha is
    /// the one component compared exactly, so it is the only one safe to hash.
    /// Colours are never hash keys today (datamap keys are Strings), so the
    /// collisions this costs are free.
    /// </summary>
    public override int GetHashCode() => A.GetHashCode();

    public override bool Equals(object obj) => obj is ColourValue c && EqualsColour(c);

    /// <summary>CSS form, reference's <c>toCSSString()</c> RGB branch: <c>rgba(r, g, b, a)</c>.</summary>
    public string ToCssString()
    {
      var sb = new StringBuilder("rgba(");
      sb.Append(HarloweValue.FormatNumber(R)).Append(", ");
      sb.Append(HarloweValue.FormatNumber(G)).Append(", ");
      sb.Append(HarloweValue.FormatNumber(B)).Append(", ");
      sb.Append(HarloweValue.FormatNumber(A)).Append(')');
      return sb.ToString();
    }

    private const string NoColourSource = "(mix:0,black,0,black)";
    private const string NoColourButClearSource = "(mix:0.5,transparent,0.5,transparent)";

    /// <summary>
    /// Save/load source form: the <c>transparent</c> keyword for the value it
    /// names, an <c>(lch: …)</c> call for a colour that came from LCH and that
    /// the call gives back, else an exact <c>(rgb: …)</c> call. The call rounds
    /// its hue to a whole number, in 3.3.9 too, so a <c>(mix:)</c> between two
    /// hues would come back a little off. Saved by its RGB it looks the same,
    /// but its <c>lch</c> is then worked out from that, which for a colour too
    /// strong for a screen is a weaker one. One with no numbers, which only a
    /// <c>(mix:)</c> with no weight makes, is saved as such a mix.
    ///
    /// <para>Deliberately narrower than reference's <c>toSource()</c>, which
    /// returns <c>transparent</c> for <em>any</em> zero-alpha colour and so
    /// resurrects a saved <c>(rgb: 255, 0, 0, 0)</c> as a transparent
    /// <em>black</em>. A load can only be more faithful than the save that fed
    /// it, never less, so there's nothing to match bug-for-bug here.</para>
    /// </summary>
    public string ToSource()
    {
      if (A == 0 && !HasLch && R == 0 && G == 0 && B == 0) return "transparent";
      if (double.IsNaN(R) || double.IsNaN(G) || double.IsNaN(B) || double.IsNaN(A)) return A == 0 ? NoColourButClearSource : NoColourSource;
      if (HasLch)
      {
        if (LchL >= 0 && LchL <= 1 && LchC >= 0 && LchC <= 132
          && LchH >= 0 && LchH < 360 && LchH == Math.Floor(LchH))
        {
          var lchSb = new StringBuilder("(lch:");
          lchSb.Append(HarloweValue.FormatNumber(LchL)).Append(',');
          lchSb.Append(HarloweValue.FormatNumber(LchC)).Append(',');
          lchSb.Append(HarloweValue.FormatNumber(LchH));
          if (A != 1) lchSb.Append(',').Append(HarloweValue.FormatNumber(A));
          return lchSb.Append(')').ToString();
        }
      }
      var sb = new StringBuilder("(rgb:");
      sb.Append(HarloweValue.FormatNumber(R)).Append(',');
      sb.Append(HarloweValue.FormatNumber(G)).Append(',');
      sb.Append(HarloweValue.FormatNumber(B));
      if (A != 1) sb.Append(',').Append(HarloweValue.FormatNumber(A));
      return sb.Append(')').ToString();
    }

    /// <summary>
    /// Data-name access, reference <c>colour.ts</c>'s <c>getProperty</c>:
    /// <c>r</c>/<c>g</c>/<c>b</c> (0–255), <c>a</c> (0–1), <c>h</c> (whole
    /// degrees), <c>s</c>/<c>l</c> (0–1), and <c>lch</c> (a datamap with
    /// <c>l</c>, <c>c</c>, <c>h</c>). Null for unknown names; the caller
    /// reports the error.
    /// </summary>
    public HarloweValue GetProperty(string name)
    {
      switch (name)
      {
        case "r": return HarloweValue.OfNumber(R);
        case "g": return HarloweValue.OfNumber(G);
        case "b": return HarloweValue.OfNumber(B);
        case "a": return HarloweValue.OfNumber(A);
        case "h": case "s": case "l":
        {
          var hsl = ToHsl();
          return HarloweValue.OfNumber(name == "h" ? hsl.h : name == "s" ? hsl.s : hsl.l);
        }
        case "lch":
        {
          var lch = ToLch();
          var map = new Dictionary<DataName, HarloweValue>
          {
            { DataName.Of("l"), HarloweValue.OfNumber(lch.l) },
            { DataName.Of("c"), HarloweValue.OfNumber(lch.c) },
            { DataName.Of("h"), HarloweValue.OfNumber(lch.h) },
          };
          return HarloweValue.OfDatamap(map);
        }
      }
      return null;
    }
  }
}
