using System.Collections.Generic;
using Harlowe.Tokens;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The HTML elements each piece of a render leaves open, so they close where
  /// the piece ends, as a browser closes them. Harlowe renders the passage,
  /// each hook's contents and each printed string as separate pieces of HTML,
  /// so in 3.3.9 <c>[a &lt;b&gt;x] y</c> shows only <c>x</c> bold and
  /// <c>(print: "&lt;b&gt;p") q</c> only <c>p</c> (recorded). Only the tags an
  /// author wrote count: the ones markup makes are always balanced.
  ///
  /// <para>
  /// Void elements, self-closing tags and whole <c>&lt;script&gt;</c>,
  /// <c>&lt;style&gt;</c> and <c>&lt;textarea&gt;</c> elements open nothing,
  /// as in 3.3.9, where <c>a&lt;b/&gt;x</c> leaves <c>x</c> plain. An end tag
  /// closes the nearest open element of its name and those opened after it,
  /// and <c>p</c> is left alone, since browsers close it on their own and a
  /// stray <c>&lt;/p&gt;</c> adds an empty paragraph. Inside an open
  /// <c>script</c>, <c>style</c> or <c>textarea</c>, other tags are text until
  /// its end tag, which may have spaces before its <c>&gt;</c>, as in a
  /// browser.
  /// </para>
  /// </summary>
  internal sealed class HtmlPieces
  {
    private sealed class Piece
    {
      public readonly List<string> Open = new List<string>();

      // Set while the innermost open element is script, style or textarea.
      public bool InRawText;
    }

    private readonly List<Piece> _pieces = new List<Piece>();

    /// <summary>Starts a piece inside the current one.</summary>
    public void Begin() => _pieces.Add(new Piece());

    /// <summary>Ends the current piece, writing end tags to <paramref name="output"/> for what it left open, innermost first.</summary>
    public void End(IRenderOutput output)
    {
      if (_pieces.Count == 0) return;
      var piece = _pieces[_pieces.Count - 1];
      _pieces.RemoveAt(_pieces.Count - 1);
      for (int i = piece.Open.Count - 1; i >= 0; i--) output.Html("</" + piece.Open[i] + ">");
    }

    /// <summary>Notes what <paramref name="html"/>, one tag or a whole element as the tokenizer took it, opens or closes in the current piece.</summary>
    public void Track(string html)
    {
      if (_pieces.Count == 0 || string.IsNullOrEmpty(html) || html[0] != '<') return;
      var piece = _pieces[_pieces.Count - 1];
      var open = piece.Open;

      if (piece.InRawText)
      {
        if (IsEndTagOf(html, open[open.Count - 1]))
        {
          open.RemoveAt(open.Count - 1);
          piece.InRawText = false;
        }
        return;
      }

      if (html.Length > 1 && html[1] == '/')
      {
        string closing = TagName(html, 2);
        if (closing.Length == 0 || closing == "p") return;
        for (int i = open.Count - 1; i >= 0; i--)
        {
          if (open[i] != closing) continue;
          open.RemoveRange(i, open.Count - i);
          return;
        }
        return;
      }

      string name = TagName(html, 1);
      if (name.Length == 0 || name == "p" || IsVoid(name)) return;
      if (html.EndsWith("/>", System.StringComparison.Ordinal)) return;
      if (HarloweTokenizer.WholeElementLength(html, 0) == html.Length) return;
      open.Add(name);
      piece.InRawText = name == "script" || name == "style" || name == "textarea";
    }

    /// <summary>A tag's name in lower case, read from <paramref name="start"/> up to a space, a slash or the end of the tag.</summary>
    private static string TagName(string html, int start)
    {
      int end = start;
      while (end < html.Length && !IsNameEnd(html[end])) end++;
      return html.Substring(start, end - start).ToLowerInvariant();
    }

    private static bool IsNameEnd(char ch)
      => ch == '>' || ch == '/' || ch == ' ' || ch == '\t' || ch == '\n' || ch == '\r' || ch == '\f';

    /// <summary>True for <c>&lt;/name&gt;</c> with any case, and anything before its <c>&gt;</c> after a space or a slash, as a browser ends a script, style or textarea.</summary>
    private static bool IsEndTagOf(string html, string name)
      => html.Length > name.Length + 2 && html[1] == '/'
         && HarloweTokenizer.MatchesIgnoringCase(html, 2, name) && IsNameEnd(html[name.Length + 2]);

    /// <summary>The elements HTML never opens: they have no contents and no end tag.</summary>
    private static bool IsVoid(string name)
    {
      switch (name)
      {
        case "area": case "base": case "br": case "col": case "embed": case "hr": case "img": case "input":
        case "keygen": case "link": case "meta": case "param": case "source": case "track": case "wbr":
          return true;
        default:
          return false;
      }
    }
  }
}
