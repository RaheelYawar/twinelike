using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// The <c>it</c> keyword as reference Harlowe keeps it: one slot per
  /// passage, never restored. A comparison sets it to its left side, <c>to</c>
  /// to the target's old value, <c>into</c> to a variable source, and a lambda
  /// to each item it runs on. Every expected output was measured on real
  /// Harlowe 3.3.9.
  /// </summary>
  public class ItKeywordTests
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

    private static List<string> Errors(BufferedRenderOutput buf)
    {
      var errors = new List<string>();
      foreach (var entry in buf.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors.Add(entry.Content);
      return errors;
    }

    [Theory]
    // A comparison sets `it` to its left side, and it stays there.
    [InlineData("(print: 2 < 3)(print: it)", "true2")]
    [InlineData("(print: 4 is not 3)(print: it)", "true4")]
    [InlineData("(print: \"ab\" contains \"a\")(print: it)", "trueab")]
    [InlineData("(print: (a:1,2) does not contain 3)(print: it)", "true1,2")]
    [InlineData("(print: 3 is in (a:3))(print: it)", "true3")]
    [InlineData("(print: 3 is a num)(print: it)", "true3")]
    [InlineData("(print: 3 matches num)(print: it)", "true3")]
    [InlineData("(print: (a: 1, 2) is (a: 1, 2))(print: it)", "true1,2")]
    [InlineData("(print: (a: 1 < 2, it))", "true,1")]
    [InlineData("(print: (a: 3 > 2, 4 > 2, it))", "true,true,4")]
    [InlineData("(print: it < 5)(print: it)", "true0")]
    [InlineData("(print: 2 < 3)(print: 1 + it)", "true3")]
    [InlineData("(print: (cond: 4 > 3, it, 0))", "4")]
    [InlineData("(print: 1 < 2)(print: (cond: it is 1, \"y\", \"n\"))", "truey")]
    [InlineData("(print: (a:4,5) contains 4)(print: its length)", "true2")]
    [InlineData("(if: 2 < 3)[(print: it)]", "2")]
    // `to` sets `it` to the target's value before the assignment, and an
    // assignment leaves it there.
    [InlineData("(set: $a to 2)(print: it)", "0")]
    [InlineData("(set: $a to 1)(set: $a to it + 1)(print: it)", "1")]
    [InlineData("(set: $a to 5, $b to 6)(print: it)", "0")]
    [InlineData("(set: $a to (a: 7, 8))(set: $a's 1st to 5)(print: it)", "7")]
    [InlineData("(set: num-type $n to 4)(print: it)", "0")]
    [InlineData("(set: $b to 2 < 3)(print: it)", "2")]
    [InlineData("(set: $a to 2)(set: $b to $a > 1)(print: it)", "2")]
    [InlineData("(print: 2 < 3)(set: $c to it + 1)$c", "true1")]
    // `into` sets it only from a variable source.
    [InlineData("(put: 5 into $a)(print: it)", "0")]
    [InlineData("(print: 2 < 3)(put: it into $d)$d", "true2")]
    [InlineData("(set: $a to 3)(move: $a into $b)(print: it)", "3")]
    [InlineData("(unpack: (a: 1, 2) into (a: _p, _q))(print: it)", "0")]
    // A lambda sets it to each item, and a comparison in the lambda to its
    // left side.
    [InlineData("(print: (altered: via it * 2, 5))(print: it)", "105")]
    [InlineData("(print: (find: where it > 1, 1, 2, 3))(print: it)", "2,33")]
    [InlineData("(print: (find: _x where _x > 1, 1,2,3))(print: it)", "2,33")]
    [InlineData("(print: (altered: where it > 1 via it * 10, 1, 2, 3))(print: it)", "1,20,303")]
    [InlineData("(print: (sorted: via it * -1, 1, 2))(print: it)", "2,12")]
    [InlineData("(print: (all-pass: _x where _x > 0, 5, 6))(print: it)", "true6")]
    [InlineData("(print: 7 > 1)(print: (altered: via it * 2, 5))", "true10")]
    // (for:) runs its lambda over every item before the hook renders.
    [InlineData("(for: each _x, 4, 5)[(print: it)]", "55")]
    public void It_IsWhatHarloweLeftThere(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Fact]
    public void AfterAMakingLambda_ItIsAnError()
    {
      var buf = RenderRaw("(print: (folded: _x making _t via _t + _x, 1, 2))(print: it)");
      Assert.Equal("3", buf.Text);
      var errors = Errors(buf);
      Assert.Single(errors);
      Assert.Contains("I can't use 'it', or an implied 'it', in a \"making ... via ... \" lambda", errors[0]);
    }

    [Fact]
    public void ANewPassage_StartsWithItUnset()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "Start", RawBody = "(print: 2 < 3)(print: it)" });
      story.AddPassage(new HarlowePassage { Name = "Next", RawBody = "(print: it)" });
      story.StartNode = story.GetPassage("Start").Pid;
      var session = new StorySession(story);
      Assert.Equal("true2", session.Render().Text);
      Assert.Equal("0", session.Goto("Next").Text);
    }
  }
}
