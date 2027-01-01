using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Harlowe;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// What a changer leaves of the hook it's on, and what it does to the hooks
  /// it fills, as recorded on 3.3.9: the hook stays where it's written,
  /// whatever renders in it, and styles go on a target's own element.
  /// </summary>
  public class OwnHookTests
  {
    /// <summary>The page after each click of <paramref name="clicks"/>, the index of a region on it, or a wait in milliseconds as <c>~20</c>.</summary>
    private static List<RenderResult> Play(string source, string clicks)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = source });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "next" });
      story.StartNode = story.GetPassage("test").Pid;
      var session = new StorySession(story, 42);
      var pages = new List<RenderResult> { session.Render() };
      foreach (var step in clicks.Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries))
      {
        var page = pages[pages.Count - 1];
        if (step[0] == '~')
        {
          pages.Add(session.Tick(int.Parse(step.Substring(1))) ?? page);
          continue;
        }
        var ids = new List<string>();
        foreach (var entry in page.Entries)
          if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive && !ids.Contains(entry.Region.Id)) ids.Add(entry.Region.Id);
        pages.Add(session.DispatchEvent(ids[int.Parse(step)]));
      }
      return pages;
    }

    private static string Text(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text || entry.Kind == BufferedRenderOutput.Kind.Link) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append("!");
      return text.ToString();
    }

    /// <summary>The page's text in its style layers, each as <c>{what it sets:text}</c>.</summary>
    private static string Layers(RenderResult page)
    {
      var shown = new StringBuilder();
      foreach (var entry in page.Entries)
        switch (entry.Kind)
        {
          case BufferedRenderOutput.Kind.Text:
          case BufferedRenderOutput.Kind.Link: shown.Append(entry.Content); break;
          case BufferedRenderOutput.Kind.PopStyle: shown.Append('}'); break;
          case BufferedRenderOutput.Kind.PushStyle:
            var sets = new List<string>();
            if (entry.Style.Bold) sets.Add("bold");
            if (entry.Style.Italic) sets.Add("italic");
            if (entry.Style.Opacity != null) sets.Add(entry.Style.Opacity.Value.ToString(CultureInfo.InvariantCulture));
            if (entry.Style.Transition != null) sets.Add(entry.Style.Transition);
            if (entry.Style.Css != null) sets.Add(entry.Style.Css);
            foreach (var turn in entry.Style.Rotations) sets.Add(turn.Degrees.ToString(CultureInfo.InvariantCulture) + "deg");
            shown.Append('{').Append(string.Join(" ", sets)).Append(':');
            break;
        }
      return shown.ToString();
    }

    [Theory]
    // Moved content isn't named. The hook is where it's written.
    [InlineData("|a>[1](append: ?a)|b>[2]-(append: ?b)[3]", "", "123-")]
    [InlineData("|a>[1](append: ?a)|b>[2]-(rerun: ?b)", "", "122-")]
    [InlineData("|a>[1](append: ?a)|b>[2]-(hide: ?b)", "", "12-")]
    [InlineData("|a>[1](append: ?a)|a>[2]-(append: ?a)[3]", "", "12323-")]
    [InlineData("(append: ?a)|b>[2]-(append: ?b)[3]", "", "3-")]
    [InlineData("|a>[1](for: each _i, 7, 8)+(append: ?a)|b>[_i]-(append: ?b)[3]", "", "1783-")]
    [InlineData("(for: each _i, 7, 8)|b>[_i]-(append: ?b)[3]", "", "783-")]
    // A hook that waits for a click is hidden, and the click fills it.
    [InlineData("|a>[1](click: ?a)|b>[2]-(append: ?b)[3]", "0", "13- 132-")]
    [InlineData("|a>[1](click-rerun: ?a)|b>[2]-(append: ?b)[3]", "0", "13- 12-")]
    [InlineData("|a>[1](click-append: ?a)|b>[2]-(append: ?b)[3]", "0", "13- 123-")]
    [InlineData("|a>[1](click: ?a)|b>[2]-(show: ?b)", "0", "12- 122-")]
    [InlineData("|a>[1](click: ?a)|b>[2]-(rerun: ?b)", "0", "1- 12-")]
    [InlineData("|a>[1](click: ?a)|b>[2]-(link: 'q')[(hide: ?b)]", "0,0", "1-q 12-q 12-")]
    [InlineData("|a>[1](click-rerun: ?a)|b>[2]-(link: 'q')[(hide: ?b)]", "0,1", "1-q 12-q 1-")]
    // A link is in its hook.
    [InlineData("(link: 'p')|b>[2]-(append: ?b)[3]", "0", "p3- 2-")]
    [InlineData("(link-reveal: 'p')|b>[2]-(append: ?b)[3]", "0", "p3- p32-")]
    [InlineData("(link-repeat: 'p')|b>[2]-(prepend: ?b)[3]", "0,0", "3p- 3p2- 3p22-")]
    [InlineData("(link-rerun: 'p')|b>[2]-(prepend: ?b)[3]", "0,0", "3p- p2- p2-")]
    [InlineData("(link-repeat: 'p')|b>[2]-(replace: ?b)[3]", "", "3-")]
    [InlineData("(link-repeat: 'p')|b>[2]-(rerun: ?b)", "", "2-")]
    [InlineData("(link-rerun: 'p')|b>[2(append: ?b)[3]]-", "0,0", "p- p23- p23-")]
    [InlineData("(link-rerun: 'p')|b>[2(replace: ?b)[3]]-", "0,0", "p- p3- p3-")]
    [InlineData("(link-rerun: 'p')|b>[2(hide: ?b)]-", "0,0", "p- p- p2-")]
    [InlineData("(link-reveal: 'p')[x(append: ?link)[y]]", "0", "p px")]
    [InlineData("(link-rerun: 'p')[x(append: ?link)[y]]", "0", "p px")]
    [InlineData("(link-repeat: 'p')[x(append: ?link)[y]]", "0", "p pyx")]
    // A loop shows one link, or arms one click, for all its passes.
    [InlineData("(for: each _i, 7, 8)+(link: 'p')[_i]", "0", "p 78")]
    [InlineData("(for: each _i, 7, 8)+(link-repeat: 'p')[_i]", "0,0", "p p78 p7878")]
    [InlineData("|a>[1](for: each _i, 7, 8)+(click: ?a)[_i]", "0", "1 178")]
    [InlineData("|a>[1](for: each _i, 7, 8)+(click-append: ?a)[_i]-", "0", "1- 178-")]
    [InlineData("(for: each _i, ...(a:))+(link: 'p')[_i]-", "", "-")]
    public void AChangersHook_StaysWhereItIs(string source, string clicks, string texts)
    {
      var shown = new List<string>();
      foreach (var page in Play(source, clicks)) shown.Add(Text(page));
      Assert.Equal(texts, string.Join(" ", shown));
    }

    [Theory]
    [InlineData("|a>[x](append: ?a)+(opacity: .5)[y]", "", "{0.5:xy}")]
    [InlineData("(text-style: 'bold')|a>[x](prepend: ?a)+(opacity: .5)[y]", "", "{bold 0.5:yx}")]
    [InlineData("(opacity: .2)|a>[x](replace: ?a)+(opacity: .5)[y]", "", "{0.5:y}")]
    [InlineData("|a>[x](append: ?a)+(text-style: 'bold')[y](append: ?a)+(text-style: 'italic')[z]", "", "{bold italic:xyz}")]
    [InlineData("|a>[x](append: ?a)+(opacity: .5)[y](append: ?a)+(text-style: 'none')[z]", "", "{0.5:xyz}")]
    [InlineData("|a>[x](append: 'x')+(opacity: .5)[y]", "", "xy")]
    [InlineData("[[x->b]](append: ?link)+(opacity: .5)[y]", "", "{0.5:xy}")]
    [InlineData("|a>[x](enchant: ?a, (text-style: 'bold'))(append: ?a)+(opacity: .5)[y]", "", "{bold:{0.5:xy}}")]
    [InlineData("|a>[x](append: ?a)+(opacity: .5)[y](enchant: ?a, (text-style: 'bold'))", "", "{bold:{0.5:xy}}")]
    [InlineData("[[x->b]](append: ?link)+(opacity: .5)[y](enchant: ?link, (text-style: 'bold'))", "", "{bold:{0.5:xy}}")]
    [InlineData("|a>[x](click-append: ?a)+(opacity: .5)[y]", "0", "{0.5:xy}")]
    [InlineData("(opacity: .5)+(link-reveal: 'p')[x]", "0", "{0.5:px}")]
    [InlineData("(link-reveal: 'p')[x](append: ?link)+(opacity: .5)[y]", "0", "pyx")]
    [InlineData("(link-repeat: 'p')[x](append: ?link)+(opacity: .5)[y]", "0", "{0.5:py}x")]
    [InlineData("(text-style: 'bold')|a>[x](opacity: .5)(rerun: ?a)", "", "{bold 0.5:x}")]
    [InlineData("(text-style: 'bold')|a>[x](opacity: .5)(rerun: ?a)(rerun: ?a)(append: ?a)[y]", "", "{bold 0.5:xy}")]
    [InlineData("|a)[x](opacity: .5)(show: ?a)(append: ?a)[y]", "", "{0.5:xy}")]
    [InlineData("(text-style: 'bold')|a>[x](hide: ?a)(opacity: .5)(show: ?a)", "", "{bold:x}")]
    [InlineData("(after: 20ms)+(opacity: .5)|a>[x](link: 'q')[(append: ?a)[y]]", "~30,0", "{0.5:xy}")]
    public void StylesGoOnTheTargetItself(string source, string clicks, string layers)
    {
      var pages = Play(source, clicks);
      Assert.Equal(layers, Layers(pages[pages.Count - 1]));
    }

    [Theory]
    [InlineData("(opacity: .5)+(t8n: 'fade')|a>[z](append: ?a)[x]", "", "{0.5:{fade:z}x}")]
    [InlineData("(opacity: .5)+(t8n: 'fade')|a>[z](replace: ?a)[x]", "", "{0.5:x}")]
    [InlineData("(opacity: .5)|a>[z](append: ?a)+(t8n: 'fade')[x]", "", "{0.5:z{fade:x}}")]
    [InlineData("|a>[z](replace: ?a)+(opacity: .5)+(t8n: 'fade')[x]", "", "{fade:{0.5:x}}")]
    [InlineData("|a>[z](opacity: .5)+(t8n: 'fade')(rerun: ?a)", "", "{fade:{0.5:z}}")]
    [InlineData("|a>[z](enchant: ?a, (opacity: .5)+(t8n: 'fade'))", "", "{fade:{0.5:z}}")]
    [InlineData("|a>[z](change: ?a, (opacity: .5)+(t8n: 'fade'))", "", "{fade:{0.5:z}}")]
    [InlineData("|a>[z](append: 'z')+(opacity: .5)+(t8n: 'fade')[x]", "", "z{fade:x}")]
    [InlineData("(link: 'p')+(opacity: .5)+(t8n: 'fade')[x]", "0", "{0.5:{fade:x}}")]
    [InlineData("(t8n: 'fade')+(for: each _i, 1, 2)[_i]", "", "{fade:1}{fade:2}")]
    public void ATransition_IsOutsideTheStyles_UnlessOnlyTheNewContentPlaysIt(string source, string clicks, string layers)
    {
      var pages = Play(source, clicks);
      Assert.Equal(layers, Layers(pages[pages.Count - 1]));
    }

    [Theory]
    [InlineData("|a>[x](live: 10ms)[(replace: ?a)+(opacity: .5)+(css: 'top:0')+(text-rotate-z: 1)+(t8n: 'fade')[y]]", "{fade:{0.5 top:0; 49deg:y}}")]
    [InlineData("(live: 10ms)+(opacity: .5)+(css: 'top:0')[y]", "{0.5 top:0;:y}")]
    public void ARepeat_AddsNoMoreLayers(string source, string layers)
    {
      var waits = new List<string>();
      for (int i = 0; i < 50; i++) waits.Add("~10");
      var pages = Play(source, string.Join(",", waits));
      Assert.Equal(layers, Layers(pages[pages.Count - 1]));
    }

    [Fact]
    public void APageTarget_IsStyledAsAWhole()
    {
      var page = Play("x(append: ?page)+(opacity: .5)[y]", "")[0];
      Assert.Equal("{0.5:xy}", Layers(page));
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle) Assert.True(entry.Style.WholePage);
    }

    // Each pass looks for its target again, and a page too large for that stops the loop with one error.
    [Theory]
    [InlineData("foo", "'foo'")]
    [InlineData("|a>[foo]", "?a")]
    public void ALoopThatLooksTooOften_StopsWithOneError(string target, string query)
    {
      var page = Play("(str-repeated: 1000000, 'x')" + target + "(for: each _x, ...(range: 1, 200))+(click-append: " + query + ")[y]", "0")[1];
      int errors = 0;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors++;
      Assert.Equal(1, errors);
    }

    // A loop over nothing leaves no trace: the line after the click is still one line.
    [Fact]
    public void AClickedLoopOverNothing_LeavesItsTargetWhole()
      => Assert.Equal("axZ", Text(Play("|a>[axb](for: each _x)+(click-replace: ?a's chars's 2nd)[_x](link: 'q')[(append: 'x')[<br>](replace: ?a's lines's 2nd)[Z]]", "0,0")[2]));

    // The end of another declaration isn't the same one.
    [Theory]
    [InlineData("background-color:red", "color:red", "background-color:red;color:red;")]
    [InlineData("color:red", "color:red", "color:red;")]
    [InlineData("top:0;color:red", "color:red", "top:0;color:red;")]
    [InlineData("top:0; color:red", "color:red", "top:0; color:red;")]
    public void CssATargetEndsWith_IsntAddedAgain(string has, string added, string css)
      => Assert.Equal("{" + css + ":xy}", Layers(Play("(css: '" + has + "')|a>[x](append: ?a)+(css: '" + added + "')[y]", "")[0]));

    [Theory]
    [InlineData("x\ny(append: 'xy')[*]", "xy*\n")]
    [InlineData("ab\ncd(replace: 'bc')[*]", "a*\nd")]
    [InlineData("a''b''\nc(append: 'abc')[*]", "abc*\n")]
    [InlineData("abab\nabab(append: 'ab')[*]", "ab*ab*\nab*ab*")]
    [InlineData("a\nba\nb(append: 'ab')[*]", "ab*\nab*\n")]
    [InlineData("a\n\nb(append: 'ab')[*]", "ab*\n\n")]
    [InlineData("{a\nb}(append: 'ab')[*]", "ab*")]
    [InlineData("x\ny(append: 'z')[*]", "x\ny")]
    public void AStringTarget_RunsOnAcrossLineBreaks(string source, string text)
      => Assert.Equal(text, Text(Play(source, "")[0]));
  }
}
