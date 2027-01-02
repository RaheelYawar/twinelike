using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(action:)</c>, the double-click macros, <c>(link-reveal-goto:)</c> and the
  /// URL macros. What's expected was measured on 3.3.9, unless a test says otherwise.
  /// </summary>
  public class LinkActionTests
  {
    private static StorySession Session(string body, string next = "next", OutputFeatures features = OutputFeatures.None)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = next });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42) { OutputFeatures = features };
    }

    private static InteractiveRegion Region(RenderResult page)
    {
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) return entry.Region;
      return null;
    }

    private static InteractionKind? LinkAction(RenderResult page)
    {
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle && entry.Style.LinkAction != null) return entry.Style.LinkAction;
      return null;
    }

    private static string Error(RenderResult page)
    {
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    private static RenderResult Use(StorySession session) => session.DispatchEvent(Region(session.Render()).Id);

    [Theory]
    [InlineData("(link: \"x\", (action: \"mouseover\"))[y]", InteractionKind.MouseOver)]
    [InlineData("(link: \"x\", (action: \"Mouse-Out\"))[y]", InteractionKind.MouseOut)]
    [InlineData("(link-repeat: \"x\", (action: \"double_click\"))[y]", InteractionKind.DoubleClick)]
    [InlineData("(link: \"x\", (action: \"click\"))[y]", InteractionKind.Click)]
    [InlineData("(link: \"x\", (action: \"mouseout\") + (action: \"mouseover\"))[y]", InteractionKind.MouseOver)]
    [InlineData("x(click: \"x\", (action: \"doubleclick\"))[y]", InteractionKind.DoubleClick)]
    [InlineData("x(mouseover: \"x\", (action: \"click\"))[y]", InteractionKind.Click)]
    [InlineData("x(doubleclick-replace: \"x\")[y]", InteractionKind.DoubleClick)]
    [InlineData("x(doubleclick-append: \"x\")[y]", InteractionKind.DoubleClick)]
    [InlineData("x(doubleclick-prepend: \"x\")[y]", InteractionKind.DoubleClick)]
    [InlineData("x(doubleclick-goto: \"x\", \"b\")", InteractionKind.DoubleClick)]
    public void ARegion_SaysWhatFiresIt(string source, InteractionKind kind)
    {
      var page = Session(source).Render();
      Assert.Null(Error(page));
      Assert.Equal(kind, Region(page).Kind);
      Assert.Null(LinkAction(page));
    }

    [Theory]
    [InlineData("(action: \"mouseover\")[[x->b]]", InteractionKind.MouseOver)]
    [InlineData("(action: \"doubleclick\")(link-goto: \"x\", \"b\")", InteractionKind.DoubleClick)]
    [InlineData("(action: \"mouseout\")(cycling-link: \"x\", \"y\")", InteractionKind.MouseOut)]
    [InlineData("(action: \"mouseover\")(link-show: \"x\", ?h)|h)[y]", InteractionKind.MouseOver)]
    [InlineData("(enchant: ?link, (action: \"mouseover\"))(link: \"x\")[y]", null)]
    [InlineData("(action: \"mouseover\")[[[x->b]]]", null)]
    [InlineData("(action: \"mouseover\")(link: \"x\")[y]", null)]
    [InlineData("(action: \"mouseover\")(print: \"[[x->b]]\")", null)]
    [InlineData("(action: \"mouseover\")(checkbox: bind $v, \"x\")", null)]
    public void OnALinkCommand_TheLayerSaysWhatElseWorks(string source, InteractionKind? kind)
    {
      var page = Session(source).Render();
      Assert.Equal(kind, LinkAction(page));
      var region = Region(page);
      if (region != null) Assert.Equal(InteractionKind.Click, region.Kind);
    }

    [Fact]
    public void AnUnknownAction_IsAnErrorAndLeavesTheHook()
    {
      var page = Session("(action: \"tap\")[x]").Render();
      Assert.Contains("requires \"click\", \"doubleclick\"", Error(page));
      Assert.Contains("x", page.Text);
      Assert.NotNull(Error(Session("(action: 2)[x]").Render()));
      Assert.NotNull(Error(Session("x(doubleclick: \"x\")[y]").Render()));
    }

    [Fact]
    public void AnAction_IsStoredAndComparedByName()
    {
      var page = Session("(print: (action: \"mouse-over\") is (action: \"MouseOver\"))(print: (action: \"click\") is (action: \"mouseout\"))(set: $a to (action: \"Double-Click\"))(verbatim-source: $a)").Render();
      Assert.Equal("truefalse(action:\"doubleclick\")", page.Text);
    }

    [Theory]
    [InlineData("(link-reveal-goto: \"go\", \"b\")[(set: $x to 4)]", "4, 2")]
    [InlineData("(set: $p to \"b\")(link-reveal-goto: \"''go''\", \"$p\")[(set: $x to 4)]", "4, 2")]
    [InlineData("(link-reveal-goto: \"b\", (text-style: \"bold\"))[(set: $x to 5)]", "5, 2")]
    [InlineData("(link-reveal-goto: \"go\", \"b\") + (for: each _i, 1, 2, 3)[(set: $x to it + _i)]", "6, 2")]
    [InlineData("(link-reveal-goto: \"go\", \"b\")[(set: $x to 1)(print: 1 + \"a\")(set: $x to 2)]", "2, 2")]
    [InlineData("(if: false) + (link-reveal-goto: \"go\", \"b\")[(set: $x to 4)]", "0, 2")]
    public void ALinkRevealGoto_RunsItsHookAndThenGoes(string source, string shown)
    {
      var page = Use(Session(source, "$x, (print: turns)"));
      Assert.Equal("b", page.PassageName);
      Assert.Equal(shown, page.Text);
      Assert.False(page.InPlace);
      Assert.Equal("dissolve", page.Arrive.Name);
    }

    [Fact]
    public void ItsHook_CanMoveTheStoryItself()
    {
      Assert.Equal("test", Use(Session("(link-reveal-goto: \"go\", \"b\")[(goto: \"test\")]")).PassageName);
    }

    [Fact]
    public void ItsTransitions_PlayWhenItGoes()
    {
      var page = Use(Session("(link-reveal-goto: \"go\", \"b\") + (t8n-depart: \"fade\") + (t8n-arrive: \"zoom\") + (t8n-time: 2s)[y]"));
      Assert.Equal("fade", page.Depart.Name);
      Assert.Equal("zoom", page.Arrive.Name);
      Assert.Equal(2000, page.Arrive.Time);
    }

    [Fact]
    public void AMissingPassage_IsABrokenLink()
    {
      var page = Session("(link-reveal-goto: \"go\", \"nowhere\")[y]").Render();
      Assert.Null(Region(page));
      Assert.Contains("nowhere", Error(page));
      Assert.Equal("go", page.Text);
    }

    [Theory]
    [InlineData("(link-reveal-goto: \"\")[y]")]
    [InlineData("(link-reveal-goto: \"go\", 2)[y]")]
    [InlineData("(link-reveal-goto: \"go\", (bg: red), (bg: red))[y]")]
    [InlineData("(link-reveal-goto: \"go\", \"b\", (append: ?a))[y]")]
    [InlineData("(link-reveal-goto: \"go\", \"b\")")]
    public void ItsMistakes_AreErrors(string source)
    {
      var page = Session(source).Render();
      Assert.NotNull(Error(page));
      Assert.Null(Region(page));
    }

    [Fact]
    public void ADialogInItsHook_IsAnsweredFirst()
    {
      var session = Session("(link-reveal-goto: \"go\", \"b\")[(set: $x to (confirm: \"sure?\"))]", "(print: $x)", OutputFeatures.Dialogs);
      var page = Use(session);
      Assert.Equal("test", page.PassageName);
      // The link has been used, so it's only text under the dialog.
      Assert.Equal("go", page.Text);
      Assert.Null(Region(page));
      page = session.DispatchEvent(page.Dialog.Buttons[0].Id);
      Assert.Equal("b", page.PassageName);
      Assert.Equal("true", page.Text);
    }

    [Fact]
    public void InADialogsMessage_ItGoesOnceTheDialogIsClosed()
    {
      var session = Session("(alert: \"(link-reveal-goto: 'go', 'b')[in]\")(set: $x to 7)", "$x", OutputFeatures.Dialogs);
      var page = session.Render();
      page = session.DispatchEvent(Region(page.Dialog.Message).Id);
      Assert.Equal("goin", page.Dialog.Message.Text);
      page = session.DispatchEvent(page.Dialog.Buttons[0].Id);
      Assert.Equal("b", page.PassageName);
      // The rest of the page runs first.
      Assert.Equal("7", page.Text);
    }

    [Fact]
    public void AUsedLink_IsTextUnderTheDialogItsHookOpens()
    {
      var page = Use(Session("(link-reveal: \"go\", (bg: red))[(alert: \"hi\")]", features: OutputFeatures.Dialogs));
      Assert.Equal("go", page.Text);
      Assert.Null(Region(page));
      Assert.DoesNotContain(page.Entries, e => e.Kind == BufferedRenderOutput.Kind.PushStyle);
    }

    [Fact]
    public void AnAddress_IsGivenToTheHostOnce()
    {
      var session = Session("(link-repeat: \"x\")[(open-url: \"https://example.org/\")(goto-url: \"page2.html\")y]");
      var page = session.Render();
      Assert.Empty(page.Urls);
      page = session.DispatchEvent(Region(page).Id);
      Assert.Equal("xy", page.Text);
      Assert.Equal(2, page.Urls.Count);
      Assert.Equal("https://example.org/", page.Urls[0].Url);
      Assert.False(page.Urls[0].LeavesStory);
      Assert.Equal("page2.html", page.Urls[1].Url);
      Assert.True(page.Urls[1].LeavesStory);
      Assert.Empty(session.DispatchEvent("nothing").Urls);
      Assert.Equal(2, session.DispatchEvent(Region(page).Id).Urls.Count);
    }

    [Fact]
    public void AnAddressAskedForBeforeADialog_IsNotAskedForAgainAfterIt()
    {
      var session = Session("(open-url: \"one\")(alert: \"hi\")(open-url: \"two\")", features: OutputFeatures.Dialogs);
      var page = session.Render();
      Assert.Equal("one", Assert.Single(page.Urls).Url);
      page = session.DispatchEvent(page.Dialog.Buttons[0].Id);
      Assert.Equal("two", Assert.Single(page.Urls).Url);
    }

    [Fact]
    public void AnAddress_ComesAlongWhenThePassageMovesOn()
    {
      var page = Session("(open-url: \"one\")(goto: \"b\")", "(open-url: \"two\")").Render();
      Assert.Equal("b", page.PassageName);
      Assert.Equal(new[] { "one", "two" }, new[] { page.Urls[0].Url, page.Urls[1].Url });
    }

    [Theory]
    [InlineData("(open-url:)")]
    [InlineData("(open-url: 2)")]
    [InlineData("(goto-url: 2)")]
    [InlineData("(set: $x to (goto-url: 2))")]
    [InlineData("(page-url: 1)")]
    [InlineData("(text-style: \"bold\")(goto-url: \"x\")")]
    public void UrlMistakes_AreErrors(string source)
    {
      var page = Session(source).Render();
      Assert.NotNull(Error(page));
      Assert.Empty(page.Urls);
    }

    [Fact]
    public void ThePageUrl_IsWhatTheHostSays()
    {
      var session = Session("(print: (page-url:) is \"\")(print: (page-url:) contains \"#cellar\")");
      Assert.Equal("truefalse", session.Render().Text);
      session.PageUrl = "https://example.org/story.html#cellar";
      Assert.Equal("falsetrue", session.Render().Text);
      Assert.Throws<System.ArgumentNullException>(() => session.PageUrl = null);
    }

    [Fact]
    public void ThePageUrl_StaysTheSameWhileADialogIsAnswered()
    {
      var session = Session("(print: (page-url:))(alert: \"hi\")", features: OutputFeatures.Dialogs);
      session.PageUrl = "one";
      var page = session.Render();
      session.PageUrl = "two";
      Assert.Equal("one", session.DispatchEvent(page.Dialog.Buttons[0].Id).Text);
    }

    [Theory]
    [InlineData("(if: false) + (link: \"x\")[y]", "", "")]
    [InlineData("(if: false) + (link-reveal: \"x\")[y]", "x", "x")]
    [InlineData("(if: false) + (link: \"x\")|h>[y](link: \"s\")[(show: ?h)]", "s", "y")]
    [InlineData("q(if: false) + (click: \"q\")[y]", "qy", null)]
    [InlineData("q(if: false) + (click-replace: \"q\")[y]", "y", null)]
    [InlineData("q(if: false) + (click: \"q\")|h)[y]", "qy", null)]
    public void AFalseCondition_LeavesALinkOrClickWaiting(string source, string used, string thenNext)
    {
      var session = Session(source);
      var page = Use(session);
      Assert.Equal(used, page.Text);
      if (thenNext == null) return;
      var region = Region(page);
      Assert.Equal(thenNext, region == null ? page.Text : session.DispatchEvent(region.Id).Text);
    }

    [Theory]
    [InlineData("|a>[k](if: true) + (click: ?a)[s](else:)[e]", "ke")]
    [InlineData("|a>[k](if: false)[f](click: ?a)[s](else:)[e]", "ke")]
    [InlineData("|a>[k](if: false)[f](else-if: true) + (click: ?a)[s](else:)[e]", "ke")]
    [InlineData("|a>[k](if: true)[t](else-if: true) + (click: ?a)[s](else:)[e]", "kt")]
    [InlineData("(if: true) + (link: \"k\")[s](else:)[e]", "k")]
    [InlineData("(if: false) + (link: \"k\")[s](else:)[e]", "ke")]
    public void AnElse_TakesAHookWaitingForAClickAsHidden(string source, string shown)
      => Assert.Equal(shown, Session(source).Render().Text);
  }
}
