using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// How enchantments, <c>(change:)</c>s and click and hover regions nest
  /// around one target, which layers are page-wide, and that the page is never
  /// empty to them. Each expectation was recorded on the Harlowe 3.3.9 build:
  /// the colour shown, and the chain of elements around the text.
  /// </summary>
  public class WrapNestingTests
  {
    private static HarloweStory Story(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    private static RenderResult Render(string body) => new StorySession(Story(body)).Render();

    /// <summary>The page <paramref name="body"/> makes on the second turn, so there's a turn to undo.</summary>
    private static RenderResult RenderSecond(string body)
    {
      var story = Story(body);
      story.StartNode = story.GetPassage("b").Pid;
      var session = new StorySession(story);
      session.Render();
      return session.Goto("test");
    }

    private static readonly Dictionary<string, string> Colours = new Dictionary<string, string>
    {
      { "rgba(230, 25, 25, 1)", "red" },
      { "rgba(25, 127, 230, 1)", "blue" },
      { "rgba(25, 230, 25, 1)", "green" },
      { "rgba(0, 0, 0, 1)", "black" },
    };

    /// <summary>
    /// The events, compactly: <c>[red</c> opens a layer by its colour,
    /// background and opacity, <c>&lt;I</c> a region, and a <c>*</c> marks a
    /// page-wide one.
    /// </summary>
    private static string Events(RenderResult result)
    {
      var sb = new StringBuilder();
      foreach (var e in result.Entries)
      {
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.PushStyle:
            sb.Append('[').Append(Name(e.Style)).Append(e.Style.WholePage ? "* " : " ");
            break;
          case BufferedRenderOutput.Kind.PopStyle: sb.Append("] "); break;
          case BufferedRenderOutput.Kind.BeginInteractive: sb.Append(e.Region.WholePage ? "<I* " : "<I "); break;
          case BufferedRenderOutput.Kind.EndInteractive: sb.Append("I> "); break;
          case BufferedRenderOutput.Kind.Link: sb.Append("Link(" + e.Content + ") "); break;
          case BufferedRenderOutput.Kind.Text: sb.Append("'" + e.Content + "' "); break;
          case BufferedRenderOutput.Kind.Error: sb.Append("! "); break;
          default: sb.Append(e.Kind + " "); break;
        }
      }
      return sb.ToString().TrimEnd();
    }

    private static string Name(StyleSpec style)
    {
      var set = new List<string>();
      if (style.Color != null) set.Add(Colours.TryGetValue(style.Color, out var c) ? c : style.Color);
      if (style.BackgroundColor != null) set.Add("bg-" + (Colours.TryGetValue(style.BackgroundColor, out var b) ? b : style.BackgroundColor));
      if (style.Opacity != null) set.Add("opacity");
      if (style.Bold) set.Add("bold");
      return set.Count == 0 ? "style" : string.Join("+", set);
    }

    // ----- later inside earlier, (change:) outside the rest -----

    [Theory]
    [InlineData("|a>[x](enchant: ?a, (text-colour: red))(enchant: ?a, (text-colour: blue))", "[red [blue 'x' ] ]")]
    [InlineData("|a>[x](enchant: ?a, (text-colour: red))(click: ?a, (text-colour: blue))[y]", "[red [blue <I 'x' I> ] ]")]
    [InlineData("|a>[x](click: ?a, (text-colour: blue))[y](enchant: ?a, (text-colour: red))", "[blue <I [red 'x' ] I> ]")]
    [InlineData("|a>[x](click: ?a)[y](click: ?a)[z]", "<I <I 'x' I> I>")]
    [InlineData("|a>[x](change: ?a, (text-colour: blue))(change: ?a, (text-colour: red))", "[blue [red 'x' ] ]")]
    [InlineData("|a>[x](enchant: ?a, (text-colour: red))(change: ?a, (text-colour: blue))", "[blue [red 'x' ] ]")]
    [InlineData("|a>[x](change: ?a, (text-colour: blue))(enchant: ?a, (text-colour: red))", "[blue [red 'x' ] ]")]
    [InlineData("|a>[x](change: ?a, (text-colour: blue))(click: ?a, (text-colour: red))[y]", "[blue [red <I 'x' I> ] ]")]
    [InlineData("|a>[x](click: ?a, (text-colour: red))[y](change: ?a, (text-colour: blue))", "[blue [red <I 'x' I> ] ]")]
    [InlineData("|a>[x](enchant: ?a, (text-colour: red))(change: ?a, (text-colour: blue))(enchant: ?a, (text-colour: green))", "[blue [red [green 'x' ] ] ]")]
    public void LaterWrapsGoInside_AndChangesOutsideTheRest(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    [Theory]
    [InlineData("x(enchant: ?page, (text-colour: red))(enchant: ?page, (text-colour: blue))", "[red* [blue* 'x' ] ]")]
    [InlineData("x(enchant: ?page, (text-colour: red))(change: ?page, (text-colour: blue))", "[blue* [red* 'x' ] ]")]
    [InlineData("x(change: ?page, (text-colour: blue))(enchant: ?page, (text-colour: red))", "[blue* [red* 'x' ] ]")]
    [InlineData("w(change: ?page, (text-colour: blue))(change: ?page, (text-colour: red))x", "[blue* [red* 'w' 'x' ] ]")]
    [InlineData("x(enchant: ?page, (text-colour: red))(click: ?page)[y]", "[red* <I* 'x' I> ]")]
    public void OnThePage_ANewLayerGoesInsideTheOnesThere(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    // ----- the target's own changer -----

    [Theory]
    [InlineData("(text-colour: green)|a>[x](enchant: ?a, (text-colour: red))", "[red [green 'x' ] ]")]
    [InlineData("(text-colour: green)|a>[x](change: ?a, (text-colour: red))", "[red [green 'x' ] ]")]
    [InlineData("(text-colour: green)|a>[x](click: ?a, (text-colour: red))[y]", "[red <I [green 'x' ] I> ]")]
    public void AHooksOwnChanger_StaysInsideItsOtherWraps(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    [Fact]
    public void ALinksOwnChanger_StaysOutsideItsOtherWraps()
    {
      // Reference puts it on the link's <tw-expression>, around its <tw-link>.
      Assert.Equal("[green [red Link(x) ] ]",
        Events(Render("(text-colour: green)[[x->b]](enchant: ?link, (text-colour: red))")));
    }

    [Theory]
    [InlineData("(text-colour: green)(link-undo: \"x\")(enchant: ?link, (text-colour: red))", "[green [red <I 'x' I> ] ]")]
    [InlineData("(enchant: ?link, (text-colour: red))(text-colour: green)(link-undo: \"x\")", "[green [red <I 'x' I> ] ]")]
    [InlineData("(text-colour: green)(link-undo: \"x\")(click: ?link, (text-colour: red))[y]", "[green [red <I <I 'x' I> I> ] ]")]
    [InlineData("(text-colour: green)(link-undo: \"x\")(change: ?link, (text-colour: red))", "[green [red <I 'x' I> ] ]")]
    [InlineData("(text-colour: green)(link-undo: \"x\")(enchant: ?link, (text-colour: red))(change: ?link, (text-colour: blue))", "[green [blue [red <I 'x' I> ] ] ]")]
    [InlineData("{(text-colour: green)(link-undo: \"x\")}(enchant: ?link, (text-colour: red))", "[green [red <I 'x' I> ] ]")]
    [InlineData("(text-colour: green)(link-show: \"x\", ?z)|z)[y](enchant: ?link, (text-colour: red))", "[green [red <I 'x' I> ] ]")]
    public void SoDoesALinkCommandsOwnChanger(string source, string events)
    {
      Assert.Equal(events, Events(RenderSecond(source)));
    }

    [Theory]
    [InlineData("[[x->b]](change: ?link, (text-colour: blue))(enchant: ?link, (text-colour: red))", "[blue [red Link(x) ] ]")]
    [InlineData("(link: \"x\")[y](enchant: ?link, (text-colour: red))", "[red <I 'x' I> ]")]
    public void ALinkTakesWrapsAroundItself(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    [Fact]
    public void AStringTargetInsideAHook_IsInsideTheHooksWraps()
    {
      Assert.Equal("[blue [red 'x' ] ]",
        Events(Render("|a>[x](enchant: \"x\", (text-colour: red))(enchant: ?a, (text-colour: blue))")));
    }

    // ----- a (change:) holds what comes after it -----

    [Fact]
    public void AChangeOfThePage_HoldsTextRenderedAfterIt()
    {
      Assert.Equal("[blue* 'w' 'x' ]", Events(Render("w(change: ?page, (text-colour: blue))x")));
    }

    [Fact]
    public void AChangeInsideItsHook_HoldsWhatFollowsInIt()
    {
      Assert.Equal("[red 'wx' ]", Events(Render("|a>[w(change: ?a, (text-colour: red))x]")));
    }

    // ----- one changer is one element -----

    [Theory]
    [InlineData("x(enchant: ?page, (bg: black) + (opacity: 0.5))", "[bg-black+opacity* 'x' ]")]
    [InlineData("(bg: black) + (opacity: 0.5)[x]", "[bg-black+opacity 'x' ]")]
    [InlineData("x(enchant: ?page, (bg: black))(enchant: ?page, (opacity: 0.5))", "[bg-black* [opacity* 'x' ] ]")]
    public void AChangersOpacity_FadesItsOwnBackground_AndNotAnothers(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    // ----- the hook's contents stay its children -----

    [Theory]
    [InlineData("|a>[x](enchant: ?a, (text-colour: red))(replace: ?a)[y]", "[red 'y' ]")]
    [InlineData("|a>[x](enchant: ?a, (text-colour: red))(append: ?a)[y]", "[red 'x' 'y' ]")]
    [InlineData("(set: $n to 1)|a>[$n](enchant: ?a, (text-colour: red))(set: $n to 2)(rerun: ?a)", "[red '2' ]")]
    [InlineData("|a>[x](click: ?a, (text-colour: red))[y](replace: ?a)[z]", "[red <I 'z' I> ]")]
    public void RevisionsStillReachAWrappedHook(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    // ----- page-wide layers -----

    [Theory]
    [InlineData("x(enchant: ?page, (text-colour: red))", "[red* 'x' ]")]
    [InlineData("x(enchant: ?passage, (text-colour: red))", "[red* 'x' ]")]
    [InlineData("x(change: ?page, (text-colour: red))", "[red* 'x' ]")]
    [InlineData("x(change: ?passage, (text-colour: red))", "[red* 'x' ]")]
    [InlineData("x(click: ?page, (bg: black))[y]", "[bg-black* <I* 'x' I> ]")]
    [InlineData("x(mouseover: ?passage, (bg: black))[y]", "[bg-black* <I* 'x' I> ]")]
    [InlineData("|a>[x](enchant: ?a, (text-colour: red))", "[red 'x' ]")]
    [InlineData("x(enchant: \"x\", (text-colour: red))", "[red 'x' ]")]
    [InlineData("x(click: \"x\", (bg: black))[y]", "[bg-black <I 'x' I> ]")]
    public void OnlyALayerAroundThePage_IsWholePage(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    // ----- the page is never empty -----

    [Theory]
    [InlineData("(enchant: ?page, (bg: black))", "[bg-black* ]")]
    [InlineData("(change: ?page, (bg: black))", "[bg-black* ]")]
    [InlineData("(click-goto: ?page, \"b\")", "<I* I>")]
    [InlineData("(click: ?page, (bg: black))[y]", "[bg-black* <I* I> ]")]
    public void AnEmptyPage_StillGetsItsLayersAndRegions(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    [Theory]
    [InlineData("|a>[](enchant: ?a, (text-colour: red))")]
    [InlineData("|a>[](change: ?a, (text-colour: red))")]
    [InlineData("|a>[](click: ?a)[y]")]
    public void AnEmptyHook_IsStillSkipped(string source)
    {
      Assert.Equal("", Events(Render(source)));
    }

    [Fact]
    public void AClickOnAnEmptyPage_FiresAndRevealsItsHook()
    {
      var session = new StorySession(Story("(click: ?page)[y]"));
      var first = session.Render();
      string region = null;
      foreach (var e in first.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) region = e.Region.Id;
      Assert.NotNull(region);
      Assert.Equal("'y'", Events(session.DispatchEvent(region)));
    }
  }
}
