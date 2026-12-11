using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Lambdas as values: stored by <c>(set:)</c> and <c>(put:)</c> whatever
  /// keyword they start with, and printed as <c>[A lambda]</c>. Every expected
  /// output was measured on real Harlowe 3.3.9.
  /// </summary>
  public class LambdaValueTests
  {
    private static BufferedRenderOutput RenderRaw(string source)
    {
      var ast = new HarloweBodyParser().Parse(new HarloweTokenizer(HarloweProfile.V3).Tokenize(source));
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry };
      registry.Context = ctx;
      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, registry, ctx).Render(ast);
      return buf;
    }

    private static string Render(string source)
    {
      var buf = RenderRaw(source);
      var errors = new List<string>();
      foreach (var entry in buf.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors.Add(entry.Content);
      Assert.Empty(errors);
      return buf.Text;
    }

    [Theory]
    [InlineData("(set: $f to via it + 1)(print: (altered: $f, 1, 2))", "2,3")]
    [InlineData("(set: $f to each _x)(for: $f, 1, 2)[_x]", "12")]
    [InlineData("(set: $f to where it > 1)(print: (find: $f, 1, 2, 3))", "2,3")]
    [InlineData("(set: $f to where it > 1 via it * 2)(print: (altered: $f, 1, 2, 3))", "1,4,6")]
    [InlineData("(set: $a to 1, $f to via it + 1)(print: (altered: $f, $a))", "2")]
    [InlineData("(set: $f to _x where _x > 1, $g to via it * 3)(print: (altered: $g, ...(find: $f, 1, 2, 3)))", "6,9")]
    public void Set_StoresALambdaThatStartsWithItsKeyword(string source, string expected)
      => Assert.Equal(expected, Render(source));

    [Theory]
    [InlineData("(put: _x where _x > 1 into $f)(print: (find: $f, 1, 2, 3))", "2,3")]
    [InlineData("(put: _x via _x * 2 into $f)(print: (altered: $f, 1, 2))", "2,4")]
    [InlineData("(put: _x making _y via _y + _x into $f)(print: (folded: $f, 1, 2, 3))", "6")]
    [InlineData("(put: via it * 2 into $f)(print: (altered: $f, 1, 2))", "2,4")]
    [InlineData("(put: each _x into $f)(for: $f, 1, 2)[_x]", "12")]
    public void Put_StoresAnyLambda(string source, string expected)
      => Assert.Equal(expected, Render(source));

    [Theory]
    [InlineData("(set: $f to via it)(set: $g to $f)(print: $g is $f)", "true")]
    [InlineData("(set: $f to (via it + 1))(print: (altered: $f, 1))", "2")]
    public void StoredLambda_BehavesAsTheParenthesisedForm(string source, string expected)
      => Assert.Equal(expected, Render(source));

    [Fact]
    public void Lambda_StillCantBeTheOperandOfATighterOperator()
    {
      // The lambda row is looser than everything but `to`/`into`, so a
      // keyword after `is` belongs to no lambda, as in reference.
      var buf = RenderRaw("(print: 1 is via it)");
      bool sawError = false;
      foreach (var entry in buf.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) sawError = true;
      Assert.True(sawError);
    }

    [Theory]
    [InlineData("(print: via it + 1)", "[A lambda]")]
    [InlineData("(set: $f to _x where _x > 1)(print: $f)", "[A lambda]")]
    [InlineData("(set: $f to via it)$f", "[A lambda]")]
    [InlineData("(print: (a: via it, 2))", "[A lambda],2")]
    [InlineData("(print: (a: num-type _x))", "[A typed variable name]")]
    public void Printed_ShowsItsDescriptionWithBrackets(string source, string expected)
      => Assert.Equal(expected, Render(source));

    [Theory]
    [InlineData("(print: (altered: via it * -1 where it is an odd, 1,2,3,4,5,6))", "-1,2,-3,4,-5,6")]
    [InlineData("(print: (altered: _x where _x > 1 via _x * 2, 1,2,3))", "1,4,6")]
    [InlineData("(print: (altered: _x via _x * 2 where _x > 1, 1,2,3))", "1,4,6")]
    public void Altered_LeavesAnItemItsWhereClauseRejects(string source, string expected)
      => Assert.Equal(expected, Render(source));
  }
}
