using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// Tests for the single-argument maths macros sharing <c>MathMacro</c>
  /// (<c>(floor:)</c>, <c>(ceil:)</c>, <c>(trunc:)</c>, <c>(abs:)</c>,
  /// <c>(sign:)</c>, <c>(sqrt:)</c>, <c>(exp:)</c>, <c>(log:)</c>,
  /// <c>(log2:)</c>, <c>(log10:)</c>, <c>(sin:)</c>, <c>(cos:)</c>,
  /// <c>(tan:)</c>) and the two-argument <c>(pow:)</c> (reference
  /// <c>values.ts</c>). <c>(round:)</c> is tested separately — it isn't a
  /// direct <c>Math.*</c> wrapper.
  /// </summary>
  public class MathMacroTests
  {
    private static (MacroRegistry reg, MacroContext ctx) Setup()
    {
      var reg = new MacroRegistry();
      StandardMacros.RegisterAll(reg);
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = reg };
      reg.Context = ctx;
      return (reg, ctx);
    }

    private static HarloweValue Call(MacroRegistry reg, MacroContext ctx, string name, params HarloweValue[] args)
      => reg.Invoke(name, new List<HarloweValue>(args), ctx);

    private static HarloweValue Call1(MacroRegistry reg, MacroContext ctx, string name, double n)
      => Call(reg, ctx, name, HarloweValue.OfNumber(n));

    private static string Render(string source)
    {
      var ast = new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(source));
      var (reg, ctx) = Setup();
      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, reg, ctx).Render(ast);
      return buf.Text;
    }

    [Theory]
    [InlineData("floor", 1.99, 1.0)]
    [InlineData("floor", -1.1, -2.0)]
    [InlineData("floor", 3.0, 3.0)]
    [InlineData("ceil", 1.1, 2.0)]
    [InlineData("ceil", -1.9, -1.0)] // toward +infinity
    [InlineData("ceil", 3.0, 3.0)]
    [InlineData("trunc", 1.5, 1.0)]
    // Toward zero. Reference's own doc example says "(trunc: -3.9) produces 3" —
    // that's a typo in their docs; the real toward-zero result is -3.
    [InlineData("trunc", -3.9, -3.0)]
    [InlineData("trunc", 3.0, 3.0)]
    [InlineData("abs", -4.0, 4.0)]
    [InlineData("abs", 4.0, 4.0)]
    [InlineData("abs", -0.5, 0.5)]
    [InlineData("abs", 0.0, 0.0)]
    [InlineData("sign", -4.0, -1.0)]
    [InlineData("sign", 4.0, 1.0)]
    [InlineData("sign", 0.0, 0.0)]
    [InlineData("sign", -2.5, -1.0)]
    [InlineData("sqrt", 0.0, 0.0)]
    [InlineData("sqrt", 1.0, 1.0)]
    [InlineData("sqrt", 4.0, 2.0)]
    [InlineData("sqrt", 100.0, 10.0)]
    [InlineData("exp", 0.0, 1.0)]
    [InlineData("exp", -800.0, 0.0)]
    [InlineData("log", 1.0, 0.0)]
    [InlineData("log2", 1.0, 0.0)]
    [InlineData("log2", 2.0, 1.0)]
    [InlineData("log2", 4.0, 2.0)]
    [InlineData("log2", 0.5, -1.0)]
    [InlineData("log2", 8.0, 3.0)]
    [InlineData("log10", 1.0, 0.0)]
    [InlineData("log10", 100.0, 2.0)]
    [InlineData("log10", 1000.0, 3.0)]
    [InlineData("log10", 1e21, 21.0)]
    [InlineData("log10", 1e-9, -9.0)]
    [InlineData("sin", 0.0, 0.0)]
    [InlineData("cos", 0.0, 1.0)]
    [InlineData("tan", 0.0, 0.0)]
    public void Computes(string name, double input, double expected)
    {
      var (reg, ctx) = Setup();
      var v = Call1(reg, ctx, name, input);
      Assert.Equal(HarloweValueKind.Number, v.Kind);
      Assert.Equal(expected, v.AsNumber);
    }

    [Theory]
    [InlineData("sqrt", 2.0, 1.4142135623730951)]
    [InlineData("sqrt", 0.5, 0.7071067811865476)]
    [InlineData("sqrt", 1e-9, 0.000031622776601683795)]
    [InlineData("exp", 1.0, 2.718281828459045)]
    [InlineData("exp", -1.0, 0.36787944117144233)]
    [InlineData("exp", 4.0, 54.598150033144236)]
    [InlineData("log", 2.0, 0.6931471805599453)]
    [InlineData("log", 0.5, -0.6931471805599453)]
    [InlineData("log", 100.0, 4.605170185988092)]
    [InlineData("log2", 100.0, 6.643856189774724)]
    [InlineData("log2", 1000.0, 9.965784284662087)]
    [InlineData("log10", 2.0, 0.3010299956639812)]
    [InlineData("log10", 0.5, -0.3010299956639812)]
    [InlineData("sin", 1.0, 0.8414709848078965)]
    [InlineData("sin", 1.5707963267948966, 1.0)]
    [InlineData("cos", 1.0, 0.5403023058681398)]
    [InlineData("cos", 3.14159265, -1.0)]
    [InlineData("tan", 1.0, 1.5574077246549023)]
    [InlineData("tan", 4.0, 1.1578212823495775)]
    public void Computes_Transcendental(string name, double input, double expected)
    {
      var (reg, ctx) = Setup();
      var v = Call1(reg, ctx, name, input);
      Assert.Equal(HarloweValueKind.Number, v.Kind);
      Assert.Equal(expected, v.AsNumber, 12);
    }

    [Theory]
    [InlineData("exp", 800.0, double.PositiveInfinity)]
    [InlineData("exp", 1000.0, double.PositiveInfinity)]
    [InlineData("log", 0.0, double.NegativeInfinity)]
    [InlineData("log2", 0.0, double.NegativeInfinity)]
    [InlineData("log10", 0.0, double.NegativeInfinity)]
    public void Infinities_MatchHarlowe339(string name, double input, double expected)
    {
      var (reg, ctx) = Setup();
      var v = Call1(reg, ctx, name, input);
      Assert.Equal(HarloweValueKind.Number, v.Kind);
      Assert.Equal(expected, v.AsNumber);
    }

    [Theory]
    [InlineData("sqrt", -1.0)]
    [InlineData("sqrt", -0.5)]
    [InlineData("sqrt", -800.0)]
    [InlineData("log", -1.0)]
    [InlineData("log", -0.5)]
    [InlineData("log2", -1.0)]
    [InlineData("log10", -1.0)]
    public void DomainNaN_ReturnsError(string name, double input)
    {
      var (reg, ctx) = Setup();
      var v = Call1(reg, ctx, name, input);
      Assert.True(v.IsError);
    }

    [Theory]
    [InlineData(2.0, 8.0, 256.0)]
    [InlineData(2.0, -1.0, 0.5)]
    [InlineData(0.0, 0.0, 1.0)]
    [InlineData(0.0, -1.0, double.PositiveInfinity)]
    [InlineData(-2.0, 3.0, -8.0)]
    [InlineData(9.0, 0.5, 3.0)]
    [InlineData(10.0, 400.0, double.PositiveInfinity)]
    [InlineData(1e200, 2.0, double.PositiveInfinity)]
    [InlineData(-0.5, 2.0, 0.25)]
    [InlineData(3.0, 3.0, 27.0)]
    public void Pow_Computes(double a, double b, double expected)
    {
      var (reg, ctx) = Setup();
      var v = Call(reg, ctx, "pow", HarloweValue.OfNumber(a), HarloweValue.OfNumber(b));
      Assert.Equal(HarloweValueKind.Number, v.Kind);
      Assert.Equal(expected, v.AsNumber);
    }

    [Theory]
    [InlineData(2.0, 0.5, 1.4142135623730951)]
    [InlineData(1.1, 10.0, 2.5937424601000023)]
    public void Pow_Computes_Fractional(double a, double b, double expected)
    {
      var (reg, ctx) = Setup();
      var v = Call(reg, ctx, "pow", HarloweValue.OfNumber(a), HarloweValue.OfNumber(b));
      Assert.Equal(HarloweValueKind.Number, v.Kind);
      Assert.Equal(expected, v.AsNumber, 12);
    }

    [Fact]
    public void Pow_NegativeBaseFractionalExponent_ReturnsError()
    {
      var (reg, ctx) = Setup();
      var v = Call(reg, ctx, "pow", HarloweValue.OfNumber(-8), HarloweValue.OfNumber(1.0 / 3.0));
      Assert.True(v.IsError);
    }

    [Theory]
    [InlineData("(pow: 2)")]
    [InlineData("(pow: 2, 3, 4)")]
    [InlineData("(pow: \"2\", 3)")]
    [InlineData("(pow: 2, \"3\")")]
    public void Pow_InvalidArguments_ReturnsError(string source)
    {
      var (reg, ctx) = Setup();
      var tokens = new HarloweTokenizer().Tokenize("(_:" + source + ")");
      var cursor = new TokenCursor(tokens);
      cursor.Advance();
      var node = new HarloweExpressionParser().ParseExpression(cursor);
      var v = new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker).Evaluate(node);
      Assert.True(v.IsError);
    }

    [Fact]
    public void Sign_NaN_ReturnsNaN_DoesNotThrow()
    {
      // C# Math.Sign throws ArithmeticException on NaN; the macro must instead
      // return NaN (JS Math.sign(NaN) is NaN), honouring the no-throw policy.
      var (reg, ctx) = Setup();
      Assert.True(double.IsNaN(Call1(reg, ctx, "sign", double.NaN).AsNumber));
    }

    [Fact]
    public void Floor_NaN_PropagatesNaN()
    {
      var (reg, ctx) = Setup();
      Assert.True(double.IsNaN(Call1(reg, ctx, "floor", double.NaN).AsNumber));
    }

    [Fact]
    public void Abs_NegativeInfinity_ReturnsPositiveInfinity()
    {
      var (reg, ctx) = Setup();
      Assert.True(double.IsPositiveInfinity(Call1(reg, ctx, "abs", double.NegativeInfinity).AsNumber));
    }

    [Theory]
    [InlineData("floor")]
    [InlineData("ceil")]
    [InlineData("trunc")]
    [InlineData("abs")]
    [InlineData("sign")]
    [InlineData("sqrt")]
    [InlineData("exp")]
    [InlineData("log")]
    [InlineData("log2")]
    [InlineData("log10")]
    [InlineData("sin")]
    [InlineData("cos")]
    [InlineData("tan")]
    public void NonNumberArg_ReturnsError(string name)
    {
      var (reg, ctx) = Setup();
      var v = Call(reg, ctx, name, HarloweValue.OfString("x"));
      Assert.True(v.IsError);
      Assert.Contains("number", v.ErrorMessage.ToLowerInvariant());
    }

    [Fact]
    public void ErrorArg_PropagatesUnchanged()
    {
      var (reg, ctx) = Setup();
      var v = Call(reg, ctx, "floor", HarloweValue.OfError("bad"));
      Assert.True(v.IsError);
      Assert.Equal("bad", v.ErrorMessage);
    }

    [Fact]
    public void NoArgs_ReturnsArityError()
    {
      var (reg, ctx) = Setup();
      var v = Call(reg, ctx, "abs");
      Assert.True(v.IsError);
      Assert.Contains("argument", v.ErrorMessage);
    }

    [Fact]
    public void TwoArgs_ReturnsArityError()
    {
      var (reg, ctx) = Setup();
      var v = Call(reg, ctx, "abs", HarloweValue.OfNumber(1), HarloweValue.OfNumber(2));
      Assert.True(v.IsError);
      Assert.Contains("argument", v.ErrorMessage);
    }

    [Theory]
    [InlineData("(print: (floor: 3.7))", "3")]
    [InlineData("(print: (SQRT: 4))", "2")]
    [InlineData("(sqrt: 4)", "2")]
    [InlineData("(print: (sqrt: 9) + 1)", "4")]
    [InlineData("(print: (log10: 1000) is 3)", "true")]
    [InlineData("(print: (log: (exp: 1)))", "1")]
    [InlineData("(print: (altered: via (sqrt: it), 1, 4, 9))", "1,2,3")]
    [InlineData("(source: (pow: 2, 3))", "8")]
    public void EndToEnd_RendersRecordedValues(string source, string expected)
    {
      Assert.Equal(expected, Render(source));
    }
  }
}
