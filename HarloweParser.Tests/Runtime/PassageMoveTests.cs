using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// <see cref="RenderResult.Depart"/> and <see cref="RenderResult.Arrive"/>: the
  /// passage transitions of a command that changed passage. What 3.3.9 plays for
  /// each mix of changers is in the bench's <c>moves</c> suite.
  /// </summary>
  public class PassageMoveTests
  {
    private static readonly PassageTransition Instant = new PassageTransition("instant", 0);
    private static readonly PassageTransition Dissolve = new PassageTransition("dissolve", 800);

    private static StorySession At(string start, string b = "B", string c = "C")
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = start });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = b });
      story.AddPassage(new HarlowePassage { Name = "c", RawBody = c });
      story.StartNode = story.GetPassage("a").Pid;
      return new StorySession(story, 1);
    }

    private static RenderResult ClickFirst(StorySession session, RenderResult page)
    {
      foreach (var e in page.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) return session.DispatchEvent(e.Region.Id);
      return null;
    }

    private static void AssertMove(RenderResult result, string passage, PassageTransition depart, PassageTransition arrive)
    {
      Assert.Equal(passage, result.PassageName);
      Assert.False(result.InPlace);
      Assert.Equal(depart, result.Depart);
      Assert.Equal(arrive, result.Arrive);
    }

    [Theory]
    [InlineData("(link: \"x\")[(t8n-depart: \"slide-left\")+(t8n-arrive: \"zoom\")+(t8n-time: 2s)(goto: \"b\")]")]
    [InlineData("y(t8n-depart: \"slide-left\")+(t8n-arrive: \"zoom\")+(t8n-time: 2s)(click-goto: \"y\", \"b\")")]
    [InlineData("y(t8n-depart: \"slide-left\")+(t8n-arrive: \"zoom\")+(t8n-time: 2s)(mouseover-goto: \"y\", \"b\")")]
    public void ACommandsTransitions_ReachTheResult(string source)
    {
      var session = At(source);
      AssertMove(ClickFirst(session, session.Render()), "b", new PassageTransition("slideleft", 2000), new PassageTransition("zoom", 2000));
    }

    [Fact]
    public void ACommandWithoutAny_HasHarlowes()
    {
      var session = At("(link: \"x\")[(goto: \"b\")]");
      AssertMove(ClickFirst(session, session.Render()), "b", Instant, Dissolve);
    }

    [Fact]
    public void AnUndo_HasItsOwn()
    {
      foreach (string source in new[] { "(link: \"x\")[(t8n-arrive: \"blur\")(undo:)]", "y(t8n-arrive: \"blur\")(click-undo: \"y\")" })
      {
        var session = At("A", source);
        session.Render();
        AssertMove(ClickFirst(session, session.Goto("b")), "a", Instant, new PassageTransition("blur", 800));
      }
    }

    [Fact]
    public void ATimedHook_MovesFromTick()
    {
      var session = At("(after: 1s)[(t8n-depart: \"fade\")(goto: \"b\")]");
      session.Render();
      Assert.Null(session.Tick(500));
      AssertMove(session.Tick(600), "b", new PassageTransition("fade", 800), Dissolve);
    }

    [Fact]
    public void TheHostsOwnMoves_HaveNone()
    {
      var session = At("A");
      AssertMove(session.Render(), "a", null, null);
      AssertMove(session.Goto("b"), "b", null, null);
      Assert.True(session.Undo());
      AssertMove(session.Render(), "a", null, null);
    }

    [Fact]
    public void APassageThatGoesOn_ArrivesAsItsCommandSays_AndLeavesAsTheHostDecides()
    {
      var session = At("A", "(t8n-depart: \"blur\")+(t8n-arrive: \"zoom\")(goto: \"c\")");
      session.Render();
      AssertMove(session.Goto("b"), "c", null, new PassageTransition("zoom", 800));
    }

    [Fact]
    public void AChainOfCommands_LeavesByTheFirstAndArrivesByTheLast()
    {
      var session = At("(link: \"x\")[(t8n-depart: \"fade\")+(t8n-arrive: \"pulse\")(goto: \"b\")]", "(t8n-depart: \"blur\")+(t8n-time: 3s)(goto: \"c\")");
      AssertMove(ClickFirst(session, session.Render()), "c", new PassageTransition("fade", 800), new PassageTransition("dissolve", 3000));
    }

    // Its link's layers say, like any other passage link's.
    [Fact]
    public void ALinkUndo_LeavesItToItsLink()
    {
      var session = At("A", "(t8n-depart: \"zoom\")(link-undo: \"x\")");
      session.Render();
      AssertMove(ClickFirst(session, session.Goto("b")), "a", null, null);
    }

    [Fact]
    public void APageThatStays_HasNone()
    {
      var session = At("(link: \"x\")[hi]");
      var result = ClickFirst(session, session.Render());
      Assert.True(result.InPlace);
      Assert.Null(result.Depart);
      Assert.Null(result.Arrive);
    }

    // A (goto:) that a lambda runs is thrown away, its transitions too.
    [Fact]
    public void ALambdasCommand_DoesNotReplaceThem()
    {
      var session = At("(set: $m to (macro: [(t8n-arrive: \"blur\")(goto: \"c\")]))"
        + "|a>[y](link: \"x\")[(t8n-arrive: \"zoom\")(goto: \"b\")](enchant: ?a, via ($m:))");
      AssertMove(ClickFirst(session, session.Render()), "b", Instant, new PassageTransition("zoom", 800));
    }

    [Theory]
    [InlineData("(live: 1s)[(t8n-depart: \"fade\")(goto: \"c\")]", "c", "fade", "dissolve")]
    [InlineData("(live: 1s)[(t8n-arrive: \"zoom\")(undo:)]", "a", "instant", "zoom")]
    [InlineData("(after: 1s)[(load-game: \"s\")]", "a", "instant", "dissolve")]
    public void EachMoveOnATimer_HasItsTransitions(string source, string passage, string depart, string arrive)
    {
      var session = At("A", source);
      session.Render();
      Assert.True(session.SaveGame("s"));
      session.Goto("b");
      session.Tick(1);
      AssertMove(session.Tick(2000), passage, new PassageTransition(depart, depart == "instant" ? 0 : 800), new PassageTransition(arrive, 800));
    }

    [Fact]
    public void APassageThatUndoesItself_ArrivesAsTheUndoSays()
    {
      var session = At("(link: \"x\")[(t8n-depart: \"fade\")(goto: \"b\")]", "(t8n-arrive: \"zoom\")(undo:)");
      AssertMove(ClickFirst(session, session.Render()), "a", new PassageTransition("fade", 800), new PassageTransition("zoom", 800));
    }

    [Fact]
    public void AnInstantTransition_TakesNoTime()
    {
      var session = At("(link: \"x\")[(t8n-depart: \"instant\")+(t8n-time: 2s)(goto: \"b\")]");
      AssertMove(ClickFirst(session, session.Render()), "b", Instant, new PassageTransition("dissolve", 2000));
    }

    [Fact]
    public void AnEndlessLoop_StillLeftThePageBefore()
    {
      var session = At("(link: \"x\")[(t8n-depart: \"fade\")(goto: \"b\")]", "(goto: \"b\")");
      AssertMove(ClickFirst(session, session.Render()), "b", new PassageTransition("fade", 800), Dissolve);
    }

    [Fact]
    public void ANullName_Throws()
      => Assert.Throws<System.ArgumentNullException>(() => new PassageTransition(null, 800));

    [Fact]
    public void ALoadedGame_ArrivesAsHarlowesDoes()
    {
      var session = At("A", "(link: \"x\")[(load-game: \"s\")]");
      session.Render();
      Assert.True(session.SaveGame("s"));
      AssertMove(ClickFirst(session, session.Goto("b")), "a", Instant, Dissolve);
    }
  }
}
