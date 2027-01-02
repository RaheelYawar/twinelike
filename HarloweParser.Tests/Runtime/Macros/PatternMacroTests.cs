using System.Diagnostics;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// String patterns, <c>(p:)</c> and its family, and what takes them. Every
  /// expected value was measured on Harlowe 3.3.9 but for the ones that say
  /// they differ.
  /// </summary>
  public class PatternMacroTests
  {
    private static StorySession Session(string body, string next = "")
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "next", RawBody = next });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42);
    }

    /// <summary>The page's text, with each error as "!".</summary>
    private static string Shown(string body) => Shown(Session(body).Render());

    private static string Shown(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var entry in page.Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    private static string FirstError(string body)
    {
      foreach (var entry in Session(body).Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    private static string Listed(string array) => Shown("(print: (joined: \"|\", ..." + array + "))");

    // ----- Matching -----

    [Theory]
    [InlineData("\"egg orb\" matches (p: \"egg\", whitespace, \"orb\")", true)]
    [InlineData("\"abc\" matches (p: \"ab\")", false)]
    [InlineData("(p: \"a\", str) matches \"abc\"", true)]
    [InlineData("\"abc\" is a (p: \"a\", str)", true)]
    [InlineData("3 matches (p: \"3\")", false)]
    [InlineData("\"a.c\" matches (p: \"a.c\")", true)]
    [InlineData("\"abc\" matches (p: \"a.c\")", false)]
    [InlineData("\"\" matches (p: ...digit)", true)]
    [InlineData("\"ab\\n\" matches (p: \"ab\")", false)]
    [InlineData("\"a\\nb\" matches (p: str)", false)]
    [InlineData("\"N/A\" matches (p-either: (p: str, \" Crystal\"), \"N/A\")", true)]
    [InlineData("\"[\" matches (p-either: ...\"[](){}\")", true)]
    [InlineData("\"ab\" matches (p: (p-either: \"a\", \"ab\"), (p-opt: \"b\"))", true)]
    [InlineData("\"A1\" matches (p: uppercase, \"1\", (p-opt: \"A\"))", true)]
    [InlineData("\"y\" matches (p-not: \"y\", \"z\")", false)]
    [InlineData("\"xx\" matches (p-not: \"y\")", false)]
    [InlineData("\"(\" matches (p-not: linebreak)", false)]
    [InlineData("\"\\n\" matches (p-not: \"\")", true)]
    [InlineData("\"aaa\" matches (p-many: 2, \"a\")", true)]
    [InlineData("\"aaaaa\" matches (p-many: 2, 4, \"a\")", false)]
    [InlineData("\"b\" matches (p: (p-many: 0, \"a\"), \"b\")", true)]
    [InlineData("\"b\" matches (p: (p-many: \"a\"), \"b\")", false)]
    [InlineData("\"opus MAGNUM\" matches (p-ins: (p: \"Opus \", (p-either: digit, \"Magnum\")))", true)]
    [InlineData("\"a\" matches (p-ins: uppercase)", true)]
    [InlineData("\"ab\" matches (p: \"a\", (p-before: \"b\"), \"b\")", true)]
    [InlineData("\"ab\" matches (p: \"a\", (p-not-before: \"b\"), \"b\")", false)]
    [InlineData("\"ab\" matches (p: \"a\", (p-start: \"b\"))", false)]
    [InlineData("\"ab\" matches (p: (p-end: \"a\"), \"b\")", false)]
    [InlineData("\"aabc\" is a (p: ...(p-either: \"a\", \"b\"), \"bc\")", true)]
    [InlineData("\"b1\" matches (p: ...(p: (p-opt: \"b\"), (p-opt: \"1\")))", true)]
    [InlineData("\"😀\" matches (p: alnum)", false)]
    [InlineData("\"😀\" matches (p: alnum, alnum)", true)]
    [InlineData("(a: \"ab\", \"ac\") matches (a: ...(p: \"a\", str))", true)]
    [InlineData("(p: \"a\") is (p: \"b\")", true)]
    [InlineData("(p: \"a\") is (p-opt: \"a\")", false)]
    [InlineData("...num is num", true)]
    public void Matches(string test, bool expected)
    {
      Assert.Equal(expected ? "true" : "false", Shown("(print: " + test + ")"));
    }

    [Theory]
    [InlineData("(p:)", "at least 1")]
    [InlineData("(p: 1)", "1st value")]
    [InlineData("(p: num)", "string datatypes like 'digit'")]
    [InlineData("(p: array)", "string-related datatypes, not the array datatype")]
    [InlineData("(p: (p: \"\"), \"a\")", "not a (p:) datatype")]
    [InlineData("(p-not: \"ab\")", "single characters")]
    [InlineData("(p-not: str)", "single characters")]
    [InlineData("(p-many: 2)", "not just min and max")]
    [InlineData("(p-many: 3, 2, \"a\")", "not just min and max")]
    [InlineData("(p-many: \"a\", 2)", "but was also given")]
    [InlineData("(p-many: -1, \"a\")", "1st value")]
    [InlineData("(p-opt: digit-type _a)", "Optional string patterns, like (p-opt:)")]
    [InlineData("(p-many: digit-type _a)", "with a minimum of 0 matches")]
    [InlineData("(p-either: (p: digit-type _a))", "can't have typed variables inside its pattern")]
    [InlineData("(p: digit-type _a, alnum-type _a)", "already a typed temp variable named _a")]
    [InlineData("(print: (str-find: (p: digit-type $a), \"1\"))", "Only typed temp variables")]
    [InlineData("(print: (str-find: (p: digit-type _match), \"1\"))", "_match")]
    [InlineData("(print: (str-find: \"a\", \"a\"))", "1st value")]
    [InlineData("(unpack: 5 into (p: \"A\", digit-type _d))", "isn't a string")]
    [InlineData("(unpack: \"B1\" into (p: \"A\", digit-type _d))", "doesn't match the pattern (p:\"A\",digit-type _d)")]
    [InlineData("(unpack: \"A1\" into (p: \"A\", digit))", "can't store a new value inside the string")]
    [InlineData("(set: (p: \"A\", digit-type _d) to \"A1\")", "just single variables")]
    public void Errors(string source, string message)
    {
      Assert.Contains(message, FirstError(source));
    }

    [Theory]
    [InlineData("(p: \"a\", ...digit)", "(p:\"a\",...digit)")]
    [InlineData("(pattern-many: 1, 2, \"a\")", "(p-many:1,2,\"a\")")]
    [InlineData("(pattern-insensitive: (p: digit-type _x))", "(p-ins:(p:digit-type _x))")]
    [InlineData("(a: ...(p: \"a\"))", "(a:...(p:\"a\"))")]
    public void HasItsCallAsSource(string pattern, string source)
    {
      Assert.Equal(source, Shown("(verbatim-print: (source: " + pattern + "))"));
    }

    [Fact]
    public void Prints_LikeADatatype()
    {
      Assert.Equal("[a (p-opt:) datatype]", Shown("(print: (p-optional: \"a\"))"));
    }

    // ----- Taking text out -----

    [Theory]
    [InlineData("(unpack: \"Dr. Iris Cornea\" into (p: (p-opt: \"Dr. \"), (p: (p-many: alnum)-type _f, whitespace, (p-many: alnum)-type _l)-type _full))_f,_l,_full", "Iris,Cornea,Iris Cornea")]
    [InlineData("(unpack: \"x,y,z\" into (p: str-type _a, \",\", str-type _b))_a|_b", "x|y,z")]
    [InlineData("(unpack: \"A123\" into (p: \"A\", (p-many: 1, 8, digit-type _d)))_d", "3")]
    [InlineData("(unpack: \"ab\" into ...(p: lowercase-type _q))_q", "b")]
    // Two variables of one name, in patterns of their own, keep the first.
    [InlineData("(unpack: \"12\" into (p: digit-type _d, (p: digit-type _d)))_d", "1")]
    [InlineData("(unpack: (a: \"a5\", 6) into (a: (p: \"a\", digit-type _q), num-type _r))_q,_r", "5,6")]
    [InlineData("(unpack: (dm: \"k\", \"a5\") into (dm: \"k\", (p: \"a\", digit-type _q)))_q", "5")]
    // The text is copied, so (move:) leaves the source.
    [InlineData("(set: $s to \"a1b\")(move: $s into (p: \"a\", digit-type _q, \"b\"))_q,$s", "1,a1b")]
    public void Unpack_GivesTypedVariablesTheirText(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Theory]
    [InlineData("(unpack: \"1x\" into (p: digit-type $d, \"x\"))(set: $d to \"7\")$d(set: $d to \"77\")", "7!")]
    // A spread one takes a run again.
    [InlineData("(unpack: \"12x\" into (p: ...digit-type _d, \"x\"))(set: _d to \"345\")_d(set: _d to \"a\")", "345!")]
    // Inside (p-ins:) its type ignores case too.
    [InlineData("(unpack: \"SIDE a\" into (p-ins: \"side \", (p-either: \"A\", \"B\")-type _l))_l(set: _l to \"B\")_l(set: _l to \"c\")", "aB!")]
    [InlineData("(set: (p-many: digit)-type $n to \"12\")(set: $n to \"9\")$n(set: $n to \"x\")", "9!")]
    public void TypedVariables_KeepTheirPattern(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    // ----- The string macros -----

    [Theory]
    [InlineData("(split: (p: \",\", (p-opt: \" \")), \"Rhett, Brett, Brad,Red\")", "Rhett|Brett|Brad|Red")]
    [InlineData("(split: whitespace, \" a b \")", "|a|b")]
    [InlineData("(split: (p-start: \"a\"), \"aab\")", "||b")]
    // An empty match at the start of what's left ends it there.
    [InlineData("(split: (p-opt: \",\"), \"a,b\")", "")]
    [InlineData("(str-find: (p-many: digit), \"a1b22\")", "1|22")]
    [InlineData("(str-find: uppercase, \"aBcD\")", "B|D")]
    [InlineData("(str-find: (p: (p-many: digit), (p-before: (p-either: \"AM\", \"PM\"))), \"42nd at 11PM and 2AM\")", "11|2")]
    [InlineData("(str-find: (p-opt: \"b\"), \"abc\")", "")]
    [InlineData("(string-find: (p: \"x\"), \"\")", "")]
    public void SplitAndFind(string array, string listed)
    {
      Assert.Equal(listed, Listed(array));
    }

    [Theory]
    [InlineData("(trimmed: digit, \"123a456\")", "a")]
    [InlineData("(trimmed: (p: \"a\", \"b\"), \"ababcab\")", "c")]
    [InlineData("(trimmed: (p-start: \"a\"), \"aabaa\")", "abaa")]
    [InlineData("(trimmed: (p-either: \"a\", \"ab\"), \"ab\")", "b")]
    // A JavaScript error in 3.3.9; 4.0 trims.
    [InlineData("(trimmed: whitespace, \" a \")", "a")]
    [InlineData("(str-replaced: digit, \"#\", \"a1b22\")", "a#b##")]
    [InlineData("(str-replaced: 1, (p-many: digit), \"#\", \"a1b22\")", "a#b22")]
    [InlineData("(str-replaced: digit, via \"<\" + it + \">\" + (str: pos), \"a1b2\")", "a<1>1b<2>2")]
    [InlineData("(str-replaced: (p: digit-type _d, alnum-type _e), via _e + _d, \"1a2b\")", "a1b2")]
    [InlineData("(str-replaced: (p-opt: \"b\"), \"-\", \"abc\")", "abc")]
    public void TrimmedAndReplaced(string source, string shown)
    {
      Assert.Equal(shown, Shown("(print: " + source + ")"));
    }

    [Fact]
    public void Find_WithTypedVariables_GivesDatamaps()
    {
      Assert.Equal("World,orld", Shown("(set: $f to (str-find: (p: uppercase, (p-many: lowercase)-type _l), \"Hello World\"))(print: $f's 2nd's match),(print: $f's 2nd's l)"));
    }

    [Fact]
    public void Replaced_LeavesAVariableOfThatNameAlone()
    {
      // 3.3.9 leaves the last match in it.
      Assert.Equal("1!k", Shown("(set: _d to \"k\")(print: (str-replaced: (p: digit-type _d), via _d + \"!\", \"1\"))_d"));
    }

    // ----- Everything else that takes a type -----

    [Fact]
    public void CustomMacros_CheckTheirValues()
    {
      // 3.3.9's custom macros refuse every value for a pattern.
      Assert.Equal("a1!", Shown("(set: _m to (macro: (p: \"a\", digit)-type _v, [(output-data: _v)]))(_m: \"a1\")(_m: \"b\")"));
    }

    [Fact]
    public void Patterns_AreSaved()
    {
      var session = Session("(set: $p to (p: \"a\", (p-many: 1, 2, digit)-type _d))(set: (p-many: digit)-type $n to \"12\")",
        "(print: \"a12\" matches $p)(print: \"a123\" matches $p)(set: $n to \"x\")");
      session.Render();
      session.Goto("next");
      string save = session.SaveGameToString();
      session.Goto("next");
      Assert.True(session.LoadGameFromString(save));
      Assert.Equal("truefalse!", Shown(session.Render()));
    }

    // ----- Limits -----

    [Theory]
    [InlineData("(print: (str-repeated: 40, \"a\") matches (p: ...(p-many: \"a\"), \"b\"))")]
    [InlineData("(print: (str-find: (p: ...(p-many: \"a\"), \"b\"), (str-repeated: 5000, \"a\")))")]
    [InlineData("(print: \"\" matches (p-many: 1000000000, \"\"))")]
    [InlineData("(print: (trimmed: (p: ...(p-many: \"a\"), \"b\"), \"x\" + (str-repeated: 5000, \"a\")))")]
    public void APatternThatWouldTakeForever_IsAnError(string source)
    {
      var time = Stopwatch.StartNew();
      Assert.Equal("!", Shown(source));
      Assert.True(time.ElapsedMilliseconds < 10000, "took " + time.ElapsedMilliseconds + " ms");
    }

    [Fact]
    public void LongStrings_Match()
    {
      Assert.Equal("true", Shown("(print: (str-repeated: 100000, \"ab \") matches (p-many: (p: (p-many: alnum), whitespace)))"));
    }

    [Theory]
    // Each doubles the pattern before it, so 40 would be a trillion parts.
    [InlineData("(for: each _i, ...(range: 1, 40))[(set: $p to (p: $p, $p))]")]
    [InlineData("(for: each _i, ...(range: 1, 400))[(set: $p to (p: $p))]")]
    public void APatternTooLarge_IsAnError(string source)
    {
      Assert.Contains("can't make a pattern this large", FirstError("(set: $p to (p: \"ab\"))" + source));
    }

    // ----- (digit-format:) -----

    [Theory]
    [InlineData("\"###.###\", -1234.5678", "-234.567")]
    [InlineData("\"##0.00\", 0.96", "0.96")]
    [InlineData("\"###,###\", 155500", "155,500")]
    [InlineData("\"### ###.\", 500000", "500 000")]
    [InlineData("\"000\", 5", "005")]
    [InlineData("\"###.###,\", 1255.5", "1.255")]
    [InlineData("\"##,##,###\", 2576881", "25,76,881")]
    // Every digit of the number as it's stored, cut off rather than rounded.
    [InlineData("\"##.##\", 35.3", "35.29")]
    [InlineData("\"0.0000000000000000\", 0.1", "0.1000000000000000")]
    [InlineData("\"\", 5", "")]
    public void DigitFormat(string values, string shown)
    {
      Assert.Equal(shown, Shown("(verbatim-print: (digit-format: " + values + "))"));
    }

    [Theory]
    [InlineData("(digit-format: 1, 1)", "1st value")]
    [InlineData("(digit-format: \"#\", \"a\")", "2nd value")]
    [InlineData("(digit-format: \"#\", 1e21)", "too big")]
    public void DigitFormat_Errors(string source, string message)
    {
      Assert.Contains(message, FirstError(source));
    }
  }
}
