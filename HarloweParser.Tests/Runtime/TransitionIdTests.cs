using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// <see cref="StyleSpec.TransitionId"/>: a new id each time a hook with a
  /// transition renders anew, the same one while it stays shown, and 0 where
  /// there's nothing for a host to play.
  /// </summary>
  public class TransitionIdTests
  {
    private static HarloweStory Story(params (string name, string body)[] passages)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      foreach (var (name, body) in passages)
        story.AddPassage(new HarlowePassage { Name = name, RawBody = body });
      story.StartNode = story.GetPassage(passages[0].name).Pid;
      return story;
    }

    // The ids of the layers that name a hook transition, in page order.
    private static List<long> Ids(RenderResult result)
    {
      var ids = new List<long>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle && entry.Style?.Transition != null) ids.Add(entry.Style.TransitionId);
      return ids;
    }

    private static List<StyleSpec> Layers(RenderResult result)
    {
      var layers = new List<StyleSpec>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle) layers.Add(entry.Style);
      return layers;
    }

    private static string FirstRegion(RenderResult result)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) return entry.Region.Id;
      return null;
    }

    [Fact]
    public void AHookWithATransitionHasAnId()
    {
      var ids = Ids(new StorySession(Story(("Start", "(t8n: \"dissolve\")[x]"))).Render());
      Assert.Single(ids);
      Assert.NotEqual(0, ids[0]);
    }

    [Fact]
    public void HooksSharingOneChangerHaveTheirOwnIds()
    {
      var ids = Ids(new StorySession(Story(("Start", "(set: $t to (t8n: \"dissolve\"))$t[a]$t[b]"))).Render());
      Assert.Equal(2, ids.Count);
      Assert.NotEqual(0, ids[0]);
      Assert.NotEqual(0, ids[1]);
      Assert.NotEqual(ids[0], ids[1]);
    }

    [Fact]
    public void EachPassOfAForLoopHasItsOwnId()
    {
      var ids = Ids(new StorySession(Story(("Start", "(t8n: \"dissolve\")+(for: each _i, 1, 2)[_i]"))).Render());
      Assert.Equal(2, ids.Count);
      Assert.NotEqual(ids[0], ids[1]);
    }

    [Fact]
    public void AnInPlaceResultKeepsTheIdsOfWhatStaysShown()
    {
      var session = new StorySession(Story(("Start", "(t8n: \"dissolve\")[x](link: \"go\")[y]")));
      var page = session.Render();
      var before = Ids(page);
      var after = session.DispatchEvent(FirstRegion(page));
      Assert.True(after.InPlace);
      Assert.Equal(before, Ids(after));
    }

    [Theory]
    [InlineData("(t8n: \"dissolve\")[x](link: \"go\")[(t8n: \"pulse\")[y]]")]
    [InlineData("(t8n: \"dissolve\")[x](t8n: \"pulse\")+(link: \"go\")[y]")]
    [InlineData("(t8n: \"dissolve\")[x]|a)[(t8n: \"pulse\")[y]](link: \"go\")[(show: ?a)]")]
    public void ARevealedHookGetsANewId(string source)
    {
      var session = new StorySession(Story(("Start", source)));
      var page = session.Render();
      var before = Ids(page);
      Assert.Single(before);
      var after = Ids(session.DispatchEvent(FirstRegion(page)));
      Assert.Equal(2, after.Count);
      Assert.Equal(before[0], after[0]);
      Assert.NotEqual(0, after[1]);
      Assert.NotEqual(before[0], after[1]);
    }

    [Fact]
    public void ARerunGetsANewId()
    {
      var session = new StorySession(Story(("Start", "|a>[(t8n: \"dissolve\")[x]](link: \"again\")[(rerun: ?a)]")));
      var page = session.Render();
      var before = Ids(page);
      var after = Ids(session.DispatchEvent(FirstRegion(page)));
      Assert.Single(before);
      Assert.Single(after);
      Assert.NotEqual(0, after[0]);
      Assert.NotEqual(before[0], after[0]);
    }

    [Fact]
    public void ATimedHookGetsAnIdWhenItRenders()
    {
      var session = new StorySession(Story(("Start", "(t8n: \"dissolve\")+(after: 100ms)[x]")));
      Assert.Empty(Ids(session.Render()));
      RenderResult shown = null;
      for (int i = 0; i < 20 && shown == null; i++) shown = session.Tick(16);
      Assert.NotNull(shown);
      var ids = Ids(shown);
      Assert.Single(ids);
      Assert.NotEqual(0, ids[0]);
    }

    [Fact]
    public void EachTargetOfARevisionGetsItsOwnId()
    {
      var ids = Ids(new StorySession(Story(("Start", "|a>[1]|a>[2](t8n: \"dissolve\")+(replace: ?a)[z]"))).Render());
      Assert.Equal(2, ids.Count);
      Assert.NotEqual(0, ids[0]);
      Assert.NotEqual(0, ids[1]);
      Assert.NotEqual(ids[0], ids[1]);
    }

    [Fact]
    public void ANewPassageUndoAndALoadRenderNewIds()
    {
      var session = new StorySession(Story(("Start", "(t8n: \"dissolve\")[x]"), ("Next", "(t8n: \"dissolve\")[y]")));
      var seen = new List<long>(Ids(session.Render()));
      seen.AddRange(Ids(session.Goto("Next")));
      Assert.True(session.SaveGame("slot"));
      Assert.True(session.Undo());
      seen.AddRange(Ids(session.Render()));
      Assert.True(session.LoadGame("slot"));
      seen.AddRange(Ids(session.Render()));
      Assert.Equal(4, seen.Count);
      for (int i = 1; i < seen.Count; i++) Assert.True(seen[i] > seen[i - 1], "Ids should only grow, but " + seen[i] + " came after " + seen[i - 1] + ".");
    }

    [Theory]
    [InlineData("(t8n-depart: \"dissolve\")+(t8n-arrive: \"instant\")[[Next]]")]
    [InlineData("(t8n-time: 2s)[[Next]]")]
    [InlineData("|a>[x](click: ?a, (t8n: \"dissolve\"))[y]")]
    [InlineData("(click: \"x\", (t8n: \"dissolve\"))[y]x")]
    public void NothingToPlayHasNoId(string source)
    {
      var layers = Layers(new StorySession(Story(("Start", source), ("Next", "N"))).Render());
      Assert.NotEmpty(layers);
      foreach (var layer in layers) Assert.Equal(0, layer.TransitionId);
    }

    [Theory]
    [InlineData("{(t8n: \"dissolve\")[x]}")]
    [InlineData("(set: $m to (macro: [(output:)[(t8n: \"dissolve\")[x]]]))($m:)")]
    public void AHookBuiltAsideGetsItsIdOnThePage(string source)
    {
      var ids = Ids(new StorySession(Story(("Start", source))).Render());
      Assert.Single(ids);
      Assert.NotEqual(0, ids[0]);
    }

    // 3.3.9 plays an enchantment's transition expedited by the time since its
    // target, or the element around it, was rendered into: in full on what the
    // same render made, already over on what was shown before.
    [Theory]
    [InlineData("|a>[x](enchant: ?a, (t8n: \"dissolve\"))")]
    [InlineData("(enchant: ?a, (t8n: \"dissolve\"))|a>[x]")]
    [InlineData("|a>[x](change: ?a, (t8n: \"dissolve\"))")]
    [InlineData("(enchant: ?page, (t8n: \"dissolve\"))x")]
    [InlineData("(enchant: ?link, (t8n: \"dissolve\"))(link: \"go\")[y]")]
    public void AnEnchantmentOnWhatTheSameRenderMadeHasAnId(string source)
    {
      var ids = Ids(new StorySession(Story(("Start", source))).Render());
      Assert.Single(ids);
      Assert.NotEqual(0, ids[0]);
    }

    [Fact]
    public void EachTextMatchOfAnEnchantmentHasItsOwnId()
    {
      var ids = Ids(new StorySession(Story(("Start", "(enchant: \"x\", (t8n: \"dissolve\"))x and x"))).Render());
      Assert.Equal(2, ids.Count);
      Assert.NotEqual(0, ids[0]);
      Assert.NotEqual(0, ids[1]);
      Assert.NotEqual(ids[0], ids[1]);
    }

    [Theory]
    [InlineData("|a>[x](enchant: ?a, (t8n: \"dissolve\"))(link: \"go\")[y]")]
    [InlineData("(enchant: \"x\", (t8n: \"dissolve\"))x and x(link: \"go\")[y]")]
    [InlineData("|a>[x](change: ?a, (t8n: \"dissolve\"))(link: \"go\")[y]")]
    public void AnEnchantmentKeepsItsIdsOnLaterPasses(string source)
    {
      var session = new StorySession(Story(("Start", source)));
      var page = session.Render();
      var before = Ids(page);
      Assert.NotEmpty(before);
      var after = session.DispatchEvent(FirstRegion(page));
      Assert.Equal(before, Ids(after));
    }

    [Theory]
    [InlineData("|a>[x](link: \"go\")[(enchant: ?a, (t8n: \"dissolve\"))]")]
    [InlineData("|a>[x](link: \"go\")[(change: ?a, (t8n: \"dissolve\"))]")]
    [InlineData("x(link: \"go\")[(enchant: \"x\", (t8n: \"dissolve\"))]")]
    public void AnEnchantmentOnWhatWasShownBeforeHasNoId(string source)
    {
      var session = new StorySession(Story(("Start", source)));
      var page = session.Render();
      var after = Ids(session.DispatchEvent(FirstRegion(page)));
      Assert.Single(after);
      Assert.Equal(0, after[0]);
    }

    [Fact]
    public void AnEnchantmentOnWhatAClickRevealsHasAnId()
    {
      var session = new StorySession(Story(("Start", "(enchant: ?b, (t8n: \"dissolve\"))(link: \"go\")[|b>[y]]")));
      var page = session.Render();
      Assert.Empty(Ids(page));
      var after = Ids(session.DispatchEvent(FirstRegion(page)));
      Assert.Single(after);
      Assert.NotEqual(0, after[0]);
    }

    [Fact]
    public void AnEnchantmentGetsANewIdWhenItsHookIsRenderedInto()
    {
      // 3.3.9 dates the hook an (append:) renders into, so the enchantment on
      // it plays again.
      var session = new StorySession(Story(("Start", "|a>[x](enchant: ?a, (t8n: \"dissolve\"))(link: \"go\")[(append: ?a)[y]]")));
      var page = session.Render();
      var before = Ids(page);
      var after = Ids(session.DispatchEvent(FirstRegion(page)));
      Assert.Single(before);
      Assert.Single(after);
      Assert.NotEqual(0, after[0]);
      Assert.NotEqual(before[0], after[0]);
    }

    [Fact]
    public void CloneEqualsAndHashCarryTheId()
    {
      var layer = new StyleSpec { Transition = "dissolve", TransitionId = 7 };
      var copy = layer.Clone();
      Assert.Equal(7, copy.TransitionId);
      Assert.Equal(layer, copy);
      Assert.Equal(layer.GetHashCode(), copy.GetHashCode());
      copy.TransitionId = 8;
      Assert.NotEqual(layer, copy);
    }

    [Fact]
    public void AChangerValueCarriesNoId()
    {
      // A changer compares by its fields, so two of the same are equal however
      // many hooks they've rendered.
      var session = new StorySession(Story(("Start", "(set: $a to (t8n: \"dissolve\"))(set: $b to (t8n: \"dissolve\"))$a[x]$b[y](print: $a is $b)")));
      Assert.EndsWith("true", session.Render().Text);
    }
  }
}
