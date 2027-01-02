using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// Changers that each put their hook somewhere else, or make it wait, added
  /// together: links, clicks, revisions, <c>(for:)</c> loops and <c>(hook:)</c>.
  /// And what late hooks leave in their temp variables. Everything expected was
  /// measured on 3.3.9, unless a test says otherwise.
  /// </summary>
  public class CombinedChangerTests
  {
    private const string Hooks = "|k>[k]|m>[m]";

    private static StorySession Session(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42);
    }

    private static string Text(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text || entry.Kind == BufferedRenderOutput.Kind.Link) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append("!");
      return text.ToString();
    }

    private static List<string> Regions(RenderResult page)
    {
      var ids = new List<string>();
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) ids.Add(entry.Region.Id);
      return ids;
    }

    /// <summary>The page's text after using the regions at <paramref name="clicks"/>, one digit each, in page order.</summary>
    private static string After(string source, string clicks)
    {
      var session = Session(source);
      var page = session.Render();
      foreach (char click in clicks)
      {
        var regions = Regions(page);
        if (click - '0' < regions.Count) page = session.DispatchEvent(regions[click - '0']);
      }
      return Text(page);
    }

    /// <summary>The page once a hook due in 10 ms has shown.</summary>
    private static RenderResult AfterAWhile(StorySession session)
    {
      var page = session.Render();
      for (int i = 0; i < 3; i++) page = session.Tick(16) ?? page;
      return page;
    }

    [Theory]
    [InlineData("(link: \"p\")+(link: \"q\")+(link: \"r\")[x]", "", "kmp")]
    [InlineData("(link: \"p\")+(link: \"q\")+(link: \"r\")[x]", "0", "kmq")]
    [InlineData("(link: \"p\")+(link: \"q\")+(link: \"r\")[x]", "00", "kmr")]
    [InlineData("(link: \"p\")+(link: \"q\")+(link: \"r\")[x]", "000", "kmx")]
    [InlineData("(link-reveal: \"p\")+(link-repeat: \"q\")[x]", "0", "kmq")]
    [InlineData("(link-reveal: \"p\")+(link-repeat: \"q\")[x]", "000", "kmqxx")]
    [InlineData("(link-rerun: \"p\")+(link: \"q\")[x]", "0", "kmpq")]
    [InlineData("(link-rerun: \"p\")+(link: \"q\")[x]", "01", "kmx")]
    [InlineData("(link: \"p\")+(link-reveal-goto: \"q\", \"b\")[x]", "00", "B")]
    [InlineData("(link: \"p\")+(link: \"q\")(print: \"x\")", "0", "kmq")]
    [InlineData("(link: \"p\")+(link: \"q\")(print: \"x\")", "00", "kmx")]
    [InlineData("(link: \"p\")+(link: \"q\")[[r->b]]", "0", "kmq")]
    public void Links_ShowOneAfterAnother(string source, string clicks, string expected)
      => Assert.Equal(expected, After(Hooks + source, clicks));

    [Theory]
    [InlineData("(link: \"p\")+(append: ?k)[x]", "0", "kxm")]
    [InlineData("(append: ?k)+(link: \"p\")[x]", "0", "kxm")]
    [InlineData("(link-reveal: \"p\")+(replace: ?m)[x]", "0", "kxp")]
    [InlineData("(link-repeat: \"p\")+(append: ?m, ?k)[x]", "00", "kxxmxxp")]
    [InlineData("(link: \"p\")+(append: \"p\")[x]", "0", "km")]
    [InlineData("(link: \"p\")+(link: \"q\")+(append: ?k)+(replace: ?m)[x]", "00", "kxx")]
    [InlineData("(click: ?m)+(append: ?k)[x]", "0", "kxm")]
    [InlineData("(click: \"m\")+(append: \"k\")[x]", "0", "kxm")]
    [InlineData("(click-replace: ?k)+(append: ?m)[x]", "0", "xmx")]
    [InlineData("(click-rerun: ?k)+(append: ?m)[x]", "00", "kmxx")]
    [InlineData("(click-append: ?k)+(append: ?k)[x]", "0", "kxm")]
    [InlineData("(append: ?k)+(click-append: ?k)[x]", "0", "kxxm")]
    [InlineData("(append: ?k, ?k)[x]", "", "kxxm")]
    [InlineData("(click: ?m)+(append: ?k)|h>[x](show: ?h)", "", "kmx")]
    [InlineData("(live: 10ms)+(link: \"p\")+(append: ?k)[x]", "", "km")]
    public void ARevision_TakesWhatALinkOrClickShows(string source, string clicks, string expected)
      => Assert.Equal(expected, After(Hooks + source, clicks));

    /// <summary>Every click waits at once. A link only shows its hook if nothing else holds it back, and a click used before the links only shows them again.</summary>
    [Theory]
    [InlineData("(click: ?k)+(click: ?m)[x]", "0", "kmx")]
    [InlineData("(click: ?k)+(click: ?m)[x]", "00", "kmxx")]
    [InlineData("(click-append: ?k)+(click-prepend: ?m)[x]", "0", "kxxm")]
    [InlineData("(link: \"p\")+(click: ?m)[x]", "0", "kmp")]
    [InlineData("(link: \"p\")+(click: ?m)[x]", "00", "km")]
    [InlineData("(link: \"p\")+(click: ?m)[x]", "1", "km")]
    [InlineData("(link: \"p\")+(click: ?m)[x]", "10", "kmx")]
    [InlineData("(link: \"p\")+(click-prepend: ?k)|h)[x]", "", "km")]
    [InlineData("(link: \"p\")+(click-prepend: ?k)|h)[x]", "0", "kmp")]
    [InlineData("(click: ?k)+(link: \"q\")[x](else:)[e]", "", "kmq!e")]
    [InlineData("(link: \"q\")+(append: ?k)[x](else:)[e]", "", "kmq")]
    public void AClick_WaitsBesideTheLinks(string source, string clicks, string expected)
      => Assert.Equal(expected, After(Hooks + source, clicks));

    [Theory]
    [InlineData("(for: each _a, 1, 2)+(for: each _b, 3, 4, 5)[_a _b;]", "", "1 3;2 4;")]
    [InlineData("(for: each _a, 1, 2, 3)+(for: each _b, 3, 4, 5)+(for: each _c, 6)[_a _b _c;]", "", "1 3 6;")]
    [InlineData("(for: each _a, 1, 2)+(for: each _b)[_a]", "", "")]
    [InlineData("(for: each _a, 1, 2)+(for: each _a, 3, 4, 5)[_a]", "", "345")]
    [InlineData("(for: each _a, 1, 2)+(link: \"p\")+(for: each _b, 3, 4)[_a _b;]", "0", "1 3;2 4;")]
    [InlineData("|k>[k](for: each _a, 1, 2)+(link: \"p\")+(append: ?k)[_a]", "0", "k12")]
    [InlineData("(for: each _i, 1, 2)[(move: _i into $k)_i]", "", "!!")]
    [InlineData("(set: _i to 8)(for: each _i, 1, 2)[(move: _i into $k)_i]", "", "88")]
    public void Loops_RunSideBySide(string source, string clicks, string expected)
      => Assert.Equal(expected, After(source, clicks));

    /// <summary>3.3.9 gives a custom command its variables as loops of one value each.</summary>
    [Theory]
    [InlineData("(macro: num-type _n, [(output:)[m_n]])", "(for: each _i, 1, 2)($m: 5)", "m5")]
    [InlineData("(macro: [(output:)[m]])", "(for: each _i, 1, 2)($m:)", "mm")]
    [InlineData("(macro: num-type _n, [(output:)[m_n]])", "(for: each _n, 1, 2)($m: 5)", "m1m2")]
    [InlineData("(macro: num-type _n, [(output:)[m_n]])", "(for: each _i)($m: 5)", "")]
    public void ALoopOnACustomMacro_RunsOnceIfItHasVariables(string macro, string source, string expected)
      => Assert.Equal(expected, After($"(set: $m to {macro}){source}", ""));

    [Theory]
    [InlineData("(live: 10ms)+(for: each _i, 1, 2)[_i]")]
    [InlineData("(for: each _i, 1, 2)+(after: 10ms)[_i]")]
    public void ATimedLoop_KeepsItsLastPass(string source)
    {
      var session = Session(source);
      Assert.Equal("2", Text(AfterAWhile(session)));
    }

    [Fact]
    public void AClickRerunLoop_KeepsItsLastPass()
      => Assert.Equal("k2", After("|k>[k](click-rerun: ?k)+(for: each _i, 1, 2)[_i]", "0"));

    [Theory]
    [InlineData("(link: \"p\")[(set: _x to 1)](link: \"q\")[_x]", "00", "1")]
    [InlineData("(link: \"p\")[(set: _x to 1)][(link: \"q\")[_x]]", "00", "1")]
    [InlineData("(link: \"p\")[(if: true)[(set: _x to 1)]](link: \"q\")[_x]", "00", "!")]
    [InlineData("[(link: \"p\")[(set: _x to 1)]](link: \"q\")[_x]", "00", "!")]
    [InlineData("(link: \"p\")+(for: each _i, 1, 2)[(set: _x to _i)](link: \"q\")[_x]", "00", "!")]
    [InlineData("(set: _x to 5)(link: \"p\")[(set: _x to 1)_x](link: \"q\")[_x]", "00", "11")]
    [InlineData("|a)[(set: _x to 1)](link: \"p\")[(show: ?a)](link: \"q\")[_x]", "00", "!")]
    [InlineData("(link: \"p\")[(set: num-type _x to 1)](link: \"q\")[(set: _x to \"a\")_x]", "00", "!1")]
    [InlineData("|a>[a]|b>[b](set: $n to 0)(append: ?a, ?b)[(if: $n is 1)[_x](set: _x to 7)(set: $n to 1)]", "", "ab7")]
    public void ALink_SetsTempVariablesWhereItsWritten(string source, string clicks, string expected)
      => Assert.Equal(expected, After(source, clicks));

    [Theory]
    [InlineData("(after: 10ms)[(set: _x to 1)](link: \"q\")[_x]")]
    [InlineData("(event: when $g is 0)[(set: _x to 1)](link: \"q\")[_x]")]
    public void ATimedHook_DoesToo(string source)
    {
      var session = Session(source);
      var page = AfterAWhile(session);
      Assert.Equal("1", Text(session.DispatchEvent(Regions(page)[0])));
    }

    /// <summary>A <c>(hook:)</c> names what the content renders into.</summary>
    [Theory]
    [InlineData("(hook: \"h\")+(append: ?k)[x](replace: ?h)[z]", "", "zm")]
    [InlineData("(hook: \"h\")+(append: ?k)[x](replace: ?k)[z]", "", "kxm")]
    [InlineData("(hook: \"h\")+(append: ?k)|h)[x](show: ?h)", "", "kmx")]
    [InlineData("(hook: \"h\")+(link: \"p\")[x](replace: ?h)[z]", "", "kmp")]
    [InlineData("(hook: \"h\")+(link: \"p\")[x](link: \"s\")[(replace: ?h)[z]]", "00", "kmz")]
    [InlineData("(hook: \"h\")+(click: ?k)[x](show: ?h)", "", "kmx")]
    public void Hook_NamesWhereTheContentGoes(string source, string clicks, string expected)
      => Assert.Equal(expected, After(Hooks + source, clicks));

    /// <summary>A <c>(link-reveal-goto:)</c> to no passage shows its label and the error as the hook's content.</summary>
    [Theory]
    [InlineData("(link: \"p\")+(link-reveal-goto: \"q\", \"nowhere\")[x]", "", "kmp")]
    [InlineData("(link: \"p\")+(link-reveal-goto: \"q\", \"nowhere\")[x]", "0", "kmq!")]
    [InlineData("(append: ?k)+(link-reveal-goto: \"q\", \"nowhere\")[x]", "", "kq!m")]
    [InlineData("(if: false)+(link-reveal-goto: \"q\", \"nowhere\")[x]", "", "km")]
    public void ABrokenLink_ShowsWhereTheHookWould(string source, string clicks, string expected)
      => Assert.Equal(expected, After(Hooks + source, clicks));

    [Fact]
    public void ALaterLabel_CollapsesWithItsSpan()
      => Assert.Equal("a b", After("{(link: \"p\")+(link: \"a   b\")[x]}", "0"));

    [Fact]
    public void ContentALaterReplaceClears_NeverRuns()
      => Assert.Equal("1<1>", After("|k>[c](append: ?k)+(replace: ?k)[(set: $c to it + 1)$c]|z>[<$c>]", ""));

    /// <summary>Not 3.3.9's: there a click on p then acts on q, as both labels share one hook.</summary>
    [Fact]
    public void ALinkRerunBeforeAnotherLink_ShowsThatAgain()
      => Assert.Equal("kmpq", After(Hooks + "(link-rerun: \"p\")+(link: \"q\")[x]", "00"));

    /// <summary>Not 3.3.9's: there a timed link never shows its hook.</summary>
    [Fact]
    public void ATimedLink_ShowsItsHook()
    {
      var session = Session("(after: 10ms)+(link: \"p\")[x]");
      var page = AfterAWhile(session);
      Assert.Equal("p", Text(page));
      Assert.Equal("x", Text(session.DispatchEvent(Regions(page)[0])));
    }
  }
}
