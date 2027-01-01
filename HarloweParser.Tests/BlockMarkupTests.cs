using System.Collections.Generic;
using System.Linq;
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
  /// Headings, alignment, columns, escaped line breaks, and line breaks between
  /// table tags. The bench compares many more with real Harlowe 3.3.9, which the
  /// expected pages here were measured on.
  /// </summary>
  public class BlockMarkupTests
  {
    private static HarloweStory Story(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    private static RenderResult Render(string body) => new StorySession(Story(body), 42).Render();

    private static PassageBody Parse(string source) => new HarloweBodyParser().Parse(new HarloweTokenizer(HarloweProfile.V3).Tokenize(source), source);

    private static string Shown(string body)
    {
      var text = new StringBuilder();
      var closers = new Stack<string>();
      foreach (var e in Render(body).Entries)
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Text:
          case BufferedRenderOutput.Kind.Html: text.Append(e.Content); break;
          case BufferedRenderOutput.Kind.Error: text.Append("{error}"); break;
          case BufferedRenderOutput.Kind.PushStyle:
            closers.Push("");
            if (e.Style.Alignment != null)
            {
              text.Append(e.Style.Alignment);
              if (e.Style.AlignBlock != null) text.Append(e.Style.AlignBlock.MarginLeftPercent);
            }
            else if (e.Style.ColumnCount > 0) text.Append(e.Style.ColumnCount).Append(" columns");
            else if (e.Style.Column != null) text.Append(e.Style.Column.WidthPercent).Append(',').Append(e.Style.Column.MarginLeft).Append(',').Append(e.Style.Column.MarginRight);
            else if (e.Style.Bold) text.Append("bold");
            text.Append('[');
            break;
          case BufferedRenderOutput.Kind.PopStyle: text.Append(']'); break;
        }
      return text.ToString();
    }

    [Theory]
    [InlineData("# a\nb", "<h1>a</h1>b")]
    [InlineData("#1 fan\nx", "<h1>1 fan</h1>x")]
    [InlineData("####### a", "<h6></h6><h1>a</h1>")]
    [InlineData("x # a", "x # a")]
    [InlineData("# a ''b\nc'' d\ne", "<h1>a bold[b\nc] d</h1>e")]
    [InlineData("# (if: true)\n[a]", "<h1>{error}</h1>a")]
    [InlineData("# (if: false)[a]\n(else:)[b]", "<h1></h1>b")]
    [InlineData("# # a\nb", "<h1></h1><h1>a</h1>b")]
    [InlineData("* # a\nb", "<ul><li><h1>a</h1></li></ul>b")]
    [InlineData("# ==>\na\nb", "<h1>Right[]a</h1>b")]
    [InlineData("# [=a\nb", "<h1>a</h1>b")]
    [InlineData("(print: \"# a\")b", "<h1>a</h1>b")]
    public void AHeading_HoldsItsLine(string source, string shown) => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("==>\na\n=><=\nb\n<==>\nc\n<==\nd", "Right[a\n]Center25[b\n]Justify[c\n]d")]
    [InlineData("===><=\na", "Center38[a]")]
    [InlineData("=>\na", "=>\na")]
    [InlineData("==>\n''a\n<==\nb''c", "Right[bold[a\nb]c]")]
    [InlineData("==>\n(if: true)\n<==\n[a]", "Right[{error}\n]a")]
    [InlineData("==>\n(if: false)[a]\n<==\n(else:)[b]", "Right[\n]b")]
    [InlineData("==>\n(set: _x to 1)\n<==\n_x", "Right[\n]1")]
    [InlineData("==>\n* a\n* b\n<==\nc", "Right[<ul><li>a</li><li>b</li></ul>]c")]
    [InlineData("[\n==>\na\n]b", "\nRight[a\n]b")]
    [InlineData("==>\n[=a\n<==\nb", "Right[a\n]b")]
    [InlineData("<==\n&amp a", "&amp a")]
    public void AnArrow_AlignsUpToTheNext(string source, string shown) => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("|==\na\n=||=\nb\n=====|\nc\n|==|\nd", "3 columns[25,0,2[a\n]50,1,1[b\n]25,5,0[c\n]]d")]
    [InlineData("=|=\n=|=\na", "2 columns[50,1,1[]50,1,1[a]]")]
    [InlineData("=|=\na\n|==|\n=|=\nb", "1 columns[100,1,1[a\n]]1 columns[100,1,1[b]]")]
    [InlineData("==>\na\n=|=\nb\n<==\nc", "Right[a\n1 columns[100,1,1[b\n]]]c")]
    [InlineData("=|=\na\n==>\nb\n=|=\nc", "2 columns[50,1,1[a\nRight[b\n]]50,1,1[c]]")]
    [InlineData("||\na", "||\na")]
    public void AColumnMarker_StartsAColumn(string source, string shown) => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("a\\\nb", "ab")]
    [InlineData("a\n\\b", "ab")]
    [InlineData("a\\\n\\b", "ab")]
    [InlineData("a\\ \nb", "a\\ \nb")]
    [InlineData("a\\", "a\\")]
    [InlineData("\\\n# a", "<h1>a</h1>")]
    [InlineData("* a\\\nb\nc", "<ul><li>ab</li></ul>c")]
    [InlineData("(if: true)  \\\n [a]", "a")]
    [InlineData("$v\\\n[a]", "0a")]
    [InlineData("(print: 1) \\\n\n[a]", "1 \na")]
    [InlineData("(print: \"a\\\nb\")", "ab")]
    [InlineData("a\\\n&amp b", "a&amp b")]
    public void ABackslashAtALineBreak_JoinsTheLines(string source, string shown) => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData("<table>\n<tr>\n<td>\na</td></tr></table>\nb", "<table><tr><td>\na</td></tr></table>\nb")]
    [InlineData("<table width=\"50%\">\n<tr></tr></table>", "<table width=\"50%\">\n<tr></tr></table>")]
    [InlineData("<table>\n(if: true)[<tr>\n<td>c</td></tr>]\n</table>\nd", "<table><tr><td>c</td></tr></table>\nd")]
    [InlineData("</table>\na", "</table>\na")]
    public void ALineBreakBetweenTableTags_DoesNotShow(string source, string shown) => Assert.Equal(shown, Shown(source));

    [Theory]
    [InlineData(" ##  a\nb")]
    [InlineData("# a")]
    [InlineData("* # a\n* b")]
    [InlineData("# # a\nb")]
    [InlineData("  ==>  \na\n <==\nb")]
    [InlineData("|==\na\n=||=\n# b\n|==|\nc")]
    [InlineData("==>\na\n=|=\nb\n<==\nc")]
    [InlineData("a\\\nb\n\\c\\\n\\d")]
    [InlineData("(if: true)\\\n[a]")]
    [InlineData("# ==>\na\nb")]
    public void MarkupPrinter_RoundTrips(string source) => Assert.Equal(source, new MarkupPrinter().Print(Parse(source)));

    [Fact]
    public void HandBuiltBlocks_PrintAsMarkup()
    {
      List<IBodyNode> Text(string text) => new List<IBodyNode> { new TextNode { Content = text } };
      var body = new PassageBody
      {
        Children = new List<IBodyNode>
        {
          new HeadingNode { Level = 2, Children = Text("a"), EndsLine = true },
          new AlignNode { Arrow = "==>", Children = new List<IBodyNode>
          {
            new TextNode { Content = "b" }, new NewlineNode(),
            new ColumnsNode { Columns = new List<ColumnNode> { new ColumnNode { Arrow = "|=", Children = Text("c") } } },
          } },
        }
      };
      Assert.Equal("## a\n==>\nb\n|=\nc", new MarkupPrinter().Print(body));
    }

    [Theory]
    [InlineData("# [[Lost->nowhere]]")]
    [InlineData("==>\n[[Lost->nowhere]]")]
    [InlineData("=|=\n[[Lost->nowhere]]")]
    public void LinksInABlock_AreFound(string source)
    {
      var story = Story(source);
      Assert.Equal("nowhere", Assert.Single(story.GetBrokenLinks()).Target);
      Assert.Single(story.GetPassage("test").Branches);
    }

    [Fact]
    public void HtmlRenderOutput_LaysColumnsOutAsHarloweDoes()
    {
      var inner = new BufferedRenderOutput();
      Render("|==\na\n==||\nb").ReplayTo(new HtmlRenderOutput(inner));
      string html = string.Concat(inner.Entries.Select(e => e.Content));
      Assert.Equal("<span style=\"display: flex; justify-content: space-between;\">"
        + "<span style=\"width: 33.33333333333333%; margin-left: 0em; margin-right: 2em;\">a\n</span>"
        + "<span style=\"width: 66.66666666666666%; margin-left: 2em; margin-right: 0em;\">b</span></span>", html);
    }

    [Fact]
    public void AColumnsLayer_IsNotEmptyAndCopiesWhole()
    {
      var row = new StyleSpec { ColumnCount = 2 };
      var column = new StyleSpec { Column = new ColumnSpec(50, 1, 2) };
      Assert.False(row.IsEmpty || column.IsEmpty);
      Assert.Equal(row, row.Clone());
      Assert.Equal(column, column.Clone());
      Assert.NotEqual(row, new StyleSpec());
      Assert.NotEqual(column, new StyleSpec { Column = new ColumnSpec(50, 1, 3) });
    }

    private static HarloweStory Tagged(params string[] passages)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      for (int i = 0; i < passages.Length; i += 3)
      {
        var passage = new HarlowePassage { Name = passages[i], RawBody = passages[i + 2] };
        if (passages[i + 1] != "") passage.Tags = new List<string> { passages[i + 1] };
        story.AddPassage(passage);
      }
      story.StartNode = story.GetPassage("a").Pid;
      return story;
    }

    [Fact]
    public void HeaderAndFooterPassages_RunAroundEveryPassage()
    {
      var session = new StorySession(Tagged("a", "", "A_x", "b", "", "B_x", "h", "header", "(set: _x to 1)(set: $n to it + 1)h$n ", "f", "footer", " f_x", "s", "startup", "s "), 1);
      Assert.Equal("s h1 A1 f1", session.Render().Text);
      Assert.Equal("h2 B1 f1", session.Goto("b").Text);
      session.Undo();
      Assert.Equal("s h1 A1 f1", session.Render().Text);
    }

    [Fact]
    public void HeaderPassages_RunInNameOrder_AndTheDebugOnesOnlyInDebugMode()
    {
      var story = Tagged("a", "", "A", "h10", "header", "2", "h2", "header", "1", "H1", "header", "3", "d", "debug-header", "4", "e", "debug-footer", "6", "f", "footer", "5", "g", "debug-startup", "0");
      var session = new StorySession(story, 1);
      Assert.Equal("123A5", session.Render().Text);
      session.DebugMode = true;
      Assert.Equal("1234A56", session.Goto("a").Text);
      Assert.Equal("01234A56", new StorySession(story, 1) { DebugMode = true }.Render().Text);
    }

    [Theory]
    [InlineData("(if: false)[=H", "P", "F", "")]
    [InlineData("{=H  ", " P  p ", " F", "H P p F")]
    [InlineData("h[=", "P(set: _x to 1)", "_x", "hP1")]
    [InlineData("H", "(if: false)[=", "F", "H")]
    [InlineData("[(if: false)[=H]", "P", "F", "PF")]
    [InlineData("(text-style: \"bold\")[=\n==>\nH", "P\n<==\nF", "", "")]
    public void AnUnclosedMarker_HoldsTheRestOfThePage(string header, string passage, string footer, string shown)
    {
      var r = new StorySession(Tagged("a", "", passage, "h", "header", header, "f", "footer", footer), 1).Render();
      if (shown.Length > 0 || header.StartsWith("(if")) Assert.Equal(shown, r.Text);
      else
      {
        // An alignment begun in the header's hook goes on to the end of the page: the passage's arrow only ends its own.
        var aligned = new List<string>();
        int depth = 0;
        foreach (var e in r.Entries)
        {
          if (e.Kind == BufferedRenderOutput.Kind.PushStyle) { depth++; Assert.Equal(depth == 1, e.Style.Bold); }
          else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) depth--;
          else if (e.Kind == BufferedRenderOutput.Kind.Text) aligned.Add(depth + e.Content);
        }
        Assert.Equal("1\n,2HP\nF", string.Join(",", aligned));
      }
    }

    [Theory]
    [InlineData("# H", "P\nQ", "F", "<h1>HP\nQF</h1>")]
    [InlineData("# H\n", "P", "F", "<h1>H</h1>PF")]
    [InlineData("# H", "P\n## Q\nR\n# S", "F", "<h1>HP\n</h1><h2>Q</h2>R\n<h1>SF</h1>")]
    [InlineData("# H[=", "# P\nQ", "# F", "<h1>H</h1><h1>P</h1>Q<h1>F</h1>")]
    [InlineData("# H", "P", "# F", "<h1>HP<h1>F</h1></h1>")]
    [InlineData("# H", "(if: true)[\n# P]Q", "F", "<h1>H\n<h1>P</h1>QF</h1>")]
    [InlineData("* # H", "P", "F", "<ul><li><h1>H</h1></li></ul>PF")]
    [InlineData("H", "==>\n# P", "F", "H{<h1>PF</h1>}")]
    public void AHeadingNoLineBreakEnds_HoldsTheRestOfThePage(string header, string passage, string footer, string shown)
    {
      foreach (string version in new[] { "3.3.9", "4.0.0" })
      {
        var story = Tagged("a", "", passage, "h", "header", header, "f", "footer", footer);
        story.FormatVersion = version;
        // Under 4.0 an unclosed marker stays in its own passage, but the heading around it still holds the page.
        var r = new StorySession(story, 1).Render();
        var page = new System.Text.StringBuilder();
        foreach (var e in r.Entries)
        {
          if (e.Kind == BufferedRenderOutput.Kind.PushStyle) page.Append('{');
          else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) page.Append('}');
          else page.Append(e.Content);
        }
        Assert.Equal(shown, page.ToString());
      }
    }

    [Fact]
    public void AHeaderThatHoldsThePage_ShowsItAfreshEachTurn()
    {
      var session = new StorySession(Tagged("a", "", "A", "b", "", "B", "h", "header", "|x>[=h", "f", "footer", "(link: \"r\")[(rerun: ?x)]f"), 1);
      var page = session.Render();
      Assert.Equal("hArf", page.Text);
      Assert.Equal("hArf", session.DispatchEvent(page.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.BeginInteractive).Region.Id).Text);
      Assert.Equal("hBrf", session.Goto("b").Text);
      Assert.Equal("hArf", session.Goto("a").Text);
    }

    [Fact]
    public void AHeadersGoto_LeavesBeforeThePassageRuns()
    {
      var session = new StorySession(Tagged("a", "", "A", "b", "", "B(set: $ran to true)", "c", "", "C$ran", "h", "header", "(if: (passage:)'s name is \"b\")[(goto: \"c\")]"), 1);
      session.Render();
      Assert.Equal("C0", session.Goto("b").Text);
      Assert.Equal("c", session.CurrentPassage);
    }
  }
}
