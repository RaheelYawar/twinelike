using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(hook:)</c>, <c>(link-show:)</c> and <c>(rerun:)</c>, with the expected
  /// text measured on real Harlowe 3.3.9.
  /// </summary>
  public class ShowFamilyMacroTests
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

    private static string Shown(string body) => Shown(Session(body).Render());

    private static string FirstError(RenderResult result)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    private static List<string> Regions(RenderResult result)
    {
      var ids = new List<string>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive && !ids.Contains(entry.Region.Id)) ids.Add(entry.Region.Id);
      return ids;
    }

    /// <summary>The page before any click, then after clicking the first link each time.</summary>
    private static List<string> Clicked(string body, int clicks)
    {
      var session = Session(body);
      var page = session.Render();
      var pages = new List<string> { Shown(page) };
      for (int i = 0; i < clicks; i++)
      {
        var regions = Regions(page);
        if (regions.Count == 0) break;
        page = session.DispatchEvent(regions[0]);
        pages.Add(Shown(page));
      }
      return pages;
    }

    // ----- (hook:) -----

    [Theory]
    [InlineData("(hook: \"a\")[x](replace: ?a)[y]", "y")]
    [InlineData("(hook: \"a\")[x](append: ?a)[y]", "xy")]
    [InlineData("(hook: \"My-Hook\")[x](replace: ?myhook)[y]", "y")]
    [InlineData("(hook: \"a\") + (hidden:)[x](show: ?a)", "x")]
    [InlineData("(set: $h to (hook: \"a\"))$h[x](replace: ?a)[y]", "y")]
    [InlineData("(hook: \"a\")|b>[x](replace: ?a)[y]", "y")]
    [InlineData("(hook: \"a\")|b>[x](replace: ?b)[y]", "x")]
    [InlineData("(hook: \"a\")[x](hook: \"a\")[z](replace: ?a)[y]", "yy")]
    [InlineData("(hook: \"a\")[x] (hook: \"a\")[x](replace: ?a's last)[y]", "x y")]
    [InlineData("(hook: \"a\")[x](replace: ?a's 1st)[y]", "y")]
    [InlineData("(hook: \"a\") + (hook: \"b\")[x](replace: ?b)[y]", "y")]
    [InlineData("(hook: \"a\") + (hook: \"b\")[x](replace: ?a)[y]", "x")]
    [InlineData("(text-colour: red) + (hook: \"t\")[x](append: ?t)[!]", "x!")]
    [InlineData("(hook: \"a b\")[x]", "x")]
    public void Hook_NamesItsHook(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(hook: \"a\")(print: \"x\")(replace: ?a)[y]", "x")]
    [InlineData("(set: $m to (macro: [(output:)[x]]))(hook: \"a\")($m:)(replace: ?a)[y]", "x")]
    public void Hook_NamesNoCommand(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(v6m-source: (hook: \"My-Hook\"))", "(hook:\"myhook\")")]
    [InlineData("(print: (hook: \"a\"))", "[A (hook:) changer]")]
    [InlineData("(print: (hook: \"My-Hook\") is (hook: \"myhook\"))", "true")]
    public void Hook_AsAValue(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(hook: \"\")[x]", "The string given to (hook:) was empty.")]
    [InlineData("(hook: \"--\")[x]", "The string given to (hook:), \"--\", contained only dashes and underscores.")]
    [InlineData("(hook: 1)[x]", "should be a string")]
    public void Hook_Errors(string source, string message)
    {
      var result = Session(source).Render();
      Assert.Contains(message, FirstError(result));
      Assert.Equal("!x", Shown(result));
    }

    [Fact]
    public void Hook_InsideALoop_NamesEachPass_AndLeavesTheSourceAlone()
    {
      Assert.Equal("yx", Shown("(for: each _i, 1, 2)[(hook: \"h\" + (str: _i))[x]](replace: ?h1)[y]"));
      // The passage's tree is shared, so a second render still names afresh.
      var session = Session("(for: each _i, 1, 2)[(hook: \"h\" + (str: _i))[x]](replace: ?h2)[y]");
      Assert.Equal("xy", Shown(session.Render()));
      Assert.Equal("xy", Shown(session.Render()));
    }

    // ----- (link-show:) -----

    [Theory]
    [InlineData("|a)[x](link-show: \"go\", ?a)", "go", "xgo")]
    [InlineData("|a)[x]|b)[y](link-show: \"go\", ?a, ?b)", "go", "xygo")]
    [InlineData("|a>[x](link-show: \"go\", ?a)", "xgo", "xgo")]
    [InlineData("(text-colour: red)(link-show: \"go\", ?a)|a)[x]", "go", "gox")]
    [InlineData("(set: $l to (link-show: \"go\", ?a))|a)[x]$l", "go", "xgo")]
    [InlineData("(link-show: \"go\", ?a)|a)[(set: $n to 1)$n]", "go", "go1")]
    [InlineData("|a)[(replace: ?link)[X]](link-show: \"go\", ?a)", "go", "go")]
    [InlineData("|a)[x](hook: \"b\")[(link-show: \"go\", ?a)]", "go", "xgo")]
    [InlineData("(link-show: \"go\", ?a)(hook: \"a\") + (hidden:)[x]", "go", "gox")]
    public void LinkShow_RevealsItsHooksWhenClicked(string source, string before, string after)
      => Assert.Equal(new List<string> { before, after }, Clicked(source, 1));

    [Fact]
    public void LinkShow_TwoLinksAndAHide()
    {
      // The second link, as recorded on 3.3.9.
      var session = Session("|a)[x](link: \"h\")[(hide: ?a)](link-show: \"go\", ?a)");
      var page = session.Render();
      Assert.Equal("hgo", Shown(page));
      Assert.Equal("xhgo", Shown(session.DispatchEvent(Regions(page)[1])));
      Assert.Equal(new List<string> { "goagain", "xgoagain", "xgoagain" }, Clicked("|a)[x](link-show: \"go\", ?a)(link-show: \"again\", ?a)", 2));
      Assert.Equal(new List<string> { "xhgo", "go", "xgo" }, Clicked("|a>[x](link: \"h\")[(hide: ?a)](link-show: \"go\", ?a)", 2));
    }

    [Theory]
    [InlineData("(link-show: \"\", ?a)", "Links can't have empty strings for their displayed text.")]
    [InlineData("(link-show: \"go\")", "link-show")]
    [InlineData("(link-show: \"go\", 1)", "should be a hook name")]
    public void LinkShow_Errors(string source, string message)
      => Assert.Contains(message, FirstError(Session(source).Render()));

    [Fact]
    public void LinkShow_KeepsItsLabelsWhitespaceInASpan()
      => Assert.Equal(new List<string> { "a   b", "a   bx" }, Clicked("{(text-colour: red)(link-show: \"a   b\", ?a)}|a)[x]", 1));

    /// <summary>The page with each style layer as <c>[c|…]</c> for a colour and <c>[t|…]</c> for a transition.</summary>
    private static string Styled(RenderResult result)
    {
      var text = new StringBuilder();
      foreach (var entry in result.Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.PushStyle)
          text.Append('[').Append(entry.Style.Color != null ? "c" : "").Append(entry.Style.Transition != null ? "t" : "").Append('|');
        else if (entry.Kind == BufferedRenderOutput.Kind.PopStyle) text.Append(']');
      }
      return text.ToString();
    }

    [Fact]
    public void LinkShow_AChangerStylesTheLinkAndWhatItReveals_WithTheTransitionOnTheReveal()
    {
      var session = Session("(text-colour: red) + (t8n: \"dissolve\")(link-show: \"go\", ?a)|a)[x]");
      var page = session.Render();
      string before = Styled(page);
      Assert.Contains("c", before);
      Assert.DoesNotContain("t|", before);
      string after = Styled(session.DispatchEvent(Regions(page)[0]));
      Assert.Contains("t|", after.Substring(after.IndexOf("go", System.StringComparison.Ordinal)));
    }

    [Fact]
    public void Rerun_AStyleAttachedStylesTheRerun()
      => Assert.Contains("[c|", Styled(Session("|a>[x](text-colour: red)(rerun: ?a)").Render()));

    [Fact]
    public void LinkShow_TakesThePage()
      => Assert.Equal("go", Shown("(link-show: \"go\", ?page)"));

    [Fact]
    public void LinkShow_AsAValue()
      => Assert.Equal("(link-show:\"go\",?a)", Shown("(v6m-source: (link-show: \"go\", ?a))"));

    // ----- (rerun:) -----

    [Theory]
    [InlineData("|a>[x](rerun: ?a)", "x")]
    [InlineData("(set: $n to 0)|a>[(set: $n to it + 1)$n](rerun: ?a)", "2")]
    [InlineData("(set: $n to 0)|a>[(set: $n to it + 1)$n](rerun: ?a)(rerun: ?a)", "3")]
    [InlineData("|a>[x](replace: ?a)[y](rerun: ?a)", "x")]
    [InlineData("|a)[x](rerun: ?a)", "")]
    [InlineData("(set: _t to 5)|a>[_t](set: _t to 6)(rerun: ?a)", "6")]
    [InlineData("|a>[x](rerun: ?a, ?a)", "x")]
    [InlineData("(set: $n to 0)|a>[(set: $n to it + 1)$n]|a>[(set: $n to it + 1)$n](rerun: ?a's 1st)", "32")]
    [InlineData("(set: $n to 0)|a>[x(if: $n < 2)[(set: $n to 2)(rerun: ?a)]y]", "xy")]
    [InlineData("|a>[(hide: ?a)(rerun: ?a)]", "")]
    [InlineData("|a>[(link: \"go\")[x]](rerun: ?a)", "go")]
    [InlineData("(set: $n to 0)|a>[(set: $n to it + 1)$n](if: false)(rerun: ?a)", "1")]
    [InlineData("(set: $x to 1)(verbatim:)|a>[$x](set: $x to 2)(rerun: ?a)", "2")]
    [InlineData("(set: $x to 1)|a)[$x](show: ?a)(set: $x to 2)(rerun: ?a)", "2")]
    [InlineData("|a>[x](hide: ?a)(rerun: ?a)", "")]
    [InlineData("(set: $x to 1)(collapse:)|a>[ $x   y ](set: $x to 2)(rerun: ?a)", "2 y")]
    [InlineData("(set: $n to 0)|a>[(set: $n to it + 1)$n]|b>[(rerun: ?a)]", "2")]
    [InlineData("(set: $x to 1)|a>[(set: _y to $x)_y](set: $x to 2)(rerun: ?a)", "2")]
    [InlineData("|a>[x](rerun: ?a's 2nd)", "x")]
    [InlineData("(set: $r to (rerun: ?passage))(print: 1)", "1")]
    [InlineData("(v6m-source: (rerun: ?a))", "(rerun:?a)")]
    [InlineData("(set: $x to 1)|a>[$x](verbatim:)(rerun: ?a)", "$x")]
    [InlineData("|a>[ a   b ](collapse:)(rerun: ?a)", "a b")]
    [InlineData("(set: $n to 0)|a>[(if: $n < 1)[(set: $n to 1)(rerun: ?a)](else:)[(replace: ?a)[A](replace: ?a)[B]]]", "B")]
    [InlineData("(set: $n to 0)|a>[(if: $n < 2)[(set: $n to it + 1)(rerun: ?a)](append: ?a)[Z]x]", "xZ")]
    [InlineData("(set: $n to 0)|a>[(set: $n to it + 1)$n(if: $n < 3)[(rerun: ?a)]]", "3")]
    // A revealed hook revising or rerunning itself cuts off the rest of its first pass, as in 3.3.9.
    [InlineData("(set: $n to 0)|a)[(if: $n < 1)[(set: $n to 1)(rerun: ?a)](append: ?a)[Z]x](show: ?a)", "xZ")]
    [InlineData("|a)[(replace: ?a)[A](append: ?a)[Z]x](show: ?a)", "A")]
    [InlineData("(text-colour: red)|a)[(replace: ?a)[A](append: ?a)[Z]x](show: ?a)", "A")]
    [InlineData("|a)[(replace: ?a)[A](append: ?a)[Z]x](text-colour: red)(show: ?a)", "A")]
    public void Rerun_RendersVisibleHooksAgain(string source, string shown)
      => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("(rerun: ?page)", "You can't (hide:) the ?page. Sorry.")]
    [InlineData("(rerun: ?passage)", "can't rerun ?passage")]
    [InlineData("(rerun:)", "rerun")]
    public void Rerun_Errors(string source, string message)
      => Assert.Contains(message, FirstError(Session(source).Render()));

    [Fact]
    public void Rerun_FromLinks()
    {
      Assert.Equal(new List<string> { "1r", "2r", "3r" }, Clicked("(set: $n to 0)|a>[(set: $n to it + 1)$n](link-rerun: \"r\")[(rerun: ?a)]", 2));
      Assert.Equal(new List<string> { "1go", "2go", "3go" }, Clicked("(set: $n to 0)|a>[(set: $n to it + 1)$n(link: \"go\")[(rerun: ?a)]]", 2));
      Assert.Equal(new List<string> { "xrback", "yback", "xback" }, Clicked("|a>[x](link: \"r\")[(replace: ?a)[y]](link-rerun: \"back\")[(rerun: ?a)]", 2));
      Assert.Equal(new List<string> { "gor", "gohellor", "go" }, Clicked("|a>[(link-reveal: \"go\")[hello]](link: \"r\")[(rerun: ?a)]", 2));
      Assert.Equal(new List<string> { "gor", "xgor", "xgo" }, Clicked("|a)[x](link-show: \"go\", ?a)(link: \"r\")[(rerun: ?a)]", 2));
      Assert.Equal(new List<string> { "inner", "inner" }, Clicked("|a>[(link: \"inner\")[(rerun: ?a)]]", 1));
      // A hook a (link:) hid reruns as its link, as in 3.3.9.
      Assert.Equal(new List<string> { "gor", "1r", "go" }, Clicked("(set: $x to 1)(link: \"go\")|a)[$x](show: ?a)(link: \"r\")[(set: $x to 2)(rerun: ?a)]", 2));
    }

    [Fact]
    public void Rerun_LeavesATimedHookAlone()
    {
      var session = Session("(set: $x to 1)(after: 10ms)|a>[$x](link: \"r\")[(set: $x to 5)(rerun: ?a)]");
      session.Render();
      RenderResult page = null;
      for (int i = 0; i < 10 && page == null; i++) page = session.Tick(16);
      Assert.Equal("1r", Shown(page));
      Assert.Equal("1", Shown(session.DispatchEvent(Regions(page)[0])));
    }

    [Fact]
    public void Rerun_OfItselfOnEveryRender_StopsWithAnError()
    {
      var result = Session("|a>[x(rerun: ?a)]").Render();
      Assert.NotNull(FirstError(result));
    }

    // ----- saves -----

    /// <summary>
    /// The passage <c>B</c> after reaching it from <c>A</c>, which stores the
    /// values, and again after saving there and loading the save, when the
    /// values come back from their saved source.
    /// </summary>
    private static (string before, string after) SavedAndLoaded(string setup, string use)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "A", RawBody = setup });
      story.AddPassage(new HarlowePassage { Name = "B", RawBody = use });
      story.StartNode = story.GetPassage("A").Pid;
      var session = new StorySession(story, 42);
      session.Render();
      string before = Shown(session.Goto("B"));
      Assert.True(session.SaveGame("slot"), session.LastSaveError);
      Assert.True(session.LoadGame("slot"), session.LastLoadError);
      return (before, Shown(session.Render()));
    }

    [Fact]
    public void StoredValues_SurviveASave()
    {
      Assert.Equal(("y", "y"), SavedAndLoaded("(set: $h to (hook: \"My-Hook\"))", "$h[x](replace: ?myhook)[y]"));
      Assert.Equal(("go", "go"), SavedAndLoaded("(set: $l to (link-show: \"go\", ?a))", "|a)[x]$l"));
      Assert.Equal(("2", "2"), SavedAndLoaded("(set: $r to (rerun: ?a))", "(set: $n to 0)|a>[(set: $n to it + 1)$n]$r"));
    }

    [Fact]
    public void AStoredLinkShow_StillRevealsAfterASave()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "A", RawBody = "(set: $l to (link-show: \"go\", ?a))" });
      story.AddPassage(new HarlowePassage { Name = "B", RawBody = "|a)[x]$l" });
      story.StartNode = story.GetPassage("A").Pid;
      var session = new StorySession(story, 42);
      session.Render();
      session.Goto("B");
      Assert.True(session.SaveGame("slot"), session.LastSaveError);
      Assert.True(session.LoadGame("slot"), session.LastLoadError);
      var page = session.Render();
      Assert.Equal("xgo", Shown(session.DispatchEvent(Regions(page)[0])));
    }

    [Fact]
    public void AnOutputCaptureOfALinkShow_StillSaves()
    {
      var (before, after) = SavedAndLoaded("(set: $m to (macro: [(output:) + (t8n: \"dissolve\")(link-show: \"go\", ?a)]))(set: $c to ($m:))", "|a)[x]$c");
      Assert.Equal(before, after);
    }

    // ----- an empty rerun -----

    [Theory]
    [InlineData("(set: $x to true)|a>[(if: $x)[hi]](set: $x to false)(rerun: ?a)(click: ?a)[clicked]")]
    [InlineData("(set: $x to true)|a>[(if: $x)[hi]](set: $x to false)(text-colour: red)(rerun: ?a)(click: ?a)[clicked]")]
    public void ARerunThatWritesNothing_LeavesTheHookEmpty(string source)
    {
      // An empty hook arms no click, so the page has no link to follow.
      var page = Session(source).Render();
      Assert.Empty(Regions(page));
    }

  }
}
