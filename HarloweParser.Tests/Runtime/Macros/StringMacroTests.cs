using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(joined:)</c>, <c>(plural:)</c>, <c>(split:)</c>, <c>(trimmed:)</c> and
  /// <c>(str-replaced:)</c>, against what the Harlowe 3.3.9 build does, with
  /// strings to look for. <see cref="PatternMacroTests"/> has the patterns.
  /// </summary>
  public class StringMacroTests
  {
    private static string Shown(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      var text = new StringBuilder();
      foreach (var entry in new StorySession(story, 42).Render().Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    private static string FirstError(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      foreach (var entry in new StorySession(story, 42).Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    private static string Pieces(string split) => Shown("(print: (joined: \"|\", ..." + split + "))");

    private static string Bracketed(string trimmed) => Shown("(print: \"(\" + " + trimmed + " + \")\")");

    // ----- (joined:) -----

    [Theory]
    [InlineData("(print: (joined: \", \", \"a\", \"b\"))", "a, b")]
    [InlineData("(print: (joined: \"-\"))", "")]
    [InlineData("(print: (joined: \"\", \"a\", \"b\"))", "ab")]
    [InlineData("(print: (joined: \"-\", ...(a: \"x\", \"y\", \"z\")))", "x-y-z")]
    public void Joined_PutsTheFirstStringBetweenTheRest(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Theory]
    [InlineData("(print: (joined:))", "at least 1")]
    [InlineData("(print: (joined: \"-\", \"a\", 1))", "3rd value")]
    public void Joined_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    // ----- (plural:) -----

    [Theory]
    [InlineData("2, \"apple\"", "2 apples")]
    [InlineData("1, \"apple\"", "1 apple")]
    [InlineData("-1, \"apple\"", "-1 apple")]
    [InlineData("0, \"apple\"", "0 apples")]
    [InlineData("2, \"child\", \"children\"", "2 children")]
    [InlineData("1, \"child\", \"children\"", "1 child")]
    [InlineData("(num:\"Infinity\"), \"apple\"", "Infinity apples")]
    [InlineData("1e21, \"apple\"", "1e+21 apples")]
    [InlineData("-7, \"apple\"", "-7 apples")]
    [InlineData("-0, \"apple\"", "0 apples")]
    [InlineData("1e-7, \"apple\"", "1e-7 apples")]
    public void Plural_ChoosesTheWord(string args, string shown)
    {
      Assert.Equal(shown, Shown("(print: (plural: " + args + "))"));
    }

    [Theory]
    [InlineData("(print: (plural: 2, \"\"))", "empty strings")]
    [InlineData("(print: (plural: 2, \"a\", \"\"))", "empty strings")]
    [InlineData("(print: (plural: 1.5, \"apple\"))", "1st value")]
    [InlineData("(print: (plural: \"2\", \"apple\"))", "1st value")]
    [InlineData("(print: (plural: 2))", "at least 2")]
    [InlineData("(print: (plural: (num:\"Infinity\") - (num:\"Infinity\"), \"a\"))", "1st value")]
    [InlineData("(print: (plural: 1, \"cat\", \"\"))", "empty strings")]
    public void Plural_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    // ----- (split:) -----

    [Theory]
    [InlineData("(split: \",\", \"a,,b,\")", "a||b")]
    [InlineData("(split: \",\", \",a\")", "|a")]
    [InlineData("(split: \" \", \"a b  c\")", "a|b||c")]
    [InlineData("(split: \"ab\", \"xabyabab\")", "x|y|")]
    [InlineData("(splitted: \"-\", \"a-b\")", "a|b")]
    [InlineData("(split: \"A\", \"aAa\")", "a|a")]
    [InlineData("(split: \".\", \"a.b\")", "a|b")]
    [InlineData("(split: \",\", \"abc\")", "abc")]
    [InlineData("(split: \",\", \",,,\")", "||")]
    [InlineData("(split: \"aa\", \"aaa\")", "|a")]
    [InlineData("(split: \"*\", \"a*b\")", "a|b")]
    [InlineData("(split: \"(.)\", \"a(.)b\")", "a|b")]
    // An empty separator splits by code point, keeping the emoji whole.
    [InlineData("(split: \"\", \"ab\U0001F600\")", "a|b|\U0001F600")]
    public void Split_GivesThePiecesBetweenMatches(string split, string shown)
    {
      Assert.Equal(shown, Pieces(split));
    }

    [Theory]
    [InlineData("(print: (split: \",\", \"\") is (a: \"\"))", "true")]
    [InlineData("(print: (split: \"\", \"\") is (a: \"\"))", "true")]
    [InlineData("(print: (split: \"x\", \"x\") is (a: \"\"))", "true")]
    public void Split_OfAnEmptyString_IsOneEmptyPiece(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Theory]
    [InlineData("(print: (split: 5, \"a\"))", "1st value")]
    [InlineData("(print: (split: \",\"))", "at least 2")]
    [InlineData("(print: (split: num, \"a1b\"))", "string datatypes like 'digit'")]
    // The pattern is made before an empty string is split.
    [InlineData("(print: (split: num, \"\"))", "string datatypes like 'digit'")]
    [InlineData("(print: (split: \"\", (str-repeated: 200001, \"a\")))", "more than 200000")]
    [InlineData("(print: (split: \"a\", (str-repeated: 200001, \"a\")))", "more than 200000")]
    public void Split_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    // ----- (trimmed:) -----

    [Theory]
    [InlineData("(trimmed: \"  a b  \")", "(a b)")]
    [InlineData("(trimmed: \"a\", \"aabaa\")", "(b)")]
    [InlineData("(trimmed: \"ab\", \"ababXab\")", "(X)")]
    [InlineData("(trimmed: \"\", \"  a \")", "(  a )")]
    [InlineData("(trimmed: \"aa\", \"aaa\")", "(a)")]
    [InlineData("(trimmed: \"x\", \"xxx\")", "()")]
    [InlineData("(trimmed: \".\", \"..a..\")", "(a)")]
    [InlineData("(trimmed: \"aba\", \"ababa\")", "(ba)")]
    [InlineData("(trimmed: \"$\", \"$$a$\")", "(a)")]
    public void Trimmed_RemovesTheEnds(string trimmed, string shown)
    {
      Assert.Equal(shown, Bracketed(trimmed));
    }

    [Fact]
    public void Trimmed_UsesJavaScriptsWhitespace()
    {
      // U+FEFF, U+2028 and U+3000 are trimmed, as JavaScript's trim() does; U+0085 isn't.
      Assert.Equal("(a \u0085)", Bracketed("(trimmed: \"\uFEFF a \u0085\")"));
      Assert.Equal("(a)", Bracketed("(trimmed: \"\u2028a\u3000\")"));
      // U+1680 is a space separator in JavaScript; U+180E stopped being one in Unicode 6.3.
      Assert.Equal("(a\u180E)", Bracketed("(trimmed: \"\u1680a\u180E\")"));
    }

    [Theory]
    [InlineData("(print: (trimmed: 5))", "1st value")]
    [InlineData("(print: (trimmed: \"a\", 5))", "2nd value")]
    [InlineData("(print: (trimmed: array, \" a \"))", "string-related datatypes")]
    [InlineData("(print: (trimmed: digit))", "Only a trimming pattern, digit,")]
    public void Trimmed_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    // ----- (str-replaced:) -----

    [Theory]
    [InlineData("\"a\", \"b\", \"banana\"", "bbnbnb")]
    [InlineData("2, \"a\", \"o\", \"banana\"", "bonona")]
    [InlineData("0, \"a\", \"o\", \"banana\"", "banana")]
    [InlineData("(num:\"Infinity\"), \"a\", \"b\", \"aa\"", "bb")]
    [InlineData("\"\", \"x\", \"abc\"", "abc")]
    [InlineData("\"aa\", \"b\", \"aaa\"", "ba")]
    [InlineData("\".\", \"!\", \"a.b.c\"", "a!b!c")]
    [InlineData("\"A\", \"b\", \"aAa\"", "aba")]
    [InlineData("\"a\", _x via _x + \"!\", \"banana\"", "ba!na!na!")]
    [InlineData("\"a\", _x via (str: pos), \"banana\"", "b1n2n3")]
    [InlineData("\"a\", _x via it + \"?\", \"xax\"", "xa?x")]
    [InlineData("1e-7, \"a\", \"o\", \"banana\"", "bonana")]
    [InlineData("\"a\", _m via _m + _m, \"bab\"", "baab")]
    [InlineData("\"1010\", \"X\", \"101010\"", "X10")]
    public void StrReplaced_ReplacesMatches(string args, string shown)
    {
      Assert.Equal(shown, Shown("(print: (str-replaced: " + args + "))"));
    }

    [Fact]
    public void StrReplaced_TheReplacementIsLiteral()
    {
      // No $& substitutions. Compared with is, since a printed $b would read as a variable.
      Assert.Equal("true", Shown("(print: (str-replaced: \"$\", \"$$\", \"a$b\") is \"a$$b\")"));
      Assert.Equal("true", Shown("(print: (str-replaced: \"$&\", \"$1\", \"a$&b\") is \"a$1b\")"));
      Assert.Equal("true", Shown("(print: (str-replaced: \"a\", \"$&$&\", \"xay\") is \"x$&$&y\")"));
    }

    [Theory]
    [InlineData("(print: (replaced: \"a\", \"b\", \"aaa\"))", "bbb")]
    [InlineData("(print: (string-replaced: \"a\", \"b\", \"aaa\"))", "bbb")]
    public void StrReplaced_Aliases(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Theory]
    [InlineData("(print: (str-replaced: -1, \"a\", \"o\", \"banana\"))", "1st value")]
    [InlineData("(print: (str-replaced: 1.5, \"a\", \"o\", \"banana\"))", "1st value")]
    [InlineData("(print: (str-replaced: \"a\", _x via 5, \"banana\"))", "must produce a string")]
    [InlineData("(print: (str-replaced: \"a\", \"b\", \"c\", \"d\"))", "1 too many values")]
    [InlineData("(print: (str-replaced: 1, \"a\", \"b\"))", "needs 1 more value")]
    [InlineData("(print: (str-replaced: \"a\", num, \"abc\"))", "must be a string or lambda")]
    [InlineData("(print: (str-replaced: _x via _x, \"b\", \"abc\"))", "1st value")]
    [InlineData("(print: (str-replaced: \"a\", \"b\", _x via _x))", "final string")]
    [InlineData("(print: (str-replaced: 2, _x via _x, \"b\", \"abc\"))", "search pattern")]
    [InlineData("(print: (str-replaced: \"a\", _x where _x is \"a\", \"abc\"))", "2nd value")]
    [InlineData("(print: (str-replaced: \"a\", \"b\"))", "at least 3")]
    [InlineData("(print: (str-replaced: even, \"b\", \"a1\"))", "string datatypes like 'digit'")]
    [InlineData("(print: (str-replaced: (num:\"Infinity\") - (num:\"Infinity\"), \"a\", \"o\", \"a\"))", "1st value")]
    // A lambda that isn't via-only is refused before any matching.
    [InlineData("(print: (str-replaced: \"z\", _x where _x is \"a\", \"abc\"))", "2nd value")]
    [InlineData("(print: (str-replaced: \"\", _x where _x is \"a\" via \"b\", \"abc\"))", "2nd value")]
    [InlineData("(print: (str-replaced: \"a\", _x via (num: \"q\"), \"abc\"))", "couldn't convert the string \"q\"")]
    // The signature is checked before the arguments shift or the pattern is made.
    [InlineData("(print: (str-replaced: -1, \"a\", \"b\"))", "1st value")]
    [InlineData("(print: (str-replaced: true, \"a\", \"b\", \"c\"))", "1st value")]
    [InlineData("(print: (str-replaced: \"a\", \"b\", \"c\", 5))", "4th value")]
    [InlineData("(print: (str-replaced: digit, num, \"a\"))", "must be a string or lambda")]
    [InlineData("(print: (str-replaced: digit, \"b\", _x via _x))", "final string")]
    // Only via-only lambdas, even when there's nothing to replace.
    [InlineData("(print: (str-replaced: 0, \"a\", _x where _x is \"a\", \"abc\"))", "3rd value")]
    [InlineData("(print: (str-replaced: \"a\", _x making _y via _y, \"abc\"))", "2nd value")]
    [InlineData("(print: (str-replaced: \"a\", each _x, \"abc\"))", "2nd value")]
    [InlineData("(print: (str-replaced: \"a\", _x via \"\", (str-repeated: 300000, \"a\")))", "stopped")]
    public void StrReplaced_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    [Theory]
    // Each output is far longer than its inputs.
    [InlineData("(print: (joined: (str-repeated: 100000, \"x\"), ...(repeated: 100, \"\")))")]
    [InlineData("(print: (str-replaced: \"a\", (str-repeated: 100000, \"x\"), (str-repeated: 100, \"a\")))")]
    public void MultipliedOutput_StopsAtTheWorkBudget(string source)
    {
      Assert.Contains("stopped", FirstError(source));
    }

    [Fact]
    public void StrReplaced_OnAHugeString_StopsAtTheWorkBudget()
    {
      Assert.Contains("stopped", FirstError("(for: each _i, ...(range: 1, 20))[(set: _s to (str-replaced: \"a\", \"b\", (str-repeated: 500000, \"a\")))]"));
    }
  }
}
