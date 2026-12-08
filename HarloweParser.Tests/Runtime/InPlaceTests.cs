using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// <see cref="RenderResult.InPlace"/> on every path that returns a result:
  /// false when a passage renders from its start, true for the page already
  /// shown, changed or not.
  /// </summary>
  public class InPlaceTests
  {
    private static HarloweStory Story(string test, string b = "B")
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = test });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = b });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    private static StorySession Session(string test, string b = "B") => new StorySession(Story(test, b), 42);

    private static string FirstRegion(RenderResult result)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) return entry.Region.Id;
      return null;
    }

    /// <summary>Ticks 16 ms frames until one renders, up to a second.</summary>
    private static RenderResult TickUntilRendered(StorySession session)
    {
      for (int i = 0; i < 60; i++)
      {
        var result = session.Tick(16);
        if (result != null) return result;
      }
      return null;
    }

    [Fact]
    public void RenderAndGotoStartAPassage()
    {
      var session = Session("x");
      Assert.False(session.Render().InPlace);
      Assert.False(session.Goto("b").InPlace);
      Assert.True(session.Undo());
      Assert.False(session.Render().InPlace);
    }

    [Fact]
    public void ARenderWithNoPassageStartsOne()
    {
      var empty = new StorySession(new HarloweStory { FormatVersion = "3.3.9" }).Render();
      Assert.Equal(string.Empty, empty.Text);
      Assert.False(empty.InPlace);

      var story = Story("x");
      var session = new StorySession(story);
      session.Render();
      Assert.True(story.RemovePassage("test"));
      var removed = session.Render();
      Assert.Equal(string.Empty, removed.Text);
      Assert.False(removed.InPlace);
    }

    [Fact]
    public void TooManyRedirectsStillStartsThePassage()
    {
      var result = Session("(goto: \"test\")").Render();
      Assert.Contains(result.Entries, e => e.Kind == BufferedRenderOutput.Kind.Error && e.Content == "too many (goto:) redirects");
      Assert.False(result.InPlace);
    }

    [Fact]
    public void ARefusedGotoKeepsThePage()
    {
      var session = Session("x");
      Assert.True(session.Goto("nope").InPlace);
      session.Render();
      var refused = session.Goto("nope");
      Assert.Equal("x", refused.Text);
      Assert.True(refused.InPlace);
    }

    [Fact]
    public void ADispatchThatChangesNothingOrRevealsKeepsThePage()
    {
      Assert.True(Session("x").DispatchEvent("r-0").InPlace);

      var session = Session("|a>[x](click: ?a)[ y]");
      var region = FirstRegion(session.Render());
      Assert.True(session.DispatchEvent("nonsense").InPlace);
      var revealed = session.DispatchEvent(region);
      Assert.Equal("x y", revealed.Text);
      Assert.True(revealed.InPlace);
      Assert.True(session.DispatchEvent(region).InPlace);
    }

    [Theory]
    [InlineData("|a>[x](click-goto: ?a, \"b\")")]
    [InlineData("|a>[x](click: ?a)[(goto: \"b\")]")]
    [InlineData("(link: \"x\")[(go-to: \"b\")]")]
    public void ADispatchThatGoesToAPassageStartsIt(string source)
    {
      var session = Session(source);
      var result = session.DispatchEvent(FirstRegion(session.Render()));
      Assert.Equal("B", result.Text);
      Assert.False(result.InPlace);
    }

    [Fact]
    public void ADispatchThatGoesToThePassageShownStartsIt()
    {
      var session = Session("(set: $n to it + 1)$n|a>[x](click-goto: ?a, \"test\")");
      var result = session.DispatchEvent(FirstRegion(session.Render()));
      Assert.Equal("test", result.PassageName);
      Assert.Equal("2x", result.Text);
      Assert.False(result.InPlace);
    }

    [Fact]
    public void ADispatchWhoseGotoIsRefusedKeepsThePage()
    {
      var story = Story("|a>[x](click-goto: ?a, \"b\")");
      var session = new StorySession(story);
      var region = FirstRegion(session.Render());
      Assert.True(story.RemovePassage("b"));
      var result = session.DispatchEvent(region);
      Assert.Equal("test", result.PassageName);
      Assert.True(result.InPlace);
    }

    [Fact]
    public void ADispatchThatUndoesStartsTheTurnBefore()
    {
      var session = Session("x", "|a>[back](click-undo: ?a)");
      session.Render();
      var result = session.DispatchEvent(FirstRegion(session.Goto("b")));
      Assert.Equal("x", result.Text);
      Assert.False(result.InPlace);
    }

    [Fact]
    public void ADispatchThatLoadsAGameStartsThePassage()
    {
      var session = Session("(set: $s to (save-game: \"s\"))x", "|a>[y](click: ?a)[(load-game: \"s\")]");
      session.Render();
      var result = session.DispatchEvent(FirstRegion(session.Goto("b")));
      Assert.Equal("test", result.PassageName);
      Assert.False(result.InPlace);
    }

    [Fact]
    public void ATickThatRendersKeepsThePage()
    {
      var session = Session("(live: 10ms)[x(stop:)]");
      session.Render();
      var result = TickUntilRendered(session);
      Assert.Equal("x", result.Text);
      Assert.True(result.InPlace);
    }

    [Theory]
    [InlineData("(live: 10ms)[(goto: \"b\")]")]
    [InlineData("(after: 10ms)[(go-to: \"b\")]")]
    public void ATickThatGoesToAPassageStartsIt(string source)
    {
      var session = Session(source);
      session.Render();
      var result = TickUntilRendered(session);
      Assert.Equal("B", result.Text);
      Assert.False(result.InPlace);
    }

    [Fact]
    public void ATickThatLoadsAGameStartsThePassage()
    {
      var session = Session("(set: $s to (save-game: \"s\"))x", "(live: 10ms)[(load-game: \"s\")]");
      session.Render();
      session.Goto("b");
      var result = TickUntilRendered(session);
      Assert.Equal("test", result.PassageName);
      Assert.False(result.InPlace);
    }
  }
}
