using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(verbatim:)</c>, <c>(verbatim-print:)</c> and <c>(verbatim-source:)</c>,
  /// with the expected text measured on real Harlowe 3.3.9.
  /// </summary>
  public class VerbatimMacroTests
  {
    private static StorySession Session(string body, params (string name, string body)[] others)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      foreach (var (name, text) in others) story.AddPassage(new HarlowePassage { Name = name, RawBody = text });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42);
    }

    /// <summary>The text shown, with each error as <c>!</c>.</summary>
    private static string Shown(RenderResult result)
    {
      var text = new StringBuilder();
      foreach (var entry in result.Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    private static string Shown(string body, params (string name, string body)[] others)
      => Shown(Session(body, others).Render());

    private static List<string> Regions(RenderResult result)
    {
      var ids = new List<string>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive && !ids.Contains(entry.Region.Id)) ids.Add(entry.Region.Id);
      return ids;
    }

    [Theory]
    [InlineData("(verbatim:)[''bold'' $x (print: 1)]", "''bold'' $x (print: 1)")]
    [InlineData("(v6m:)[ a ]", " a ")]
    [InlineData("(verbatim:)[a  [b]  c]", "a  [b]  c")]
    [InlineData("(verbatim:)[<b>x</b> &amp;]", "<b>x</b> &amp;")]
    [InlineData("(verbatim:)[a\nb\n\nc]", "a\nb\n\nc")]
    [InlineData("(verbatim:)[a]   (verbatim:)[ b ]", "a    b ")]
    [InlineData("(set: $c to (verbatim:))$c[//x//]", "//x//")]
    [InlineData("(verbatim:) + (text-colour: red)[''x'']", "''x''")]
    [InlineData("(verbatim:) + (for: each _i, 1, 2)[_i]", "_i_i")]
    [InlineData("(verbatim:) + (collapse:)[a   b]", "a b")]
    [InlineData("(verbatim: 1)[x]", "!x")]
    [InlineData("(verbatim:)[=''x''", "''x''")]
    [InlineData("x(verbatim:)[==''y'' z", "x''y'' z")]
    public void AHook_ShowsItsSource(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Fact]
    public void AnEmptyHook_ShowsNothing()
    {
      var result = Session("(verbatim:)[]").Render();
      foreach (var entry in result.Entries) Assert.NotEqual(BufferedRenderOutput.Kind.Text, entry.Kind);
    }

    [Fact]
    public void AHiddenHook_RendersAsUsualWhenShown()
    {
      // Reference keeps a hidden hook's source without (verbatim:), so (show:) renders it.
      Assert.Equal("x", Shown("(verbatim:) + (hidden:)|a>[''x''](show: ?a)"));
    }

    [Fact]
    public void Attached_ToShow_ShowsTheHookAsWritten()
      => Assert.Equal("''x''", Shown("|a)[''x''](verbatim:)(show: ?a)"));

    [Fact]
    public void ALinkedHook_ShowsItsSourceWhenClicked()
    {
      var session = Session("(verbatim:) + (link: \"go\")[''x'']");
      var page = session.Render();
      Assert.Equal("go", Shown(page));
      Assert.Equal("''x''", Shown(session.DispatchEvent(Regions(page)[0])));
    }

    [Fact]
    public void AClickedHook_ShowsItsSource()
    {
      var session = Session("|t>[t](verbatim:) + (click: ?t)[''x'']");
      var page = session.Render();
      Assert.Equal("t''x''", Shown(session.DispatchEvent(Regions(page)[0])));
    }

    [Fact]
    public void Attached_ToShow_ShowsAnUnclosedHookAsWritten()
    {
      var session = Session("(link: \"go\")[(verbatim:)(show: ?a)]|a)[=''x''");
      var page = session.Render();
      Assert.Contains("''x''", Shown(session.DispatchEvent(Regions(page)[0])));
    }

    [Fact]
    public void ATimedHook_ShowsItsSourceWhenItsTimeComes()
    {
      var session = Session("(verbatim:) + (after: 100ms)[''x'']");
      session.Render();
      RenderResult page = null;
      for (int i = 0; i < 10 && page == null; i++) page = session.Tick(16);
      Assert.NotNull(page);
      Assert.Equal("''x''", Shown(page));
    }

    [Theory]
    [InlineData("(verbatim:)(print: \"''a''\")", "''a''")]
    [InlineData("(verbatim:)(print: (text-style: \"bold\"))", "`[A (text-style:) changer]`")]
    [InlineData("(verbatim:)(print: (dm: \"a\", 1))", "<table class=datamap><tr><td>`a`</td><td>`1`</td></tr></table>")]
    [InlineData("(verbatim:)(print: red)", "<tw-colour style='background-color:rgba(230,25,25,1);'></tw-colour>")]
    [InlineData("(verbatim:)(print: _x where _x > 1)", "`[A lambda]`")]
    [InlineData("{a   (verbatim:)(print: \"b    c\")   d}", "a b    c d")]
    [InlineData("(set: $m to (macro: [(output:)[''x'']]))(verbatim:)($m:)", "[''x'']")]
    public void ACommand_ShowsWhatItWouldPrint(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Fact]
    public void Display_ShowsThePassageAsWritten()
    {
      Assert.Equal("''x'' $y", Shown("(verbatim:)(display: \"other\")", ("other", "''x'' $y")));
      Assert.Equal("!", Shown("(verbatim:)(display: \"missing\")"));
    }

    [Theory]
    [InlineData("(v6m-print: \"''a'' <b>x</b>\")", "''a'' <b>x</b>")]
    [InlineData("(v6m-print: 1 / 3)", "0.3333333333333333")]
    [InlineData("(v6m-print: true)", "true")]
    [InlineData("(v6m-print: (a: 1, 2))", "1,2")]
    [InlineData("(v6m-print: (a:))", "")]
    [InlineData("(v6m-print: (ds: 3, 1, 2))", "3,1,2")]
    [InlineData("(v6m-print: (dm: \"a\", 1, \"b\", (a: 2, 3)))", "<table class=datamap><tr><td>`a`</td><td>`1`</td></tr><tr><td>`b`</td><td>`2,3`</td></tr></table>")]
    [InlineData("(v6m-print: (dm:))", "<table class=datamap></table>")]
    [InlineData("(v6m-print: (colour: red))", "`[A (text-colour:) changer]`")]
    [InlineData("(v6m-print: (bg: red) + (t8n: \"dissolve\"))", "`[A (background:) changer]`")]
    [InlineData("(v6m-print: (print: \"x\"))", "`[A (print:) command]`")]
    [InlineData("(v6m-print: (v6m-print: \"a\"))", "`[A (verbatim-print:) command]`")]
    [InlineData("(v6m-print: (link-goto: \"a\", \"b\"))", "`[A (link-goto:) command]`")]
    [InlineData("(v6m-print: num)", "`[the num datatype]`")]
    [InlineData("(v6m-print: (macro: [(output: 1)]))", "`[a custom macro (with no params)]`")]
    [InlineData("(v6m-print: (macro: num-type _a, str-type _b, [(output: 1)]))", "`[a custom macro (with num-type _a and str-type _b)]`")]
    [InlineData("(v6m-print: [a ''b''])", "a ''b''")]
    [InlineData("(v6m-print: (rgba: 1, 2, 3, 0.5))", "<tw-colour style='background-color:rgba(1,2,3,0.5);'></tw-colour>")]
    [InlineData("(v6m-print: (a: (text-style: \"bold\"), red))", "`[A (text-style:) changer]`,<tw-colour style='background-color:rgba(230,25,25,1);'></tw-colour>")]
    [InlineData("(set: $p to (v6m-print: \"//x//\"))$p$p", "//x////x//")]
    [InlineData("(text-colour: red)(v6m-print: \"//x//\")", "//x//")]
    [InlineData("{a   (v6m-print: \"b    c\")   d}", "a b    c d")]
    [InlineData("(v6m-source: (a: 1, \"b\"))", "(a:1,\"b\")")]
    [InlineData("(verbatim-print:)", "!")]
    [InlineData("(set: $m to (macro: [(output:)[x]]))(v6m-print: ($m:))", "`[a custom command]`")]
    [InlineData("(set: $a to (a:))(for: each _i, ...(range: 1, 300))[(set: $a to (a: $a))](v6m-print: $a)", "!")]
    [InlineData("|a>[x](v6m-print: ?a)", "x!")]
    public void VerbatimPrint_ShowsThePrintedText(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Fact]
    public void AValueTooBigToPrint_StopsWithAnError()
    {
      Assert.Equal("!", Shown("(set: $a to (a: (str-repeated: 100000, \"a\")))"
        + "(set: $b to (a: $a, $a, $a, $a, $a, $a, $a, $a, $a, $a))"
        + "(set: $c to (a: $b, $b, $b, $b, $b, $b, $b, $b, $b, $b))(v6m-print: $c)"));
    }
  }
}
