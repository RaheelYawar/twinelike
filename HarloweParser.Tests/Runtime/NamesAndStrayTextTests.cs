using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// What makes a name, what doesn't belong inside a macro, and how several
  /// assignments in one macro run. The results are real 3.3.9's, and the
  /// bench's <c>syntax</c> suite has many more.
  /// </summary>
  public class NamesAndStrayTextTests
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

    // ----- names -----

    [Theory]
    [InlineData("(set: $5a to 'q')[$5a]", "q")]
    [InlineData("(set: _005_OF_999 to 'q')[_005_OF_999]", "q")]
    [InlineData("(set: $_a to 'q')[$_a]", "q")]
    [InlineData("It costs $5, or $5_000.", "It costs $5, or $5_000.")]
    [InlineData("(set: $a\uD83D\uDE00 to 'q')[$a\uD83D\uDE00]", "q")]
    [InlineData("(set: $m to (dm: '5a', 1, '2nds', 2))(print: $m's 5a)(print: 2nds of $m)", "12")]
    public void AName_MayStartWithADigit_IfItHasALetter(string body, string shown)
      => Assert.Equal(shown, Shown(body));

    /// <summary>The ending is the Cyrillic letter U+0430, as a Russian story would add to a name.</summary>
    [Fact]
    public void ALetterOfAnotherAlphabet_EndsAName()
      => Assert.Equal("Ann\u0430", Shown("(set: $name to 'Ann')$name\u0430"));

    [Fact]
    public void AWordInAnotherAlphabetBeforeAColon_IsProse()
      => Assert.Equal("(\u0410\u0431\u0432: x)", Shown("(\u0410\u0431\u0432: x)"));

    // ----- stray text -----

    [Theory]
    [InlineData("(print: 1!)", "\"!\"")]
    [InlineData("(print: 1 && 2)", "\"&&\"")]
    [InlineData("(print: {1})", "\"{\"")]
    [InlineData("(print: $5)", "\"$\"")]
    [InlineData("(print: \u201Ca\u201D)", "\"\u201C\"")]
    [InlineData("(print: \\1)", "\"\\1\"")]
    public void StrayText_IsAnErrorThatQuotesIt(string body, string quoted)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      var errors = new StorySession(story, 42).Render().Entries.FindAll(e => e.Kind == BufferedRenderOutput.Kind.Error);
      Assert.Contains(quoted + " isn't valid Harlowe syntax for the inside of a macro call.", Assert.Single(errors).Content);
    }

    // ----- several assignments -----

    [Theory]
    [InlineData("(set: $a to 1, $b to $a + 1)", "1 6")]
    [InlineData("(set: $a to 1, $b to $a)", "1 1")]
    [InlineData("(set: $a to $b, $b to $a)", "7 7")]
    [InlineData("(set: $a to it + 1, $a to it + 1)", "6 7")]
    [InlineData("(put: 1 into $a, $a + 1 into $b)", "1 6")]
    [InlineData("(unpack: (a: 1, 2) into (a: $a, $b), (a: $a, $b) into (a: $b, $a))", "7 5")]
    [InlineData("(move: $a into $b, $b into $a)", "5 0")]
    [InlineData("(set: num-type $a to 1, $b to $a + 1)", "1 6")]
    public void EachValueIsWorkedOut_BeforeAnyIsSet(string macro, string shown)
      => Assert.Equal(shown, Shown("(set: $a to 5)(set: $b to 7)" + macro + "$a $b"));

    [Theory]
    [InlineData("(set: $a to 1, $b to 1 + 'x')")]
    [InlineData("(set: $a to 1, $b's 1st to 1)")]
    [InlineData("(put: 1 into $a, $b's x into $b)")]
    public void AnErrorInOne_StopsThemAll(string macro)
      => Assert.Equal("!5 7", Shown("(set: $a to 5)(set: $b to 7)" + macro + "$a $b"));

    [Theory]
    [InlineData("(set: $i to 2, $r's ($i) to 9)", "9,2")]
    [InlineData("(set: $r's 1st to 9, $r's 2nd to 8)", "9,8")]
    [InlineData("(set: $r's 3rd to 9, $r's 4th to 8)", "1,2,9,8")]
    [InlineData("(set: $r's 3rd to 9, $r's last to 8)", "1,2,8")]
    public void ADataNameIsWorkedOutFirst_AndItsPlaceFoundLast(string macro, string shown)
      => Assert.Equal(shown, Shown("(set: $i to 1)(set: $r to (a: 1, 2))" + macro + "(print: $r)"));
  }
}
