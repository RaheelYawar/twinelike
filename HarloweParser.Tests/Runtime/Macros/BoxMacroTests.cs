using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Harlowe.Runtime.Saving;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(box:)</c>, against what the Harlowe 3.3.9 build does: the sizing line,
  /// the height, the order arguments are checked in, and how a box attaches and
  /// composes.
  /// </summary>
  public class BoxMacroTests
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

    /// <summary>The text a player sees, links included, with each error as <c>!</c>.</summary>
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

    private static BoxSpec OnlyBox(RenderResult result)
    {
      BoxSpec found = null;
      foreach (var style in Styles(result))
      {
        if (style.Box == null) continue;
        Assert.Null(found);
        found = style.Box;
      }
      Assert.NotNull(found);
      return found;
    }

    private static string FirstError(RenderResult result)
      => result.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.Error)?.Content;

    private static double Percent(int part, int whole) => part / (double)whole * 100;

    // ----- the sizing line -----

    [Theory]
    [InlineData("X", 0, 1, 1)]
    [InlineData("=XX=", 1, 2, 4)]
    [InlineData("==X", 2, 1, 3)]
    [InlineData("XXX=", 0, 3, 4)]
    [InlineData("=X", 1, 1, 2)]
    [InlineData("X=", 0, 1, 2)]
    [InlineData("==XX==", 2, 2, 6)]
    [InlineData("=XxxxXxxxXxxxX=", 1, 13, 15)]
    [InlineData(" ", 0, 1, 1)]
    [InlineData("\n", 0, 1, 1)]
    [InlineData("=X\n", 1, 2, 3)]
    [InlineData("= =", 1, 1, 3)]
    // JavaScript lengths: the emoji is two UTF-16 code units.
    [InlineData("=\U0001F600=", 1, 2, 4)]
    public void SizingLine_GivesMarginAndWidth(string line, int left, int inner, int length)
    {
      var result = Render("(box:\"" + line + "\")[a]");
      Assert.Equal("a", Shown(result));
      var box = OnlyBox(result);
      Assert.Equal(Percent(left, length), box.MarginLeftPercent);
      Assert.Equal(Percent(inner, length), box.WidthPercent);
      Assert.Null(box.HeightLines);
    }

    [Fact]
    public void ThirdWidthPercentages_AreJavaScriptsDoubles()
    {
      var box = OnlyBox(Render("(box:\"==X\")[a]"));
      Assert.Equal(66.66666666666666, box.MarginLeftPercent);
      Assert.Equal(33.33333333333333, box.WidthPercent);
    }

    [Theory]
    [InlineData("XX")]
    [InlineData("")]
    [InlineData("=")]
    [InlineData("==")]
    [InlineData("X=X")]
    [InlineData("=X=X=")]
    [InlineData("=X=\n")]
    [InlineData("\U0001F600")]
    public void NotASizingLine_ErrorsAndTheHookStillRenders(string line)
    {
      var result = Render("(box:\"" + line + "\")[a]");
      Assert.Equal("!a", Shown(result));
      Assert.Contains("sizing line", FirstError(result));
      Assert.Empty(Styles(result));
    }

    // ----- the height -----

    [Theory]
    [InlineData("1", 1)]
    [InlineData("3", 3)]
    [InlineData("3.0", 3)]
    [InlineData("4/2", 2)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData("2147483648", int.MaxValue)]
    [InlineData("1e21", int.MaxValue)]
    public void Height_IsWholeLines(string height, int lines)
    {
      var result = Render("(box:\"=XX=\", " + height + ")[a]");
      Assert.Equal("a", Shown(result));
      Assert.Equal(lines, OnlyBox(result).HeightLines);
    }

    [Fact]
    public void InfiniteHeight_MeansNoHeight()
    {
      // 3.3.9 accepts it and writes CSS the browser drops.
      var result = Render("(box:\"X\", (num:\"Infinity\"))[a]");
      Assert.Equal("a", Shown(result));
      Assert.Null(OnlyBox(result).HeightLines);
    }

    [Theory]
    [InlineData("2.5")]
    [InlineData("0")]
    [InlineData("-0")]
    [InlineData("-1")]
    [InlineData("1.5e21")]
    [InlineData("0 - (num:\"Infinity\")")]
    [InlineData("(num:\"Infinity\") - (num:\"Infinity\")")]
    [InlineData("\"3\"")]
    [InlineData("true")]
    public void NotAPositiveWholeNumber_ErrorsAndTheHookStillRenders(string height)
    {
      var result = Render("(box:\"X\", " + height + ")[a]");
      Assert.Equal("!a", Shown(result));
      Assert.Contains("2nd value", FirstError(result));
      Assert.Empty(Styles(result));
    }

    [Fact]
    public void TheHeightIsCheckedBeforeTheSizingLine()
    {
      Assert.Contains("2nd value", FirstError(Render("(box:\"XX\", 0)[a]")));
    }

    [Theory]
    [InlineData("(box: 5)[a]", "1st value")]
    [InlineData("(box: 5, 0)[a]", "1st value")]
    [InlineData("(box:)[a]", "at least 1")]
    [InlineData("(box:\"X\", 1, 2)[a]", "at most 2")]
    public void WrongArguments_ErrorAndTheHookStillRenders(string source, string message)
    {
      var result = Render(source);
      Assert.Equal("!a", Shown(result));
      Assert.Contains(message, FirstError(result));
      Assert.Empty(Styles(result));
    }

    [Fact]
    public void DocumentedExamples()
    {
      var half = OnlyBox(Render("(box:\"=XX=\", 1)[Chapter complete]"));
      Assert.Equal(new BoxSpec(50, 25, 1), half);
      var right = OnlyBox(Render("(box:\"==X\", 3)[Chapter complete]"));
      Assert.Equal(new BoxSpec(Percent(1, 3), Percent(2, 3), 3), right);
      var full = OnlyBox(Render("(box:\"X\", 7)[Chapter complete]"));
      Assert.Equal(new BoxSpec(100, 0, 7), full);
    }

    // ----- as a value -----

    [Fact]
    public void Unattached_IsAnError()
    {
      Assert.Equal("!", Shown(Render("(box:\"=XX=\")")));
    }

    [Fact]
    public void Printed_NamesTheMacro()
    {
      Assert.Equal("[A (box:) changer]", Shown(Render("(print: (box:\"=XX=\"))")));
    }

    [Theory]
    [InlineData("(print: (box:\"X\") is (box:\"X\"))", "true")]
    [InlineData("(print: (box:\"=X=\") is (box:\"==X\"))", "false")]
    [InlineData("(print: (box:\"X\", 2) is (box:\"X\"))", "false")]
    [InlineData("(set: $b to (box:\"=X=\"))(print: $b is (box:\"=X=\"))", "true")]
    public void Is_ComparesTheBox(string source, string shown)
    {
      Assert.Equal(shown, Shown(Render(source)));
    }

    [Fact]
    public void Is_SameLayoutFromDifferentLines_IsTrue_UnlikeReference()
    {
      // Changer equality is structural here; reference compares the arguments.
      Assert.Equal("true", Shown(Render("(print: (box:\"=XX=\") is (box:\"==XXXX==\"))")));
    }

    [Fact]
    public void StoredInAVariable_AppliesWhereAttached()
    {
      var result = Render("(set: $b to (box:\"=X=\", 2))$b[a]");
      Assert.Equal("a", Shown(result));
      Assert.Equal(new BoxSpec(Percent(1, 3), Percent(1, 3), 2), OnlyBox(result));
    }

    [Fact]
    public void SavedInAVariable_LoadsTheSameBox()
    {
      var story = Story("(set: $b to (box:\"=XX=\", 3))");
      story.AddPassage(new HarlowePassage { Name = "saver", RawBody = "(save-game: \"s\")" });
      story.AddPassage(new HarlowePassage { Name = "show", RawBody = "$b[a]" });
      var storage = new InMemorySaveStorage();
      var first = new StorySession(story, storage);
      first.Render();
      first.Goto("saver");

      var later = new StorySession(story, storage);
      Assert.True(later.LoadGame("s"));
      var result = later.Goto("show");
      Assert.Equal("a", Shown(result));
      Assert.Equal(new BoxSpec(50, 25, 3), OnlyBox(result));
    }

    // ----- attachment and composition -----

    [Fact]
    public void AttachesToALink()
    {
      var result = Render("(box:\"=X=\")[[b]]");
      Assert.Equal("b", Shown(result));
      Assert.Equal(new BoxSpec(Percent(1, 3), Percent(1, 3), null), OnlyBox(result));
    }

    [Fact]
    public void AttachesToACommand()
    {
      var result = Render("(box:\"=X=\")(print: 1)");
      Assert.Equal("1", Shown(result));
      OnlyBox(result);
    }

    [Fact]
    public void StylesALinkLabel()
    {
      var result = Render("(link:\"go\", (box:\"=X=\"))[x]");
      Assert.Equal("go", Shown(result));
      Assert.Equal(new BoxSpec(Percent(1, 3), Percent(1, 3), null), OnlyBox(result));
    }

    [Fact]
    public void SpaceBeforeTheHook_IsRemoved()
    {
      Assert.Equal("x a y", Shown(Render("x (box:\"=X=\") [a] y")));
    }

    [Theory]
    [InlineData("(box:\"=XX=\")+(bg: red)[a]")]
    [InlineData("(bg: red)+(box:\"=XX=\")[a]")]
    public void ComposesWithOtherChangers_InOneLayer(string source)
    {
      var layer = Assert.Single(Styles(Render(source)));
      Assert.Equal(new BoxSpec(50, 25, null), layer.Box);
      Assert.NotNull(layer.BackgroundColor);
    }

    [Fact]
    public void TextStyleNone_ClearsABoxBeforeIt_ButNotAfter()
    {
      Assert.Empty(Styles(Render("(box:\"=X=\")+(text-style:\"none\")[a]")));
      OnlyBox(Render("(text-style:\"none\")+(box:\"=X=\")[a]"));
    }

    [Fact]
    public void AFalseCondition_HidesTheHookAndPushesNoBox()
    {
      var result = Render("(if: false)+(box:\"=X=\")[a]");
      Assert.Equal("", Shown(result));
      Assert.Empty(Styles(result));
    }

    [Fact]
    public void Nested_EachHookIsItsOwnBox()
    {
      var styles = Styles(Render("(box:\"=X=\", 2)[(box:\"X\")[inner]]"));
      Assert.Equal(2, styles.Count);
      Assert.Equal(2, styles[0].Box.HeightLines);
      Assert.Equal(100, styles[1].Box.WidthPercent);
    }

    [Fact]
    public void EnchantsThePassage()
    {
      var result = Render("(enchant: ?passage, (box:\"XXX=\"))a");
      Assert.Equal("a", Shown(result));
      Assert.Equal(new BoxSpec(75, 0, null), OnlyBox(result));
    }

    [Fact]
    public void EnchantsANamedHook()
    {
      var result = Render("|h>[a](enchant: ?h, (box:\"=X=\"))");
      Assert.Equal("a", Shown(result));
      OnlyBox(result);
    }

    [Fact]
    public void UnderTheHarlowe4Profile_ANumberHeightStillWorks()
    {
      var story = Story("(box:\"=XX=\", 2)[a]");
      story.FormatVersion = "4.0.0";
      var result = new StorySession(story).Render();
      Assert.Equal("a", Shown(result));
      Assert.Equal(2, OnlyBox(result).HeightLines);
    }

    // ----- BoxSpec -----

    [Fact]
    public void BoxSpec_HasValueEquality()
    {
      Assert.Equal(new BoxSpec(50, 25, 3), new BoxSpec(50, 25, 3));
      Assert.Equal(new BoxSpec(50, 25, 3).GetHashCode(), new BoxSpec(50, 25, 3).GetHashCode());
      Assert.NotEqual(new BoxSpec(50, 25, 3), new BoxSpec(50, 25, null));
      Assert.NotEqual(new BoxSpec(50, 25, 3), new BoxSpec(50, 25, 4));
      Assert.NotEqual(new BoxSpec(50, 25, null), new BoxSpec(50, 0, null));
      Assert.NotEqual(new BoxSpec(50, 25, null), new BoxSpec(25, 25, null));
      Assert.False(new BoxSpec(50, 25, null).Equals(null));
      Assert.False(new BoxSpec(50, 25, null).Equals("x"));
    }
  }
}
