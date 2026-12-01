using System.Collections.Generic;
using System.Text;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(collapse:)</c>, with the expected text measured on real Harlowe 3.3.9,
  /// through a session's render tree and through a plain sink.
  /// </summary>
  public class CollapseMacroTests
  {
    private static StorySession Session(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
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

    private static string Shown(string body) => Shown(Session(body).Render());

    /// <summary>Rendered straight into a buffer, with no render tree.</summary>
    private static string Plain(string body)
    {
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var context = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry };
      registry.Context = context;
      var buffer = new BufferedRenderOutput();
      var passage = new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(body), body);
      new BodyRenderer(buffer, registry, context).Render(passage);
      return buffer.Text;
    }

    public static IEnumerable<object[]> Measured => new List<object[]>
    {
      new object[] { "(collapse:)[a   b  c]", "a b c" },
      new object[] { "(collapse:)[  a  ]x", "ax" },
      new object[] { "x(collapse:)[ a ]y", "xay" },
      new object[] { "x (collapse:)[ a ] y", "x a y" },
      new object[] { "(collapse:)[a\nb]", "a b" },
      new object[] { "(collapse:)[a\n\nb]", "a b" },
      new object[] { "(collapse:)[a (set: $a to 1) b]", "a b" },
      new object[] { "(set: $c to (collapse:))$c[a  b]", "a b" },
      new object[] { "(collapse:)[a  [b   c]  d]", "a b c d" },
      new object[] { "(collapse:)[a  (print: \"b    c\")  d]", "a b    c d" },
      new object[] { "(collapse:)[a  `b   c`  d]", "a b   c d" },
      new object[] { "(collapse:)[a  {b   c}  d]", "a b c d" },
      new object[] { "(collapse:)[a  |b>[  c  ]  d]", "a c d" },
      new object[] { "(collapse:)[a  (if: true)[  c  ]  d]", "a c d" },
      new object[] { "(collapse:)[a (v6m-print: \"b    c\") d]", "a b    c d" },
      new object[] { "(collapse:)[a   b](collapse:)[  c  d  ]", "a b c d" },
      new object[] { "{(collapse:)[a   b]}", "a b" },
      new object[] { "(collapse:)[]", "" },
      new object[] { "(collapse:)(print: \"a   b\")", "a b" },
      new object[] { "(collapse:)(print: \"a   b\")x", "a bx" },
      new object[] { "x(collapse:)(print: \" a   b \")y", "xa by" },
      new object[] { "(collapse:)(v6m-print: \"a   b\")", "a b" },
      new object[] { "{(collapse:)(v6m-print: \"a   b\")}", "a b" },
      new object[] { "(collapse:) + (text-colour: red)[a   b]", "a b" },
      new object[] { "(collapse:) + (for: each _i, 1, 2)[ _i   x ]", "1 x 2 x" },
      new object[] { "(collapse: 1)[a  b]", "!a  b" },
      // Output printed inside the collapsing command's own output keeps its whitespace.
      new object[] { "(collapse:)(print: \"a  (print: 'b   c')  d\")", "a b   c d" },
      new object[] { "(collapse:)(print: \"a  `b   c`  d\")", "a b   c d" },
      new object[] { "(collapse:)(print: [a  (print: \"b   c\")  d])", "a b   c d" },
      new object[] { "(collapse:)(print: \"a  {b   c}  (print: 'd   e')\")", "a b c d   e" },
      new object[] { "(collapse:)(print: \"  a  \")b", "ab" },
      // A hook in markup printed inside a collapsing span collapses where it lands, at any depth.
      new object[] { "|t>[old]{(print: \"(replace: ?t)[a   b]\")}", "a b" },
      new object[] { "|t>[old]{(print: \"(print: '(replace: ?t)[a   b]')\")}", "a b" },
      new object[] { "|t>[old](collapse:)(print: \"(replace: ?t)[a   b]\")", "a b" },
      new object[] { "|t>[old](collapse:)[(print: \"(replace: ?t)[a   b]\")]", "a b" },
      new object[] { "|t>[old](collapse:)(print: \"(print: '(replace: ?t)[a   b]')\")", "a b" },
      // One written elsewhere, in a custom macro or a hidden hook, keeps its whitespace.
      new object[] { "(set: $m to (macro: [(replace: ?t)[a   b](output-data: \"\")]))|t>[old](collapse:)(print: ($m:))", "a   b" },
      new object[] { "|b>[old]|a)[(print: \"(replace: ?b)[a   b]\")](collapse:)(print: \"(show: ?a)\")", "a   b" },
      new object[] { "|a>[x](collapse:)(print: \"\")", "x" },
      new object[] { "(collapse:)(print: \"a  (print: '(print: \\\"b   c\\\")')  d\")", "a b   c d" },
    };

    [Theory]
    [MemberData(nameof(Measured))]
    public void OnARenderTree(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(collapse:)[a   b  c]", "a b c")]
    [InlineData("x (collapse:)[ a ] y", "x a y")]
    [InlineData("(collapse:)[a  (print: \"b    c\")  d]", "a b    c d")]
    [InlineData("(collapse:)(print: \"a   b\")", "a b")]
    [InlineData("(verbatim:) + (collapse:)[a   b]", "a b")]
    public void ThroughAPlainSink(string source, string shown)
      => Assert.Equal(shown, Plain(source));

    [Fact]
    public void ALinkedHook_KeepsItsWhitespaceWhenClicked()
    {
      var session = Session("(collapse:) + (link: \"go\")[a   b]");
      var page = session.Render();
      string region = null;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) { region = entry.Region.Id; break; }
      Assert.NotNull(region);
      // Reference collapses a hook by its own (collapse:) only as the passage ends.
      Assert.Equal("a   b", Shown(session.DispatchEvent(region)));
    }

    [Fact]
    public void ALinkedCommand_KeepsItsWhitespaceWhenClicked()
    {
      var session = Session("(collapse:) + (link: \"go\")(print: \"a   b\")");
      var page = session.Render();
      string region = null;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) { region = entry.Region.Id; break; }
      Assert.NotNull(region);
      Assert.Equal("a   b", Shown(session.DispatchEvent(region)));
    }

    [Fact]
    public void ACollapseInsideAClickedHook_Collapses()
    {
      var session = Session("(link: \"go\")[(collapse:)[a   b] (collapse:)(print: \"c   d\")]");
      var page = session.Render();
      string region = null;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) { region = entry.Region.Id; break; }
      Assert.Equal("a b c d", Shown(session.DispatchEvent(region)));
    }

    [Fact]
    public void AClickedHook_KeepsItsWhitespace()
    {
      var session = Session("|t>[t](collapse:) + (click: ?t)[a   b]");
      var page = session.Render();
      string region = null;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) { region = entry.Region.Id; break; }
      Assert.NotNull(region);
      Assert.Equal("ta   b", Shown(session.DispatchEvent(region)));
    }

    [Fact]
    public void ADisplayedPassage_Collapses_ButWhatItPrintsKeepsItsWhitespace()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = "(collapse:)(display: \"other\")" });
      story.AddPassage(new HarlowePassage { Name = "other", RawBody = "a  (print: 'b   c')  d" });
      story.StartNode = story.GetPassage("test").Pid;
      Assert.Equal("a b   c d", Shown(new StorySession(story, 42).Render()));
    }

    [Fact]
    public void ATimedHook_KeepsItsWhitespaceWhenItsTimeComes()
    {
      var session = Session("(collapse:) + (after: 100ms)[a   b]");
      session.Render();
      RenderResult page = null;
      for (int i = 0; i < 10 && page == null; i++) page = session.Tick(16);
      Assert.NotNull(page);
      Assert.Equal("a   b", Shown(page));
    }

    [Theory]
    [InlineData("(collapse:) + (hidden:)|a>[a   b](show: ?a)", "a b")]
    [InlineData("|a)[a   b](collapse:)(show: ?a)", "a b")]
    [InlineData("|t>[old](collapse:) + (replace: ?t)[a   b]", "a b")]
    [InlineData("(collapse:)|a)[a   b](show: ?a)", "a b")]
    [InlineData("|a)[a   ''b''](verbatim:) + (collapse:)(show: ?a)", "a ''b''")]
    [InlineData("(collapse:) + (hidden:)|a>[a   ''b''](verbatim:)(show: ?a)", "a ''b''")]
    public void ShownOrRevisedWhileThePassageRenders_Collapses(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    /// <summary>The page after clicking the first link, all measured on 3.3.9.</summary>
    [Theory]
    [InlineData("{(print: \"{(link: 'go')[a   b]}\")}", "a b")]
    [InlineData("{(print: \"(collapse:)[(link: 'go')[a   b]]\")}", "a b")]
    [InlineData("{(print: \"(link: 'go')[a   b]\")}", "a   b")]
    [InlineData("(link: \"go\")[{(print: \"(if: true)[a   b]\")}]", "a   b")]
    [InlineData("(link: \"go\")[{(print: \"[a   b]\")}]", "a   b")]
    [InlineData("|t>[old](link: \"go\")[(replace: ?t) + (collapse:)[a   b]]", "a   b")]
    [InlineData("(set: $m to (macro: [(output:)[a   b]]))(link: \"go\")[{($m:)}]", "a   b")]
    [InlineData("(link: \"go\")|a)[a   b](collapse:)(show: ?a)", "a   b")]
    [InlineData("(link: \"go\")[(collapse:)[a   b]]", "a b")]
    public void AfterAClick(string source, string shown)
    {
      var session = Session(source);
      var page = session.Render();
      string region = null;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) { region = entry.Region.Id; break; }
      Assert.NotNull(region);
      Assert.Equal(shown, Shown(session.DispatchEvent(region)));
    }

    [Fact]
    public void ATimedHiddenHook_CollapsesWhenShownWhileThePassageRenders_ButNotWhenItsTimeComes()
    {
      var session = Session("(collapse:) + (after: 100ms)|a>[a   b](show: ?a)");
      Assert.Equal("a b", Shown(session.Render()));
      RenderResult page = null;
      for (int i = 0; i < 20 && page == null; i++) page = session.Tick(16);
      Assert.NotNull(page);
      Assert.Equal("a   b", Shown(page));
    }
  }
}
