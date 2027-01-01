using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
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

    /// <summary>A session showing <paramref name="body"/> after another passage, so there's a turn to undo. Link labels keep their own layers unless <paramref name="features"/> says otherwise.</summary>
    private static StorySession Session(string body, out RenderResult result, OutputFeatures features = OutputFeatures.LinkLabels)
    {
      var session = new StorySession(Story(body, "b")) { OutputFeatures = features };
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
    /// link plays, by the rule <see cref="StyleSpec.PassageLink"/> gives: each
    /// from the last marked layer that sets it, of those around the link and
    /// then those in its label.
    /// </summary>
    private static string Plays(RenderResult result)
    {
      var layers = new List<StyleSpec>();
      // The link's own bracket, and those open in its label.
      int depth = 0;
      foreach (var e in result.Entries)
      {
        bool begins = e.Kind == BufferedRenderOutput.Kind.BeginLink || e.Kind == BufferedRenderOutput.Kind.BeginInteractive;
        bool ends = e.Kind == BufferedRenderOutput.Kind.EndLink || e.Kind == BufferedRenderOutput.Kind.EndInteractive;
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) layers.Add(e.Style);
        else if (depth > 0)
        {
          if (begins) depth++;
          else if (ends && --depth == 0) return Plays(layers);
        }
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) layers.RemoveAt(layers.Count - 1);
        else if (e.Kind == BufferedRenderOutput.Kind.Link) return Plays(layers);
        else if (e.Kind == BufferedRenderOutput.Kind.BeginLink || (begins && e.Region.IsLink)) depth = 1;
      }
      return "no link";
    }

    private static string Plays(List<StyleSpec> layers)
    {
      string depart = "instant", arrive = "dissolve";
      double time = 800;
      foreach (var layer in layers)
      {
        if (!layer.PassageLink) continue;
        depart = layer.TransitionDepart ?? depart;
        arrive = layer.TransitionArrive ?? arrive;
        time = layer.TransitionTime ?? time;
      }
      return $"{depart} {arrive} {time}";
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

    /// <summary>The page once the region that shows <paramref name="label"/> is clicked.</summary>
    private static RenderResult AfterClicking(string label, string body) => Session(body, out var before).DispatchEvent(Region(before, label));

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
    [InlineData("(enchant: \"Next\", (t8n-depart: \"slide-left\"))[[Next->b]]", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](enchant: \"Next\", via (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](change: \"Next\", (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](click: \"Next\", (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](mouseover: \"Next\", (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](mouseout: \"Next\", (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](enchant: \"Next\"'s 1st, (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](enchant: \"Next\", (t8n-time: 3s))", "instant dissolve 3000")]
    [InlineData("[[Next->b]](enchant: \"Next\", (t8n: \"fade\")+(t8n-time: 3s))", "instant dissolve 3000")]
    [InlineData("(link-goto: \"Next\", \"b\")(enchant: \"Next\", (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("(link-undo: \"Back\")(enchant: \"Back\", (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("(link-undo: \"Back\")(change: \"Back\", (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("(link-undo: \"Back\")(click: \"Back\", (t8n-depart: \"slide-left\"))[hi]", "slideleft dissolve 800")]
    // A hook a revision puts in the label.
    [InlineData("[[Next->b]](replace: \"Next\")[|a>[Go]](enchant: ?a, (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](append: \"Next\")[|a>[Go]](click: ?a, (t8n-arrive: \"slide-left\"))[hi]", "instant slideleft 800")]
    public void FromWhatIsPutInItsLabel(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

    [Theory]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))(t8n-depart: \"slide-left\")[[Next->b]]", "fade dissolve 800")]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))(t8n-depart: \"slide-left\")(link-undo: \"Back\")", "fade dissolve 800")]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))(t8n-depart: \"slide-left\")+(t8n-time: 2s)(link-undo: \"Back\")", "fade dissolve 2000")]
    [InlineData("(t8n-depart: \"slide-left\")(link-undo: \"Back\")(click: ?link, (t8n-arrive: \"zoom\"))[hi]", "slideleft zoom 800")]
    [InlineData("(t8n-depart: \"slide-left\")(link-undo: \"Back\")(change: ?link, (t8n-depart: \"pulse\"))", "pulse dissolve 800")]
    [InlineData("(enchant: ?link, (t8n-depart: \"fade\"))[[Next->b]](change: ?link, (t8n-depart: \"pulse\")+(t8n-arrive: \"pulse\"))", "fade pulse 800")]
    public void TheInnermostThatSetsEachPartWins(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

    [Theory]
    // Over the link's own changer, and over what's on the link, whichever ran first.
    [InlineData("(t8n-depart: \"fade\")+(t8n-arrive: \"pulse\")[[Next->b]](enchant: \"Next\", (t8n-depart: \"slide-left\"))", "slideleft pulse 800")]
    [InlineData("[[Next->b]](enchant: ?link, (t8n-depart: \"zoom\"))(enchant: \"Next\", (t8n-depart: \"slide-left\"))", "slideleft dissolve 800")]
    [InlineData("[[Next->b]](enchant: \"Next\", (t8n-depart: \"slide-left\"))(enchant: ?link, (t8n-depart: \"zoom\"))", "slideleft dissolve 800")]
    // Side by side, the later word's, whichever ran first.
    [InlineData("[[Go Next->b]](enchant: \"Go\", (t8n-depart: \"slide-left\")+(t8n-time: 2s))(enchant: \"Next\", (t8n-depart: \"zoom\"))", "zoom dissolve 2000")]
    [InlineData("[[Go Next->b]](enchant: \"Next\", (t8n-depart: \"zoom\"))(enchant: \"Go\", (t8n-depart: \"slide-left\")+(t8n-time: 2s))", "zoom dissolve 2000")]
    [InlineData("(link-undo: \"Go Next\")(click: \"Next\", (t8n-depart: \"zoom\"))[hi](change: \"Go\", (t8n-depart: \"slide-left\"))", "zoom dissolve 800")]
    // One around the other, the inner one's, though the outer goes on past it.
    [InlineData("[[Go Next->b]](enchant: \"Go Next\", (t8n-depart: \"slide-left\"))(enchant: \"Go\", (t8n-depart: \"zoom\"))", "zoom dissolve 800")]
    public void TheLastInItsLabelWins(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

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
    // The own changer of a hook or a command in the label, or of what put it there.
    [InlineData("[[Next->b]](replace: \"Next\")[(t8n-depart: \"slide-left\")[Go]]")]
    [InlineData("[[Next->b]](replace: \"Next\")[(t8n-depart: \"slide-left\")(print: \"Go\")]")]
    [InlineData("[[Next->b]](t8n-depart: \"slide-left\")+(append: ?link)[Go]")]
    // The same text outside the link.
    [InlineData("Next [[Go->b]](enchant: \"Next\", (t8n-depart: \"slide-left\"))")]
    public void NothingElseInItsLabelCounts(string source)
    {
      var result = Render(source);
      Assert.Equal("instant dissolve 800", Plays(result));
      Assert.Empty(Layers(result));
    }

    [Theory]
    [InlineData("(t8n-depart: \"slide-left\")+(link: \"Next\")[(goto: \"b\")]")]
    [InlineData("(link: \"Next\")[(goto: \"b\")](enchant: ?link, (t8n-depart: \"slide-left\"))")]
    [InlineData("(t8n-depart: \"slide-left\")(link-show: \"Next\", ?z)|z)[(goto: \"b\")]")]
    [InlineData("(enchant: ?link, (t8n-depart: \"slide-left\"))(link-show: \"Next\", ?z)|z)[(goto: \"b\")]")]
    [InlineData("(link: \"Next\")[(goto: \"b\")](enchant: \"Next\", (t8n-depart: \"slide-left\"))")]
    [InlineData("(link-show: \"Next\", ?z)|z)[(goto: \"b\")](enchant: \"Next\", (t8n-depart: \"slide-left\"))")]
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
    [InlineData("(enchant: \"Next\", (bg: blue)+(t8n-depart: \"slide-left\"))[[Next->b]]")]
    [InlineData("(link-undo: \"Back\")(click: \"Back\", (bg: blue)+(t8n-depart: \"slide-left\"))[hi]")]
    public void OnlyTheTransitionLayerIsMarked(string source)
    {
      var layers = Layers(Render(source));
      Assert.Equal(2, layers.Count);
      Assert.NotNull(layers[0].BackgroundColor);
      Assert.False(layers[0].PassageLink);
      Assert.Equal(new StyleSpec { TransitionDepart = "slideleft", PassageLink = true }, layers[1]);
    }

    [Fact]
    public void InALabel_TheLayerIsInsideTheLink()
    {
      var entries = Render("[[Go Next->b]](enchant: \"Next\", (t8n: \"fade\")+(t8n-time: 5s))").Entries;
      var kinds = new List<BufferedRenderOutput.Kind>();
      foreach (var e in entries) kinds.Add(e.Kind);
      Assert.Equal(new[] { BufferedRenderOutput.Kind.BeginLink, BufferedRenderOutput.Kind.Text, BufferedRenderOutput.Kind.PushStyle,
        BufferedRenderOutput.Kind.Text, BufferedRenderOutput.Kind.PopStyle, BufferedRenderOutput.Kind.EndLink }, kinds);
      // It's also how the text itself appears.
      var layer = entries[2].Style;
      Assert.True(layer.PassageLink);
      Assert.NotEqual(0, layer.TransitionId);
      Assert.Equal(("fade", 5000.0), (layer.Transition, layer.TransitionTime));
    }

    [Fact]
    public void AHostThatTakesFlatLabels_DoesntGetTheLayersInThem()
    {
      Session("(t8n-depart: \"fade\")[[Next->b]](enchant: \"Next\", (t8n-depart: \"slide-left\"))", out var result, OutputFeatures.None);
      Assert.Equal("fade dissolve 800", Plays(result));
      Assert.Single(Layers(result));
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
      changer.ApplyToCommand(link, output => output.Link("Next", "b"), null, aroundLink: true);
      Assert.Equal(new StyleSpec { TransitionDepart = "fade", TransitionTime = 2000, PassageLink = true }, link.Entries[0].Style);

      var hook = new BufferedRenderOutput();
      changer.Apply(hook, output => output.Text("x"));
      Assert.Equal(BufferedRenderOutput.Kind.Text, Assert.Single(hook.Entries).Kind);
    }

    [Fact]
    public void AHostsOwnTransition_IsLeftAsItWas()
    {
      var patch = new HostTransition();
      Changer.FromPatches(patch).ApplyToCommand(new BufferedRenderOutput(), _ => { }, null, aroundLink: true);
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
    [InlineData("(for: each _i, 1)+(t8n: \"fade\")(link-undo: \"x\")")]
    public void ALinkUndosOwnTransition_DoesntPlay(string source) => Assert.Empty(Layers(Render(source)));

    [Fact]
    public void ALinkUndosOwnTransition_LeavesItsPassageTransition()
    {
      var result = Render("(t8n: \"fade\")+(t8n-depart: \"slide-left\")+(t8n-time: 2s)(link-undo: \"Back\")");
      Assert.Equal("slideleft dissolve 2000", Plays(result));
      Assert.Null(Assert.Single(Layers(result)).Transition);
    }

    // Nothing waits when there's no hook transition to delay.
    [Theory]
    [InlineData("(t8n-delay: 2s)+(t8n-skip: 1s)+(t8n-depart: \"slide-left\")[[x->b]]")]
    [InlineData("(t8n-delay: 2s)+(t8n-skip: 1s)+(t8n-depart: \"slide-left\")(link-undo: \"x\")")]
    [InlineData("(t8n: \"fade\")+(t8n-delay: 2s)+(t8n-skip: 1s)+(t8n-depart: \"slide-left\")(link-undo: \"x\")")]
    public void WithNoHookTransition_ALinksLayerHasNoDelayOrSkip(string source)
      => Assert.Equal(new StyleSpec { TransitionDepart = "slideleft", PassageLink = true }, Assert.Single(Layers(Render(source))));

    [Fact]
    public void AStoredChanger_StillPlaysElsewhere()
    {
      var layer = Assert.Single(Layers(Render("(set: $c to (t8n: \"fade\"))$c(link-undo: \"Back\")$c[x]")));
      Assert.Equal("fade", layer.Transition);
      Assert.NotEqual(0, layer.TransitionId);
    }

    [Fact]
    public void ATransitionPutOnALinkUndo_Plays()
    {
      var layer = Assert.Single(Layers(Render("(enchant: ?link, (t8n: \"fade\"))(link-undo: \"x\")")));
      Assert.Equal("fade", layer.Transition);
      Assert.NotEqual(0, layer.TransitionId);
    }

    [Fact]
    public void AHostsOneChanger_LosesOnlyItsTransition()
    {
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var context = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry };
      registry.Context = context;
      context.Store.Set("c", false, HarloweValue.OfChanger(Changer.FromTransition(new StyleSpec { Transition = "fade", TransitionDepart = "slideleft", TransitionTime = 2000 })));
      var output = new BufferedRenderOutput();
      new BodyRenderer(output, registry, context).Render(new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize("$c(link-undo: \"Back\")")));
      Assert.Equal(new StyleSpec { TransitionDepart = "slideleft", TransitionTime = 2000, PassageLink = true }, output.Entries[0].Style);
    }

    [Theory]
    [InlineData("(link: \"go\")+(t8n: \"fade\")(link-undo: \"x\")")]
    [InlineData("(link-reveal: \"go\")+(t8n: \"fade\")(link-undo: \"x\")")]
    [InlineData("(link: \"go\")+(t8n: \"fade\")(link-show: \"x\", ?z)|z)[Z]")]
    public void OnALinkThatALinkShows_ItDoesntPlay(string source)
    {
      var after = AfterClicking("go", source);
      Assert.NotNull(Region(after, "x"));
      Assert.Empty(Layers(after));
    }

    [Theory]
    [InlineData("|a>[go](click: ?a)+(t8n: \"fade\")(link-undo: \"x\")")]
    [InlineData("|a>[go](click-append: ?a)+(t8n: \"fade\")(link-undo: \"x\")")]
    [InlineData("|a>[go](click: ?a)+(t8n: \"fade\")(link-show: \"x\", ?z)|z)[Z]")]
    [InlineData("|a>[go](mouseover: ?a)+(t8n: \"fade\")(link-undo: \"x\")")]
    [InlineData("|a>[go](mouseout-append: ?a)+(t8n: \"fade\")(link-show: \"x\", ?z)|z)[Z]")]
    public void OnALinkThatAClickOrHoverMacroShows_ItPlays(string source)
    {
      var layer = Assert.Single(Layers(AfterClicking("go", source)));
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
    [InlineData("(link-undo: \"Back\", \"[[Next->b]]\")(enchant: \"Back\", (t8n-depart: \"slide-left\"))(forget-undos: -1)", "instant dissolve 800")]
    [InlineData("(link-undo: \"Back\", \"[[Next->b]]\")(change: \"Back\", (t8n-depart: \"slide-left\"))(forget-undos: -1)", "instant dissolve 800")]
    public void OnceItsSecondStringShows_TheLinksPassageTransitionIsGone(string source, string plays) => Assert.Equal(plays, Plays(Render(source)));

    [Theory]
    [InlineData("(t8n: \"fade\")(link-undo: \"Back\", \"x\")(forget-undos: -1)")]
    [InlineData("(t8n: \"fade\")+(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"x\")(forget-undos: -1)")]
    [InlineData("(for: each _i, 1)+(t8n: \"fade\")(link-undo: \"Back\", \"x\")(forget-undos: -1)")]
    public void OnceItsSecondStringShows_TheTransitionPlaysOnIt(string source)
    {
      var layer = Assert.Single(Layers(Render(source)));
      Assert.Equal("fade", layer.Transition);
      Assert.NotEqual(0, layer.TransitionId);
      Assert.False(layer.PassageLink);
    }

    [Fact]
    public void WhenAClickForgets_TheTransitionPlaysOnTheSecondString_InsideItsOwnStyles()
    {
      var layers = Layers(AfterClicking("go", "(text-style: \"bold\")+(t8n: \"fade\")+(t8n-delay: 1s)+(t8n-time: 3s)(link-undo: \"Back\", \"x\")(link: \"go\")[(forget-undos: -1)]"));
      Assert.Equal(2, layers.Count);
      Assert.True(layers[0].Bold);
      Assert.Equal(("fade", 1000.0, 3000.0), (layers[1].Transition, layers[1].TransitionDelay, layers[1].TransitionTime));
      Assert.NotEqual(0, layers[1].TransitionId);
    }

    [Fact]
    public void AClickShowsTheLinkItWas_EvenWithNothingLeftToUndo()
    {
      var session = Session("(link: \"go\")+(t8n-depart: \"slide-left\")(link-undo: \"Back\", \"x\")(forget-undos: -1)", out var before);
      var after = session.DispatchEvent(Region(before, "go"));
      Assert.Equal("slideleft dissolve 800", Plays(after));
      Assert.NotNull(Region(session.DispatchEvent(Region(after, "Back")), "Back"));
    }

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
