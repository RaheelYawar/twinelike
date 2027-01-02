using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// The storylet and metadata macros. What each case shows was recorded on the
  /// Harlowe 3.3.9 build, as the bench's <c>nav/storylets</c> cases were.
  /// </summary>
  public class StoryletMacroTests
  {
    private const string List = "(for: each _s, ...(open-storylets:))[(print: _s's name),]";

    private static StorySession Session(string test, params (string name, string body)[] others)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = test });
      foreach (var (name, body) in others) story.AddPassage(new HarlowePassage { Name = name, RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42);
    }

    /// <summary>The page's text, with <c>[label>target]</c> for a link and <c>!</c> for each error.</summary>
    private static string Shown(RenderResult page)
    {
      var sb = new StringBuilder();
      foreach (var e in page.Entries)
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Text: sb.Append(e.Content); break;
          case BufferedRenderOutput.Kind.Link: sb.Append('[').Append(e.Content).Append('>').Append(e.Target).Append(']'); break;
          case BufferedRenderOutput.Kind.Error: sb.Append('!'); break;
        }
      return sb.ToString();
    }

    private static string Render(string test, params (string name, string body)[] others) => Shown(Session(test, others).Render());

    private static List<string> Errors(string test, params (string name, string body)[] others)
    {
      var errors = new List<string>();
      foreach (var e in Session(test, others).Render().Entries) if (e.Kind == BufferedRenderOutput.Kind.Error) errors.Add(e.Content);
      return errors;
    }

    [Fact]
    public void OpenStorylets_AreTheOnesWhoseConditionIsTrueNow()
    {
      var session = Session("(set: $x to it + 1)" + List, ("a", "(storylet: when $x is 1)A"), ("b", "(storylet: when $x is 2)B"), ("c", "C"));
      Assert.Equal("a,", Shown(session.Render()));
      Assert.Equal("b,", Shown(session.Goto("test")));
    }

    [Fact]
    public void OpenStorylets_GoByUrgencyAndThenByName()
      => Assert.Equal("c,a2,a10,b,d,", Render(List, ("a10", "(storylet: when true)"), ("d", "(urgency: -1)(storylet: when true)"), ("b", "(storylet: when true)"), ("a2", "(storylet: when true)"), ("c", "(storylet: when true)(urgency: 2)")));

    [Fact]
    public void OnlyTheMostExclusiveOfTheOpenStoryletsCount()
    {
      Assert.Equal("b,", Render(List, ("a", "(storylet: when true)(urgency: 9)"), ("b", "(storylet: when true)(exclusivity: 1)"), ("c", "(storylet: when false)(exclusivity: 2)")));
    }

    [Fact]
    public void Visits_InACondition_AreTheStoryletsOwn()
    {
      var session = Session(List, ("a", "(storylet: when visits is 0)A"), ("b", "(storylet: when visits is 1)B"));
      Assert.Equal("a,", Shown(session.Render()));
      session.Goto("a");
      Assert.Equal("", Shown(session.Goto("test")));
      session.Goto("b");
      Assert.Equal("b,", Shown(session.Goto("test")));
      Assert.Equal(3, session.Visits.AsNumber);
    }

    [Fact]
    public void AConditionsError_NamesItsPassage()
    {
      var errors = Errors("(open-storylets:)(link-storylet: 1)", ("a", "(storylet: when 1)"));
      Assert.Equal(2, errors.Count);
      Assert.StartsWith("There's an error in the storylet passage \"a\": ", errors[0]);
      Assert.Equal(errors[0], errors[1]);
    }

    [Theory]
    [InlineData("when (open-storylets:)'s length is 0")]
    [InlineData("when exits is 0")]
    [InlineData("when time > 0")]
    [InlineData("when it is 0")]
    [InlineData("when _x is 0")]
    public void AConditionCantUseWhatDependsOnThePage(string condition)
      => Assert.Equal("!", Render("(set: _x to 0)(open-storylets:)", ("a", $"(storylet: {condition})")));

    [Fact]
    public void AConditionThatAsksForStoryletsThroughACustomMacro_IsAnErrorAndNotALoop()
      => Assert.Contains("!", Render("(set: $f to (macro: [(output: (open-storylets:)'s length)]))(open-storylets:)", ("a", "(storylet: when ($f:) is 0)")));

    [Fact]
    public void Metadata_IsInThePassagesDatamap()
    {
      const string a = "(storylet: when $x is 2)(urgency: 2)(metadata: 'mood', 'calm', 'n', 1 + 1)A";
      Assert.Equal("2 calm 2", Render("(print: (passage: 'a')'s urgency) (print: (passage: 'a')'s mood) (print: (passages: where its name is 'a')'s 1st's n)", ("a", a)));
      Assert.Equal("a,", Render("(for: each _p, ...(passages: where it contains 'mood'))[(print: _p's name),]", ("a", a)));
      Assert.Equal("1", Render("(print: (open-storylets: where it contains 'mood')'s length)", ("a", "(storylet: when true)(metadata: 'mood', 1)"), ("b", "(storylet: when true)")));
    }

    [Fact]
    public void Metadata_IsWorkedOutBeforeTheStoryStarts()
    {
      Assert.Equal("0", Render("(set: $x to 5)(print: (passage: 'a')'s v)", ("a", "(metadata: 'v', $x)")));
      // Nor does it take the story's random numbers.
      const string draw = "(random: 1, 1000000)";
      Assert.Equal(Render(draw), Render(draw, ("a", "(metadata: 'v', (random: 1, 1000000))")));
    }

    [Fact]
    public void Metadata_IsReadAgainWhenAPassageChanges()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = List });
      var a = new HarlowePassage { Name = "a", RawBody = "(storylet: when false)" };
      story.AddPassage(a);
      story.StartNode = story.GetPassage("test").Pid;
      var session = new StorySession(story);
      Assert.Equal("", Shown(session.Render()));
      a.RawBody = "(storylet: when true)";
      Assert.Equal("a,", Shown(session.Goto("test")));
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "(storylet: when true)" });
      Assert.Equal("a,b,", Shown(session.Goto("test")));
      story.RemovePassage("a");
      Assert.Equal("b,", Shown(session.Goto("test")));
    }

    [Fact]
    public void Partial_RefusesTheMetadataMacros() => Assert.Equal("!", Render("(set: $f to (partial: 'urgency', 1))"));

    [Fact]
    public void Metadata_IsReadAgainForALoadedGame()
    {
      var storage = new Harlowe.Runtime.Saving.InMemorySaveStorage();
      StorySession Play()
      {
        var story = new HarloweStory { FormatVersion = "3.3.9" };
        story.AddPassage(new HarlowePassage { Name = "test", RawBody = "(set: $x to 1)(set: $open to (open-storylets:))" });
        story.AddPassage(new HarlowePassage { Name = "b", RawBody = List + "(print: $open's 1st's urgency)" });
        story.AddPassage(new HarlowePassage { Name = "a", RawBody = "(storylet: when $x is 1)(urgency: 3)" });
        story.StartNode = story.GetPassage("test").Pid;
        return new StorySession(story, storage);
      }
      var first = Play();
      first.Render();
      Assert.Equal("a,3", Shown(first.Goto("b")));
      Assert.True(first.SaveGame("s"));
      var second = Play();
      Assert.True(second.LoadGame("s"));
      Assert.Equal("a,3", Shown(second.Render()));
    }

    [Theory]
    [InlineData("text (b4r: 'solid')[x](urgency: 1)", "can't come after")]
    [InlineData("(if: true)[(urgency: 1)]", "can't come after")]
    [InlineData("(metadata: 'a', (urgency: 1))", "can't be inside")]
    [InlineData("(urgency: 1)(urgency: 1)", "more than one")]
    [InlineData("(urgency: '1')", "should be a number")]
    [InlineData("(storylet: where true)", "when ...")]
    [InlineData("(metadata: 'name', 1)", "already has")]
    [InlineData("(metadata: 'urgency', 1)(urgency: 2)", "already has")]
    public void AMisplacedOrWrongDeclaration_IsAnErrorOnTheStorysFirstPage(string body, string says)
    {
      var error = Assert.Single(Errors("start", ("a", body)));
      Assert.StartsWith("In \"a\": ", error);
      Assert.Contains(says, error);
    }

    [Theory]
    [InlineData("text $x [[b]] |h>[(urgency: 1)]")]
    [InlineData("''(urgency: 1)''")]
    [InlineData("{(urgency: 1)}")]
    [InlineData("(urgency: 1)(storylet: when true)(if: true)[x]")]
    public void ADeclarationCanFollowTextAndStandInHooksAndFormatting(string body)
      => Assert.Equal("1", Render("(print: (passage: 'a')'s urgency)", ("a", body), ("b", "")));

    [Fact]
    public void AStorysErrors_ShowOnItsFirstPageOnly()
    {
      var session = Session("T", ("a", "(urgency: '1')A"));
      Assert.Equal("!T", Shown(session.Render()));
      Assert.Equal("!A", Shown(session.Goto("a")));
      session.Undo();
      Assert.Equal("T", Shown(session.Render()));
    }

    [Theory]
    [InlineData("<(storylet: when true)(urgency: 1)(metadata: 'a', 1)>", "<>")]
    [InlineData("<(print: (storylet: when true))>", "!<!>")]
    [InlineData("<(if: true)+(urgency: 4)[x]>", "!<!x>")]
    public void ThePassageItselfShowsNothingForThem(string body, string shown) => Assert.Equal(shown, Render(body));

    [Fact]
    public void ACommentedOutOrVerbatimDeclaration_DoesntCount()
      => Assert.Equal("", Render(List, ("a", "<!-- (storylet: when true) -->"), ("b", "`(storylet: when true)`")));

    [Theory]
    [InlineData("(link-storylet: 1)", "[a>a]")]
    [InlineData("(link-storylet: 2)", "[bc>b//c//]")]
    [InlineData("(link-storylet: -1)", "[bc>b//c//]")]
    [InlineData("(link-storylet: 'go', 1)", "[go>a]")]
    [InlineData("(link-storylet: '', 1)", "[a>a]")]
    [InlineData("(link-storylet: where its name is not 'a')", "[bc>b//c//]")]
    [InlineData("<(link-storylet: 3)>", "<>")]
    [InlineData("(link-storylet: 3, 'none')", "none")]
    [InlineData("(link-storylet: 'go', 3, 'none')", "none")]
    [InlineData("(link-storylet: 'go', where false, 'none')", "none")]
    [InlineData("(link-storylet: 0)", "!")]
    [InlineData("(link-storylet: 1.5)", "!")]
    [InlineData("(link-storylet: 'go')", "!")]
    [InlineData("(link-storylet: 'go', 'none')", "!")]
    [InlineData("(link-storylet: when true)", "!")]
    [InlineData("(set: $l to (link-storylet: 0))", "!")]
    [InlineData("(transition: 'pulse')(link-storylet: 1)", "!")]
    [InlineData("(transition-arrive: 'pulse')(link-storylet: 1)", "[a>a]")]
    [InlineData("(transition-arrive: 'pulse')(link-storylet: 3, 'none')", "none")]
    [InlineData("(verbatim:)(link-storylet: 3, \"no''n''e\")", "no''n''e")]
    public void LinkStorylet(string body, string shown)
    {
      // A label is markup, so a flat host gets its text without the slashes.
      Assert.Equal(shown, Render(body, ("a", "(storylet: when true)"), ("b//c//", "(storylet: when true)")));
    }

    [Fact]
    public void AStoredLinkStorylet_LooksAgainEachTimeItShows()
    {
      var session = Session("(set: $l to (link-storylet: 1, 'none'))$l", ("a", "(storylet: when visits is 0)[[b]]"), ("b", "$l"));
      Assert.Equal("[a>a]", Shown(session.Render()));
      session.Goto("a");
      Assert.Equal("none", Shown(session.Goto("b")));
    }
  }
}
