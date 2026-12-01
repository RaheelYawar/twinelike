using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// A lambda whose clause calls a macro that runs the same lambda again would
  /// recurse until the host's stack ran out, a crash nothing can catch. These
  /// stop with an in-prose error instead, within a custom macro's limits.
  /// </summary>
  public class LambdaRecursionTests
  {
    private static string Shown(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      var text = new StringBuilder();
      foreach (var entry in new StorySession(story, 42).Render().Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    [Theory]
    [InlineData("(set: $f to _x via (altered: $f, _x))(print: (altered: $f, 1))")]
    [InlineData("(set: $f to _x via (str-replaced: \"a\", $f, _x))(print: (str-replaced: \"a\", $f, \"a\"))")]
    [InlineData("(set: $p to _x where (find: $p, _x)'s length > 0)(print: (find: $p, 1))")]
    [InlineData("(set: $f to _x making _t via (folded: $f, _x, _t))(print: (folded: $f, 1, 2))")]
    public void ASelfCallingLambda_StopsWithAnError(string source)
    {
      Assert.Equal("!", Shown(source));
    }

    [Fact]
    public void ALambdaCallingAnotherLambda_StillWorks()
    {
      Assert.Equal("4,6", Shown("(set: $g to _y via _y * 2)(set: $f to _x via (altered: $g, _x)'s 1st)(print: (altered: $f, 2, 3))"));
    }
  }
}
