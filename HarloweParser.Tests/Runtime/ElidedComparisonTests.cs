using System.Collections.Generic;
using Harlowe.Ast.Body;
using Harlowe.Ast.Expression;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Harlowe.Twee;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Elided comparisons, reference's <c>and</c>/<c>or</c> arm in
  /// <c>ts/twinescript/runner.ts</c>: <c>$a is 3 or 4</c> means
  /// <c>$a is 3 or it is 4</c>, <c>3 and 4 &lt; 5</c> means
  /// <c>5 &gt; 4 and it &gt; 3</c>, and <c>is &lt;</c> is one inequality. Every
  /// expected output was measured on real Harlowe 3.3.9; the bench's
  /// operators suite holds the same cases.
  /// </summary>
  public class ElidedComparisonTests
  {
    private static BufferedRenderOutput RenderRaw(string source, HarloweProfile profile = null)
    {
      profile = profile ?? HarloweProfile.V3;
      var ast = new HarloweBodyParser().Parse(new HarloweTokenizer(profile).Tokenize(source));
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry, Profile = profile };
      registry.Context = ctx;
      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, registry, ctx).Render(ast);
      return buf;
    }

    private static List<string> Errors(BufferedRenderOutput buf)
    {
      var errors = new List<string>();
      foreach (var entry in buf.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors.Add(entry.Content);
      return errors;
    }

    [Theory]
    // The left side holds the comparison: each operand on the right is
    // compared with `it`, the left side's left operand.
    [InlineData("(print: 3 < 4 and 5)", "true")]
    [InlineData("(print: 3 < 4 and 2 and 6)", "false")]
    [InlineData("(print: 2 is 1 + 1 and 2 * 1)", "true")]
    [InlineData("(print: 3 is 3 or 4)", "true")]
    [InlineData("(print: 3 is 4 or 5)", "false")]
    [InlineData("(set: $n to 0)(print: $n is 0 or 1 or 2)", "true")]
    [InlineData("(print: \"a\" is \"b\" or \"a\")", "true")]
    [InlineData("(print: 5 is a num or str)", "true")]
    [InlineData("(print: true is a num or str)", "false")]
    [InlineData("(print: 3 matches num and str)", "false")]
    [InlineData("(print: 3 is in (a:3,4) and (a:3))", "true")]
    [InlineData("(print: (a:1,2) contains 1 and 2)", "true")]
    [InlineData("(print: (a:3,4) contains 3 and 5)", "false")]
    [InlineData("(print: \"abc\" contains \"a\" and \"b\")", "true")]
    [InlineData("(print: (a:3) is not in (a:3,4) and (a:5))", "true")]
    [InlineData("(print: 3 < 4 and 5 + 1)", "true")]
    [InlineData("(print: 3 < 4 or 2)", "true")]
    [InlineData("(print: 5 < 4 or 6)", "true")]
    [InlineData("(print: 1 < 2 and 3 < 4 and 5)(print: it)", "true3")]
    [InlineData("(print: 5 < 2 and 3 < 4 and 1)", "false")]
    [InlineData("(set: $a to 3)(if: $a is 1 or 2 or 3)[yes]", "yes")]
    [InlineData("(print: 2 + 1 is 3 or 4)", "true")]
    // A boolean operand stands for itself.
    [InlineData("(print: 3 is 4 or true)", "true")]
    [InlineData("(print: 3 > 2 and true)", "true")]
    [InlineData("(print: 3 is 4 or true or 5)", "true")]
    // The right side holds the comparison: it runs first, swapped, and each
    // operand on the left is compared with its new left side.
    [InlineData("(print: 3 and 4 < 5)(print: it)", "true5")]
    [InlineData("(print: 6 and 4 < 5)", "false")]
    [InlineData("(print: 3 and 4 and 5 < 6)", "true")]
    [InlineData("(print: 1 and 2 and 3 < 4)(print: it)", "true4")]
    [InlineData("(print: 3 and 4 is in (a:3,4))(print: it)", "true3,4")]
    [InlineData("(print: (a:3,4) and (a:3) contains 3)", "true")]
    [InlineData("(print: 3 and 4 matches num)", "true")]
    [InlineData("(print: \"a\" or \"b\" is \"b\")", "true")]
    [InlineData("(print: \"x\" and true and 4 < 5)", "true")]
    [InlineData("(print: 6 and 7 > 5)", "true")]
    [InlineData("(print: 4 and 7 > 5)", "false")]
    [InlineData("(print: 1 and 2 >= 1)", "true")]
    [InlineData("(print: 1 and 2 <= 1)", "false")]
    [InlineData("(print: (a:1) and (a:2) does not contain 3)", "true")]
    // Swapped, a negated inequality is negated again, as in reference, but
    // the operands on the left aren't: 5 > 4 and 5 <= 10.
    [InlineData("(print: 10 and 4 is not < 5)(print: it)", "true5")]
    [InlineData("(print: 1 and 4 is not < 5)", "false")]
    [InlineData("(print: 1 or 4 is not < 5)", "true")]
    [InlineData("(print: 3 and 6 is not > 5)", "true")]
    [InlineData("(print: 3 and 4 is not > 5)", "false")]
    [InlineData("(print: 3 and 4 is not >= 5)(print: it)", "false5")]
    [InlineData("(print: 7 and 5 is not <= 5)", "true")]
    [InlineData("(print: 7 and 6 is not <= 5)", "false")]
    [InlineData("(print: 9 and 8 is is not < 5)", "false")]
    // Comparisons on both sides, or none, are ordinary.
    [InlineData("(print: 1 < 2 and 3 < 4)", "true")]
    [InlineData("(print: 5 > 3 and < 4)(print: it)", "false5")]
    [InlineData("(set: $a to 5)(print: $a is 5 and is < 10)", "true")]
    [InlineData("(set: $x to 7)(print: $x > 5 and < 10 and > 6)", "true")]
    [InlineData("(set: $n to 5)(print: $n > 1 and < 10 and is not 7)", "true")]
    [InlineData("(print: (3 < 4) and (5 < 6))", "true")]
    // A comparison with nothing on its left compares `it`.
    [InlineData("(print: < 4)", "true")]
    [InlineData("(print: is 0)", "true")]
    [InlineData("(print: (find: _x where _x > 1 and < 3, 1,2,3))", "2")]
    // `is` before an inequality is part of it, and `not` negates it.
    [InlineData("(print: 31 is < 10)", "false")]
    [InlineData("(print: 31 is not >= 10)", "false")]
    [InlineData("(print: 31 is not <= 10)", "true")]
    [InlineData("(print: 3 is not < 4)", "false")]
    [InlineData("(print: 3 is is < 4)", "true")]
    [InlineData("(print: 3 is > 2 and < 4)", "true")]
    [InlineData("(print: 3 is < 4)(print: it)", "true3")]
    [InlineData("(print: 3 is not < 4 and 5)", "false")]
    [InlineData("(print: 4 is not < 5 and 10)", "false")]
    [InlineData("(print: 1 is not > 5 or 7)", "true")]
    [InlineData("(print: 3 is not is < 5)", "false")]
    [InlineData("(print: 3 is not (< 4))", "true")]
    // An operand that is itself a comparison elsewhere in the chain.
    [InlineData("(print: (a:3,4,5)'s 1st > 2 and < 4)", "true")]
    [InlineData("(print: (cond: 1 < 2 and 3, \"y\", \"n\"))", "y")]
    [InlineData("(print: 3 < 4 and (5))", "true")]
    public void Elision_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // "is not" reads two ways in English, so reference won't elide it.
    [InlineData("(print: 3 is not 4 and 5)", "This use of \"is not\" and \"and\" is grammatically ambiguous.")]
    [InlineData("(print: 3 is not 3 or 4)", "This use of \"is not\" and \"or\" is grammatically ambiguous.")]
    [InlineData("(print: 5 is not a num or str)", "This use of \"is not\" and \"or\" is grammatically ambiguous.")]
    [InlineData("(print: 3 and 4 is not 5)", "This use of \"is not\" and \"and\" is grammatically ambiguous.")]
    [InlineData("(print: 3 is not 4 and true)", "This use of \"is not\" and \"and\" is grammatically ambiguous.")]
    [InlineData("(print: 1 and 2 and 3 is not 4)", "This use of \"is not\" and \"and\" is grammatically ambiguous.")]
    [InlineData("(print: 3 is not 4 and 5 or true)", "This use of \"is not\" and \"and\" is grammatically ambiguous.")]
    // `is a` can't be swapped: `typifies` has no precedence in reference.
    [InlineData("(print: 5 and 6 is a num)", "This use of \"is a\" and \"and\" can't be inferred")]
    [InlineData("(print: 3 or 4 is an str)", "This use of \"is an\" and \"or\" can't be inferred")]
    // A comparison and a different and/or: no elision, so a number meets `or`.
    [InlineData("(print: 3 < 4 and 5 or 6)", "or does not apply to a Number")]
    [InlineData("(print: 3 is 3 and 4 is 4 or 5)", "or does not apply to a Number")]
    [InlineData("(print: 3 < 2 and 2 or 5)", "or does not apply to a Number")]
    // A group is one opaque operand.
    [InlineData("(print: (3 < 4) and 5)", "and does not apply to a Number")]
    [InlineData("(print: 3 < 4 and (5 and 6))", "and does not apply to a Number")]
    // `is not in` reverses to itself, as in reference, so the swapped
    // comparison asks whether (a:4) is in 3.
    [InlineData("(print: 5 and 3 is not in (a:4))", "contains does not apply to Number")]
    // The elided comparison fails like any other.
    [InlineData("(print: 2 > 1 and \"a\")", "> does not apply to a String")]
    [InlineData("(print: 3 < 4 and \"x\" and true)", "< does not apply to a String")]
    [InlineData("(print: \"x\" and 3 and 4 < 5)", "> does not apply to a String")]
    [InlineData("(print: 3 and (4 < 5))", "and does not apply to a Number")]
    [InlineData("(print: (3 and 4) and 5 < 6)", "and does not apply to a Number")]
    // 3.3.9 reads a missing right side of + as 0, so this is 1 < 4 there,
    // as for `2 +`; 4.0-unstable's error, under every profile.
    [InlineData("(print: 1 + < 4)", "parse error")]
    // 3.3.9 compares a missing right side as 0; 4.0 errors, and so do we.
    [InlineData("(print: 3 and < 4)", "I need usable code to be right of <.")]
    [InlineData("(set: $a to 20)(print: $a > 1 and < 5 or > 10)", "I need usable code to be right of >.")]
    public void Elision_IsAnErrorWhereHarloweGivesOne(string source, string fragment)
    {
      var errors = Errors(RenderRaw(source));
      Assert.Single(errors);
      Assert.Contains(fragment, errors[0]);
    }

    [Fact]
    public void AnElidedIsA_LeavesItAlone()
    {
      var buf = RenderRaw("(print: 5 and 6 is a num)(print: it)");
      Assert.Single(Errors(buf));
      Assert.Equal("0", buf.Text);
    }

    [Fact]
    public void AnImplicitIt_IsUnsetUnderHarlowe4()
    {
      Assert.Equal("true", RenderRaw("(print: < 4)").Text);
      var errors = Errors(RenderRaw("(print: < 4)", HarloweProfile.V4));
      Assert.Single(errors);
      Assert.Contains("'it' is not yet set", errors[0]);
    }

    [Fact]
    public void TheSwappedComparison_RunsBeforeTheLeftOperands()
    {
      // The swapped comparison, 6 - 1 > 5, runs first and leaves `it` at 5,
      // the value 4 is then compared with.
      var buf = RenderRaw("(print: 4 and 5 < 6 - 1)(print: it)");
      Assert.Empty(Errors(buf));
      Assert.Equal("false5", buf.Text);
    }

    [Theory]
    [InlineData("$a is < 5", "is <")]
    [InlineData("$a is<5", "is <")]
    [InlineData("$a is not >= 5", "is not >=")]
    [InlineData("$a is  not   <= 5", "is not <=")]
    [InlineData("$a is is > 5", "is is >")]
    [InlineData("$a is not is < 5", "is not is <")]
    [InlineData("$a is not > 5", "is not >")]
    [InlineData("$a is is is not is < 5", "is is is not is <")]
    public void IsBeforeAnInequality_LexesAsOneToken(string expression, string spelling)
    {
      var tokens = new HarloweTokenizer(HarloweProfile.V3).Tokenize("(print: " + expression + ")");
      var operators = new List<string>();
      foreach (var t in tokens)
        if (t.Type == TokenType.Operator) operators.Add(t.Value);
      Assert.Equal(new[] { spelling }, operators);
    }

    [Theory]
    // Reference's `ws` stops at a line break, so these stay apart.
    [InlineData("$a is\n< 5", new[] { "is", "<" })]
    [InlineData("$a is not 5", new[] { "is not" })]
    [InlineData("$a is in (a: 5)", new[] { "is in" })]
    [InlineData("$a is nothing", new[] { "is" })]
    public void IsWithoutAnInequality_LexesAsBefore(string expression, string[] expected)
    {
      var tokens = new HarloweTokenizer(HarloweProfile.V3).Tokenize("(print: " + expression + ")");
      var operators = new List<string>();
      foreach (var t in tokens)
        if (t.Type == TokenType.Operator) operators.Add(t.Value);
      Assert.Equal(expected, operators);
    }

    private static IExpressionNode ParseArgument(string source)
    {
      var body = new HarloweBodyParser().Parse(new HarloweTokenizer(HarloweProfile.V3).Tokenize(source));
      return ((MacroNode)body.Children[0]).Arguments[0];
    }

    [Fact]
    public void ThePrefixedInequality_IsCanonicalAndRemembersItsSpelling()
    {
      var node = (BinaryOpNode)ParseArgument("(print: 31 is not >= 10)");
      Assert.Equal("<", node.Operator);
      Assert.Equal("is not >=", node.SourceOperator);
    }

    [Fact]
    public void AComparisonWithNothingOnItsLeft_ComparesAnImplicitIt()
    {
      var node = (BinaryOpNode)ParseArgument("(print: < 4)");
      var it = Assert.IsType<IdentifierNode>(node.Left);
      Assert.Equal("it", it.Name);
      Assert.True(it.Implicit);
    }

    [Fact]
    public void AParenthesisedOperation_IsMarkedGrouped()
    {
      var node = (BinaryOpNode)ParseArgument("(print: (3 < 4) and 5)");
      Assert.True(((BinaryOpNode)node.Left).Grouped);
      Assert.False(node.Grouped);
    }

    [Theory]
    [InlineData("(print: < 4)")]
    [InlineData("(print: $a > 3 and < 10)")]
    [InlineData("(print: $a is < 10)")]
    [InlineData("(print: 31 is not >= 10)")]
    [InlineData("(print: (3 < 4) and 5)")]
    [InlineData("(print: 3 < 4 and (5 and 6))")]
    [InlineData("(print: 3 is (< 4))")]
    [InlineData("(print: (find: _x where _x > 1 and < 3, 1, 2, 3))")]
    [InlineData("(print: 3 < 4 and 5)")]
    [InlineData("(print: 3 and (4 < 5))")]
    [InlineData("(print: (3 and 4) and 5 < 6)")]
    [InlineData("(print: 3 is not (< 4))")]
    [InlineData("(print: 10 and 4 is not < 5)")]
    public void ThePrinter_KeepsWhatElisionDependsOn(string source)
    {
      var body = new HarloweBodyParser().Parse(new HarloweTokenizer(HarloweProfile.V3).Tokenize(source));
      Assert.Equal(source, new MarkupPrinter().Print(body));
    }
  }
}
