using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>Operators and keywords in capitals. The results are real 3.3.9's, and the bench's <c>operators</c> suite has more.</summary>
  public class KeywordCaseTests
  {
    private static string Shown(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      var text = new System.Text.StringBuilder();
      foreach (var entry in new StorySession(story, 42).Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      return text.ToString();
    }

    [Theory]
    [InlineData("1 IS 1", "true")]
    [InlineData("1 Is 1 AND NOT false", "true")]
    [InlineData("1 IS NOT IN (a: 2)", "true")]
    [InlineData("(a:) IS AN ARRAY", "true")]
    [InlineData("(a: 1) DOES NOT CONTAIN 2", "true")]
    [InlineData("TRUE Or False", "true")]
    [InlineData("(find: EACH _x WHERE _x > 1, 1, 2)", "2")]
    [InlineData("(folded: _x MAKING _y VIA _x + _y, 1, 2)", "3")]
    [InlineData("(altered: VIA It + POS, 1, 2)", "2,4")]
    [InlineData("(a: 1, 2)'S 2ND", "2")]
    [InlineData("2ndLast OF (a: 1, 2)", "1")]
    [InlineData("VISITS + Turn + EXITS", "2")]
    [InlineData("1 GT 2", "!")]
    public void AKeyword_IsInAnyLetterCase(string expression, string shown)
      => Assert.Equal(shown, Shown("(print: " + expression + ")"));

    [Theory]
    [InlineData("(set: $x TO 1)(put: 2 INTO $y)$x$y", "12")]
    [InlineData("(set: NUM-Type $x to 1)(set: $x to \"a\")$x", "!1")]
    [InlineData("(cycling-link: BIND $x, \"a\", \"c\")(cycling-link: 2BIND $y, \"b\", \"d\")$x$y", "abab")]
    public void AMacrosKeywords_AreInAnyLetterCase(string body, string shown)
      => Assert.Equal(shown, Shown(body));

    /// <summary>A data name and a variable keep their case.</summary>
    [Fact]
    public void ANameIsNoKeyword()
      => Assert.Equal("1 2 3 4", Shown("(set: $IS to 1, $is to 2, $d to (dm: \"IS\", 3, \"is\", 4))$IS $is (print: $d's IS) (print: is of $d)"));

    /// <summary>3.3.9 looks for <c>not</c> in small letters before an inequality sign, so a capital one does nothing.</summary>
    [Theory]
    [InlineData("3 is not < 5", "false")]
    [InlineData("3 IS not < 5", "false")]
    [InlineData("3 IS NOT < 5", "true")]
    public void ACapitalNotBeforeASign_DoesNothing(string expression, string shown)
      => Assert.Equal(shown, Shown("(print: " + expression + ")"));
  }
}
