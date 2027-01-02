using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary><c>(test-true:)</c>, <c>(assert:)</c>, <c>(after-error:)</c> and their kin, and the <c>(append-with:)</c> family, measured on 3.3.9.</summary>
  public class TestingMacroTests
  {
    private static StorySession Open(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42);
    }

    /// <summary>The page's text, with <c>!</c> for an error.</summary>
    private static string Shown(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text || entry.Kind == BufferedRenderOutput.Kind.Link) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append("!");
      return text.ToString();
    }

    private static string FirstRegion(RenderResult result)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) return entry.Region.Id;
      return null;
    }

    [Theory]
    [InlineData("(test-true: 1, \"x\")[a]", "a")]
    [InlineData("(test-false: 1, \"x\")[a]", "")]
    [InlineData("(test-false:)[a](else:)[b]", "b")]
    [InlineData("(if: false)[x](test-true:)[a](else:)[b]", "a")]
    [InlineData("(if: false)+(test-true:)[a]", "a")]
    [InlineData("(test-true:)+(if: false)[a]", "")]
    [InlineData("(test-true: 5 + \"3\")[a]", "!a")]
    [InlineData("(test-false:)|k)[a](show: ?k)", "a")]
    [InlineData("(ignore: ?ghost, (bg: red))a", "a")]
    [InlineData("(ignore: 4 + \"2\")a", "!a")]
    [InlineData("(if: false)(ignore: 1)a", "a")]
    [InlineData("(debug:)a", "a")]
    [InlineData("(print: (pass: _a where _a > 1, 1, 2))", "false")]
    public void StandIns(string body, string expected) => Assert.Equal(expected, Shown(Open(body).Render()));

    [Theory]
    [InlineData("(assert: true)a", "a")]
    [InlineData("(assert: 1 is 2)a", "!a")]
    [InlineData("(assert: 1)a", "!a")]
    [InlineData("(set: $a to (assert: true))a", "!a")]
    [InlineData("(assert-exists: ?k)|k>[a]", "a")]
    [InlineData("(assert-exists: ?k)|k)[a]", "")]
    [InlineData("(assert-exists: ?k)a", "!a")]
    [InlineData("(assert-exists: \"zz\")a", "!a")]
    [InlineData("a(assert-exists: \"a\")", "a")]
    [InlineData("(assert-exists: \"\")a", "!a")]
    [InlineData("(if: false)(assert-exists: \"zz\")a", "!a")]
    public void Assertions(string body, string expected) => Assert.Equal(expected, Shown(Open(body).Render()));

    [Theory]
    [InlineData("(after-error:)[q](print: 1+\"a\")", "q!")]
    [InlineData("(print: 1+\"a\")(after-error:)[q]", "!")]
    [InlineData("(after-error:)[(nope: 3)q](nope: 1)", "!q!")]
    [InlineData("(after-error:)[q](after-error:)[r](nope: 1)(nope: 2)", "qr!!")]
    [InlineData("(after-error:)+(if: false)[q](nope: 1)", "q!")]
    [InlineData("(set: _t to 4)(after-error:)[_t](nope: 1)", "4!")]
    [InlineData("(after-error:)(print: \"q\")(nope: 1)", "q!")]
    [InlineData("(after-error:)+(verbatim:)(print: \"*q*\")(nope: 1)", "*q*!")]
    [InlineData("(after-error:)+(for: each _i, 1, 2)[_i](nope: 1)", "12!")]
    [InlineData("(after-error:)[q](assert-exists: ?k)", "q!")]
    public void AfterError(string body, string expected) => Assert.Equal(expected, Shown(Open(body).Render()));

    [Fact]
    public void AfterError_HearsOneFromAClickOnce()
    {
      var session = Open("(after-error:)[q](link-repeat: \"p\")[(nope: 1)]");
      var page = session.Render();
      Assert.Equal("p", Shown(page));
      Assert.Equal("qp!", Shown(page = session.DispatchEvent(FirstRegion(page))));
      Assert.Equal("qp!!", Shown(session.DispatchEvent(FirstRegion(page))));
    }

    /// <summary>The condition of an <c>(event:)</c> has nowhere to write its error, so it goes before the hook.</summary>
    [Fact]
    public void AfterError_HearsOneFromAnEvent()
    {
      var session = Open("(after-error:)[q](event: when 1 + \"a\" is 2)[r]");
      var page = session.Render();
      Assert.Equal("", Shown(page));
      for (int i = 0; i < 3; i++) page = session.Tick(20) ?? page;
      Assert.Equal("q!", Shown(page));
    }

    [Theory]
    [InlineData("(append-with: \"b\")[a]", "ab")]
    [InlineData("(prepend-with: [b])[a]", "ba")]
    [InlineData("(replace-with: \"b\")[a]", "b")]
    [InlineData("(append-with: \"b\")+(replace-with: \"c\")[a]", "c")]
    [InlineData("(replace-with: \"c\")+(append-with: \"b\")[a]", "cb")]
    [InlineData("(prepend-with: \"$x\")[(set: $x to 5)a]", "0a")]
    [InlineData("(append-with: \"_x\")[(set: _x to 3)a]", "a3")]
    [InlineData("(append-with: \"(print: 1+1)\")[a]", "a2")]
    [InlineData("(append-with: \"b\")(print: 5)", "5b")]
    [InlineData("(append-with: \"b\")+(if: false)[a]", "")]
    [InlineData("(append-with: \"*b*\")+(verbatim:)[*a*]", "*a**b*")]
    [InlineData("(for: each _i, 1, 2)+(append-with: \",\")[_i]", "1,2,")]
    [InlineData("(append-with: \"b\")|k>[a](rerun: ?k)", "a")]
    [InlineData("(append-with: \"b\")|k)[a](show: ?k)", "a")]
    [InlineData("|k>[z](append-with: \"b\")+(replace: ?k)[a]", "ab")]
    [InlineData("(append-with: 5)[a]", "!a")]
    [InlineData("|k>[z](enchant: ?k, (append-with: \"b\"))", "z!")]
    [InlineData("(print: (append-with: \"b\") is (append-with: \"b\"))", "true")]
    public void AddedContent(string body, string expected) => Assert.Equal(expected, Shown(Open(body).Render()));
  }
}
