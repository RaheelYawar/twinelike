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
  ///
  /// <para>
  /// A startup passage is part of the passage's piece, inside an element of
  /// its own: see <see cref="BeginInclude"/>.
  /// </para>
  /// </summary>
  internal sealed class HtmlPieces
  {
    private sealed class Piece
    {
      // The open elements' names, outermost first, and their opening tags as written.
      public readonly List<string> Open = new List<string>();
      public readonly List<string> Tags = new List<string>();

      // Set while the innermost open element is script, style or textarea.
      public bool InRawText;

      // A startup passage's element, which ends as BeginInclude says.
      public bool IsInclude;

      // A p opened and not closed since, which only an include's end looks at.
      public bool OpenP;

      // What LaterChanges.Before was when this piece began.
      public int ChangesBefore;

      // An include that ended inside a script, style or textarea, whose
      // elements are the last of this piece's: the next include carries on in it.
      public Piece Unended;
    }

    private readonly List<Piece> _pieces = new List<Piece>();

    /// <summary>Starts a piece inside the current one, which the <c>(change:)</c>s run so far don't reach.</summary>
    public void Begin(MacroContext context)
    {
      var changes = context.LaterChanges;
      _pieces.Add(new Piece { ChangesBefore = changes?.Before ?? 0 });
      if (changes != null) changes.Before = changes.Count;
    }

    /// <summary>
    /// Starts a startup passage inside the current piece. Reference renders
    /// each in a <c>&lt;tw-include&gt;</c> element in the passage's piece, and
    /// a browser handles that element's end tag by the HTML Standard's "any
    /// other end tag" steps: walking in from the innermost open element, it
    /// ignores the end tag if a special element such as <c>div</c> or
    /// <c>p</c> is open inside the include, and otherwise closes everything
    /// the include left open. The formatting elements among them, such as
    /// <c>b</c> and <c>font</c>, then reopen for what follows, as the
    /// browser reconstructs them. So in 3.3.9 a startup passage's
    /// <c>&lt;span style="color:red"&gt;&lt;b&gt;s</c> leaves the passage's
    /// text bold but not red, and its <c>&lt;div style="color:red"&gt;s</c>
    /// leaves it red (recorded).
    ///
    /// <para>
    /// Inside a script, style or textarea an include left open, the next
    /// include's start tag is text too, so that include carries on: in 3.3.9,
    /// with one startup passage's <c>&lt;style&gt;</c> open, the next one's
    /// <c>&lt;b&gt;x&lt;/style&gt;y</c> leaves <c>y</c> and the passage
    /// plain (recorded).
    /// </para>
    /// </summary>
    public void BeginInclude()
    {
      var parent = _pieces.Count > 0 ? _pieces[_pieces.Count - 1] : null;
      if (parent == null || parent.Unended == null || !parent.InRawText)
      {
        _pieces.Add(new Piece { IsInclude = true });
        return;
      }
      var include = parent.Unended;
      int from = parent.Open.Count - include.Open.Count;
      parent.Open.RemoveRange(from, include.Open.Count);
      parent.Tags.RemoveRange(from, include.Tags.Count);
      parent.InRawText = false;
      parent.Unended = null;
      _pieces.Add(include);
    }

    /// <summary>Ends the current piece, writing end tags to <paramref name="output"/> for what it left open, innermost first.</summary>
    public void End(IRenderOutput output, MacroContext context)
    {
      if (_pieces.Count == 0) return;
      var piece = _pieces[_pieces.Count - 1];
      _pieces.RemoveAt(_pieces.Count - 1);
      if (piece.IsInclude && _pieces.Count > 0)
      {
        EndInclude(piece, _pieces[_pieces.Count - 1], output);
        return;
      }
      if (context.LaterChanges != null) context.LaterChanges.Before = piece.ChangesBefore;
      for (int i = piece.Open.Count - 1; i >= 0; i--) output.Html("</" + piece.Open[i] + ">");
    }

    private static void EndInclude(Piece include, Piece parent, IRenderOutput output)
    {
      // Inside a script, style or textarea, the end tag is text.
      bool ignored = include.InRawText || include.OpenP;
      for (int i = 0; i < include.Open.Count && !ignored; i++) ignored = IsSpecial(include.Open[i]);
      if (ignored)
      {
        parent.Open.AddRange(include.Open);
        parent.Tags.AddRange(include.Tags);
        if (include.InRawText)
        {
          parent.InRawText = true;
          parent.Unended = include;
        }
        return;
      }
      for (int i = include.Open.Count - 1; i >= 0; i--) output.Html("</" + include.Open[i] + ">");
      for (int i = 0; i < include.Open.Count; i++)
      {
        if (!IsFormatting(include.Open[i])) continue;
        output.Html(include.Tags[i]);
        parent.Open.Add(include.Open[i]);
        parent.Tags.Add(include.Tags[i]);
      }
    }

    /// <summary>True inside an open <c>script</c>, <c>style</c> or <c>textarea</c>, where tags are text.</summary>
    public bool InRawText => _pieces.Count > 0 && _pieces[_pieces.Count - 1].InRawText;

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
          piece.Tags.RemoveAt(piece.Tags.Count - 1);
          piece.InRawText = false;
          piece.Unended = null;
        }
        return;
      }

      if (html.Length > 1 && html[1] == '/')
      {
        string closing = TagName(html, 2);
        if (closing == "p") piece.OpenP = false;
        if (closing.Length == 0 || closing == "p") return;
        for (int i = open.Count - 1; i >= 0; i--)
        {
          if (open[i] != closing) continue;
          open.RemoveRange(i, open.Count - i);
          piece.Tags.RemoveRange(i, piece.Tags.Count - i);
          return;
        }
        return;
      }

      string name = TagName(html, 1);
      if (name.Length == 0 || IsVoid(name)) return;
      if (html.EndsWith("/>", System.StringComparison.Ordinal)) return;
      if (name == "p")
      {
        piece.OpenP = true;
        return;
      }
      if (HarloweTokenizer.WholeElementLength(html, 0) == html.Length) return;
      open.Add(name);
      piece.Tags.Add(html);
      piece.InRawText = name == "script" || name == "style" || name == "textarea";
    }

    /// <summary>
    /// The name of the element a tag opens, or ends when <paramref name="closes"/>
    /// is true. Null for one with no end tag, such as <c>&lt;hr&gt;</c>, and for
    /// a whole element in one piece.
    /// </summary>
    internal static string OpenedBy(string html, out bool closes)
    {
      closes = html != null && html.Length > 1 && html[1] == '/';
      if (string.IsNullOrEmpty(html) || html[0] != '<') return null;
      string name = TagName(html, closes ? 2 : 1);
      if (name.Length == 0 || IsVoid(name)) return null;
      if (!closes && (html.EndsWith("/>", System.StringComparison.Ordinal) || HarloweTokenizer.WholeElementLength(html, 0) == html.Length)) return null;
      return name;
    }

    /// <summary>
    /// A <c>&lt;br&gt;</c> by tag name, whatever attributes it carries. The name
    /// ends only at whitespace, <c>/</c> or <c>&gt;</c>. A browser parses
    /// <c>&lt;/br&gt;</c> as a line break too, so reference's DOM holds one.
    /// </summary>
    internal static bool IsLineBreakTag(string html)
    {
      if (html == null) return false;
      int name = html.StartsWith("</", System.StringComparison.Ordinal) ? 2 : 1;
      if (html.Length <= name + 2
          || string.Compare(html, name, "br", 0, 2, System.StringComparison.OrdinalIgnoreCase) != 0)
        return false;
      char next = html[name + 2];
      return next == '>' || next == '/' || char.IsWhiteSpace(next);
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

    /// <summary>The HTML Standard's special elements, which an ordinary end tag can't close past.</summary>
    private static bool IsSpecial(string name)
    {
      switch (name)
      {
        case "address": case "applet": case "area": case "article": case "aside": case "base": case "basefont":
        case "bgsound": case "blockquote": case "body": case "br": case "button": case "caption": case "center":
        case "col": case "colgroup": case "dd": case "details": case "dir": case "div": case "dl": case "dt":
        case "embed": case "fieldset": case "figcaption": case "figure": case "footer": case "form": case "frame":
        case "frameset": case "h1": case "h2": case "h3": case "h4": case "h5": case "h6": case "head":
        case "header": case "hgroup": case "hr": case "html": case "iframe": case "img": case "input": case "keygen":
        case "li": case "link": case "listing": case "main": case "marquee": case "menu": case "meta": case "nav":
        case "noembed": case "noframes": case "noscript": case "object": case "ol": case "p": case "param":
        case "plaintext": case "pre": case "script": case "search": case "section": case "select": case "source":
        case "style": case "summary": case "table": case "tbody": case "td": case "template": case "textarea":
        case "tfoot": case "th": case "thead": case "title": case "tr": case "track": case "ul": case "wbr": case "xmp":
          return true;
        default:
          return false;
      }
    }

    /// <summary>The HTML Standard's formatting elements, which a browser reopens after an end tag closes them early.</summary>
    private static bool IsFormatting(string name)
    {
      switch (name)
      {
        case "a": case "b": case "big": case "code": case "em": case "font": case "i": case "nobr":
        case "s": case "small": case "strike": case "strong": case "tt": case "u":
          return true;
        default:
          return false;
      }
    }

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
