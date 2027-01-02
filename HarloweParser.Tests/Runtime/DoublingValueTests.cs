using System.Diagnostics;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>A value added to itself doubles, so a few dozen passes would use up the host's memory. Each is an error in the prose long before that.</summary>
  public class DoublingValueTests
  {
    private static RenderResult Render(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42).Render();
    }

    private static string FirstError(RenderResult page) => page.Entries.Find(entry => entry.Kind == BufferedRenderOutput.Kind.Error)?.Content;

    [Theory]
    [InlineData("\"ab\"", "$x + $x", "I can't make a string longer than")]
    [InlineData("(a: 1)", "$x + $x", "I can't put more than")]
    [InlineData("(a: 1)", "(a: ...$x, ...$x)", "I can't put more than")]
    [InlineData("\"ab\"", "(joined: \"\", $x, $x)", "(joined:)")]
    public void DoublingStops(string start, string step, string error)
    {
      var clock = Stopwatch.StartNew();
      var page = Render($"(set: $x to {start})(for: each _i, ...(range: 1, 40))[(set: $x to {step})](print: $x's length > 1000)");
      Assert.StartsWith(error, FirstError(page));
      Assert.Equal("true", page.Entries[page.Entries.Count - 1].Content);
      Assert.True(clock.ElapsedMilliseconds < 20000, $"took {clock.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("(print: (a: ...(str-repeated: 5000000, \"x\"))'s length)")]
    [InlineData("(print: (a: ...(str-repeated: 3000000, \"x\"), ...(str-repeated: 3000000, \"x\"))'s length)")]
    [InlineData("(for: each _c, ...(str-repeated: 5000000, \"x\"))[y]")]
    [InlineData("(print: some of (str-repeated: 16000000, \"x\") is \"z\")")]
    public void SpreadingALongStringStops(string body) => Assert.StartsWith("I can't put more than", FirstError(Render(body)));

    [Theory]
    [InlineData("(print: (words: (str-repeated: 8000000, \"x \"))'s length)")]
    [InlineData("(print: (words: (str-repeated: 200000, \"x \") + \"x\")'s length)")]
    public void ManyWordsStop(string body) => Assert.StartsWith("(words:) can't make", FirstError(Render(body)));

    [Theory]
    [InlineData("(print: (words: (str-repeated: 200000, \"x \"))'s length)", "200000")]
    [InlineData("(print: start of (str-repeated: 5000000, \"x\") is \"x\")", "true")]
    [InlineData("(print: (a: ...(str-repeated: 100000, \"x\"))'s length)", "100000")]
    [InlineData("(print: ((str-repeated: 1000000, \"x\") + \"y\")'s length)", "1000001")]
    [InlineData("(print: ((range: 1, 200000) + (range: 1, 200000))'s length)", "400000")]
    public void LargeValuesStillWork(string body, string expected) => Assert.Equal(expected, Render(body).Entries[0].Content);
  }
}
