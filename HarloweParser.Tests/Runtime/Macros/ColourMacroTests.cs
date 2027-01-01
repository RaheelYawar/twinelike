using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// Tests for the LCH colour macros — <c>(lch:)</c>, <c>(lcha:)</c>,
  /// <c>(complement:)</c>, <c>(mix:)</c>, and <c>(palette:)</c> — and the
  /// <c>lch</c> data name on colours, verified against Harlowe 3.3.9's
  /// recorded outputs (reference <c>values.ts</c> and <c>colour.ts</c>).
  /// </summary>
  public class ColourMacroTests
  {
    private static (MacroRegistry reg, MacroContext ctx) Setup()
    {
      var reg = new MacroRegistry();
      StandardMacros.RegisterAll(reg);
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = reg };
      reg.Context = ctx;
      return (reg, ctx);
    }

    private static HarloweValue Eval(string expr)
    {
      var (reg, ctx) = Setup();
      var tokens = new HarloweTokenizer().Tokenize("(_:" + expr + ")");
      var cursor = new TokenCursor(tokens);
      cursor.Advance();
      var node = new HarloweExpressionParser().ParseExpression(cursor);
      return new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker).Evaluate(node);
    }

    private static string Render(string source)
    {
      var ast = new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(source));
      var (reg, ctx) = Setup();
      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, reg, ctx).Render(ast);
      return buf.Text;
    }

    // --- (lch:) / (lcha:) ---

    [Theory]
    [InlineData("(lch: 0.5, 0.3, 40)", "(lch:0.5,0.3,40)", 119.43171098307384, 118.77863145241724, 118.5960864946064, 1.0)]
    [InlineData("(lch: 1, 0, 0)", "(lch:1,0,0)", 254.999998944534, 255.0, 254.99999331131409, 1.0)]
    [InlineData("(lch: 0, 0, 0)", "(lch:0,0,0)", 0.0, 0.0, 0.0, 1.0)]
    [InlineData("(lch: 0.9, 1.3, 120)", "(lch:0.9,1.3,120)", 225.78350483039065, 226.68136270746749, 224.1532547956858, 1.0)]
    [InlineData("(lch: 0.5, 0.3, 400)", "(lch:0.5,0.3,40)", 119.43171098307384, 118.77863145241724, 118.5960864946064, 1.0)]
    [InlineData("(lch: 0.5, 0.3, -40)", "(lch:0.5,0.3,320)", 119.2046693046514, 118.79419306515699, 119.24910446581961, 1.0)]
    [InlineData("(lch: 0.62, 0.2, 200.5, 0.5)", "(lch:0.62,0.2,201,0.5)", 149.39590818811752, 149.89448004655765, 149.9029067442851, 0.5)]
    [InlineData("(lcha: 0.7, 0.4, 90, 0.25)", "(lch:0.7,0.4,90,0.25)", 171.29980228725066, 171.03089320960333, 170.32434958482386, 0.25)]
    [InlineData("(lch: 0.2, 0.05, 359.9)", "(lch:0.2,0.05,0)", 48.366630975553335, 48.26711225139573, 48.29255555608703, 1.0)]
    public void Lch_BuildsExpectedColourAndSource(string expr, string expectedSource, double r, double g, double b, double a)
    {
      var v = Eval(expr);
      Assert.Equal(HarloweValueKind.Colour, v.Kind);
      Assert.Equal(expectedSource, Eval("(source: " + expr + ")").AsString);
      Assert.Equal(r, v.AsColour.R, 10);
      Assert.Equal(g, v.AsColour.G, 10);
      Assert.Equal(b, v.AsColour.B, 10);
      Assert.Equal(a, v.AsColour.A);
    }

    [Theory]
    [InlineData("red", 0.4993187029037085, 92.17458976463152, 38.09769381895195)]
    [InlineData("#abc", 0.7496888787655445, 11.223572245305082, 252.37354320253624)]
    [InlineData("(lch: 0.5, 0.3, 40)", 0.5, 0.3, 40.0)]
    [InlineData("white", 1.0000000139649632, 0.000010331815288315629, 139.08833708507368)]
    [InlineData("black", 0.0, 0.0, 0.0)]
    public void Colour_LchDataName_ReturnsExpectedComponents(string expr, double l, double c, double h)
    {
      Assert.Equal(l, Eval(expr + "'s lch's l").AsNumber, 12);
      Assert.Equal(c, Eval(expr + "'s lch's c").AsNumber, 11);
      Assert.Equal(h, Eval(expr + "'s lch's h").AsNumber, 11);
    }

    [Fact]
    public void Colour_LchDataName_PrintsDatamapInLchOrder()
    {
      Assert.Equal(
        "<table class=datamap><tr><td>`l`</td><td>`0.5`</td></tr><tr><td>`c`</td><td>`0.3`</td></tr><tr><td>`h`</td><td>`40`</td></tr></table>",
        Render("(verbatim-print: (lch: 0.5, 0.3, 40)'s lch)"));
    }

    // --- (complement:) ---

    [Theory]
    [InlineData("red", 0.4993187029037085, 92.17458976463152, 218.09769381895194, 0.000006149337647853859, 131.68535434773506, 152.081266968522, 1.0)]
    [InlineData("blue", 0.5209364949842613, 61.05244715117453, 91.93700654596665, 139.67275235251776, 123.89317778021038, 0.000007010491195154344, 1.0)]
    [InlineData("white", 1.0000000139649632, 0.000010331815288315629, 319.0883370850737, 255.0, 255.0, 255.0, 1.0)]
    [InlineData("grey", 0.5670341163201342, 0.000006475501846748716, 319.08833728108567, 136.00000795106118, 136.00000261256716, 136.0000060877405, 1.0)]
    [InlineData("#abc", 0.7496888787655445, 11.223572245305082, 72.37354320253621, 196.91524749300842, 182.00375267128385, 165.02079720943618, 1.0)]
    [InlineData("(rgba: 10, 200, 30, 0.4)", 0.7056109995989356, 90.75598152252252, 315.7420086064348, 222.70324216690298, 141.0907855734567, 254.99998848731738, 0.4)]
    [InlineData("transparent", 0.0, 0.0, 180.0, 0.0, 0.0, 0.0, 0.0)]
    public void Complement_RotatesLchHueBy180(string input, double l, double c, double h, double r, double g, double b, double a)
    {
      var v = Eval("(complement: " + input + ")");
      Assert.Equal(HarloweValueKind.Colour, v.Kind);
      var col = v.AsColour;
      Assert.Equal(l, col.LchL, 12);
      Assert.Equal(c, col.LchC, 11);
      Assert.Equal(h, col.LchH, 11);
      Assert.Equal(r, col.R, 8);
      Assert.Equal(g, col.G, 8);
      Assert.Equal(b, col.B, 8);
      Assert.Equal(a, col.A);
    }

    [Fact]
    public void Complement_Transparent_SourceIsTransparent()
    {
      Assert.Equal("transparent", Eval("(source: (complement: transparent))").AsString);
    }

    [Fact]
    public void Equality_LchMatchesLch_AndRgbOnlyExactly()
    {
      Assert.True(Eval("(lch: 0.5, 0.3, 40) is (lch: 0.5, 0.3, 40)").AsBool);
      Assert.False(Eval("(complement: (complement: red)) is red").AsBool);
      Assert.True(Eval("(lch: 0, 0, 0) is black").AsBool);
      Assert.True(Eval("black is (lch: 0, 0, 0)").AsBool);
      Assert.False(Eval("(lch: 1, 0, 0) is white").AsBool);
    }

    // --- (mix:) ---

    [Theory]
    [InlineData("(mix: 0.5, red, 0.5, blue)", 0.5101275989439849, 76.61351845790303, 335.01735018245927, 208.84581206247833, 51.161152423041386, 178.91231162700666, 1.0)]
    [InlineData("(mix: 1, #abc, 1, #123)", 0.43699394674602654, 12.505837226041152, 255.94609560668164, 89.04147121181452, 105.36563447407603, 123.18673670039458, 1.0)]
    [InlineData("(mix: 0.2, white, 0.8, black)", 0.20000000279299265, 0.000002066363057663126, 0.0, 48.290818517704444, 48.290815871011816, 48.290814149888526, 1.0)]
    [InlineData("(mix: 0, red, 1, green)", 0.8018091341220067, 102.09637717533828, 134.77172674612342, 24.999544185388793, 230.0000231337972, 24.99984491358318, 1.0)]
    [InlineData("(mix: 1, transparent, 1, red)", 0.4993187029037085, 92.17458976463152, 76.1953876379039, 156.21910727561524, 108.90118350490917, 0.000012507781900587128, 0.5)]
    [InlineData("(mix: 1, yellow, 1, blue)", 0.7055982385453949, 73.11963019788503, 185.9659852938009, 0.000038901500413102136, 194.2906857825181, 179.39163446859834, 1.0)]
    public void Mix_Computes339LchBlend(string expr, double l, double c, double h, double r, double g, double b, double a)
    {
      var v = Eval(expr);
      Assert.Equal(HarloweValueKind.Colour, v.Kind);
      var col = v.AsColour;
      Assert.Equal(l, col.LchL, 12);
      Assert.Equal(c, col.LchC, 11);
      Assert.Equal(h, col.LchH, 11);
      Assert.Equal(r, col.R, 8);
      Assert.Equal(g, col.G, 8);
      Assert.Equal(b, col.B, 8);
      Assert.Equal(a, col.A);
    }

    [Fact]
    public void Mix_SubUnitRatios_ScaleAlphaBySum()
    {
      var col = Eval("(mix: 0.25, red, 0.25, blue)").AsColour;
      Assert.Equal(0.5, col.A, 12);
      Assert.Equal(Eval("(mix: 0.5, red, 0.5, blue)").AsColour.LchH, col.LchH, 12);
    }

    [Fact]
    public void Mix_ZeroZeroRatios_ProducesNaNColourWithoutError()
    {
      var v = Eval("(mix: 0, red, 0, blue)");
      Assert.Equal(HarloweValueKind.Colour, v.Kind);
      Assert.True(double.IsNaN(v.AsColour.LchL));
      Assert.True(double.IsNaN(v.AsColour.A));
    }

    // --- (palette:) ---

    [Theory]
    [InlineData("mono", "black", 0.75, 0.0, 0.65, 0.0, 0.8, 0.0)]
    [InlineData("adjacent", "black", 0.75, 330.0, 0.75, 0.0, 0.75, 30.0)]
    [InlineData("triad", "black", 0.75, 220.0, 0.75, 140.0, 0.75, 180.0)]
    [InlineData("mono", "red", 0.9164395676345695, 38.09769381895195, 0.8164395676345695, 38.09769381895195, 0.9664395676345695, 38.09769381895195)]
    [InlineData("adjacent", "red", 0.9164395676345695, 8.097693818951939, 0.9164395676345695, 38.09769381895194, 0.9164395676345695, 68.09769381895194)]
    [InlineData("triad", "red", 0.9164395676345695, 258.09769381895194, 0.9164395676345695, 178.09769381895194, 0.9164395676345695, 218.09769381895194)]
    [InlineData("mono", "white", 0.7500000418948896, 139.08833708507368, 0.8500000418948895, 139.08833708507368, 0.7000000418948895, 139.08833708507368)]
    [InlineData("mono", "#abc", 0.9998962929218481, 252.37354320253624, 0.8998962929218481, 252.37354320253624, 1.049896292921848, 252.37354320253624)]
    public void Palette_ProducesExpectedFourColourArray(
      string type, string colour,
      double l1, double h1, double l2, double h2, double l3, double h3)
    {
      var v = Eval("(palette: \"" + type + "\", " + colour + ")");
      Assert.Equal(HarloweValueKind.Array, v.Kind);
      var arr = v.AsArray;
      Assert.Equal(4, arr.Count);
      Assert.True(arr[0].Equals(Eval(colour)));

      var c1 = arr[1].AsColour;
      var c2 = arr[2].AsColour;
      var c3 = arr[3].AsColour;
      Assert.Equal(80.0, c1.LchC);
      Assert.Equal(80.0, c2.LchC);
      Assert.Equal(80.0, c3.LchC);
      Assert.Equal(l1, c1.LchL, 12);
      Assert.Equal(h1, c1.LchH, 11);
      Assert.Equal(l2, c2.LchL, 12);
      Assert.Equal(h2, c2.LchH, 11);
      Assert.Equal(l3, c3.LchL, 12);
      Assert.Equal(h3, c3.LchH, 11);
    }

    [Theory]
    [InlineData("(palette: \"MONO\", red)'s length", 4)]
    [InlineData("(palette: \"tri-ad\", red)'s length", 4)]
    public void Palette_TypeNameIsCaseAndDashInsensitive(string expr, double expected)
    {
      Assert.Equal(expected, Eval(expr).AsNumber);
    }

    // --- Validation errors ---

    [Theory]
    [InlineData("(lch: 2, 0, 0)")]
    [InlineData("(lch: -1, 0, 0)")]
    [InlineData("(lch: 0.5, -1, 0)")]
    [InlineData("(lch: 0.5, 133, 0)")]
    [InlineData("(lch: 0.5, 0.3, \"40\")")]
    [InlineData("(lch: 0.5, 0.3)")]
    [InlineData("(lch: 0.5, 0.3, 40, 2)")]
    [InlineData("(complement: \"red\")")]
    [InlineData("(complement:)")]
    [InlineData("(complement: red, blue)")]
    [InlineData("(mix: 50, red, 50, blue)")]
    [InlineData("(mix: 1, red, 2, white)")]
    [InlineData("(mix: 1, red)")]
    [InlineData("(mix: 1, red, 1)")]
    [InlineData("(mix: 1, red, 1, \"blue\")")]
    [InlineData("(mix: -1, red, 1, blue)")]
    [InlineData("(mix: red, 1, blue, 1)")]
    [InlineData("(mix: 1, red, 1, blue, 1, green)")]
    [InlineData("(palette: \"foo\", red)")]
    [InlineData("(palette: red, \"mono\")")]
    [InlineData("(palette: \"mono\")")]
    [InlineData("(palette: \"mono\", \"red\")")]
    [InlineData("(palette: \"mono\", red, blue)")]
    public void InvalidArguments_ReturnError(string expr)
    {
      Assert.True(Eval(expr).IsError);
    }

    // --- Styling & save round-trip ---

    [Fact]
    public void LchAndMix_WorkWithStylingMacros()
    {
      Assert.Equal("x", Render("(text-colour: (lch: 0.5, 0.3, 40))[x]"));
      Assert.Equal("x", Render("(bg: (mix: 1, red, 1, blue))[x]"));
    }

    [Fact]
    public void Lch_ToSource_RoundTrips()
    {
      var v = Eval("(lch: 0.62, 0.2, 200.5, 0.5)");
      string src = v.ToSource();
      Assert.Equal("(lch:0.62,0.2,201,0.5)", src);
      Assert.True(Eval(src).Equals(v));
    }
  }
}
