using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// What a <c>(change:)</c> does to the hooks and text written after it:
  /// it reaches those in its own piece of source and the ones around that, but
  /// nothing inside a later hook or printed later. Measured on 3.3.9.
  /// </summary>
  public class ChangeLaterTests
  {
    /// <summary>The page with each opacity layer in brackets: <c>{1:x}y</c>.</summary>
    private static string Page(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var entry in page.Entries)
        switch (entry.Kind)
        {
          case BufferedRenderOutput.Kind.Text:
          case BufferedRenderOutput.Kind.Link: text.Append(entry.Content); break;
          case BufferedRenderOutput.Kind.Error: text.Append("!"); break;
          case BufferedRenderOutput.Kind.PushStyle: text.Append("{" + (entry.Style.Opacity * 10)?.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"); break;
          case BufferedRenderOutput.Kind.PopStyle: text.Append("}"); break;
        }
      return text.ToString();
    }

    private static StorySession Session(string body, string header = null)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      if (header != null) story.AddPassage(new HarlowePassage { Name = "top", RawBody = header, Tags = new List<string> { "header" } });
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42);
    }

    [Theory]
    [InlineData("(change: ?a, (opacity: 0.1))|a>[x]", "{1:x}")]
    [InlineData("|a>[w](change: ?a, (opacity: 0.1))|a>[x]|b>[y]", "{1:w}{1:x}y")]
    [InlineData("[(change: ?a, (opacity: 0.1))]|a>[x]", "{1:x}")]
    [InlineData("(change: ?a, (opacity: 0.1))[|a>[x]]", "x")]
    [InlineData("(change: ?a, (opacity: 0.1))(print: \"|a>[x]\")", "x")]
    [InlineData("(change: ?a, (opacity: 0.1))|a>[x](replace: ?a)[y]", "{1:y}")]
    [InlineData("(change: ?a, (opacity: 0.1))|a)[x](show: ?a)", "{1:x}")]
    [InlineData("(change: ?a, (opacity: 0.1))|a>[x](change: ?a, (opacity: 0.2))", "{1:{2:x}}")]
    [InlineData("(change: ?a, (opacity: 0.1))(change: ?a, (opacity: 0.2))|a>[x]", "{1:{2:x}}")]
    [InlineData("(change: ?a, (opacity: 0.1))(enchant: ?a, (opacity: 0.2))|a>[x]", "{1:{2:x}}")]
    [InlineData("|a>[w](change: ?a, via (opacity: pos / 10))|a>[x]|a>[y]", "{1:w}{2:x}{3:y}")]
    [InlineData("(for: each _i, 1, 2)[(change: ?a, (opacity: _i / 10))|a>[x]]", "{1:{2:x}}{2:x}")]
    [InlineData("(change: ?a's 2nd, (opacity: 0.1))|a>[x]|a>[y]", "x{1:y}")]
    public void AHookWrittenLater_IsReached(string body, string expected)
      => Assert.Equal(expected, Page(Session(body).Render()));

    [Theory]
    [InlineData("(change: \"x\", (opacity: 0.1))x|a>[x]", "{1:x}x")]
    [InlineData("x(change: \"x\", (opacity: 0.1))yx", "{1:x}y{1:x}")]
    [InlineData("(change: \"x\", (opacity: 0.1))(print: \"x\")x", "x{1:x}")]
    [InlineData("(change: \"x\", (opacity: 0.1))`x`", "{1:x}")]
    [InlineData("(change: \"5\", (opacity: 0.1))(print: 5)5", "5{1:5}")]
    public void TextWrittenLater_IsReached(string body, string expected)
      => Assert.Equal(expected, Page(Session(body).Render()));

    [Theory]
    [InlineData("|a>[(change: ?a, (opacity: 0.1))x]", "{1:x}")]
    [InlineData("|a>[x(change: ?a, (opacity: 0.1))y]", "{1:xy}")]
    public void TheHookItIsIn_IsReached(string body, string expected)
      => Assert.Equal(expected, Page(Session(body).Render()));

    [Fact]
    public void AHeaders_ReachesThePassage()
      => Assert.Equal("{1:x}y", Page(Session("|a>[x]y", header: "(change: ?a, (opacity: 0.1))").Render()));

    [Fact]
    public void WhatAClickShows_IsNotReached()
    {
      var session = Session("(change: ?a, (opacity: 0.1))|a>[x](link: \"p\")[|a>[y]]");
      var page = session.Render();
      page = session.DispatchEvent(page.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.BeginInteractive).Region.Id);
      Assert.Equal("{1:x}y", Page(page));
    }

    /// <summary>Not 3.3.9's: there the styled hook loses its own changer, which is an error.</summary>
    [Theory]
    [InlineData("(change: ?a, (opacity: 0.1))(if: false)|a>[x]", "")]
    [InlineData("(change: ?a, (opacity: 0.1))(opacity: 0.2)|a>[x]", "{1:{2:x}}")]
    public void AHookWithItsOwnChanger_KeepsIt(string body, string expected)
      => Assert.Equal(expected, Page(Session(body).Render()));
  }
}
