using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// <see cref="StyleSpec.PassageLink"/>: the layers a host reads a link's
  /// passage transition from. What each link plays was recorded by following it
  /// on the Harlowe 3.3.9 build, as the bench's <c>link-t8n</c> suite does for
  /// many more.
  /// </summary>
  public class PassageLinkTests
  {
    private static HarloweStory Story(string body, string start)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage(start).Pid;
      return story;
    }

    /// <summary>A session showing <paramref name="body"/> after another passage, so there's a turn to undo.</summary>
    private static StorySession Session(string body, out RenderResult result)
    {
      var session = new StorySession(Story(body, "b"));
      session.Render();
      result = session.Goto("test");
      return session;
    }

    private static RenderResult Render(string body)
    {
      Session(body, out var result);
      return result;
    }

    private static List<StyleSpec> Layers(RenderResult result)
    {
      var layers = new List<StyleSpec>();
      foreach (var e in result.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) layers.Add(e.Style);
      return layers;
    }

    /// <summary>
    /// The depart, arrive and milliseconds of what following the page's first
    /// link plays, by the rule <see cref="StyleSpec.PassageLink"/> gives.
    /// </summary>
    private static string Plays(RenderResult result)
    {
      var around = new List<StyleSpec>();
      foreach (var e in result.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) around.Add(e.Style);
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) around.RemoveAt(around.Count - 1);
        else if (e.Kind == BufferedRenderOutput.Kind.Link || (e.Kind == BufferedRenderOutput.Kind.BeginInteractive && e.Region.IsLink))
        {
          string depart = "instant", arrive = "dissolve";
          double time = 800;
          foreach (var layer in around)
          {
            if (!layer.PassageLink) continue;
            depart = layer.TransitionDepart ?? depart;
            arrive = layer.TransitionArrive ?? arrive;
            time = layer.TransitionTime ?? time;
          }
          return $"{depart} {arrive} {time}";
        }
      }
      return "no link";
    }

    private static string Region(RenderResult result, string label)
    {
      string id = null;
      foreach (var e in result.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) id = e.Region.Id;
        else if (e.Kind == BufferedRenderOutput.Kind.Text && e.Content == label) return id;
      }
      return null;
    }

    // ----- what a link plays -----

    [Theory]
    [InlineData("[[Next->b]]", "instant dissolve 800")]
    [InlineData("(t8n-depart: \"slide-left\")[[Next->b]]", "slideleft dissolve 800")]
    [InlineData("(t8n-arrive: \"zoom\")+(t8n-time: 2s)[[Next->b]]", "instant zoom 2000")]
    [InlineData("(t8n-time: 2s)[[Next->b]]", "instant dissolve 2000")]
    [InlineData("(t8n-depart: \"slide-left\")(link-goto: \"Next\", \"b\")", "slideleft dissolve 800")]
    [InlineData("(t8n-depart: \"slide-left\")(link-undo: \"Back\")", "slideleft dissolve 800")]
    [InlineData("(t8n-time: 5s)(link-undo: \"Back\")", "instant dissolve 5000")]
    [InlineData("(set: $u to (link-undo: \"Back\"))(t8n-depart: \"slide-left\")$u", "slideleft dissolve 800")]
    [InlineData("(for: each _i, 1)+(t8n-depart: \"slide-left\")[[Next->b]]", "slideleft dissolve 800")]
    [InlineData("(if: true)+(t8n-depart: \"slide-left\")(link-undo: \"Back\")", "slideleft dissolve 800")]
    public void FromItsOwnChanger(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

    [Theory]
    [InlineData("(enchant: ?link, (t8n-depart: \"slide-left\"))[[Next->b]]", "slideleft dissolve 800")]
    [InlineData("(enchant: ?link, via (t8n-depart: \"slide-left\"))[[Next->b]]", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](change: ?link, (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](click: ?link, (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](mouseover: ?link, (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](mouseout: ?link, (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    [InlineData("(enchant: ?link, (t8n-depart: \"slide-left\"))(link-undo: \"Back\")", "slideleft dissolve 800")]
    [InlineData("(enchant: ?link, via (t8n-depart: \"slide-left\"))(link-undo: \"Back\")", "slideleft dissolve 800")]
    [InlineData("(link-undo: \"Back\")(change: ?link, (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("(link-undo: \"Back\")(click: ?link, (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    public void FromWhatIsPutOnTheLink(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

    [Theory]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))(t8n-depart: \"slide-left\")[[Next->b]]", "fade dissolve 800")]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))(t8n-depart: \"slide-left\")(link-undo: \"Back\")", "fade dissolve 800")]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))(t8n-depart: \"slide-left\")+(t8n-time: 2s)(link-undo: \"Back\")", "fade dissolve 2000")]
    [InlineData("(t8n-depart: \"slide-left\")(link-undo: \"Back\")(click: ?link, (t8n-arrive: \"zoom\"))[hi]", "slideleft zoom 800")]
    [InlineData("(t8n-depart: \"slide-left\")(link-undo: \"Back\")(change: ?link, (t8n-depart: \"pulse\"))", "pulse dissolve 800")]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))[[Next->b]](change: ?link, (t8n-depart: \"pulse\")+(t8n-arrive: \"pulse\"))", "fade pulse 800")]
    public void TheInnermostThatSetsEachPartWins(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

    [Theory]
    [InlineData("(t8n-depart: \"slide-left\")[[[Next->b]]]")]
    [InlineData("(t8n-depart: \"slide-left\")+(t8n-time: 5s)[[[Next->b]]]")]
    [InlineData("(t8n: \"fade\")+(t8n-time: 5s)[[[Next->b]]]")]
    [InlineData("|a>[[[Next->b]]](enchant: ?a, (t8n-depart: \"slide-left\"))")]
    [InlineData("|a>[(link-undo: \"Back\")](enchant: ?a, (t8n-depart: \"slide-left\"))")]
    [InlineData("(enchant: ?page, (t8n-depart: \"slide-left\"))[[Next->b]]")]
    [InlineData("(enchant: ?page, (t8n: \"fade\")+(t8n-time: 5s))[[Next->b]]")]
    [InlineData("|a>[z](t8n-depart: \"slide-left\")+(replace: ?a)[[[Next->b]]]")]
    [InlineData("(t8n-depart: \"slide-left\")(print: \"[[Next->b]]\")")]
    [InlineData("(set: $m to (macro: [(output:)[[[Next->b]]]]))(t8n-depart: \"slide-left\")($m:)")]
    public void NothingAroundTheLinkCounts(string source) => Assert.Equal("instant dissolve 800", Plays(Render(source)));

    [Theory]
    [InlineData("(t8n-depart: \"slide-left\")+(link: \"Next\")[(goto: \"b\")]")]
    [InlineData("(link: \"Next\")[(goto: \"b\")](enchant: ?link, (t8n-depart: \"slide-left\"))")]
    [InlineData("(t8n-depart: \"slide-left\")(link-show: \"Next\", ?z)|z)[(goto: \"b\")]")]
    [InlineData("(enchant: ?link, (t8n-depart: \"slide-left\"))(link-show: \"Next\", ?z)|z)[(goto: \"b\")]")]
    public void ALinkThatShowsSomethingFirst_HasNoPassageTransition(string source)
    {
      var result = Render(source);
      Assert.Equal("instant dissolve 800", Plays(result));
      Assert.Empty(Layers(result));
    }

    // ----- the marked layer -----

    [Fact]
    public void OnlyTheMark_TellsALinksTimeFromAHooks()
    {
      var onLink = Assert.Single(Layers(Render("(enchant: ?link, (t8n: \"fade\")+(t8n-time: 5s))[[Next->b]]")));
      var onHook = Assert.Single(Layers(Render("(t8n: \"fade\")+(t8n-time: 5s)[[[Next->b]]]")));
      Assert.True(onLink.PassageLink);
      Assert.False(onHook.PassageLink);
      Assert.NotEqual(0, onLink.TransitionId);
      Assert.Equal(("fade", 5000.0), (onLink.Transition, onLink.TransitionTime));
      Assert.Equal((onLink.Transition, onLink.TransitionTime), (onHook.Transition, onHook.TransitionTime));
    }

    [Theory]
    [InlineData("(bg: blue)+(t8n-depart: \"slide-left\")[[Next->b]]")]
    [InlineData("(enchant: ?link, (bg: blue)+(t8n-depart: \"slide-left\"))[[Next->b]]")]
    [InlineData("(bg: blue)+(t8n-depart: \"slide-left\")(link-undo: \"Back\")")]
    public void OnlyTheTransitionLayerIsMarked(string source)
    {
      var layers = Layers(Render(source));
      Assert.Equal(2, layers.Count);
      Assert.NotNull(layers[0].BackgroundColor);
      Assert.False(layers[0].PassageLink);
      Assert.Equal(new StyleSpec { TransitionDepart = "slideleft", PassageLink = true }, layers[1]);
    }

    [Theory]
    [InlineData("(t8n-depart: \"slide-left\")[x]")]
    [InlineData("(t8n-arrive: \"slide-left\")+(t8n-time: 5s)[x]")]
    [InlineData("|a>[x](enchant: ?a, (t8n-depart: \"slide-left\")+(t8n-time: 5s))")]
    [InlineData("|a>[x](change: ?a, (t8n-depart: \"slide-left\"))")]
    [InlineData("|a>[x](click: ?a, (t8n-arrive: \"slide-left\"))[y]")]
    [InlineData("x(enchant: ?page, (t8n-depart: \"slide-left\"))")]
    [InlineData("(t8n-depart: \"slide-left\")(print: \"x\")")]
    [InlineData("(t8n-time: 5s)(print: \"x\")")]
    [InlineData("(t8n-delay: 5s)[[x->b]]")]
    [InlineData("(t8n-delay: 5s)(link-undo: \"x\")")]
    public void WithNothingToPlay_ThereIsNoLayer(string source) => Assert.Empty(Layers(Render(source)));

    [Theory]
    [InlineData("(t8n-depart: \"slide-left\")+(t8n: \"fade\")+(t8n-arrive: \"zoom\")[x]")]
    [InlineData("|a>[x](enchant: ?a, (t8n-depart: \"slide-left\")+(t8n: \"fade\")+(t8n-arrive: \"zoom\"))")]
    public void AHooksLayer_HasNoDepartOrArrive(string source)
    {
      var layer = Assert.Single(Layers(Render(source)));
      Assert.Equal("fade", layer.Transition);
      Assert.Null(layer.TransitionDepart);
      Assert.Null(layer.TransitionArrive);
      Assert.False(layer.PassageLink);
    }

    [Fact]
    public void Applied_InAHostsCode_TheMarkFollowsAroundLink()
    {
      var changer = Changer.FromTransition(new StyleSpec { TransitionDepart = "fade" }).Compose(Changer.FromTransition(new StyleSpec { TransitionTime = 2000 }));
      var link = new BufferedRenderOutput();
      changer.Apply(link, output => output.Link("Next", "b"), null, aroundLink: true);
      Assert.Equal(new StyleSpec { TransitionDepart = "fade", TransitionTime = 2000, PassageLink = true }, link.Entries[0].Style);

      var hook = new BufferedRenderOutput();
      changer.Apply(hook, output => output.Text("x"));
      Assert.Equal(BufferedRenderOutput.Kind.Text, Assert.Single(hook.Entries).Kind);
    }

    [Fact]
    public void AHostsOwnTransition_IsLeftAsItWas()
    {
      var patch = new HostTransition();
      Changer.FromPatches(patch).Apply(new BufferedRenderOutput(), _ => { }, null, aroundLink: true);
      Changer.FromPatches(patch).Apply(new BufferedRenderOutput(), _ => { });
      Assert.Equal(new StyleSpec { Transition = "fade", TransitionDepart = "slideleft" }, patch.Shared);
    }

    private sealed class HostTransition : IChangerPatch
    {
      public readonly StyleSpec Shared = new StyleSpec { Transition = "fade", TransitionDepart = "slideleft" };

      public void Apply(HookDescriptor descriptor) => descriptor.Transition = Shared;
    }

    // ----- (link-undo:)'s own (transition:) -----

    [Theory]
    [InlineData("(t8n: \"fade\")(link-undo: \"x\")")]
    [InlineData("(t8n: \"fade\")+(t8n-delay: 1s)(link-undo: \"x\")")]
    public void ALinkUndosOwnTransition_DoesntPlay(string source) => Assert.Empty(Layers(Render(source)));

    [Fact]
    public void ALinkUndosOwnTransition_LeavesItsPassageTransition()
    {
      var result = Render("(t8n: \"fade\")+(t8n-depart: \"slide-left\")+(t8n-time: 2s)(link-undo: \"Back\")");
      Assert.Equal("slideleft dissolve 2000", Plays(result));
      Assert.Null(Assert.Single(Layers(result)).Transition);
    }

    [Fact]
    public void ATransitionPutOnALinkUndo_Plays()
    {
      var layer = Assert.Single(Layers(Render("(enchant: ?link, (t8n: \"fade\"))(link-undo: \"x\")")));
      Assert.Equal("fade", layer.Transition);
      Assert.NotEqual(0, layer.TransitionId);
    }

    // ----- (link-undo:)'s second string -----

    [Fact]
    public void WithNothingToUndo_ALinkUndosChanger_IsOnItsSecondString()
    {
      var result = new StorySession(Story("(t8n: \"fade\")+(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"[[Next->b]]\")", "test")).Render();
      Assert.Equal("instant dissolve 800", Plays(result));
      var layer = Assert.Single(Layers(result));
      Assert.Equal("fade", layer.Transition);
      Assert.False(layer.PassageLink);
      Assert.Null(layer.TransitionDepart);
      Assert.NotEqual(0, layer.TransitionId);
    }

    [Theory]
    [InlineData("(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"[[Next->b]]\")(forget-undos: -1)", "instant dissolve 800")]
    [InlineData("(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"(t8n-time: 2s)[[Next->b]]\")(forget-undos: -1)", "instant dissolve 2000")]
    [InlineData("{(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"[[Next->b]]\")}(forget-undos: -1)", "instant dissolve 800")]
    [InlineData("(collapse:)+(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"[[Next->b]]\")(forget-undos: -1)", "instant dissolve 800")]
    [InlineData("(link-undo: \"Back\", \"[[Next->b]]\")(change: ?link, (t8n-depart: \"slide-left\"))(forget-undos: -1)", "instant dissolve 800")]
    [InlineData("(link-undo: \"Back\", \"[[Next->b]]\")(enchant: ?link, (t8n-depart: \"slide-left\"))(forget-undos: -1)", "slideleft dissolve 800")]
    public void OnceItsSecondStringShows_TheLinksPassageTransitionIsGone(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

    [Fact]
    public void WhenAClickForgets_TheLinksWrapsAndMarkGo_AndItsOwnStylesStay()
    {
      var session = Session("(text-colour: red)+(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"[[Next->b]]\")"
        + "(change: ?link, (text-style: \"italic\"))(click: ?link, (text-style: \"underline\"))[z](enchant: ?link, (text-style: \"bold\"))"
        + "(link: \"forget\")[(forget-undos: -1)]", out var before);
      Assert.Equal("slideleft dissolve 800", Plays(before));

      var after = session.DispatchEvent(Region(before, "forget"));
      Assert.Equal("instant dissolve 800", Plays(after));
      // The command's own colour, then what the passes put on the new link.
      var layers = Layers(after);
      Assert.Equal(3, layers.Count);
      Assert.NotNull(layers[0].Color);
      Assert.True(layers[1].Underline);
      Assert.True(layers[2].Bold);
    }

    // ----- the HTML adapter -----

    [Fact]
    public void TheHtmlOutput_NamesTheMark()
    {
      var buffer = new BufferedRenderOutput();
      var html = new HtmlRenderOutput(buffer);
      html.PushStyle(new StyleSpec { TransitionTime = 2000, PassageLink = true });
      html.Text("x");
      html.PopStyle();
      Assert.Equal("<span data-t8n-time=\"2000\" data-passage-link>x</span>", buffer.Text);
    }
  }
}
