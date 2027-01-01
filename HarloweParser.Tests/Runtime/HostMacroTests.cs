using System;
using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// A game's own macros, added through <see cref="HostMacros"/>: what each kind
  /// does in a story, how replays and saves treat them, and what a game can't do
  /// with them.
  /// </summary>
  public class HostMacroTests
  {
    private readonly List<string> _log = new List<string>();

    /// <summary>A session on a passage for each of <paramref name="bodies"/>, named a, b, c and so on, with a few macros that log what they're given.</summary>
    private StorySession At(params string[] bodies) => At(Macros(), bodies);

    private static StorySession At(HostMacros macros, params string[] bodies)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      for (int i = 0; i < bodies.Length; i++)
        story.AddPassage(new HarlowePassage { Name = ((char)('a' + i)).ToString(), RawBody = bodies[i] });
      story.StartNode = story.GetPassage("a").Pid;
      return new StorySession(story, 1) { HostMacros = macros };
    }

    private HostMacros Macros()
    {
      var macros = new HostMacros();
      macros.AddCommand("play-sound", "str, num?", call =>
        _log.Add(call.Values[0].AsString + (call.Values.Count > 1 ? "@" + call.Values[1].AsNumber : "") + (call.IsReplay ? " again" : "")));
      macros.AddCommand("score", "", call => HarloweValue.OfString("''10''"));
      macros.AddValue("double", "num", call => HarloweValue.OfNumber(call.Values[0].AsNumber * 2));
      macros.AddValue("how-many", "...any", call => HarloweValue.OfNumber(call.Values.Count));
      macros.AddChanger("wave", "num?");
      return macros;
    }

    private static string Text(RenderResult result)
    {
      var text = new System.Text.StringBuilder();
      foreach (var e in result.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.Text) text.Append(e.Content);
        else if (e.Kind == BufferedRenderOutput.Kind.Error) text.Append('{').Append(e.Content).Append('}');
      return text.ToString();
    }

    private static RenderResult Click(StorySession session, RenderResult page)
    {
      foreach (var e in page.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) return session.DispatchEvent(e.Region.Id);
      throw new InvalidOperationException("nothing to click");
    }

    private static List<StyleSpec> Styles(RenderResult result)
    {
      var styles = new List<StyleSpec>();
      foreach (var e in result.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) styles.Add(e.Style);
      return styles;
    }

    private static HostStyle Wave(params double[] values)
    {
      var list = new List<HarloweValue>();
      foreach (double v in values) list.Add(HarloweValue.OfNumber(v));
      return new HostStyle("wave", list);
    }

    // ----- What each kind does -----

    [Theory]
    [InlineData("(print: (double: 4))", "8")]
    [InlineData("(DOUBLE: 4)", "8")]
    [InlineData("(set: $x to (double: 4) + 1)$x", "9")]
    [InlineData("(if: (double: 2) is 4)[yes]", "yes")]
    [InlineData("(altered: _x via (double: _x), 1, 2)", "2,4")]
    [InlineData("(how-many:) (how-many: 1, 'a', (a:))", "0 3")]
    [InlineData("(link: '(double: 4)')[x]", "8")]
    public void AValueMacro_WorksWhereverHarlowesDo(string source, string expected)
      => Assert.Equal(expected, Text(At(source).Render()));

    [Theory]
    [InlineData("(play-sound: 'bell')", "bell")]
    [InlineData("(playSound: 'bell', 0.5)", "bell@0.5")]
    [InlineData("(set: $c to (play-sound: 'bell'))", "")]
    [InlineData("(set: $c to (play-sound: 'bell'))$c$c", "bell,bell")]
    [InlineData("(if: false)[(play-sound: 'bell')]", "")]
    [InlineData("(if: false)(play-sound: 'bell')", "")]
    [InlineData("(text-style: 'bold')(play-sound: 'bell')", "bell")]
    [InlineData("(for: each _x, 'a', 'b')[(play-sound: _x)]", "a,b")]
    [InlineData("(set: $p to (partial: 'play-sound', 'bell'))($p: 2)", "bell@2")]
    [InlineData("(set: $m to (macro: str-type _s, [(play-sound: _s)(output:)[]]))($m: 'bell')", "bell")]
    public void ACommand_RunsWhereItAppearsInProse(string source, string expected)
    {
      var page = At(source).Render();
      Assert.Equal(expected, string.Join(",", _log));
      Assert.Equal("", Text(page));
    }

    [Fact]
    public void ACommand_RunsWhenItsLinkIsClicked()
    {
      var session = At("(link: 'Ring')[(play-sound: 'bell')Ding]");
      var page = session.Render();
      Assert.Empty(_log);

      Assert.Equal("Ding", Text(Click(session, page)));
      Assert.Equal(new[] { "bell" }, _log);
    }

    [Fact]
    public void ACommandsResult_PrintsAsMarkup()
    {
      var page = At("(score:)").Render();
      Assert.Equal("10", Text(page));
      Assert.True(Styles(page)[0].Bold);

      Assert.Equal("''10''", Text(At("(verbatim:)(score:)").Render()));
      var red = At("(text-colour: red)(score:)").Render();
      Assert.Equal("10", Text(red));
      Assert.NotNull(Styles(red)[0].Color);
    }

    [Fact]
    public void AStoredCommand_ReadsLikeHarlowesOwn()
      => Assert.Equal("[A (play-sound:) command](play-sound:\"bell\")true",
        Text(At("(set: $c to (PLAYSOUND: 'bell'))(print: $c)(verbatim-print: (source: $c))(print: $c is (play_sound: 'bell'))").Render()));

    [Fact]
    public void ACommand_IsRefusedWhereOnlyTextIsWanted()
    {
      Assert.Contains("because it contains a command.", Text(At("[[go->(play-sound: 'bell')]]").Render()));
      Assert.Empty(_log);
    }

    [Fact]
    public void AChanger_MarksItsHook()
    {
      var styles = Styles(At("(wave: 3)[text]").Render());
      Assert.Equal(new[] { Wave(3) }, Assert.Single(styles).HostStyles);
      Assert.Equal(new[] { Wave() }, Assert.Single(Styles(At("(WAVE:)[text]").Render())).HostStyles);
    }

    [Theory]
    [InlineData("(wave: 3)+(text-style: 'bold')[text]")]
    [InlineData("(set: $s to (text-style: 'bold')+(wave: 3))$s[text]")]
    [InlineData("(wave: 1)+(text-style: 'bold')+(wave: 3)[text]")]
    [InlineData("|h>[text](enchant: ?h, (wave: 3)+(text-style: 'bold'))")]
    [InlineData("|h>[text](change: ?h, (wave: 3)+(text-style: 'bold'))")]
    public void AChanger_JoinsOthersInOneLayer(string source)
    {
      var layer = Assert.Single(Styles(At(source).Render()));
      Assert.Equal(new[] { Wave(3) }, layer.HostStyles);
      Assert.True(layer.Bold);
    }

    [Fact]
    public void AChanger_PrintsLikeHarlowesOwn()
      => Assert.Equal("[A (wave:) changer](wave:3)",
        Text(At("(print: (WAVE: 3))(verbatim-print: (source: (WAVE: 3)))").Render()));

    // ----- Values -----

    [Theory]
    [InlineData("(double: 'x')", "{The (double:) macro's 1st value is the string \"x\", but should be the num datatype.}")]
    [InlineData("(play-sound: 'bell', 'x')", "{The (play-sound:) macro's 2nd value is the string \"x\", but should be the num datatype.}")]
    [InlineData("(set: $c to (play-sound: 4))", "{The (play-sound:) macro's 1st value is the number 4, but should be the str datatype.}")]
    [InlineData("(wave: 'x')[y]", "{The (wave:) macro's 1st value is the string \"x\", but should be the num datatype.}y")]
    [InlineData("(double:)", "{macro 'double' requires at least 1 argument(s); got 0}")]
    [InlineData("(double: 1, 2)", "{macro 'double' accepts at most 1 argument(s); got 2}")]
    [InlineData("(double: 1/0)", "{division by zero}")]
    [InlineData("(trouble:)", "{unknown macro 'trouble'}")]
    public void OtherValues_AreErrorsInTheProse(string source, string expected)
    {
      Assert.Equal(expected, Text(At(source).Render()));
      Assert.Empty(_log);
    }

    [Fact]
    public void TheValuesGiven_AreCopies()
    {
      var macros = new HostMacros();
      List<HarloweValue> kept = null;
      macros.AddCommand("keep", "array", call => (kept = call.Values[0].AsArray).Add(HarloweValue.OfNumber(9)));
      macros.AddValue("kept", "", call => HarloweValue.OfArray(kept));
      var session = At(macros, "(set: $a to (a: 1))(keep: $a)(set: $b to (kept:))", "");
      session.Render();
      kept.Add(HarloweValue.OfNumber(10));

      session.TryGetVariable("a", out var a);
      session.TryGetVariable("b", out var b);
      Assert.Single(a.AsArray);
      Assert.Equal(2, b.AsArray.Count);
    }

    // ----- What the game's code gives back -----

    [Theory]
    [InlineData("(nothing:)", "{The (nothing:) macro didn't give a value.}")]
    [InlineData("(wrong:)", "{No such item.}")]
    [InlineData("(bold:)[x]", "{The (bold:) macro gave a changer, which only HostMacros.AddChanger can make.}x")]
    [InlineData("(tell: 'No such item.')", "{No such item.}")]
    [InlineData("(say: true)[x]", "truex")]
    [InlineData("(say: 5)", "5")]
    public void AMacrosResult_IsCheckedOrPrinted(string source, string expected)
    {
      var macros = new HostMacros();
      macros.AddValue("nothing", "", call => null);
      macros.AddValue("wrong", "", call => HarloweValue.OfError("No such item."));
      macros.AddValue("bold", "", call => HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { Bold = true })));
      macros.AddCommand("tell", "str", call => HarloweValue.OfError(call.Values[0].AsString));
      macros.AddCommand("say", "any", call => call.Values[0]);
      Assert.Equal(expected, Text(At(macros, source).Render()));
    }

    [Theory]
    [InlineData("(double: num)", "{The (double:) macro's 1st value is the num datatype, but should be the num datatype.}")]
    [InlineData("(double: any)", "{The (double:) macro's 1st value is the any datatype, but should be the num datatype.}")]
    [InlineData("(play-sound: str)", "{The (play-sound:) macro's 1st value is the str datatype, but should be the str datatype.}")]
    [InlineData("(how-many: num)", "1")]
    public void ADatatype_IsntAValueOfItsType(string source, string expected)
    {
      Assert.Equal(expected, Text(At(source).Render()));
      Assert.Empty(_log);
    }

    [Theory]
    [InlineData("(text-style: 'bold')")]
    [InlineData("(a: (text-style: 'bold'))")]
    [InlineData("(print: 1)")]
    [InlineData("(macro: [(output:)[]])")]
    [InlineData("each _x")]
    [InlineData("'//a//'")]
    public void AVerbatimCommand_PrintsItsResultAsVerbatimPrintDoes(string value)
    {
      var macros = new HostMacros();
      macros.AddCommand("echo", "any", call => call.Values[0]);
      Assert.Equal(Text(At("(verbatim:)(print: " + value + ")").Render()), Text(At(macros, "(verbatim:)(echo: " + value + ")").Render()));
      Assert.Equal(Text(At("(print: " + value + ")").Render()), Text(At(macros, "(echo: " + value + ")").Render()));
    }

    [Fact]
    public void AValueMacro_CanPassOnAnyChangerTheStoryMade()
    {
      var macros = new HostMacros();
      macros.AddValue("pick", "changer, any", call => call.Values[0]);
      macros.AddValue("kept", "", call => { call.Session.TryGetVariable("c", out var c); return c; });
      // A changer holding Infinity can't be saved, and passing it on doesn't change that.
      const string unsaveable = "(set: $c to (for: each _x, 1e308 * 10))";
      Assert.Equal("hi", Text(At(macros, unsaveable + "(pick: $c, 1)[hi]").Render()));
      var session = At(macros, unsaveable + "(set: $d to (kept:))$d[hi](verbatim-print: (source: $d))", "");
      Assert.Equal("hi(for:each _x,null)", Text(session.Render()));
      session.Goto("b");
      Assert.Null(session.SaveGameToString());
    }

    // ----- Exceptions -----

    /// <summary>A command that counts each time it runs, and throws while <paramref name="broken"/> says so.</summary>
    private HostMacros Risky(Func<bool> broken)
    {
      var macros = new HostMacros();
      macros.AddCommand("risky", "", call =>
      {
        _log.Add(call.IsReplay ? "again" : "new");
        if (broken()) throw new FormatException("host bug");
      });
      macros.AddValue("risky-number", "", call => broken() ? throw new FormatException("host bug") : HarloweValue.OfNumber(1));
      return macros;
    }

    [Fact]
    public void AnException_ComesOutOfTheSession_AndTheTurnPlaysAgainFromItsStart()
    {
      bool broken = true;
      var session = At(Risky(() => broken), "(set: $x to it + 1)(random: 1, 1000000) ", "(set: $x to it + 1)$x (random: 1, 1000000)(goto: 'c')", "$x (random: 1, 1000000)(risky:)");
      var whole = At(Risky(() => false), "(set: $x to it + 1)(random: 1, 1000000) ", "(set: $x to it + 1)$x (random: 1, 1000000)(goto: 'c')", "$x (random: 1, 1000000)(risky:)");
      whole.Render();
      string expected = Text(whole.Goto("b"));
      _log.Clear();

      session.Render();
      Assert.Throws<FormatException>(() => session.Goto("b"));
      Assert.Throws<FormatException>(() => session.Render());
      Assert.Equal("b", session.CurrentPassage);
      broken = false;
      Assert.Equal(expected, Text(session.Render()));
      Assert.Equal("c", session.CurrentPassage);
      Assert.Equal(new[] { "new", "new", "new" }, _log);
      Assert.Equal(whole.SaveGameToString(), session.SaveGameToString());
      session.Render();
      Assert.Equal("again", _log[3]);
    }

    [Theory]
    [InlineData("(forget-undos: 1)(risky:)", false)]
    [InlineData("(link: 'x')[(forget-undos: 1)(forget-undos: 1)(risky:)]", true)]
    public void AnException_BringsBackTurnsTheStoryForgot(string source, bool byClick)
    {
      bool broken = true;
      var session = At(Risky(() => broken), "(set: $x to 1)", "(set: $x to 2)(forget-undos: 1)", source, "$x (print: turns)");
      session.Render();
      session.Goto("b");
      if (byClick)
      {
        var page = session.Goto("c");
        Assert.Throws<FormatException>(() => Click(session, page));
      }
      else
      {
        Assert.Throws<FormatException>(() => session.Goto("c"));
      }
      Assert.True(session.CanUndo);
      broken = false;
      session.Render();
      Assert.Equal(byClick, session.CanUndo);
      Assert.Equal("2 4", Text(session.Goto("d")));
    }

    [Fact]
    public void ATurnPlayedAgain_ForgetsNoMoreThanItDidTheFirstTime()
    {
      bool broken = true;
      var session = At(Risky(() => broken), "", "", "(forget-undos: 1)(link: 'x')[(risky:)]");
      session.Render();
      session.Goto("b");
      var page = session.Goto("c");
      Assert.Throws<FormatException>(() => Click(session, page));
      broken = false;
      Click(session, session.Render());
      Assert.True(session.Undo());
      Assert.Equal("b", session.CurrentPassage);
      Assert.False(session.CanUndo);
    }

    [Theory]
    [InlineData("(link: 'x')[(set: $n to it + 1)(risky:)]$n", false)]
    [InlineData("|b>[old](link: 'x')[(replace: ?b)[(risky:)new]]", false)]
    [InlineData("|b>[old](link: 'x')[(goto: 'b')](enchant: ?c, via (text-size: (risky-number:)))(click: ?b)[|c>[y]]", false)]
    [InlineData("(after: 1s)[(risky:)]", true)]
    [InlineData("(live: 1s)[(stop:)(risky:)]", true)]
    public void AnExceptionFromAClickOrTimer_LeavesNoPageUntilTheNextRender(string source, bool timed)
    {
      bool broken = true;
      var session = At(Risky(() => broken), source, "B");
      var page = session.Render();
      string first = Text(page);
      if (timed)
      {
        session.Tick(0);
        Assert.Throws<FormatException>(() => session.Tick(2000));
        Assert.False(session.HasLiveHooks);
        Assert.Null(session.Tick(2000));
      }
      else
      {
        string link = null;
        foreach (var e in page.Entries)
          if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) { link = e.Region.Id; break; }
        Assert.Throws<FormatException>(() => session.DispatchEvent(link));
        Assert.Equal("", Text(session.DispatchEvent(link)));
      }
      broken = false;
      Assert.Equal(first, Text(session.Render()));
      Assert.Equal("B", Text(session.Goto("b")));
    }

    [Fact]
    public void AnExceptionInAStartupPassage_RunsThemAgainNextTime()
    {
      bool broken = true;
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "init", RawBody = "(risky:)(set: $x to 5)", Tags = new List<string> { "startup" } });
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "(print: $x)" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "(print: $x)(risky:)" });
      story.StartNode = story.GetPassage("a").Pid;
      var session = new StorySession(story, 1) { HostMacros = Risky(() => broken) };

      Assert.Throws<FormatException>(() => session.Goto("b"));
      broken = false;
      Assert.Equal("5", Text(session.Render()));
      Assert.Equal(new[] { "new", "new", "new" }, _log);

      // The first turn hasn't played, but its startup passage has.
      session.Undo();
      session.Render();
      Assert.Equal("again", _log[3]);
    }

    // ----- Variables -----

    [Fact]
    public void ACommand_CanSetAVariable_WhichUndoAndSavesFollow()
    {
      var macros = new HostMacros();
      macros.AddCommand("give", "str", call =>
      {
        call.Session.TryGetVariable("bag", out var bag);
        var items = bag == null ? new List<HarloweValue>() : bag.AsArray;
        items.Add(call.Values[0]);
        Assert.True(call.SetVariable("$bag", HarloweValue.OfArray(items)));
      });
      var session = At(macros, "(give: 'rope')", "(give: 'lamp')", "$bag");
      session.Render();
      session.Goto("b");
      session.Undo();
      session.Render();
      session.Goto("b");
      Assert.Equal("rope,lamp", Text(session.Goto("c")));

      string save = session.SaveGameToString();
      var other = At(macros, "(give: 'rope')", "(give: 'lamp')", "$bag");
      Assert.True(other.LoadGameFromString(save));
      Assert.Equal("rope,lamp", Text(other.Render()));
    }

    [Theory]
    [InlineData("(num-type $x to 1)", "x", "{I can't set $x to the string \"a\" because it's been restricted to num-type data.}")]
    [InlineData("", "1x", "{'1x' isn't a variable name.}")]
    [InlineData("", "$", "{'' isn't a variable name.}")]
    public void AVariableThatCantBeSet_IsAnErrorInTheProse(string setUp, string name, string expected)
    {
      var macros = new HostMacros();
      bool? set = null;
      macros.AddCommand("write", "", call => { set = call.SetVariable(name, HarloweValue.OfString("a")); });
      if (setUp.Length > 0) setUp = "(set: num-type $x to 1)";
      Assert.Equal(expected, Text(At(macros, setUp + "(write:)").Render()));
      Assert.False(set);
    }

    [Fact]
    public void ACommandsOwnError_ShowsInPlaceOfTheVariables()
    {
      var macros = new HostMacros();
      macros.AddCommand("set-stat", "str, any", call =>
        call.SetVariable(call.Values[0].AsString, call.Values[1]) ? HarloweValue.OfString("Done") : HarloweValue.OfError("No such stat."));
      macros.AddCommand("embolden", "", call => { call.SetVariable("s", HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { Bold = true }))); });
      Assert.Equal("Done", Text(At(macros, "(set-stat: 'hp', 1)").Render()));
      Assert.Equal("{No such stat.}", Text(At(macros, "(set-stat: '1x', 1)").Render()));
      Assert.Equal("{A game can only store a changer that the story made.}", Text(At(macros, "(embolden:)").Render()));
      Assert.Equal("Done", Text(At(macros, "(set-stat: 's', (text-style: 'bold'))").Render()));
    }

    [Fact]
    public void OnlyARunningCommand_CanSetAVariable()
    {
      var macros = new HostMacros();
      MacroCall kept = null;
      macros.AddCommand("keep", "", call => { kept = call; });
      macros.AddValue("sneak", "", call => { call.SetVariable("x", call.Values.Count == 0 ? HarloweValue.OfNumber(1) : null); return null; });
      At(macros, "(keep:)").Render();

      Assert.Throws<InvalidOperationException>(() => kept.SetVariable("x", HarloweValue.OfNumber(1)));
      Assert.Throws<InvalidOperationException>(() => At(macros, "(sneak:)").Render());
    }

    [Fact]
    public void AMarkTheGameChanges_LeavesTheStorysChangerAlone()
    {
      var macros = new HostMacros();
      macros.AddChanger("meta", "array");
      var session = At(macros, "(set: $c to (meta: (a: 'x')))$c[one](link: 'go')[$c[two](print: $c is (meta: (a: 'x')))]");
      var page = session.Render();
      Styles(page)[0].HostStyles[0].Values[0].AsArray.Add(HarloweValue.OfString("y"));
      Assert.Throws<NotSupportedException>(() => ((IList<HarloweValue>)Styles(page)[0].HostStyles[0].Values).Add(HarloweValue.OfNumber(1)));

      page = Click(session, page);
      Assert.Equal("onetwotrue", Text(page));
      var styles = Styles(page);
      Assert.Single(styles[styles.Count - 1].HostStyles[0].Values[0].AsArray);

      var given = new List<HarloweValue> { HarloweValue.OfNumber(3) };
      var style = new HostStyle("wave", given);
      given[0] = HarloweValue.OfNumber(4);
      Assert.Equal(Wave(3), style);
    }

    // ----- Replays -----

    [Fact]
    public void ATurnThatPlaysAgain_IsAReplay()
    {
      var session = At("(play-sound: 'a')", "(play-sound: 'b')");
      session.Render();
      session.Goto("b");
      session.Render();
      session.Undo();
      session.Render();
      session.Redo();
      session.Render();
      session.Undo();
      session.Render();
      session.Goto("b");
      Assert.Equal(new[] { "a", "b", "b again", "a again", "b again", "a again", "b" }, _log);
    }

    [Fact]
    public void AStorysOwnUndoAndRedirects_KeepTrackOfReplays()
    {
      var session = At("(play-sound: 'a')", "(play-sound: 'b')(if: visits is 1)[(goto: 'c')]", "(play-sound: 'c')(link: 'Back')[(undo:)]");
      session.Render();
      var page = session.Goto("b");
      Click(session, page);
      Assert.Equal(new[] { "a", "b", "c", "a again" }, _log);

      _log.Clear();
      session.Redo();
      session.Render();
      Assert.Equal(new[] { "b again", "c again" }, _log);
    }

    [Fact]
    public void ALoadedTurn_IsAReplay_EvenWhenItsSkipped()
    {
      var first = At("(play-sound: 'a')", "(play-sound: 'b')", "(play-sound: 'c')");
      first.Render();
      first.Goto("b");
      string save = first.SaveGameToString();
      _log.Clear();

      var second = At("(play-sound: 'a')", "(play-sound: 'b')", "(play-sound: 'c')");
      Assert.True(second.LoadGameFromString(save));
      second.Render();
      second.Undo();
      second.Render();
      Assert.Equal(new[] { "b again", "a again" }, _log);

      _log.Clear();
      Assert.True(second.LoadGameFromString(save));
      second.Goto("c");
      Assert.Equal(new[] { "b again", "c" }, _log);
    }

    [Fact]
    public void WhatAClickOrTimerRuns_IsNew()
    {
      var session = At("(link-repeat: 'Ring')[(play-sound: 'bell')](after: 1s)[(play-sound: 'chime')]", "");
      session.Render();
      session.Goto("b");
      session.Undo();
      var page = session.Render();
      Click(session, page);
      session.Tick(2000);
      Assert.Equal(new[] { "bell", "chime" }, _log);
    }

    [Fact]
    public void ATurnsData_KeepsAValueTheSameOnAReplay()
    {
      int battles = 0;
      var macros = new HostMacros();
      macros.AddValue("battle-won", "", call =>
      {
        if (!call.IsReplay) call.Session.TurnData = ++battles == 1 ? "won" : "lost";
        return HarloweValue.OfBool(call.Session.TurnData == "won");
      });
      string[] bodies = { "", "(set: $won to (battle-won:))$won(print: $won)", "" };
      var session = At(macros, bodies);
      session.Render();
      Assert.Equal("true", Text(session.Goto("b")));
      session.Goto("c");
      session.Undo();
      Assert.Equal("true", Text(session.Render()));

      var loaded = At(macros, bodies);
      Assert.True(loaded.LoadGameFromString(session.SaveGameToString()));
      Assert.Equal("true", Text(loaded.Render()));
      Assert.Equal(1, battles);
    }

    // ----- Saves -----

    [Fact]
    public void StoredCommandsAndChangers_SaveWithoutRunning()
    {
      string[] bodies = { "(set: $c to (PlaySound: 'bell', 2), $s to (WAVE: 3)+(text-style: 'bold'))", "$c$s[text]" };
      var session = At(bodies);
      session.Render();
      session.Goto("b");
      _log.Clear();

      string save = session.SaveGameToString();
      Assert.Contains("(play-sound:", save);
      var loaded = At(bodies);
      Assert.True(loaded.LoadGameFromString(save), loaded.LastLoadError);
      Assert.Empty(_log);
      var layer = Assert.Single(Styles(loaded.Render()));
      Assert.Equal(new[] { Wave(3) }, layer.HostStyles);
      Assert.True(layer.Bold);
      Assert.Equal(new[] { "bell@2 again" }, _log);
    }

    [Fact]
    public void ASaveThatNeedsAMacroTheGameLacks_DoesntLoad()
    {
      var session = At("(set: $s to (wave: 3))", "");
      session.Render();
      session.Goto("b");

      var loaded = At(new HostMacros(), "", "");
      Assert.False(loaded.LoadGameFromString(session.SaveGameToString()));
      Assert.Contains("unknown macro 'wave'", loaded.LastLoadError);
    }

    [Fact]
    public void ASaveChangedByHand_CantRunTheGamesCode()
    {
      string[] bodies = { "(set: $x to 41)", "" };
      int runs = 0;
      var macros = new HostMacros();
      macros.AddValue("cheat", "", call => HarloweValue.OfNumber(++runs));
      var session = At(macros, bodies);
      session.Render();
      session.Goto("b");

      string save = session.SaveGameToString();
      Assert.Contains("41", save);
      Assert.False(session.LoadGameFromString(save.Replace("41", "(cheat:)")));
      Assert.Contains("A save can't run the (cheat:) macro.", session.LastLoadError);
      Assert.Equal(0, runs);
    }

    // ----- Moving the story from a macro -----

    [Fact]
    public void AMacro_CantMoveTheStory()
    {
      var refused = new List<string>();
      var macros = new HostMacros();
      macros.AddCommand("meddle", "", call =>
      {
        var s = call.Session;
        var attempts = new Dictionary<string, Action>
        {
          { "Render", () => s.Render() },
          { "Goto", () => s.Goto("b") },
          { "Undo", () => s.Undo() },
          { "Redo", () => s.Redo() },
          { "LoadGame", () => s.LoadGame("x") },
          { "LoadGameFromString", () => s.LoadGameFromString("[]") },
          { "DispatchEvent", () => s.DispatchEvent("1") },
          { "Tick", () => s.Tick(16) },
        };
        foreach (var attempt in attempts)
        {
          var error = Assert.Throws<InvalidOperationException>(attempt.Value);
          Assert.StartsWith(attempt.Key + " can't", error.Message);
          refused.Add(attempt.Key);
        }
        Assert.NotNull(s.SaveGameToString());
      });
      var session = At(macros, "(meddle:)(link: 'x')[(meddle:)](after: 1s)[(meddle:)]ok", "B");

      var page = session.Render();
      Assert.Equal(8, refused.Count);
      Click(session, page);
      session.Tick(2000);
      Assert.Equal(24, refused.Count);
      Assert.Equal("B", Text(session.Goto("b")));
    }

    // ----- Adding -----

    [Theory]
    [InlineData("print")]
    [InlineData("TEXT_style")]
    [InlineData("goto")]
    [InlineData("go-to")]
    [InlineData("double")]
    [InlineData("DOU-BLE")]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("_x")]
    [InlineData("$x")]
    [InlineData("two words")]
    [InlineData("a:b")]
    public void AName_HasToBeFreeAndCallable(string name)
    {
      var macros = Macros();
      Assert.Throws<ArgumentException>(() => macros.AddChanger(name, ""));
    }

    [Theory]
    [InlineData("text")]
    [InlineData("str,")]
    [InlineData("num?, str")]
    [InlineData("...str, num")]
    [InlineData("...str?")]
    [InlineData("?")]
    public void AValueList_HasToMakeSense(string values)
      => Assert.Throws<ArgumentException>(() => new HostMacros().AddChanger("x", values));

    [Theory]
    [InlineData("", "", true)]
    [InlineData(" ", "1", false)]
    [InlineData("str", "", false)]
    [InlineData("string , number?", "'a'", true)]
    [InlineData("string , number?", "'a', 1", true)]
    [InlineData("string , number?", "'a', 1, 2", false)]
    [InlineData("num?,num?", "", true)]
    [InlineData("...any", "", true)]
    [InlineData("...any", "1, 'a', (a:), true", true)]
    [InlineData("str, num?, ...bool", "'a', 1, true, false", true)]
    [InlineData("str, num?, ...bool", "'a', 1, true, 2", false)]
    [InlineData("str, num?, ...bool", "'a', true", false)]
    [InlineData("even", "2", true)]
    [InlineData("even", "3", false)]
    public void AValueList_SetsWhatAMacroTakes(string values, string given, bool fits)
    {
      var macros = new HostMacros();
      macros.AddChanger("x", values);
      var page = At(macros, "(x: " + given + ")[text]").Render();
      Assert.Equal(fits, Text(page) == "text");
    }

    [Fact]
    public void Nulls_Throw()
    {
      var macros = new HostMacros();
      Assert.Throws<ArgumentNullException>(() => macros.AddChanger(null, ""));
      Assert.Throws<ArgumentNullException>(() => macros.AddChanger("x", null));
      Assert.Throws<ArgumentNullException>(() => macros.AddValue("x", "", null));
      Assert.Throws<ArgumentNullException>(() => macros.AddCommand("x", "", (Action<MacroCall>)null));
      Assert.Throws<ArgumentNullException>(() => macros.AddCommand("x", "", (Func<MacroCall, HarloweValue>)null));
    }

    [Fact]
    public void Sessions_CanShareMacros_AndAStoryWithoutThemSaysSo()
    {
      var macros = Macros();
      Assert.Equal("8", Text(At(macros, "(double: 4)").Render()));
      Assert.Equal("10", Text(At(macros, "(double: 5)").Render()));
      Assert.Equal("{unknown macro 'double'}", Text(At((HostMacros)null, "(double: 5)").Render()));
    }
  }
}
