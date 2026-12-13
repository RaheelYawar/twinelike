using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(undo:)</c>, reference's command in <c>ts/macrolib/commands.ts</c>.
  /// Every expected output was measured on real Harlowe 3.3.9; the bench's
  /// macros and nav suites hold the same cases.
  /// </summary>
  public class UndoMacroTests
  {
    private static StorySession Session(params (string name, string body)[] passages)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      foreach (var (name, body) in passages)
        story.AddPassage(new HarlowePassage { Name = name, RawBody = body });
      story.StartNode = story.GetPassage(passages[0].name).Pid;
      return new StorySession(story, 42);
    }

    private static string FirstTurn(string source) => Session(("test", source)).Render().Text;

    private static List<string> Errors(RenderResult result)
    {
      var errors = new List<string>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors.Add(entry.Content);
      return errors;
    }

    private static string Region(RenderResult result, int index)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive && index-- == 0) return entry.Region.Id;
      return null;
    }

    // ----- No turn to undo: the string shows, as markup -----

    [Theory]
    [InlineData("a(undo:)b", "ab")]
    [InlineData("a(undo:\"x\")b", "axb")]
    [InlineData("a(undo:\"''x''\")b", "axb")]
    [InlineData("(set:$x to 7)a(undo:\"$x\")b", "a7b")]
    [InlineData("a(undo:\"\")b", "ab")]
    [InlineData("(undo:\"x\" + \"y\")", "xy")]
    [InlineData("(undo:(str-repeated:2,\"ab\"))", "abab")]
    [InlineData("(undo:\"x\")(undo:\"y\")", "xy")]
    [InlineData("(if:true)[a(undo:)b]c", "abc")]
    [InlineData("(undo:\"x\")[hook]", "xhook")]
    [InlineData("(undo:\"|h>[hid]\")(show:?h)", "hid")]
    [InlineData("(Undo:\"x\")", "x")]
    [InlineData("(UN_DO:\"x\")", "x")]
    // An attached changer applies to the string.
    [InlineData("(if:false)(undo:\"x\")y", "y")]
    [InlineData("(if:true)(undo:\"x\")y", "xy")]
    [InlineData("(hidden:)(undo:\"x\")y", "y")]
    [InlineData("(t8n-depart:\"dissolve\")(undo:\"x\")", "x")]
    [InlineData("(verbatim:)(undo:\"''x''\")y", "''x''y")]
    [InlineData("(verbatim:)(undo:\"\")y", "y")]
    [InlineData("(verbatim:)(undo:)y", "y")]
    [InlineData("(collapse:)(undo:\"a   b\")y", "a by")]
    // A command: stored, it runs each time it's shown.
    [InlineData("(set:$u to (undo:\"alt\"))$u $u", "alt alt")]
    [InlineData("(set:$u to (undo:))$u", "")]
    [InlineData("(print:(undo:\"alt\"))", "[A (undo:) command]")]
    [InlineData("(set:$u to (undo:\"alt\"))(print:$u)", "[A (undo:) command]")]
    [InlineData("(set:$u to (undo:))(print:$u is (undo:))", "true")]
    [InlineData("(print:(undo:\"a\") is (undo:\"a\"))", "true")]
    [InlineData("(print:(undo:\"a\") is (undo:\"b\"))", "false")]
    [InlineData("(set:$u to (undo:\"a\"))(print:(datatype:$u))", "[the command datatype]")]
    [InlineData("(verbatim-source:(undo:\"a\"))", "(undo:\"a\")")]
    [InlineData("(print:(source:(undo:\"a\")))", "a")]
    public void FirstTurn_ShowsTheString(string source, string expected)
    {
      Assert.Equal(expected, FirstTurn(source));
    }

    [Fact]
    public void FirstTurn_StringMarkup_MakesALink()
    {
      var result = Session(("test", "(undo:\"[[b]]\")"), ("b", "B")).Render();
      Assert.Contains(result.Entries, e => e.Kind == BufferedRenderOutput.Kind.Link && e.Target == "b");
    }

    [Fact]
    public void FirstTurn_StringMarkup_ErrorsWhereItIs()
    {
      var result = Session(("test", "(undo:\"(print:)\")z")).Render();
      Assert.Single(Errors(result));
      Assert.Equal("z", result.Text);
    }

    [Fact]
    public void FirstTurn_StringMarkup_RunsBeforeTheRest()
    {
      // A temp variable set later in the passage isn't there yet.
      var result = Session(("test", "(undo:\"_t\")(set:_t to 3)(undo:\"_t\")")).Render();
      Assert.Single(Errors(result));
      Assert.Equal("3", result.Text);
    }

    [Theory]
    [InlineData("(undo:2)", "The (undo:) macro's 1st value is the number 2, but should be (optional) a string.")]
    [InlineData("(undo:true)", "The (undo:) macro's 1st value is the boolean value 'true', but should be (optional) a string.")]
    public void WrongType_Errors(string source, string message)
    {
      var errors = Errors(Session(("test", source)).Render());
      Assert.Equal(new[] { message }, errors);
    }

    [Fact]
    public void TooManyValues_Errors()
    {
      var errors = Errors(Session(("test", "(undo:\"a\",\"b\")")).Render());
      Assert.Single(errors);
      Assert.Contains("undo", errors[0]);
    }

    [Fact]
    public void WrongType_ErrorsEvenWithATurnToUndo()
    {
      var session = Session(("test", "T"), ("b", "B(undo:2)"));
      session.Render();
      var result = session.Goto("b");
      Assert.Equal("b", result.PassageName);
      Assert.Single(Errors(result));
    }

    // ----- A turn to undo -----

    [Fact]
    public void Undo_ReturnsToThePreviousTurn_ForgettingItsChanges()
    {
      var session = Session(("test", "T(print:turns) $x [[b]]"), ("b", "(set:$x to 5)(undo:)X"));
      session.Render();
      var result = session.Goto("b");
      Assert.Equal("test", result.PassageName);
      // Text leaves out the link, which follows as its own entry.
      Assert.Equal("T1 0 ", result.Text);
      Assert.Contains(result.Entries, e => e.Kind == BufferedRenderOutput.Kind.Link && e.Target == "b");
      Assert.Equal("test", session.CurrentPassage);
      Assert.False(session.CanUndo);
    }

    [Fact]
    public void Undo_StopsThePassage()
    {
      var session = Session(("test", "T"), ("b", "B(undo:)(set:$y to 1)X"));
      session.Render();
      var result = session.Goto("b");
      Assert.Equal("T", result.Text);
      Assert.False(session.TryGetVariable("y", out _));
    }

    [Fact]
    public void Undo_StopsThePassage_BeforeWhatOutlivesTheTurn()
    {
      // A save slot outlives an undo, so it shows whether the passage went on.
      var session = Session(("test", "T"), ("b", "(undo:)(save-game:\"s\")"));
      session.Render();
      Assert.Equal("T", session.Goto("b").Text);
      Assert.False(session.SavedGames().ContainsKey("s"));
    }

    [Fact]
    public void Undo_VisitsTurnsAndHistory_AreThePreviousTurns()
    {
      var visits = Session(("test", "T(print:visits)"), ("b", "B(undo:)"));
      visits.Render();
      Assert.Equal("T1", visits.Goto("b").Text);
      Assert.Equal("T1", visits.Goto("b").Text);

      var turns = Session(("test", "T(print:turns)"), ("b", "B(print:turns)"), ("c", "(undo:)"));
      turns.Render();
      Assert.Equal("B2", turns.Goto("b").Text);
      Assert.Equal("B2", turns.Goto("c").Text);

      var history = Session(("test", "T(print:(history:))"), ("b", "B(print:(history:))"), ("c", "(undo:)"));
      history.Render();
      history.Goto("b");
      Assert.Equal("Btest", history.Goto("c").Text);
    }

    [Fact]
    public void Undo_ThenUndo_GoesBackAgain()
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", "C(undo:)"));
      session.Render();
      session.Goto("b");
      Assert.Equal("B", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.Equal("T", session.Render().Text);
    }

    [Fact]
    public void Undo_CanBeRedone_WhichUndoesAgain()
    {
      var session = Session(("test", "T"), ("b", "B(undo:)"));
      session.Render();
      session.Goto("b");
      Assert.True(session.CanRedo);
      Assert.True(session.Redo());
      Assert.Equal("T", session.Render().Text);
      Assert.Equal("test", session.CurrentPassage);
    }

    [Fact]
    public void Undo_ARedoneTurnWithAClick_UndoesAgain()
    {
      var session = Session(("test", "T"), ("b", "(link:\"l\")[(set:$v to 1)(undo:)]"));
      session.Render();
      var b = session.Goto("b");
      Assert.Equal("T", session.DispatchEvent(Region(b, 0)).Text);
      Assert.True(session.Redo());
      Assert.Equal("l", session.Render().Text);
    }

    [Fact]
    public void Undo_TheRandomStream_IsTheTurnsAgain()
    {
      var session = Session(("test", "T(seed:\"q\")(random:1,1000)"), ("b", "(random:1,1000)(undo:)"));
      Assert.Equal("T754", session.Render().Text);
      Assert.Equal("T754", session.Goto("b").Text);
    }

    [Fact]
    public void Undo_TheStartingVariables_AreRestored()
    {
      var session = Session(("test", "T(print:$n)(set:$n to it+1)"), ("b", "B(undo:)"));
      Assert.Equal("T0", session.Render().Text);
      Assert.Equal("T0", session.Goto("b").Text);
    }

    [Fact]
    public void Undo_TheStringIsIgnored()
    {
      var session = Session(("test", "T"), ("b", "B(undo:\"alt\")"));
      session.Render();
      Assert.Equal("T", session.Goto("b").Text);
    }

    [Theory]
    // An attached changer does nothing, (if: false) included.
    [InlineData("(text-style:\"bold\")(undo:)B")]
    [InlineData("(if:false)(undo:)B")]
    [InlineData("(hidden:)(undo:)B")]
    [InlineData("(t8n-depart:\"dissolve\")(undo:)B")]
    [InlineData("(verbatim:)(undo:\"no\")B")]
    public void Undo_IgnoresAnAttachedChanger(string body)
    {
      var session = Session(("test", "T"), ("b", body));
      session.Render();
      Assert.Equal("T", session.Goto("b").Text);
    }

    [Fact]
    public void Undo_InsideDisplay_UndoesTheTurn()
    {
      var session = Session(("test", "T"), ("b", "(display:\"u\")after"), ("u", "U(undo:)"));
      session.Render();
      Assert.Equal("T", session.Goto("b").Text);
    }

    [Theory]
    [InlineData("B$c")]
    [InlineData("B(either:$c)")]
    public void Undo_AStoredCommand_UndoesWhereItIsShown(string body)
    {
      var session = Session(("test", "T(set:$c to (undo:))"), ("b", body));
      session.Render();
      Assert.Equal("T", session.Goto("b").Text);
    }

    [Fact]
    public void Undo_InAnArray_DoesNotRun()
    {
      var session = Session(("test", "T"), ("b", "B(set:$x to (a:(undo:)))"));
      session.Render();
      Assert.Equal("B", session.Goto("b").Text);
    }

    [Theory]
    [InlineData("(link:\"back\")[(undo:)]")]
    [InlineData("(link:\"back\")[(undo:\"no\")]")]
    public void Undo_FromALink_UndoesWhenClicked(string body)
    {
      var session = Session(("test", "T"), ("b", body));
      session.Render();
      var b = session.Goto("b");
      Assert.Equal("back", b.Text);
      Assert.Equal("T", session.DispatchEvent(Region(b, 0)).Text);
    }

    [Fact]
    public void Undo_FromAClickMacro_UndoesWhenClicked()
    {
      var session = Session(("test", "T"), ("b", "(click:\"B\")[(undo:)]B"));
      session.Render();
      var b = session.Goto("b");
      Assert.Equal("B", b.Text);
      Assert.Equal("T", session.DispatchEvent(Region(b, 0)).Text);
    }

    [Fact]
    public void Undo_FromALinkOnTheFirstTurn_ShowsTheString()
    {
      var session = Session(("test", "T(link:\"l\")[(undo:\"none\")]"), ("b", "B"));
      var first = session.Render();
      Assert.Equal("Tnone", session.DispatchEvent(Region(first, 0)).Text);
      // Back on the first turn after an undo, the same.
      session.Goto("b");
      Assert.True(session.Undo());
      var again = session.Render();
      Assert.Equal("Tl", again.Text);
      Assert.Equal("Tnone", session.DispatchEvent(Region(again, 0)).Text);
    }

    [Fact]
    public void Undo_InALinkOnARestoredTurn_Undoes()
    {
      var session = Session(("test", "T"), ("b", "(link:\"x\")[(undo:)]"), ("c", "C"));
      session.Render();
      session.Goto("b");
      session.Goto("c");
      Assert.True(session.Undo());
      var b = session.Render();
      Assert.Equal("x", b.Text);
      Assert.Equal("T", session.DispatchEvent(Region(b, 0)).Text);
    }

    [Fact]
    public void Undo_InAnAfterHook_UndoesWhenItRuns()
    {
      // The manual's example: "(after:2s)[(undo:)] will undo the current turn after 2 seconds."
      var session = Session(("test", "T"), ("b", "B(after:100ms)[(undo:)]"));
      session.Render();
      Assert.Equal("B", session.Goto("b").Text);
      var result = session.Tick(200);
      Assert.NotNull(result);
      Assert.Equal("T", result.Text);
      Assert.Equal("test", session.CurrentPassage);
    }

    [Fact]
    public void Undo_AfterARedirect_UndoesTheWholeTurn()
    {
      // Deliberate (MACRO-DIVERGENCES.md #64): an in-passage (go-to:) is a
      // redirect within the turn here, so the turn it ends in started at "b".
      // 3.3.9 counts "c" as a third turn, prints C3, and an undo there lands
      // on "b", whose (go-to:) runs again.
      var session = Session(("test", "T"), ("b", "(go-to:\"c\")"), ("c", "C(print:turns)"), ("d", "(undo:)"));
      session.Render();
      Assert.Equal("C2", session.Goto("b").Text);
      Assert.Equal("C2", session.Goto("d").Text);
    }

    [Fact]
    public void Undo_WithOutputChangerOutsideCustomMacro_BlocksRatherThanUndoing()
    {
      var session = Session(("test", "T"), ("b", "B(output:)(undo:)(print:\"after\")"));
      session.Render();
      var result = session.Goto("b");
      Assert.Equal("b", result.PassageName);
      Assert.Equal("B", result.Text);
      Assert.Empty(Errors(result));
    }

    [Fact]
    public void Undo_WithOutputChangerInsideCustomMacro_DoesNotUndoAtCallTime()
    {
      var session = Session(
        ("test", "(set:$m to (macro:[(output:)(undo:)]))T"),
        ("b", "B(set:$c to ($m:))after"));
      session.Render();
      var result = session.Goto("b");
      Assert.Equal("b", result.PassageName);
      Assert.Empty(Errors(result));
      Assert.Equal("Bafter", result.Text);
    }

    [Fact]
    public void Undo_AfterLoadingATurnThatUndoes_DoesNotCrashOrDoubleUndo()
    {
      var storage = new Harlowe.Runtime.Saving.InMemorySaveStorage();
      var story = new HarloweStory { FormatVersion = "3.3.9", Ifid = "UNDO-LOAD-TEST" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "A" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "(if: (saved-games:) contains \"s\")[(undo:)](save-game: \"s\")B" });
      story.StartNode = story.GetPassage("a").Pid;
      var session = new StorySession(story, 42, storage);
      session.Render();
      Assert.Equal("B", session.Goto("b").Text);

      // Load the save at turn 2 ("b") and undo straight away without calling Render().
      Assert.True(session.LoadGame("s"));
      Assert.True(session.Undo());
      Assert.Equal("a", session.CurrentPassage);
      Assert.False(session.CanUndo);
      Assert.Equal("A", session.Render().Text);
    }

    [Fact]
    public void Undo_AndLoadGameCycle_StopsWithLoopGuardError()
    {
      var storage = new Harlowe.Runtime.Saving.InMemorySaveStorage();
      var story = new HarloweStory { FormatVersion = "3.3.9", Ifid = "UNDO-LOAD-CYCLE" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "A(if: (saved-games:) contains \"s\")[(load-game: \"s\")]" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "(save-game: \"s\")(undo:)" });
      story.StartNode = story.GetPassage("a").Pid;
      var session = new StorySession(story, 42, storage);
      Assert.Equal("A", session.Render().Text);

      // b saves [a, b] and undoes to a -> a loads s -> b undoes to a -> loop guard stops a's second load.
      var result = session.Goto("b");
      Assert.Equal("a", result.PassageName);
      Assert.Single(Errors(result));
      Assert.Contains("immediately after loading a game", Errors(result)[0]);
    }
  }
}
