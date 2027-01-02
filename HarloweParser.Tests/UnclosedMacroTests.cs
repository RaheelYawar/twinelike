using System.Diagnostics;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests
{
  /// <summary>A macro with no <c>)</c> is text, and what follows its name is ordinary markup. Measured on 3.3.9.</summary>
  public class UnclosedMacroTests
  {
    private static RenderResult Render(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "" });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42).Render();
    }

    /// <summary>The page's text, with <c>!</c> for an error and a passage link in angle brackets.</summary>
    private static string Shown(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Link) text.Append("<" + entry.Content + ">");
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append("!");
      return text.ToString();
    }

    [Theory]
    [InlineData("(Note: this is prose.\nNext line.", "(Note: this is prose.\nNext line.")]
    [InlineData("(note: a [[b->b]] c", "(note: a <b> c")]
    [InlineData("x (print: 1", "x (print: 1")]
    [InlineData("(print:", "(print:")]
    [InlineData("($m: 1", "($m: 1")]
    [InlineData("(print: 1 (print: 2)", "(print: 1 2")]
    [InlineData("(print: (print: 2)", "(print: 2")]
    [InlineData("(print: 1, [b](c: 2) d", "(print: 1, b! d")]
    [InlineData("(print: \"a) b", "(print: \"a) b")]
    [InlineData("(if: true)[x](else: [y]", "x(else: y")]
    [InlineData("(set: $a to 1 \\)", "(set: 0 to 1 \\)")]
    public void AtTheEndOfAPassage(string body, string expected) => Assert.Equal(expected, Shown(Render(body)));

    [Theory]
    [InlineData("[(print: 1] b", "(print: 1 b")]
    [InlineData("|a>[x (print: 1] b", "x (print: 1 b")]
    [InlineData("(if: true)[a (print: 1 b] c)", "a (print: 1 b c)")]
    [InlineData("[(print: 1 ]) b", "(print: 1 ) b")]
    [InlineData("[(print: (a: 1] b", "(print: (a: 1 b")]
    [InlineData("(print: [(print: 1]) b", "(print: 1 b")]
    public void AtTheEndOfAHook(string body, string expected) => Assert.Equal(expected, Shown(Render(body)));

    [Theory]
    [InlineData("(print: 1 ]) b", "! b")]
    [InlineData("[a (print: \"]\") b]", "a ] b")]
    [InlineData("(print: [a]) b", "a b")]
    public void AMacroThatCloses_IsStillAMacro(string body, string expected) => Assert.Equal(expected, Shown(Render(body)));

    /// <summary>Going back to read an opener as text must not make long input quadratic.</summary>
    [Theory]
    [InlineData("(a: ")]
    [InlineData("(a: \"")]
    [InlineData("(a: [")]
    [InlineData("(a: \"(b: '")]
    [InlineData("[(a: 1]")]
    [InlineData("(a: [[")]
    [InlineData("[(a: [(b: 1]")]
    public void ManyOfThem_AreReadInTime(string piece)
    {
      var body = new StringBuilder();
      for (int i = 0; i < 20000; i++) body.Append(piece);
      var watch = Stopwatch.StartNew();
      new Tokens.HarloweTokenizer().Tokenize(body.ToString());
      Assert.True(watch.ElapsedMilliseconds < 5000, piece + " took " + watch.ElapsedMilliseconds + " ms");
    }
  }
}
