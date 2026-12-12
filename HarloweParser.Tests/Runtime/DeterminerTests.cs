using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Determiners, reference's <c>Determiner</c> in
  /// <c>ts/internaltypes/varref.ts</c> and the <c>comparisonOp</c> wrapper in
  /// <c>ts/twinescript/operations.ts</c>: <c>some of $a is 3</c>,
  /// <c>all of $a &gt; 2</c>, <c>start of $s is "ab"</c>. Every expected
  /// output was measured on real Harlowe 3.3.9; the bench's operators suite
  /// holds the same cases and more.
  /// </summary>
  public class DeterminerTests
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
    // `some` (or `any`) is true when any value is, `all` when every one is,
    // and an empty one is false and true.
    [InlineData("(print: any of (a:1,2) is 2)", "true")]
    [InlineData("(print: (a:1,2)'s any is 2)", "true")]
    [InlineData("(print: (ds:1,2)'s any is 2)", "true")]
    [InlineData("(print: any of \"abc\" is \"c\")", "true")]
    [InlineData("(print: all of (a:3,4) > 2)", "true")]
    [InlineData("(print: some of (a:) is 1)", "false")]
    [InlineData("(print: all of (a:) is 1)", "true")]
    [InlineData("(print: all of (a:) > 1)", "true")]
    [InlineData("(print: some of \"\" is \"\")", "false")]
    [InlineData("(print: all of \"\" is \"x\")", "true")]
    [InlineData("(print: (a:1,2) contains some of (a:2,3))", "true")]
    [InlineData("(print: some of (a:1,2) is in (a:2))", "true")]
    [InlineData("(print: 3 is some of (a:3,4))", "true")]
    [InlineData("(print: \"b\" is some of \"abc\")", "true")]
    [InlineData("(print: (a:3,4)'s all is a num)", "true")]
    [InlineData("(print: some of (a:1,2) matches num)", "true")]
    [InlineData("(print: all of (a:2,4) is a even)", "true")]
    [InlineData("(print: all of (a:2,4) is not a odd)", "true")]
    [InlineData("(print: some of \"a\U0001030E\" is \"\U0001030E\")", "true")]
    [InlineData("(print: (a:1,2)'s some is not 1)", "true")]
    [InlineData("(print: (a:1,2)'s all is not 1)", "false")]
    [InlineData("(print: (a:1,2)'s all is not 3)", "true")]
    [InlineData("(print: all of (a:1,2) is (a:1,2))", "false")]
    [InlineData("(print: some of (a:(a:1),(a:2)) contains 2)", "true")]
    [InlineData("(print: some of (a:\"ab\",\"cd\") contains \"c\")", "true")]
    [InlineData("(print: all of (a:\"ab\",\"cd\") does not contain \"x\")", "true")]
    [InlineData("(print: some of (a:1,2) is not in (a:1,2))", "false")]
    [InlineData("(print: some of (ds:1,2) is 2)", "true")]
    [InlineData("(print: all of (ds:) is 3)", "true")]
    [InlineData("(set: $s to (ds:1,2))(print: $s's all > 0)", "true")]
    [InlineData("(print: some of (a:1,2) is \"1\")", "false")]
    [InlineData("(print: some of (a:\"a\",\"b\") is in \"abc\")", "true")]
    [InlineData("(print: all of (a:\"a\",\"z\") is not in \"abc\")", "false")]
    [InlineData("(set: $x to (a:1,2,3))(print: $x's some is $x's last)", "true")]
    [InlineData("(set: _t to (a:3))(print: _t's all is 3)", "true")]
    [InlineData("(set: $arr to (a:\"x\",\"y\"))(if: some of $arr is \"x\")[yes]", "yes")]
    [InlineData("(print: some of (a:(dm:\"a\",1)) is (dm:\"a\",1))", "true")]
    [InlineData("(print: (a:1,2) is some of (a:(a:1,2),(a:3)))", "true")]
    // `start` and `end` compare every run at that end, the empty one first.
    [InlineData("(print: start of \"abc\" is \"ab\")", "true")]
    [InlineData("(print: start of \"abc\" is \"\")", "true")]
    [InlineData("(print: start of \"ab\" is \"abc\")", "false")]
    [InlineData("(print: end of \"abc\" is \"bc\")", "true")]
    [InlineData("(print: end of (a:1,2,3) is (a:2,3))", "true")]
    [InlineData("(print: (a:1,2) is end of (a:0,1,2))", "true")]
    [InlineData("(print: \"ab\" is start of \"abc\")", "true")]
    [InlineData("(print: start of (a:) is (a:))", "true")]
    [InlineData("(print: start of \"\" is \"\")", "false")]
    [InlineData("(print: start of (a:6,7) is not (a:6))", "false")]
    [InlineData("(print: start of \"abc\" is not \"x\")", "true")]
    [InlineData("(print: start of \"x\" is not \"\")", "false")]
    [InlineData("(print: end of \"abc\" is not \"bc\")", "false")]
    [InlineData("(print: start of \"abc\" matches str)", "true")]
    [InlineData("(print: start of (a:1,2) matches (a:))", "true")]
    [InlineData("(print: end of (a:1,2) matches (a:num))", "true")]
    [InlineData("(print: end of \"abc\" does not match \"abc\")", "false")]
    [InlineData("(print: start of \"\U0001030Eb\" is \"\U0001030E\")", "true")]
    [InlineData("(print: end of \"a\U0001030E\" is \"\U0001030E\")", "true")]
    // Two determiners: `start` or `end` against `some` or `all` cuts its runs
    // from the other one's values.
    [InlineData("(print: some of (a:1) is some of (a:1))", "true")]
    [InlineData("(print: all of (a:1,2) is some of (a:1,2))", "true")]
    [InlineData("(print: some of (a:1,2) is all of (a:2,2))", "true")]
    [InlineData("(print: start of \"abcdef\" is some of \"ag\")", "true")]
    [InlineData("(print: start of \"ab\" is all of \"a\")", "true")]
    [InlineData("(print: start of \"ab\" is not all of \"a\")", "false")]
    [InlineData("(print: start of \"ab\" is not some of \"xy\")", "false")]
    [InlineData("(print: start of \"abc\" is all of (a:\"\",\"a\"))", "false")]
    [InlineData("(print: some of (a: \"a\", \"x\") is start of \"ab\")", "true")]
    [InlineData("(print: all of (a: \"\", \"a\") is start of \"ab\")", "true")]
    [InlineData("(print: end of \"abc\" is some of \"xc\")", "true")]
    [InlineData("(set: $a to (a: 1, 2))(print: $a is $a and its some is 2)", "true")]
    // With elided comparisons, prefixed inequalities and `not`.
    [InlineData("(print: some of (a:1,2) is 1 or 2)", "true")]
    [InlineData("(print: (a:1,2)'s all is 1 or 2)", "false")]
    [InlineData("(print: (a:1,2,3)'s some > 2 and < 4)", "true")]
    [InlineData("(print: some of (a:1,2) is not 1 and is not 2)", "true")]
    [InlineData("(print: some of (a:1,2,3) is > 2)", "true")]
    [InlineData("(print: (a:1,2)'s some is not > 1)", "true")]
    [InlineData("(print: (find: where all of it > 1, (a:2,3), (a:1,2)))", "2,3")]
    [InlineData("(print: not (some of (a:1,2) is 2))", "false")]
    [InlineData("(print: some of (a:1) is 1 is true)", "true")]
    // A datamap's `some` is a data name like any other.
    [InlineData("(print: (dm:\"some\",5)'s some)", "5")]
    [InlineData("(print: any of (dm:\"any\",5))", "5")]
    // The determined value is left as it was.
    [InlineData("(set: $a to (a:1,2))(print: $a's some is 2)(print: $a)", "true1,2")]
    // With `is`, only the run as long as the other value can equal it.
    [InlineData("(print: end of \"\" is (a:))", "true")]
    [InlineData("(print: start of (a: 1, 2) is (a: 1))", "true")]
    [InlineData("(print: end of (a: 1, 2) is not (a: 2))", "false")]
    [InlineData("(print: start of \"ab\" is 5)", "false")]
    [InlineData("(set: $a to (range: 1, 20000))(print: start of $a is (a: 0))", "false")]
    [InlineData("(set: $a to (range: 1, 20000))(print: start of $a is not (a: 0))", "true")]
    [InlineData("(set: $s to (str-repeated: 20000, 'a'))(print: start of $s is 'b')", "false")]
    [InlineData("(set: $s to (str-repeated: 20000, 'a'))(print: end of $s is (str-repeated: 3, 'a'))", "true")]
    // Anything else compares every run, and two determiners every pair.
    [InlineData("(set: $s to (str-repeated: 3000, 'a'))(print: start of $s matches 'b')", "false")]
    [InlineData("(set: $a to (range: 1, 3000))(print: some of $a is some of $a)", "true")]
    public void Determiner_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // Nothing but a comparison can take one.
    [InlineData("(print: some of (a:1))", "The (print:) macro's 1st value, \"some values\" of an array, is not valid data for this macro.")]
    [InlineData("(print: (a:1,2)'s start)", "The (print:) macro's 1st value, \"start values\" of an array, is not valid data for this macro.")]
    [InlineData("(print: (a: 1, any of (a:1)))", "The (a:) macro's 2nd value, \"any value\" of an array, is not valid data for this macro.")]
    [InlineData("(print: (source: some of \"ab\"))", "The (source:) macro's 1st value, \"some values\" of the string \"ab\", is not valid data for this macro.")]
    [InlineData("(set: $a to some of (a:1))", "\"some values\" of an array can't be stored.")]
    [InlineData("(set: num-type $n to all of (a:1))", "doesn't match")]
    [InlineData("(set: $a to (a:1,2))(set: $a's some to 3)", "I can't forcibly alter the 'some' of the array.")]
    [InlineData("(set: $a to \"ab\")(set: $a's end to \"c\")", "I can't forcibly alter the 'end' of the string.")]
    // `start` and `end` go with `is`, `matches` and their negations only.
    [InlineData("(print: some of \"abc\" contains start of \"a\")", "I can't use 'contains' with the 'start' or 'end' of the string \"a\".")]
    [InlineData("(print: end of \"abc\" contains \"c\")", "I can't use 'contains' with the 'start' or 'end' of the string \"abc\".")]
    [InlineData("(print: start of \"abc\" < 3)", "I can't use '<' with the 'start' or 'end' of the string \"abc\".")]
    [InlineData("(print: start of \"abc\" is in \"xabc\")", "I can't use 'is in' with the 'start' or 'end' of the string \"abc\".")]
    [InlineData("(print: start of (a:1,2) is not a num)", "I can't use 'is not a' with the 'start' or 'end' of an array.")]
    [InlineData("(print: start of (a:1,2,3) is start of (a:1))", "I can't compare one value's 'start' or 'end' with another value's 'start' or 'end'.")]
    [InlineData("(print: end of (a:1,2) is end of \"ab\")", "I can't compare one value's 'start' or 'end' with another value's 'start' or 'end'.")]
    // A dataset has no order, so no start or end.
    [InlineData("(print: start of (ds:1,2) is 1)", "You can only access the 'length', 'some', 'any', and 'all' of a dataset.")]
    [InlineData("(print: end of (ds:1) is 1)", "You can only access the 'length', 'some', 'any', and 'all' of a dataset.")]
    public void Determiner_IsAnErrorWhereHarloweGivesOne(string source, string fragment)
    {
      var errors = Errors(RenderRaw(source));
      Assert.Single(errors);
      Assert.Contains(fragment, errors[0]);
    }

    [Theory]
    // A value's own error surfaces as it would alone, even after the answer
    // is known: every value is compared.
    [InlineData("(print: some of (a:1,\"x\") > 0)")]
    [InlineData("(print: some of (a:\"x\") > 1)")]
    [InlineData("(print: some of (a:1,2) contains 1)")]
    [InlineData("(print: some of (a:1,2) does not contain 1)")]
    [InlineData("(print: all of (a: 0, \"x\") > 1)")]
    // Only arrays, strings and datasets have determiners, and the names are
    // case-sensitive.
    [InlineData("(print: some of 2 is 1)")]
    [InlineData("(print: some of (dm:\"A\",1) is 1)")]
    [InlineData("(print: (a:1)'s SOME is 1)")]
    [InlineData("(print: (a:1,2)'s ANY is 2)")]
    [InlineData("(print: some of (a:1)'s length)")]
    [InlineData("(print: (a:1)'s some's 1st)")]
    // Nor do they work with anything but a comparison.
    [InlineData("(print: some of (a:1,2) + 1)")]
    [InlineData("(print: not some of (a:true))")]
    [InlineData("(print: (a: ...some of (a:1,2)))")]
    [InlineData("(print: (str: some of (a:1)))")]
    public void Determiner_ErrorsLikeHarlowe(string source)
    {
      var buf = RenderRaw(source);
      Assert.Single(Errors(buf));
      Assert.Equal(string.Empty, buf.Text);
    }

    [Theory]
    // 3.3.9 checks a custom macro's values against its types, which any-type
    // passes, then stores each without a word when storing fails, so a
    // determiner or hook name leaves its parameter unset: reading it is an
    // error, and a body that doesn't read it runs. A spread parameter holds
    // the values before the last until it has them all.
    [InlineData("(set: $f to (macro: any-type _x, [(output-data: 1)]))(print: ($f: some of (a: 1, 2)))", "1", 0)]
    [InlineData("(set: $f to (macro: any-type _x, [(output-data: _x)]))(print: ($f: some of (a: 1, 2)))", "", 1)]
    [InlineData("(set: $f to (macro: any-type _x, [(output-data: _x is 2)]))(print: ($f: some of (a: 1, 2)))", "", 1)]
    [InlineData("(set: $g to (macro: ...any-type _x, [(output-data: 1)]))(print: ($g: some of (a: 1, 2)))", "1", 0)]
    [InlineData("(set: $g to (macro: ...any-type _x, [(output-data: _x)]))(print: ($g: some of (a: 1, 2)))", "", 1)]
    [InlineData("(set: $g to (macro: ...any-type _x, [(output-data: _x's length)]))(print: ($g: some of (a: 1, 2)))", "", 1)]
    [InlineData("(set: $g to (macro: ...any-type _x, [(output-data: _x's length)]))(print: ($g: 5, some of (a: 1, 2)))", "1", 0)]
    [InlineData("(set: $g to (macro: ...any-type _x, [(output-data: _x's length)]))(print: ($g: 5, 6, some of (a: 1, 2)))", "2", 0)]
    [InlineData("(set: $f to (macro: any-type _x, [(output-data: 1)]))(print: ($f: ?h))", "1", 0)]
    [InlineData("(set: $f to (macro: any-type _x, [(output-data: _x)]))(print: ($f: ?h))", "", 1)]
    // That leaves 3.3.9 an array holding the determiner when a value comes
    // after it, whose length is 1. No array holds one here, so the spread
    // parameter is unset.
    [InlineData("(set: $g to (macro: ...any-type _x, [(output-data: _x's length)]))(print: ($g: some of (a: 1, 2), 5))", "", 1)]
    // A type it isn't refuses it, and so does an array.
    [InlineData("(set: $f to (macro: num-type _x, [(output-data: 1)]))(print: ($f: some of (a: 1, 2)))", "", 1)]
    [InlineData("(set: $f to (macro: ...num-type _x, [(output-data: 1)]))(print: ($f: 5, some of (a: 1, 2)))", "", 1)]
    [InlineData("(set: $f to (macro: str-type _x, [(output-data: 1)]))(print: ($f: ?h))", "", 1)]
    [InlineData("(set: $f to (macro: any-type _x, [(output-data: 1)]))(print: ($f: (a: some of (a: 1, 2))))", "", 1)]
    public void ACustomMacroGivenADeterminer_LeavesItsParameterUnset(string source, string expected, int errorCount)
    {
      var buf = RenderRaw(source);
      Assert.Equal(errorCount, Errors(buf).Count);
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // A type can't be a value that can't be stored.
    [InlineData("(set: $m to (macro: (some of (a: 1))-type _x, [(output-data: 1)]))(print: 'ok')", "ok",
      "The -type syntax can't have \"some values\" of a data structure to its left.")]
    [InlineData("(print: ((all of (a: 1))-type _x)'s datatype is 1)", "",
      "The -type syntax can't have \"all values\" of a data structure to its left.")]
    [InlineData("(print: some of (a: 1) is 1)(set: it-type $x to it)(set: $x to 5)$x", "true5",
      "The -type syntax can't have \"some values\" of a data structure to its left.")]
    [InlineData("(set: $f to (macro: (?h)-type _x, [(output-data: 1)]))(print: 'ok')", "ok",
      "The -type syntax can't have a hook name (like ?this) to its left.")]
    [InlineData("(print: ((?h)-type _y)'s name)", "",
      "The -type syntax can't have a hook name (like ?this) to its left.")]
    public void TypeOfAnUnstorableValue_IsAnError(string source, string expected, string message)
    {
      var buf = RenderRaw(source);
      var errors = Errors(buf);
      Assert.Single(errors);
      Assert.Equal(message, errors[0]);
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // (move:) reads the determiner into `it`, can't store it, and leaves the
    // source as it was.
    [InlineData("(set: $a to (a: 1, 2))(move: $a's some into $b)(print: it)", "", 2)]
    [InlineData("(set: $ds to (ds: 1, 2))(move: $ds's some into $b)(print: it)", "", 2)]
    [InlineData("(set: $a to (a: 1, 2))(move: $a's some into $b)$a", "1,2", 1)]
    [InlineData("(set: $a to (a: 1, 2))(move: $a's start into $b)(print: $a)", "1,2", 1)]
    [InlineData("(set: $a to (a: 1, 2))(print: 2 < 3)(put: $a's all into $b)(print: it)", "true", 2)]
    public void MovingADeterminer_LeavesItInIt(string source, string expected, int errorCount)
    {
      var buf = RenderRaw(source);
      var errors = Errors(buf);
      Assert.Equal(errorCount, errors.Count);
      Assert.EndsWith("can't be stored.", errors[0]);
      Assert.Equal(expected, buf.Text);
    }

    [Fact]
    public void ADeterminerName_CantBeSetUnderHarlowe3_AndAnyIsNoNameUnderHarlowe4()
    {
      var v3 = RenderRaw("(set: $a to (a: 1, 2))(set: $a's any to 3)$a");
      Assert.Equal("1,2", v3.Text);
      Assert.Equal(new[] { "I can't forcibly alter the 'any' of the array." }, Errors(v3));

      var v4 = RenderRaw("(set: $a to (a: 1, 2))(set: $a's any to 3)$a", HarloweProfile.V4);
      Assert.Equal("1,2", v4.Text);
      Assert.Single(Errors(v4));
      Assert.DoesNotContain("forcibly", Errors(v4)[0]);
    }

    [Fact]
    public void ADeterminerComparison_StopsWhenTheRendersWorkBudgetRunsOut()
    {
      // 20,000 values compared with 20,000 is 400 million comparisons, which
      // 3.3.9 would make, freezing the page.
      var buf = RenderRaw("(set: $a to (range: 1, 20000))(print: some of $a is some of $a)");
      Assert.Equal(string.Empty, buf.Text);
      Assert.Equal(new[] { "I was given values too large or nested too deeply to compare." }, Errors(buf));
    }

    [Fact]
    public void ADeterminerComparison_LeavesTheDeterminerInIt()
    {
      // `it` is the comparison's left side, so it can't be printed afterwards.
      var buf = RenderRaw("(print: some of (a:1,2) is 2)(print: it)");
      Assert.Equal("true", buf.Text);
      var errors = Errors(buf);
      Assert.Single(errors);
      Assert.Contains("\"some values\" of an array, is not valid data", errors[0]);
    }

    [Fact]
    public void Any_IsADeterminerUnderHarlowe3Only()
    {
      Assert.Equal("true", RenderRaw("(print: (a:1,2)'s any is 2)").Text);
      Assert.Equal("true", RenderRaw("(print: (ds:1,2)'s any is 2)").Text);

      // 4.0-unstable dropped it, leaving `some`.
      Assert.Single(Errors(RenderRaw("(print: (a:1,2)'s any is 2)", HarloweProfile.V4)));
      Assert.Single(Errors(RenderRaw("(print: (ds:1,2)'s any is 2)", HarloweProfile.V4)));
      Assert.Single(Errors(RenderRaw("(print: any of \"abc\" is \"c\")", HarloweProfile.V4)));
      Assert.Equal("true", RenderRaw("(print: (a:1,2)'s some is 2)", HarloweProfile.V4).Text);
      Assert.Equal("true", RenderRaw("(print: start of \"abc\" is \"ab\")", HarloweProfile.V4).Text);
    }

    [Fact]
    public void ALongDeterminer_ComparesWithoutRecursingPerValue()
    {
      // Values are compared in a loop, so a long array or string is no
      // deeper than a short one.
      var items = new System.Text.StringBuilder("(set: $a to (range: 1, 20000))");
      items.Append("(print: all of $a > 0)(print: some of $a is 20000)(print: end of $a is (a:19999, 20000))");
      items.Append("(set: $s to (str-repeated: 20000, \"a\"))(print: start of $s is \"aaa\")(print: all of $s is \"a\")");
      Assert.Equal("truetruetruetruetrue", RenderRaw(items.ToString()).Text);
    }
  }
}
