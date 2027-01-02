using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>What becomes of the last space of a hook in <c>{…}</c>. Measured on 3.3.9.</summary>
  public class BraceSpacingTests
  {
    private static string Shown(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      var text = new StringBuilder();
      foreach (var entry in new StorySession(story, 42).Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Html) text.Append(entry.Content);
      return text.ToString();
    }

    /// <summary>It goes when only macros and hooks follow, since they're empty while the hook collapses.</summary>
    [Theory]
    [InlineData("{[a ](print: \"b\")}", "ab")]
    [InlineData("{[a ][b ][c]}", "abc")]
    [InlineData("{(if: true)[a ](print: \"b\")}", "ab")]
    [InlineData("{(for: each _i, 1, 2)[x ]}", "xx")]
    [InlineData("{''[a ]''(print: \"b\")}", "ab")]
    [InlineData("[{[a ](print: \"b\")}] c", "ab c")]
    [InlineData("{[a [b ] c](print: \"d\")}", "a b cd")]
    public void ItGoes(string body, string expected) => Assert.Equal(expected, Shown(body));

    /// <summary>It stays when the span has more text of its own after the hook, or the hook after its first piece.</summary>
    [Theory]
    [InlineData("{[a ](print: \"b\") c}", "a b c")]
    [InlineData("{[a ]b}", "a b")]
    [InlineData("{[a ]}{b}", "a b")]
    [InlineData("{[a ](print: \"b\")}{c}", "a bc")]
    [InlineData("{(for: each _i, 1, 2)[x _i ]}", "x 1 x 2")]
    [InlineData("{(print: \"[a ]\")(print: \"b\")}", "a b")]
    [InlineData("[a ](print: \"b\")", "a b")]
    public void ItStays(string body, string expected) => Assert.Equal(expected, Shown(body));

    /// <summary>3.3.9 writes <c>&lt;br/&gt;</c> as <c>&lt;br&gt;&lt;/br&gt;</c>, and a browser makes a line break of each.</summary>
    [Theory]
    [InlineData("a<br>b", "a<br>b")]
    [InlineData("a<br/>b", "a<br/>\nb")]
    [InlineData("a</br>b", "a\nb")]
    [InlineData("{a<br/>b}", "a<br/> b")]
    [InlineData("<script>\"<br/>\"</script>", "<script>\"<br/>\"</script>")]
    public void ASelfClosedLineBreak_IsTwo(string body, string expected) => Assert.Equal(expected, Shown(body));

    /// <summary>A spread datatype is a value like any other, which matches as its datatype does.</summary>
    [Theory]
    [InlineData("(print: 3 matches ...num)", "true")]
    [InlineData("(print: \"a\" matches ...num)", "false")]
    [InlineData("(print: 3 is a ...num)", "true")]
    [InlineData("(set: $s to ...num)(print: (a: 1, 2, \"x\") matches (a: $s, str))", "true")]
    [InlineData("(set: $s to ...num)(print: $s)", "[the ...num datatype]")]
    public void ASpreadDatatype_CanBeUsedAnywhere(string body, string expected) => Assert.Equal(expected, Shown(body));
  }
}
