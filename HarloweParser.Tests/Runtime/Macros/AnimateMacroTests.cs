using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary><c>(animate:)</c>. What it reaches and refuses is as 3.3.9 measured. The bench's <c>spans/animate</c> set has more.</summary>
  public class AnimateMacroTests
  {
    private static StorySession Open(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42);
    }

    /// <summary>Each transition on the page, as its name, time, delay and skip.</summary>
    private static string Transitions(RenderResult page)
    {
      var found = new List<string>();
      foreach (var layer in Layers(page)) found.Add($"{layer.Transition} {layer.TransitionTime ?? 800} {layer.TransitionDelay ?? 0} {layer.TransitionSkip ?? 0}");
      return string.Join("; ", found);
    }

    private static List<StyleSpec> Layers(RenderResult page)
    {
      var found = new List<StyleSpec>();
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle && entry.Style?.Transition != null) found.Add(entry.Style);
      return found;
    }

    private static bool HasError(RenderResult page) => page.Entries.Exists(entry => entry.Kind == BufferedRenderOutput.Kind.Error);

    private static string FirstRegion(RenderResult result)
      => result.Entries.Find(entry => entry.Kind == BufferedRenderOutput.Kind.BeginInteractive).Region.Id;

    [Theory]
    [InlineData("|a>[x](animate: ?a, \"pulse\")", "pulse 800 0 0")]
    [InlineData("(animate: ?a, \"Slide-Left\", 2s)|a>[x]", "slideleft 2000 0 0")]
    [InlineData("|a>[x](t8n-time: 3s)+(t8n-delay: 1s)+(t8n-skip: 5ms)(animate: ?a, \"pulse\", 2s)", "pulse 3000 1000 5")]
    [InlineData("|a>[x](t8n: \"blur\")(animate: ?a, \"pulse\")", "pulse 800 0 0")]
    [InlineData("|a>[x](if: false)(animate: ?a, \"pulse\")", "pulse 800 0 0")]
    [InlineData("|a>[x](animate: ?a, \"pulse\")(animate: ?a, \"blur\")", "pulse 800 0 0; blur 800 0 0")]
    [InlineData("|a)[x](animate: ?a, \"pulse\")(show: ?a)", "pulse 800 0 0")]
    [InlineData("|a)[x](animate: ?a, \"pulse\")", "")]
    [InlineData("|a>[](animate: ?a, \"pulse\")", "")]
    [InlineData("|a>[x](animate: ?a, \"pulse\")(replace: ?a)[y]", "pulse 800 0 0")]
    [InlineData("[[x->b]](animate: ?link, \"pulse\")", "pulse 800 0 0")]
    public void WhatItPlays(string body, string expected)
    {
      var page = Open(body).Render();
      Assert.Equal(expected, Transitions(page));
      Assert.False(HasError(page));
    }

    [Theory]
    [InlineData("(animate: \"x\", \"pulse\")")]
    [InlineData("(animate: ?a, \"instant\")")]
    [InlineData("(animate: ?a, \"nope\")")]
    [InlineData("(animate: ?a, \"pulse\", 0)")]
    [InlineData("(animate: ?a)")]
    [InlineData("(set: $c to (animate: ?a, 5))")]
    public void WhatItRefuses(string macro)
    {
      var page = Open("|a>[x]" + macro).Render();
      Assert.True(HasError(page));
      Assert.Equal("", Transitions(page));
    }

    /// <summary>A host plays a transition when it sees a new id, so each run needs one, and the last run's layer goes.</summary>
    [Fact]
    public void EachRunPlaysAgain()
    {
      var session = Open("(t8n: \"fade\")|a>[x](link-repeat: \"p\")[(animate: ?a, \"pulse\")](link-repeat: \"q\")[.]");
      var page = session.Render();
      Assert.Equal("fade 800 0 0", Transitions(page));
      var ids = new HashSet<long>();
      for (int i = 0; i < 5; i++)
      {
        page = session.DispatchEvent(FirstRegion(page));
        Assert.Equal("pulse 800 0 0; fade 800 0 0", Transitions(page));
        Assert.True(ids.Add(Layers(page)[0].TransitionId));
      }
      Assert.DoesNotContain(0, ids);
    }

    [Fact]
    public void AnotherClickDoesNotPlayItAgain()
    {
      var session = Open("|a>[x](animate: ?a, \"pulse\")(link-repeat: \"q\")[.]");
      var page = session.Render();
      long id = Layers(page)[0].TransitionId;
      Assert.NotEqual(0, id);
      Assert.Equal(id, Layers(session.DispatchEvent(FirstRegion(page)))[0].TransitionId);
    }

    // A finished one leaves nothing behind in 3.3.9, so a new one takes its place.
    [Theory]
    [InlineData("?a")]
    [InlineData("?page")]
    [InlineData("?passage")]
    [InlineData("?link")]
    [InlineData("?a + ?page")]
    [InlineData("?a's chars")]
    [InlineData("?page's chars's 1st")]
    [InlineData("?page's lines")]
    public void AnimatingAgain_DoesNotPileUp(string target)
    {
      var session = Open($"|a>[z] q\n(text-style: \"bold\")[r] s\n(link-repeat: \"again\")[(animate: {target}, \"pulse\")]");
      var page = session.Render();
      var layers = new List<int>();
      for (int i = 0; i < 6; i++)
      {
        page = session.DispatchEvent(page.Entries.FindLast(e => e.Kind == BufferedRenderOutput.Kind.BeginInteractive).Region.Id);
        layers.Add(Layers(page).Count);
      }
      Assert.True(layers[0] > 0);
      Assert.Equal(layers[1], layers[5]);
    }
  }
}
