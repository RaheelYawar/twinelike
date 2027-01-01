using System.Collections.Generic;
using System.Text;
using Harlowe;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary><c>(enchant-in:)</c>, <c>(link-style:)</c>, <c>(line-style:)</c> and <c>(char-style:)</c>, as measured on 3.3.9.</summary>
  public class InnerEnchantmentMacroTests
  {
    private static StorySession Session(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "next" });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story);
    }

    /// <summary>The page's text, with each style layer's opacity around what it styles: <c>.5(x)</c>.</summary>
    private static string Shown(RenderResult page)
    {
      var shown = new StringBuilder();
      var open = new Stack<bool>();
      foreach (var entry in page.Entries)
        switch (entry.Kind)
        {
          case BufferedRenderOutput.Kind.Text:
          case BufferedRenderOutput.Kind.Link: shown.Append(entry.Content); break;
          case BufferedRenderOutput.Kind.Error: shown.Append("{" + entry.Content + "}"); break;
          case BufferedRenderOutput.Kind.PushStyle:
            open.Push(entry.Style?.Opacity != null);
            if (open.Peek()) shown.Append(entry.Style.Opacity.Value.ToString(".#", System.Globalization.CultureInfo.InvariantCulture)).Append('(');
            break;
          case BufferedRenderOutput.Kind.PopStyle:
            if (open.Pop()) shown.Append(')');
            break;
        }
      return shown.ToString();
    }

    private static string Shown(string body) => Shown(Session(body).Render());

    private static RenderResult ClickFirst(StorySession session, RenderResult page)
    {
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) return session.DispatchEvent(entry.Region.Id);
      throw new Xunit.Sdk.XunitException("Nothing to click");
    }

    private const string Half = "(opacity: .5)";

    [Theory]
    [InlineData("x(char-style: (opacity: .5))[a b]", "x.5(a) .5(b)")]
    [InlineData("(char-style: via (opacity: pos / 10))[a b]", ".1(a) .2(b)")]
    [InlineData("(line-style: via (opacity: pos / 10))[a b\ncd]", ".1(a b)\n.2(cd)")]
    [InlineData("(link-style: (opacity: .5))[a [[b]]]", "a .5(b)")]
    [InlineData("(enchant-in: ?x, (opacity: .5))[|x>[a]b]|x>[c]", ".5(a)bc")]
    [InlineData("(enchant-in: 'a', (opacity: .5))[ab]a", ".5(a)ba")]
    [InlineData("(char-style: (opacity: .5))|x>[ab]", ".5(a).5(b)")]
    [InlineData("(opacity: .2)+(char-style: (opacity: .5))[ab]", ".2(.5(a).5(b))")]
    [InlineData("(char-style: (opacity: .5))(print: 'ab')", ".5(a).5(b)")]
    [InlineData("(enchant: ?x, (char-style: (opacity: .5)))|x>[ab]", ".5(a).5(b)")]
    [InlineData("|x>[ab](change: ?x, (char-style: (opacity: .5)))", ".5(a).5(b)")]
    public void StylesOnlyWhatsInTheHook(string body, string shown)
      => Assert.Equal(shown, Shown(body));

    [Fact]
    public void TextAddedLater_IsStyledToo()
    {
      var session = Session("(char-style: (opacity: .5))|x>[a](link: 'q')[(append: ?x)[b]]");
      var page = session.Render();
      Assert.Equal(".5(a)q", Shown(page));
      Assert.Equal(".5(a).5(b)", Shown(ClickFirst(session, page)));
    }

    [Fact]
    public void AnInnerHooksStyles_AreInsideAnOuterOnes()
      => Assert.Equal(".1(.2(a))", Shown("(char-style: (opacity: .1))[(char-style: (opacity: .2))[a]]"));

    [Fact]
    public void ALinksHook_IsStyledOnceItShows()
    {
      var session = Session("(char-style: (opacity: .5))+(link: 'q')[ab]");
      var page = session.Render();
      Assert.Equal(".5(a).5(b)", Shown(ClickFirst(session, page)));
    }

    [Theory]
    [InlineData("(live: 10ms)+(char-style: (opacity: .5))|x>[a]")]
    [InlineData("|x>[a](live: 10ms)[(rerun: ?x)(append: ?x)+(char-style: (opacity: .5))[]]")]
    [InlineData("|x>[a](live: 10ms)[(char-style: (opacity: .5))(rerun: ?x)]")]
    public void ARepeat_AddsNoMoreLayers(string body)
    {
      var session = Session(body);
      RenderResult page = session.Render();
      for (int i = 0; i < 50; i++) page = session.Tick(10) ?? page;
      Assert.Equal(".5(a)", Shown(page));
    }

    [Fact]
    public void AHiddenHook_KeepsItsStyles()
    {
      var session = Session("(char-style: (opacity: .5))|x>[a](hide: ?x)(link: 'q')[(show: ?x)]");
      var page = session.Render();
      Assert.Equal("q", Shown(page));
      Assert.Equal(".5(a)", Shown(ClickFirst(session, page)));
    }

    [Fact]
    public void AReplacedHook_TakesItsStylesWithIt()
    {
      var session = Session("|y>[(char-style: (opacity: .5))|x>[a]](link: 'q')[(replace: ?y)[|x>[b]]]");
      Assert.Equal("b", Shown(ClickFirst(session, session.Render())));
    }

    [Theory]
    [InlineData("(print: (char-style: (bg: red)) is (char-style: (bg: red)))", "true")]
    [InlineData("(print: (char-style: (bg: red)) is (line-style: (bg: red)))", "false")]
    [InlineData("(print: (char-style: (bg: red)) is (enchant-in: ?x's chars, (bg: red)))", "false")]
    [InlineData("(verbatim-print: (source: (char-style: (opacity: 0.5))))", "(char-style:(opacity:0.5))")]
    [InlineData("(verbatim-print: (source: (enchant-in: ?x's 1st, via (opacity: 0.5))))", "(enchant-in:?x's 1st,via (opacity: 0.5))")]
    public void IsAValue(string body, string shown) => Assert.Equal(shown, Shown(body));

    [Theory]
    [InlineData("(line-style: (opacity: .5))", "|x>[a]")]
    [InlineData("(enchant-in: ?x's chars, (opacity: .5))", "|x>[a]")]
    [InlineData("(enchant-in: 'a', via (opacity: pos / 2))", "|x>[a]")]
    public void ASave_KeepsThem(string changer, string hook)
    {
      StorySession Fresh()
      {
        var story = new HarloweStory { FormatVersion = "3.3.9" };
        story.AddPassage(new HarlowePassage { Name = "one", RawBody = $"(set: $c to {changer})[[two]]" });
        story.AddPassage(new HarlowePassage { Name = "two", RawBody = $"$c[{hook}]" });
        story.StartNode = story.GetPassage("one").Pid;
        return new StorySession(story);
      }
      var session = Fresh();
      session.Render();
      Assert.Equal(".5(a)", Shown(session.Goto("two")));
      var loaded = Fresh();
      Assert.True(loaded.LoadGameFromString(session.SaveGameToString()));
      Assert.Equal(".5(a)", Shown(loaded.Render()));
    }

    [Theory]
    [InlineData("(char-style: (opacity: .5))|a>[x(change: ?a, (opacity: .2))]", ".2(.5(x))")]
    [InlineData("(char-style: (opacity: .5))[x(change: ?page, (opacity: .2))]", ".2(.5(x))")]
    [InlineData("(char-style: (opacity: .5))[x(change: ?page, (opacity: .2))(append: ?page)[|b>[y]]]", ".2(.5(x)y)")]
    public void AHookThatWrapsItselfOrThePage_KeepsIts(string body, string shown) => Assert.Equal(shown, Shown(body));

    [Theory]
    [InlineData("(opacity: .2)+(enchant-in: ?a, (opacity: .5))(print: '|a>[x]')", ".2(.5(x))")]
    [InlineData("(opacity: .2)(print: '|a>[x]')(enchant: ?a, (opacity: .5))", ".2(.5(x))")]
    [InlineData("(opacity: .2)|a>[x](enchant: ?a, (opacity: .5))", ".5(.2(x))")]
    public void ACommandsChanger_StaysOutsideTheHookItPrints(string body, string shown) => Assert.Equal(shown, Shown(body));

    [Theory]
    [InlineData("(char-style: (opacity: .5))+(char-style: (opacity: .2))+(char-style: (opacity: .5))[x]", ".5(.2(.5(x)))")]
    [InlineData("(char-style: (opacity: .5))|a>[x](append: ?a)+(char-style: (opacity: .2))[y](append: ?a)+(char-style: (opacity: .5))[z]", ".2(.5(x)).2(.5(y)).2(.5(z))")]
    [InlineData("(char-style: (opacity: .5))+(char-style: (opacity: .2))+(char-style: (opacity: .5))|a>[x](append: ?a)+(char-style: (opacity: .2))[y](append: ?a)+(char-style: (opacity: .5))[]", ".5(.2(.5(x))).5(.2(.5(y)))")]
    public void TheLastOfSeveral_IsInnermost(string body, string shown) => Assert.Equal(shown, Shown(body));

    [Theory]
    [InlineData("(alert: [(char-style: (opacity: .5))[ab]c])", ".5(a).5(b)c")]
    [InlineData("(char-style: (opacity: .5))(alert: 'ab')", ".5(a).5(b)")]
    [InlineData("(line-style: (opacity: .5))(alert: 'ab')", ".5(ab)")]
    [InlineData("(alert: [(enchant-in: ?a, (opacity: .5))[|a>[x]y]])", "xy")]
    [InlineData("(alert: [(enchant-in: ?page's 2nd + ?a, (opacity: .5))[|a>[x]y]])", "xy")]
    [InlineData("(alert: [(enchant-in: ?a + ?page's chars, (opacity: .5))[|a>[x]y]])", ".5(x).5(y)")]
    [InlineData("|a>[p](enchant: ?a, (opacity: .5))(alert: [|a>[x]y])", "xy")]
    [InlineData("(char-style: (opacity: .5))(alert: [(char-style: (opacity: .2))[x]])", ".5(.2(x))")]
    public void InADialog_OnlyCharactersAndLinesAreStyled(string body, string shown)
    {
      var session = Session(body);
      session.OutputFeatures = OutputFeatures.Dialogs;
      Assert.Equal(shown, Shown(session.Render().Dialog.Message));
    }

    [Fact]
    public void InADialog_ItStaysInItsHook_AndKeepsItsTransition()
    {
      var session = Session("(alert: [(enchant-in: ?a + ?page's chars, (opacity: .5))[|a>[x]y]z])");
      session.OutputFeatures = OutputFeatures.Dialogs;
      Assert.Equal(Shown("(enchant-in: ?page's chars, (opacity: .5))[|a>[x]y]z"), Shown(session.Render().Dialog.Message));

      session = Session("(dialog: [(enchant-in: ?a + ?page's chars, (t8n: 'dissolve'))[x](link: 'q')[y]])");
      session.OutputFeatures = OutputFeatures.Dialogs;
      var message = session.Render().Dialog.Message;
      long before = TransitionOf(message);
      string link = null;
      foreach (var entry in message.Entries) if (entry.Region != null) link = entry.Region.Id;
      Assert.Equal(before, TransitionOf(session.DispatchEvent(link).Dialog.Message));
    }

    private static long TransitionOf(RenderResult page)
    {
      foreach (var entry in page.Entries)
        if (entry.Style != null && entry.Style.TransitionId != 0) return entry.Style.TransitionId;
      return 0;
    }

    [Fact]
    public void ADialogsLambda_LeavesItAlone()
    {
      var session = Session("(set: $x to 10)(print: $x is 10)(alert: [(char-style: via (opacity: .5))[a]])(print: it)");
      session.OutputFeatures = OutputFeatures.Dialogs;
      var dialog = session.Render().Dialog;
      Assert.Equal(".5(a)", Shown(dialog.Message));
      Assert.Equal("true10", Shown(session.DispatchEvent(dialog.Buttons[0].Id)));
    }

    [Theory]
    [InlineData("[[Go->b]](append: ?link)+(link-style: (opacity: .5))[!]", "Go!")]
    [InlineData("(char-style: (opacity: .5))|a>[x](enchant: ?page's chars, (opacity: .2))(append: ?a)+(char-style: (opacity: .5))[y]", ".2(.5(x)).2(.5(y))")]
    public void ALaterOne_IsInsideTheLinksAndCharactersItIsGivenTo(string body, string shown)
      => Assert.Equal(shown, Shown(body));

    [Fact]
    public void ItsPlaceOnThePage_FollowsTextThatMoved()
    {
      // "ab" gathers the b into ?h, so the c is the only character of the last hook.
      string Body(int place) => "(char-style: via (opacity: .5))[x](enchant: 'ab', (opacity: .3))|h>[a]"
        + "(char-style: via (opacity: (cond: it is ?page's chars's (" + place + "), .5, .2)))[bc]";
      Assert.Equal(".5(x).3(ab).5(c)", Shown(Body(4)));
      Assert.Equal(".5(x).3(ab).2(c)", Shown(Body(3)));
    }

    [Fact]
    public void AHookThatAnErrorReplaced_RunsNoLambda()
    {
      var session = Session("(set: $hit to 0)(set: $m to (macro: [(set: $hit to it + 1)(output-data: (opacity: .5))]))(enchant: ?a, via 1)|a>[(char-style: via ($m:))[x]](link: 'q')[$hit]");
      Assert.EndsWith("}0", Shown(ClickFirst(session, session.Render())));
    }

    [Fact]
    public void ManyOnOnePage_DontUseUpItsBudget()
    {
      var result = Session("(for: each _i, ...(range: 1, 900))+(char-style: (opacity: .5))[hello text]").Render();
      Assert.DoesNotContain(result.Entries, entry => entry.Kind == BufferedRenderOutput.Kind.Error);
    }

    [Theory]
    [InlineData("(char-style: 2)[a]")]
    [InlineData("(char-style: (bg: red), (bg: red))[a]")]
    [InlineData("(char-style: each _x)[a]")]
    [InlineData("(enchant-in: ?x + 'a', (bg: red))[a]")]
    [InlineData("(enchant-in: 1, (bg: red))[a]")]
    [InlineData("(link-style:)[a]")]
    [InlineData("(link-style: (bg: red))")]
    public void AWrongValue_IsAnError(string body) => Assert.Contains("{", Shown(body));

    [Theory]
    [InlineData("(enchant-in: '', (opacity: .5))[a]")]
    [InlineData("(enchant-in: ?nope, (opacity: .5))[a]")]
    [InlineData("(char-style: (if: false))[a]")]
    [InlineData("(char-style: (hidden:))[a]")]
    public void WhatStylesNothing_IsNoError(string body) => Assert.Equal("a", Shown(body));

    [Fact]
    public void ALambdaThatIsntAStyle_ShowsItsError()
      => Assert.Contains("{", Shown("(char-style: via 2)[a]"));
  }
}
