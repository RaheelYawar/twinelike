using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(event:)</c>, <c>(more:)</c>, <c>when</c> lambdas and <c>exits</c>. The
  /// expected pages are real 3.3.9's unless a test says otherwise, with each
  /// error shown as <c>!</c>. The bench's <c>events</c> suite has many more.
  /// </summary>
  public class EventMacroTests
  {
    private static StorySession Session(string body, HostMacros macros = null)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42) { HostMacros = macros, OutputFeatures = OutputFeatures.Dialogs };
    }

    private static string Shown(RenderResult result)
    {
      if (result == null) return null;
      var text = new System.Text.StringBuilder();
      foreach (var entry in result.Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text || entry.Kind == BufferedRenderOutput.Kind.Link) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    private static HarloweValue Variable(StorySession session, string name) => session.TryGetVariable(name, out var value) ? value : null;

    private static string FirstError(RenderResult result)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    private static string FirstRegion(RenderResult result)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) return entry.Region.Id;
      return null;
    }

    [Theory]
    [InlineData("(event: when true)[x]y", "y", "xy", null)]
    [InlineData("(event: when false)[x]y", "y", null, null)]
    [InlineData("(event: when time > 20)[x]y", "y", null, "xy")]
    [InlineData("(event: when $b is 1)[x](event: when true)[(set: $b to 1)]", "", "", "x")]
    [InlineData("(event: when true)[(set: $b to 1)](event: when $b is 1)[x]", "", "x", null)]
    [InlineData("(event: when true)[a(event: when true)[b]]", "", "a", "ab")]
    [InlineData("(set: _t to 1)(event: when _t is 2)[x](set: _t to 2)", "", "x", null)]
    [InlineData("(if: false)+(event: when true)[x]y", "y", "xy", null)]
    [InlineData("(event: when false)+(event: when true)[x]", "", "x", null)]
    [InlineData("(event: when true)+(event: when false)[x]", "", null, null)]
    [InlineData("(event: when false)+(after: 20ms)[x]", "", null, "x")]
    [InlineData("(more:)[x]", "", "x", null)]
    [InlineData("(more:)[x][[b]]", "b", null, null)]
    [InlineData("(more:)[x[[b]]](more:)[y]", "", "xb", null)]
    [InlineData("(more:)[(more:)[x]y]", "", "y", "xy")]
    public void AnEventHook_RendersOnceWhenItsConditionIsTrue(string source, string page, string afterOne, string afterTwo)
    {
      var session = Session(source);
      Assert.Equal(page, Shown(session.Render()));
      Assert.Equal(afterOne, Shown(session.Tick(16)));
      Assert.Equal(afterTwo, Shown(session.Tick(16)));
      Assert.Null(session.Tick(16));
    }

    [Theory]
    [InlineData("(event: when 1)[x]y", "This lambda's 'where' clause must evaluate to true or false, not the number 1.")]
    [InlineData("(event: when it is 1)[x]y", "I can't use 'it', or an implied 'it', in a \"when ... \" lambda")]
    [InlineData("(event: when pos is 1)[x]y", "'pos' can only be used in lambdas that aren't 'when' lambdas.")]
    public void AWrongCondition_IsAnErrorBeforeTheHook_AndEndsTheEvent(string source, string message)
    {
      var session = Session(source);
      Assert.Equal("y", Shown(session.Render()));
      var page = session.Tick(16);
      Assert.Equal("!y", Shown(page));
      Assert.Equal(message, FirstError(page));
      Assert.False(session.HasLiveHooks);
    }

    [Theory]
    [InlineData("(event: where true)[x]", "The (event:) macro's 1st value (a lambda) should have a 'when' clause, not a 'where' clause.")]
    [InlineData("(event: _a making _b via 1)[x]", "The (event:) macro's 1st value (a lambda) should have a 'when' clause, not a 'making' clause and a 'via' clause.")]
    [InlineData("(event: 1)[x]", "The (event:) macro's 1st value is the number 1, but should be a \"when ...\" lambda.")]
    [InlineData("(find: when true, 1)", "The (find:) macro's 1st value (a lambda) should have a 'where' clause, not a 'when' clause.")]
    public void TheWrongLambda_IsAnErrorAtOnce(string source, string message)
      => Assert.Equal(message, FirstError(Session(source).Render()));

    [Theory]
    [InlineData("_a when true", "A 'when' lambda shouldn't begin with a temp variable (just use 'when' followed by the condition).")]
    [InlineData("each _a when true", "A 'when' lambda cannot have any other clauses, such as 'when'.")]
    [InlineData("when true where true", "A 'when' lambda cannot have any other clauses, such as 'where'.")]
    [InlineData("when true when true", "A 'when' lambda cannot have any other clauses, such as 'when'.")]
    [InlineData("where true when true", "A 'when' lambda cannot have any other clauses, such as 'when'.")]
    public void AWhenLambda_HasOnlyItsCondition(string lambda, string message)
      => Assert.Contains(message, FirstError(Session("(event: " + lambda + ")[x]").Render()));

    [Theory]
    [InlineData("(source: when true and   false)", "when true and   false")]
    [InlineData("when $a is 1", "[A lambda]")]
    [InlineData("(more:) is (more:)", "true")]
    [InlineData("(event: when true) is (event: when true)", "false")]
    [InlineData("(event: when true) is (more:)", "false")]
    public void AWhenLambda_IsAValue(string expression, string shown)
      => Assert.Equal(shown, Shown(Session("(print: " + expression + ")").Render()));

    [Theory]
    [InlineData("[[b]] [[b]]", 2)]
    [InlineData("[[zzz]](link-goto: \"x\", \"zzz\")", 0)]
    [InlineData("(link: \"x\")[y](link-repeat: \"x\")[y](link-reveal: \"x\")[y](link-rerun: \"x\")[y](link-goto: \"x\", \"b\")", 5)]
    [InlineData("(cycling-link: bind $c, \"a\", \"b\")(seq-link: bind $d, \"a\", \"b\")", 2)]
    [InlineData("xx(click: \"x\")[y]", 2)]
    [InlineData("|a>[x]|a>[x](mouseover: ?a)[y](mouseout: ?a)[z]", 4)]
    [InlineData("[[b]](click: ?link)[z]", 1)]
    [InlineData("[[b]](click: \"b\")[z]", 2)]
    [InlineData("|a>[[[b]]](click: ?a)[z]", 2)]
    [InlineData("|a>[](click: ?a)[y]", 0)]
    [InlineData("|a>[x](click: ?a)[y](replace: ?a)[]", 0)]
    [InlineData("(hidden:)[[[b]]](event: when false)[[[b]]](checkbox: bind $x, \"c\")", 0)]
    public void Exits_CountsTheWaysOn(string source, int exits)
    {
      Assert.Equal(exits + "", Shown(Session(source + "|n>[(print: exits)]").Render()).Substring(Shown(Session(source).Render()).Length));
      var session = Session(source + "|n>[](event: when exits is " + exits + " and exit is " + exits + ")[yes]");
      session.Render();
      Assert.EndsWith("yes", Shown(session.Tick(16)));
    }

    [Fact]
    public void Exits_CountsWhatsBeforeIt()
      => Assert.Equal("0b1", Shown(Session("(print: exits)[[b]](print: exits)").Render()));

    [Fact]
    public void ALinkBeingFollowed_IsNoExit()
    {
      var session = Session("(link: \"k\")[(print: exits)]");
      Assert.Equal("0", Shown(session.DispatchEvent(FirstRegion(session.Render()))));
      session = Session("(link-repeat: \"k\")[(print: exits)]");
      Assert.Equal("k1", Shown(session.DispatchEvent(FirstRegion(session.Render()))));
    }

    [Fact]
    public void AConditionLeavesIt()
    {
      var session = Session("(set: $a to 7)(event: when false)[x](link-repeat: \"k\")[(print: it)]");
      var page = session.Render();
      session.Tick(16);
      Assert.Equal("k!", Shown(session.DispatchEvent(FirstRegion(page))));
      session = Session("(set: $a to 7)(event: when $a + 1 is 3)[x](link-repeat: \"k\")[(print: it)]");
      page = session.Render();
      session.Tick(16);
      Assert.Equal("k8", Shown(session.DispatchEvent(FirstRegion(page))));
    }

    /// <summary>A command in a condition is a value there, so it doesn't run.</summary>
    [Theory]
    [InlineData("(goto: \"b\")")]
    [InlineData("(display: \"b\")")]
    public void ACommandInACondition_IsAnError(string command)
    {
      var session = Session("(event: when " + command + ")[x]y");
      session.Render();
      Assert.Equal("!y", Shown(session.Tick(16)));
    }

    [Fact]
    public void AConditionThatChangesAVariable_ChangesItOnceAFrame()
    {
      var session = Session("(set: $m to (macro: [(set: $n to it + 1)(output-data: $n is 3)]))(event: when ($m:))[$n]");
      session.Render();
      Assert.Null(session.Tick(16));
      Assert.Null(session.Tick(16));
      Assert.Equal("3", Shown(session.Tick(16)));
      Assert.Equal(3, Variable(session, "n").AsNumber);
    }

    [Fact]
    public void ADialogInACondition_StopsTheFrame_AndItsAnswerDecides()
    {
      var session = Session("(set: $n to it + 1)(event: when (confirm: \"go?\"))[x$n]y");
      Assert.Null(session.Render().Dialog);
      var page = session.Tick(16);
      Assert.Equal("y", Shown(page));
      Assert.NotNull(page.Dialog);
      Assert.Null(session.Tick(16));

      // No: the page comes back without the dialog, and the next frame asks again.
      page = session.DispatchEvent(page.Dialog.Buttons[1].Id);
      Assert.Equal("y", Shown(page));
      Assert.Null(page.Dialog);
      page = session.Tick(16);
      Assert.NotNull(page.Dialog);

      page = session.DispatchEvent(page.Dialog.Buttons[0].Id);
      Assert.Equal("x1y", Shown(page));
      Assert.Null(page.Dialog);
      Assert.False(session.HasLiveHooks);
    }

    /// <summary>A dialog plays the turn again, and the frames that only looked have to come out the same.</summary>
    [Fact]
    public void ADialogAfterALongWait_KeepsWhatTheConditionsDid()
    {
      int asked = 0;
      var macros = new HostMacros();
      macros.AddValue("ready", "", call => HarloweValue.OfBool(++asked > 5));
      var session = Session("(event: when (random: 1, 1000000) is 0)[never](event: when (ready:))[(set: $r to (random: 1, 1000000))$r (alert: \"hi\")done]", macros);
      session.Render();
      for (int i = 0; i < 5; i++) Assert.Null(session.Tick(16));
      var page = session.Tick(16);
      Assert.NotNull(page.Dialog);
      string drawn = Shown(page);
      Assert.EndsWith(" done", drawn);
      page = session.DispatchEvent(page.Dialog.Buttons[0].Id);
      Assert.Equal(drawn, Shown(page));
      Assert.Equal(6, asked);
    }

    /// <summary>A turn too long to play again can't open dialogs, so a frame that only looked isn't kept.</summary>
    [Fact]
    public void AnEventThatWaitsForHours_StillLetsADialogOpen()
    {
      bool ready = false;
      var macros = new HostMacros();
      macros.AddValue("ready", "", call => HarloweValue.OfBool(ready));
      var session = Session("(event: when (ready:))[(alert: \"hi\")done]", macros);
      session.Render();
      for (int i = 0; i < 1000100; i++) if (session.Tick(16) != null) Assert.Fail("The hook isn't due yet.");
      ready = true;
      var page = session.Tick(16);
      Assert.NotNull(page.Dialog);
      Assert.Equal("done", Shown(session.DispatchEvent(page.Dialog.Buttons[0].Id)));
    }

    [Fact]
    public void AnEventHookInACustomMacro_NeverRenders()
    {
      var session = Session("(set: $m to (macro: [(event: when true)[(set: $n to 1)](output-data: 1)]))($m:)");
      Assert.Equal("1", Shown(session.Render()));
      Assert.Null(session.Tick(16));
      Assert.Null(Variable(session, "n"));
    }

    [Fact]
    public void ASavedEventChanger_LoadsAndWorks()
    {
      var session = Session("(set: $c to (event: when $go is 1) + (text-style: \"bold\"), $m to (more:))[[b]]");
      session.Render();
      session.Goto("b");
      var loaded = Session("x");
      Assert.True(loaded.LoadGameFromString(session.SaveGameToString()));
      Assert.Equal("(event:when $go is 1)+(text-style:\"bold\")", Variable(loaded, "c").ToSource());
      Assert.Equal("(more:)", Variable(loaded, "m").ToSource());
    }
  }
}
