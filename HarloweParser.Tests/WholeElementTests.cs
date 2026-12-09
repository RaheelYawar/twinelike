using System.Collections.Generic;
using System.Text;
using Harlowe.Ast.Body;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Tokens;
using Harlowe.Twee;
using Xunit;

namespace Harlowe.Tests
{
  /// <summary>
  /// <c>&lt;script&gt;</c>, <c>&lt;style&gt;</c> and <c>&lt;textarea&gt;</c>
  /// taken whole, by reference's <c>scriptStyleTag</c> pattern in
  /// <c>ts/markup/patterns.ts</c>, so nothing inside is read as Harlowe code.
  /// Each rendering case was recorded on the Harlowe 3.3.9 build.
  /// </summary>
  public class WholeElementTests
  {
    private static IReadOnlyList<Token> Tokenize(string src) => new HarloweTokenizer().Tokenize(src);

    private static PassageBody Parse(string src) => new HarloweBodyParser().Parse(Tokenize(src), src);

    private static string Html(IReadOnlyList<Token> tokens)
    {
      var html = new List<string>();
      foreach (var token in tokens)
        if (token.Type == TokenType.HtmlTag) html.Add(token.Value);
      return string.Join(" | ", html);
    }

    private static RenderResult Render(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story).Render();
    }

    /// <summary>The events, compactly: <c>Html(…)</c>, <c>'text'</c>, and <c>[</c> <c>]</c> around a style.</summary>
    private static string Events(RenderResult result)
    {
      var sb = new StringBuilder();
      foreach (var e in result.Entries)
      {
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Html: sb.Append("Html(" + e.Content + ") "); break;
          case BufferedRenderOutput.Kind.Text: sb.Append("'" + e.Content + "' "); break;
          case BufferedRenderOutput.Kind.PushStyle: sb.Append("[ "); break;
          case BufferedRenderOutput.Kind.PopStyle: sb.Append("] "); break;
          default: sb.Append(e.Kind + " "); break;
        }
      }
      return sb.ToString().TrimEnd();
    }

    [Theory]
    [InlineData("<script>(set: $x to 1)[[a]]</script>", "<script>(set: $x to 1)[[a]]</script>")]
    [InlineData("<style>p { color: red }</style>", "<style>p { color: red }</style>")]
    [InlineData("<textarea>''b'' (print: 1) |h>[x]</textarea>", "<textarea>''b'' (print: 1) |h>[x]</textarea>")]
    [InlineData("<StYlE>x</sTyLe>", "<StYlE>x</sTyLe>")]
    [InlineData("<script type=\"a>b\">x</script>", "<script type=\"a>b\">x</script>")]
    [InlineData("<scripted>y</script>", "<scripted>y</script>")]
    [InlineData("<script src=\"x.js\"/>b <script>x</script>", "<script src=\"x.js\"/>b <script>x</script>")]
    public void TheElement_IsOneToken(string source, string html)
    {
      Assert.Equal(html, Html(Tokenize(source)));
    }

    [Theory]
    [InlineData("<script>x</script >", "<script> | </script >")]
    [InlineData("<style>x", "<style>")]
    [InlineData("<textarea>x</style>", "<textarea> | </style>")]
    public void WithoutItsEndTag_TheOpeningTagIsAnOrdinaryTag(string source, string html)
    {
      Assert.Equal(html, Html(Tokenize(source)));
    }

    [Theory]
    [InlineData("a<script src=\"x.js\"/>b <script>x</script>c", "'a' Html(<script src=\"x.js\"/>b <script>x</script>) 'c'")]
    [InlineData("x<scripted>y</script>z", "'x' Html(<scripted>y</script>) 'z'")]
    [InlineData("<style>(set: $x to 5)</style>$x", "Html(<style>(set: $x to 5)</style>) '0'")]
    [InlineData("<textarea>''b'' (print: 1)</textarea>", "Html(<textarea>''b'' (print: 1)</textarea>)")]
    [InlineData("a<SCRIPT type=\"x\">''q''</script >b", "'a' Html(<SCRIPT type=\"x\">) [ 'q' ] Html(</script >) 'b'")]
    public void WhatsInside_IsNeverRun(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    [Fact]
    public void ALinkInside_IsNoLink()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = "<script>[[gone]]</script>" });
      Assert.Empty(story.GetPassage("test").Branches);
    }

    [Fact]
    public void TheElement_RoundTripsAsWritten()
    {
      const string source = "a<style>[x] (b)</style>c";
      Assert.Equal(source, new MarkupPrinter().Print(Parse(source)));
    }

    [Fact]
    public void ManyOpeningTagsWithoutEndTags_TokenizeQuickly()
    {
      // Each opening tag once searched to the source's end for its end tag.
      var sb = new System.Text.StringBuilder();
      for (int i = 0; i < 20000; i++) sb.Append("<style>x<SCRIPT>y");
      var watch = System.Diagnostics.Stopwatch.StartNew();
      var tokens = Tokenize(sb.ToString());
      watch.Stop();
      Assert.True(watch.ElapsedMilliseconds < 5000, "took " + watch.ElapsedMilliseconds + " ms");
      Assert.Equal("<style>", tokens[0].Value);
      Assert.Equal("<SCRIPT>", tokens[tokens.Count - 3].Value);
    }

    [Fact]
    public void AReusedTokenizer_FindsEndTagsInTheNewSource()
    {
      var tokenizer = new HarloweTokenizer();
      tokenizer.Tokenize("<style>a b c d e f g");
      var tokens = tokenizer.Tokenize("<style>a</style>");
      Assert.Equal("<style>a</style>", tokens[0].Value);
    }
  }
}
