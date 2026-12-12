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
    [InlineData("(set: num-type $n to 4)(set: $n to it + 1)$n", "5")]
    [InlineData("(set: const-type $c to 5)(print: it)", "0")]
    // `into` sets it from a source reference reads through a VarRef: a
    // variable, an identifier, or a data name of any value.
    [InlineData("(put: 5 into $a)(print: it)", "0")]
    [InlineData("(print: 2 < 3)(put: (a: 9) into $q)(print: it)", "true2")]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s 1st + 1 into $b)(print: it)", "true2")]
    [InlineData("(print: 2 < 3)(put: it into $d)$d", "true2")]
    [InlineData("(print: 2 < 3)(put: $u into $b)(print: it)", "true0")]
    [InlineData("(set: $a to 3)(move: $a into $b)(print: it)", "3")]
    [InlineData("(unpack: (a: 1, 2) into (a: _p, _q))(print: it)", "0")]
    [InlineData("(set: $a to (a: 1, 2))(unpack: $a into (a: _x, _y))(print: it)", "1,2")]
    [InlineData("(print: 2 < 3)(set: $a to (a: (a: 8)))(unpack: $a's 1st into (a: _x))(print: it)", "true8")]
    [InlineData("(print: 2 < 3)(put: 5 into num-type $n)(print: it)", "true2")]
    [InlineData("(set: $a to 5)(put: $a into num-type $n)(print: it)", "5")]
    [InlineData("(set: $a to (a: 7, 8))(put: $a's 1st into $b)(print: it)", "7")]
    [InlineData("(set: $a to (a: 7, 8))(put: $a's (1 + 1) into $b)(print: it)", "8")]
    [InlineData("(set: $p to (dm: 'n', 4))(put: $p's n into $b)(print: it)", "4")]
    [InlineData("(set: $a to (a: 4, 5))(move: $a into (a: $x, $y))(print: it)", "4,5")]
    [InlineData("(put: (a: 10, 20)'s 1st into $a)(print: it)", "10")]
    [InlineData("(put: \"hello\"'s length into $a)(print: it)", "5")]
    [InlineData("(put: 1st of (a: 10, 20) into $a)(print: it)", "10")]
    [InlineData("(print: (a: 10, 20) contains 10)(put: its 1st into $a)(print: it)", "true10")]
    [InlineData("(print: 2 < 3)(put: (a: (a: 7))'s 1st's 1st into $b)(print: it)", "true7")]
    [InlineData("(print: 2 < 3)(put: \"ab\"'s 1st into $b)(print: it)", "truea")]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s length into $b)(print: it)", "true1")]
    [InlineData("(print: 2 < 3)(put: (ds: 1)'s length into $b)(print: it)", "true1")]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s 1ST into $b)(print: it)", "true1")]
    [InlineData("(print: 2 < 3)(put: red's r into $b)(print: it)", "true230")]
    [InlineData("(print: 2 < 3)(set: $a to (a: 1))(put: 5 into $a's 1st)(print: it)", "true0")]
    [InlineData("(set: $a to (a: 1))(set: $x to 5)(put: $x into $a's 1st)(print: it)", "5")]
    // A lambda sets it to each item, and a comparison in the lambda to its
    // left side.
    [InlineData("(print: (altered: via it * 2, 5))(print: it)", "105")]
    [InlineData("(print: (find: where it > 1, 1, 2, 3))(print: it)", "2,33")]
    [InlineData("(print: (find: _x where _x > 1, 1,2,3))(print: it)", "2,33")]
    [InlineData("(print: (altered: where it > 1 via it * 10, 1, 2, 3))(print: it)", "1,20,303")]
    [InlineData("(print: (sorted: via it * -1, 1, 2))(print: it)", "2,12")]
    [InlineData("(print: (all-pass: _x where _x > 0, 5, 6))(print: it)", "true6")]
    [InlineData("(print: 7 > 1)(print: (altered: via it * 2, 5))", "true10")]
    [InlineData("(print: (altered: _x via (_x + 1) > 0, 5))(print: it)", "true6")]
    // Once a `where` clause has run, `it` is the item again, unless the item
    // is 0, "" or false.
    [InlineData("(print: (find: where its 1st > 0, (a: 1, 2)))(print: it)", "1,21,2")]
    [InlineData("(print: (find: _x where (_x + 1) > 0, 5))(print: it)", "55")]
    [InlineData("(print: (find: _x where 1 < 2, 5))(print: it)", "55")]
    [InlineData("(print: (altered: where its 1st > 5 via its 2nd, (a: 1, 2)))(print: it)", "1,21,2")]
    [InlineData("(print: (altered: _x where 1 < 2 via it, 5))", "5")]
    [InlineData("(print: (find: _x where 1 < 2, 0))(print: it)", "01")]
    [InlineData("(print: (find: _x where 1 < 2, false))(print: it)", "false1")]
    [InlineData("(print: (find: _x where 1 < 2, 0, 3))(print: it)", "0,33")]
    [InlineData("(print: (altered: _x where 1 < 2 via it, 0))", "1")]
    [InlineData("(print: (all-pass: _x where _x > 0, 0))(print: it)", "false0")]
    // A `making` lambda doesn't put `it` back.
    [InlineData("(print: (folded: _x making _t via _t + _x where 7 > 1, 1, 2))(print: it)", "37")]
    // (altered:) runs the `via` clause for an item its `where` clause rejects.
    [InlineData("(print: (altered: _x where false via 3 < 4, 5))(print: it)", "53")]
    [InlineData("(print: (altered: _x where false via 3 < 4, 0))(print: it)", "03")]
    [InlineData("(print: (altered: _x where _x > 9 via _x * 2, 5, 10))(print: it)", "5,2010")]
    // The pass macros and (rotated-to:) run the lambda over every item.
    [InlineData("(print: (some-pass: _x where _x > 0, 1, 2))(print: it)", "true2")]
    [InlineData("(print: (all-pass: _x where _x > 5, 1, 2))(print: it)", "false2")]
    [InlineData("(print: (none-pass: _x where _x > 0, 1, 2))(print: it)", "false2")]
    [InlineData("(print: (rotated-to: _x where _x > 1, 1, 2, 3))(print: it)", "2,3,13")]
    // (for:) runs its lambda over every item before the hook renders.
    [InlineData("(for: each _x, 4, 5)[(print: it)]", "55")]
    public void It_IsWhatHarloweLeftThere(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // A comparison sets `it` even when its right side is an error.
    [InlineData("(print: 2 < (1 / 0))(print: it)", "2", 1)]
    // `to` sets `it` before its value runs, and the value's error leaves it.
    [InlineData("(set: $a to 7)(set: $a to 1 / 0)(print: it)", "7", 1)]
    [InlineData("(set: _t to 1)(print: it)", "", 1)]
    [InlineData("(set: $d to (dm:))(set: $d's k to 5)(print: it)", "", 1)]
    // A source reference reads through a VarRef sets `it` to the read's error.
    [InlineData("(print: 2 < 3)(put: _unset into $a)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(move: _unset into $a)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s 5th into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (dm: 'a', 1)'s b into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: _u's 1st into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (a: (a: 7))'s 2nd's 1st into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s 2ndlast into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s (1.5) into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (dm: 'a', 1)'s 1st into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (dm: 'a', 1)'s (1) into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (text-colour: red)'s foo into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: num's foo into $b)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: pos into $a)(print: it)", "true", 2)]
    [InlineData("(print: 2 < 3)(put: (a: 1, 2)'s (a: 1, 5) into $b)(print: it)", "true", 2)]
    // A name the value can't have makes no VarRef, so `it` stays.
    [InlineData("(print: 2 < 3)(put: (a: 1)'s foo into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s 0th into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s 0thlast into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s (0) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: 1, 2)'s (a: 1, 0) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (dm: 'a', 1)'s (a: 'a', true) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s (a: (a: 1)) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (dm: 'a', 1)'s (a: (a: 'a')) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: 5's (a: (a:)) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: 1)'s LAST into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: 7)'s (\"1\") into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: )'s random into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: \"\"'s random into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: \"ab\"'s foo into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (ds: 1)'s 1st into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (dm: 'a', 1)'s (true) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (dm: '1', 1)'s (1) into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: red's foo into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: true's foo into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (macro: [(output: 1)])'s foo into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: (a: (a: 7))'s 1st's foo into $b)(print: it)", "true2", 1)]
    [InlineData("(print: (a: 1) contains 1)(put: its foo into $b)(print: it)", "true1", 1)]
    // An unknown bare word isn't an identifier.
    [InlineData("(print: 2 < 3)(put: foo into $a)(print: it)", "true2", 1)]
    // A value with no data names makes no VarRef, so `it` stays.
    [InlineData("(print: 2 < 3)(put: 5's 1st into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(put: its 1st into $b)(print: it)", "true2", 1)]
    [InlineData("(print: 2 < 3)(set: $n to 5)(put: $n's 1st into $b)(print: it)", "true0", 1)]
    // `it` goes back to the item even when the `where` clause errors.
    [InlineData("(print: (find: _x where 1 < \"a\", 5))(print: it)", "5", 1)]
    // Every item goes through the lambda, so a later item's error shows.
    [InlineData("(print: (some-pass: _x where _x > 0, 1, \"a\"))", "", 1)]
    [InlineData("(print: (all-pass: _x where _x > 0, 0, \"a\"))", "", 1)]
    [InlineData("(print: (none-pass: _x where _x > 0, 1, \"a\"))", "", 1)]
    [InlineData("(print: (rotated-to: _x where _x > 1, 1, 2, 3, \"a\"))", "", 1)]
    public void It_WithErrors_IsWhatHarloweLeftThere(string source, string expected, int errors)
    {
      var buf = RenderRaw(source);
      Assert.Equal(errors, Errors(buf).Count);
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

    [Fact]
    public void UndoRedoAndLoad_StartThePassageWithItUnset()
    {
      // Each passage shows `it` and then sets it. Reference shows a passage
      // in a new section after an undo, redo or load, so `it` starts unset.
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "Start", RawBody = "(print: it)(print: 5 < 6)" });
      story.AddPassage(new HarlowePassage { Name = "Next", RawBody = "(print: it)(print: 2 < 3)" });
      story.StartNode = story.GetPassage("Start").Pid;
      var session = new StorySession(story);
      Assert.Equal("0true", session.Render().Text);
      Assert.Equal("0true", session.Goto("Next").Text);
      Assert.True(session.SaveGame("slot"));
      Assert.True(session.Undo());
      Assert.Equal("0true", session.Render().Text);
      Assert.True(session.Redo());
      Assert.Equal("0true", session.Render().Text);
      Assert.Equal("0true", session.Goto("Start").Text);
      Assert.True(session.LoadGame("slot"));
      Assert.Equal("0true", session.Render().Text);
    }

    [Fact]
    public void AnIdentifierIntoAVariable_SetsIt()
    {
      // On the second turn, so visits (1) and turns (2) differ.
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "Start", RawBody = "" });
      story.AddPassage(new HarlowePassage { Name = "Next", RawBody = "(put: visits into $a)(print: it)(put: turns into $b)(print: it)" });
      story.StartNode = story.GetPassage("Start").Pid;
      var session = new StorySession(story);
      session.Render();
      Assert.Equal("12", session.Goto("Next").Text);
    }
  }
}
