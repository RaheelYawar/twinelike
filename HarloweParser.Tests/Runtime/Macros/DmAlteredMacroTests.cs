using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(dm-altered:)</c>, reference's <c>dm-altered</c> in
  /// <c>ts/macrolib/datastructures.ts</c>. Every expected output was measured
  /// on real Harlowe 3.3.9; the bench's macros suite holds the same cases.
  /// </summary>
  public class DmAlteredMacroTests
  {
    private static BufferedRenderOutput RenderRaw(string source)
    {
      var profile = HarloweProfile.V3;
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
    // The manual's example: `it` is each entry, and a rejected one keeps its value.
    [InlineData("(verbatim-source: (dm-altered: via its value + 10 where its name is not 'Pluck', (dm: 'Caution', 2, 'Pluck', 5, 'Suspicion', 1)))", "(dm:\"Caution\",12,\"Pluck\",5,\"Suspicion\",11)")]
    [InlineData("(verbatim-source: (dm-altered: _a via 1 where _a's value is a num, (dm: 'a', 5, 'b', 'x', 'c', 7)))", "(dm:\"a\",1,\"b\",\"x\",\"c\",1)")]
    [InlineData("(verbatim-source: (datamap-altered: _e via _e's value * 2, (dm: 'x', 1, 'y', 2)))", "(dm:\"x\",2,\"y\",4)")]
    [InlineData("(verbatim-source: (DM-ALTERED: via its value + 1, (dm: 'a', 1)))", "(dm:\"a\",2)")]
    [InlineData("(verbatim-source: (dm-altered: each _x via _x's value + 1, (dm: 'a', 1)))", "(dm:\"a\",2)")]
    [InlineData("(verbatim-source: (dm-altered: _e via _e's name, (dm: 'b', 1, 'a', 2)))", "(dm:\"a\",\"a\",\"b\",\"b\")")]
    // `pos` counts the names in natural order.
    [InlineData("(verbatim-source: (dm-altered: _e via pos, (dm: 'b', 1, 'a', 2, 'c', 3)))", "(dm:\"a\",1,\"b\",2,\"c\",3)")]
    [InlineData("(verbatim-source: (dm-altered: _e via pos, (dm: 'item10', 1, 'item2', 2, 'item1', 3)))", "(dm:\"item1\",1,\"item2\",2,\"item10\",3)")]
    [InlineData("(verbatim-source: (dm-altered: via its value, (dm:)))", "(dm:)")]
    [InlineData("(print: (dm-altered: via its value, (dm:)) is (dm:))", "true")]
    [InlineData("(verbatim-source: (dm-altered: _e via _e's value + 1 where _e's value is 'x', (dm: 'a', 1)))", "(dm:\"a\",1)")]
    [InlineData("(verbatim-source: (dm-altered: dm-type _e via _e's value, (dm: 'a', 1)))", "(dm:\"a\",1)")]
    [InlineData("(set: _e to 5)(verbatim-source: (dm-altered: _f via _e, (dm: 'a', 1)))", "(dm:\"a\",5)")]
    // Changers and commands can be stored.
    [InlineData("(verbatim-source: (dm-altered: _e via (seed:'a'), (dm: 'a', 1)))", "(dm:\"a\",(seed:\"a\"))")]
    [InlineData("(verbatim-source: (dm-altered: _e via (text-style:'bold'), (dm: 'a', 1)))", "(dm:\"a\",(text-style:\"bold\"))")]
    [InlineData("(print: (dm-altered: _e via _e, (dm: 'a', 1))'s a's value)", "1")]
    // The result is a copy.
    [InlineData("(set: $d to (dm: 'a', (a: 1)))(set: $e to (dm-altered: _e via _e's value, $d))(set: $e's a's 1st to 9)(print: $d's a)", "1")]
    [InlineData("(verbatim-source: (dm-altered: _e via (dm-altered: _f via _f's value + _e's value's x, _e's value), (dm: 'a', (dm: 'x', 1), 'b', (dm: 'x', 2))))", "(dm:\"a\",(dm:\"x\",2),\"b\",(dm:\"x\",4))")]
    [InlineData("(print: (altered: _dm via (dm-altered: _e via _e's value + 1, _dm), (dm: 'a', 1), (dm: 'a', 5))'s 2nd's a)", "6")]
    [InlineData("(set: $m to (dm: 'hp', 50, 'mp', 120))(set: $m to (dm-altered: _s via (min: 100, _s's value), $m))(print: $m's hp + $m's mp)", "150")]
    // The via clause runs for an entry the where clause rejects, as reference's
    // apply() does: it moves `it` and draws from the random stream, and only its
    // result is dropped. Each draws as 3.3.9 does.
    [InlineData("(seed: 'x')(set: $d to (dm-altered: _e where false via (random: 1, 100), (dm: 'a', 1, 'b', 2)))(random: 1, 100)", "47")]
    [InlineData("(seed: 'x')(set: $d to (dm-altered: _e where _e's name is 'a' via (random: 1, 100), (dm: 'a', 1, 'b', 2)))(random: 1, 100)", "47")]
    [InlineData("(set: $d to (dm-altered: _e where false via 3 < 4, (dm: 'a', 1)))(print: it)", "3")]
    [InlineData("(print: (dm-altered: _e where false via _e + 1, (dm: 'a', 1)) is (dm: 'a', 1))", "true")]
    public void DmAltered_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    [InlineData("(print: (dm-altered: _e where _e's value > 1, (dm: 'a', 1)))", "The (dm-altered:) macro's 1st value is a \"where ... \" lambda, but should be a \"via ...\" lambda or a \"where ...via ...\" lambda.")]
    [InlineData("(print: (dm-altered: _e making _m via _m, (dm: 'a', 1)))", "but should be a \"via ...\" lambda or a \"where ...via ...\" lambda.")]
    [InlineData("(print: (dm-altered: (dm: 'a', 1), (dm: 'b', 1)))", "The (dm-altered:) macro's 1st value is a datamap, but should be a \"via ...\" lambda or a \"where ...via ...\" lambda.")]
    [InlineData("(print: (dm-altered: _e via 1, (a: 1)))", "The (dm-altered:) macro's 2nd value is an array, but should be a datamap.")]
    [InlineData("(print: (datamap-altered: _e via 1, 2))", "The (datamap-altered:) macro's 2nd value is the number 2, but should be a datamap.")]
    [InlineData("(print: (dm-altered: _e via _e's value + 'x', (dm: 'a', 1)))", "+ does not apply to Number and String")]
    [InlineData("(print: (dm-altered: _e via _e's value where 1, (dm: 'a', 1)))", "This lambda's 'where' clause must evaluate to true or false, not the number 1.")]
    [InlineData("(print: (dm-altered: num-type _e via 1, (dm: 'a', 1)))", "num-type")]
    [InlineData("(print: (dm-altered: _e via _e's name + 'z', (dm: 1, 'one', 2, 'two')))", "+ does not apply to Number and String")]
    [InlineData("(print: (dm-altered: _e via 1))", "macro 'dm-altered' requires at least 2 argument(s); got 1")]
    [InlineData("(print: (dm-altered: _e via 1, (dm: 'a', 1), (dm: 'b', 2)))", "macro 'dm-altered' accepts at most 2 argument(s); got 3")]
    public void Errors_AsInHarlowe(string source, string message)
    {
      var errors = Errors(RenderRaw(source));
      Assert.Single(errors);
      Assert.Contains(message, errors[0]);
    }

    [Theory]
    // Deliberate: 3.3.9 stores these and prints junk; 4.0-unstable refuses them.
    [InlineData("|a>[x](print: (dm-altered: _e via ?a, (dm: 'a', 1)))", "the hook name ?a")]
    [InlineData("(print: (dm-altered: _e via some of (a: 1), (dm: 'a', 1)))", "\"some values\"")]
    [InlineData("(print: (dm-altered: _e via num-type _z, (dm: 'a', 1)))", "the num-typed variable name, _z")]
    [InlineData("|a>[x](print: (datamap-altered: _e via ?a, (dm: 'a', 1)))", "the hook name ?a")]
    public void AnUnstorableResult_Errors(string source, string what)
    {
      var errors = Errors(RenderRaw(source));
      Assert.Single(errors);
      Assert.StartsWith("(dm-altered:)'s 'via' lambda produced ", errors[0]);
      Assert.Contains(what, errors[0]);
      Assert.EndsWith(", which can't be stored in datamaps.", errors[0]);
    }
  }
}
