using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Harlowe;
using Harlowe.Runtime;

namespace Twinelike.Probe
{
  /// <summary>
  /// What the style layers around one piece of text come to. Each snippet
  /// renders as passage <c>test</c>, after a passage <c>b</c>, so it has a turn
  /// to undo.
  /// </summary>
  internal static class Styles
  {
    /// <summary>
    /// For each snippet, the layers around its first <c>x</c>, outermost first,
    /// in the words <c>record styles</c> uses for the elements there. A layer
    /// that styles nothing is left out, as an element without CSS is.
    /// </summary>
    public static int Run(string casesFile, string outFile)
    {
      var cases = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(casesFile));
      var output = new List<object>(cases.Count);
      foreach (var source in cases)
      {
        var layers = LayersAround(AfterB(source), (e, inLink) =>
          (e.Kind == BufferedRenderOutput.Kind.Text || e.Kind == BufferedRenderOutput.Kind.Link) && e.Content.Contains('x'));
        if (layers == null) { output.Add("(no x)"); continue; }
        var described = new List<string>();
        double size = 1;
        foreach (var layer in layers)
        {
          string text = Describe(layer, ref size);
          if (text.Length > 0) described.Add(text);
        }
        output.Add(described);
      }
      Program.WriteJson(outFile, output);
      return 0;
    }

    /// <summary>
    /// For each snippet, the depart, arrive and milliseconds of the passage
    /// transition its first link plays, by the rule <see cref="StyleSpec.PassageLink"/>
    /// gives a host: the innermost marked layer around the link that sets each,
    /// or Harlowe's own.
    /// </summary>
    public static int LinkTransitions(string casesFile, string outFile)
    {
      var cases = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(casesFile));
      var output = new List<string>(cases.Count);
      foreach (var source in cases)
      {
        var result = AfterB(source);
        // A passage link, or else the label of a (link:) or (link-undo:).
        var layers = LayersAround(result, (e, inLink) => e.Kind == BufferedRenderOutput.Kind.Link)
          ?? LayersAround(result, (e, inLink) => e.Kind == BufferedRenderOutput.Kind.Text && inLink);
        if (layers == null) { output.Add("(no passage followed)"); continue; }
        string depart = "instant", arrive = "dissolve";
        double time = 800;
        foreach (var layer in layers)
        {
          if (!layer.PassageLink) continue;
          depart = layer.TransitionDepart ?? depart;
          arrive = layer.TransitionArrive ?? arrive;
          time = layer.TransitionTime ?? time;
        }
        if (depart == "instant" && arrive == "instant") time = 0;
        output.Add(depart + " " + arrive + " " + Number(time, 0));
      }
      Program.WriteJson(outFile, output);
      return 0;
    }

    private static RenderResult AfterB(string source)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = source });
      story.StartNode = story.GetPassage("b").Pid;
      var session = new StorySession(story, 42);
      session.Render();
      return session.Goto("test");
    }

    /// <summary>The layers open at the first entry <paramref name="wanted"/> accepts, outermost first, or null. It's also told whether the entry is in a click region.</summary>
    private static List<StyleSpec> LayersAround(RenderResult result, Func<BufferedRenderOutput.Entry, bool, bool> wanted)
    {
      var open = new List<StyleSpec>();
      var clicks = new Stack<bool>();
      foreach (var e in result.Entries)
      {
        if (wanted(e, clicks.Contains(true))) return open;
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) open.Add(e.Style);
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) open.RemoveAt(open.Count - 1);
        else if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) clicks.Push(e.Region.Kind == InteractionKind.Click);
        else if (e.Kind == BufferedRenderOutput.Kind.EndInteractive) clicks.Pop();
      }
      return null;
    }

    /// <summary>One layer in the recorder's words and order. <paramref name="size"/> is the text's size around the layer, in Harlowe's base sizes, and then in it.</summary>
    private static string Describe(StyleSpec s, ref double size)
    {
      var parts = new List<string>();
      bool shaped = s.FloatBox != null || s.Box != null;
      if (s.FloatBox != null)
        parts.Add("panel " + Number(s.FloatBox.LeftPercent) + "," + Number(s.FloatBox.TopPercent) + " " + Number(s.FloatBox.WidthPercent) + "x" + Number(s.FloatBox.HeightPercent));
      if (s.Box != null)
        parts.Add("box " + Number(s.Box.MarginLeftPercent) + "+" + Number(s.Box.WidthPercent) + (s.Box.HeightLines != null ? " " + s.Box.HeightLines + " lines" : ""));
      if (s.Button != null)
      {
        bool fills = s.Button.WidthPercent == 100 && s.Button.MarginLeftPercent == null;
        parts.Add(shaped && fills ? "button" : "button " + Number(s.Button.MarginLeftPercent ?? 0) + "+" + Number(s.Button.WidthPercent));
      }
      if (s.Alignment != null || s.AlignCenterOffsetPercent != null)
      {
        string align = "align " + (s.Alignment?.ToString().ToLowerInvariant() ?? "unset");
        // An off-centre block is half as wide as what's around it. Any other fills it.
        if (s.AlignCenterOffsetPercent != null) align += " " + s.AlignCenterOffsetPercent + "+50";
        else if (!shaped && s.Button == null) align += " 0+100";
        parts.Add(align);
      }
      if (s.Bold) parts.Add("bold");
      if (s.Italic) parts.Add("italic");
      if (s.Underline) parts.Add("underline");
      if (s.Strikethrough) parts.Add("strike");
      var effects = new List<TextEffect>(s.Effects);
      effects.Sort();
      foreach (var effect in effects) parts.Add(effect == TextEffect.UpsideDown ? "upside-down" : effect == TextEffect.FadeInOut ? "fade-in-out" : effect.ToString().ToLowerInvariant());
      if (s.Color != null) parts.Add("colour " + Css(s.Color));
      if (s.BackgroundColor != null) parts.Add("background " + Css(s.BackgroundColor));
      if (s.BackgroundImage != null) parts.Add("image " + s.BackgroundImage);
      if (s.FontFamily != null) parts.Add("font " + s.FontFamily);
      bool shifted = effects.Contains(TextEffect.Superscript) || effects.Contains(TextEffect.Subscript);
      if (s.FontSize != null) size = double.Parse(s.FontSize.Replace("rem", ""), CultureInfo.InvariantCulture);
      else if (shifted) size *= 0.83;
      if (s.FontSize != null || shifted) parts.Add("size " + Number(size, 2));
      if (s.Opacity != null) parts.Add("opacity " + Number(s.Opacity.Value, 2));
      if (s.Transition != null) parts.Add("transition " + s.Transition + " " + Number(s.TransitionTime ?? 800, 0));
      // A link's passage transition is link-t8n's to check. Nothing else has one.
      if (s.TransitionDepart != null && !s.PassageLink) parts.Add("depart " + s.TransitionDepart);
      if (s.TransitionArrive != null && !s.PassageLink) parts.Add("arrive " + s.TransitionArrive);
      return string.Join("; ", parts);
    }

    private static string Number(double value, int places = 1) => Math.Round(value, places).ToString(CultureInfo.InvariantCulture);

    /// <summary>A colour as a browser prints it, <c>rgb(…)</c> when it's opaque.</summary>
    private static string Css(string colour) => Regex.Replace(colour, @"^rgba\((.*), 1\)$", "rgb($1)");
  }
}
