using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(source:)</c> and <c>(verbatim-source:)</c>, with the expected text
  /// measured on real Harlowe 3.3.9.
  /// </summary>
  public class SourceMacroTests
  {
    private static RenderResult Run(string body, params (string name, string body)[] others)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      foreach (var (name, text) in others) story.AddPassage(new HarlowePassage { Name = name, RawBody = text });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42).Render();
    }

    /// <summary>The text shown, with each error as <c>!</c>.</summary>
    private static string Shown(string body, params (string name, string body)[] others)
    {
      var text = new StringBuilder();
      foreach (var entry in Run(body, others).Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    private static string FirstError(string body)
    {
      foreach (var entry in Run(body).Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    [Theory]
    [InlineData("(v6m-source: 1.5)", "1.5")]
    [InlineData("(v6m-source: 0.1 + 0.2)", "0.30000000000000004")]
    [InlineData("(v6m-source: 2 / 3)", "0.6666666666666666")]
    [InlineData("(v6m-source: 1e21)", "1e+21")]
    [InlineData("(v6m-source: -1e21)", "-1e+21")]
    [InlineData("(v6m-source: 0.0000001)", "1e-7")]
    [InlineData("(v6m-source: 123e-20)", "1.23e-18")]
    [InlineData("(v6m-source: -0)", "0")]
    [InlineData("(v6m-source: 1e400)", "null")]
    [InlineData("(v6m-source: true)", "true")]
    public void NumbersAndBooleans_AsJavaScriptWritesThem(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(v6m-source: \"a\")", "\"a\"")]
    [InlineData("(v6m-source: 'a\"b')", "\"a\\\"b\"")]
    [InlineData("(v6m-source: \"it's\")", "\"it's\"")]
    [InlineData("(v6m-source: \"line\none\")", "\"line\\none\"")]
    [InlineData("(v6m-source: \"tab\tx\")", "\"tab\\tx\"")]
    [InlineData("(v6m-source: \"\")", "\"\"")]
    [InlineData("(v6m-source: \"a''b''\")", "\"a''b''\"")]
    public void Strings_AsJsonWritesThem(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Fact]
    public void Strings_EscapeControlsAndLoneSurrogates_ButNotLineSeparators()
    {
      string control = "(v6m-source: \"a" + (char)1 + "b" + (char)0x7F + "\")";
      Assert.Equal("\"a\\u0001b" + (char)0x7F + "\"", Shown(control));
      string separator = "(v6m-source: \"a" + (char)0x2028 + "b\")";
      Assert.Equal("\"a" + (char)0x2028 + "b\"", Shown(separator));
      string lone = "(v6m-source: \"a" + (char)0xD800 + "\")";
      Assert.Equal("\"a\\ud800\"", Shown(lone));
    }

    [Theory]
    [InlineData("(v6m-source: (a:))", "(a:)")]
    [InlineData("(v6m-source: (a: 1, \"b\", (a: 2)))", "(a:1,\"b\",(a:2))")]
    [InlineData("(v6m-source: (dm:))", "(dm:)")]
    [InlineData("(v6m-source: (dm: \"b\", 1, \"a\", 2))", "(dm:\"a\",2,\"b\",1)")]
    [InlineData("(v6m-source: (dm: \"a10\", 1, \"a9\", 2, \"A\", 3))", "(dm:\"a9\",2,\"a10\",1,\"A\",3)")]
    [InlineData("(v6m-source: (dm: 1, 2))", "(dm:1,2)")]
    [InlineData("(v6m-source: (ds: 3, 1, 2))", "(ds:1,2,3)")]
    [InlineData("(v6m-source: (ds: \"b\", 1, \"a\", true))", "(ds:1,\"a\",\"b\",true)")]
    [InlineData("(v6m-source: (a: num, str))", "(a:num,str)")]
    [InlineData("(v6m-source: (datatype: 1))", "num")]
    [InlineData("(v6m-source: [some ''hook''])", "[some ''hook'']")]
    public void Collections_Datatypes_AndCodeHooks(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(v6m-source: (text-style: 'bold', \"italic\"))", "(text-style:\"bold\",\"italic\")")]
    [InlineData("(v6m-source: (text-style: \"bold\") + (text-colour: red))", "(text-style:\"bold\")+(text-colour:red)")]
    [InlineData("(v6m-source: (colour: red))", "(text-colour:red)")]
    [InlineData("(v6m-source: (bg: red))", "(background:red)")]
    [InlineData("(v6m-source: (t8n: \"dissolve\"))", "(transition:\"dissolve\")")]
    [InlineData("(v6m-source: (v6m:))", "(verbatim:)")]
    [InlineData("(v6m-source: (link-replace: \"a\"))", "(link:\"a\")")]
    [InlineData("(v6m-source: (link-append: \"a\"))", "(link-reveal:\"a\")")]
    [InlineData("(v6m-source: (live: 2s))", "(live:2000)")]
    [InlineData("(v6m-source: (live: 0))", "(live:)")]
    [InlineData("(v6m-source: (text-style: \"Upside-Down\"))", "(text-style:\"upsidedown\")")]
    [InlineData("(v6m-source: (t8n-depart: \"Slide-Left\"))", "(transition-depart:\"slideleft\")")]
    [InlineData("(v6m-source: (for: each _x, ...(a: 1, 2)))", "(for:each _x,1,2)")]
    [InlineData("(v6m-source: (for: each _x, 1e400))", "(for:each _x,null)")]
    [InlineData("(v6m-source: (if: 1 is 1))", "(if:true)")]
    [InlineData("(v6m-source: (replace: ?a))", "(replace:?a)")]
    [InlineData("(set: $a to (text-style: \"bold\"))(set: $b to $a + (hidden:))(v6m-source: $b)", "(text-style:\"bold\")+(hidden:)")]
    [InlineData("(if: false)[a](set: $c to (else:))(v6m-source: $c)", "(else:true)")]
    [InlineData("(if: true)[a](v6m-source: (else-if: true))", "a(elseif:false)")]
    public void Changers_UnderTheirCanonicalNames(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(v6m-source: (print: (a: 1)))", "(print:(a:1))")]
    [InlineData("(v6m-source: (v6m-print: \"a\"))", "(verbatim-print:\"a\")")]
    [InlineData("(v6m-source: (link-goto: \"a\"))", "(link-goto:\"a\")")]
    [InlineData("(v6m-source: (link-goto: \"a\", \"a\"))", "(link-goto:\"a\",\"a\")")]
    [InlineData("(v6m-source: (enchant: ?a, (text-style: \"bold\")))", "(enchant:?a,(text-style:\"bold\"))")]
    [InlineData("(print: (v6m-print: \"a\") is (verbatim-print: \"a\"))", "true")]
    public void Commands_UnderTheirCanonicalNames(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(v6m-source: _x   where   _x>1)", "_x   where   _x>1")]
    [InlineData("(v6m-source: (a: _x where _x > 1))", "(a:_x where _x > 1)")]
    [InlineData("(v6m-source: each _x)", "each _x")]
    [InlineData("(v6m-source: _x making _y via _x + _y)", "_x making _y via _x + _y")]
    [InlineData("(v6m-source: where it > 2)", "where it > 2")]
    public void Lambdas_AsWritten(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Fact]
    public void ALambdasSource_LeavesOutACommentBeforeIt()
    {
      // `--` comments are 4.0's; one removes the token after it.
      var story = new HarloweStory { FormatVersion = "4.0.0" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = "(v6m-source: --1 _x where _x > 1)" });
      story.StartNode = story.GetPassage("test").Pid;
      Assert.Equal("_x where _x > 1", new StorySession(story, 42).Render().Text);
    }

    [Theory]
    [InlineData("(v6m-source: red)", "red")]
    [InlineData("(v6m-source: (rgba: 230, 25, 25, 0.5))", "red")]
    [InlineData("(v6m-source: #ff0000)", "(hsl:0,1,0.5)")]
    [InlineData("(v6m-source: (rgba: 1, 2, 3, 0.5))", "(hsl:210,0.5,0.00784313725490196,0.5)")]
    [InlineData("(v6m-source: #abc)", "(hsl:210,0.25000000000000017,0.7333333333333334)")]
    [InlineData("(v6m-source: grey)", "gray")]
    [InlineData("(v6m-source: aqua)", "cyan")]
    [InlineData("(v6m-source: fuchsia)", "magenta")]
    [InlineData("(v6m-source: (rgb: 100, 100, 100))", "(hsl:0,0,0.39215686274509803)")]
    [InlineData("(v6m-source: white)", "white")]
    [InlineData("(v6m-source: #000)", "black")]
    [InlineData("(v6m-source: transparent)", "transparent")]
    [InlineData("(v6m-source: (text-colour: (rgba: 0, 0, 0, 0)))", "(text-colour:transparent)")]
    public void Colours_ByNameWhereOneFits(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Fact]
    public void AColourWithAlpha_StillSavesExactly()
    {
      // The display form drops a named colour's alpha, as 3.3.9 does; the save form can't.
      var colour = HarloweValue.OfColour(new ColourValue(230, 25, 25, 0.5));
      Assert.Equal("(rgb:230,25,25,0.5)", colour.ToSource());
      Assert.Equal("red", Shown("(v6m-source: (rgba: 230, 25, 25, 0.5))"));
    }

    [Theory]
    [InlineData("(v6m-source: (macro: num-type _a, [(output: _a)]))", "(macro:num-type _a,[(output: _a)])")]
    [InlineData("(v6m-source: (macro: ...num-type _a, [(output: _a)]))", "(macro:...num-type _a,[(output: _a)])")]
    [InlineData("(v6m-source: (partial: \"text-colour\", red))", "(partial:\"text-colour\",red)")]
    public void CustomMacros(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Fact]
    public void SourcePrinted_RendersAsMarkup_WhileVerbatimSourceDoesnt()
    {
      Assert.Equal("1,2", Shown("(print: (source: (a: 1, 2)))"));
      Assert.Equal("(a:1,2)", Shown("(v6m-source: (a: 1, 2))"));
      Assert.Equal("true", Shown("(print: (source: (text-colour: red)) is \"(text-colour:red)\")"));
    }

    [Theory]
    [InlineData("|a>[x](print: (source: ?a))", "the hook name ?a, is not valid data")]
    [InlineData("(v6m-source: num-type _a)", "typed variable name, _a, is not valid data")]
    [InlineData("(set: $m to (macro: [(output:)[x]]))(v6m-source: ($m:))", "custom macro")]
    public void HookNames_TypedVariables_AndCustomCommands_AreRefused(string source, string message)
      => Assert.Contains(message, FirstError(source));

    [Theory]
    [InlineData("(print: (source:))")]
    [InlineData("(print: (source: 1, 2))")]
    public void TakesExactlyOneValue(string source)
      => Assert.Equal("!", Shown(source));

    [Fact]
    public void AValueTooBigToShow_StopsWithAnError()
    {
      // Ten times ten times 100,000 characters, past the render's budget.
      var shown = FirstError("(set: $a to (a: (str-repeated: 100000, \"a\")))"
        + "(set: $b to (a: $a, $a, $a, $a, $a, $a, $a, $a, $a, $a))"
        + "(set: $c to (a: $b, $b, $b, $b, $b, $b, $b, $b, $b, $b))(print: (source: $c)'s length)");
      Assert.Contains("stopped", shown);
    }

    [Fact]
    public void AValueTooDeepToShow_StopsWithAnError()
    {
      var shown = FirstError("(set: $a to (a:))(for: each _i, ...(range: 1, 300))[(set: $a to (a: $a))](print: (source: $a)'s length)");
      Assert.Contains("nested too deeply", shown);
    }
  }
}
