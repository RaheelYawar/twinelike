using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Harlowe.Runtime.Saving;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(float-box:)</c>, against what the Harlowe 3.3.9 build does: two sizing
  /// lines, one across the window and one down it, checked after their types.
  /// </summary>
  public class FloatBoxMacroTests
  {
    private static HarloweStory Story(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    private static RenderResult Render(string body) => new StorySession(Story(body)).Render();

    private static string Shown(RenderResult result)
    {
      var text = new StringBuilder();
      foreach (var entry in result.Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text || entry.Kind == BufferedRenderOutput.Kind.Link) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    private static List<StyleSpec> Styles(RenderResult result)
    {
      var list = new List<StyleSpec>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle) list.Add(entry.Style);
      return list;
    }

    private static FloatBoxSpec OnlyFloatBox(RenderResult result)
    {
      FloatBoxSpec found = null;
      foreach (var style in Styles(result))
      {
        if (style.FloatBox == null) continue;
        Assert.Null(found);
        found = style.FloatBox;
      }
      Assert.NotNull(found);
      return found;
    }

    private static string FirstError(RenderResult result)
      => result.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.Error)?.Content;

    private static double Percent(int part, int whole) => part / (double)whole * 100;

    // ----- the sizing lines -----

    [Fact]
    public void DocumentedExamples()
    {
      Assert.Equal(new FloatBoxSpec(0, 0, 20, 20), OnlyFloatBox(Render("(float-box: \"X====\",\"Y====\")[CASH: $35,101]")));
      Assert.Equal(
        new FloatBoxSpec(20, Percent(6, 7), 60, Percent(1, 7)),
        OnlyFloatBox(Render("(float-box: \"=XXX=\",\"======Y\")[Marvin: \"Really?\"]")));
    }

    [Fact]
    public void FullWindow()
    {
      Assert.Equal(new FloatBoxSpec(0, 0, 100, 100), OnlyFloatBox(Render("(float-box: \"X\", \"Y\")[a]")));
    }

    [Fact]
    public void LinesAreMeasuredInUtf16CodeUnits()
    {
      var result = Render("(float-box: \"=\U0001F600=\", \"=Y=\")[a]");
      Assert.Equal("a", Shown(result));
      Assert.Equal(new FloatBoxSpec(25, Percent(1, 3), 50, Percent(1, 3)), OnlyFloatBox(result));
    }

    [Theory]
    [InlineData("\"XX\", \"Y\"", "\"XX\"")]
    [InlineData("\"X\", \"YY\"", "\"YY\"")]
    [InlineData("\"XX\", \"YY\"", "\"XX\"")]
    [InlineData("\"\", \"=Y=\"", "not \"\"")]
    [InlineData("\"=X=\", \"\"", "not \"\"")]
    [InlineData("\"\U0001F600\", \"Y\"", "\"\U0001F600\"")]
    public void NotASizingLine_NamesTheFirstBadOne_AndTheHookStillRenders(string lines, string named)
    {
      var result = Render("(float-box: " + lines + ")[a]");
      Assert.Equal("!a", Shown(result));
      Assert.Contains("sizing line", FirstError(result));
      Assert.Contains(named, FirstError(result));
      Assert.Empty(Styles(result));
    }

    [Theory]
    [InlineData("(float-box: \"XX\", 3)[a]", "2nd value")]
    [InlineData("(float-box: 5, \"Y\")[a]", "1st value")]
    [InlineData("(float-box: \"X\")[a]", "at least 2")]
    [InlineData("(float-box:)[a]", "at least 2")]
    [InlineData("(float-box: \"X\", \"Y\", \"Z\")[a]", "at most 2")]
    public void WrongArguments_AreCheckedBeforeTheLines(string source, string message)
    {
      var result = Render(source);
      Assert.Equal("!a", Shown(result));
      Assert.Contains(message, FirstError(result));
      Assert.Empty(Styles(result));
    }

    // ----- as a value -----

    [Fact]
    public void Unattached_IsAnError()
    {
      Assert.Equal("!", Shown(Render("(float-box: \"=X=\", \"=Y=\")")));
    }

    [Fact]
    public void Printed_NamesTheMacro()
    {
      Assert.Equal("[A (float-box:) changer]", Shown(Render("(print: (float-box: \"X\", \"Y\"))")));
    }

    [Theory]
    [InlineData("(print: (float-box:\"X\",\"Y\") is (float-box:\"X\",\"Y\"))", "true")]
    [InlineData("(print: (float-box:\"X\",\"Y\") is (float-box:\"X\",\"=Y\"))", "false")]
    [InlineData("(print: (float-box:\"X\",\"Y\") is (box:\"X\"))", "false")]
    public void Is_ComparesTheFloatBox(string source, string shown)
    {
      Assert.Equal(shown, Shown(Render(source)));
    }

    [Fact]
    public void StoredInAVariable_AppliesWhereAttached()
    {
      var result = Render("(set: $f to (float-box: \"=X=\", \"=Y=\"))$f[a]");
      Assert.Equal("a", Shown(result));
      Assert.Equal(new FloatBoxSpec(Percent(1, 3), Percent(1, 3), Percent(1, 3), Percent(1, 3)), OnlyFloatBox(result));
    }

    [Fact]
    public void SavedInAVariable_LoadsTheSameFloatBox()
    {
      var story = Story("(set: $f to (float-box: \"=XXX=\", \"======Y\"))");
      story.AddPassage(new HarlowePassage { Name = "saver", RawBody = "(save-game: \"s\")" });
      story.AddPassage(new HarlowePassage { Name = "show", RawBody = "$f[a]" });
      var storage = new InMemorySaveStorage();
      var first = new StorySession(story, storage);
      first.Render();
      first.Goto("saver");

      var later = new StorySession(story, storage);
      Assert.True(later.LoadGame("s"));
      var result = later.Goto("show");
      Assert.Equal("a", Shown(result));
      Assert.Equal(new FloatBoxSpec(20, Percent(6, 7), 60, Percent(1, 7)), OnlyFloatBox(result));
    }

    // ----- attachment and composition -----

    [Fact]
    public void AttachesToALinkACommandAndALinkLabel()
    {
      var link = Render("(float-box: \"=X=\", \"=Y=\")[[b]]");
      Assert.Equal("b", Shown(link));
      OnlyFloatBox(link);
      var command = Render("(float-box: \"=X=\", \"=Y=\")(print: 1)");
      Assert.Equal("1", Shown(command));
      OnlyFloatBox(command);
      var label = Render("(link: \"go\", (float-box: \"=X=\", \"=Y=\"))[x]");
      Assert.Equal("go", Shown(label));
      OnlyFloatBox(label);
    }

    [Theory]
    [InlineData("(float-box: \"=X=\", \"=Y=\")+(bg: red)[a]")]
    [InlineData("(bg: red)+(float-box: \"=X=\", \"=Y=\")[a]")]
    public void ComposesWithOtherChangers_InOneLayer(string source)
    {
      var layer = Assert.Single(Styles(Render(source)));
      Assert.Equal(new FloatBoxSpec(Percent(1, 3), Percent(1, 3), Percent(1, 3), Percent(1, 3)), layer.FloatBox);
      Assert.NotNull(layer.BackgroundColor);
    }

    [Fact]
    public void TextStyleNone_ClearsAFloatBoxBeforeIt_ButNotAfter()
    {
      Assert.Empty(Styles(Render("(float-box: \"=X=\", \"=Y=\")+(text-style: \"none\")[a]")));
      OnlyFloatBox(Render("(text-style: \"none\")+(float-box: \"=X=\", \"=Y=\")[a]"));
    }

    [Fact]
    public void AFalseCondition_HidesTheHookAndPushesNoFloatBox()
    {
      var result = Render("(if: false)+(float-box: \"=X=\", \"=Y=\")[a]");
      Assert.Equal("", Shown(result));
      Assert.Empty(Styles(result));
    }

    [Fact]
    public void EnchantsThePassageAndANamedHook()
    {
      var passage = Render("(enchant: ?passage, (float-box: \"=X=\", \"=Y=\"))a");
      Assert.Equal("a", Shown(passage));
      OnlyFloatBox(passage);
      var hook = Render("|h>[a](enchant: ?h, (float-box: \"=X=\", \"=Y=\"))");
      Assert.Equal("a", Shown(hook));
      OnlyFloatBox(hook);
    }

    // ----- FloatBoxSpec -----

    [Fact]
    public void FloatBoxSpec_HasValueEquality()
    {
      Assert.Equal(new FloatBoxSpec(1, 2, 3, 4), new FloatBoxSpec(1, 2, 3, 4));
      Assert.Equal(new FloatBoxSpec(1, 2, 3, 4).GetHashCode(), new FloatBoxSpec(1, 2, 3, 4).GetHashCode());
      Assert.NotEqual(new FloatBoxSpec(1, 2, 3, 4), new FloatBoxSpec(0, 2, 3, 4));
      Assert.NotEqual(new FloatBoxSpec(1, 2, 3, 4), new FloatBoxSpec(1, 0, 3, 4));
      Assert.NotEqual(new FloatBoxSpec(1, 2, 3, 4), new FloatBoxSpec(1, 2, 0, 4));
      Assert.NotEqual(new FloatBoxSpec(1, 2, 3, 4), new FloatBoxSpec(1, 2, 3, 0));
      Assert.False(new FloatBoxSpec(1, 2, 3, 4).Equals(null));
      Assert.False(new FloatBoxSpec(1, 2, 3, 4).Equals(new BoxSpec(3, 1, null)));
    }
  }
}
