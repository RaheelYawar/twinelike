using System.Collections.Generic;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(mock-visits:)</c> and <c>(mock-turns:)</c>, reference's debug-only
  /// commands in <c>ts/macrolib/commands.ts</c>, and
  /// <see cref="StorySession.DebugMode"/>. Every expected output was measured
  /// on real Harlowe 3.3.9, in debug mode unless a test says otherwise; the
  /// bench's nav suite holds the same cases.
  /// </summary>
  public class MockMacroTests
  {
    private const string Counts = "(print:turns)/(print:(history:))/(print:visits)";

    private static StorySession Session(bool debug, params (string name, string body)[] passages)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      foreach (var (name, body) in passages)
        story.AddPassage(new HarlowePassage { Name = name, RawBody = body });
      story.StartNode = story.GetPassage(passages[0].name).Pid;
      return new StorySession(story, 42) { DebugMode = debug };
    }

    private static StorySession Debug(params (string name, string body)[] passages) => Session(true, passages);

    /// <summary>Renders the start, then goes to each passage in turn, returning the last page's text.</summary>
    private static string Play(StorySession session, params string[] go)
    {
      var result = session.Render();
      for (int i = 0; i < go.Length; i++) result = session.Goto(go[i]);
      return result.Text;
    }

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

    private static string Blob(StorySession session)
    {
      var blob = new System.Text.StringBuilder();
      foreach (char c in session.SaveGameToString())
        if (!char.IsWhiteSpace(c)) blob.Append(c);
      return blob.ToString();
    }

    // ----- Debug mode -----

    [Fact]
    public void DebugMode_IsOffUnlessTheHostSetsIt()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = "x" });
      story.StartNode = story.GetPassage("test").Pid;
      Assert.False(new StorySession(story).DebugMode);
    }

    [Theory]
    [InlineData("(mock-visits:\"b\")x", "(mock-visits:) cannot be used outside of debug mode.")]
    [InlineData("(mock-turns:1)x", "(mock-turns:) cannot be used outside of debug mode.")]
    // Debug mode is checked before the passages are.
    [InlineData("(mock-visits:\"zz\")x", "(mock-visits:) cannot be used outside of debug mode.")]
    // The values' types are checked before debug mode.
    [InlineData("(mock-turns:-1)x", "The (mock-turns:) macro's 1st value is the number -1, but should be a whole number between 0 and Infinity.")]
    [InlineData("(mock-visits:2)x", "The (mock-visits:) macro's 1st value is the number 2, but should be a string.")]
    // An attached changer never gets the chance to be refused.
    [InlineData("(if:true)(mock-turns:1)x", "(mock-turns:) cannot be used outside of debug mode.")]
    public void OutsideDebugMode_Errors(string source, string message)
    {
      var result = Session(false, ("test", source), ("b", "B")).Render();
      Assert.Equal(new[] { message }, Errors(result));
      Assert.Equal("x", result.Text);
    }

    [Theory]
    [InlineData("(print:(mock-turns:2))")]
    [InlineData("(set:$m to (mock-turns:2))")]
    [InlineData("(print:(mock-visits:\"b\"))")]
    public void OutsideDebugMode_ErrorsWhereverItsMade(string source)
    {
      var errors = Errors(Session(false, ("test", source), ("b", "B")).Render());
      Assert.Single(errors);
      Assert.EndsWith("cannot be used outside of debug mode.", errors[0]);
    }

    [Fact]
    public void OutsideDebugMode_ChangesNothing()
    {
      var session = Session(false, ("test", "(mock-visits:\"b\")(mock-turns:3)" + Counts), ("b", "B"));
      Assert.Equal("1//1", session.Render().Text);
    }

    [Fact]
    public void DebugMode_CanBeTurnedOnLater()
    {
      var session = Session(false, ("test", "T"), ("b", "(mock-turns:3)" + Counts));
      session.Render();
      session.DebugMode = true;
      Assert.Equal("5/test/1", session.Goto("b").Text);
    }

    [Fact]
    public void DebugMode_TurnedOff_KeepsWhatTheMocksDid()
    {
      var session = Debug(("test", "(mock-visits:\"b\")(mock-turns:3)T"), ("b", "B" + Counts));
      session.Render();
      session.DebugMode = false;
      Assert.Equal("B5/b,test/2", session.Goto("b").Text);
    }

    [Fact]
    public void OutsideASession_IsNotDebugMode()
    {
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var args = new List<HarloweValue> { HarloweValue.OfNumber(1) };
      var result = registry.Invoke("mock-turns", args, new MacroContext());
      Assert.True(result.IsError);
      Assert.Equal("(mock-turns:) cannot be used outside of debug mode.", result.ErrorMessage);
    }

    // ----- The macros in debug mode -----

    [Theory]
    [InlineData("(mock-visits:\"zz\")x", "I can't mock-visit 'zz' because no passage with that name exists.")]
    [InlineData("(mock-visits:\"B\")x", "I can't mock-visit 'B' because no passage with that name exists.")]
    [InlineData("(mock-visits:2)x", "The (mock-visits:) macro's 1st value is the number 2, but should be a string.")]
    [InlineData("(mock-visits:\"b\",2)x", "The (mock-visits:) macro's 2nd value is the number 2, but should be a string.")]
    [InlineData("(mock-turns:-1)x", "The (mock-turns:) macro's 1st value is the number -1, but should be a whole number between 0 and Infinity.")]
    [InlineData("(mock-turns:1.5)x", "The (mock-turns:) macro's 1st value is the number 1.5, but should be a whole number between 0 and Infinity.")]
    [InlineData("(mock-turns:\"a\")x", "The (mock-turns:) macro's 1st value is the string \"a\", but should be a whole number between 0 and Infinity.")]
    public void WrongValue_Errors(string source, string message)
    {
      var result = Debug(("test", source), ("b", "B")).Render();
      Assert.Equal(new[] { message }, Errors(result));
      Assert.Equal("x", result.Text);
    }

    [Theory]
    // 3.3.9 and 4.0 type (mock-visits:)'s values rest(String), which needs one,
    // though the manual says (mock-visits:) clears the mock visits.
    [InlineData("(mock-visits:)x")]
    [InlineData("(mock-turns:)x")]
    [InlineData("(mock-turns:1,2)x")]
    public void WrongCount_Errors(string source)
    {
      var result = Debug(("test", source)).Render();
      Assert.Single(Errors(result));
      Assert.Equal("x", result.Text);
    }

    [Theory]
    [InlineData("(if:true)(mock-visits:\"b\")x", "A (mock-visits:) command can't have changers like (if:) attached.")]
    [InlineData("(if:true)(mock-turns:1)x", "A (mock-turns:) command can't have changers like (if:) attached.")]
    public void AttachedChanger_Errors(string source, string message)
    {
      var result = Debug(("test", source), ("b", "B")).Render();
      var errors = Errors(result);
      Assert.Single(errors);
      Assert.StartsWith(message, errors[0]);
      Assert.Equal("x", result.Text);
    }

    [Theory]
    [InlineData("(print:(mock-visits:\"b\"))", "[A (mock-visits:) command]")]
    [InlineData("(print:(mock-turns:2))", "[A (mock-turns:) command]")]
    public void Printed_IsACommand(string source, string expected)
    {
      Assert.Equal(expected, Debug(("test", source), ("b", "B")).Render().Text);
    }

    [Theory]
    [InlineData("(mock-visits:\"b\",\"test\")x", "x1/b,test/2")]
    [InlineData("(set:$m to (mock-visits:\"b\"))$m", "1/b/1")]
    [InlineData("(mock-visits:\"b\")(mock-visits:\"test\")", "1/test/2")]
    [InlineData("(mock-visits:...(a:\"b\",\"b\"))", "1/b,b/1")]
    [InlineData("(mock-turns:5)(mock-turns:2)", "3//1")]
    [InlineData("(mock-turns:0)x", "x1//1")]
    [InlineData("(mock-turns:-0)x", "x1//1")]
    [InlineData("(mock-turns:1e400)x", "xInfinity//1")]
    public void OnTheFirstTurn(string source, string expected)
    {
      var result = Debug(("test", source + Counts), ("b", "B")).Render();
      Assert.Empty(Errors(result));
      Assert.Equal(expected, result.Text);
    }

    [Fact]
    public void WhatCameBefore_IsUnchanged()
    {
      Assert.Equal("T1//11/b/1", Debug(("test", "T" + Counts + "(mock-visits:\"b\")" + Counts), ("b", "B")).Render().Text);
    }

    [Fact]
    public void FromADisplayedPassage()
    {
      Assert.Equal("T2/m/1", Debug(("test", "(display:\"m\")T" + Counts), ("m", "(mock-visits:\"m\")(mock-turns:1)")).Render().Text);
    }

    [Fact]
    public void MockVisits_ComeBeforeTheRealOnes()
    {
      var session = Debug(("test", "(mock-visits:\"b\",\"b\")T" + Counts), ("b", "B" + Counts));
      Assert.Equal("T1/b,b/1", session.Render().Text);
      Assert.Equal("B2/b,b,test/3", session.Goto("b").Text);
    }

    [Fact]
    public void MockVisits_OfThePassageItsOn()
    {
      var session = Debug(("test", "(mock-visits:\"test\",\"test\")T" + Counts));
      Assert.Equal("T1/test,test/3", session.Render().Text);
      Assert.Equal("T2/test,test,test/4", session.Goto("test").Text);
    }

    // ----- Across turns -----

    [Fact]
    public void LastsUntilTheTurnIsUndone()
    {
      var session = Debug(("test", "T" + Counts), ("b", "(mock-visits:\"c\",\"b\")(mock-turns:2)B" + Counts), ("c", "C" + Counts));
      Assert.Equal("T1//1", session.Render().Text);
      Assert.Equal("B4/c,b,test/2", session.Goto("b").Text);
      Assert.Equal("C5/c,b,test,b/2", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.Equal("B4/c,b,test/2", session.Render().Text);
      Assert.True(session.Undo());
      Assert.Equal("T1//1", session.Render().Text);
      Assert.Equal("B4/c,b,test/2", session.Goto("b").Text);
    }

    [Fact]
    public void ALaterTurn_Replaces()
    {
      var session = Debug(("test", "(mock-visits:\"b\")(mock-turns:3)T" + Counts), ("b", "(mock-visits:\"c\")(mock-turns:1)B" + Counts), ("c", "C" + Counts));
      Assert.Equal("T4/b/1", session.Render().Text);
      Assert.Equal("B3/c,test/1", session.Goto("b").Text);
      Assert.Equal("C4/c,test,b/2", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.Equal("B3/c,test/1", session.Render().Text);
    }

    [Fact]
    public void MockTurnsZero_OnALaterTurn_TakesThemAway()
    {
      var session = Debug(("test", "(mock-turns:5)T" + Counts), ("b", "(mock-turns:0)B" + Counts), ("c", "C" + Counts));
      Assert.Equal("C3/test,b/1", Play(session, "b", "c"));
    }

    [Fact]
    public void Redo_BringsThemBack()
    {
      var session = Debug(("test", "T" + Counts), ("b", "(mock-visits:\"c\")B" + Counts), ("c", "C" + Counts));
      Play(session, "b", "c");
      Assert.True(session.Undo());
      session.Render();
      Assert.True(session.Undo());
      Assert.Equal("T1//1", session.Render().Text);
      Assert.True(session.Redo());
      Assert.Equal("B2/c,test/1", session.Render().Text);
      Assert.True(session.Redo());
      Assert.Equal("C3/c,test,b/2", session.Render().Text);
    }

    [Fact]
    public void FromAClick_IsUndoneWithTheTurn()
    {
      // Undoing to the turn re-renders it, so the link is unclicked again.
      var session = Debug(("test", "T"), ("b", "(link:\"f\")[(mock-visits:\"c\")(mock-turns:5)]B" + Counts), ("c", "C" + Counts));
      session.Render();
      var b = session.Goto("b");
      Assert.Equal("fB2/test/1", b.Text);
      session.DispatchEvent(Region(b, 0));
      Assert.Equal("C8/c,test,b/2", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.Equal("fB2/test/1", session.Render().Text);
      Assert.Equal("C3/test,b/1", session.Goto("c").Text);
    }

    [Fact]
    public void ForgetUndos_KeepsThem()
    {
      var session = Debug(("test", "(mock-visits:\"b\")(mock-turns:2)T"), ("b", "B"), ("c", "(forget-undos:-1)C" + Counts), ("d", "D" + Counts));
      Assert.Equal("C5/b,test,b/1", Play(session, "b", "c"));
      Assert.Equal("D6/b,test,b,c/1", session.Goto("d").Text);
      Assert.True(session.Undo());
      Assert.Equal("C5/b,test,b/1", session.Render().Text);
    }

    [Fact]
    public void ForgetUndos_OnTheTurnThatMocks_KeepsThem()
    {
      var session = Debug(("test", "T"), ("b", "B"), ("c", "(mock-visits:\"b\")(forget-undos:-1)C" + Counts), ("d", "D" + Counts));
      Assert.Equal("C3/b,test,b/1", Play(session, "b", "c"));
      Assert.Equal("D4/b,test,b,c/1", session.Goto("d").Text);
      Assert.True(session.Undo());
      Assert.Equal("C3/b,test,b/1", session.Render().Text);
    }

    [Fact]
    public void ForgetVisits_LeavesThem()
    {
      var session = Debug(("test", "(mock-visits:\"c\")T"), ("b", "B"), ("c", "(forget-visits:-1)C" + Counts));
      Assert.Equal("C3/c/2", Play(session, "b", "c"));
    }

    // ----- Saves -----

    [Fact]
    public void Save_FromTheTurnThatMocks()
    {
      var session = Debug(("test", "T"), ("b", "(mock-visits:\"c\",\"c\")(mock-turns:4)(save-game:\"s\")B" + Counts),
        ("c", "C" + Counts), ("d", "(load-game:\"s\")"));
      Assert.Equal("B6/c,c,test/1", Play(session, "b"));
      Assert.Equal("C7/c,c,test,b/3", session.Goto("c").Text);
      Assert.Equal("B6/c,c,test/1", session.Goto("d").Text);
    }

    [Fact]
    public void Save_FromALaterTurn()
    {
      var session = Debug(("test", "T"), ("b", "(mock-visits:\"c\")(mock-turns:4)B"), ("c", "(save-game:\"s\")C" + Counts), ("d", "(load-game:\"s\")"));
      Assert.Equal("C7/c,test,b/2", Play(session, "b", "c"));
      Assert.Equal("C7/c,test,b/2", session.Goto("d").Text);
    }

    [Fact]
    public void Save_IsStampedVersion7()
    {
      var session = Debug(("test", "(mock-visits:\"b\")T"), ("b", "B"));
      session.Render();
      var blob = Blob(session);
      Assert.Contains("\"version\":7", blob);
      Assert.Contains("\"mockVisits\":[\"b\"]", blob);
    }

    [Fact]
    public void Save_WithoutMocks_KeepsItsOlderVersion()
    {
      var session = Debug(("test", "T"), ("b", "B"));
      Play(session, "b");
      Assert.Contains("\"version\":1", Blob(session));
    }

    [Fact]
    public void Save_FromAString_LoadsTheMocksOutsideDebugMode()
    {
      // A loaded turn renders again, so its own mock calls are errors outside
      // debug mode; an earlier turn's mocks hold.
      (string, string)[] story = { ("test", "(mock-visits:\"b\")(mock-turns:1e400)T"), ("b", "B"), ("c", "C" + Counts) };
      var session = Debug(story);
      Play(session, "b");
      string save = session.SaveGameToString();
      Assert.Contains("\"mockTurns\":\"Infinity\"", Blob(session));

      var other = Session(false, story);
      other.Render();
      Assert.True(other.LoadGameFromString(save));
      Assert.Equal("B", other.Render().Text);
      Assert.Equal("CInfinity/b,test,b/1", other.Goto("c").Text);
      Assert.True(other.Undo());
      Assert.True(other.Undo());
      Assert.Contains("cannot be used outside of debug mode.", Errors(other.Render())[0]);
    }

    [Fact]
    public void Save_KeepsTheErasedTurnsMocks()
    {
      (string, string)[] story = { ("test", "(mock-visits:\"b\")(mock-turns:2)T"), ("b", "B"), ("c", "(forget-undos:-1)C"), ("d", "D" + Counts) };
      var session = Debug(story);
      Play(session, "b", "c");
      var blob = Blob(session);
      Assert.Contains("\"version\":7", blob);
      Assert.Contains("\"mockTurns\":2", blob);

      var other = Debug(story);
      other.Render();
      Assert.True(other.LoadGameFromString(session.SaveGameToString()));
      other.Render();
      Assert.Equal("D6/b,test,b,c/1", other.Goto("d").Text);
    }

    [Theory]
    [InlineData("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockVisits\":\"b\"}]}")]
    [InlineData("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockVisits\":[]}]}")]
    [InlineData("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockVisits\":[2]}]}")]
    [InlineData("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockVisits\":[\"gone\"]}]}")]
    [InlineData("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockTurns\":-1}]}")]
    [InlineData("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockTurns\":1.5}]}")]
    [InlineData("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockTurns\":\"2\"}]}")]
    [InlineData("{\"version\":7,\"moments\":[\"test\"],\"forgotten\":{\"count\":1,\"visits\":[],\"mockTurns\":-1}}")]
    [InlineData("{\"version\":7,\"moments\":[\"test\"],\"forgotten\":{\"count\":1,\"visits\":[],\"mockVisits\":[\"gone\"]}}")]
    public void Load_MalformedMocks_Fails(string blob)
    {
      var session = Debug(("test", "T"), ("b", "B"));
      session.Render();
      Assert.False(session.LoadGameFromString(blob));
      Assert.NotNull(session.LastLoadError);
    }

    [Fact]
    public void Load_WellFormedMocks()
    {
      var session = Session(false, ("test", "T" + Counts), ("b", "B"));
      session.Render();
      Assert.True(session.LoadGameFromString("{\"version\":7,\"moments\":[{\"passage\":\"test\",\"mockVisits\":[\"b\"],\"mockTurns\":3}]}"));
      // The re-render runs the turn again without its mock calls.
      Assert.Equal("T1//1", session.Render().Text);

      Assert.True(session.LoadGameFromString("{\"version\":7,\"moments\":[{\"passage\":\"b\",\"mockVisits\":[\"b\"],\"mockTurns\":3},\"test\"]}"));
      Assert.Equal("T5/b,b/1", session.Render().Text);
    }

    [Fact]
    public void Save_RoundTripsStoredMockCommandsInDebugMode()
    {
      (string, string)[] story =
      {
        ("test", "(set:$mv to (mock-visits:\"b\"))(set:$mt to (mock-turns:3))T"),
        ("b", "$mv$mt" + Counts)
      };
      var session = Debug(story);
      session.Render();
      string save = session.SaveGameToString();
      Assert.NotNull(save);

      var loaded = Debug(story);
      Assert.True(loaded.LoadGameFromString(save));
      loaded.Render();
      Assert.Equal("5/b,test/2", loaded.Goto("b").Text);
    }

    [Fact]
    public void Save_WithStoredMockCommands_LoadsOutsideDebugModeAndErrorsWhenRun()
    {
      (string, string)[] story =
      {
        ("test", "(set:$mv to (mock-visits:\"b\"))(set:$mt to (mock-turns:3))T"),
        ("b", "B$mv$mt")
      };
      var session = Debug(story);
      session.Render();
      session.Goto("b");
      string save = session.SaveGameToString();
      Assert.NotNull(save);

      var loaded = Session(false, story);
      Assert.True(loaded.LoadGameFromString(save));
      var result = loaded.Render();
      Assert.Equal(2, Errors(result).Count);
      Assert.All(Errors(result), e => Assert.EndsWith("cannot be used outside of debug mode.", e));
    }

    [Fact]
    public void Save_RefusesWhenMockVisitPassageWasRemoved()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = "(mock-visits:\"b\")T" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;

      var session = new StorySession(story, 42) { DebugMode = true };
      session.Render();
      story.RemovePassage("b");

      Assert.Null(session.SaveGameToString());
      Assert.Contains("b", session.LastSaveError);
    }

    [Fact]
    public void Save_RefusesWhenErasedMockVisitPassageWasRemoved()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = "(mock-visits:\"gone\")T" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "(forget-undos:-1)B" });
      story.AddPassage(new HarlowePassage { Name = "gone", RawBody = "G" });
      story.StartNode = story.GetPassage("test").Pid;

      var session = new StorySession(story, 42) { DebugMode = true };
      session.Render();
      session.Goto("b");
      story.RemovePassage("gone");

      Assert.Null(session.SaveGameToString());
      Assert.Contains("gone", session.LastSaveError);
    }
  }
}
