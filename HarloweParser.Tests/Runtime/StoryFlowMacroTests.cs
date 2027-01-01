using System.Collections.Generic;
using Harlowe.Runtime;
using Harlowe.Twee;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary><c>(redirect:)</c>, <c>(restart:)</c> and <c>(visited:)</c>.</summary>
  public class StoryFlowMacroTests
  {
    private const string Trail = "(print: turns)/(print: (history:))/(print: visits)";

    private static StorySession Story(int? seed, params string[] passages)
    {
      var story = new HarloweStory { StartNode = "1" };
      for (int i = 0; i < passages.Length; i += 2)
      {
        bool startup = passages[i] == "startup";
        story.AddPassage(new HarlowePassage { Name = passages[i], Pid = startup ? "99" : (i / 2 + 1).ToString(), Tags = startup ? new List<string> { "startup" } : new List<string>(), Body = passages[i + 1] });
      }
      return seed == null ? new StorySession(story) : new StorySession(story, seed.Value);
    }

    private static string Region(RenderResult page)
    {
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) return entry.Region.Id;
      return null;
    }

    private static string Error(RenderResult page)
    {
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    [Fact]
    public void ARedirect_StaysInTheTurn()
    {
      var session = Story(1, "a", "A", "b", "(set: $x to 1)(redirect: \"c\")(set: $x to 2)", "c", "C$x " + Trail);
      session.Render();
      var page = session.Goto("b");
      Assert.Equal("c", page.PassageName);
      Assert.Equal("C1 2/a,b/1", page.Text);
      Assert.True(session.Undo());
      Assert.Equal("A", session.Render().Text);
      Assert.True(session.Redo());
      Assert.Equal("C1 2/a,b/1", session.Render().Text);
    }

    [Fact]
    public void ARedirectFromAClick_StaysInTheTurn_AndUndoReturnsToWhereItStarted()
    {
      var session = Story(1, "a", "A", "b", "B" + Trail + "(link: \"go\")[(set: $x to 5)(redirect: \"c\")]", "c", "C$x " + Trail, "d", "D" + Trail);
      session.Render();
      var page = session.DispatchEvent(Region(session.Goto("b")));
      Assert.Equal("C5 2/a,b/1", page.Text);
      Assert.False(page.InPlace);
      Assert.NotNull(page.Depart);
      Assert.Equal("D3/a,b,c/1", session.Goto("d").Text);
      Assert.True(session.Undo());
      page = session.Render();
      Assert.Equal("b", page.PassageName);
      Assert.StartsWith("B2/a/1", page.Text);
    }

    [Fact]
    public void ARedirectOnTheFirstTurn_RunsTheStartupPassagesAgain_AndAGotoDoesNot()
    {
      Assert.Equal("2", Story(1, "a", "(redirect: \"b\")", "startup", "(set: $n to it + 1)", "b", "$n").Render().Text);
      Assert.Equal("1", Story(1, "a", "(goto: \"b\")", "startup", "(set: $n to it + 1)", "b", "$n").Render().Text);
      var session = Story(1, "a", "(link: \"go\")[(redirect: \"b\")]", "startup", "(set: $n to it + 1)", "b", "$n");
      Assert.Equal("2", session.DispatchEvent(Region(session.Render())).Text);
    }

    [Fact]
    public void RedirectsInACircle_Stop()
    {
      var session = Story(1, "a", "(link: \"go\")[(redirect: \"b\")]", "b", "(redirect: \"c\")", "c", "(redirect: \"b\")");
      var page = session.DispatchEvent(Region(session.Render()));
      Assert.Contains("redirects", Error(page));
    }

    [Theory]
    [InlineData("(redirect: \"zz\")")]
    [InlineData("(redirect: 2)")]
    [InlineData("(visited: \"zz\")")]
    [InlineData("(visited: 2)")]
    [InlineData("(visited: via it)")]
    [InlineData("(visited: where 1)")]
    [InlineData("(restart:)")]
    [InlineData("(reload:)")]
    public void AWrongCall_IsAnError(string source) => Assert.NotNull(Error(Story(1, "a", source).Render()));

    [Fact]
    public void Visited_KnowsPastPassagesAndThisOne()
    {
      const string Ask = "(print: (visited: \"a\"))(print: (visited: \"b\"))(print: (visited: \"c\"))";
      var session = Story(1, "a", Ask, "b", Ask, "c", "(print: (visited: where its name is \"b\"))(print: (visited: where pos is 4))");
      Assert.Equal("truefalsefalse", session.Render().Text);
      Assert.Equal("truetruefalse", session.Goto("b").Text);
      Assert.Equal("truefalse", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.True(session.Undo());
      Assert.Equal("truefalsefalse", session.Render().Text);
    }

    [Theory]
    [InlineData("(restart:)x")]
    [InlineData("(link: \"go\")[(restart:)x]")]
    public void Restart_StartsTheStoryOver_AndKeepsSaves(string source)
    {
      var session = Story(7, "a", "A$n " + Trail + " (random: 1, 100000)(set: $n to 5)", "startup", "(set: $n to 1)", "b", "(print: $n)(print: (save-game: \"s\"))" + source);
      string first = session.Render().Text;
      var page = session.Goto("b");
      if (Region(page) != null) page = session.DispatchEvent(Region(page));
      Assert.True(page.Restarted);
      Assert.Equal("a", page.PassageName);
      Assert.Equal(first, page.Text);
      Assert.False(page.InPlace);
      Assert.False(session.Undo());
      Assert.False(session.Redo());
      Assert.Single(session.SavedGames());
      Assert.False(session.Goto("a").Restarted);
    }

    [Fact]
    public void Restart_FromTheHost_KeepsAChosenSeed_AndDrawsANewOneOtherwise()
    {
      const string Draw = "(random: 1, 1000000000)";
      var seeded = Story(7, "a", Draw);
      string first = seeded.Render().Text;
      var page = seeded.Restart();
      Assert.Equal(first, page.Text);
      Assert.True(page.Restarted);

      var free = Story(null, "a", Draw);
      Assert.NotEqual(free.Render().Text, free.Restart().Text);
    }
  }
}
