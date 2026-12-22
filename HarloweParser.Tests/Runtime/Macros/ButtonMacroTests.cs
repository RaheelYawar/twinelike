using System.Collections.Generic;
using System.Text;
using Harlowe.Runtime;
using Harlowe.Runtime.Saving;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(button:)</c>, against what the Harlowe 3.3.9 build does, and the order
  /// of events a host sees around the links it makes buttons.
  /// </summary>
  public class ButtonMacroTests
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

    /// <summary>The events, compactly: <c>[B</c> opens a button layer, <c>[S</c> any other, <c>&lt;I</c> a click region.</summary>
    private static string Events(RenderResult result)
    {
      var sb = new StringBuilder();
      foreach (var e in result.Entries)
      {
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.PushStyle: sb.Append(e.Style.Button != null ? "[B " : "[S "); break;
          case BufferedRenderOutput.Kind.PopStyle: sb.Append("] "); break;
          case BufferedRenderOutput.Kind.BeginInteractive: sb.Append("<I "); break;
          case BufferedRenderOutput.Kind.EndInteractive: sb.Append("I> "); break;
          case BufferedRenderOutput.Kind.BeginLink: sb.Append("<L "); break;
          case BufferedRenderOutput.Kind.EndLink: sb.Append("L> "); break;
          case BufferedRenderOutput.Kind.Link: sb.Append("Link(" + e.Content + ") "); break;
          case BufferedRenderOutput.Kind.Text: sb.Append("'" + e.Content + "' "); break;
          case BufferedRenderOutput.Kind.Error: sb.Append("! "); break;
          default: sb.Append(e.Kind + " "); break;
        }
      }
      return sb.ToString().TrimEnd();
    }

    private static List<StyleSpec> Styles(RenderResult result)
    {
      var list = new List<StyleSpec>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle) list.Add(entry.Style);
      return list;
    }

    private static ButtonSpec OnlyButton(RenderResult result)
    {
      ButtonSpec found = null;
      foreach (var style in Styles(result))
      {
        if (style.Button == null) continue;
        Assert.Null(found);
        found = style.Button;
      }
      Assert.NotNull(found);
      return found;
    }

    private static string FirstError(RenderResult result)
      => result.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.Error)?.Content;

    // ----- the sizing line -----

    [Fact]
    public void NoLine_IsFullWidthWithNoMargin()
    {
      var result = Render("(button:)[[Go to the cemetery->b]]");
      Assert.Equal("Go to the cemetery", Shown(result));
      Assert.Equal(new ButtonSpec(100, null), OnlyButton(result));
    }

    [Theory]
    [InlineData("=XXX=", 60, 20)]
    [InlineData("X", 100, 0)]
    [InlineData(" ", 100, 0)]
    [InlineData("=X", 50, 50)]
    [InlineData("=\U0001F600=", 50, 25)]
    public void ALine_SetsWidthAndMargin(string line, double width, double marginLeft)
    {
      var result = Render("(button: \"" + line + "\")[[b]]");
      Assert.Equal("b", Shown(result));
      Assert.Equal(new ButtonSpec(width, marginLeft), OnlyButton(result));
    }

    [Theory]
    [InlineData("XX")]
    [InlineData("")]
    [InlineData("=")]
    [InlineData("X=X")]
    [InlineData("\U0001F600")]
    public void NotASizingLine_ErrorsAndTheLinkStillRenders(string line)
    {
      var result = Render("(button: \"" + line + "\")[[b]]");
      Assert.Equal("!b", Shown(result));
      Assert.Contains("sizing line", FirstError(result));
      Assert.Empty(Styles(result));
    }

    [Theory]
    [InlineData("(button: 5)[[b]]", "1st value")]
    [InlineData("(button: \"X\", \"Y\")[[b]]", "at most 1")]
    public void WrongArguments_ErrorAndTheLinkStillRenders(string source, string message)
    {
      var result = Render(source);
      Assert.Equal("!b", Shown(result));
      Assert.Contains(message, FirstError(result));
      Assert.Empty(Styles(result));
    }

    // ----- what a host sees -----

    [Theory]
    [InlineData("(button:)[[b]]", "[B Link(b) ]")]
    [InlineData("(button:)(link-goto: \"go\", \"b\")", "[B Link(go) ]")]
    [InlineData("(button:)[a [[b]] c]", "[B 'a ' Link(b) ' c' ]")]
    [InlineData("(button:)[a]", "[B 'a' ]")]
    [InlineData("(link: \"go\", (button:))[x]", "[B <I 'go' I> ]")]
    [InlineData("[[b]](enchant: ?link, (button:))", "[B Link(b) ]")]
    [InlineData("(link: \"go\")[x](enchant: ?link, (button:))", "[B <I 'go' I> ]")]
    [InlineData("|h>[c](click: ?h, (button:))[x]", "[B <I 'c' I> ]")]
    [InlineData("(button:)(print: 1)", "[B '1' ]")]
    public void TheButtonLayerHoldsTheLinksAndRegions(string source, string events)
    {
      Assert.Equal(events, Events(Render(source)));
    }

    [Fact]
    public void AStructuredLinkLabel_IsBracketedInsideTheButtonLayer()
    {
      var session = new StorySession(Story("(button:)[[go->b]](append: ?link)[''!'']"));
      session.OutputFeatures = OutputFeatures.LinkLabels;
      Assert.Equal("[B <L 'go' [S '!' ] L> ]", Events(session.Render()));
    }

    [Fact]
    public void ChangeOnALinkLabel_PutsTheLayerAroundTheRegion()
    {
      // As (enchant:) does: in 3.3.9 the (change:) wraps the label's
      // <tw-link>, which is the region (recorded).
      Assert.Equal("[B <I 'go' I> ]", Events(Render("(link: \"go\")[x](change: ?link, (button:))")));
    }

    [Fact]
    public void AnEnchantedLinkReveal_IsNoLongerAButtonOnceClicked()
    {
      var session = new StorySession(Story("(link-reveal: \"go\")[ x](enchant: ?link, (button:))"));
      var first = session.Render();
      OnlyButton(first);
      var region = first.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.BeginInteractive).Region;
      var after = session.DispatchEvent(region.Id);
      Assert.Equal("go x", Shown(after));
      Assert.Empty(Styles(after));
    }

    // ----- as a value -----

    [Fact]
    public void Unattached_IsAnError()
    {
      Assert.Equal("!", Shown(Render("(button:)")));
    }

    [Fact]
    public void Printed_NamesTheMacro()
    {
      Assert.Equal("[A (button:) changer]", Shown(Render("(print: (button:))")));
    }

    [Theory]
    [InlineData("(print: (button:) is (button:))", "true")]
    [InlineData("(print: (button:\"=X=\") is (button:\"=X=\"))", "true")]
    // No line keeps the margin null, so a full-width line isn't the same button.
    [InlineData("(print: (button:\"X\") is (button:))", "false")]
    public void Is_ComparesTheButton(string source, string shown)
    {
      Assert.Equal(shown, Shown(Render(source)));
    }

    [Fact]
    public void StoredInAVariable_AppliesWhereAttached()
    {
      var result = Render("(set: $b to (button: \"=X=\"))$b[[b]]");
      Assert.Equal("b", Shown(result));
      Assert.Equal(new ButtonSpec(1 / 3.0 * 100, 1 / 3.0 * 100), OnlyButton(result));
    }

    [Theory]
    [InlineData("(button:)", 100, null)]
    [InlineData("(button: \"=XXX=\")", 60, 20.0)]
    public void SavedInAVariable_LoadsTheSameButton(string button, double width, double? marginLeft)
    {
      var story = Story("(set: $b to " + button + ")");
      story.AddPassage(new HarlowePassage { Name = "saver", RawBody = "(save-game: \"s\")" });
      story.AddPassage(new HarlowePassage { Name = "show", RawBody = "$b[[b]]" });
      var storage = new InMemorySaveStorage();
      var first = new StorySession(story, storage);
      first.Render();
      first.Goto("saver");

      var later = new StorySession(story, storage);
      Assert.True(later.LoadGame("s"));
      var result = later.Goto("show");
      Assert.Equal("b", Shown(result));
      Assert.Equal(new ButtonSpec(width, marginLeft), OnlyButton(result));
    }

    // ----- composition -----

    [Fact]
    public void TextStyleNone_WidensAButtonBeforeIt_AndLeavesOneAfter()
    {
      // What makes it a button in 3.3.9 is a class, which (text-style: "none")
      // leaves alone, so all it takes away is the width and margin.
      Assert.Equal(new ButtonSpec(100, null), OnlyButton(Render("(button: \"=XXX=\")+(text-style: \"none\")[[b]]")));
      Assert.Equal(new ButtonSpec(60, 20), OnlyButton(Render("(text-style: \"none\")+(button: \"=XXX=\")[[b]]")));
    }

    [Fact]
    public void AFalseCondition_HidesTheLinkAndPushesNoButton()
    {
      var result = Render("(if: false)+(button:)[[b]]");
      Assert.Equal("", Shown(result));
      Assert.Empty(Styles(result));
    }

    [Theory]
    [InlineData("(button:)+(bg: red)[[b]]")]
    [InlineData("(bg: red)+(button:)[[b]]")]
    public void ComposesWithOtherChangers_InOneLayer(string source)
    {
      var layer = Assert.Single(Styles(Render(source)));
      Assert.Equal(new ButtonSpec(100, null), layer.Button);
      Assert.NotNull(layer.BackgroundColor);
    }

    // ----- ButtonSpec -----

    [Fact]
    public void ButtonSpec_HasValueEquality()
    {
      Assert.Equal(new ButtonSpec(100, null), new ButtonSpec(100, null));
      Assert.Equal(new ButtonSpec(60, 20).GetHashCode(), new ButtonSpec(60, 20).GetHashCode());
      Assert.NotEqual(new ButtonSpec(100, null), new ButtonSpec(100, 0));
      Assert.NotEqual(new ButtonSpec(60, 20), new ButtonSpec(60, 10));
      Assert.NotEqual(new ButtonSpec(60, 20), new ButtonSpec(50, 20));
      Assert.False(new ButtonSpec(100, null).Equals(null));
      Assert.False(new ButtonSpec(100, 0).Equals(new BoxSpec(100, 0, null)));
    }
  }
}
