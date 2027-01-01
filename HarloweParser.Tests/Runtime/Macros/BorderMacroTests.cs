using System.Collections.Generic;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(border:)</c> and its family, <c>(corner-radius:)</c>,
  /// <c>(text-indent:)</c> and <c>(text-rotate:)</c>. The values are the CSS
  /// real 3.3.9 gives the hook, and the bench's <c>styles</c> suite has hundreds
  /// of combinations.
  /// </summary>
  public class BorderMacroTests
  {
    private static List<BufferedRenderOutput.Entry> Entries(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story, 42).Render().Entries;
    }

    private static StyleSpec Layer(string body)
      => Assert.Single(Entries(body).FindAll(e => e.Kind == BufferedRenderOutput.Kind.PushStyle)).Style;

    private static string Error(string body)
      => Assert.Single(Entries(body).FindAll(e => e.Kind == BufferedRenderOutput.Kind.Error)).Content;

    private static Sides<T> Of<T>(T top, T right, T bottom, T left) => new Sides<T>(top, right, bottom, left);

    [Fact]
    public void Border_TakesOneToFourSides_AsCssDoes()
    {
      const BorderLine solid = BorderLine.Solid, none = BorderLine.None, twice = BorderLine.Double, groove = BorderLine.Groove;
      Assert.Equal(Of(solid, solid, solid, solid), Layer("(border: 'solid')[x]").BorderLines);
      Assert.Equal(Of(solid, none, solid, none), Layer("(b4r: 'SOLID', 'none')[x]").BorderLines);
      Assert.Equal(Of(solid, none, twice, none), Layer("(border: 'solid', 'none', 'double')[x]").BorderLines);
      Assert.Equal(Of(solid, none, twice, groove), Layer("(border: 'solid', 'none', 'double', 'groove')[x]").BorderLines);
    }

    [Fact]
    public void ABordersParts_MergeIntoOneLayer()
    {
      var layer = Layer("(border-colour: #ff0000, 'blue')+(border: 'solid')+(border-size: 3, 0.5)[x]");
      Assert.Equal(Of("rgba(255, 0, 0, 1)", "blue", "rgba(255, 0, 0, 1)", "blue"), layer.BorderColors);
      Assert.Equal(Of(3, 0.5, 3, 0.5), layer.BorderWidths);
      Assert.Equal(BorderLine.Solid, layer.BorderLines.Left);
      Assert.Null(Layer("(border: 'solid')[x]").BorderWidths);
    }

    /// <summary>The first radius in a composition gives the padding, and a box before it keeps its own.</summary>
    [Fact]
    public void CornerRadius_PadsTheText()
    {
      var layer = Layer("(corner-radius: 5, 10)[x]");
      Assert.Equal(new CornerRadii(5, 10, 5, 10), layer.CornerRadius);
      Assert.Equal(Of<double>(5, 10, 5, 10), layer.Padding);
      layer = Layer("(corner-radius: 5)+(corner-radius: 6)[x]");
      Assert.Equal(new CornerRadii(6, 6, 6, 6), layer.CornerRadius);
      Assert.Equal(Of<double>(5, 5, 5, 5), layer.Padding);
      Assert.Equal(Of<double>(5, 5, 5, 5), Layer("(corner-radius: 5)+(box: '=X=')[x]").Padding);
      Assert.Null(Layer("(box: '=X=')+(corner-radius: 5)[x]").Padding);
      Assert.Equal(Of<double>(0, 0, 0, 0), Layer("(corner-radius: 0)+(corner-radius: 5)[x]").Padding);
      Assert.Null(Layer("(corner-radius: 0)+(box: '=X=')[x]").Padding);
    }

    [Fact]
    public void Rotations_AddUpInOrder()
    {
      Assert.Equal(new[] { new TextRotation(RotationAxis.X, 45), new TextRotation(RotationAxis.Z, -30), new TextRotation(RotationAxis.Y, 10) },
        Layer("(text-rotate-x: 45)+(text-rotate: -30)+(text-rotate-y: 10)[x]").Rotations);
      Assert.Equal(9, Layer("(text-indent: 4)+(text-indent: 9)[x]").TextIndent);
    }

    [Fact]
    public void Source_HasTheNamesAndColoursHarloweKeeps()
      => Assert.Equal("(border:\"solid\")+(border-size:2)+(border-colour:\"rgba(230, 25, 25, 1)\")+(text-rotate-z:3)",
        string.Concat(Entries("(verbatim-print: (source: (b4r: 'So-Lid')+(b4r-size: 2)+(b4r-color: red)+(text-rotate: 3)))").ConvertAll(e => e.Content)));

    [Fact]
    public void None_TakesThemOff()
      => Assert.Empty(Entries("(border: 'solid')+(corner-radius: 5)+(text-rotate: 9)+(text-style: 'none')[x]").FindAll(e => e.Kind == BufferedRenderOutput.Kind.PushStyle));

    [Theory]
    [InlineData("(print: (border: 'solid') is (b4r: 'SOLID'))")]
    [InlineData("(print: (text-rotate: 30) is (text-rotate-z: 30))")]
    [InlineData("(print: (corner-radius: 5) is (corner-radius: 5))")]
    [InlineData("(print: (border-colour: red) is not (border-colour: blue))")]
    public void OnesThatLookTheSame_AreEqual(string body)
      => Assert.Equal("true", Assert.Single(Entries(body)).Content);

    [Theory]
    [InlineData("(border: 'thick')[x]", "isn't a border")]
    [InlineData("(border: 1)[x]", "isn't a border")]
    [InlineData("(border-size: -1)[x]", "0 or more")]
    [InlineData("(corner-radius: '5')[x]", "0 or more")]
    [InlineData("(text-indent: -5)[x]", "0 or more")]
    [InlineData("(text-rotate: '5')[x]", "requires a Number")]
    [InlineData("(border-colour: 1)[x]", "Colours or Strings")]
    [InlineData("(border-size: 1, 2, 3, 4, 5)[x]", "border-size")]
    public void AWrongValue_IsAnError(string body, string expected)
      => Assert.Contains(expected, Error(body));

    [Fact]
    public void AStoredOne_ComesBackFromASave()
    {
      const string changer = "(border: 'dotted', 'none')+(border-size: 3)+(corner-radius: 2)+(text-indent: 4)+(text-rotate-x: 30)";
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "a", RawBody = "(set: $c to " + changer + ")" });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "$c[x]" });
      story.StartNode = story.GetPassage("a").Pid;
      var session = new StorySession(story, 42);
      session.Render();
      session.Goto("b");
      string save = session.SaveGameToString();
      var other = new StorySession(story, 42);
      Assert.True(other.LoadGameFromString(save));
      var pushed = other.Render().Entries.FindAll(e => e.Kind == BufferedRenderOutput.Kind.PushStyle);
      Assert.Equal(Layer(changer + "[x]"), Assert.Single(pushed).Style);
    }
  }
}
