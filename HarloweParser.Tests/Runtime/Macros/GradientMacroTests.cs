using System;
using System.Collections.Generic;
using Harlowe;
using Harlowe.Runtime;
using Xunit;
using Kind = Harlowe.Runtime.BufferedRenderOutput.Kind;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary><c>(gradient:)</c> and <c>(stripes:)</c>, and what a background or a meter does with one. Expected values were measured on Harlowe 3.3.9.</summary>
  public class GradientMacroTests
  {
    private const string Gradient = "(gradient: 90, 0, red, 1, blue)";
    private const string Stripes = "(stripes: 45, 10, red, white)";
    private const string GradientCss = "linear-gradient(90deg, rgba(230, 25, 25, 1) 0%,rgba(25, 127, 230, 1) 100%)";
    private const string StripesCss = "repeating-linear-gradient(45deg, rgba(230, 25, 25, 1) 0px,rgba(230, 25, 25, 1) 10px,rgba(255, 255, 255, 1) 10px,rgba(255, 255, 255, 1) 20px)";

    private static StorySession Session(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "Start", RawBody = body });
      story.StartNode = story.GetPassage("Start").Pid;
      return new StorySession(story) { OutputFeatures = OutputFeatures.Controls };
    }

    private static string Text(string body) => Session(body).Render().Text;

    private static StyleSpec StyleOf(string body) => Session(body).Render().Entries.Find(e => e.Kind == Kind.PushStyle)?.Style;

    private static string Places(GradientSpec gradient)
    {
      var places = new List<string>();
      foreach (var stop in gradient.Stops) places.Add(stop.Color + " " + Math.Round(stop.Position, 6).ToString(System.Globalization.CultureInfo.InvariantCulture));
      return string.Join("; ", places);
    }

    [Theory]
    [InlineData("90.6", "91")]
    [InlineData("-90", "270")]
    [InlineData("450", "90")]
    [InlineData("720", "0")]
    [InlineData("-0.4", "0")]
    [InlineData("359.7", "0")]
    public void TheAngle_WrapsToWholeDegrees(string angle, string expected)
      => Assert.Equal(expected, Text($"(print: (gradient: {angle}, 0, red, 1, blue)'s angle)"));

    [Theory]
    [InlineData("(print: " + Gradient + " is (gradient: 450, 1, blue, 0, red))", "true")]
    [InlineData("(print: " + Gradient + " is " + Stripes + ")", "false")]
    [InlineData("(print: " + Gradient + " is a gradient)", "true")]
    [InlineData("(print: " + Stripes + " matches gradient)", "true")]
    [InlineData("(print: red is a gradient)", "false")]
    [InlineData("(print: (datatype: " + Stripes + "))", "[the gradient datatype]")]
    [InlineData("(print: " + Gradient + "'s stops's 2nd's percent)", "1")]
    [InlineData("(print: " + Stripes + "'s stops's 3rd's pixels)", "10")]
    [InlineData("(print: " + Stripes + "'s stops's length)", "4")]
    [InlineData("(print: " + Gradient + "'s stops's 1st's colour is red)", "true")]
    [InlineData("(print: (gradient: 0, 0.5, blue, 0.5, red)'s stops's 1st's colour is blue)", "true")]
    [InlineData("(print: 'angle' of " + Gradient + ")", "90")]
    [InlineData("(set: gradient-type $g to " + Gradient + ")(print: $g's angle)", "90")]
    [InlineData("(verbatim-print: (source: " + Gradient + "))", "(gradient:90,0,red,1,blue)")]
    [InlineData("(verbatim-print: (source: " + Stripes + "))", "(stripes:45,10,red,white)")]
    [InlineData("(print: " + Gradient + ")", GradientCss)]
    [InlineData(Stripes, StripesCss)]
    public void AGradient_IsAValue(string body, string expected) => Assert.Equal(expected, Text(body));

    [Theory]
    [InlineData("(gradient: 90)", "requires at least 2")]
    [InlineData("(gradient: 90, 0, red)", "at least 2 colour-stop pairs")]
    [InlineData("(gradient: 90, 0, red, 1, blue, 0.5)", "a colour-stop percent without a colour")]
    [InlineData("(gradient: 90, red, 0, blue, 1)", "pairs of numbers and colours")]
    [InlineData("(gradient: 90, 0, red, 2, blue)", "4th value is the number 2, but should be a number between 0 and 1 or a colour")]
    [InlineData("(gradient: 90, 0, \"red\", 1, blue)", "3rd value is the string \"red\"")]
    [InlineData("(gradient: \"90\", 0, red, 1, blue)", "1st value is the string \"90\", but should be a number")]
    [InlineData("(gradient: (log: 0), 0, red, 1, blue)", "isn't infinite")]
    [InlineData("(stripes: 45, 10, red)", "requires at least 4")]
    [InlineData("(stripes: 45, 1.5, red, white)", "2nd value is the number 1.5, but should be a positive whole number")]
    [InlineData("(stripes: 45, 0, red, white)", "a positive whole number")]
    [InlineData("(stripes: 45, 10, \"red\", white)", "should be a colour")]
    [InlineData("(print: " + Gradient + "'s foo)", "You can only get the 'angle' and 'stops' of a gradient, not \"foo\".")]
    [InlineData("(print: " + Gradient + "'s (1))", "You can only get the 'angle' and 'stops' of a gradient, not the number 1.")]
    [InlineData("(print: " + Gradient + " + " + Gradient + ")", "gradient")]
    [InlineData("(set: $g to " + Gradient + ")(set: $g's angle to 4)", "I can't modify a gradient")]
    [InlineData("(text-colour: " + Gradient + ")[x]", "olour")]
    public void Mistakes_AreErrors(string body, string message)
    {
      var error = Session(body).Render().Entries.Find(e => e.Kind == Kind.Error);
      Assert.NotNull(error);
      Assert.Contains(message, error.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(Gradient)]
    [InlineData(Stripes)]
    [InlineData("(gradient: 300, 1, (rgb: 1, 2, 3, 0.5), 0.25, white, 0.1, (hsl: 120, 0.3, 0.7))")]
    [InlineData("(stripes: 0, 3, red, white, transparent)")]
    public void ASave_BringsItBack(string gradient)
    {
      var session = Session($"(set: $g to {gradient}, $c to (bg: {gradient}))");
      session.Render();
      Assert.True(session.TryGetVariable("g", out var before));
      session.LoadGameFromString(session.SaveGameToString());
      session.Render();
      Assert.True(session.TryGetVariable("g", out var after));
      Assert.Equal(before, after);
      Assert.Equal(before.AsGradient.Spec.Css, after.AsGradient.Spec.Css);
    }

    [Fact]
    public void ABackground_HasItsStops()
    {
      var gradient = StyleOf($"(bg: {Gradient})[x]").BackgroundGradient;
      Assert.Equal(90, gradient.Angle);
      Assert.False(gradient.IsRepeating);
      Assert.False(gradient.InPixels);
      Assert.Equal("rgba(230, 25, 25, 1) 0; rgba(25, 127, 230, 1) 1", Places(gradient));

      var stripes = StyleOf($"(bg: {Stripes})[x]").BackgroundGradient;
      Assert.True(stripes.IsRepeating);
      Assert.True(stripes.InPixels);
      Assert.Equal(StripesCss, stripes.Css);
    }

    [Fact]
    public void AnImageAndAGradient_ReplaceEachOther_AndAColourStays()
    {
      var style = StyleOf($"(bg: \"a.png\")+(bg: {Gradient})+(bg: navy)[x]");
      Assert.Null(style.BackgroundImage);
      Assert.Equal(GradientCss, style.BackgroundGradient.Css);
      Assert.NotNull(style.BackgroundColor);
      style = StyleOf($"(bg: {Gradient})+(bg: \"a.png\")[x]");
      Assert.Null(style.BackgroundGradient);
      Assert.Equal("a.png", style.BackgroundImage);
    }

    [Theory]
    [InlineData("linear-gradient(red, blue)", 180, "red 0; blue 1")]
    [InlineData("linear-gradient(0.25turn, red, lime, blue)", 90, "red 0; lime 0.5; blue 1")]
    [InlineData("linear-gradient(to left, rgb(1, 2, 3) 20%, blue)", 270, "rgb(1, 2, 3) 0.2; blue 1")]
    [InlineData("LINEAR-GRADIENT(to top right, red, blue)", 45, "red 0; blue 1")]
    [InlineData("linear-gradient(red 50%, lime 20%, blue)", 180, "red 0.5; lime 0.5; blue 1")]
    [InlineData("linear-gradient(red 10% 40%, blue 40% 60%)", 180, "red 0.1; red 0.4; blue 0.4; blue 0.6")]
    [InlineData("linear-gradient(red, a, b, c 40%, blue)", 180, "red 0; a 0.133333; b 0.266667; c 0.4; blue 1")]
    [InlineData("repeating-linear-gradient(-45deg, red 0px, blue 10px)", -45, "red 0; blue 10")]
    public void ACssString_GivesItsStops(string css, double angle, string places)
    {
      var gradient = StyleOf($"(bg: \"{css}\")[x]").BackgroundGradient;
      Assert.Equal(css, gradient.Css);
      Assert.Equal(angle, gradient.Angle, 6);
      Assert.Equal(places, Places(gradient));
    }

    [Theory]
    [InlineData("radial-gradient(red, blue)")]
    [InlineData("linear-gradient(red, 30%, blue)")]
    [InlineData("linear-gradient(red 10px, blue 50%)")]
    [InlineData("linear-gradient(red 1px, blue)")]
    [InlineData("linear-gradient(red)")]
    [InlineData("linear-gradient()")]
    [InlineData("linear-gradient(1e308rad, red, blue)")]
    [InlineData("linear-gradient(-1e999deg, red, blue)")]
    [InlineData("linear-gradient(1mile, red, blue)")]
    [InlineData("linear-gradient(in oklch, red, blue)")]
    [InlineData("linear-gradient(to left left, red, blue)")]
    [InlineData("linear-gradient(red, blue")]
    [InlineData("linear-gradient(red), blue)")]
    [InlineData("linear-gradient(,)")]
    public void OneItCannotRead_HasOnlyItsCss(string css)
    {
      var gradient = GradientSpec.FromCss(css);
      Assert.Equal(css, gradient.Css);
      Assert.Empty(gradient.Stops);
    }

    [Theory]
    [InlineData(1, "X=", Gradient, "left;background:linear-gradient(90deg, rgba(230, 25, 25, 1) 0%,rgba(25, 127, 230, 1) 400%) left/25% 100% no-repeat;")]
    [InlineData(1, "=X", Gradient, "right;background:linear-gradient(270deg, rgba(230, 25, 25, 1) 0%,rgba(25, 127, 230, 1) 400%) right/25% 100% no-repeat;")]
    [InlineData(4, "X=", Stripes, "left;background:" + StripesCss + " left/100% 100% no-repeat;")]
    [InlineData(8, "X=", Gradient, "left;background:linear-gradient(90deg, rgba(230, 25, 25, 1) 0%,rgba(25, 127, 230, 1) 50%) left/100% 100% no-repeat;")]
    [InlineData(0, "X=", Gradient, "left;\"")]
    [InlineData(4, "==X==", Gradient, "center;background:linear-gradient(270deg, rgba(230, 25, 25, 1) 0%,rgba(25, 127, 230, 1) 100%) 0% 0/50% 100% no-repeat,linear-gradient(90deg, rgba(230, 25, 25, 1) 0%,rgba(25, 127, 230, 1) 100%) 100% 0/50% 100% no-repeat;")]
    public void AMeter_ShowsPartOfIt(int value, string line, string fill, string css)
    {
      var page = Session($"(set: $v to {value})(meter: bind $v, 4, \"{line}\", \"a\", {fill})").Render();
      var control = page.Entries.Find(e => e.Kind == Kind.BeginControl).Control;
      Assert.Null(control.Color);
      Assert.Equal(fill == Stripes, control.Gradient.InPixels);
      var html = new BufferedRenderOutput();
      page.ReplayTo(new HtmlRenderOutput(html));
      Assert.Contains("text-align:" + css, html.Text);
    }

    [Fact]
    public void Html_HasTheCss()
    {
      var html = new BufferedRenderOutput();
      Session($"(bg: {Gradient})[x]").Render().ReplayTo(new HtmlRenderOutput(html));
      Assert.Contains("background-image:" + GradientCss, html.Text.Replace(": ", ":"));
    }
  }
}
