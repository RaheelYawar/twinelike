using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(forget-undos:)</c> and <c>(forget-visits:)</c>, reference's commands in
  /// <c>ts/macrolib/commands.ts</c> over <c>State.forgetUndos</c> and
  /// <c>State.forgetVisits</c>, and <c>(link-undo:)</c>'s second string, which
  /// they bring out. Every expected output was measured on real Harlowe 3.3.9
  /// unless a comment says otherwise; the bench's macros and nav suites hold the
  /// same cases.
  /// </summary>
  public class ForgetMacroTests
  {
    private const string Counts = "(print:turns)/(print:(history:))/(print:visits)";

    private static StorySession Session(params (string name, string body)[] passages)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      foreach (var (name, body) in passages)
        story.AddPassage(new HarlowePassage { Name = name, RawBody = body });
      story.StartNode = story.GetPassage(passages[0].name).Pid;
      return new StorySession(story, 42);
    }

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

    // ----- The macros themselves -----

    [Theory]
    [InlineData("(forget-undos:-1)x", "x")]
    [InlineData("(forget-visits:-1)x", "x")]
    [InlineData("(forget-undos:-0)x", "x")]
    [InlineData("(forget-undos:1e400)x", "x")]
    [InlineData("(Forget_Undos:1)x", "x")]
    [InlineData("(forget-undos:1)[hook]", "hook")]
    [InlineData("(forget-visits:1)[hook]", "hook")]
    [InlineData("(set:$f to (forget-undos:1))$f x", " x")]
    [InlineData("(set:$f to (forget-visits:1))$f x", " x")]
    [InlineData("(print:(forget-undos:1))", "[A (forget-undos:) command]")]
    [InlineData("(print:(forget-visits:1))", "[A (forget-visits:) command]")]
    public void FirstTurn_RunsQuietly(string source, string expected)
    {
      var result = Session(("test", source)).Render();
      Assert.Empty(Errors(result));
      Assert.Equal(expected, result.Text);
    }

    [Theory]
    [InlineData("(forget-undos:\"a\")", "The (forget-undos:) macro's 1st value is the string \"a\", but should be a whole number.")]
    [InlineData("(forget-undos:1.5)", "The (forget-undos:) macro's 1st value is the number 1.5, but should be a whole number.")]
    [InlineData("(forget-undos:-1.5)", "The (forget-undos:) macro's 1st value is the number -1.5, but should be a whole number.")]
    [InlineData("(forget-undos:2.7)", "The (forget-undos:) macro's 1st value is the number 2.7, but should be a whole number.")]
    [InlineData("(forget-visits:\"a\")", "The (forget-visits:) macro's 1st value is the string \"a\", but should be a whole number.")]
    [InlineData("(forget-visits:1.5)", "The (forget-visits:) macro's 1st value is the number 1.5, but should be a whole number.")]
    [InlineData("(forget-visits:-2.7)", "The (forget-visits:) macro's 1st value is the number -2.7, but should be a whole number.")]
    public void WrongType_Errors(string source, string message)
    {
      Assert.Equal(new[] { message }, Errors(Session(("test", source)).Render()));
    }

    [Theory]
    [InlineData("(forget-undos:)")]
    [InlineData("(forget-undos:1,2)")]
    [InlineData("(forget-visits:)")]
    public void WrongCount_Errors(string source)
    {
      Assert.Single(Errors(Session(("test", source)).Render()));
    }

    [Theory]
    [InlineData("(if:true)(forget-undos:1)x", "A (forget-undos:) command can't have changers like (if:) attached.")]
    [InlineData("(if:true)(forget-visits:1)x", "A (forget-visits:) command can't have changers like (if:) attached.")]
    [InlineData("(text-style:\"bold\")(forget-visits:1)x", "A (forget-visits:) command can't have changers like (text-style:) attached.")]
    public void AttachedChanger_Errors(string source, string message)
    {
      var result = Session(("test", source)).Render();
      var errors = Errors(result);
      Assert.Single(errors);
      Assert.StartsWith(message, errors[0]);
      Assert.Equal("x", result.Text);
    }

    [Fact]
    public void AttachedChanger_DoesNotForget()
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", "(if:true)(forget-undos:-1)C"));
      Play(session, "b", "c");
      Assert.True(session.CanUndo);
    }

    // ----- (forget-undos:) -----

    [Fact]
    public void ForgetUndos_All_KeepsTurnsHistoryAndVisits()
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", "(forget-undos:-1)C" + Counts));
      Assert.Equal("C3/test,b/1", Play(session, "b", "c"));
      Assert.False(session.CanUndo);
      Assert.False(session.Undo());
      Assert.Equal("T", session.Goto("test").Text);
    }

    [Theory]
    [InlineData("(forget-undos:-2)")]
    [InlineData("(forget-undos:1)")]
    public void ForgetUndos_Some_LeavesTheRest(string forget)
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", forget + "C" + Counts));
      Assert.Equal("C3/test,b/1", Play(session, "b", "c"));
      Assert.True(session.Undo());
      Assert.Equal("B", session.Render().Text);
      Assert.False(session.Undo());
    }

    [Theory]
    [InlineData("(forget-undos:5)", false)]
    [InlineData("(forget-undos:0)", true)]
    [InlineData("(forget-undos:-5)", true)]
    public void ForgetUndos_TooManyIsAll_AndNoneIsNone(string forget, bool canUndo)
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", forget + "C"));
      Play(session, "b", "c");
      Assert.Equal(canUndo, session.CanUndo);
    }

    [Fact]
    public void ForgetUndos_OnTheSecondTurn_ThenALaterUndoStopsThere()
    {
      var session = Session(("test", "T"), ("b", "(forget-undos:-1)B" + Counts), ("c", "C" + Counts));
      Assert.Equal("B2/test/1", Play(session, "b"));
      Assert.Equal("C3/test,b/1", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.Equal("B2/test/1", session.Render().Text);
      Assert.False(session.Undo());
      Assert.Equal("T", session.Goto("test").Text);
    }

    [Fact]
    public void ForgetUndos_KeepsTheVariables()
    {
      var session = Session(("test", "T(set:$a to 1)"), ("b", "B(set:$b to 2)"), ("c", "(forget-undos:-1)$a$b"), ("d", "$a$b"));
      Assert.Equal("12", Play(session, "b", "c"));
      Assert.Equal("12", session.Goto("d").Text);
      Assert.True(session.Undo());
      Assert.Equal("12", session.Render().Text);
    }

    [Fact]
    public void ForgetUndos_KeepsADeletion()
    {
      // (move:) deletes $a in 3.3.9, and a 3.x story reads an unset variable as 0.
      var session = Session(("test", "T(set:$a to 1)"), ("b", "(move:$a into $b)"), ("c", "(forget-undos:-1)C"), ("d", "$a/$b"));
      Assert.Equal("0/1", Play(session, "b", "c", "d"));
      Assert.True(session.Undo());
      session.Render();
      Assert.Equal("0/1", session.Goto("d").Text);
    }

    [Fact]
    public void ForgetUndos_KeepsTypeRestrictions()
    {
      var session = Session(("test", "T(set:num-type $n to 1)"), ("b", "B"), ("c", "(forget-undos:-1)C"), ("d", "(set:$n to \"x\")$n"));
      Play(session, "b", "c");
      var d = session.Goto("d");
      Assert.Single(Errors(d));
      Assert.Equal("1", d.Text);
      // Undoing rebuilds the restrictions from the erased turns.
      Assert.True(session.Undo());
      session.Render();
      Assert.Single(Errors(session.Goto("d")));
    }

    [Fact]
    public void ForgetUndos_TheTurnsLeftStartWhereTheyDid()
    {
      var session = Session(("test", "T(set:$n to 1)"), ("b", "(set:$n to it+1)"), ("c", "(forget-undos:-2)(set:$n to it+1)$n"), ("d", "$n"));
      Assert.Equal("3", Play(session, "b", "c"));
      Assert.Equal("3", session.Goto("d").Text);
      Assert.True(session.Undo());
      Assert.Equal("3", session.Render().Text);
      Assert.True(session.Undo());
      Assert.Equal("", session.Render().Text);
      Assert.True(session.TryGetVariable("n", out var n));
      Assert.Equal(2, n.AsNumber);
      Assert.False(session.Undo());
    }

    [Fact]
    public void ForgetUndos_TheRandomStreamCarriesOn()
    {
      var session = Session(("test", "T(seed:\"q\")(random:1,1000)"), ("b", "(random:1,1000)"), ("c", "(forget-undos:-1)(random:1,1000)"), ("d", "(random:1,1000)"));
      Assert.Equal("T754", session.Render().Text);
      Assert.Equal("157", session.Goto("b").Text);
      Assert.Equal("272", session.Goto("c").Text);
      Assert.Equal("831", session.Goto("d").Text);
      Assert.True(session.Undo());
      Assert.Equal("272", session.Render().Text);
    }

    [Fact]
    public void ForgetUndos_WithARedoAhead_DoesNothing()
    {
      var session = Session(("test", "T"), ("b", "(link:\"f\")[(forget-undos:-1)]"), ("c", "C"));
      Play(session, "b", "c");
      Assert.True(session.Undo());
      var b = session.Render();
      session.DispatchEvent(Region(b, 0));
      Assert.True(session.Undo());
      Assert.Equal("T", session.Render().Text);
    }

    [Fact]
    public void ForgetUndos_FromAClick()
    {
      var session = Session(("test", "T"), ("b", "(link:\"f\")[(forget-undos:-1)]"));
      session.Render();
      var b = session.Goto("b");
      Assert.Equal("", session.DispatchEvent(Region(b, 0)).Text);
      Assert.False(session.CanUndo);
    }

    [Fact]
    public void ForgetUndos_ThenUndo_ShowsTheString()
    {
      var session = Session(("test", "T"), ("b", "(forget-undos:-1)(undo:\"x\")"));
      Assert.Equal("x", Play(session, "b"));
    }

    [Fact]
    public void ForgetUndos_ThenOnwards_CountsEveryTurn()
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", "(forget-undos:-1)C"), ("d", "(print:turns)/(print:(history:))"));
      Assert.Equal("4/test,b,c", Play(session, "b", "c", "d"));
      Assert.True(session.Undo());
      Assert.Equal("C", session.Render().Text);
      Assert.Equal("4/test,b,c", session.Goto("d").Text);
    }

    [Fact]
    public void ForgetUndos_ErasedTurnsLeaveTheTimeline()
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", "(forget-undos:-2)C"));
      Play(session, "b", "c");
      var timeline = session.GetTimeline();
      Assert.Equal(2, timeline.Count);
      Assert.Equal("b", timeline[0].PassageName);
      Assert.Equal("c", timeline[1].PassageName);
    }

    // ----- (link-undo:)'s second string -----

    [Theory]
    [InlineData("(link-undo:\"a\",\"''b''\")", "b")]
    [InlineData("(set:$x to 3)(link-undo:\"a\",\"$x\")", "3")]
    [InlineData("(link-undo:\"a\",\"&amp;\")", "&")]
    public void LinkUndo_TheStringIsMarkup(string source, string expected)
    {
      Assert.Equal(expected, Session(("test", source)).Render().Text);
    }

    [Fact]
    public void LinkUndo_TheStringCanHoldHtml()
    {
      var result = Session(("test", "(link-undo:\"a\",\"<b>x</b>\")")).Render();
      Assert.Contains(result.Entries, e => e.Kind == BufferedRenderOutput.Kind.Html && e.Content == "<b>");
      Assert.Contains(result.Entries, e => e.Kind == BufferedRenderOutput.Kind.Text && e.Content == "x");
    }

    [Fact]
    public void LinkUndo_TheStringCanMakeALink()
    {
      var result = Session(("test", "(link-undo:\"a\",\"[[q]]\")"), ("q", "Q")).Render();
      Assert.Contains(result.Entries, e => e.Kind == BufferedRenderOutput.Kind.Link && e.Target == "q");
    }

    [Fact]
    public void LinkUndo_BeforeForgetUndos_BecomesTheString()
    {
      var session = Session(("test", "T"), ("b", "(link-undo:\"back\",\"none\")(forget-undos:-1)"));
      Assert.Equal("none", Play(session, "b"));
      Assert.Null(Region(session.Render(), 0));
    }

    [Fact]
    public void LinkUndo_OnceItsTheString_IsNoLongerALink()
    {
      var session = Session(("test", "T"), ("b", "(link-undo:\"back\",\"none\")(forget-undos:-1)(replace:?link)[R]"));
      Assert.Equal("none", Play(session, "b"));

      // The passage link is still one: R replaces its text, which Text leaves out.
      var other = Session(("test", "T"), ("b", "(link-undo:\"back\",\"none\")[[test]](forget-undos:-1)(replace:?link)[R]"));
      other.Render();
      var b = other.Goto("b");
      Assert.Equal("none", b.Text);
      Assert.Contains(b.Entries, e => e.Kind == BufferedRenderOutput.Kind.Link && e.Content == "R");
    }

    [Fact]
    public void LinkUndo_WithoutAString_Disappears()
    {
      var session = Session(("test", "T"), ("b", "a(link-undo:\"back\")(forget-undos:-1)b"));
      Assert.Equal("ab", Play(session, "b"));
    }

    [Fact]
    public void LinkUndo_WhenAClickForgets_BecomesTheString()
    {
      var session = Session(("test", "T"), ("b", "(link-undo:\"back\",\"none\")(link:\"f\")[(forget-undos:-1)]"));
      session.Render();
      var b = session.Goto("b");
      Assert.Equal("backf", b.Text);
      var after = session.DispatchEvent(Region(b, 1));
      Assert.Equal("none", after.Text);
      Assert.Null(Region(after, 0));
    }

    [Fact]
    public void LinkUndo_WhenSomeTurnsAreLeft_StaysALink()
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", "(link-undo:\"back\",\"none\")(forget-undos:1)"));
      Assert.Equal("back", Play(session, "b", "c"));
    }

    // ----- (forget-visits:) -----

    [Theory]
    [InlineData("(forget-visits:-1)", "C3//1")]
    [InlineData("(forget-visits:1)", "C3/b/1")]
    [InlineData("(forget-visits:-2)", "C3/b/1")]
    [InlineData("(forget-visits:0)", "C3/test,b/1")]
    [InlineData("(forget-visits:10)", "C3//1")]
    [InlineData("(forget-visits:-10)", "C3/test,b/1")]
    public void ForgetVisits_ForgetsTheTurnsBefore(string forget, string expected)
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", forget + "C" + Counts));
      Assert.Equal(expected, Play(session, "b", "c"));
    }

    [Fact]
    public void ForgetVisits_CanBeUndone()
    {
      var session = Session(("test", "T" + Counts), ("b", "B"), ("c", "(forget-visits:-1)C" + Counts));
      Assert.Equal("C3//1", Play(session, "b", "c"));
      Assert.Equal("T4/c/1", session.Goto("test").Text);
      Assert.True(session.Undo());
      Assert.Equal("C3//1", session.Render().Text);
      Assert.True(session.Undo());
      session.Render();
      Assert.True(session.Undo());
      Assert.Equal("T1//1", session.Render().Text);
    }

    [Fact]
    public void ForgetVisits_FromAClick_IsUndoneWithTheTurn()
    {
      // Undoing to the turn re-renders it, so the link is unclicked again.
      var session = Session(("test", "T"), ("b", "(link:\"f\")[(forget-visits:-1)]B"), ("c", "C" + Counts));
      session.Render();
      var b = session.Goto("b");
      session.DispatchEvent(Region(b, 0));
      Assert.Equal("C3/b/1", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.Equal("fB", session.Render().Text);
      Assert.Equal("C3/test,b/1", session.Goto("c").Text);
    }

    [Fact]
    public void ForgetVisits_ThenOnwards_TheLaterVisitsCount()
    {
      var session = Session(("test", "T"), ("b", "(forget-visits:-1)B" + Counts), ("c", "C" + Counts));
      Assert.Equal("B2//1", Play(session, "b"));
      Assert.Equal("C3/b/1", session.Goto("c").Text);
      session.Goto("test");
      Assert.Equal("B5//1", session.Goto("b").Text);
    }

    [Fact]
    public void ForgetVisits_NeverBringsVisitsBack()
    {
      var session = Session(("test", "T"), ("b", "(forget-visits:1)B"), ("c", "(forget-visits:-3)C" + Counts));
      Assert.Equal("C3/b/1", Play(session, "b", "c"));

      var again = Session(("test", "T"), ("b", "(forget-visits:-1)(print:(history:))(forget-visits:0)(print:(history:))"));
      Assert.Equal("", Play(again, "b"));

      var same = Session(("test", "T"), ("b", "B"), ("c", "(forget-visits:2)(forget-visits:1)C" + Counts));
      Assert.Equal("C3//1", Play(same, "b", "c"));
    }

    [Fact]
    public void ForgetVisits_CantForgetThePresentTurn()
    {
      // Follows 4.0 (COMPATIBILITY.md, Non-switches): 3.3.9 lets (forget-visits:2)
      // on the second turn forget that turn's visit too once it's over, printing
      // C3//1 here, because it compares the count with the turn it's on only
      // after a (forget-undos:).
      var session = Session(("test", "T"), ("b", "(forget-visits:2)B"), ("c", "(forget-visits:1)C" + Counts));
      Assert.Equal("C3/b/1", Play(session, "b", "c"));
    }

    [Fact]
    public void ForgetVisits_WithARedoAhead_CountsToTheTurnItsOn()
    {
      var session = Session(
        ("test", "T" + Counts),
        ("b", "(link:\"f\")[(forget-visits:-1)]B" + Counts),
        ("c", "C" + Counts));
      Assert.Equal("T1//1", session.Render().Text);
      Assert.Equal("fB2/test/1", session.Goto("b").Text);
      Assert.Equal("C3/test,b/1", session.Goto("c").Text);
      Assert.True(session.Undo());
      var b = session.Render();
      Assert.Equal("B2/test/1", session.DispatchEvent(Region(b, 0)).Text);
      Assert.Equal("T3/b/1", session.Goto("test").Text);
    }

    [Fact]
    public void ForgetVisits_ThenForgetUndos_CountsFromTheStart()
    {
      var session = Session(("test", "T"), ("b", "B"),
        ("c", "(forget-visits:-1)(forget-undos:-1)C" + Counts), ("d", "D" + Counts));
      Assert.Equal("C3//1", Play(session, "b", "c"));
      Assert.Equal("D4/c/1", session.Goto("d").Text);
    }

    [Fact]
    public void ForgetUndos_ThenForgetVisits_CountsBackOverTheTurnsLeft()
    {
      // -1 counts back from the end of the timeline, and the erased turns aren't on it.
      var session = Session(("test", "T"), ("b", "B"),
        ("c", "(forget-undos:-1)(forget-visits:-1)C" + Counts), ("d", "D" + Counts));
      Assert.Equal("C3/test,b/1", Play(session, "b", "c"));
      Assert.Equal("D4/test,b,c/1", session.Goto("d").Text);
    }

    [Fact]
    public void ForgetVisits_BeforeForgetUndos_IsKept()
    {
      var session = Session(("test", "T"), ("b", "(forget-visits:-1)B"),
        ("c", "(forget-undos:-1)C" + Counts), ("d", "D" + Counts));
      Assert.Equal("C3/b/1", Play(session, "b", "c"));
      Assert.Equal("D4/b,c/1", session.Goto("d").Text);
    }

    [Fact]
    public void ForgetBoth_ThenUndo_KeepsTheTurnsLeftApart()
    {
      // Follows 4.0 (COMPATIBILITY.md, Non-switches): 3.3.9 rebuilds the erased
      // turns' visits as one entry after an undo, so the count reaches one turn
      // further, and the undone page there prints D4//1.
      var session = Session(("test", "T"), ("b", "B"), ("c", "C"),
        ("d", "(forget-undos:-2)(forget-visits:-1)D" + Counts), ("e", "E" + Counts));
      Assert.Equal("D4/b,c/1", Play(session, "b", "c", "d"));
      Assert.Equal("E5/b,c,d/1", session.Goto("e").Text);
      Assert.True(session.Undo());
      Assert.Equal("D4/c/1", session.Render().Text);
    }

    // ----- Saves -----

    [Fact]
    public void Save_KeepsForgottenTurns()
    {
      var session = Session(("test", "T(set:$a to 1)"), ("b", "B(set:$b to (a:2))"),
        ("c", "(forget-undos:-1)(save-game:\"s\")C" + Counts + "$a$b"), ("d", "(load-game:\"s\")"));
      Assert.Equal("C3/test,b/112", Play(session, "b", "c"));
      Assert.Equal("C3/test,b/112", session.Goto("d").Text);
      Assert.False(session.CanUndo);
    }

    [Fact]
    public void Save_FromAString_RoundTripsForgottenTurns()
    {
      var session = Session(("test", "T(seed:\"q\")(set:$a to 1)"), ("b", "(random:1,1000)"), ("c", "(forget-undos:-1)C" + Counts + "$a"), ("d", "(random:1,1000)"));
      Assert.Equal("C3/test,b/11", Play(session, "b", "c"));
      string save = session.SaveGameToString();
      Assert.Contains("\"version\":6", save.Replace(" ", ""));
      Assert.Contains("\"forgotten\"", save);

      var other = Session(("test", "T(seed:\"q\")(set:$a to 1)"), ("b", "(random:1,1000)"), ("c", "(forget-undos:-1)C" + Counts + "$a"), ("d", "(random:1,1000)"));
      other.Render();
      Assert.True(other.LoadGameFromString(save));
      Assert.Equal("C3/test,b/11", other.Render().Text);
      Assert.False(other.CanUndo);
      // The random stream carries on from the erased turns.
      Assert.Equal("157", other.Goto("d").Text);
      Assert.Equal("157", session.Goto("d").Text);
    }

    [Fact]
    public void Save_FromAString_KeepsTheErasedTurnsTypeRestrictions()
    {
      (string, string)[] story = { ("test", "T(set:num-type $n to 1)"), ("b", "B"), ("c", "(forget-undos:-1)C"), ("d", "(set:$n to \"x\")$n") };
      var session = Session(story);
      Play(session, "b", "c");
      var other = Session(story);
      other.Render();
      Assert.True(other.LoadGameFromString(session.SaveGameToString()));
      other.Render();
      Assert.Single(Errors(other.Goto("d")));
    }

    [Fact]
    public void Save_KeepsForgottenVisits()
    {
      var session = Session(("test", "T"), ("b", "B"), ("c", "(forget-visits:-1)(save-game:\"s\")C" + Counts), ("d", "(load-game:\"s\")"));
      Assert.Equal("C3//1", Play(session, "b", "c"));
      Assert.Equal("C3//1", session.Goto("d").Text);
      Assert.Contains("\"forgetVisits\":2", Blob(session));
    }

    [Fact]
    public void Save_WithoutForgetting_KeepsItsOlderVersion()
    {
      var session = Session(("test", "T"), ("b", "B"));
      Play(session, "b");
      Assert.Contains("\"version\":1", Blob(session));
      Assert.DoesNotContain("forgotten", Blob(session));
    }

    [Fact]
    public void Save_VisitsForgottenForGood_AreNotKept()
    {
      // A turn erased by (forget-undos:) whose visits an erased turn's
      // (forget-visits:) forgot leaves only its count behind.
      var session = Session(("test", "T"), ("b", "(forget-visits:-1)B"), ("c", "(forget-undos:-1)C"), ("d", "D" + Counts));
      Play(session, "b", "c");
      Assert.Contains("\"forgotten\":{\"count\":2,\"visits\":[[\"b\"]],\"forgetVisits\":1", Blob(session));
      Assert.Equal("D4/b,c/1", session.Goto("d").Text);
    }

    [Fact]
    public void ForgetBoth_EveryTurn_KeepsCounting()
    {
      // (forget-visits:-2) counts from the start of the turns left, so a story that
      // forgets on every turn still remembers all but the first turn's visit.
      var session = Session(("test", "(forget-visits:-2)(forget-undos:-2)T(print:turns)/(print:(history:)'s length)/(print:visits)"));
      var expected = new[] { "T1/0/1", "T2/1/2", "T3/1/2", "T4/2/3", "T5/3/4", "T6/4/5", "T7/5/6", "T8/6/7" };
      Assert.Equal(expected[0], session.Render().Text);
      for (int i = 1; i < expected.Length; i++) Assert.Equal(expected[i], session.Goto("test").Text);
    }

    [Theory]
    [InlineData("{\"version\":6,\"moments\":[\"test\"],\"forgotten\":5}")]
    [InlineData("{\"version\":6,\"moments\":[\"test\"],\"forgotten\":{\"visits\":[]}}")]
    [InlineData("{\"version\":6,\"moments\":[\"test\"],\"forgotten\":{\"count\":-1,\"visits\":[]}}")]
    [InlineData("{\"version\":6,\"moments\":[\"test\"],\"forgotten\":{\"count\":1,\"visits\":[[\"test\"],[\"test\"]]}}")]
    [InlineData("{\"version\":6,\"moments\":[\"test\"],\"forgotten\":{\"count\":1,\"visits\":[[\"gone\"]]}}")]
    [InlineData("{\"version\":6,\"moments\":[\"test\"],\"forgotten\":{\"count\":1,\"visits\":[[]]}}")]
    [InlineData("{\"version\":6,\"moments\":[\"test\"],\"forgotten\":{\"count\":1,\"visits\":[],\"forgetVisits\":1.5}}")]
    [InlineData("{\"version\":6,\"moments\":[{\"passage\":\"test\",\"forgetVisits\":\"2\"}]}")]
    [InlineData("{\"version\":6,\"moments\":[{\"passage\":\"test\",\"forgetVisits\":-1}]}")]
    public void Load_MalformedForgetting_Fails(string blob)
    {
      var session = Session(("test", "T"));
      session.Render();
      Assert.False(session.LoadGameFromString(blob));
      Assert.NotNull(session.LastLoadError);
    }

    [Fact]
    public void ForgetUndos_DoesNotRerunStartupPassagesOnUndoOrLoad()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "init", Tags = new List<string> { "startup" }, RawBody = "(set:$n to $n + 1)S" });
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "A$n" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "(forget-undos:-1)B$n" });
      story.AddPassage(new HarlowePassage { Name = "c", RawBody = "C$n" });
      story.StartNode = story.GetPassage("a").Pid;

      var session = new StorySession(story, 42);
      Assert.Equal("SA1", session.Render().Text);
      Assert.Equal("B1", session.Goto("b").Text);
      string save = session.SaveGameToString();
      Assert.Equal("C1", session.Goto("c").Text);
      Assert.True(session.Undo());
      Assert.Equal("B1", session.Render().Text);

      var loaded = new StorySession(story, 42);
      Assert.True(loaded.LoadGameFromString(save));
      Assert.Equal("B1", loaded.Render().Text);
    }

    [Fact]
    public void Save_RefusesWhenForgottenVisitPassageWasRemoved()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "A" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "(forget-undos:-1)B" });
      story.StartNode = story.GetPassage("a").Pid;

      var session = new StorySession(story, 42);
      session.Render();
      session.Goto("b");
      story.RemovePassage("a");

      Assert.Null(session.SaveGameToString());
      Assert.Contains("a", session.LastSaveError);
    }

    [Fact]
    public void LinkUndo_WithVerbatimOnFirstTurn_ShowsAlternativeLiterally()
    {
      var result = Session(("test", "(verbatim:)(link-undo:\"back\",\"''none''\")")).Render();
      Assert.Empty(Errors(result));
      Assert.Equal("''none''", result.Text);
    }

    [Fact]
    public void LinkUndo_AlternativeFromClick_SeesCapturedTempVariables()
    {
      var session = Session(
        ("test", "T"),
        ("b", "(set:_msg to \"gone\")(link-undo:\"back\",\"_msg\")(link:\"f\")[(forget-undos:-1)]"));
      session.Render();
      var b = session.Goto("b");
      var after = session.DispatchEvent(Region(b, 1));
      Assert.Empty(Errors(after));
      Assert.Equal("gone", after.Text);
    }

    [Fact]
    public void LinkUndo_AlternativeThatNavigates_StopsLaterLinkUndoAlternatives()
    {
      var session = Session(
        ("test", "T"),
        ("b", "(link-undo:\"u1\",\"(go-to:'c')\")(link-undo:\"u2\",\"(set:$leaked to 1)\")(forget-undos:-1)"),
        ("c", "C$leaked"));
      session.Render();
      var result = session.Goto("b");
      Assert.Equal("c", result.PassageName);
      Assert.Equal("C0", result.Text);
      Assert.False(session.TryGetVariable("leaked", out _));
    }
  }
}
