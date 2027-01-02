using System.Collections.Generic;
using Harlowe;
using Harlowe.Runtime;
using Xunit;
using Kind = Harlowe.Runtime.BufferedRenderOutput.Kind;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// What a <c>(scroll:)</c> asks the host. Which pages scroll, and to what, was
  /// measured on real 3.3.9 in a window smaller than the page.
  /// </summary>
  public class ScrollMacroTests
  {
    private static StorySession Session(string body, OutputFeatures features = OutputFeatures.None, string other = "B")
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "Start", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = other });
      story.StartNode = story.GetPassage("Start").Pid;
      return new StorySession(story) { OutputFeatures = features };
    }

    /// <summary>Each request as <c>page 0.5</c>, <c>box 1</c> or <c>to</c> and the text that starts there.</summary>
    private static string Scrolls(RenderResult result)
    {
      var asked = new List<string>();
      foreach (var scroll in result.Scrolls)
      {
        if (scroll.Target < 0)
        {
          if (scroll.Box >= 0) Assert.Equal(Kind.PushStyle, result.Entries[scroll.Box].Kind);
          if (scroll.Box >= 0) Assert.True(result.Entries[scroll.Box].Style.Box != null || result.Entries[scroll.Box].Style.FloatBox != null);
          asked.Add((scroll.Box < 0 ? "page " : "box ") + HarloweValue.FormatNumber(scroll.Position));
          continue;
        }
        Assert.Equal(-1, scroll.Box);
        int at = scroll.Target;
        while (result.Entries[at].Content == null) at++;
        asked.Add("to " + result.Entries[at].Content.Trim());
      }
      return string.Join(", ", asked);
    }

    [Theory]
    [InlineData("x(scroll: ?page, 0.5)", "page 0.5")]
    [InlineData("(scroll: ?page, 1)x", "page 1")]
    [InlineData("(scroll: ?page, 0)(scroll: ?page, 1)x", "page 0, page 1")]
    [InlineData("(set: $s to (scroll: ?page, 1))x$s", "page 1")]
    [InlineData("x(scroll: ?passage, 1)", "")]
    [InlineData("|a>[x](scroll: ?a, 1)", "")]
    [InlineData("x(scroll: ?none, 1)", "")]
    [InlineData("(print: (scroll: ?page, 1))x", "")]
    public void ANumber_IsAPlaceInThePage(string body, string expected)
      => Assert.Equal(expected, Scrolls(Session(body).Render()));

    [Theory]
    [InlineData("(box: \"X\", 3)|a>[x](scroll: ?a, 1)", "box 1")]
    [InlineData("(text-rotate: 10)+(box: \"X\", 3)+(text-style: \"bold\")|a>[x](scroll: ?a, 0.5)", "box 0.5")]
    [InlineData("(float-box: \"X\", \"Y\")|a>[x](scroll: ?a, 1)", "box 1")]
    [InlineData("(box: \"X\", 3)|a>[x](enchant: ?a, (bg: red))(scroll: ?a, 1)", "box 1")]
    [InlineData("(box: \"X\", 3)|a>[x](box: \"X\", 3)|a>[y](scroll: ?a, 1)", "box 1, box 1")]
    [InlineData("(box: \"X\")|a>[x](scroll: ?a, 1)", "")]
    [InlineData("|a>[(box: \"X\", 3)[x]](scroll: ?a, 1)", "")]
    [InlineData("|a>[x](enchant: ?a, (box: \"X\", 3))(scroll: ?a, 1)", "")]
    [InlineData("|a>[x](change: ?a, (box: \"X\", 3))(scroll: ?a, 1)", "")]
    public void ANumber_ScrollsAHookThatIsABoxItself(string body, string expected)
      => Assert.Equal(expected, Scrolls(Session(body).Render()));

    [Theory]
    [InlineData("x|t>[here]y(scroll: ?page, ?t)", "to here")]
    [InlineData("x|t>[here]y(scroll: ?passage, ?t)", "to here")]
    [InlineData("(scroll: ?page, ?t)x|t>[here]y", "to here")]
    [InlineData("x|t>[(bg: red)[here]]y(scroll: ?page, ?t)", "to here")]
    [InlineData("x|t>[]y(scroll: ?page, ?t)", "")]
    [InlineData("x|t>[(bg: red)[]]y(scroll: ?page, ?t)", "")]
    [InlineData("x|t)[here]y(scroll: ?page, ?t)", "")]
    [InlineData("x(scroll: ?page, ?t)", "")]
    [InlineData("|a>[q |t>[x]]y(scroll: ?a, ?t)", "to x")]
    [InlineData("|a>[q ]|t>[x](scroll: ?a, ?t)", "")]
    [InlineData("|a>[q](scroll: ?a, ?a)", "")]
    [InlineData("|t>[one] |t>[two](scroll: ?page, ?t)", "to one")]
    [InlineData("|t>[one] |t>[two](scroll: ?page, ?t's 2nd)", "to two")]
    [InlineData("|t>[one] |u>[two](scroll: ?page, ?u + ?t)", "to one")]
    [InlineData("|a>[p |t>[one]] |a>[q |t>[two]](scroll: ?a, ?t)", "to one, to two")]
    [InlineData("q(scroll: ?page, ?passage)", "to q")]
    [InlineData("q(scroll: ?page, ?page)", "")]
    [InlineData("a [[b]](scroll: ?page, ?link)", "to b")]
    public void AHook_IsWhatToShow(string body, string expected)
      => Assert.Equal(expected, Scrolls(Session(body).Render()));

    [Theory]
    [InlineData(OutputFeatures.None)]
    [InlineData(OutputFeatures.LinkLabels)]
    [InlineData(OutputFeatures.Controls)]
    [InlineData(OutputFeatures.LinkLabels | OutputFeatures.Controls)]
    public void TheTarget_IsAPlaceInWhatTheHostGets(OutputFeatures features)
    {
      var result = Session("[[a ''b'' (print: 1 + \"\")->b]](set: $c to false)(checkbox: bind $c, \"c\")(meter: bind $m, 5, \"X\", \"m\")\n|t>[here](scroll: ?page, ?t)", features).Render();
      var scroll = Assert.Single(result.Scrolls);
      Assert.Equal("here", result.Entries[scroll.Target].Content);
    }

    [Theory]
    [InlineData("x(link-goto: \"a |t>[b] c\", \"b\")", OutputFeatures.None, Kind.Link)]
    [InlineData("x(link-goto: \"a |t>[b] c\", \"b\")", OutputFeatures.LinkLabels, Kind.Link)]
    [InlineData("x(link-goto: \"a ''|t>[b]'' c\", \"b\")", OutputFeatures.None, Kind.Link)]
    [InlineData("x(link-goto: \"a ''|t>[b]'' c\", \"b\")", OutputFeatures.LinkLabels, Kind.Text)]
    public void AHookInALinksLabel_IsTheLink_WhenThatIsOneEntry(string body, OutputFeatures features, Kind kind)
    {
      var result = Session(body + "(scroll: ?page, ?t)", features).Render();
      var target = result.Entries[Assert.Single(result.Scrolls).Target];
      Assert.Equal(kind, target.Kind);
      Assert.Equal(kind == Kind.Link ? "a b c" : "b", target.Content);
    }

    [Fact]
    public void EachRequest_IsGivenOnce()
    {
      var session = Session("(link-repeat: \"go\")[|t>[new](scroll: ?page, ?t's last)](live: 1s)[y]");
      var page = session.Render();
      Assert.Empty(page.Scrolls);
      string region = null;
      foreach (var entry in page.Entries) region = region ?? entry.Region?.Id;
      Assert.Equal("to new", Scrolls(session.DispatchEvent(region)));
      session.Tick(0);
      Assert.Empty(session.Tick(1100).Scrolls);
    }

    [Fact]
    public void ATimedHook_CanAsk()
    {
      var session = Session("(after: 1s)[|t>[new](scroll: ?page, ?t)]");
      session.Render();
      session.Tick(0);
      Assert.Equal("to new", Scrolls(session.Tick(1100)));
    }

    [Fact]
    public void APassageLeftAtOnce_AsksForNothing()
    {
      var result = Session("x(scroll: ?page, 1)(go-to: \"b\")").Render();
      Assert.Equal("b", result.PassageName);
      Assert.Empty(result.Scrolls);
    }

    [Fact]
    public void UnderADialog_ItAsksOnce()
    {
      var session = Session("|t>[x](scroll: ?page, ?t)(alert: \"hi\")z(scroll: ?page, 1)", OutputFeatures.Dialogs);
      var asked = session.Render();
      Assert.Equal("to x", Scrolls(asked));
      Assert.Equal("page 1", Scrolls(session.DispatchEvent(asked.Dialog.Buttons[0].Id)));
    }

    [Theory]
    [InlineData("(scroll: ?a, 2)", "The (scroll:) macro's 2nd value is the number 2, but should be a number between 0 and 1 or a hook name (like ?this).")]
    [InlineData("(scroll: \"a\", 1)", "The (scroll:) macro's 1st value is the string \"a\", but should be a hook name (like ?this).")]
    public void OtherValues_AreErrors(string body, string message)
    {
      var result = Session(body).Render();
      Assert.Empty(result.Scrolls);
      Assert.Equal(message, result.Entries[0].Content);
    }

    [Fact]
    public void ManyScrolls_StopAtTheBudget()
    {
      var result = Session("(print: \"x \" + (str-repeated: 2000, \"|a>[b] \"))(for: each _i, ...(range: 1, 20000))[(scroll: ?page, ?a's last)]").Render();
      Assert.Contains(result.Entries, e => e.Kind == Kind.Error);
    }
  }
}
