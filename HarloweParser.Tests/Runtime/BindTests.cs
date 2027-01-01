using System;
using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// <c>bind</c> and <c>2bind</c>, and the links that use them,
  /// <c>(cycling-link:)</c> and <c>(seq-link:)</c>. The bench compares their
  /// clicks with real Harlowe 3.3.9; these cover saves, undo, hosts and errors.
  /// </summary>
  public class BindTests
  {
    private static StorySession At(params string[] bodies)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      for (int i = 0; i < bodies.Length; i++)
        story.AddPassage(new HarlowePassage { Name = ((char)('a' + i)).ToString(), RawBody = bodies[i] });
      story.StartNode = story.GetPassage("a").Pid;
      return new StorySession(story, 1);
    }

    private static string Text(RenderResult result)
    {
      var text = new StringBuilder();
      foreach (var e in result.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.Text) text.Append(e.Content);
        else if (e.Kind == BufferedRenderOutput.Kind.Error) text.Append('{').Append(e.Content).Append('}');
      return text.ToString();
    }

    private static string TextOf(string source) => Text(At(source).Render());

    private static RenderResult Click(StorySession session, RenderResult page, int link = 0)
    {
      foreach (var e in page.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive && link-- == 0) return session.DispatchEvent(e.Region.Id);
      throw new InvalidOperationException("nothing to click");
    }

    private static int Links(RenderResult page)
    {
      int n = 0;
      foreach (var e in page.Entries) if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) n++;
      return n;
    }

    [Theory]
    [InlineData("(set: $v to bind $w)", "a bind to $w can't be stored")]
    [InlineData("(set: $v to (a: 2bind $w))", "1st value, a two way bind to $w")]
    [InlineData("(print: bind $w)", "a bind to $w")]
    [InlineData("(print: (str: 2bind $w))", "a two way bind to $w")]
    [InlineData("(print: bind $w + 1)", "")]
    [InlineData("(print: bind 5)", "I can only 'bind' a variable, not the number 5.")]
    [InlineData("(print: bind w)", "only variables")]
    [InlineData("(cycling-link: bind ?a, 'a', 'b')", "")]
    [InlineData("(cycling-link: bind $n's x, 'a', 'b')", "from the number 0")]
    [InlineData("(cycling-link: bind $missing's x's y, 'a', 'b')", "from the number 0")]
    public void ABind_IsAnError_AnywhereButAnInputMacro(string source, string message)
    {
      string text = TextOf(source);
      Assert.StartsWith("{", text);
      Assert.Contains(message, text);
    }

    [Theory]
    [InlineData("(cycling-link: 'a')", "'cycling-link' requires at least 2")]
    [InlineData("(cycling-link: 1, 'a')", "1st value is the number 1, but should be a bound variable (like bind $this) or a string.")]
    [InlineData("(cycling-link: 'a', 2)", "2nd value is the number 2, but should be a string.")]
    [InlineData("(cycling-link: bind $v, 'a')", "I need two or more strings to cycle through, not just 'a'.")]
    [InlineData("(seq-link: bind $v, 'a')", "I need two or more strings to sequence through, not just 'a'.")]
    [InlineData("(sequence-link: '', 'a')", "The first string in a (seq-link:) can't be empty.")]
    [InlineData("(cycling-link: 'a', bind $v)", "2nd value is a bind to $v, but should be a string.")]
    public void WrongValues_AreErrors(string source, string message) => Assert.Contains(message, TextOf(source));

    [Fact]
    public void ClickingALink_SetsTheVariableAndShowsTheNextString()
    {
      var session = At("(cycling-link: bind $v, 'a', '//b//', 'c')", "$v");
      var page = session.Render();
      Assert.Equal("a", Text(page));
      page = Click(session, page);
      Assert.True(page.InPlace);
      Assert.Equal("b", Text(page));
      Assert.Equal(1, Links(page));
      Assert.Equal("b", Text(session.Goto("b")));
    }

    [Fact]
    public void ASequence_EndsInPlainText()
    {
      var session = At("(seq-link: bind $v, 'a', 'b')", "$v");
      var page = Click(session, session.Render());
      Assert.Equal("b", Text(page));
      Assert.Equal(0, Links(page));
      Assert.Equal("b", Text(session.Goto("b")));
    }

    [Fact]
    public void AClickThatArrivesLate_DoesNothingToAFinishedSequence()
    {
      var session = At("(seq-link: 2bind $v, 'a', 'b')(link-repeat: 'back')[(set: $v to 'a')]");
      var page = Click(session, session.Render());
      page = Click(session, page);
      Assert.Equal("aback", Text(page));
      Assert.Equal("aback", Text(Click(session, page)));
    }

    [Fact]
    public void UndoAndRedo_StartTheLinkAgain()
    {
      var session = At("(cycling-link: bind $v, 'a', 'b')", "$v");
      Click(session, session.Render());
      Assert.Equal("b", Text(session.Goto("b")));
      session.Undo();
      Assert.Equal("a", Text(session.Render()));
      session.Redo();
      Assert.Equal("b", Text(session.Render()));
    }

    [Theory]
    [InlineData("(set: $c to (cycling-link: bind $v, 'x', 'y'))", "x<x>")]
    [InlineData("(set: $v to 'y')(set: $c to (cycling-link: 2bind $v, 'x', 'y'))", "y<y>")]
    [InlineData("(set: $v to (dm: 'k', (a: 'z')))(set: $c to (cycling-link: bind $v's k's 1st, 'x', 'y'))", "x<k:x>")]
    [InlineData("(set: $v to (a: 'z', 'z'), $i to 2)(set: $c to (cycling-link: bind $v's ($i), 'x', 'y'))(set: $i to 1)", "x<z,x>")]
    [InlineData("(set: $c to (partial: 'cycling-link', bind $v, 'x'))(set: $c to (str: 'kept'))(set: $v to 1)", "kept<1>")]
    public void AStoredLink_SurvivesASave(string setup, string expected)
    {
      var session = At(setup, "$c<$v>");
      session.Render();
      session.Goto("b");
      string save = session.SaveGameToString();
      var loaded = At(setup, "$c<$v>");
      Assert.True(loaded.LoadGameFromString(save), loaded.LastLoadError);
      Assert.Equal(expected, Text(loaded.Render()));
      // Loading turns a written name, `'k'`, into a computed one, `('k')`, as 3.3.9 does, and that one stays.
      string again = loaded.SaveGameToString();
      var reloaded = At(setup, "$c<$v>");
      Assert.True(reloaded.LoadGameFromString(again), reloaded.LastLoadError);
      Assert.Equal(expected, Text(reloaded.Render()));
      Assert.Equal(again, reloaded.SaveGameToString());
    }

    [Fact]
    public void AStoredLinkBoundToATempVariable_LoadsAndShows()
    {
      const string Setup = "(set: _t to 'z')(set: $c to (cycling-link: bind _t, 'x', 'y'))";
      var session = At(Setup, "$c");
      session.Render();
      session.Goto("b");
      var loaded = At(Setup, "$c");
      Assert.True(loaded.LoadGameFromString(session.SaveGameToString()), loaded.LastLoadError);
      var page = loaded.Render();
      Assert.Equal("x", Text(page));
      Assert.Equal("y", Text(Click(loaded, page)));
    }

    [Fact]
    public void AComputedName_IsWorkedOutWhenTheBindIsMade()
    {
      var session = At("(set: $a to (a: 'p', 'q'), $i to 1)(cycling-link: bind $a's ($i), 'x', 'y')(set: $i to 2)", "$a");
      Click(session, session.Render());
      Assert.Equal("y,q", Text(session.Goto("b")));
    }

    [Fact]
    public void ARandomPosition_IsPickedOnce()
    {
      var session = At("(set: $a to (a:...(repeated: 50, '-')))(cycling-link: bind $a's random, 'x', 'y')", "(print: (count: $a, 'x', 'y'))");
      Click(session, Click(session, Click(session, session.Render())));
      Assert.Equal("1", Text(session.Goto("b")));
    }

    [Fact]
    public void ATempVariable_IsTheOneWhereTheBindWasWritten()
    {
      var session = At("(set: _t to 'outer')|h>[(set: _t to 'inner')(cycling-link: bind _t, 'x', 'y')]<_t>(link-repeat: '?')[(print: _t)]");
      var page = Click(session, session.Render());
      Assert.Equal("y<x>?y", Text(Click(session, page, 1)));
    }

    [Fact]
    public void ALinkTakesItsChangersStylesAndTransition()
    {
      var session = At("(text-style: 'bold')+(t8n: 'pulse')(cycling-link: 'a', 'b')");
      var page = session.Render();
      Assert.Equal((1, 0), StylesAndTransitions(page));
      Assert.Equal((1, 1), StylesAndTransitions(Click(session, page)));
    }

    private static (int bold, int transitions) StylesAndTransitions(RenderResult page)
    {
      int bold = 0, transitions = 0;
      foreach (var e in page.Entries)
      {
        if (e.Kind != BufferedRenderOutput.Kind.PushStyle) continue;
        if (e.Style.Bold) bold++;
        if (e.Style.Transition != null) transitions++;
      }
      return (bold, transitions);
    }

    [Fact]
    public void AChangerThatHidesTheLink_StillLeavesTheVariableSet()
    {
      Assert.Equal("<a>", TextOf("(if: false)(cycling-link: bind $v, 'a', 'b')<(print: $v)>"));
      Assert.Equal("b<b>", TextOf("(set: $v to 'b')(cycling-link: 2bind $v, 'a', 'b')<$v>"));
    }

    [Fact]
    public void WhatFollowsTheVariable_LeavesTheCodeThatSetItAlone()
    {
      var session = At("(cycling-link: 2bind $v, 'a', '(if: false)[](print: \"b\")')(link-repeat: '+')[(if: true)[1](set: $v to '(if: false)[](print: \"b\")')(else:)[2](if: $v is 'a')[3]]");
      Assert.Equal("b+1", Text(Click(session, session.Render(), 1)));
    }

    [Fact]
    public void WithNoPageToClick_TheFirstStringShowsAsText()
    {
      var output = new BufferedRenderOutput();
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var context = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry };
      registry.Context = context;
      new BodyRenderer(output, registry, context).Render(new Harlowe.Parsing.HarloweBodyParser().Parse(
        new Harlowe.Tokens.HarloweTokenizer().Tokenize("(cycling-link: bind $v, '//a//', 'b')<$v>")));
      var text = new StringBuilder();
      foreach (var e in output.Entries)
      {
        Assert.NotEqual(BufferedRenderOutput.Kind.BeginInteractive, e.Kind);
        if (e.Kind == BufferedRenderOutput.Kind.Text) text.Append(e.Content);
      }
      Assert.Equal("a<a>", text.ToString());
    }

    [Theory]
    [InlineData("(link: \"a(print: 2 + 'x')\")[gone]")]
    [InlineData("(cycling-link: \"a(print: 2 + 'x')\", 'gone')")]
    public void ALinkWithAnErrorInItsLabel_StaysPut(string source)
    {
      var session = At(source);
      var page = session.Render();
      Assert.DoesNotContain("gone", Text(Click(session, page)));
    }

    [Fact]
    public void ManyLinksOnOneVariable_StopFollowingWithAnErrorRatherThanHanging()
    {
      var session = At("(for: each _i, ...(range: 1, 3000))[(cycling-link: 2bind $v, 'a', 'b')](link-repeat: 'go')[(for: each _i, ...(range: 1, 3000))[(set: $v to (cond: $v is 'a', 'b', 'a'))]]");
      var page = session.Render();
      var clock = System.Diagnostics.Stopwatch.StartNew();
      Click(session, page, Links(page) - 1);
      Assert.InRange(clock.Elapsed.TotalSeconds, 0, 20);
    }

    [Theory]
    // Each new link sets the variable the others follow.
    [InlineData("(for: each _i, ...(range: 1, 30000))[(cycling-link: 2bind $v, 'a', 'b')]")]
    // Writes to another variable, and ones no link shows.
    [InlineData("(for: each _i, ...(range: 1, 3000))[(cycling-link: 2bind $v, 'a', 'b')](for: each _i, ...(range: 1, 30000))[(set: $w to 1)(set: $v to 'c')]")]
    public void WritesThatChangeNoLink_CostSomethingToo(string source)
    {
      var clock = System.Diagnostics.Stopwatch.StartNew();
      At(source).Render();
      Assert.InRange(clock.Elapsed.TotalSeconds, 0, 20);
    }

    [Fact]
    public void ALinkWhoseVariableIsGone_CanBeShownAgain()
    {
      var session = At("(set: $m to (a: 'x'))(link-repeat: 'go')(cycling-link: bind $m's 1st, 'a', 'b')(link-repeat: 'break')[(set: $m to 5)]");
      var page = Click(session, session.Render());
      page = Click(session, page, 2);
      page = Click(session, page, 1);
      Assert.Contains("{", Text(page));
      page = Click(session, page);
      Assert.Contains("bbreak", Text(page));
    }

    [Fact]
    public void ASequenceThatIsOver_IsntALinkWhenShownAgain()
    {
      var session = At("(link-repeat: 'go')(seq-link: 'a', 'b')");
      var page = Click(session, session.Render());
      page = Click(session, page, 1);
      Assert.Equal("gob", Text(page));
      page = Click(session, page);
      Assert.Equal("gob", Text(page));
      Assert.Equal(1, Links(page));
    }

    [Fact]
    public void ALinkInACustomMacrosBody_IsntOnThePage()
    {
      var session = At("(set: $m to (macro: [(cycling-link: 2bind $v, 'a', 'b(set: $n to it + 1)')(output-data: 1)]))($m:)($m:)(link-repeat: 'go')[(set: $v to 'b(set: $n to it + 1)')]$n", "$n");
      var page = session.Render();
      Assert.Equal(1, Links(page));
      Click(session, page);
      Assert.Equal("0", Text(session.Goto("b")));
    }

    [Theory]
    [InlineData("bind $a's (1e999)")]
    [InlineData("bind $a's (a: 1, -1e999)")]
    public void APositionThatCantBeWritten_FailsTheSave(string bind)
    {
      var session = At("(set: $a to (a: 'x'))(set: $c to (cycling-link: " + bind + ", 'p', 'q'))", "");
      session.Render();
      session.Goto("b");
      Assert.Null(session.SaveGameToString());
      Assert.Contains("c", session.LastSaveError);
    }

    [Fact]
    public void ALongChainOfNames_IsWrittenWithoutRunningOutOfStack()
    {
      var chain = new StringBuilder("$a");
      for (int i = 0; i < 4000; i++) chain.Append("'s 1st");
      string shown = null;
      var thread = new System.Threading.Thread(() => shown = TextOf("(set: $a to (a: 1))(print: bind " + chain + ")"), 512 * 1024);
      thread.Start();
      thread.Join();
      Assert.Contains("{", shown);
    }

    [Theory]
    [InlineData("random")]
    [InlineData("(a: 'random')")]
    public void ARandomPosition_StaysTheSame(string position)
    {
      var session = At("(set: $a to (a: ...(repeated: 40, '-')))(cycling-link: bind $a's " + position + ", 'x', 'y')", "(print: $a's length - (count: $a, '-'))");
      var page = session.Render();
      for (int i = 0; i < 6; i++) page = Click(session, page);
      Assert.Equal("1", Text(session.Goto("b")));
    }

    [Fact]
    public void ALabelThatChangesPassage_StopsTheOthersFollowing()
    {
      const string label = "\"(if: $n is 0)[(set: $n to 1)(goto: 'b')](else:)[(set: $m to it + 1)x]\"";
      var session = At("(cycling-link: 2bind $v, 'a', " + label + ")(cycling-link: 2bind $v, 'a', " + label + ")(link: 'go')[(set: $v to " + label + ")]", "b$m");
      var page = session.Render();
      Assert.Equal("b0", Text(Click(session, page, 2)));
    }

    [Fact]
    public void ALiveHookAndTheGame_MoveA2BindOn()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "(cycling-link: 2bind $v, 'a', 'b', 'c')(live: 10ms)[(if: $v is 'a')[(set: $v to 'b')]](link-repeat: 'go')[(pick: 'c')]" });
      story.StartNode = story.GetPassage("a").Pid;
      var macros = new HostMacros();
      macros.AddCommand("pick", "str", call => call.SetVariable("v", call.Values[0]));
      var session = new StorySession(story, 1) { HostMacros = macros };
      Assert.Equal("ago", Text(session.Render()));
      session.Tick(1);
      var page = session.Tick(10);
      Assert.Equal("bgo", Text(page));
      Assert.Equal("cgo", Text(Click(session, page, 1)));
    }

    [Fact]
    public void AGamesMacro_CantTakeABind()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "(pick: bind $v)" });
      story.StartNode = story.GetPassage("a").Pid;
      var macros = new HostMacros();
      macros.AddCommand("pick", "any", call => { });
      Assert.Contains("{", Text(new StorySession(story, 1) { HostMacros = macros }.Render()));
    }
  }
}
