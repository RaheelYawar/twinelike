using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Lambdas as 3.3.9 makes and runs them: clauses in any order, a typed
  /// variable's type read when the lambda is made, <c>it</c> and <c>pos</c>
  /// around a <c>(for:)</c> loop, and the errors for a lambda a macro can't
  /// take. Every expected output was measured on real Harlowe 3.3.9, but for
  /// the two differences the last tests name.
  /// </summary>
  public class LambdaSemanticsTests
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
    // A fold lambda's clauses come in any order.
    [InlineData("(print: (folded: _x making _n where _x > 1 via _n + _x, 0, 1, 2, 3))", "5")]
    [InlineData("(print: (folded: _x where _x > 1 making _n via _n + _x, 0, 1, 2, 3))", "5")]
    [InlineData("(print: (folded: _x via _n + _x making _n where _x > 1, 0, 1, 2, 3))", "5")]
    [InlineData("(print: (folded: _x via _n + _x where _x > 1 making _n, 0, 1, 2, 3))", "5")]
    [InlineData("(print: (folded: _x where _x > 1 via _n + _x making _n, 0, 1, 2, 3))", "5")]
    [InlineData("(print: (folded: _x making _n via _n + _x where _x > 1, 0, 1, 2, 3))", "5")]
    [InlineData("(print: (folded: each _x where _x > 1 making _n via _n + _x, 0, 1, 2, 3))", "5")]
    [InlineData("(print: (folded: each _x making _n via _n + _x, 0, 1, 2))", "3")]
    [InlineData("(print: (folded: _x making _n via _n + _x, 0))", "0")]
    [InlineData("(print: (folded: making _n via _n + 1, 5))", "5")]
    // The fold's positions start at 2, the first value being the total.
    [InlineData("(print: (folded: _x making _n via _n + pos, 0, 5, 5))", "5")]
    // `each` takes clauses, and alone accepts every value.
    [InlineData("(print: (find: each num-type _x, 1, 2))", "1,2")]
    [InlineData("(print: (altered: each _x via _x * 2, 1, 2))", "2,4")]
    [InlineData("(print: (sorted: each _x via 0 - _x, 1, 2, 3))", "3,2,1")]
    // A typed variable's type is the one it had when the lambda was made.
    [InlineData("(set: $t to num)(set: $f to $t-type _x where _x > 1)(set: $t to str)(print: (find: $f, 2))", "2")]
    // (for:) filters each time it's applied, and the hook sees `it` as the
    // filter left it, which after an item JavaScript counts as false is what
    // the `where` clause put there.
    [InlineData("(for: _x where _x > 1, 1, 2, 3)[(print: it)]", "33")]
    [InlineData("(for: _x where _x > 1, 3, 2, 1)[(print: it)]", "11")]
    [InlineData("(for: _x where 1 < 2, 0)[(print: it)]", "1")]
    [InlineData("(for: _x where 1 < 2, 1, 0)[(print: it)]", "11")]
    [InlineData("(for: _x where 1 > 2, 0)[x](print: it)", "1")]
    [InlineData("(set: $n to 1)(set: $c to (for: _x where _x > $n, 1, 2, 3))(set: $n to 2)$c[_x]", "3")]
    [InlineData("(for: _x where pos > 1, 4, 5, 6)[_x]", "56")]
    // A lambda inside the hook has its own `pos`.
    [InlineData("(for: each _x, 4, 5)[(print: (find: _y where pos is 1, 7, 8))]", "77")]
    public void Lambda_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // Clauses a macro doesn't take, in 3.3.9's words.
    [InlineData("(print: (folded: _x where _x > 1, 1))", "",
      "The (folded:) macro's 1st value is a \"where ... \" lambda, but should be a \"where ...via ...making ...\" lambda or a \"via ...making ...\" lambda.")]
    [InlineData("(set: $l to _x making _n)(print: (folded: $l, 0, 1))", "",
      "The (folded:) macro's 1st value is a \"making ... \" lambda, but should be a \"where ...via ...making ...\" lambda or a \"via ...making ...\" lambda.")]
    [InlineData("(print: (altered: _x making _n via 1, 1))", "",
      "The (altered:) macro's 1st value is a \"making ... via ... \" lambda, but should be a \"via ...\" lambda or a \"where ...via ...\" lambda.")]
    [InlineData("(print: (find: _x where _x > 1 via _x making _n, 1, 2))", "",
      "The (find:) macro's 1st value (a lambda) should have a 'where' clause, not a 'where' clause, a 'making' clause and a 'via' clause.")]
    [InlineData("(print: (find: each _x where _x > 1 via _x, 1, 2))", "",
      "The (find:) macro's 1st value (a lambda) should have a 'where' clause, not a 'where' clause and a 'via' clause.")]
    // A typed variable given a value of another type.
    [InlineData("(print: (find: num-type _x where _x > 1, 1, 2, \"a\"))", "",
      "I can't set _x to the string \"a\" because it's been restricted to num-type data.")]
    [InlineData("(print: (find: each num-type _x, 1, \"a\"))", "",
      "I can't set _x to the string \"a\" because it's been restricted to num-type data.")]
    [InlineData("(print: (folded: _x making num-type _n via _n + _x, \"a\", 1))", "",
      "I can't set _n to the string \"a\" because it's been restricted to num-type data.")]
    // A type that can't be stored fails the lambda when it's made.
    [InlineData("(print: (find: (?a)-type _x where true, 1))", "",
      "The -type syntax can't have a hook name (like ?this) to its left.")]
    [InlineData("(print: (find: (some of (a: 1, 2))-type _x where true, 1))", "",
      "The -type syntax can't have \"some values\" of a data structure to its left.")]
    // A failing `where` clause in a (for:) first in the composition shows,
    // and the hook renders once in place, without the changers joined after.
    [InlineData("(for: _x where \"x\", 1)+(text-style: \"bold\")[a]", "a",
      "This lambda's 'where' clause must evaluate to true or false, not the string \"x\".")]
    [InlineData("|h>[z](for: _x where \"x\", 1)+(replace: ?h)[a]", "za",
      "This lambda's 'where' clause must evaluate to true or false, not the string \"x\".")]
    [InlineData("|h>[z](for: _x where \"x\", 1)+(append: ?h)[a]", "za",
      "This lambda's 'where' clause must evaluate to true or false, not the string \"x\".")]
    [InlineData("(for: _x where \"x\", 1)+(hidden:)[a]b", "ab",
      "This lambda's 'where' clause must evaluate to true or false, not the string \"x\".")]
    [InlineData("(for: _x where \"x\", 1)+(if: false)[a]b", "ab",
      "This lambda's 'where' clause must evaluate to true or false, not the string \"x\".")]
    [InlineData("(for: _x where \"x\", 1)+(for: each _y, 1, 2)[a]", "a",
      "This lambda's 'where' clause must evaluate to true or false, not the string \"x\".")]
    public void Lambda_ErrorsLikeHarlowe(string source, string expected, string message)
    {
      var buf = RenderRaw(source);
      Assert.Equal(new[] { message }, Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // With another changer first, the failing (for:) ends the changer there,
    // and its error is dropped, as reference's Changer.run returns only the
    // first changer's result.
    [InlineData("(hidden:)+(for: _x where \"x\", 1)[a]b", "b")]
    [InlineData("(if: false)+(for: _x where \"x\", 1)[a]b", "b")]
    [InlineData("(for: each _y, 1, 2)+(for: _x where \"x\", 1)[_y]", "12")]
    public void ALoopFilterFailingAfterAnotherChanger_IsDropped(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    [InlineData("(print: (find: _x where _x > 1 where _x < 3, 1, 2, 3))", "This lambda has two 'where' clauses.")]
    [InlineData("(print: (folded: _x making _n making _m via 1, 0, 1))", "This lambda has two 'making' clauses.")]
    public void ARepeatedClause_IsHarlowesError(string source, string message)
    {
      var errors = Errors(RenderRaw(source));
      Assert.Single(errors);
      Assert.Contains(message, errors[0]);
    }

    [Theory]
    [InlineData("|h>[z](for: _x where _x > 0, 1, 2)+(replace: ?h)[a]", "a")]
    [InlineData("|h>[z](replace: ?h)+(for: _x where \"x\", 1)[a]", "a")]
    [InlineData("(click: ?a)+(for: _x where \"x\", 1)[b]|a>[x]", "x")]
    public void ALoopWithARevisionOrAClick_MatchesHarlowe(string source, string expected)
    {
      // A revision or a click needs the live page, so these render in a
      // story, an error showing as !.
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = source });
      story.StartNode = story.GetPassage("test").Pid;
      var shown = new System.Text.StringBuilder();
      foreach (var entry in new StorySession(story).Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text) shown.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) shown.Append('!');
      Assert.Equal(expected, shown.ToString());
    }

    [Fact]
    public void Pos_IsOnlyInALambda_NotInALoopsHook()
    {
      var buf = RenderRaw("(for: each _x, 4, 5)[(print: pos)]");
      Assert.Equal(string.Empty, buf.Text);
      var expected = "'pos' can only be used in lambdas that aren't 'when' lambdas.";
      Assert.Equal(new[] { expected, expected }, Errors(buf));
    }

    [Fact]
    public void ALambdasType_IsReadWhenTheLambdaIsMade()
    {
      // A type that errors makes the lambda that error.
      var buf = RenderRaw("(set: $f to (1 / 0)-type _x where true)(print: \"ok\")");
      Assert.Equal("ok", buf.Text);
      Assert.Single(Errors(buf));

      // A type that runs the lambda it types reads it before it exists:
      // `$f` is 0 when its own type runs, so making it fails, and so does
      // the call, rather than recursing.
      buf = RenderRaw("(set: $f to each (find: $f, 1)-type _x)(print: (find: $f, 1))");
      Assert.Equal(string.Empty, buf.Text);
      Assert.Equal(2, Errors(buf).Count);
    }

    [Fact]
    public void ALoopFilterFailingBeforeAStyle_RendersThePlainHook()
    {
      // The (for:) ends the changer, so the style after it never applies.
      var buf = RenderRaw("(for: _x where \"x\", 1)+(text-style: \"bold\")[a]");
      Assert.Single(Errors(buf));
      Assert.Equal("a", buf.Text);
      Assert.DoesNotContain(buf.Entries, e => e.Kind == BufferedRenderOutput.Kind.PushStyle);
    }

    [Theory]
    // Measured on 3.3.9: what the renderer reads from the changer comes from
    // what ran, so none of these applies after a failing (for:).
    [InlineData("(for: _x where \"x\", 1)+(live: 1s)[a]b", "!ab")]
    [InlineData("(for: _x where \"x\", 1)+(verbatim:)[(print: 1 + 1)]", "!2")]
    [InlineData("(for: _x where \"x\", 1)+(collapse:)[a   b]", "!a   b")]
    [InlineData("(for: _x where \"x\", 1)+(hook: \"h\")[a](replace: ?h)[b]", "!a")]
    [InlineData("(for: _x where \"x\", 1)+(link: \"go\")[a]b", "!ab")]
    // A failing (for:) first in a changer takes a command's place, so the
    // command doesn't run: measured for a custom command, and 4.0's rule for
    // a built-in one, which 3.3.9 runs anyway.
    [InlineData("(set: $m to (macro: [(output:)[a]]))(for: _x where \"x\", 1)($m:)b", "!b")]
    [InlineData("(for: _x where \"x\", 1)(print: \"a\")b", "!b")]
    [InlineData("(for: _x where \"x\", 1)[[go->b]]", "!")]
    // A custom command runs its changer each time it runs, as in 4.0 (3.3.9
    // can't join (output:) and (for:)).
    [InlineData("(set: $n to 0)(set: $m to (macro: [(output:) + (for: _x where _x > $n, 1, 2, 3)[_x]]))(set: $c to ($m:))(set: $n to 1)$c(set: $n to 2)$c", "233")]
    [InlineData("(set: $m to (macro: [(output:) + (for: each _x, 4, 5)[_x]]))(set: $c to ($m:))(set: $k to 9)(print: $k > 0)$c(print: it)", "true455")]
    // The command keeps its changer without (output:), so a (for:) after it
    // is the command's first changer, and its error takes the command's
    // place, outside changers or not.
    [InlineData("(set: $m to (macro: [(output:) + (for: _x where \"x\", 1)[a]]))($m:)b", "!b")]
    [InlineData("(set: $n to 0)(set: $m to (macro: [(output:) + (for: _x where _x > $n, 1)[a]]))(set: $c to ($m:))(set: $n to \"x\")$c", "!")]
    [InlineData("(set: $n to 0)(set: $m to (macro: [(for: _x where _x > $n, 1) + (output:)[a]]))(set: $c to ($m:))(set: $n to \"x\")$c", "!")]
    [InlineData("(set: $n to 0)(set: $m to (macro: [(for: _x where _x > $n, 1) + (output:)[a]]))(set: $c to ($m:))(set: $n to \"x\")(text-style: \"bold\")$c", "!")]
    [InlineData("(for: _x where \"x\", 1)+(live: 1s)(print: \"a\")b", "!b")]
    // A custom command refuses (live:) or (after:), outside or in, as a
    // built-in one does, and doesn't run.
    [InlineData("(set: $m to (macro: [(output:)[a]]))(set: $c to ($m:))(live: 1s)$c", "!")]
    [InlineData("(set: $m to (macro: [(output:)[a]]))(live: 1s)($m:)b", "!b")]
    [InlineData("(set: $m to (macro: [(output:)+(live: 1s)[a]]))($m:)b", "!b")]
    [InlineData("(set: $m to (macro: [(output:)[a]]))(after: 1s)($m:)b", "!b")]
    [InlineData("(set: $m to (macro: [(output:)+(after: 1s)[a]]))($m:)b", "!b")]
    // (output:) with a (for:), attached to a command, keeps the (for:) to run.
    [InlineData("(set: $n to 0)(set: $inner to (macro: [(output:)[_x]]))(set: $outer to (macro: [(output:) + (for: _x where _x > $n, 1, 2, 3)($inner:)]))(set: $c to ($outer:))(set: $n to 1)$c(set: $n to 2)$c", "233")]
    // A disabled hook's (for:) still runs, setting `it`.
    [InlineData("(if: false)+(for: each _x, 4, 5)[a](print: it)", "5")]
    [InlineData("(for: each _x, 4, 5)+(hidden:)[a](print: it)", "5")]
    public void ALoopFilterFailing_EndsTheChangerForTheRenderer(string source, string expected)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = source });
      story.StartNode = story.GetPassage("test").Pid;
      var shown = new System.Text.StringBuilder();
      foreach (var entry in new StorySession(story).Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text || entry.Kind == BufferedRenderOutput.Kind.Link) shown.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) shown.Append('!');
      Assert.Equal(expected, shown.ToString());
    }

    [Theory]
    // Lambdas compare by identity, as in 3.3.9.
    [InlineData("(set: $f to _x where true)(print: $f is $f)", "true")]
    [InlineData("(set: $l to (a:))(for: each _i, 1, 2)[(set: $l to it + (a: _x where _x > _i))](print: $l's 1st is $l's 2nd)", "false")]
    [InlineData("(set: $a to (a:))(for: each _t, num, str)[(set: $a to it + (a: _t-type _x where true))](print: (ds: $a's 1st, $a's 2nd)'s length)", "2")]
    [InlineData("(print: (_x where true) is (_x where true))", "false")]
    [InlineData("(set: $f to _x where true)(set: $c to (for: $f, 1))(set: $d to (for: $f, 1))(print: $c is $d)", "true")]
    public void Lambdas_CompareByIdentity(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Fact]
    public void ALoopFilterFailingAfterAStyle_KeepsTheStyle()
    {
      // The style ran before the (for:), so the hook is bold, once, with no
      // error. The recording can't show (text-style:)'s bold, so this rests
      // on reference's Changer.run, which runs each changer in turn.
      var buf = RenderRaw("(text-style: \"bold\")+(for: _x where \"x\", 1)[a](print: it)");
      Assert.Empty(Errors(buf));
      Assert.Equal("a1", buf.Text);
      var bold = buf.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.PushStyle);
      Assert.NotNull(bold);
      Assert.True(bold.Style.Bold);
    }

    [Fact]
    public void AFoldsWhereClause_SeesTheFoldsPositions()
    {
      // 4.0 runs the `where` clause inside the fold, with the total bound and
      // the fold's positions, as here. 3.3.9 first filters the values after
      // the total with positions from 1, so it shows 1, and its filter can't
      // read the total.
      var buf = RenderRaw("(print: (folded: making _n via _n + 1 where pos > 1, 0, 1, 2))");
      Assert.Empty(Errors(buf));
      Assert.Equal("2", buf.Text);
    }
  }
}
