using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// How the styles of changers joined with <c>+</c> merge into the one layer a
  /// host gets, as Harlowe puts them all on the hook's one element. What the
  /// snippets give was recorded on the Harlowe 3.3.9 build, except where a
  /// comment says otherwise, and the bench's <c>styles</c> suite compares
  /// thousands more.
  /// </summary>
  public class StyleMergeTests
  {
    // ----- every field and effect -----

    [Fact]
    public void EveryFieldAndEffect_ComesThroughAMergeWithAnEmptyLayer()
    {
      // One that's added and forgotten in StyleMerge fails this.
      var specs = new List<StyleSpec> { new StyleSpec { Button = new ButtonSpec(100, null) } };
      foreach (var field in typeof(StyleSpec).GetFields(BindingFlags.Public | BindingFlags.Instance))
      {
        var spec = new StyleSpec();
        StyleSpecTests.SetSample(spec, field);
        specs.Add(spec);
      }
      foreach (TextEffect effect in Enum.GetValues(typeof(TextEffect))) specs.Add(With(effect));

      foreach (var spec in specs)
      {
        Assert.Equal(spec, Merged(spec, new StyleSpec()));
        Assert.Equal(spec, Merged(new StyleSpec(), spec));
      }
    }

    /// <summary>Each row's effects set one CSS property in Harlowe, so only one of them can show.</summary>
    private static readonly TextEffect[][] Alternatives =
    {
      new[] { TextEffect.Mark },
      new[] { TextEffect.Superscript, TextEffect.Subscript },
      new[] { TextEffect.Condense, TextEffect.Expand },
      new[] { TextEffect.Outline, TextEffect.Shadow, TextEffect.Emboss, TextEffect.Smear, TextEffect.Blur, TextEffect.Blurrier },
      new[] { TextEffect.Mirror, TextEffect.UpsideDown },
      new[] { TextEffect.Blink, TextEffect.FadeInOut, TextEffect.Shudder, TextEffect.Rumble, TextEffect.Sway, TextEffect.Buoy, TextEffect.Fidget },
    };

    [Fact]
    public void AnEffect_ReplacesItsAlternativesAndNothingElse()
    {
      var row = new Dictionary<TextEffect, int>();
      for (int i = 0; i < Alternatives.Length; i++)
        foreach (var effect in Alternatives[i]) row.Add(effect, i);
      var all = (TextEffect[])Enum.GetValues(typeof(TextEffect));
      foreach (var effect in all)
        Assert.True(row.ContainsKey(effect), $"{effect} isn't in Alternatives. Say what it replaces there and in StyleMerge.PropertyOf.");

      foreach (var first in all)
      {
        foreach (var second in all)
        {
          // "fidget" is the one animation Harlowe applies after the rest, wherever it's written.
          var expected = row[first] != row[second] ? With(first, second) : With(first == TextEffect.Fidget ? first : second);
          Assert.Equal(expected, Merged(With(first), With(second)));
        }
      }
    }

    // ----- what a later style replaces -----

    [Theory]
    [InlineData("bold", "italic", "bold; italic")]
    [InlineData("underline", "strike", "strike")]
    [InlineData("strike", "underline", "underline")]
    [InlineData("superscript", "subscript", "subscript")]
    [InlineData("mirror", "upside-down", "upside-down")]
    [InlineData("shadow", "emboss", "emboss")]
    [InlineData("blink", "shudder", "shudder")]
    [InlineData("fidget", "shudder", "fidget")]
    [InlineData("shudder", "fidget", "fidget")]
    [InlineData("mark", "outline", "mark; outline")]
    public void TwoStyles_AreTheSameInOneCallAsInTwo(string first, string second, string layer)
    {
      Assert.Equal(layer, Around($"(text-style: \"{first}\")+(text-style: \"{second}\")[x]"));
      Assert.Equal(layer, Around($"(text-style: \"{first}\", \"{second}\")[x]"));
    }

    [Theory]
    [InlineData("(text-colour: red)+(text-colour: blue)[x]", "colour blue")]
    [InlineData("(font: \"Arial\")+(font: \"Georgia\")[x]", "font Georgia")]
    [InlineData("(opacity: 0.5)+(opacity: 0.5)[x]", "opacity 0.5")]
    [InlineData("(opacity: 0.5)+(opacity: 0.8)[x]", "opacity 0.8")]
    [InlineData("(bg: red)+(bg: blue)[x]", "background blue")]
    [InlineData("(bg: \"pic.png\")+(bg: \"b.png\")[x]", "image b.png")]
    // An image lies over a colour, whichever comes first.
    [InlineData("(bg: \"pic.png\")+(bg: blue)[x]", "background blue; image pic.png")]
    [InlineData("(bg: blue)+(bg: \"pic.png\")[x]", "background blue; image pic.png")]
    // "mark" is a background colour.
    [InlineData("(text-style: \"mark\")+(bg: blue)[x]", "background blue")]
    [InlineData("(bg: blue)+(text-style: \"mark\")[x]", "mark")]
    [InlineData("(bg: \"pic.png\")+(text-style: \"mark\")[x]", "mark; image pic.png")]
    // A superscript has a size of its own, unless one follows it.
    [InlineData("(text-size: 2)+(text-size: 3)[x]", "size 3rem")]
    [InlineData("(text-style: \"superscript\")+(text-size: 2)[x]", "superscript; size 2rem")]
    [InlineData("(text-size: 2)+(text-style: \"superscript\")[x]", "superscript")]
    [InlineData("(text-style: \"superscript\")+(text-size: 2)+(text-style: \"subscript\")[x]", "subscript")]
    // Text that blinks or fades has its opacity animated, so its own never shows.
    [InlineData("(opacity: 0.5)+(text-style: \"fade-in-out\")[x]", "fade-in-out")]
    [InlineData("(text-style: \"fade-in-out\")+(opacity: 0.5)[x]", "fade-in-out")]
    [InlineData("(text-style: \"blink\")+(opacity: 0.5)[x]", "blink")]
    [InlineData("(text-style: \"shudder\")+(opacity: 0.5)[x]", "shudder; opacity 0.5")]
    [InlineData("(text-style: \"blink\")+(opacity: 0.5)+(text-style: \"shudder\")[x]", "shudder; opacity 0.5")]
    public void ALaterStyle_ReplacesWhatSetsTheSameThing(string source, string layer)
    {
      Assert.Equal(layer, Around(source));
    }

    [Fact]
    public void AMergedLayersOwnSuperscriptAndSize_StayTogether()
    {
      // They're a raised size, as (text-style: "superscript")+(text-size: 2) sends them.
      var raised = With(TextEffect.Superscript);
      raised.FontSize = "2rem";
      Assert.Equal(raised, Merged(new StyleSpec { FontSize = "3rem" }, raised));
      var flagged = new StyleSpec { Superscript = true, FontSize = "2rem" };
      Assert.Equal(flagged, Merged(raised, flagged));
      Assert.Equal(With(TextEffect.Subscript), Merged(flagged, With(TextEffect.Subscript)));
    }

    // ----- one element, one shape -----

    [Theory]
    [InlineData("(box: \"==X\", 2)+(box: \"X\")[x]", "box 0+100 2 lines")]
    [InlineData("(box: \"X\")+(box: \"=XX=\", 3)[x]", "box 25+50 3 lines")]
    // A box or panel caps the width of what follows it. A button only sets it.
    [InlineData("(box: \"=XX=\")+(button: \"=XXX=\")[x]", "box 20+50; button")]
    [InlineData("(button: \"=XXX=\")+(box: \"=XX=\")[x]", "box 25+50; button")]
    [InlineData("(box: \"=XX=\")+(button:)[x]", "box 25+50; button")]
    // So a width and a margin can add up to more than there is.
    [InlineData("(button: \"=XXX=\")+(button:)[x]", "button 20+100")]
    [InlineData("(box: \"X\")+(button: \"==X\")+(button:)[x]", "box 66.7+100; button")]
    // A panel stays one, and a margin moves it.
    [InlineData("(float-box: \"X=\", \"=X=\")+(float-box: \"=X=\", \"X=\")[x]", "panel 33.3,0 33.3x50")]
    [InlineData("(box: \"=XX=\")+(float-box: \"X=\", \"X=\")[x]", "panel 25,0 50x50")]
    [InlineData("(float-box: \"X=\", \"X=\")+(box: \"=XX=\")[x]", "panel 25,0 50x50")]
    [InlineData("(box: \"==X\")+(float-box: \"==X\", \"X=\")[x]", "panel 133.3,0 33.3x50")]
    [InlineData("(float-box: \"X\", \"X=\")+(button: \"=X=\")[x]", "panel 33.3,0 33.3x50; button")]
    [InlineData("(button: \"=X=\")+(float-box: \"X\", \"X=\")[x]", "panel 33.3,0 100x50; button")]
    [InlineData("(float-box: \"=XX=\", \"X=\")+(button:)[x]", "panel 25,0 50x50; button")]
    [InlineData("(box: \"=XX=\")+(float-box: \"X=\", \"X=\")+(box: \"X\")[x]", "panel 0,0 100x50")]
    // Centred text takes half the width at most, with its arrow's margin or an even one. Justified text takes half.
    [InlineData("(box: \"=XX=\")+(align: \"=><==\")[x]", "box 17+50; align center")]
    [InlineData("(align: \"=><==\")+(box: \"=XX=\")[x]", "box 25+50; align center")]
    [InlineData("(box: \"X\")+(align: \"=><=\")[x]", "box 25+50; align center")]
    [InlineData("(box: \"X\")+(align: \"<==>\")[x]", "box 0+50; align justify")]
    [InlineData("(box: \"=XX=\")+(align: \"==>\")[x]", "box 25+50; align right")]
    [InlineData("(button:)+(align: \"=><=\")[x]", "button 25+50; align center")]
    [InlineData("(button:)+(align: \"=><==\")[x]", "button 17+50; align center")]
    [InlineData("(button:)+(align: \"<==>\")[x]", "button 0+50; align justify")]
    [InlineData("(button:)+(align: \"==>\")[x]", "button 0+100; align right")]
    [InlineData("(float-box: \"X\", \"X=\")+(align: \"=><=\")[x]", "panel 0,0 50x50; align center")]
    [InlineData("(float-box: \"X\", \"X=\")+(align: \"=><==\")[x]", "panel 17,0 50x50; align center")]
    [InlineData("(box: \"==X\")+(align: \"=><=\")+(button: \"=XXX=\")[x]", "box 20+50; button; align center")]
    [InlineData("(align: \"=><==\")+(box: \"=XX=\")+(align: \"==>\")[x]", "box 25+50; align right")]
    // On its own, an alignment keeps the width and margin that the ones before it set.
    [InlineData("(align: \"==>\")+(align: \"=><==\")[x]", "align center 17+50")]
    [InlineData("(align: \"=><==\")+(align: \"==>\")[x]", "align right 17+50")]
    [InlineData("(align: \"=><=\")+(align: \"<==\")[x]", "align left 25+50")]
    [InlineData("(align: \"=><==\")+(align: \"<==>\")[x]", "align justify 17+50")]
    [InlineData("(align: \"=><==\")+(align: \"=><=\")[x]", "align center 25+50")]
    [InlineData("(align: \"<==>\")+(align: \"==>\")[x]", "align right 0+50")]
    [InlineData("(align: \"<==\")+(align: \"==>\")[x]", "align right")]
    [InlineData("(align: \"=><=\")+(align: \"<==>\")[x]", "align justify 25+50")]
    [InlineData("(align: \"=><=\")+(button:)[x]", "button 25+50; align center")]
    // Harlowe gives this panel two lines' height. FloatBoxSpec has no lines, so it keeps its own.
    [InlineData("(float-box: \"X\", \"X=\")+(box: \"X\", 2)[x]", "panel 0,0 100x50")]
    public void ShapesInOneComposition_AreOneShape(string source, string layer)
    {
      Assert.Equal(layer, Around(source));
    }

    // Harlowe's keyframes set left or top, from 0, so a panel's own never show. A margin does.
    [Theory]
    [InlineData("shudder", "0,33.3", "25,33.3")]
    [InlineData("sway", "0,33.3", "25,33.3")]
    [InlineData("rumble", "25,0", "50,0")]
    [InlineData("buoy", "25,0", "50,0")]
    [InlineData("fidget", "0,0", "25,0")]
    [InlineData("blink", "25,33.3", "50,33.3")]
    [InlineData("fade-in-out", "25,33.3", "50,33.3")]
    [InlineData("mirror", "25,33.3", "50,33.3")]
    public void AMovingPanel_StartsFromTheWindowsEdge(string style, string place, string placeWithMargin)
    {
      const string Panel = "(float-box: \"=XX=\", \"=X=\")";
      string moving = $"(text-style: \"{style}\")";
      Assert.Equal($"panel {place} 50x33.3; {style}", Around($"{Panel}+{moving}[x]"));
      Assert.Equal($"panel {place} 50x33.3; {style}", Around($"{moving}+{Panel}[x]"));
      Assert.Equal($"panel {placeWithMargin} 50x33.3; {style}", Around($"(box: \"=XX=\")+{Panel}+{moving}[x]"));
    }

    // ----- "none" -----

    [Theory]
    [InlineData("(text-style: \"bold\", \"none\", \"italic\")[x]", "italic")]
    [InlineData("(text-style: \"italic\", \"none\")[x]", "")]
    [InlineData("(text-style: \"bold\")+(text-style: \"none\")+(text-style: \"italic\")[x]", "italic")]
    [InlineData("(text-style: \"underline\", \"bold\")+(text-style: \"none\", \"strike\")[x]", "strike")]
    [InlineData("(bg: blue)+(align: \"==>\")+(box: \"=XX=\")+(text-style: \"none\")[x]", "")]
    // What makes a button one isn't a style, so it's still a button, and loses its shape.
    [InlineData("(button: \"=XXX=\")+(text-style: \"none\")[x]", "button 0+100")]
    [InlineData("(button: \"=XXX=\")+(text-style: \"none\")+(box: \"=XX=\")[x]", "box 25+50; button")]
    [InlineData("(button: \"=XXX=\")+(text-style: \"none\")+(button: \"=X=\")[x]", "button 33.3+33.3")]
    [InlineData("(button: \"=XXX=\")+(text-style: \"bold\", \"none\", \"italic\")[x]", "button 0+100; italic")]
    // A transition isn't a style either.
    [InlineData("(bg: blue)+(t8n: \"fade\")+(text-style: \"none\")[x]", "transition fade")]
    public void None_ClearsTheStylesBeforeIt(string source, string layer)
    {
      Assert.Equal(layer, Around(source));
    }

    // ----- what's one layer, and what isn't -----

    [Theory]
    [InlineData("CHANGER[x]")]
    [InlineData("CHANGER(print: \"x\")")]
    [InlineData("CHANGER[[x->b]]")]
    [InlineData("(set: $c to CHANGER)$c[x]")]
    [InlineData("(link: \"x\", CHANGER)[y]")]
    [InlineData("(for: each _i, 1)+CHANGER[x]")]
    [InlineData("|a>[y](replace: ?a)+CHANGER[x]")]
    [InlineData("|a>[x](enchant: ?a, CHANGER)")]
    [InlineData("|a>[x](change: ?a, CHANGER)")]
    [InlineData("|a>[x](click: ?a, CHANGER)[y]")]
    [InlineData("x(enchant: ?page, CHANGER)")]
    [InlineData("(set: $m to (macro: [(output:)+CHANGER[x]]))($m:)")]
    public void WhereverItsPut_AComposedChangerIsOneLayer(string source)
    {
      Assert.Equal("box 25+50; background blue", Around(source.Replace("CHANGER", "(box: \"=XX=\")+(bg: blue)")));
    }

    [Theory]
    [InlineData("(opacity: 0.5)[(opacity: 0.5)[x]]", "opacity 0.5 | opacity 0.5")]
    [InlineData("(bg: blue)|a>[x](enchant: ?a, (opacity: 0.5)+(bg: red))", "background red; opacity 0.5 | background blue")]
    [InlineData("|a>[x](enchant: ?a, (opacity: 0.5))(enchant: ?a, (opacity: 0.5))", "opacity 0.5 | opacity 0.5")]
    [InlineData("(bg: blue)+(t8n: \"fade\")[x]", "background blue | transition fade")]
    [InlineData("(t8n: \"fade\")+(t8n-time: 2s)+(bg: blue)+(text-style: \"bold\")[x]", "bold; background blue | transition fade 2000")]
    public void SeparateElements_StaySeparateLayers(string source, string layers)
    {
      Assert.Equal(layers, Around(source));
    }

    // 3.3.9 runs the changer in front of a custom command after the command's own.
    [Theory]
    [InlineData("(text-colour: red)", "(text-colour: blue)", "colour blue")]
    [InlineData("(text-style: \"underline\")", "(text-style: \"strike\")", "strike")]
    [InlineData("(text-size: 2)", "(text-style: \"superscript\")", "superscript")]
    [InlineData("(text-style: \"superscript\")", "(text-size: 2)", "superscript; size 2rem")]
    [InlineData("(bg: blue)", "(box: \"=XX=\")", "box 25+50; background blue")]
    [InlineData("(button: \"=XXX=\")", "(text-style: \"none\")", "button 0+100")]
    [InlineData("(text-style: \"bold\", \"none\")", "(text-style: \"italic\")", "italic")]
    [InlineData("(t8n: \"fade\")+(t8n-time: 2s)", "(t8n: \"pulse\")", "transition pulse 2000")]
    public void AChangerOnACustomCommand_ComesAfterTheCommandsOwn(string own, string attached, string layers)
    {
      Assert.Equal(layers, Around($"(set: $m to (macro: [(output:)+{own}[x]])){attached}($m:)"));
    }

    // ----- a changer is a value, which a merge leaves alone -----

    [Fact]
    public void AMerge_LeavesTheLayersItReadsAsTheyWere()
    {
      var first = With(TextEffect.Mark, TextEffect.Blur);
      first.Box = new BoxSpec(50, 25, 2);
      var second = With(TextEffect.Shadow);
      second.BackgroundColor = "blue";
      StyleSpec firstBefore = first.Clone(), secondBefore = second.Clone();

      var layer = Merged(first, second);
      layer.Effects.Add(TextEffect.Blink);
      layer.Color = "red";

      Assert.Equal(firstBefore, first);
      Assert.Equal(secondBefore, second);
      Assert.NotEqual(layer, Merged(first, second));
    }

    [Fact]
    public void AStoredChanger_IsUnchangedByWhatItsComposedInto()
    {
      const string Source = "(set: $c to (bg: blue)+(text-style: \"bold\"))(set: $d to $c+(bg: red)+(text-style: \"mark\"))";
      Assert.Equal("bold; mark", Around(Source + "$c[y]$d[x]"));
      Assert.Equal("bold; background blue", Around(Source + "$d[y]$c[x]"));
    }

    [Fact]
    public void AHostsOwnPatch_IsMergedWithTheRest()
    {
      var changer = Changer.FromStyle(new StyleSpec { Bold = true, Color = "blue" })
        .Compose(Changer.FromPatches(new HostPatch()))
        .Compose(Changer.FromStyle(new StyleSpec { Italic = true }));
      Assert.Equal(new StyleSpec { Bold = true, Italic = true, Color = "red" }, LayerOf(changer));
    }

    private sealed class HostPatch : IChangerPatch
    {
      public void Apply(HookDescriptor descriptor)
      {
        descriptor.Styles.Add(null);
        descriptor.Styles.Add(new StyleSpec { Color = "red" });
      }
    }

    // ----- helpers -----

    private static StyleSpec With(params TextEffect[] effects)
    {
      var spec = new StyleSpec();
      spec.Effects.AddRange(effects);
      return spec;
    }

    /// <summary>The layer a host gets from changers that set these, joined with <c>+</c>.</summary>
    private static StyleSpec Merged(StyleSpec first, StyleSpec second)
      => LayerOf(Changer.FromStyle(first).Compose(Changer.FromStyle(second)));

    private static StyleSpec LayerOf(Changer changer)
    {
      var output = new BufferedRenderOutput();
      changer.Apply(output, o => o.Text("x"));
      return Assert.Single(output.Entries.FindAll(e => e.Kind == BufferedRenderOutput.Kind.PushStyle)).Style;
    }

    /// <summary>The layers around the first <c>x</c> on a page, outermost first, with <c>|</c> between them.</summary>
    private static string Around(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.StartNode = story.GetPassage("test").Pid;
      var open = new List<string>();
      foreach (var e in new StorySession(story).Render().Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) open.Add(Describe(e.Style));
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) open.RemoveAt(open.Count - 1);
        else if (e.Kind == BufferedRenderOutput.Kind.Error) return "error: " + e.Content;
        else if (e.Content != null && e.Content.Contains("x")) return string.Join(" | ", open);
      }
      return "(no x)";
    }

    /// <summary>
    /// A layer in the words of the bench's recordings: a box or button by its
    /// margin and width, a panel by its left, top, width and height.
    /// </summary>
    private static string Describe(StyleSpec s)
    {
      var parts = new List<string>();
      if (s.FloatBox != null) parts.Add($"panel {Number(s.FloatBox.LeftPercent)},{Number(s.FloatBox.TopPercent)} {Number(s.FloatBox.WidthPercent)}x{Number(s.FloatBox.HeightPercent)}");
      if (s.Box != null) parts.Add($"box {Number(s.Box.MarginLeftPercent)}+{Number(s.Box.WidthPercent)}" + (s.Box.HeightLines != null ? $" {s.Box.HeightLines} lines" : ""));
      if (s.Button != null)
      {
        bool fills = (s.Box != null || s.FloatBox != null) && s.Button.Equals(new ButtonSpec(100, null));
        parts.Add(fills ? "button" : $"button {Number(s.Button.MarginLeftPercent ?? 0)}+{Number(s.Button.WidthPercent)}");
      }
      if (s.Alignment != null) parts.Add("align " + s.Alignment.ToString().ToLowerInvariant() + (s.AlignBlock != null ? " " + s.AlignBlock.MarginLeftPercent + "+" + s.AlignBlock.WidthPercent : ""));
      if (s.Bold) parts.Add("bold");
      if (s.Italic) parts.Add("italic");
      if (s.Underline) parts.Add("underline");
      if (s.Strikethrough) parts.Add("strike");
      foreach (var effect in s.Effects) parts.Add(Regex.Replace(effect.ToString(), "(?<!^)([A-Z])", "-$1").ToLowerInvariant());
      if (s.Color != null) parts.Add("colour " + Colour(s.Color));
      if (s.BackgroundColor != null) parts.Add("background " + Colour(s.BackgroundColor));
      if (s.BackgroundImage != null) parts.Add("image " + s.BackgroundImage);
      if (s.FontFamily != null) parts.Add("font " + s.FontFamily);
      if (s.FontSize != null) parts.Add("size " + s.FontSize);
      if (s.Opacity != null) parts.Add("opacity " + Number(s.Opacity.Value));
      if (s.Css != null) parts.Add("css " + s.Css);
      if (s.Transition != null) parts.Add("transition " + s.Transition + (s.TransitionTime != null ? " " + Number(s.TransitionTime.Value) : ""));
      return string.Join("; ", parts);
    }

    private static string Number(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);

    private static string Colour(string css)
      => css == "rgba(230, 25, 25, 1)" ? "red" : css == "rgba(25, 127, 230, 1)" ? "blue" : css;
  }
}
