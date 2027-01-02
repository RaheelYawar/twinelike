using Harlowe;
using Harlowe.Runtime;
using Xunit;
using Kind = Harlowe.Runtime.BufferedRenderOutput.Kind;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(link-fullscreen:)</c> and <c>(checkbox-fullscreen:)</c>, which ask the
  /// host for the change and follow what it says.
  /// </summary>
  public class FullscreenMacroTests
  {
    private const string Link = "(link-fullscreen: \"Full\", \"Window\", \"None\")";
    private const string Checkbox = "(checkbox-fullscreen: \"Full\")";

    private static StorySession Session(string body, FullscreenState state = FullscreenState.Windowed, OutputFeatures features = OutputFeatures.Controls | OutputFeatures.Dialogs)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "Start", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" + Link });
      story.StartNode = story.GetPassage("Start").Pid;
      var session = new StorySession(story) { OutputFeatures = features };
      Assert.Null(session.SetFullscreen(state));
      return session;
    }

    private static string RegionIn(RenderResult page)
    {
      var entry = page.Entries.Find(e => e.Kind == Kind.BeginInteractive);
      return entry?.Region.Id;
    }

    private static InputControl ControlIn(RenderResult page) => page.Entries.Find(e => e.Kind == Kind.BeginControl)?.Control;

    [Theory]
    [InlineData(FullscreenState.Windowed, "Full", true)]
    [InlineData(FullscreenState.Fullscreen, "Window", true)]
    [InlineData(FullscreenState.Unavailable, "None", false)]
    public void TheLink_ShowsHowTheWindowIs(FullscreenState state, string text, bool isLink)
    {
      var page = Session(Link, state).Render();
      Assert.Equal(text, page.Text);
      Assert.Equal(isLink, RegionIn(page) != null);
    }

    [Fact]
    public void WithoutWordFromTheHost_ThereIsNoLink()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "Start", RawBody = "x(link-fullscreen: \"Full\", \"Window\")" });
      story.StartNode = story.GetPassage("Start").Pid;
      var session = new StorySession(story);
      Assert.Equal(FullscreenState.Unavailable, session.Fullscreen);
      Assert.Equal("x", session.Render().Text);
    }

    [Fact]
    public void AClick_AsksTheHost_AndChangesNothingYet()
    {
      var session = Session(Link);
      var page = session.Render();
      Assert.False(page.TogglesFullscreen);
      var clicked = session.DispatchEvent(RegionIn(page));
      Assert.True(clicked.TogglesFullscreen);
      Assert.Equal("Full", clicked.Text);

      var changed = session.SetFullscreen(FullscreenState.Fullscreen);
      Assert.Equal("Window", changed.Text);
      Assert.False(changed.TogglesFullscreen);
      Assert.True(changed.InPlace);
      Assert.True(session.DispatchEvent(RegionIn(changed)).TogglesFullscreen);
    }

    [Fact]
    public void ALinkThatCannotWork_ComesBackWhenItCan()
    {
      var session = Session(Link);
      session.Render();
      Assert.Null(RegionIn(session.SetFullscreen(FullscreenState.Unavailable)));
      var back = session.SetFullscreen(FullscreenState.Windowed);
      Assert.Equal("Full", back.Text);
      Assert.True(session.DispatchEvent(RegionIn(back)).TogglesFullscreen);
    }

    [Fact]
    public void TheLabel_RendersAgainAtEachChange()
    {
      var session = Session("(set: $n to 0)(link-fullscreen: \"(set: $n to it + 1)a$n\", \"(set: $n to it + 1)b$n\")");
      Assert.Equal("a1", session.Render().Text);
      Assert.Equal("b2", session.SetFullscreen(FullscreenState.Fullscreen).Text);
      Assert.Equal("a3", session.SetFullscreen(FullscreenState.Windowed).Text);
    }

    [Fact]
    public void NothingToChange_GivesNoPage()
    {
      var session = Session("x");
      session.Render();
      Assert.Null(session.SetFullscreen(FullscreenState.Fullscreen));
      Assert.Equal(FullscreenState.Fullscreen, session.Fullscreen);
      Assert.Equal("BWindow", session.Goto("b").Text);
      Assert.Null(session.SetFullscreen(FullscreenState.Fullscreen));
    }

    [Fact]
    public void EachPassOfALoop_HasItsOwnLink()
    {
      var session = Session("(for: each _i, 1, 2)(link-fullscreen: \"a\", \"b\")");
      Assert.Equal("aa", session.Render().Text);
      Assert.Equal("bb", session.SetFullscreen(FullscreenState.Fullscreen).Text);
    }

    [Fact]
    public void TheCheckbox_IsTickedWhenTheGameFillsTheScreen()
    {
      var session = Session(Checkbox);
      var control = ControlIn(session.Render());
      Assert.Equal(InputControlKind.Checkbox, control.Kind);
      Assert.False(control.IsChecked);
      Assert.False(control.IsDisabled);

      var asked = session.SetChecked(control.Id, true);
      Assert.True(asked.TogglesFullscreen);
      Assert.False(ControlIn(asked).IsChecked);

      var changed = ControlIn(session.SetFullscreen(FullscreenState.Fullscreen));
      Assert.Equal(control.Id, changed.Id);
      Assert.True(changed.IsChecked);
      Assert.False(session.SetChecked(control.Id, true).TogglesFullscreen);
      Assert.True(session.SetChecked(control.Id, false).TogglesFullscreen);
    }

    [Fact]
    public void ACheckboxThatCannotWork_IsDisabled()
    {
      var session = Session(Checkbox, FullscreenState.Unavailable);
      var page = session.Render();
      var control = ControlIn(page);
      Assert.True(control.IsDisabled);
      Assert.False(session.SetChecked(control.Id, true).TogglesFullscreen);
      var html = new BufferedRenderOutput();
      page.ReplayTo(new HtmlRenderOutput(html));
      Assert.Contains(" disabled>", html.Text);
    }

    [Theory]
    [InlineData(FullscreenState.Windowed, "[ ] Full", true)]
    [InlineData(FullscreenState.Fullscreen, "[x] Full", true)]
    [InlineData(FullscreenState.Unavailable, "[ ] Full", false)]
    public void AHostWithoutControls_GetsARegion_WhenItCanBeUsed(FullscreenState state, string text, bool isRegion)
    {
      var session = Session(Checkbox, state, OutputFeatures.None);
      var page = session.Render();
      Assert.Equal(text, string.Concat(page.Entries.ConvertAll(e => e.Kind == Kind.Text ? e.Content : string.Empty)));
      Assert.Equal(isRegion, RegionIn(page) != null);
      if (isRegion) Assert.True(session.DispatchEvent(RegionIn(page)).TogglesFullscreen);
    }

    [Fact]
    public void AChangeUnderADialog_ShowsOnceItIsAnswered()
    {
      var session = Session(Link + "(alert: \"hi\")" + Link);
      var asked = session.Render();
      Assert.Equal("Full", asked.Text);
      Assert.Null(session.SetFullscreen(FullscreenState.Fullscreen));
      var answered = session.DispatchEvent(asked.Dialog.Buttons[0].Id);
      Assert.Equal("WindowWindow", answered.Text);
    }

    [Fact]
    public void AClickBeforeADialog_IsNotAskedForAgain()
    {
      var session = Session(Link + "(link: \"ask\")[(alert: \"hi\")z]");
      var page = session.Render();
      Assert.True(session.DispatchEvent(RegionIn(page)).TogglesFullscreen);
      session.SetFullscreen(FullscreenState.Fullscreen);
      var ask = page.Entries.FindLast(e => e.Kind == Kind.BeginInteractive).Region.Id;
      var asked = session.DispatchEvent(ask);
      Assert.False(asked.TogglesFullscreen);
      var answered = session.DispatchEvent(asked.Dialog.Buttons[0].Id);
      Assert.False(answered.TogglesFullscreen);
      Assert.Equal("Windowz", answered.Text);
    }

    [Fact]
    public void ALinkInADialog_AsksToo()
    {
      var session = Session("(dialog: \"" + Link.Replace("\"", "'") + "\", \"OK\")x");
      var asked = session.Render();
      var clicked = session.DispatchEvent(RegionIn(asked.Dialog.Message));
      Assert.True(clicked.TogglesFullscreen);
      Assert.NotNull(clicked.Dialog);
      Assert.False(session.DispatchEvent(clicked.Dialog.Buttons[0].Id).TogglesFullscreen);
    }

    [Theory]
    [InlineData("(link-fullscreen: \"\", \"b\")", "Links can't have empty strings for their displayed text.")]
    [InlineData("(link-fullscreen: 1, \"b\")", "The (link-fullscreen:) macro's 1st value is the number 1, but should be a string.")]
    [InlineData("(checkbox-fullscreen: 1)", "The (checkbox-fullscreen:) macro's 1st value is the number 1, but should be a string.")]
    public void OtherValues_AreErrors(string body, string message)
      => Assert.Equal(message, Session(body).Render().Entries[0].Content);
  }
}
