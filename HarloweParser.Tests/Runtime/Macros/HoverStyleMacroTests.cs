using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary><c>(hover-style:)</c>, with real 3.3.9's results. The bench's <c>hover</c> suite has the combinations.</summary>
  public class HoverStyleMacroTests
  {
    private static List<BufferedRenderOutput.Entry> Entries(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42).Render().Entries;
    }

    private static List<StyleSpec> Layers(string body)
    {
      var layers = new List<StyleSpec>();
      foreach (var e in Entries(body))
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) layers.Add(e.Style);
      return layers;
    }

    [Fact]
    public void Hovered_IsTheLayerWithTheHoverStylesOverIt()
    {
      var layer = Assert.Single(Layers("(hover-style: (text-colour: 'red')+(text-rotate: 10))+(text-colour: 'blue')+(text-style: 'bold')+(text-rotate: 30)[x]"));
      Assert.Equal("blue", layer.Color);
      Assert.Equal("red", layer.Hover.Color);
      var hovered = layer.Hovered();
      Assert.Equal("red", hovered.Color);
      Assert.True(hovered.Bold);
      Assert.Equal(new[] { new TextRotation(RotationAxis.Z, 30), new TextRotation(RotationAxis.Z, 10) }, hovered.Rotations);
      Assert.Null(hovered.Hover);
      Assert.Equal("blue", layer.Color);
      Assert.Same(hovered, hovered.Hovered());
    }

    [Theory]
    [InlineData("(hover-style: (text-colour: 'red'))+(hover-style: (text-style: 'bold'))[x]", null, true)]
    [InlineData("(hover-style: (text-colour: 'red'))+(text-style: 'none')[x]", "red", false)]
    [InlineData("(hover-style: (text-style: 'bold')+(text-style: 'none')+(text-colour: 'red'))[x]", "red", false)]
    public void TheLastOneWins_AndNoneLeavesIt(string body, string colour, bool bold)
    {
      var hover = Assert.Single(Layers(body)).Hover;
      Assert.Equal(colour, hover.Color);
      Assert.Equal(bold, hover.Bold);
    }

    [Theory]
    [InlineData("(hover-style: (text-colour: 'red'))[[x->test]]")]
    [InlineData("[[x->test]](enchant: ?link, (hover-style: (text-colour: 'red')))")]
    [InlineData("(link: 'x', (hover-style: (text-colour: 'red')))[y]")]
    [InlineData("|a>[x](change: ?a, (hover-style: (text-colour: 'red')))")]
    public void ItReachesLinksAndNamedHooks(string body)
      => Assert.Equal("red", Assert.Single(Layers(body)).Hover.Color);

    /// <summary>On a <c>(link:)</c>, it's the hook's that the link shows, as every changer is.</summary>
    [Fact]
    public void ComposedWithALink_ItWaitsForTheHook()
      => Assert.Empty(Layers("(hover-style: (text-colour: 'red'))+(link: 'x')[y]"));

    [Theory]
    [InlineData("(button:)")]
    [InlineData("(transition: 'fade')")]
    [InlineData("(if: true)")]
    [InlineData("(hidden:)")]
    [InlineData("(link: 'a')")]
    [InlineData("(hover-style: (bg: red))")]
    [InlineData("(bg: red)+(verbatim:)")]
    public void AChangerThatDoesMoreThanStyle_IsAnError(string changer)
      => Assert.Contains(Entries("(hover-style: " + changer + ")[x]"),
        e => e.Kind == BufferedRenderOutput.Kind.Error && e.Content.Contains("must only change the hook's style"));

    [Fact]
    public void AStoredOne_ComesBackFromASave()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "(set: $c to (hover-style: (text-colour: red)+(text-style: 'bold')))" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "$c[x]" });
      story.StartNode = story.GetPassage("a").Pid;
      var session = new StorySession(story, 42);
      session.Render();
      session.Goto("b");
      string save = session.SaveGameToString();
      var other = new StorySession(story, 42);
      Assert.True(other.LoadGameFromString(save));
      Assert.Equal(Layers("(hover-style: (text-colour: red)+(text-style: 'bold'))[x]")[0],
        other.Render().Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.PushStyle).Style);
    }
  }
}
