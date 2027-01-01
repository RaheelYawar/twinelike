using System;
using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Harlowe.Runtime.Saving;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// <c>(alert:)</c>, <c>(dialog:)</c>, <c>(confirm:)</c> and <c>(prompt:)</c>,
  /// which stop the story until the host gives the player's answer. The bench
  /// compares what they do with real Harlowe 3.3.9.
  /// </summary>
  public class DialogTests
  {
    private static HarloweStory Story(params string[] bodies)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      for (int i = 0; i < bodies.Length; i++)
        story.AddPassage(new HarlowePassage { Name = ((char)('a' + i)).ToString(), RawBody = bodies[i] });
      story.StartNode = story.GetPassage("a").Pid;
      return story;
    }

    private static StorySession At(OutputFeatures features, params string[] bodies) => new StorySession(Story(bodies), 1) { OutputFeatures = features };

    private static StorySession WithDialogs(params string[] bodies) => At(OutputFeatures.Dialogs | OutputFeatures.Controls, bodies);

    /// <summary>The text, with regions in square brackets, controls in round ones and errors in braces, then the dialog after a bar.</summary>
    private static string Show(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var e in page.Entries)
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Text: text.Append(e.Content); break;
          case BufferedRenderOutput.Kind.Link: text.Append('<').Append(e.Content).Append('>'); break;
          case BufferedRenderOutput.Kind.Error: text.Append('{').Append(e.Content).Append('}'); break;
          case BufferedRenderOutput.Kind.BeginInteractive: text.Append('['); break;
          case BufferedRenderOutput.Kind.EndInteractive: text.Append(']'); break;
          case BufferedRenderOutput.Kind.BeginControl: text.Append('(').Append(e.Control.Text); break;
          case BufferedRenderOutput.Kind.EndControl: text.Append(')'); break;
        }
      if (page.Dialog == null) return text.ToString();
      text.Append(" | ").Append(Show(page.Dialog.Message));
      if (page.Dialog.Field != null) text.Append(" (").Append(page.Dialog.Field.Text).Append(')');
      foreach (var button in page.Dialog.Buttons) text.Append(" [").Append(button.Label).Append(']');
      return text.ToString();
    }

    private static RenderResult Press(StorySession session, RenderResult page, int button = 0) => session.DispatchEvent(page.Dialog.Buttons[button].Id);

    private static List<string> Regions(RenderResult page)
    {
      var regions = new List<string>();
      foreach (var e in page.Entries) if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) regions.Add(e.Region.Id);
      return regions;
    }

    private static InputControl Control(RenderResult page)
    {
      foreach (var e in page.Entries) if (e.Control != null) return e.Control;
      return null;
    }

    private static string Value(StorySession session, string name) => session.TryGetVariable(name, out var value) ? value.ToHarloweString() : null;

    // ---------- what a host is given ----------

    [Fact]
    public void AnAlert_IsOverThePage_UntilItsButtonIsPressed()
    {
      var session = WithDialogs("one (alert: \"''Hello''\")two(print: 3)");
      var page = session.Render();
      Assert.Equal("one two | Hello [OK]", Show(page));
      Assert.Contains(page.Dialog.Message.Entries, e => e.Kind == BufferedRenderOutput.Kind.PushStyle && e.Style.Bold == true);
      Assert.Null(page.Dialog.Field);
      Assert.True(page.Dialog.Buttons[0].IsConfirm);
      Assert.False(page.InPlace);

      page = Press(session, page);
      Assert.Equal("one two3", Show(page));
      Assert.True(page.InPlace);
      Assert.Null(page.Depart);
    }

    [Theory]
    [InlineData("(confirm: \"q\")", " | q [OK] [Cancel]")]
    [InlineData("(confirm: \"q\", \"No\")", " | q [OK] [No]")]
    [InlineData("(confirm: \"q\", \"No\", \"Yes\")", " | q [Yes] [No]")]
    [InlineData("(confirm: \"q\", \"\", \"Yes\")", " | q [Yes]")]
    [InlineData("(prompt: \"q\", \"p\")", " | q (p) [OK] [Cancel]")]
    [InlineData("(prompt: [a (print: 1)], \"\", \"No\", \"Yes\")", " | a 1 () [Yes] [No]")]
    [InlineData("(dialog: \"q\", \"a\", \"b\", \"c\")", " | q [a] [b] [c]")]
    [InlineData("(alert: \"q\", \"<i>a</i> &amp; ''b''\")", " | q [a & ''b'']")]
    public void ADialog_HasItsMessageFieldAndButtons(string source, string shown)
      => Assert.Equal(shown, Show(WithDialogs(source).Render()));

    [Fact]
    public void TheConfirmButton_IsMarked()
    {
      Assert.True(WithDialogs("(confirm: \"q\")").Render().Dialog.Buttons[0].IsConfirm);
      Assert.False(WithDialogs("(confirm: \"q\")").Render().Dialog.Buttons[1].IsConfirm);
      // Enter does nothing in a (dialog:) with a choice.
      Assert.DoesNotContain(WithDialogs("(dialog: \"q\", \"a\", \"b\")").Render().Dialog.Buttons, b => b.IsConfirm);
    }

    [Fact]
    public void TheAnswer_IsTheMacrosValue()
    {
      foreach (var (source, button, shown) in new[]
      {
        ("<(print: (confirm: \"q\"))>", 0, "<true>"),
        ("<(print: (confirm: \"q\"))>", 1, "<false>"),
        ("<(print: \"a\" + (prompt: \"q\", \"p\") + \"b\")>", 0, "<apb>"),
        ("(dialog: bind $v, \"q\", \"a\", \"b\")<$v>", 1, "<b>"),
        ("(dialog: bind $v, \"q\")<$v>", 0, "<OK>"),
      })
      {
        var session = WithDialogs(source);
        Assert.Equal(shown, Show(Press(session, session.Render(), button)));
      }
    }

    [Fact]
    public void WhatsTypedInAPrompt_IsItsValue_UnlessItsCancelled()
    {
      var session = WithDialogs("<(prompt: \"q\", \"p\")>");
      var page = session.Render();
      Assert.Null(session.EnterText(page.Dialog.Field.Id, "typed"));
      Assert.Equal("<> | q (typed) [OK] [Cancel]", Show(session.DispatchEvent(null)));
      Assert.Equal("<typed>", Show(Press(session, page)));

      session = WithDialogs("<(prompt: \"q\", \"p\")>");
      page = session.Render();
      session.EnterText(page.Dialog.Field.Id, "typed");
      Assert.Equal("<p>", Show(Press(session, page, 1)));
    }

    [Fact]
    public void ALineBreakInAPromptsField_ComesOut()
    {
      var session = WithDialogs("<(prompt: \"q\", \"p\")>");
      var page = session.Render();
      page = session.EnterText(page.Dialog.Field.Id, "a\nb");
      Assert.Equal("ab", page.Dialog.Field.Text);
      Assert.Equal("<ab>", Show(Press(session, page)));
    }

    [Theory]
    [InlineData("(dialog: 2bind $v, \"q\")", "two-way")]
    [InlineData("(dialog: bind $v)", "message")]
    [InlineData("(alert: 2)", "string or a code hook")]
    [InlineData("(alert: \"q\", 2)", "string")]
    [InlineData("(alert: \"q\", \"a\", \"\")", "2nd link text")]
    [InlineData("(confirm: \"q\", \"a\", \"\")", "can't be blank")]
    [InlineData("(print: (prompt: \"q\", 2))", "string")]
    public void ABadCall_IsAnError(string source, string part)
    {
      var page = WithDialogs(source).Render();
      Assert.Null(page.Dialog);
      Assert.Contains(part, Show(page));
    }

    [Fact]
    public void AStoredAlert_ChecksItsValuesAtOnce_AndOpensWhereItsPrinted()
    {
      Assert.StartsWith("{", Show(WithDialogs("(set: $a to (alert: 2))").Render()));
      Assert.Equal("yz", Show(WithDialogs("(set: $a to (alert: \"q\"))yz").Render()));
      Assert.Equal("yz | q [OK]", Show(WithDialogs("(set: $a to (alert: \"q\"))y[$a]z").Render()));
    }

    [Fact]
    public void AnAttachedChanger_StylesTheMessage()
    {
      var message = WithDialogs("(text-style: \"italic\")(alert: \"q\")").Render().Dialog.Message;
      Assert.Contains(message.Entries, e => e.Kind == BufferedRenderOutput.Kind.PushStyle && e.Style.Italic == true);
      Assert.Equal(" | ''q'' [OK]", Show(WithDialogs("(verbatim:)(alert: \"''q''\")").Render()));
      Assert.Equal("z", Show(WithDialogs("(if: false)(alert: \"q\")z").Render()));
    }

    // ---------- while it's open ----------

    [Fact]
    public void NothingOnThePage_WorksUnderADialog()
    {
      var session = WithDialogs("(link: \"go\")[(set: $x to 1)](input: bind $t, \"=X=\")(live: 10ms)[(set: $n to it + 1)](alert: \"q\")");
      var page = session.Render();
      string shown = Show(page);
      Assert.Equal("[go]() | q [OK]", shown);
      Assert.Equal(shown, Show(session.DispatchEvent(Regions(page)[0])));
      Assert.Equal(shown, Show(session.EnterText(Control(page).Id, "typed")));
      Assert.Equal(shown, Show(session.DispatchEvent("nothing")));
      Assert.Null(session.Tick(1000));
      Assert.Null(Value(session, "x"));
      Assert.Equal("", Value(session, "t"));
      Assert.Null(Value(session, "n"));

      page = Press(session, page);
      Assert.Equal("[go]()", Show(page));
      session.Tick(16);
      session.Tick(16);
      Assert.Equal("1", Value(session, "n"));
      session.DispatchEvent(Regions(page)[0]);
      Assert.Equal("1", Value(session, "x"));
    }

    [Fact]
    public void AButton_WorksOnce()
    {
      var session = WithDialogs("(set: $n to 0)(alert: \"a\")(set: $n to it + 1)(alert: \"b\")(set: $n to it + 1)$n");
      var first = session.Render();
      var second = Press(session, first);
      Assert.Equal(" | b [OK]", Show(second));
      Assert.NotEqual(first.Dialog.Buttons[0].Id, second.Dialog.Buttons[0].Id);
      Assert.Equal(" | b [OK]", Show(Press(session, first)));
      var page = Press(session, second);
      Assert.Equal("2", Show(page));
      Assert.Equal("2", Show(Press(session, second)));
    }

    [Fact]
    public void WhatsInAMessage_Works()
    {
      var session = WithDialogs("(alert: [(link-repeat: \"more\")[(set: $n to it + 1)$n](input: 2bind $t, \"=X=\")])<$n $t>");
      var page = session.Render();
      Assert.Equal("< > | [more]() [OK]", Show(page));
      page = session.DispatchEvent(Regions(page.Dialog.Message)[0]);
      page = session.DispatchEvent(Regions(page.Dialog.Message)[0]);
      Assert.Equal("< > | [more]12() [OK]", Show(page));
      // Nothing but the field has changed, so there's nothing to draw.
      Assert.Null(session.EnterText(Control(page.Dialog.Message).Id, "typed"));
      Assert.Equal("< > | [more]12(typed) [OK]", Show(session.DispatchEvent(null)));
      Assert.Equal("<2 typed>", Show(Press(session, page)));
    }

    [Fact]
    public void ADialogFromADialog_ComesFirst()
    {
      var session = WithDialogs("(alert: [(link: \"more\")[(alert: \"inner\")after]])z");
      var page = session.Render();
      page = session.DispatchEvent(Regions(page.Dialog.Message)[0]);
      Assert.Equal("z | inner [OK]", Show(page));
      page = Press(session, page);
      Assert.Equal("z | after [OK]", Show(page));
      Assert.Equal("z", Show(Press(session, page)));
    }

    [Fact]
    public void ADialogThatOpensItself_Stops()
    {
      var session = WithDialogs("(set: $d to \"(alert: $d)x\")$d");
      var page = session.Render();
      Assert.Contains("infinite loop", Show(page));
      for (int i = 0; i < 16; i++) page = Press(session, page);
      Assert.Equal("x", Show(page));
    }

    [Fact]
    public void RenderingAgain_AsksAgain()
    {
      var session = WithDialogs("(set: $n to it + 1)(alert: \"a\")(alert: \"b\")$n");
      Press(session, session.Render());
      var page = session.Render();
      Assert.Equal(" | a [OK]", Show(page));
      Assert.Equal("1", Show(Press(session, Press(session, page))));
    }

    [Fact]
    public void AHostWithoutDialogs_GetsThemAsPages()
    {
      var session = At(OutputFeatures.None, "x(if: (confirm: \"Sure?\", \"No\", \"Yes\"))[a](else:)[b]");
      var page = session.Render();
      Assert.Null(page.Dialog);
      Assert.Equal("Sure?\n[Yes] [No]", Show(page));
      Assert.Equal("Sure?\nYes No", page.Text);
      Assert.Equal("xb", Show(session.DispatchEvent(Regions(page)[1])));

      session = At(OutputFeatures.None, "x(prompt: \"Name?\", \"Al\")");
      page = session.Render();
      Assert.Equal("xAl", Show(session.DispatchEvent(Regions(page)[0])));

      session = At(OutputFeatures.Controls, "x(prompt: \"Name?\", \"Al\")");
      page = session.Render();
      Assert.Equal("Name?\n(Al)\n[OK] [Cancel]", Show(page));
      Assert.Null(session.EnterText(Control(page).Id, "Bo"));
      Assert.Equal("xBo", Show(session.DispatchEvent(Regions(page)[0])));
    }

    [Fact]
    public void APageUnderADialog_ShowsNoErrors()
    {
      Assert.Equal("a b | q (1) [OK] [Cancel]", Show(WithDialogs("a (print: 1 + (num: (prompt: \"q\", \"1\")) * 2)(print: $x's 1st)b").Render()));
      // One that was there before it opened stays.
      string shown = Show(WithDialogs("(num: \"x\")a(alert: \"q\")").Render());
      Assert.StartsWith("{", shown);
      Assert.EndsWith("}a | q [OK]", shown);
    }

    // ---------- the turn goes on ----------

    [Fact]
    public void TheTurn_ComesOutTheSame_HoweverOftenItsAsked()
    {
      const string body = "(set: $r to (random: 1, 1000000), $a to (a: 1))(set: $a to it + (a: 2))$r |h>[x](click: ?h)[(append: ?h)[y]](link-repeat: \"ask\")[(alert: \"q\")]";
      var session = WithDialogs(body);
      var page = session.Render();
      page = session.DispatchEvent(Regions(page)[0]);
      string before = Show(page);
      for (int i = 0; i < 5; i++)
      {
        page = session.DispatchEvent(Regions(page)[Regions(page).Count - 1]);
        page = Press(session, page);
        Assert.Equal(before, Show(page));
      }
      Assert.Equal("1,2", Value(session, "a"));
    }

    [Fact]
    public void AGotoAfterAnAnswer_IsATurn_AndUndoAsksAgain()
    {
      var session = WithDialogs("a", "b(alert: \"q\")(goto: \"c\")", "c (print: turns)(print: (history:))");
      session.Render();
      var page = Press(session, session.Goto("b"));
      Assert.Equal("c 3a,b", Show(page));
      Assert.Equal("c", page.PassageName);
      Assert.False(page.InPlace);
      Assert.NotNull(page.Arrive);
      Assert.True(session.Undo());
      Assert.Equal("b | q [OK]", Show(session.Render()));
    }

    [Fact]
    public void ARedirectAfterAnAnswer_StaysInTheTurn()
    {
      var session = WithDialogs("a", "b(alert: \"q\")(redirect: \"c\")", "c (print: turns)");
      session.Render();
      var page = Press(session, session.Goto("b"));
      Assert.Equal("c 2", Show(page));
      Assert.False(page.InPlace);
    }

    [Fact]
    public void ADialogOnTheWayToAnotherPassage_IsOverIt()
    {
      var session = WithDialogs("(goto: \"b\")", "b(alert: \"q\")(link: \"on\")[(goto: \"c\")]", "c(alert: \"r\")(print: turns)");
      var page = session.Render();
      Assert.Equal("b | q [OK]", Show(page));
      Assert.Equal("b", page.PassageName);
      page = Press(session, page);
      Assert.Equal("b[on]", Show(page));
      Assert.True(page.InPlace);
      page = session.DispatchEvent(Regions(page)[0]);
      Assert.Equal("c | r [OK]", Show(page));
      Assert.False(page.InPlace);
      Assert.NotNull(page.Arrive);
      page = Press(session, page);
      Assert.Equal("c2", Show(page));
      Assert.True(page.InPlace);
    }

    [Fact]
    public void UndoAndGoto_CloseADialog()
    {
      var session = WithDialogs("a", "(set: $x to 1)b(alert: \"q\")(set: $x to 2)", "c$x");
      session.Render();
      session.Goto("b");
      Assert.True(session.Undo());
      Assert.Equal("a", Show(session.Render()));
      Assert.True(session.Redo());
      Assert.Equal("b | q [OK]", Show(session.Render()));
      Assert.Equal("c1", Show(session.Goto("c")));
    }

    [Theory]
    [InlineData("(undo:)", "a")]
    [InlineData("(restart:)", "a")]
    [InlineData("(load-game: \"s\")", "a")]
    public void AnAnswer_CanMoveTheStory(string command, string shown)
    {
      var session = WithDialogs("a", "b(alert: \"q\")" + command + "x");
      session.Render();
      Assert.True(session.SaveGame("s"));
      var page = Press(session, session.Goto("b"));
      Assert.Equal(shown, Show(page));
      Assert.Equal("a", page.PassageName);
      Assert.Equal(command == "(restart:)", page.Restarted);
      Assert.False(page.InPlace);
    }

    [Theory]
    [InlineData("(redirect: \"c\")", "slideleft", "fade")]
    [InlineData("(undo:)", "slideleft", "fade")]
    [InlineData("(restart:)", "instant", "dissolve")]
    [InlineData("(load-game: \"s\")", "instant", "dissolve")]
    public void MovingOnAfterAnAnswer_LeavesThePageTheDialogShowed(string command, string depart, string arrive)
    {
      var session = WithDialogs("a", "b(alert: \"q\")" + (arrive == "fade" ? "(t8n-depart: \"slide-left\")+(t8n-arrive: \"fade\")" : "") + command, "c");
      session.Render();
      Assert.True(session.SaveGame("s"));
      var page = Press(session, session.Goto("b"));
      Assert.Equal(depart, page.Depart.Name);
      Assert.Equal(arrive, page.Arrive.Name);
    }

    [Fact]
    public void AnUndoLinkInADialog_Undoes()
    {
      var session = WithDialogs("a", "b(alert: [(link-undo: \"back\")])");
      session.Render();
      var page = session.Goto("b");
      page = session.DispatchEvent(Regions(page.Dialog.Message)[0]);
      Assert.Equal("a", Show(page));
      Assert.Null(page.Depart);
      Assert.False(page.InPlace);
    }

    [Fact]
    public void AnUndoLinkInADialog_GivesWayOnceNothingCanBeUndone()
    {
      var session = WithDialogs("a", "(link-undo: \"out\", \"none\")(alert: [(link-undo: \"back\", \"''no''\")(link: \"forget\")[(forget-undos: 1)]])");
      session.Render();
      var page = session.Goto("b");
      Assert.Equal("[out] | [back][forget] [OK]", Show(page));
      page = session.DispatchEvent(Regions(page.Dialog.Message)[1]);
      Assert.Equal("none | no [OK]", Show(page));
      Assert.Equal("none", Show(Press(session, page)));
    }

    [Fact]
    public void ForgettingUndos_IsTakenBackAndDoneAgain()
    {
      var session = WithDialogs("a", "b", "(forget-undos: 1)(alert: \"q\")(alert: \"r\")(print: turns)");
      session.Render();
      session.Goto("b");
      var page = Press(session, Press(session, session.Goto("c")));
      Assert.Equal("3", Show(page));
      Assert.True(session.Undo());
      Assert.Equal("b", Show(session.Render()));
      Assert.False(session.Undo());
    }

    [Fact]
    public void ASaveMadeUnderADialog_AsksAgain()
    {
      var session = WithDialogs("(set: $x to it + 1)(alert: \"q\")(alert: \"r\")$x");
      Assert.Equal(" | r [OK]", Show(Press(session, session.Render())));
      string save = session.SaveGameToString();
      var loaded = WithDialogs("(set: $x to it + 1)(alert: \"q\")(alert: \"r\")$x");
      Assert.True(loaded.LoadGameFromString(save));
      var page = loaded.Render();
      Assert.Equal(" | q [OK]", Show(page));
      Assert.Equal("1", Show(Press(loaded, Press(loaded, page))));
    }

    [Fact]
    public void Time_GoesOnUnderADialog()
    {
      var session = WithDialogs("(after: 2s)[late](alert: \"q\")z");
      var page = session.Render();
      for (int i = 0; i < 10; i++) Assert.Null(session.Tick(300));
      Assert.Equal("z", Show(Press(session, page)));
      Assert.Equal("latez", Show(session.Tick(16)));
    }

    [Fact]
    public void ATimedHook_CanAsk_AndTheOthersDueGoOn()
    {
      var session = WithDialogs("(live: 1s)[(set: $a to it + 1)(if: $a is 2)[(alert: \"q\")]$a](live: 1s)[(set: $b to it + 1)$b]");
      session.Render();
      Assert.Null(session.Tick(16));
      Assert.Equal("11", Show(session.Tick(1000)));
      var page = session.Tick(1000);
      Assert.Equal("1 | q [OK]", Show(page));
      Assert.Null(session.Tick(5000));
      Assert.Equal("22", Show(Press(session, page)));
      Assert.Null(session.Tick(500));
      Assert.Equal("33", Show(session.Tick(500)));
    }

    [Fact]
    public void CustomMacrosAndLambdas_CanAsk()
    {
      var session = WithDialogs("(set: $ask to (macro: str-type _q, [(output-data: (prompt: _q, \"p\"))]))<($ask: \"q\")>");
      Assert.Equal("<p>", Show(Press(session, session.Render())));
      session = WithDialogs("(print: (altered: via (prompt: it, \"p\") + it, \"a\", \"b\"))");
      var page = Press(session, session.Render());
      Assert.Equal(" | b (p) [OK] [Cancel]", Show(page));
      Assert.Equal("pa,pb", Show(Press(session, page)));
    }

    [Fact]
    public void ALambdaThatRunsWithEveryChange_CantAsk()
    {
      var page = WithDialogs("|h>[x](enchant: ?h, via (text-style: (prompt: \"q\", \"bold\")))").Render();
      Assert.Null(page.Dialog);
      Assert.Contains("can't use a dialog macro", Show(page));
    }

    [Fact]
    public void ATimedHookThatAsks_IsStillTheSameHookAfterwards()
    {
      var session = WithDialogs("(after: 1s)[(set: $a to it + 1)(alert: \"q\")A$a](live: 500ms)[(set: $b to it + 1)B$b]");
      session.Render();
      session.Tick(16);
      session.Tick(400);
      session.Tick(200);
      var page = Press(session, session.Tick(600));
      Assert.Equal("A1B2", Show(page));
      Assert.Equal("A1B3", Show(session.Tick(1000)));
    }

    [Fact]
    public void AStoppedHookThatAsks_LeavesTheOthersTimersAlone()
    {
      var session = WithDialogs("(live: 1s)[(stop:)(alert: \"q\")A](live: 2s)[(set: $b to it + 1)B$b]");
      session.Render();
      session.Tick(16);
      session.Tick(500);
      var page = Press(session, session.Tick(500));
      Assert.Equal("A", Show(page));
      Assert.Null(session.Tick(900));
      Assert.Equal("AB1", Show(session.Tick(100)));
    }

    [Fact]
    public void SettingTwoVariables_WaitsForADialogTheFirstOpens()
    {
      var session = WithDialogs("(set: $a to 0, $b to 0, $c to 0)(meter: bind $a, 10, \"=X=\", \"(if: $a is 1)[(alert: 'q')]$a\")(set: $a to 1, $b to 99)(unpack: (a: 5, 1) into (a: $c, $a))$b$c");
      var page = session.Render();
      for (int i = 0; i < 2; i++)
      {
        Assert.NotNull(page.Dialog);
        Assert.True(session.TryGetVariable(i == 0 ? "b" : "c", out var waiting));
        Assert.Equal(0, waiting.AsNumber);
        page = Press(session, page);
      }
      Assert.EndsWith("995", Show(page));
    }

    [Fact]
    public void ADropdownWhoseOptionAsks_ShowsOnceItsAnswered()
    {
      var session = WithDialogs("x(dropdown: bind $v, \"(alert: 'q')a\", \"b\")y");
      var page = session.Render();
      Assert.Equal("xy | q [OK]", Show(page));
      page = Press(session, page);
      var dropdown = page.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.BeginControl).Control;
      Assert.Equal(new[] { "a", "b" }, dropdown.Options);
    }

    [Theory]
    [InlineData("a\\nb")]
    [InlineData("a\nb")]
    public void APromptsText_IsOneLine(string text)
    {
      var session = WithDialogs("<(prompt: \"q\", \"" + text + "\")>");
      var page = session.Render();
      Assert.Equal("ab", page.Dialog.Field.Text);
      Assert.Equal("<ab>", Show(Press(session, page)));
    }

    // ---------- the game's side ----------

    [Fact]
    public void TheGamesMacros_RunOnce_AndKeepWhatTheyGave()
    {
      int gold = 0, effects = 0;
      var macros = new HostMacros();
      macros.AddValue("gold", "", call => HarloweValue.OfArray(new List<HarloweValue> { HarloweValue.OfNumber(++gold) }));
      macros.AddCommand("effect", "", call => { call.SetVariable("seen", HarloweValue.OfNumber(++effects * 10)); });
      var session = WithDialogs("(set: $g to (gold:))(effect:)(set: $g's 1st to it + 5)(alert: \"q\")$g $seen (alert: \"r\")(effect:)(gold:) $seen");
      session.HostMacros = macros;
      var page = Press(session, Press(session, session.Render()));
      Assert.Equal("6 10 2 20", Show(page));
      Assert.Equal(2, gold);
      Assert.Equal(2, effects);
    }

    [Fact]
    public void AGameMacroThatThrows_AfterAnAnswer_TakesTheTurnBack()
    {
      bool fails = true;
      var macros = new HostMacros();
      macros.AddCommand("risky", "", call => { if (fails) throw new InvalidOperationException("no"); });
      var session = WithDialogs("a", "(set: $x to it + 1)(alert: \"q\")(risky:)$x");
      session.HostMacros = macros;
      session.Render();
      var page = session.Goto("b");
      Assert.Throws<InvalidOperationException>(() => Press(session, page));
      fails = false;
      page = session.Render();
      Assert.Equal(" | q [OK]", Show(page));
      Assert.Equal("1", Show(Press(session, page)));
    }

    [Theory]
    [InlineData("(sfx:)$hp", "clang5HP5")]
    [InlineData("(print: (dm-names: (saved-games:))'s length)$hp", "05HP5")]
    public void AGameMacroThatSetsAMetersVariable_RunsOnce(string label, string shown)
    {
      int hurt = 0;
      var macros = new HostMacros();
      macros.AddCommand("hurt", "", call => { hurt++; call.SetVariable("hp", HarloweValue.OfNumber(5)); });
      macros.AddValue("sfx", "", call => HarloweValue.OfString("clang"));
      var session = WithDialogs("(set: $hp to 10)(meter: bind $hp, 10, \"=X=\", \"" + label + "\")(hurt:)(alert: \"q\")HP$hp");
      session.HostMacros = macros;
      var page = Press(session, session.Render());
      Assert.Equal("(" + shown.Replace("HP", ")HP"), Show(page));
      Assert.Equal(1, hurt);
    }

    [Theory]
    [InlineData("(alert: \"q\")(risky:)", false)]
    [InlineData("(alert: [(link: \"boom\")[(risky:)]])", true)]
    public void AGameMacroThatThrows_LeavesTheIdsSpent(string ask, bool inMessage)
    {
      var macros = new HostMacros();
      macros.AddCommand("risky", "", (Action<MacroCall>)(call => throw new InvalidOperationException("no")));
      var session = WithDialogs("(link: \"p\")[1]" + ask, "(link: \"x\")[1](link: \"y\")[2]");
      session.HostMacros = macros;
      var page = session.Render();
      var given = Regions(page);
      given.AddRange(Regions(page.Dialog.Message));
      given.Add(page.Dialog.Buttons[0].Id);
      string used = inMessage ? Regions(page.Dialog.Message)[0] : page.Dialog.Buttons[0].Id;
      Assert.Throws<InvalidOperationException>(() => session.DispatchEvent(used));
      foreach (string id in Regions(session.Goto("b"))) Assert.DoesNotContain(id, given);
    }

    [Theory]
    [InlineData("delete", 0, false)]
    [InlineData("delete", 1, true)]
    [InlineData("no", 0, true)]
    public void ASaveThatCantLoad_CanBeDeleted(string typed, int button, bool stays)
    {
      var storage = new InMemorySaveStorage();
      var old = new StorySession(Story("a", "b", "c"), 1, storage);
      old.Render();
      old.Goto("c");
      Assert.True(old.SaveGame("s"));

      var session = new StorySession(Story("x(load-game: \"s\")y", "b"), 1, storage) { OutputFeatures = OutputFeatures.Dialogs };
      var page = session.Render();
      Assert.Equal("xy", page.Text);
      Assert.Contains(session.LastLoadError, page.Dialog.Message.Text);
      Assert.Contains("Type 'delete'", page.Dialog.Message.Text);
      session.EnterText(page.Dialog.Field.Id, typed);
      Assert.Equal("xy", Show(Press(session, page, button)));
      Assert.Equal(stays, session.SavedGames().ContainsKey("s"));
    }

    private sealed class CountingStorage : ISaveStorage
    {
      private readonly InMemorySaveStorage _inner = new InMemorySaveStorage();
      public int Saves;

      public bool TryWrite(string key, string blob, string filename)
      {
        Saves++;
        return _inner.TryWrite(key, blob, filename);
      }

      public bool TryRead(string key, out string blob) => _inner.TryRead(key, out blob);
      public bool TryDelete(string key) => _inner.TryDelete(key);
      public IEnumerable<SavedGameInfo> Enumerate() => _inner.Enumerate();
    }

    [Fact]
    public void ASaveByTheStory_IsMadeOnce()
    {
      var storage = new CountingStorage();
      var session = new StorySession(Story("(print: (save-game: \"s\"))(alert: \"q\")(alert: \"r\")(print: (saved-games:) contains \"s\")"), 1, storage) { OutputFeatures = OutputFeatures.Dialogs };
      Assert.Equal("truetrue", Show(Press(session, Press(session, session.Render()))));
      Assert.Equal(1, storage.Saves);
    }

    [Fact]
    public void ASettingTheHostChangesUnderADialog_OnlyAppliesToWhatComesAfterTheAnswer()
    {
      var session = WithDialogs("(mock-turns: 7)(alert: \"q\")(print: turns)(alert: \"r\")(mock-turns: 9)(link: \"go\")[(print: turns)(mock-turns: 9)]");
      session.DebugMode = true;
      var page = session.Render();
      session.DebugMode = false;
      page = Press(session, page);
      Assert.Equal("8 | r [OK]", Show(page));
      page = Press(session, page);
      Assert.StartsWith("8{", Show(page));
      session.DebugMode = true;
      page = session.DispatchEvent(Regions(page)[0]);
      Assert.EndsWith("}8", Show(page));
    }

    [Fact]
    public void ASettingTheHostChangesUnderADialog_LeavesARedirectsPageAlone()
    {
      var session = WithDialogs("(link: \"go\")[(redirect: \"b\")]", "(mock-turns: 5)(alert: \"q\")(print: turns)");
      session.DebugMode = true;
      var page = session.Render();
      page = session.DispatchEvent(Regions(page)[0]);
      session.DebugMode = false;
      Assert.Equal("6", Show(Press(session, page)));
    }

    [Fact]
    public void ADepthLimitTheHostChangesUnderADialog_LeavesTheRestOfThePageAlone()
    {
      var session = WithDialogs("(display: \"b\")(alert: \"q\")(display: \"b\")", "(display: \"c\")", "c");
      var page = session.Render();
      session.MaxDisplayDepth = 1;
      Assert.StartsWith("c{", Show(Press(session, page)));
    }
  }
}
