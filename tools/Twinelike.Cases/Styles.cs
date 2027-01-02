using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Harlowe;
using Harlowe.Runtime;

namespace Twinelike.Cases
{
  /// <summary>
  /// What the style layers around one piece of text come to. Each snippet
  /// renders as passage <c>test</c>, after a passage <c>b</c>, so it has a turn
  /// to undo, and link labels keep their own layers.
  /// </summary>
  internal static class Styles
  {
    /// <summary>
    /// For each snippet, the layers around its first <c>x</c>, outermost first,
    /// in the words <c>record styles</c> uses for the elements there. A layer
    /// that styles nothing is left out, as an element without CSS is.
    /// <paramref name="hovered"/> shows them with the pointer over the text.
    /// </summary>
    public static List<object> Play(Json cases, bool hovered = false)
    {
      var output = new List<object>(cases.Items.Count);
      foreach (var source in cases.Items)
      {
        var layers = LayersAroundX(AfterB(source.Text));
        if (layers == null) { output.Add("(no x)"); continue; }
        var described = new List<string>();
        double size = 1;
        foreach (var layer in layers)
        {
          string text = Describe(hovered ? layer.Hovered() : layer, ref size);
          if (text.Length > 0) described.Add(text);
        }
        output.Add(described);
      }
      return output;
    }

    /// <summary>
    /// For each snippet, every run of text, its whitespace left out, with the
    /// layers around it, in the words of <see cref="Play"/>. Neighbouring runs
    /// with the same layers are one, and errors aren't text. A case
    /// <c>{ source, then }</c> first takes steps: <c>"click N"</c>, which
    /// clicks the Nth link, or milliseconds of time.
    /// </summary>
    public static List<object> Spans(Json cases)
    {
      var output = new List<object>(cases.Items.Count);
      foreach (var c in cases.Items)
      {
        var runs = new List<object>();
        List<object> last = null;
        var sizes = new List<double> { 1 };
        var open = new List<string>();
        var page = AfterB(c.Text ?? c["source"].Text, out var session);
        // The recorder lets this much time go before the first step.
        if (c["then"].Exists) page = session.Tick(48) ?? page;
        foreach (var step in c["then"].Items)
        {
          if (step.Text == null) page = session.Tick(step.Number) ?? page;
          else
          {
            var links = Steps.Links(page);
            int n = int.Parse(step.Text.Substring("click ".Length));
            if (n < links.Count) page = Steps.Click(session, links[n], page);
          }
        }
        foreach (var e in page.Entries)
        {
          if (e.Kind == BufferedRenderOutput.Kind.PushStyle)
          {
            double size = sizes[sizes.Count - 1];
            open.Add(Describe(e.Style, ref size));
            sizes.Add(size);
          }
          else if (e.Kind == BufferedRenderOutput.Kind.PopStyle)
          {
            open.RemoveAt(open.Count - 1);
            sizes.RemoveAt(sizes.Count - 1);
          }
          else if (e.Kind == BufferedRenderOutput.Kind.Text || e.Kind == BufferedRenderOutput.Kind.Link)
          {
            string words = Regex.Replace(e.Content, @"\s", "");
            if (words.Length == 0) continue;
            string layers = string.Join(" | ", open.FindAll(layer => layer.Length > 0));
            if (last != null && (string)last[1] == layers) last[0] = (string)last[0] + words;
            else runs.Add(last = new List<object> { words, layers });
          }
        }
        output.Add(runs);
      }
      return output;
    }

    /// <summary>
    /// For each snippet, the depart, arrive and milliseconds of the passage
    /// transition its first link plays, by the rule <see cref="StyleSpec.PassageLink"/>
    /// gives a host: the last marked layer around the link or in its label that
    /// sets each, or Harlowe's own.
    /// </summary>
    public static List<string> LinkTransitions(Json cases)
    {
      var output = new List<string>(cases.Items.Count);
      foreach (var source in cases.Items)
      {
        var layers = LayersOfFirstLink(AfterB(source.Text));
        if (layers == null) { output.Add("(no passage followed)"); continue; }
        var (depart, arrive, time) = PassageTransitionOf(layers);
        if (depart == "instant" && arrive == "instant") time = 0;
        output.Add(depart + " " + arrive + " " + Number(time, 0));
      }
      return output;
    }

    /// <summary>The passage transition that the marked layers of a link come to.</summary>
    internal static (string Depart, string Arrive, double Time) PassageTransitionOf(List<StyleSpec> layers)
    {
      string depart = "instant", arrive = "dissolve";
      double time = 800;
      foreach (var layer in layers)
      {
        if (!layer.PassageLink) continue;
        depart = layer.TransitionDepart ?? depart;
        arrive = layer.TransitionArrive ?? arrive;
        time = layer.TransitionTime ?? time;
      }
      return (depart, arrive, time);
    }

    private static RenderResult AfterB(string source) => AfterB(source, out _);

    private static RenderResult AfterB(string source, out StorySession session)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = source });
      story.StartNode = story.GetPassage("b").Pid;
      session = new StorySession(story, 42) { OutputFeatures = OutputFeatures.LinkLabels };
      session.SetFullscreen(FullscreenState.Windowed);
      session.Render();
      return session.Goto("test");
    }

    /// <summary>The layers around the page's first <c>x</c>, outermost first, or null.</summary>
    private static List<StyleSpec> LayersAroundX(RenderResult result)
    {
      var open = new List<StyleSpec>();
      foreach (var e in result.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) open.Add(e.Style);
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) open.RemoveAt(open.Count - 1);
        else if ((e.Kind == BufferedRenderOutput.Kind.Text || e.Kind == BufferedRenderOutput.Kind.Link) && e.Content.IndexOf('x') >= 0) return open;
      }
      return null;
    }

    /// <summary>The layers around the page's first link, a passage link or a <c>(link:)</c>'s or <c>(link-undo:)</c>'s, outermost first, then those in its label, in order, or null.</summary>
    internal static List<StyleSpec> LayersOfFirstLink(RenderResult result)
    {
      var layers = new List<StyleSpec>();
      // The link's own bracket, and those open in its label.
      int depth = 0;
      foreach (var e in result.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.Link && depth == 0) return layers;
        if (depth == 0 && (e.Kind == BufferedRenderOutput.Kind.BeginLink || (e.Kind == BufferedRenderOutput.Kind.BeginInteractive && e.Region.IsLink))) depth = 1;
        else if (e.Kind == BufferedRenderOutput.Kind.PushStyle) layers.Add(e.Style);
        else if (depth == 0)
        {
          if (e.Kind == BufferedRenderOutput.Kind.PopStyle) layers.RemoveAt(layers.Count - 1);
        }
        else if (e.Kind == BufferedRenderOutput.Kind.BeginLink || e.Kind == BufferedRenderOutput.Kind.BeginInteractive) depth++;
        else if ((e.Kind == BufferedRenderOutput.Kind.EndLink || e.Kind == BufferedRenderOutput.Kind.EndInteractive) && --depth == 0) return layers;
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
      if (s.Alignment != null || s.AlignBlock != null)
      {
        string align = "align " + (s.Alignment?.ToString().ToLowerInvariant() ?? "unset");
        if (s.AlignBlock != null) align += " " + Number(s.AlignBlock.MarginLeftPercent) + "+" + Number(s.AlignBlock.WidthPercent);
        else if (!shaped && s.Button == null) align += " 0+100";
        parts.Add(align);
      }
      if (s.Bold) parts.Add("bold");
      if (s.Italic) parts.Add("italic");
      if (s.Underline) parts.Add("underline");
      if (s.Strikethrough) parts.Add("strike");
      var effects = new List<TextEffect>(s.Effects);
      effects.Sort();
      foreach (var effect in effects)
        if (s.Rotations.Count == 0 || (effect != TextEffect.Mirror && effect != TextEffect.UpsideDown)) parts.Add(effect == TextEffect.UpsideDown ? "upside-down" : effect == TextEffect.FadeInOut ? "fade-in-out" : effect.ToString().ToLowerInvariant());
      if (s.Rotations.Count > 0) parts.Add("turned " + Matrix(s));
      if (s.Color != null) parts.Add("colour " + Css(s.Color));
      if (s.BackgroundColor != null) parts.Add("background " + Css(s.BackgroundColor));
      if (s.BackgroundImage != null) parts.Add("image " + s.BackgroundImage);
      if (s.BackgroundGradient != null)
      {
        var gradient = s.BackgroundGradient;
        var stops = new List<string>();
        foreach (var stop in gradient.Stops)
          stops.Add(Css(stop.Color) + " " + Number(gradient.InPixels ? stop.Position : stop.Position * 100) + (gradient.InPixels ? "px" : "%"));
        parts.Add("gradient " + (gradient.IsRepeating ? "repeating-" : "") + "linear-gradient(" + Number(gradient.Angle) + "deg, " + string.Join(", ", stops) + ")");
      }
      if (s.FontFamily != null) parts.Add("font " + s.FontFamily);
      bool shifted = effects.Contains(TextEffect.Superscript) || effects.Contains(TextEffect.Subscript);
      if (s.FontSize != null) size = double.Parse(s.FontSize.Replace("rem", ""), CultureInfo.InvariantCulture);
      else if (shifted) size *= 0.83;
      if (s.FontSize != null || shifted) parts.Add("size " + Number(size, 2));
      if (s.Opacity != null) parts.Add("opacity " + Number(s.Opacity.Value, 2));
      if (s.BorderLines != null) parts.Add("border " + Each(s.BorderLines, line => line.ToString().ToLowerInvariant()));
      if (s.BorderWidths != null) parts.Add("border-size " + Each(s.BorderWidths, width => Number(width, 6)));
      else if (s.BorderLines != null) parts.Add("border-size 2/2/2/2");
      if (s.BorderColors != null) parts.Add("border-colour " + Each(s.BorderColors, Css));
      if (s.CornerRadius != null)
        parts.Add("corners " + Number(s.CornerRadius.TopLeft, 6) + "/" + Number(s.CornerRadius.TopRight, 6) + "/" + Number(s.CornerRadius.BottomRight, 6) + "/" + Number(s.CornerRadius.BottomLeft, 6));
      if (s.Padding != null) parts.Add("padding " + Each(s.Padding, space => Number(space, 6)));
      if (s.TextIndent != null) parts.Add("indent " + Number(s.TextIndent.Value, 6));
      if (s.Transition != null) parts.Add("transition " + s.Transition + " " + Number(s.TransitionTime ?? 800, 0));
      // A link's passage transition is link-t8n's to check. Nothing else has one.
      if (s.TransitionDepart != null && !s.PassageLink) parts.Add("depart " + s.TransitionDepart);
      if (s.TransitionArrive != null && !s.PassageLink) parts.Add("arrive " + s.TransitionArrive);
      return string.Join("; ", parts);
    }

    private static string Each<T>(Sides<T> sides, Func<T, string> show)
      => show(sides.Top) + "/" + show(sides.Right) + "/" + show(sides.Bottom) + "/" + show(sides.Left);

    /// <summary>The columns of the matrix a layer's rotations and flip come to, seen from a distance of 1.</summary>
    private static string Matrix(StyleSpec s)
    {
      var total = Identity();
      if (s.Effects.Contains(TextEffect.Mirror)) total[0, 0] = -1;
      if (s.Effects.Contains(TextEffect.UpsideDown)) total[1, 1] = -1;
      foreach (var rotation in s.Rotations)
      {
        double angle = rotation.Degrees * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
        // The two directions the turn moves, one towards the other.
        int from = rotation.Axis == RotationAxis.X ? 1 : rotation.Axis == RotationAxis.Y ? 2 : 0;
        int to = rotation.Axis == RotationAxis.X ? 2 : rotation.Axis == RotationAxis.Y ? 0 : 1;
        var turn = Identity();
        turn[from, from] = turn[to, to] = cos;
        turn[to, from] = sin;
        turn[from, to] = -sin;
        if (rotation.Axis != RotationAxis.Z)
        {
          var perspective = Identity();
          perspective[3, 2] = -1;
          total = Times(total, perspective);
        }
        total = Times(total, turn);
      }
      var columns = new List<string>();
      for (int column = 0; column < 4; column++)
        for (int row = 0; row < 4; row++) columns.Add(Number(total[row, column], 2) is var n && n == "-0" ? "0" : n);
      return string.Join(" ", columns);
    }

    private static double[,] Identity() => new double[,] { { 1, 0, 0, 0 }, { 0, 1, 0, 0 }, { 0, 0, 1, 0 }, { 0, 0, 0, 1 } };

    private static double[,] Times(double[,] a, double[,] b)
    {
      var product = new double[4, 4];
      for (int row = 0; row < 4; row++)
        for (int column = 0; column < 4; column++)
          for (int i = 0; i < 4; i++) product[row, column] += a[row, i] * b[i, column];
      return product;
    }

    internal static string Number(double value, int places = 1) => Math.Round(value, places).ToString(CultureInfo.InvariantCulture);

    /// <summary>A colour as a browser prints it, <c>rgb(…)</c> when it's opaque.</summary>
    private static string Css(string colour) => Regex.Replace(colour, @"^rgba\((.*), 1\)$", "rgb($1)");
  }
}
