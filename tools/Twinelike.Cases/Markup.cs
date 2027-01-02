using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Harlowe;
using Harlowe.Runtime;

namespace Twinelike.Cases
{
  /// <summary>
  /// Renders each snippet as passage <c>test</c>, beside a passage <c>b</c>, and
  /// writes the normalised text the recorder reads off real Harlowe's page, in
  /// the style of the recorder kind it's compared with:
  /// <list type="bullet">
  /// <item><c>markup</c>: formatting as <c>⟦b:…⟧</c>-style brackets, links as
  /// <c>⟦link:…⟧</c>, errors as <c>⟦error⟧</c>, a list as <c>⟦list:…⟧</c>.</item>
  /// <item><c>lists</c>: the same, with list structure as <c>⟦ul:⟦li:…⟧⟧</c>.</item>
  /// <item><c>blocks</c>: as <c>markup</c>, with headings, alignment and columns as
  /// <c>⟦h1:…⟧</c>, <c>⟦align right:…⟧</c> and <c>⟦columns:⟦column …⟧⟧</c>.</item>
  /// <item><c>plain</c>, for <c>record errors</c>: text and link labels only,
  /// errors as <c>⟦error⟧</c>. The recorder keeps each error's message, which
  /// the comparison drops.</item>
  /// </list>
  /// HTML reads as a browser reads it, which the recorder sees: a script or
  /// style hides what's in it, a textarea shows its text, and a self-closing
  /// tag opens nothing, as Harlowe's jQuery expands it.
  /// </summary>
  internal static class Markup
  {
    public static List<string> Play(Json cases, string style)
    {
      var output = new List<string>(cases.Items.Count);
      foreach (var c in cases.Items)
      {
        string source = c.Text;
        try
        {
          var story = new HarloweStory { FormatVersion = "3.3.9" };
          story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
          story.AddPassage(new HarlowePassage { Name = "test", RawBody = source });
          story.StartNode = story.GetPassage("test").Pid;
          var session = new StorySession(story, 42) { OutputFeatures = OutputFeatures.LinkLabels };
          // As the recorder's browser is.
          session.SetFullscreen(FullscreenState.Windowed);
          output.Add(Normalise(session.Render(), style));
        }
        catch (Exception e)
        {
          output.Add("⟦threw:" + e.GetType().Name + "⟧");
        }
      }
      return output;
    }

    internal static string Normalise(RenderResult result, string style)
    {
      bool plain = style == "plain";
      var sb = new StringBuilder();
      var closers = new Stack<int>();
      // A script or style an opening tag left open hides what follows until
      // its end tag; a textarea shows it as text.
      string raw = null;
      foreach (var e in result.Entries)
      {
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Text:
            if (raw == null || raw == "textarea") sb.Append(e.Content);
            break;
          case BufferedRenderOutput.Kind.Link:
            if (raw != null) break;
            if (plain) sb.Append(e.Content);
            else sb.Append("⟦link:").Append(e.Content).Append('⟧');
            break;
          case BufferedRenderOutput.Kind.BeginLink:
            if (raw == null && !plain) sb.Append("⟦link:");
            break;
          case BufferedRenderOutput.Kind.EndLink:
            if (raw == null && !plain) sb.Append('⟧');
            break;
          case BufferedRenderOutput.Kind.Error:
            if (raw != null) break;
            sb.Append("⟦error⟧");
            break;
          case BufferedRenderOutput.Kind.PushStyle:
            int n = 0;
            if (!plain && raw == null)
            {
              if (e.Style.Bold) { sb.Append("⟦b:"); n++; }
              if (e.Style.Italic) { sb.Append("⟦i:"); n++; }
              if (e.Style.Strikethrough) { sb.Append("⟦s:"); n++; }
              if (e.Style.Superscript) { sb.Append("⟦sup:"); n++; }
              if (style == "blocks" && Block(e.Style) is string block) { sb.Append('⟦').Append(block).Append(':'); n++; }
            }
            closers.Push(n);
            break;
          case BufferedRenderOutput.Kind.PopStyle:
            sb.Append('⟧', closers.Count > 0 ? closers.Pop() : 0);
            break;
          case BufferedRenderOutput.Kind.Html:
            string html = e.Content ?? "";
            if (raw != null)
            {
              if (EndsRawText(html, 0, raw) >= 0) raw = null;
              else if (raw == "textarea") sb.Append(CharacterReferences.Decode(html));
              break;
            }
            raw = AppendHtml(sb, html, style);
            break;
        }
      }
      return sb.ToString();
    }

    private static string Block(StyleSpec s)
    {
      string Number(double n, string format = "0.###") => n.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
      if (s.ColumnCount > 0) return "columns";
      if (s.Column != null) return "column " + Number(s.Column.WidthPercent, "0.0") + "% " + Number(s.Column.MarginLeft) + "em " + Number(s.Column.MarginRight) + "em";
      if (s.Alignment == null) return null;
      string align = "align " + s.Alignment.ToString().ToLowerInvariant();
      if (s.AlignBlock == null) return align;
      return align + " " + (s.AlignBlock.MarginLeftPercent == 25 ? "auto" : Number(s.AlignBlock.MarginLeftPercent) + "%") + "+" + Number(s.AlignBlock.WidthPercent) + "%";
    }

    /// <summary>
    /// The tags the recorder marks, as it marks them; any other tag shows
    /// nothing. Returns the name of a script, style or textarea the tag opens
    /// without its end, or null.
    /// </summary>
    private static string AppendHtml(StringBuilder sb, string html, string style)
    {
      var m = Regex.Match(html, @"^<\s*(/?)\s*([a-zA-Z0-9-]+)");
      if (!m.Success) return null;
      bool closing = m.Groups[1].Value == "/";
      string tag = m.Groups[2].Value.ToLowerInvariant();
      if (!closing && IsWholeElement(html))
      {
        AppendWholeElement(sb, html, tag);
        return null;
      }
      bool selfClosing = html.EndsWith("/>", StringComparison.Ordinal);
      if (!closing && !selfClosing && (tag == "script" || tag == "style" || tag == "textarea")) return tag;
      if (style == "plain")
      {
        if (tag == "br" && !closing) sb.Append('\n');
        return null;
      }
      bool lists = style == "lists";
      string open = null;
      switch (tag)
      {
        case "hr": if (!closing) sb.Append("⟦hr⟧"); break;
        case "br": if (!closing) sb.Append('\n'); break;
        case "b": case "strong": open = "⟦b:"; break;
        case "i": case "em": open = "⟦i:"; break;
        case "s": open = "⟦s:"; break;
        case "sup": open = "⟦sup:"; break;
        case "ul": case "ol": open = lists ? "⟦" + tag + ":" : "⟦list:"; break;
        case "li": if (lists) open = "⟦li:"; break;
        case "h1": case "h2": case "h3": case "h4": case "h5": case "h6": if (style == "blocks") open = "⟦" + tag + ":"; break;
      }
      if (open != null) sb.Append(closing ? "⟧" : selfClosing ? open + "⟧" : open);
      return null;
    }

    /// <summary>A whole script, style or textarea element, which Twinelike sends as one event, as Harlowe's lexer takes it: from its opening tag to the first exact end tag of its name.</summary>
    private static bool IsWholeElement(string html)
    {
      foreach (var name in new[] { "script", "style", "textarea" })
        if (html.StartsWith("<" + name, StringComparison.OrdinalIgnoreCase) && html.EndsWith("</" + name + ">", StringComparison.OrdinalIgnoreCase)
            && html.Length > name.Length * 2 + 4)
          return true;
      return false;
    }

    /// <summary>
    /// A whole element as a browser shows it: a script or style hides what's
    /// in it up to the first end tag a browser accepts, such as
    /// <c>&lt;/style &gt;</c>, and shows the rest as text, its tags dropped; a
    /// textarea shows the text up to there; and any other name, which the
    /// lexer's pattern lets through as in <c>&lt;scripted&gt;</c>, its text.
    /// </summary>
    private static void AppendWholeElement(StringBuilder sb, string html, string tag)
    {
      int opener = OpeningTagEnd(html);
      if (tag != "script" && tag != "style" && tag != "textarea")
      {
        sb.Append(TextOf(html));
        return;
      }
      int end = -1, after = html.Length;
      for (int i = opener; i < html.Length && end < 0; i++)
      {
        int close = EndsRawText(html, i, tag);
        if (close >= 0) { end = i; after = close; }
      }
      if (end < 0) end = html.Length;
      if (tag == "textarea") sb.Append(CharacterReferences.Decode(html.Substring(opener, end - opener)));
      sb.Append(TextOf(html.Substring(after)));
    }

    /// <summary>Where the opening tag at the start of <paramref name="html"/> ends, a quoted value whole.</summary>
    private static int OpeningTagEnd(string html)
    {
      int i = 1;
      while (i < html.Length && html[i] != '>')
      {
        if (html[i] == '"' || html[i] == '\'')
        {
          int close = html.IndexOf(html[i], i + 1);
          if (close < 0) return html.Length;
          i = close;
        }
        i++;
      }
      return Math.Min(i + 1, html.Length);
    }

    /// <summary>The end of the end tag of <paramref name="name"/> a browser accepts at <paramref name="at"/>, past its <c>&gt;</c>, or -1.</summary>
    private static int EndsRawText(string html, int at, string name)
    {
      if (string.Compare(html, at, "</" + name, 0, name.Length + 2, StringComparison.OrdinalIgnoreCase) != 0) return -1;
      int i = at + name.Length + 2;
      if (i < html.Length && html[i] != '>' && html[i] != '/' && !char.IsWhiteSpace(html[i])) return -1;
      int close = html.IndexOf('>', i);
      return close < 0 ? html.Length : close + 1;
    }

    /// <summary>Text with its tags dropped and its references decoded.</summary>
    private static string TextOf(string html) => CharacterReferences.Decode(Regex.Replace(html, "<[^>]*>", ""));
  }
}
