using System.Collections.Generic;
using System.Text;

namespace Harlowe.Tokens
{
  /// <summary>
  /// Default <see cref="ITokenizer"/> implementation for Harlowe passage bodies.
  /// Operates as a mode stack: the outer mode is <see cref="TokenizerMode.Body"/>
  /// (prose-and-markup), and encountering <c>(name:</c> pushes
  /// <see cref="TokenizerMode.Expression"/> until the matching <c>)</c>. Macros
  /// can nest inside macro arguments, so the stack — not a single flag —
  /// tracks the current context.
  /// </summary>
  public class HarloweTokenizer : ITokenizer
  {
    private string _src;
    private int _pos;
    private int _line;
    private int _col;
    private List<Token> _tokens;

    private Stack<Frame> _modes;
    private bool _inLink;
    // Inside a link whose content holds a lone `]`, where no separator counts.
    private bool _linkIsWhole;
    // True when the source follows something else on its line, as a link's label
    // follows the link element's tag, so no list or rule starts at its start.
    private bool _startsMidLine;
    private MarkupFronts _fronts;

    private bool _hasVerbatim;

    // The last run of `is` and `is not` that ended in no inequality sign, from
    // just past its first `is` to where it stopped. See TryFusePrefixedInequality.
    private int _unfusedFrom;
    private int _unfusedTo;

    // Where the macros that turned out to have no `)` start, and how many more
    // characters may be read again because of them.
    private HashSet<int> _unclosed;
    private long _rescans;

    private readonly HarloweProfile _profile;

    /// <summary>
    /// Lexes under <see cref="HarloweProfile.Latest"/> — the newest semantics
    /// the library knows. Callers that must honour a story's declared major
    /// (the HTML and Twee loaders) use the profile-taking overload instead.
    /// </summary>
    public HarloweTokenizer() : this(null) { }

    /// <summary>
    /// Lexes under an explicit compatibility profile. Null selects
    /// <see cref="HarloweProfile.Latest"/>, so this is safe to call with a
    /// story's unset profile field.
    /// </summary>
    public HarloweTokenizer(HarloweProfile profile)
    {
      _profile = profile ?? HarloweProfile.Latest;
    }

    private static readonly HashSet<string> WordOperators = new HashSet<string>
    {
      "is", "to", "into", "and", "or", "not", "contains", "of",
      "in", "a", "matches", "where", "when", "via", "making", "each",
      "its", "bind"
    };

    /// <summary>The bare words that are values: reference's <c>identifier</c> pattern.</summary>
    private static readonly HashSet<string> KeywordIdentifiers = new HashSet<string>
    {
      "it", "time", "turn", "turns", "visit", "visits", "exit", "exits", "pos"
    };

    /// <summary>
    /// Common-mistake operator spellings that reference Harlowe catches at
    /// lex time and converts into a targeted authoring hint. See the
    /// <c>incorrectOperator</c> pattern in <c>ts/markup/patterns.ts</c>.
    /// Matched in <see cref="ScanIdentifierOrKeyword"/> after the multi-word
    /// fuser fails; emits a <see cref="TokenType.Error"/> carrying the
    /// corrective hint rather than throwing, so only the containing macro fails.
    /// </summary>
    private static readonly Dictionary<string, string> IncorrectIdentifiers = new Dictionary<string, string>
    {
      { "gt",    "use '>' instead of 'gt'" },
      { "gte",   "use '>=' instead of 'gte'" },
      { "lt",    "use '<' instead of 'lt'" },
      { "lte",   "use '<=' instead of 'lte'" },
      { "eq",    "use 'is' instead of 'eq'" },
      { "neq",   "use 'is not' instead of 'neq'" },
      { "isnot", "use 'is not' instead of 'isnot'" },
      { "isa",   "use 'is a' instead of 'isa'" },
      { "are",   "use 'is' instead of 'are'" },
      { "x",     "use '*' instead of 'x'" },
    };

    /// <summary>
    /// Lex <paramref name="passageBody"/> into a flat token stream terminated by
    /// <see cref="TokenType.EndOfFile"/>. Resets all internal state, so the same
    /// instance can be reused for multiple passages. A null input is treated as
    /// an empty string.
    /// </summary>
    public IReadOnlyList<Token> Tokenize(string passageBody) => Tokenize(passageBody, startsMidLine: false);

    /// <summary>As <see cref="Tokenize(string)"/>, for source that may follow something else on its line, where no list or rule can start.</summary>
    internal IReadOnlyList<Token> Tokenize(string passageBody, bool startsMidLine)
    {
      _startsMidLine = startsMidLine;
      _src = passageBody ?? string.Empty;
      _pos = 0;
      _line = 1;
      _col = 1;
      _tokens = new List<Token>();
      _modes = new Stack<Frame>();
      _modes.Push(new Frame { Mode = TokenizerMode.Body });
      _inLink = false;
      _linkIsWhole = false;
      _linkCloser = default;
      _linkBracket = default;
      _linkPipe = default;
      _fronts = new MarkupFronts();
      _hasVerbatim = false;
      _unfusedFrom = 0;
      _unfusedTo = 0;
      _wholeEnds = null;
      _unclosed = null;
      _rescans = 20000 + 16L * _src.Length;

      do
      {
        while (_pos < _src.Length)
        {
          if (_modes.Peek().Mode == TokenizerMode.Body)
            ScanBody();
          else
            ScanExpression();
        }
      }
      while (TryReadAsText(toEnd: true));

      Emit(TokenType.EndOfFile, string.Empty, _pos, _line, _col);
      if (_hasVerbatim) FillVerbatimValues();
      return _tokens;
    }

    /// <summary>
    /// Body-mode dispatch: emits exactly one body token (or one Text run) per
    /// call by inspecting the current character. Defers to <see cref="ScanLinkContent"/>
    /// while inside a <c>[[…]]</c> link, where prose-level markup is suppressed.
    /// Falls through to <see cref="ScanText"/> when no markup matches.
    /// </summary>
    private void ScanBody()
    {
      if (_inLink) { ScanLinkContent(); return; }

      int startPos = _pos, startLine = _line, startCol = _col;
      if (AtBlockStart && TryScanBlockMarkup(startPos, startLine, startCol)) return;
      char c = _src[_pos];

      switch (c)
      {
        case '\n':
          if (Peek(1) == '\\')
          {
            AdvanceN(2);
            Emit(TokenType.EscapedLine, "\n\\", startPos, startLine, startCol);
            return;
          }
          Advance();
          Emit(TokenType.Newline, "\n", startPos, startLine, startCol);
          return;
        case '\\':
          if (Peek(1) != '\n') break;
          string escaped = Peek(2) == '\\' ? "\\\n\\" : "\\\n";
          AdvanceN(escaped.Length);
          Emit(TokenType.EscapedLine, escaped, startPos, startLine, startCol);
          return;
        case '(':
          if (TryScanMacroOpen(startPos, startLine, startCol)) return;
          break;
        case '*':
          ScanStar(startPos, startLine, startCol);
          return;
        case '`':
          ScanGraves(startPos, startLine, startCol);
          return;
        case '[':
          // Reference's link opener is `\[\[(?!\[)`, so in `[[[a]]` the first
          // bracket is a hook opener and the link starts at the second. After
          // `|name>` the first bracket always belongs to that named hook,
          // because reference lexes `|name>[` as one token.
          bool named = _tokens.Count > 0 && _tokens[_tokens.Count - 1].Type == TokenType.HookNameRight;
          if (!named && Peek(1) == '[' && Peek(2) != '[' && IsLinkAhead(out _linkIsWhole))
          {
            AdvanceN(2);
            _inLink = true;
            Emit(TokenType.LinkOpen, "[[", startPos, startLine, startCol);
            return;
          }
          // A `[[` with no `]]` closer ahead is NOT a link (reference's
          // passageLink pattern requires the closer); fall back to a single
          // hook opener so the second `[` and the rest of the passage —
          // newlines, macros — still tokenize instead of being swallowed into
          // one phantom link.
          if (Peek(1) == '=')
          {
            // Reference's `unclosedHook` pattern, `\[=+`.
            int unclosedEnd = _pos + 1;
            while (unclosedEnd < _src.Length && _src[unclosedEnd] == '=') unclosedEnd++;
            string marker = _src.Substring(_pos, unclosedEnd - _pos);
            AdvanceN(marker.Length);
            Emit(TokenType.HookOpenUnclosed, marker, startPos, startLine, startCol);
            return;
          }
          Advance();
          Emit(TokenType.HookOpen, "[", startPos, startLine, startCol);
          _fronts.Push(named ? FrontKind.NamedHook : FrontKind.Hook, _tokens.Count - 1);
          return;
        case ']':
          if (TryCloseCodeHook(startPos, startLine, startCol)) return;
          int hookFront = _fronts.CloseHook(IsHookNameLeftAt(_pos + 1));
          Advance();
          EmitPaired(TokenType.HookClose, "]", hookFront, startPos, startLine, startCol);
          // `(name|` is a hook name only directly after the `]` it closes.
          // Anywhere else it's ordinary prose.
          if (hookFront >= 0 && Peek(0) == '(' && IsHookNameLeftAt(_pos))
            TryScanHookNameLeft(_pos, _line, _col);
          return;
        case '{':
          ScanCollapseOpener(startPos, startLine, startCol);
          return;
        case '}':
          int collapseFront = _fronts.Close(FrontKind.Collapse);
          Advance();
          EmitPaired(TokenType.CollapseClose, "}", collapseFront, startPos, startLine, startCol);
          return;
        case '<':
          if (TryScanHtmlComment(startPos, startLine, startCol)) return;
          if (TryScanHookNameLeft(startPos, startLine, startCol)) return;
          if (TryScanWholeElement(startPos, startLine, startCol)) return;
          if (TryScanHtmlTag(startPos, startLine, startCol)) return;
          break;
        case '-':
          // `--` is the comment marker (reference's `comment` pattern,
          // Harlowe 4.0); a single `-` stays prose via ScanText. Under
          // Harlowe 3 there is no comment markup and `--` is ordinary prose,
          // so the em-dash idiom ("it was -- and remains -- fine") survives.
          // COMMENT-MARKUP GUARD 1 of 3 — the other two are the
          // expression-mode dispatch arm and the ScanText prose-run break.
          // All three move together or comment semantics become
          // position-dependent.
          if (_profile.CommentMarkup && Peek(1) == '-')
          {
            AdvanceN(2);
            Emit(TokenType.Comment, "--", startPos, startLine, startCol);
            return;
          }
          break;
        case '|':
          if (TryScanHookNameRight(startPos, startLine, startCol)) return;
          break;
        case '$':
          if (TryScanVariable(startPos, startLine, startCol)) return;
          break;
        case '_':
          if (TryScanTempVariable(startPos, startLine, startCol)) return;
          break;
        case '\'':
        case '/':
        case '~':
        case '^':
          if (TryScanFormatDelimiter(startPos, startLine, startCol)) return;
          break;
      }

      // A scheme://… URL starting here is consumed whole as one Text token so
      // its slashes never become italic markup (reference's higher-priority
      // `url` token). Tried before the prose run since URL schemes are letters
      // that would otherwise fall straight into ScanText.
      if (TryScanUrl(startPos, startLine, startCol)) return;

      ScanText(startPos, startLine, startCol);
    }

    /// <summary>
    /// Consumes <c>{</c> as a <see cref="TokenType.CollapseOpen"/>, or <c>{=</c>
    /// with any run of <c>=</c> as a <see cref="TokenType.CollapseUnclosed"/>
    /// (reference's <c>unclosedCollapsed</c> pattern, <c>\{=+</c>).
    /// </summary>
    private void ScanCollapseOpener(int startPos, int startLine, int startCol)
    {
      int look = _pos + 1;
      while (look < _src.Length && _src[look] == '=') look++;
      int length = look - _pos;
      string lexeme = _src.Substring(_pos, length);
      AdvanceN(length);
      Emit(length > 1 ? TokenType.CollapseUnclosed : TokenType.CollapseOpen, lexeme, startPos, startLine, startCol);
      if (length == 1) _fronts.Push(FrontKind.Collapse, _tokens.Count - 1);
    }

    /// <summary>
    /// True where a block rule may start: reference's
    /// <c>blockRuleConstraint</c> allows them at the start of the source or
    /// straight after a line break, an escaped one included, or other block markup.
    /// </summary>
    private bool AtBlockStart
    {
      get
      {
        if (_tokens.Count == 0) return !_startsMidLine;
        switch (_tokens[_tokens.Count - 1].Type)
        {
          case TokenType.Newline:
          case TokenType.HorizontalRule:
          case TokenType.ListMarker:
          case TokenType.HeadingMarker:
          case TokenType.Aligner:
          case TokenType.ColumnMarker:
          case TokenType.EscapedLine:
            return true;
          default:
            return false;
        }
      }
    }

    /// <summary>
    /// At a block start, consumes a horizontal rule, or the marker of a list
    /// item, heading, alignment or column. The rule
    /// is reference's <c>hr</c> pattern, <c>{ws}-{3,}{ws}(\n|$)</c>, so it owns
    /// its line break. A marker is reference's <c>bulleted</c>,
    /// <c>{ws}(\*+){mws}</c>, or <c>numbered</c>, <c>{ws}((?:0\.)+){mws}</c>. A
    /// bullet outranks emphasis, so <c>* a *b*</c> is one item with <c>b</c>
    /// emphasised, and <c>**a**</c>, with no space after the stars, is bold.
    /// A heading needs no space, so <c>#1</c> is one: <c>{ws}(#{1,6}){ws}</c>. The
    /// other two own their line break, as a rule does.
    /// </summary>
    private bool TryScanBlockMarkup(int startPos, int startLine, int startCol)
    {
      int look = SkipMarkupSpace(_pos);
      if (look >= _src.Length) return false;

      if (_src[look] == '-')
      {
        int end = look;
        while (end < _src.Length && _src[end] == '-') end++;
        if (end - look < 3) return false;
        end = SkipMarkupSpace(end);
        if (end < _src.Length && _src[end] != '\n') return false;
        if (end < _src.Length) end++;
        string rule = _src.Substring(_pos, end - _pos);
        AdvanceN(rule.Length);
        Emit(TokenType.HorizontalRule, rule, startPos, startLine, startCol);
        return true;
      }

      if (_src[look] == '#')
      {
        int hashes = look;
        while (hashes < _src.Length && hashes - look < 6 && _src[hashes] == '#') hashes++;
        string heading = _src.Substring(_pos, SkipMarkupSpace(hashes) - _pos);
        AdvanceN(heading.Length);
        Emit(TokenType.HeadingMarker, heading, startPos, startLine, startCol);
        return true;
      }

      if (_src[look] == '=' || _src[look] == '<' || _src[look] == '|')
      {
        int end = look;
        while (end < _src.Length && (_src[end] == '=' || _src[end] == '<' || _src[end] == '>' || _src[end] == '|')) end++;
        int lineEnd = SkipMarkupSpace(end);
        if (lineEnd < _src.Length && _src[lineEnd] != '\n') return false;
        bool isAligner = IsAligner(look, end);
        if (!isAligner && !IsColumnMarker(look, end)) return false;
        if (lineEnd < _src.Length) lineEnd++;
        string arrow = _src.Substring(_pos, lineEnd - _pos);
        AdvanceN(arrow.Length);
        Emit(isAligner ? TokenType.Aligner : TokenType.ColumnMarker, arrow, startPos, startLine, startCol);
        return true;
      }

      int run = look;
      if (_src[look] == '*')
      {
        while (run < _src.Length && _src[run] == '*') run++;
      }
      else
      {
        while (run + 1 < _src.Length && _src[run] == '0' && _src[run + 1] == '.') run += 2;
      }
      if (run == look) return false;
      int after = SkipMarkupSpace(run);
      if (after == run) return false;
      string marker = _src.Substring(_pos, after - _pos);
      AdvanceN(marker.Length);
      Emit(TokenType.ListMarker, marker, startPos, startLine, startCol);
      return true;
    }

    /// <summary>True for reference's <c>align</c> arrows: <c>==+&gt;|&lt;=+|=+&gt;&lt;=+|&lt;==+&gt;</c>.</summary>
    private bool IsAligner(int from, int to)
    {
      bool fromLeft = _src[from] == '<';
      int start = fromLeft ? from + 1 : from;
      int at = SkipRun('=', start, to);
      int length = at - start;
      if (length == 0) return false;
      if (at == to) return fromLeft;
      if (_src[at++] != '>') return false;
      if (at == to) return length >= 2;
      if (fromLeft || _src[at++] != '<') return false;
      return at < to && SkipRun('=', at, to) == to;
    }

    /// <summary>True for reference's <c>column</c> markers: <c>=+\|+|\|+=+|=+\|+=+|\|=+\|</c>.</summary>
    private bool IsColumnMarker(int from, int to)
    {
      int bars = SkipRun('=', from, to);
      int right = SkipRun('|', bars, to);
      if (right == bars) return false;
      int at = SkipRun('=', right, to);
      if (at == to) return bars > from || at > right;
      return bars == from && right == from + 1 && at > right && _src[at] == '|' && at + 1 == to;
    }

    private int SkipRun(char c, int from, int to)
    {
      while (from < to && _src[from] == c) from++;
      return from;
    }

    /// <summary>
    /// Index of the first character at or after <paramref name="pos"/> outside
    /// reference's <c>ws</c> class, which excludes line breaks and U+1680.
    /// </summary>
    private int SkipMarkupSpace(int pos)
    {
      while (pos < _src.Length && IsMarkupSpace(_src[pos])) pos++;
      return pos;
    }

    private static bool IsMarkupSpace(char c)
    {
      int u = c;
      return u == 0x20 || u == 0x0c || u == 0x09 || u == 0x0b || u == 0xa0
        || (u >= 0x2000 && u <= 0x200a) || u == 0x2028 || u == 0x2029
        || u == 0x202f || u == 0x205f || u == 0x3000;
    }

    /// <summary>
    /// Consumes one emphasis delimiter from a run of asterisks, in reference's
    /// rule order (<c>emBack</c>, <c>strongBack</c>, <c>strongFront</c>,
    /// <c>emFront</c>) so <c>***a***</c> reads as strong around emphasis. The
    /// body dispatch comes back here for the rest of the run.
    /// </summary>
    private void ScanStar(int startPos, int startLine, int startCol)
    {
      bool doubled = Peek(1) == '*';
      if (_fronts.CanClose(FrontKind.Emphasis))
        CloseFormat("*", FrontKind.Emphasis, startPos, startLine, startCol);
      else if (doubled && _fronts.CanClose(FrontKind.Strong))
        CloseFormat("**", FrontKind.Strong, startPos, startLine, startCol);
      else
      {
        string delimiter = doubled ? "**" : "*";
        AdvanceN(delimiter.Length);
        Emit(TokenType.FormatDelimiter, delimiter, startPos, startLine, startCol);
        _fronts.Push(doubled ? FrontKind.Strong : FrontKind.Emphasis, _tokens.Count - 1);
      }
    }

    private void CloseFormat(string delimiter, FrontKind kind, int startPos, int startLine, int startCol)
    {
      int front = _fronts.Close(kind);
      AdvanceN(delimiter.Length);
      EmitPaired(TokenType.FormatDelimiter, delimiter, front, startPos, startLine, startCol);
    }

    /// <summary>
    /// Consumes a run of graves. A run the length of an open verbatim closes it,
    /// replacing everything since the opener with one
    /// <see cref="TokenType.Verbatim"/> token. Any other run opens a new span,
    /// and stays literal text if nothing closes it.
    /// </summary>
    private void ScanGraves(int startPos, int startLine, int startCol)
    {
      int end = _pos;
      while (end < _src.Length && _src[end] == '`') end++;
      int run = end - _pos;
      int front = _fronts.CloseVerbatim(run);
      AdvanceN(run);

      if (front < 0)
      {
        Emit(TokenType.Text, _src.Substring(startPos, run), startPos, startLine, startCol);
        _fronts.Push(FrontKind.Verbatim, _tokens.Count - 1, run);
        return;
      }

      // The value is filled in once scanning ends, since an outer span can
      // swallow this one and nested spans would otherwise copy the text repeatedly.
      var opener = _tokens[front];
      _tokens.RemoveRange(front, _tokens.Count - front);
      Emit(TokenType.Verbatim, null, opener.Position, opener.Line, opener.Column);
      _hasVerbatim = true;
    }

    /// <summary>Gives each surviving verbatim token its source. Body tokens are contiguous, so the next token marks where it ends.</summary>
    private void FillVerbatimValues()
    {
      for (int i = 0; i < _tokens.Count - 1; i++)
      {
        var token = _tokens[i];
        if (token.Type == TokenType.Verbatim)
          token.Value = _src.Substring(token.Position, _tokens[i + 1].Position - token.Position);
      }
    }

    /// <summary>Emits a closer and records its pairing with the token at <paramref name="front"/>, if any.</summary>
    private void EmitPaired(TokenType type, string value, int front, int pos, int line, int col)
    {
      Emit(type, value, pos, line, col);
      if (front < 0) return;
      _tokens[front].Partner = _tokens.Count - 1;
      _tokens[_tokens.Count - 1].Partner = front;
    }

    /// <summary>
    /// Tries to consume an inline text-formatting delimiter — <c>''</c> (bold),
    /// <c>//</c> (italic), <c>~~</c> (strike), or <c>^^</c> (superscript) — and
    /// emit a <see cref="TokenType.FormatDelimiter"/>. Only the doubled forms are
    /// markup; a single <c>'</c>/<c>/</c>/<c>~</c>/<c>^</c> falls through to
    /// <see cref="ScanText"/> as prose. URLs are protected separately —
    /// <see cref="TryScanUrl"/> consumes a whole <c>scheme://…</c> before this
    /// runs — so no special-casing is needed here.
    /// </summary>
    private bool TryScanFormatDelimiter(int startPos, int startLine, int startCol)
    {
      if (!IsFormatDelimiterStart(_pos)) return false;
      string delim = _src.Substring(_pos, 2);
      var kind = delim == "''" ? FrontKind.Bold : delim == "//" ? FrontKind.Italic : delim == "~~" ? FrontKind.Strike : FrontKind.Superscript;
      if (_fronts.CanClose(kind))
      {
        CloseFormat(delim, kind, startPos, startLine, startCol);
        return true;
      }
      AdvanceN(2);
      Emit(TokenType.FormatDelimiter, delim, startPos, startLine, startCol);
      _fronts.Push(kind, _tokens.Count - 1);
      return true;
    }

    /// <summary>
    /// True if a body-mode inline-format delimiter (<c>''</c>/<c>//</c>/<c>~~</c>/<c>^^</c>)
    /// begins at <paramref name="pos"/> — purely the doubled-character test.
    /// Used by both the body dispatcher and <see cref="ScanText"/> (to break a
    /// prose run at a delimiter). URL slashes are kept out of italics upstream by
    /// <see cref="TryScanUrl"/>/<see cref="MatchUrlLength"/>, not by a guard here.
    /// </summary>
    private bool IsFormatDelimiterStart(int pos)
    {
      if (pos + 1 >= _src.Length) return false;
      char c = _src[pos];
      return (c == '\'' && _src[pos + 1] == '\'')
          || (c == '/' && _src[pos + 1] == '/')
          || (c == '~' && _src[pos + 1] == '~')
          || (c == '^' && _src[pos + 1] == '^');
    }

    /// <summary>
    /// Reference Harlowe's recognised URL schemes — the alternation in the
    /// <c>url</c> pattern of <c>ts/markup/patterns.ts</c>
    /// (<c>https?|mailto|javascript|ftp|data</c>). Ordered so <c>https</c> is
    /// tested before its prefix <c>http</c>.
    /// </summary>
    private static readonly string[] UrlSchemes = { "https", "http", "mailto", "javascript", "ftp", "data" };

    /// <summary>
    /// Tries to consume a <c>scheme://…</c> URL beginning at the cursor and emit
    /// it as one <see cref="TokenType.Text"/> token, so its slashes are never
    /// seen as <c>//</c> italic markup. Mirrors reference Harlowe, where a
    /// higher-priority <c>url</c> token matches the whole URL before the
    /// <c>italicOpener</c> rule runs — which is why reference needs no
    /// special-case on the italic delimiter itself. Returns false when no URL
    /// starts here.
    /// </summary>
    private bool TryScanUrl(int startPos, int startLine, int startCol)
    {
      int len = MatchUrlLength(_pos);
      if (len == 0) return false;
      Emit(TokenType.Text, _src.Substring(_pos, len), startPos, startLine, startCol);
      AdvanceN(len);
      return true;
    }

    /// <summary>
    /// Returns the length of a <c>scheme://…</c> URL starting at
    /// <paramref name="pos"/>, or 0 if none. Matches reference's
    /// <c>(https?|mailto|javascript|ftp|data):\/\/[^\s&lt;]+[^&lt;.,:;"')\]\s]</c>:
    /// a known scheme, then <c>://</c>, then one or more non-whitespace,
    /// non-<c>&lt;</c> characters, with trailing sentence punctuation
    /// (<c>. , : ; " ' ) ]</c>) excluded so it stays prose. Pure — does not move
    /// the cursor.
    /// </summary>
    private int MatchUrlLength(int pos)
    {
      // Fast reject: every recognised scheme starts with one of these letters.
      char c0 = pos < _src.Length ? _src[pos] : '\0';
      if (c0 != 'h' && c0 != 'm' && c0 != 'j' && c0 != 'f' && c0 != 'd') return 0;

      int schemeLen = 0;
      for (int i = 0; i < UrlSchemes.Length; i++)
        if (MatchStringAt(pos, UrlSchemes[i])) { schemeLen = UrlSchemes[i].Length; break; }
      if (schemeLen == 0) return 0;

      int p = pos + schemeLen;
      if (p + 3 > _src.Length || _src[p] != ':' || _src[p + 1] != '/' || _src[p + 2] != '/') return 0;
      p += 3;

      int contentStart = p;
      while (p < _src.Length && !char.IsWhiteSpace(_src[p]) && _src[p] != '<') p++;
      if (p == contentStart) return 0; // nothing after :// — not a URL

      // Reference's final character class forbids trailing sentence punctuation,
      // so e.g. "see http://x." leaves the period as prose.
      while (p > contentStart && IsUrlTrailingPunct(_src[p - 1])) p--;
      if (p == contentStart) return 0; // everything after :// was punctuation

      return p - pos;
    }

    /// <summary>Trailing characters reference excludes from a URL's end (<c>[^&lt;.,:;"')\]\s]</c>).</summary>
    private static bool IsUrlTrailingPunct(char c)
    {
      switch (c)
      {
        case '.': case ',': case ':': case ';':
        case '"': case '\'': case ')': case ']':
          return true;
        default:
          return false;
      }
    }

    /// <summary>
    /// Whether the <c>[[</c> here opens a link, by reference's patterns in
    /// <c>ts/markup/patterns.ts</c>. The link ends at the first <c>]]</c>, and
    /// needs something before it. Without one the <c>[[</c> is two hook
    /// openers, so an unterminated link doesn't swallow the passage.
    ///
    /// <para><c>passageLink</c> takes no <c>]</c> in either half, so content
    /// with a lone one is only ever a <c>simpleLink</c>, which is
    /// <paramref name="whole"/>: its label and target are all of it, arrows
    /// included. Its <c>legacyText</c> has no <c>|</c>, so content with both
    /// isn't a link. 3.3.9 reads <c>[[Part [1] x]]</c> as a link to "Part [1]
    /// x", and <c>[[a]b|c]]</c> as hooks.</para>
    /// </summary>
    private bool IsLinkAhead(out bool whole)
    {
      whole = false;
      int start = _pos + 2;
      int closer = _linkCloser.Find(_src, "]]", start);
      if (closer <= start) return false;
      if (_linkBracket.Find(_src, "]", start) == closer) return true;
      int pipe = _linkPipe.Find(_src, "|", start);
      whole = pipe < 0 || pipe > closer;
      return whole;
    }

    // Where the next `]]`, `]` and `|` are, kept between lookaheads so that
    // many `[[` in a row don't each search the rest of the source.
    private NextIndex _linkCloser;
    private NextIndex _linkBracket;
    private NextIndex _linkPipe;

    /// <summary>The next place some text appears, remembered while the search moves forward through one source.</summary>
    private struct NextIndex
    {
      private int _from;
      private int _at;
      private bool _searched;

      public int Find(string source, string text, int from)
      {
        if (_searched && from >= _from && (_at < 0 || _at >= from)) return _at;
        _searched = true;
        _from = from;
        _at = from >= source.Length ? -1 : source.IndexOf(text, from, System.StringComparison.Ordinal);
        return _at;
      }
    }

    /// <summary>
    /// Scans inside a <c>[[…]]</c> link. The only meaningful tokens here are
    /// <see cref="TokenType.LinkClose"/>, <see cref="TokenType.LinkArrowRight"/>
    /// (<c>-&gt;</c> or <c>|</c> — reference's <c>rightSeparator</c> in
    /// <c>ts/markup/patterns.ts</c> is <c>either("\\-&gt;", "\\|")</c>, so the
    /// pipe form <c>[[Text|Passage]]</c> is a first-class link), and
    /// <see cref="TokenType.LinkArrowLeft"/>; everything else accumulates
    /// into a single <see cref="TokenType.Text"/> run. In a whole link (see
    /// <see cref="IsLinkAhead"/>) the separators are text too. Clears
    /// <c>_inLink</c> when the closing <c>]]</c> is consumed.
    /// </summary>
    private void ScanLinkContent()
    {
      int startPos = _pos, startLine = _line, startCol = _col;

      if (MatchString("]]"))
      {
        AdvanceN(2);
        _inLink = false;
        Emit(TokenType.LinkClose, "]]", startPos, startLine, startCol);
        return;
      }
      if (!_linkIsWhole && MatchString("->"))
      {
        AdvanceN(2);
        Emit(TokenType.LinkArrowRight, "->", startPos, startLine, startCol);
        return;
      }
      if (!_linkIsWhole && _src[_pos] == '|')
      {
        Advance();
        Emit(TokenType.LinkArrowRight, "|", startPos, startLine, startCol);
        return;
      }
      if (!_linkIsWhole && MatchString("<-"))
      {
        AdvanceN(2);
        Emit(TokenType.LinkArrowLeft, "<-", startPos, startLine, startCol);
        return;
      }

      var sb = new StringBuilder();
      while (_pos < _src.Length)
      {
        if (MatchString("]]")) break;
        if (!_linkIsWhole && (MatchString("->") || MatchString("<-") || _src[_pos] == '|')) break;
        sb.Append(_src[_pos]);
        Advance();
      }
      if (sb.Length > 0)
        Emit(TokenType.Text, sb.ToString(), startPos, startLine, startCol);
    }

    /// <summary>
    /// Expression-mode dispatch: emits exactly one expression token per call.
    /// Skips leading whitespace (including newlines), then routes by the leading
    /// character to literals, identifiers/keywords, operators, brackets, and the
    /// macro/grouping paren handling that uses the current frame's
    /// <c>ParenDepth</c> to disambiguate <c>)</c> as <see cref="TokenType.ParenClose"/>
    /// vs <see cref="TokenType.MacroClose"/>.
    /// </summary>
    private void ScanExpression()
    {
      if (_inLink) { ScanLinkContent(); return; }

      // Skip Unicode whitespace between tokens. char.IsWhiteSpace matches
      // NBSP / em-en / ideographic / line+paragraph separators — same set
      // as reference Harlowe's `ws` pattern in ts/markup/patterns.ts, which
      // is used universally in reference for syntactic whitespace.
      // Body-mode is intentionally narrower (only ASCII chars in
      // IsBodySpecial trigger token boundaries) — NBSP inside prose stays
      // as content in the surrounding Text token, matching reference's
      // `text` pattern in ts/markup/patterns.ts (defined as any-char-but-`]`).
      // Same code point plays two roles by context; this isn't an
      // inconsistency, it's the language's tokenizer model.
      while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) Advance();
      if (_pos >= _src.Length) return;

      int startPos = _pos, startLine = _line, startCol = _col;
      char c = _src[_pos];

      switch (c)
      {
        case '(':
          if (TryScanMacroOpen(startPos, startLine, startCol)) return;
          Advance();
          _modes.Peek().ParenDepth++;
          Emit(TokenType.ParenOpen, "(", startPos, startLine, startCol);
          return;
        case ')':
          Advance();
          var frame = _modes.Peek();
          if (frame.ParenDepth > 0)
          {
            frame.ParenDepth--;
            Emit(TokenType.ParenClose, ")", startPos, startLine, startCol);
          }
          else
          {
            _modes.Pop();
            Emit(TokenType.MacroClose, ")", startPos, startLine, startCol);
          }
          return;
        case '[':
          // `[[a->b]]` is a link here as it is in prose (reference's
          // passageLink rule runs in both modes). Any other `[` opens a code hook.
          if (Peek(1) == '[' && Peek(2) != '[' && IsLinkAhead(out _linkIsWhole))
          {
            AdvanceN(2);
            _inLink = true;
            Emit(TokenType.LinkOpen, "[[", startPos, startLine, startCol);
            return;
          }
          // Reference's unclosed-hook opener only exists in prose, so inside a
          // macro call it's bad syntax rather than a code hook.
          if (Peek(1) == '=')
          {
            int markerEnd = _pos + 1;
            while (markerEnd < _src.Length && _src[markerEnd] == '=') markerEnd++;
            string unclosedMarker = _src.Substring(_pos, markerEnd - _pos);
            AdvanceN(unclosedMarker.Length);
            Emit(TokenType.Error, $"\"{unclosedMarker}\" isn't valid Harlowe syntax for the inside of a macro call.", startPos, startLine, startCol);
            return;
          }
          OpenCodeHook(startPos, startLine, startCol);
          return;
        case ']':
          if (TryReadAsText(toEnd: false)) return;
          Advance();
          Emit(TokenType.BracketClose, "]", startPos, startLine, startCol);
          return;
        case ',':
          Advance();
          Emit(TokenType.Comma, ",", startPos, startLine, startCol);
          return;
        case '$':
          if (TryScanVariable(startPos, startLine, startCol)) return;
          break;
        case '_':
          if (TryScanTempVariable(startPos, startLine, startCol)) return;
          break;
        case '"':
          ScanStringLiteral(c, startPos, startLine, startCol);
          return;
        case '\'':
          if (TryScanPossessive(startPos, startLine, startCol)) return;
          ScanStringLiteral(c, startPos, startLine, startCol);
          return;
        case '?':
          if (TryScanHookRef(startPos, startLine, startCol)) return;
          break;
        case '#':
          ScanHexColour(startPos, startLine, startCol);
          return;
      }

      if (TryScanPropertyName(startPos, startLine, startCol)) return;
      if (IsAsciiDigit(c))
      {
        if (c == '2' && TryScanTwoBind(startPos, startLine, startCol)) return;
        if (TryScanOrdinal(startPos, startLine, startCol)) return;
        ScanNumberLiteral(startPos, startLine, startCol);
        return;
      }
      // A number can start at its decimal point, `.5`, as reference's number
      // and time rules allow. `...` is the spread operator, matched above.
      if (c == '.' && IsAsciiDigit(Peek(1)) && (_pos == 0 || !NameLetters.IsWord(_src[_pos - 1])))
      {
        ScanNumberLiteral(startPos, startLine, startCol);
        return;
      }

      if (c != '_' && IsIdContinue(c))
      {
        ScanIdentifierOrKeyword(startPos, startLine, startCol);
        return;
      }

      if (TryScanSymbolOperator(startPos, startLine, startCol)) return;
      ScanStrayText(startPos, startLine, startCol);
    }

    /// <summary>
    /// Consumes what none of reference's rules for the inside of a macro match,
    /// such as the <c>!</c> of <c>(print: 1!)</c>, as one error. A backslash
    /// takes the character after it along (the <c>escapedStringChar</c> rule,
    /// which isn't only for strings), so <c>\)</c> doesn't end the macro.
    /// </summary>
    private void ScanStrayText(int startPos, int startLine, int startCol)
    {
      if (_src[_pos] == '\\' && _pos + 1 < _src.Length && _src[_pos + 1] != '\n') AdvanceN(2);
      else
      {
        Advance();
        while (_pos < _src.Length && IsStray(_src[_pos]) && !(_src[_pos] == '!' && Peek(1) == '=')) Advance();
      }
      Emit(TokenType.Error, $"\"{_src.Substring(startPos, _pos - startPos)}\" isn't valid Harlowe syntax for the inside of a macro call.", startPos, startLine, startCol);
    }

    /// <summary>True for a character that starts nothing inside a macro. <c>!</c> does before a <c>=</c>.</summary>
    private static bool IsStray(char c)
      => !IsIdContinue(c) && !char.IsWhiteSpace(c) && "()[],$?#.\"'<>=+-*/%\\".IndexOf(c) < 0;

    /// <summary>
    /// Opens a code hook. Its contents lex as markup, so the frame is a Body
    /// frame, and they get their own <see cref="MarkupFronts"/> because markup
    /// inside a code hook can't pair with markup outside it: a <c>}</c> in the
    /// hook must not close a <c>{</c> before the macro and strand the closer.
    /// </summary>
    private void OpenCodeHook(int startPos, int startLine, int startCol)
    {
      Advance();
      Emit(TokenType.BracketOpen, "[", startPos, startLine, startCol);
      _modes.Push(new Frame { Mode = TokenizerMode.Body, CodeHookOpener = _tokens.Count - 1, OuterFronts = _fronts });
      _fronts = new MarkupFronts();
    }

    /// <summary>
    /// At a <c>]</c>: closes the current code hook when it isn't closing a hook
    /// inside it, pairs the two brackets, and goes back to the expression.
    /// False otherwise.
    /// </summary>
    private bool TryCloseCodeHook(int startPos, int startLine, int startCol)
    {
      var frame = _modes.Peek();
      if (frame.CodeHookOpener < 0 || !_fronts.CanCloseEnclosing) return false;
      Advance();
      Emit(TokenType.BracketClose, "]", startPos, startLine, startCol);
      int close = _tokens.Count - 1;
      _tokens[frame.CodeHookOpener].Partner = close;
      _tokens[close].Partner = frame.CodeHookOpener;
      _fronts = frame.OuterFronts;
      _modes.Pop();
      // A name written on a code hook (`[x]<name|`) is legal and does nothing.
      if (IsHookNameLeftAt(_pos))
      {
        int bar = _src.IndexOf('|', _pos);
        AdvanceN(bar - _pos + 1);
      }
      return true;
    }

    /// <summary>
    /// Tries to consume <c>(name:</c>. On success, emits
    /// <see cref="TokenType.MacroOpen"/> with the bare macro name and pushes a
    /// fresh Expression frame onto the mode stack. The cursor is left just past
    /// the colon. Returns false (without consuming anything) if the lookahead
    /// does not match a valid macro opener — e.g. <c>(hello)</c>, which the
    /// caller then treats as text or as a grouping paren. Follows reference's
    /// <c>macro.name</c> rule in <c>ts/markup/patterns.ts</c>: a leading
    /// <c>$</c> is a call to a custom macro held in that variable, so the name
    /// keeps its sigil, and a colon before <c>/</c> is no opener, which keeps
    /// <c>(http://example.com)</c> as prose.
    /// </summary>
    private bool TryScanMacroOpen(int startPos, int startLine, int startCol)
    {
      int start = _pos + 1;
      bool inVariable = start < _src.Length && _src[start] == '$';
      int nameStart = inVariable ? start + 1 : start;
      int look = nameStart;
      while (look < _src.Length)
      {
        char ch = _src[look];
        if (NameLetters.IsAny(ch)) look++;
        else break;
      }
      if (look == nameStart) return false;
      if (look >= _src.Length || _src[look] != ':') return false;
      if (look + 1 < _src.Length && _src[look + 1] == '/') return false;

      string name = _src.Substring(start, look - start);
      AdvanceN(look - _pos + 1);
      if (_unclosed != null && _modes.Peek().Mode == TokenizerMode.Body && _unclosed.Contains(startPos))
      {
        Emit(TokenType.Text, "(" + name + ":", startPos, startLine, startCol);
        return true;
      }
      _modes.Push(new Frame { Mode = TokenizerMode.Expression, Opener = _tokens.Count });
      Emit(TokenType.MacroOpen, name, startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Goes back to the start of a macro that has no <c>)</c>, to read its
    /// opener as text and what follows it as markup, as in reference, where a
    /// front with no back is text. Every macro still open at the end of the
    /// source is one, and so is every macro since the <c>[</c> that a <c>]</c>
    /// inside them closes. False when there are none, or when going back would
    /// read the source too many times over, which leaves the macro an error.
    /// </summary>
    private bool TryReadAsText(bool toEnd)
    {
      Frame outermost = null;
      int depth = 0, at = 0;
      foreach (var frame in _modes)
      {
        at++;
        if (frame.Mode == TokenizerMode.Expression)
        {
          outermost = frame;
          depth = at;
        }
        else if (!toEnd)
        {
          if (frame.CodeHookOpener < 0 && !_fronts.CanClose(FrontKind.Hook) && !_fronts.CanClose(FrontKind.NamedHook)) return false;
          break;
        }
      }
      if (outermost == null) return false;
      var opener = _tokens[outermost.Opener];
      _rescans -= _pos - opener.Position;
      if (_rescans < 0) return false;

      if (_unclosed == null) _unclosed = new HashSet<int>();
      for (; depth > 0; depth--)
      {
        var frame = _modes.Pop();
        if (frame.Mode == TokenizerMode.Expression) _unclosed.Add(_tokens[frame.Opener].Position);
        else _fronts = frame.OuterFronts;
      }
      _tokens.RemoveRange(outermost.Opener, _tokens.Count - outermost.Opener);
      _pos = opener.Position;
      _line = opener.Line;
      _col = opener.Column;
      _inLink = false;
      return true;
    }

    /// <summary>
    /// Tries to consume a story-scoped variable reference of the form
    /// <c>$name</c>. The leading <c>$</c> is dropped from the emitted token's
    /// <see cref="Token.Value"/>. <c>$5</c> or a bare <c>$</c> isn't one
    /// (<see cref="NameLetters.NameLength"/>) and returns false.
    /// </summary>
    private bool TryScanVariable(int startPos, int startLine, int startCol)
      => TryScanSigilName(TokenType.Variable, startPos, startLine, startCol);

    private bool TryScanSigilName(TokenType type, int startPos, int startLine, int startCol)
    {
      int length = NameLetters.NameLength(_src, _pos + 1);
      if (length == 0) return false;
      string name = _src.Substring(_pos + 1, length);
      AdvanceN(length + 1);
      Emit(type, name, startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Tries to consume a passage-scoped (temporary) variable reference of the
    /// form <c>_name</c>, by the same rule as <see cref="TryScanVariable"/>.
    /// </summary>
    private bool TryScanTempVariable(int startPos, int startLine, int startCol)
      => TryScanSigilName(TokenType.TempVariable, startPos, startLine, startCol);

    /// <summary>
    /// Tries to consume a left-anchored hook name, <c>&lt;name|</c> or the
    /// hidden <c>(name|</c>, which binds to the hook on its left. The bare name
    /// becomes the token's <see cref="Token.Value"/>. Returns false if there's
    /// no name or the trailing <c>|</c> is missing, in which case the caller
    /// may try <see cref="TryScanHtmlTag"/>.
    /// </summary>
    private bool TryScanHookNameLeft(int startPos, int startLine, int startCol)
    {
      if (!IsHookNameLeftAt(_pos)) return false;
      bool hidden = _src[_pos] == '(';
      int nameStart = _pos + 1;
      int look = nameStart;
      while (NameLetters.IsAny(_src[look])) look++;
      string name = _src.Substring(nameStart, look - nameStart);
      AdvanceN(look - _pos + 1);
      Emit(TokenType.HookNameLeft, name, startPos, startLine, startCol);
      _tokens[_tokens.Count - 1].IsHidden = hidden;
      return true;
    }

    /// <summary>True if <c>&lt;name|</c> or <c>(name|</c> begins at <paramref name="pos"/>: reference's <c>hookTagBack</c>.</summary>
    private bool IsHookNameLeftAt(int pos)
    {
      if (pos >= _src.Length || (_src[pos] != '<' && _src[pos] != '(')) return false;
      int look = pos + 1;
      while (look < _src.Length && NameLetters.IsAny(_src[look])) look++;
      return look > pos + 1 && look < _src.Length && _src[look] == '|';
    }

    /// <summary>
    /// Tries to consume a right-anchored hook name, <c>|name&gt;</c> or the
    /// hidden <c>|name)</c>, which binds to the hook on its right. The bare name
    /// becomes the token's <see cref="Token.Value"/>. Reference's <c>|name)</c>
    /// includes the <c>[</c> that follows, so without one it stays prose.
    /// Returns false when this isn't a name, and the caller treats <c>|</c> as
    /// text.
    /// </summary>
    private bool TryScanHookNameRight(int startPos, int startLine, int startCol)
    {
      int nameStart = _pos + 1;
      int look = nameStart;
      while (look < _src.Length && NameLetters.IsAny(_src[look])) look++;
      if (look == nameStart || look >= _src.Length) return false;
      bool hidden = _src[look] == ')';
      if (!hidden && _src[look] != '>') return false;
      if (hidden && (look + 1 >= _src.Length || _src[look + 1] != '[')) return false;
      string name = _src.Substring(nameStart, look - nameStart);
      AdvanceN(look - _pos + 1);
      Emit(TokenType.HookNameRight, name, startPos, startLine, startCol);
      _tokens[_tokens.Count - 1].IsHidden = hidden;
      return true;
    }

    /// <summary>The length of an <c>s</c> or <c>ms</c> time unit at <paramref name="at"/> that ends at a word boundary, or 0.</summary>
    private int TimeUnitLength(int at)
    {
      int len = 0;
      if (at < _src.Length && (_src[at] == 'm' || _src[at] == 'M')) len = 1;
      if (at + len >= _src.Length || (_src[at + len] != 's' && _src[at + len] != 'S')) return 0;
      len++;
      return at + len < _src.Length && NameLetters.IsWord(_src[at + len]) ? 0 : len;
    }

    /// <summary>
    /// Tries to consume a raw HTML tag (<c>&lt;tag…&gt;</c>, <c>&lt;/tag&gt;</c>,
    /// or <c>&lt;tag/&gt;</c>) and emit it verbatim — angle brackets included —
    /// as a single <see cref="TokenType.HtmlTag"/> token. Harlowe permits
    /// inline HTML in passage prose, and downstream rendering re-uses the
    /// original markup. Returns false if the leading <c>&lt;</c> is not
    /// followed by a tag-name letter, or if no closing <c>&gt;</c> is found.
    ///
    /// <para>Quote-state tracking inside the tag body matters: an attribute
    /// like <c>title="1 &gt; 0"</c> contains a literal <c>&gt;</c> that is
    /// not the tag close. Scanning skips characters while inside a single- or
    /// double-quoted attribute value so the right <c>&gt;</c> wins.</para>
    ///
    /// <para>The tag-name lead is restricted to ASCII alpha per WHATWG HTML.
    /// <see cref="char.IsLetter(char)"/> would otherwise accept every Unicode
    /// letter category (CJK, Cyrillic, etc.) and promote prose like
    /// <c>&lt;日本 hi&gt;</c> to an HtmlTag token, swallowing intervening
    /// content as raw markup.</para>
    /// </summary>
    private bool TryScanHtmlTag(int startPos, int startLine, int startCol)
    {
      int look = _pos + 1;
      if (look < _src.Length && _src[look] == '/') look++;
      if (look >= _src.Length || !IsAsciiAlpha(_src[look])) return false;
      char quote = '\0';
      while (look < _src.Length)
      {
        char ch = _src[look];
        if (quote != '\0')
        {
          if (ch == quote) quote = '\0';
        }
        else if (ch == '"' || ch == '\'')
        {
          quote = ch;
        }
        else if (ch == '>')
        {
          break;
        }
        look++;
      }
      if (look >= _src.Length) return false;
      string tag = _src.Substring(_pos, look - _pos + 1);
      AdvanceN(look - _pos + 1);
      Emit(TokenType.HtmlTag, tag, startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Tries to consume a whole <c>&lt;script&gt;</c>, <c>&lt;style&gt;</c> or
    /// <c>&lt;textarea&gt;</c> element as one <see cref="TokenType.HtmlTag"/>
    /// token, so nothing inside is read as Harlowe code. It's reference's
    /// <c>scriptStyleTag</c> pattern in <c>ts/markup/patterns.ts</c>, matched
    /// without regard to case:
    /// <c>&lt;(script|style|textarea)(?:"[^"]*"|'[^']*'|[^'"&gt;])*?&gt;[^]*?&lt;\/\1&gt;</c>.
    /// So the name has no boundary (<c>&lt;scripted&gt;</c> starts one), the
    /// opening tag may end in <c>/&gt;</c>, and the element runs to the first
    /// end tag of its name with nothing before the <c>&gt;</c>. An opening tag
    /// with no such end tag returns false and is scanned as an ordinary tag.
    /// </summary>
    private bool TryScanWholeElement(int startPos, int startLine, int startCol)
    {
      if (_wholeEnds == null) _wholeEnds = NewEndTagCache();
      int len = WholeElementLength(_src, _pos, _wholeEnds);
      if (len < 0) return false;
      string element = _src.Substring(_pos, len);
      AdvanceN(len);
      Emit(TokenType.HtmlTag, element, startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// How long the whole <c>&lt;script&gt;</c>, <c>&lt;style&gt;</c> or
    /// <c>&lt;textarea&gt;</c> element starting at <paramref name="pos"/> in
    /// <paramref name="src"/> is, by reference's <c>scriptStyleTag</c> pattern
    /// (see <see cref="TryScanWholeElement"/>), or -1 when none starts there.
    /// </summary>
    internal static int WholeElementLength(string src, int pos) => WholeElementLength(src, pos, null);

    // Per name, where the last search for its end tag began and where it found
    // one, or -1 for none up to the end: any search starting between the two
    // finds the same, so a source full of opening tags without end tags is read
    // once per name, not once per tag.
    private int[] _wholeEnds;

    private static int[] NewEndTagCache()
    {
      var cache = new int[WholeElementNames.Length * 2];
      for (int i = 0; i < cache.Length; i += 2) cache[i] = int.MaxValue;
      return cache;
    }

    private static int WholeElementLength(string src, int pos, int[] ends)
    {
      if (pos >= src.Length || src[pos] != '<') return -1;
      string name = null;
      int which = -1;
      for (int i = 0; i < WholeElementNames.Length && name == null; i++)
        if (MatchesIgnoringCase(src, pos + 1, WholeElementNames[i])) { name = WholeElementNames[i]; which = i; }
      if (name == null) return -1;

      // The opening tag's attributes, a quoted value whole, up to the first '>'.
      int look = pos + 1 + name.Length;
      while (look < src.Length && src[look] != '>')
      {
        char ch = src[look];
        if (ch == '"' || ch == '\'')
        {
          int close = src.IndexOf(ch, look + 1);
          if (close < 0) return -1;
          look = close + 1;
        }
        else
        {
          look++;
        }
      }
      if (look >= src.Length) return -1;

      string endTag = "</" + name + ">";
      int from = look + 1, end;
      if (ends != null && from >= ends[which * 2] && (ends[which * 2 + 1] < 0 || from <= ends[which * 2 + 1]))
      {
        end = ends[which * 2 + 1];
      }
      else
      {
        end = from;
        while (end < src.Length && !MatchesIgnoringCase(src, end, endTag)) end++;
        if (end >= src.Length) end = -1;
        if (ends != null)
        {
          ends[which * 2] = from;
          ends[which * 2 + 1] = end;
        }
      }
      if (end < 0) return -1;
      return end + endTag.Length - pos;
    }

    private static readonly string[] WholeElementNames = { "script", "style", "textarea" };

    /// <summary>True when <paramref name="src"/> has <paramref name="s"/>, which is lower case, at <paramref name="pos"/>, with ASCII letters in any case.</summary>
    internal static bool MatchesIgnoringCase(string src, int pos, string s)
    {
      if (pos < 0 || pos + s.Length > src.Length) return false;
      for (int i = 0; i < s.Length; i++)
      {
        char ch = src[pos + i];
        if (ch >= 'A' && ch <= 'Z') ch = (char)(ch + 32);
        if (ch != s[i]) return false;
      }
      return true;
    }

    /// <summary>
    /// Consumes a single- or double-quoted string literal (the opening quote
    /// type is passed in). The emitted <see cref="Token.Value"/> holds the
    /// decoded inner characters — surrounding quotes are stripped and escape
    /// sequences are interpreted. Recognized escapes match the JavaScript
    /// string-literal set the reference Harlowe runtime inherits from its JS
    /// evaluator: <c>\n</c> <c>\r</c> <c>\t</c> <c>\b</c> <c>\f</c> <c>\v</c>
    /// <c>\0</c> <c>\\</c> <c>\'</c> <c>\"</c> <c>\xHH</c> <c>\uHHHH</c>.
    /// Unknown escapes are passed through verbatim — both the backslash and
    /// the following character survive (so <c>\q</c> tokenizes to <c>\q</c>),
    /// which preserves legacy Twee source from other tooling that embeds
    /// literal backslashes (Windows paths, JSON-like blobs).
    /// <c>\xHH</c> and <c>\uHHHH</c> require the right number of hex digits;
    /// an ill-formed hex escape falls back to the same verbatim rule.
    /// An unterminated string is silently closed at end-of-input; a trailing
    /// backslash with no follow-up character is preserved.
    /// </summary>
    private void ScanStringLiteral(char quote, int startPos, int startLine, int startCol)
    {
      Advance();
      var sb = new StringBuilder();
      while (_pos < _src.Length && _src[_pos] != quote)
      {
        char c = _src[_pos];
        if (c == '\\')
        {
          DecodeEscape(sb);
          continue;
        }
        sb.Append(c);
        Advance();
      }
      if (_pos < _src.Length) Advance();
      Emit(TokenType.StringLiteral, sb.ToString(), startPos, startLine, startCol);
    }

    /// <summary>
    /// Decode one escape sequence beginning at the current backslash. Consumes
    /// the backslash plus exactly the characters that belong to the escape
    /// (one for named/quote escapes, three for <c>\xHH</c>, five for
    /// <c>\uHHHH</c>), appending the produced character(s) to
    /// <paramref name="sb"/>. Unknown escapes are passed through verbatim —
    /// both the backslash and the following character survive, which preserves
    /// legacy Twee source from other tooling that embedded literal backslashes
    /// (Windows paths, JSON-like blobs) under a "no escapes" convention.
    /// Ill-formed hex escapes fall back to the same verbatim rule.
    ///
    /// <para>Deliberate divergence from reference Harlowe on <c>\0</c>:
    /// reference (<c>ts/twinescript/runner.ts</c> — see the strict-mode
    /// <c>\0</c> rewrite regex, commented "Remove octal literals (plus the
    /// \0 escape), as they will throw in strict mode") rewrites <c>\0</c>
    /// to the literal ASCII digit <c>'0'</c> before handing the string to
    /// <c>window.eval</c>, because JS strict mode forbids the legacy octal
    /// <c>\0</c> escape. That's a JS-engine workaround, not a designed
    /// language feature — the reference comment calls it out explicitly. We
    /// don't go through <c>window.eval</c>, so we follow the natural
    /// completion of the named-escape table and emit NUL (U+0000) instead.
    /// An author who writes <c>"\0"</c> intending NUL gets NUL in ours; in
    /// reference they silently get <c>'0'</c>. Both are obscure enough that
    /// no realistic Harlowe authoring practice relies on either shape.</para>
    /// </summary>
    private void DecodeEscape(StringBuilder sb)
    {
      Advance(); // past the backslash
      if (_pos >= _src.Length) { sb.Append('\\'); return; } // trailing backslash at EOF: keep it
      char esc = _src[_pos];
      switch (esc)
      {
        case 'n': sb.Append('\n'); Advance(); return;
        case 'r': sb.Append('\r'); Advance(); return;
        case 't': sb.Append('\t'); Advance(); return;
        case 'b': sb.Append('\b'); Advance(); return;
        case 'f': sb.Append('\f'); Advance(); return;
        case 'v': sb.Append('\v'); Advance(); return;
        case '0': sb.Append('\0'); Advance(); return;
        case '\\': sb.Append('\\'); Advance(); return;
        case '\'': sb.Append('\''); Advance(); return;
        case '"': sb.Append('"'); Advance(); return;
        case 'x':
          if (TryDecodeHex(2, out var b))
          {
            sb.Append((char)b);
            AdvanceN(3); // introducer + 2 hex digits
            return;
          }
          // ill-formed \xHH — keep both the backslash and `x` literally
          sb.Append('\\').Append(esc); Advance(); return;
        case 'u':
          if (TryDecodeHex(4, out var u))
          {
            sb.Append((char)u);
            AdvanceN(5); // introducer + 4 hex digits
            return;
          }
          sb.Append('\\').Append(esc); Advance(); return;
        default:
          // unknown escape: keep both the backslash and the next character
          // verbatim so legacy raw-backslash content round-trips intact.
          sb.Append('\\').Append(esc);
          Advance();
          return;
      }
    }

    /// <summary>
    /// Try to read <paramref name="digits"/> hex characters one past the
    /// <c>\x</c> / <c>\u</c> introducer (which sits at <c>_pos</c>). Pure —
    /// does not advance the cursor; the caller advances on success via
    /// <c>AdvanceN(digits + 1)</c>, or via the unknown-escape fallback on
    /// failure. Returns false if the source runs out before <paramref name="digits"/>
    /// hex digits are available, or if any non-hex character appears — so a
    /// signed or whitespace-padded candidate falls back to the unknown-escape
    /// rule instead of silently parsing.
    /// </summary>
    private bool TryDecodeHex(int digits, out int value)
    {
      value = 0;
      int scan = _pos + 1;
      if (scan + digits > _src.Length) return false;
      int acc = 0;
      for (int i = 0; i < digits; i++)
      {
        int d = Runtime.ColourValue.HexDigit(_src[scan + i]);
        if (d < 0) return false;
        acc = (acc << 4) | d;
      }
      value = acc;
      return true;
    }

    /// <summary>
    /// Consumes an integer or simple decimal literal (e.g. <c>1</c>, <c>1.5</c>).
    /// A trailing dot without following digits is left for the caller to handle
    /// rather than absorbed. Negative numbers are not handled here — the
    /// leading <c>-</c> is emitted as a separate <see cref="TokenType.Operator"/>
    /// token and the parser builds the unary expression.
    /// </summary>
    private void ScanNumberLiteral(int startPos, int startLine, int startCol)
    {
      int start = _pos;
      while (_pos < _src.Length && IsAsciiDigit(_src[_pos])) Advance();
      if (_pos < _src.Length && _src[_pos] == '.'
          && _pos + 1 < _src.Length && IsAsciiDigit(_src[_pos + 1]))
      {
        Advance();
        while (_pos < _src.Length && IsAsciiDigit(_src[_pos])) Advance();
      }
      // A time, reference 3.3.9's cssTime rule: `2s` and `500ms`, either case,
      // followed by a word boundary, where the number may end at its point
      // (`1.s`). The parser turns it into milliseconds.
      int point = _pos < _src.Length && _src[_pos] == '.' && _pos > start && IsAsciiDigit(_src[_pos - 1]) ? 1 : 0;
      int unit = TimeUnitLength(_pos + point);
      if (unit > 0) AdvanceN(point);
      if (unit > 0)
      {
        AdvanceN(unit);
        Emit(TokenType.NumberLiteral, _src.Substring(start, _pos - start), startPos, startLine, startCol);
        return;
      }
      // Optional exponent: [eE][+-]?[0-9]+. Reference Harlowe's number pattern
      // (the `number` rule in ts/markup/patterns.ts) permits exponents, and
      // our serializer emits them for very small/large magnitudes — so this is
      // required for round-trip as well as for authoring `1e10`. Only consume
      // when at least one digit follows, so a bare `e`/`e+` is left for
      // identifier lexing (e.g. `1east` stays `1` + `east`).
      if (_pos < _src.Length && (_src[_pos] == 'e' || _src[_pos] == 'E'))
      {
        int look = _pos + 1;
        if (look < _src.Length && (_src[look] == '+' || _src[look] == '-')) look++;
        if (look < _src.Length && IsAsciiDigit(_src[look]))
        {
          AdvanceN(look - _pos); // `e` and optional sign
          while (_pos < _src.Length && IsAsciiDigit(_src[_pos])) Advance();
        }
      }
      Emit(TokenType.NumberLiteral, _src.Substring(start, _pos - start), startPos, startLine, startCol);
    }

    /// <summary>
    /// Consumes a run of identifier characters that isn't a data name
    /// (<see cref="TryScanPropertyName"/>) and classifies it, in this order:
    /// the word may fuse with those after it into one multi-word operator (<c>is not in</c>,
    /// <c>does not contain</c> — see <see cref="TryFuseMultiWordOperator"/>);
    /// otherwise it becomes a <see cref="TokenType.BoolLiteral"/>
    /// (<c>true</c>/<c>false</c>), an <see cref="TokenType.Operator"/> (see
    /// <see cref="WordOperators"/>), a <see cref="TokenType.DatatypeLiteral"/>
    /// (a datatype name), a <see cref="TokenType.ColourLiteral"/> (a built-in
    /// colour name), or a bare <see cref="TokenType.Identifier"/>.
    /// </summary>
    private void ScanIdentifierOrKeyword(int startPos, int startLine, int startCol)
    {
      int start = _pos;
      while (_pos < _src.Length && IsIdContinue(_src[_pos])) Advance();
      string word = _src.Substring(start, _pos - start);

      // Keywords are in any letter case, as every pattern of reference's markup
      // is, and a token has them in small letters.
      string written = word;
      word = InSmallLetters(word);

      if (word == "true" || word == "false")
      {
        Emit(TokenType.BoolLiteral, word, startPos, startLine, startCol);
        return;
      }

      if (TryFuseMultiWordOperator(word, startPos, startLine, startCol))
        return;

      // Single-word common-mistake spellings (gt, eq, isa, …) become an error
      // token carrying the correct form, as reference's incorrectOperator rule
      // in ts/markup/patterns.ts lexes to an `error` token.
      if (IncorrectIdentifiers.TryGetValue(word, out var hint))
      {
        Emit(TokenType.Error, hint, startPos, startLine, startCol);
        return;
      }

      // Two-word case: `or a` → "use 'or' instead of 'or a'". `or` is a valid
      // word-operator on its own; we only complain when followed (after
      // whitespace) by a bare `a` that isn't part of a larger construct. The
      // error token spans both words, like reference's `or${mws}a${wb}`.
      if (word == "or" && NextWordIs(_pos, "a"))
      {
        PeekNextWordFrom(_pos, out int afterA);
        AdvanceTo(afterA);
        Emit(TokenType.Error, "use 'or' instead of 'or a'", startPos, startLine, startCol);
        return;
      }

      if (WordOperators.Contains(word))
        Emit(TokenType.Operator, word, startPos, startLine, startCol);
      else if (Runtime.DatatypeValue.IsNamed(word))
        // Datatype names lex as their own literal, ahead of the colour rule as
        // in reference's rule order (`datatype` precedes `colour` in
        // ts/markup/markup.ts). The two name sets don't actually overlap —
        // `colour` is a datatype name, never a hue — so the order is fidelity,
        // not conflict resolution. Case-insensitive, whole-word.
        Emit(TokenType.DatatypeLiteral, written, startPos, startLine, startCol);
      else if (Runtime.ColourValue.IsNamed(word))
        // Built-in colour names lex as colour literals in expression mode,
        // matching reference's `colour` rule in ts/markup/patterns.ts (which
        // outranks plain identifiers). Case-insensitive, whole-word — the
        // identifier scan already guarantees the boundary.
        Emit(TokenType.ColourLiteral, written, startPos, startLine, startCol);
      else
        Emit(TokenType.Identifier, KeywordIdentifiers.Contains(word) ? word : written, startPos, startLine, startCol);
    }

    /// <summary><paramref name="word"/> with its ASCII capitals made small, which is all JavaScript's <c>i</c> flag matches to an ASCII letter.</summary>
    private static string InSmallLetters(string word)
    {
      for (int i = 0; i < word.Length; i++)
      {
        if (word[i] < 'A' || word[i] > 'Z') continue;
        var letters = word.ToCharArray();
        for (; i < letters.Length; i++) letters[i] = Small(letters[i]);
        return new string(letters);
      }
      return word;
    }

    private static char Small(char c) => c >= 'A' && c <= 'Z' ? (char)(c | 0x20) : c;

    /// <summary>True when <paramref name="word"/>, in small letters, is in the source at <paramref name="at"/> in any letter case.</summary>
    private bool IsAt(int at, string word)
    {
      if (at < 0 || at + word.Length > _src.Length) return false;
      for (int i = 0; i < word.Length; i++)
        if (Small(_src[at + i]) != word[i]) return false;
      return true;
    }

    /// <summary>
    /// True when the word being scanned sits in a property-name position, where
    /// it names a data key rather than a value — <c>$dm's red</c>, <c>its red</c>,
    /// or <c>red of $dm</c>. Reference gets this for free: its property rules
    /// capture the name <em>inside</em> the possessive token (the
    /// <c>property</c>, <c>itsProperty</c>, and <c>belongingProperty</c> patterns
    /// in <c>ts/markup/patterns.ts</c>), so a name there never reaches the
    /// <c>colour</c> or operator rules. Our possessive is a standalone operator
    /// token, so the check is explicit: look behind for <c>'s</c>/<c>its</c>, and
    /// ahead for <c>of</c>.
    ///
    /// <para>Three names would otherwise be stolen: <c>$dm's red</c> would read
    /// the key as a colour value, <c>$colour's a</c> (a colour's alpha, or any
    /// datamap key called <c>a</c>) would read the <c>a</c> word-operator, and
    /// <c>$dm's true</c> would read a boolean. Reference's
    /// <c>validPropertyName</c> is a bare run of letters, so all three are
    /// legal keys there.</para>
    /// </summary>
    private bool TryScanPropertyName(int startPos, int startLine, int startCol)
    {
      // `$m's _a` is a temp variable: reference's `property` is never before a `_`.
      int length = _src[_pos] == '_' ? 0 : NameLetters.NameLength(_src, _pos);
      if (length == 0 || !IsPropertyNamePosition(_pos + length)) return false;
      string name = _src.Substring(_pos, length);
      AdvanceN(length);
      Emit(TokenType.Identifier, name, startPos, startLine, startCol);
      return true;
    }

    /// <summary>True when the word that ends at <paramref name="end"/>, with the cursor at its start, names data.</summary>
    private bool IsPropertyNamePosition(int end)
    {
      if (_tokens.Count > 0)
      {
        var prev = _tokens[_tokens.Count - 1];
        if (prev.Type == TokenType.Operator && (prev.Value == "'s" || prev.Value == "its"))
          return true;
      }
      // `red of $dm` — the name sits before `of` (reference's belongingProperty).
      return NextWordIs(end, "of");
    }

    /// <summary>
    /// Cursor is at <c>#</c> in expression mode, where the only thing a
    /// <c>#</c> can start is a hex colour. Consumes six hex digits when six are
    /// available, else three, and emits <see cref="TokenType.ColourLiteral"/>
    /// carrying the full lexeme — the greedy reading of reference's
    /// <c>colour</c> pattern (<c>#[\dA-Fa-f]{3}(?:[\dA-Fa-f]{3})?</c>), which
    /// leaves any remainder to the next rule, so <c>#abcd</c> is <c>#abc</c>
    /// then <c>d</c>.
    ///
    /// <para>Fewer than three digits is an authoring error: the <c>#</c> and its
    /// digits become one <see cref="TokenType.Error"/> token rather than being
    /// skipped, so <c>(bg: #ff)</c> reports a malformed colour instead of
    /// degrading into an unknown identifier <c>ff</c>.</para>
    /// </summary>
    private void ScanHexColour(int startPos, int startLine, int startCol)
    {
      int look = _pos + 1;
      while (look < _src.Length && Runtime.ColourValue.IsHexDigit(_src[look])) look++;
      int available = look - (_pos + 1);
      int digits = available >= 6 ? 6 : available >= 3 ? 3 : 0;
      if (digits == 0)
      {
        AdvanceN(available + 1);
        Emit(TokenType.Error, "a colour needs 3 or 6 hexadecimal digits after '#'", startPos, startLine, startCol);
        return;
      }
      string lexeme = _src.Substring(_pos, digits + 1);
      AdvanceN(digits + 1);
      Emit(TokenType.ColourLiteral, lexeme, startPos, startLine, startCol);
    }

    /// <summary>
    /// Tries to fuse <paramref name="firstWord"/> (already consumed; cursor sits
    /// just past it) with following whitespace-separated words into one of
    /// Harlowe's multi-word operators: <c>is not</c>, <c>is in</c>, <c>is a</c>,
    /// <c>is not in</c>, <c>is not a</c>, <c>does not contain</c>, <c>does not match</c>.
    /// Greedy: prefers longer matches (<c>is not in</c> over <c>is not</c>). On
    /// a successful fusion the cursor advances past every consumed word and one
    /// <see cref="TokenType.Operator"/> token is emitted; on no match the cursor
    /// is left where the caller left it and the caller falls through to its
    /// single-word classification.
    /// </summary>
    private bool TryFuseMultiWordOperator(string firstWord, int startPos, int startLine, int startCol)
    {
      if (firstWord == "is")
      {
        if (TryFusePrefixedInequality(startPos, startLine, startCol)) return true;
        string w2 = PeekNextWordFrom(_pos, out int afterW2);
        if (w2 == "not")
        {
          string w3 = PeekNextWordFrom(afterW2, out int afterW3);
          if (w3 == "in" || IsArticle(w3))
          {
            AdvanceTo(afterW3);
            Emit(TokenType.Operator, w3 == "in" ? "is not in" : "is not " + w3, startPos, startLine, startCol);
            return true;
          }
          AdvanceTo(afterW2);
          Emit(TokenType.Operator, "is not", startPos, startLine, startCol);
          return true;
        }
        if (w2 == "in" || IsArticle(w2))
        {
          AdvanceTo(afterW2);
          Emit(TokenType.Operator, w2 == "in" ? "is in" : "is " + w2, startPos, startLine, startCol);
          return true;
        }
        return false;
      }

      if (firstWord == "does")
      {
        string w2 = PeekNextWordFrom(_pos, out int afterW2);
        if (w2 != "not") return false;
        string w3 = PeekNextWordFrom(afterW2, out int afterW3);
        if (w3 == "contain" || w3 == "match")
        {
          AdvanceTo(afterW3);
          Emit(TokenType.Operator, "does not " + w3, startPos, startLine, startCol);
          return true;
        }
        return false;
      }

      return false;
    }

    /// <summary>
    /// Cursor is just past an <c>is</c>. Reference's <c>inequality</c> pattern,
    /// <c>((?:is(?:${mws}not)?${ws})*)(&lt;(?!=)|&lt;=|&gt;(?!=)|&gt;=)</c> in
    /// <c>ts/markup/patterns.ts</c>, is tried before <c>is</c> and <c>isNot</c>,
    /// so any run of <c>is</c> and <c>is not</c> straight before an inequality
    /// sign is part of that one token: <c>$a is &lt; 5</c> means
    /// <c>$a &lt; 5</c>, and <c>$a is not &gt;= 5</c> means <c>$a &lt; 5</c>.
    /// The token's value is the prefix and the sign with single spaces between
    /// them (<c>is not &gt;=</c>); the parser reads the negation from it. The
    /// spaces are reference's <c>ws</c> class, which stops at a line break.
    /// </summary>
    private bool TryFusePrefixedInequality(int startPos, int startLine, int startCol)
    {
      // Every `is` in a run that ends in no sign scans the same rest of the run
      // to the same end, so the run is remembered rather than scanned again
      // from each of its words, which took quadratic time on a long run.
      if (_pos >= _unfusedFrom && _pos < _unfusedTo) return false;
      int end = ScanPrefixedInequality(_pos, null, out int stop);
      if (end < 0)
      {
        _unfusedFrom = _pos;
        _unfusedTo = stop;
        return false;
      }
      // A second pass spells the token, so a run that fails, such as most
      // `is not`s, allocates nothing.
      var spelling = new StringBuilder("is");
      ScanPrefixedInequality(_pos, spelling, out _);
      AdvanceTo(end);
      Emit(TokenType.Operator, spelling.ToString(), startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Walks a run of <c>is</c> and <c>is not</c> from <paramref name="p"/>,
    /// just past an <c>is</c>, to an inequality sign. Returns the position
    /// after the sign, or -1 when the run ends without one, with
    /// <paramref name="stop"/> where it ended. Appends the run's later words and
    /// the sign to <paramref name="spelling"/>, when there is one.
    /// </summary>
    private int ScanPrefixedInequality(int p, StringBuilder spelling, out int stop)
    {
      while (true)
      {
        int q = SkipMarkupSpace(p);
        if (q > p && WordAt(q, "not"))
        {
          // Reference looks for a `not` in small letters here, so 3.3.9 reads
          // `3 IS NOT < 5` as `3 < 5`, which is true.
          if (string.CompareOrdinal(_src, q, "not", 0, 3) == 0) spelling?.Append(" not");
          p = q + 3;
          q = SkipMarkupSpace(p);
        }
        if (q < _src.Length && (_src[q] == '<' || _src[q] == '>'))
        {
          int end = q + (q + 1 < _src.Length && _src[q + 1] == '=' ? 2 : 1);
          spelling?.Append(' ').Append(_src, q, end - q);
          stop = q;
          return end;
        }
        if (!WordAt(q, "is"))
        {
          stop = q;
          return -1;
        }
        spelling?.Append(" is");
        p = q + 2;
      }
    }

    /// <summary>True when <paramref name="word"/> stands whole at <paramref name="pos"/>.</summary>
    private bool WordAt(int pos, string word)
    {
      if (!IsAt(pos, word)) return false;
      int end = pos + word.Length;
      return end >= _src.Length || !IsIdContinue(_src[end]);
    }

    /// <summary>
    /// Either article accepted by reference's <c>isA</c>/<c>isNotA</c> patterns
    /// (<c>is\s*an?\b</c>), so the documented <c>(a:2,3) is an array</c> means
    /// the same as <c>is a array</c> — the article is grammar, not meaning.
    ///
    /// <para>The article the author wrote is nonetheless kept in the token
    /// value (<c>is an</c> stays distinct from <c>is a</c>), because the parser
    /// hands it to <c>BinaryOpNode.SourceOperator</c> and the markup printer
    /// reprints it. Folding both to <c>is a</c> here would silently rewrite an
    /// edited passage's <c>is an array</c> as the ungrammatical
    /// <c>is a array</c>. The evaluator never sees the difference: the parser
    /// canonicalises <c>Operator</c> as it builds the node.</para>
    /// </summary>
    private static bool IsArticle(string word) => word == "a" || word == "an";

    /// <summary>
    /// Allocation-free <see cref="PeekNextWordFrom"/>: true when the next word
    /// from <paramref name="from"/> is <paramref name="word"/> in any letter case. Used by
    /// the per-identifier checks on the lex hot path, which only ever compare
    /// the peeked word against a constant and would otherwise allocate a
    /// throwaway string for every identifier in every expression.
    /// </summary>
    private bool NextWordIs(int from, string word)
    {
      int p = from;
      while (p < _src.Length && char.IsWhiteSpace(_src[p])) p++;
      if (p >= _src.Length || !char.IsLetter(_src[p])) return false;
      int wordStart = p;
      while (p < _src.Length && IsIdContinue(_src[p])) p++;
      return p - wordStart == word.Length && IsAt(wordStart, word);
    }

    /// <summary>
    /// Lookahead helper: skips any whitespace starting at <paramref name="from"/>,
    /// then reads a contiguous identifier word. Returns the word in small letters
    /// (or null if no identifier is found there). <paramref name="afterPos"/> is set to the
    /// position just past the word on success, or to <paramref name="from"/> on
    /// failure. Does not move the tokenizer cursor.
    /// </summary>
    private string PeekNextWordFrom(int from, out int afterPos)
    {
      int p = from;
      while (p < _src.Length && char.IsWhiteSpace(_src[p])) p++;
      if (p >= _src.Length || !char.IsLetter(_src[p]))
      {
        afterPos = from;
        return null;
      }
      int wordStart = p;
      while (p < _src.Length && IsIdContinue(_src[p])) p++;
      afterPos = p;
      return InSmallLetters(_src.Substring(wordStart, p - wordStart));
    }

    /// <summary>
    /// Advances the cursor character-by-character to <paramref name="target"/>,
    /// preserving line/column tracking via <see cref="Advance"/>. Used by the
    /// multi-word operator fusion to commit a successful lookahead.
    /// </summary>
    private void AdvanceTo(int target)
    {
      while (_pos < target) Advance();
    }

    /// <summary>
    /// Tries to consume the <c>'s</c> possessive operator (precedence 3). Only
    /// fuses when <c>'</c> is immediately preceded by a value-producing token
    /// with no intervening whitespace, immediately followed by <c>s</c>, and
    /// that <c>s</c> is not part of a longer word. On no match returns false so
    /// the caller falls back to scanning <c>'</c> as a string literal opener.
    /// </summary>
    private bool TryScanPossessive(int startPos, int startLine, int startCol)
    {
      if (_pos == 0) return false;
      if (char.IsWhiteSpace(_src[_pos - 1])) return false;
      if (!IsAt(_pos + 1, "s")) return false;
      if (_pos + 2 < _src.Length && IsIdContinue(_src[_pos + 2])) return false;
      if (_tokens.Count == 0) return false;
      var prev = _tokens[_tokens.Count - 1].Type;
      if (prev != TokenType.Variable && prev != TokenType.TempVariable && prev != TokenType.Identifier
          && prev != TokenType.ParenClose && prev != TokenType.BracketClose && prev != TokenType.MacroClose
          && prev != TokenType.StringLiteral && prev != TokenType.NumberLiteral && prev != TokenType.BoolLiteral
          && prev != TokenType.HookRef && prev != TokenType.ColourLiteral
          && prev != TokenType.DatatypeLiteral)
        return false;
      AdvanceN(2);
      Emit(TokenType.Operator, "'s", startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Tries to consume a whole <c>&lt;!-- … --&gt;</c> HTML comment as one
    /// <see cref="TokenType.HtmlComment"/> token (Value = full source,
    /// delimiters included). Mirrors reference's
    /// <c>htmlCommentFront</c>/<c>htmlCommentBack</c> pair folding into a
    /// single <c>htmlComment</c> token that renders as nothing. The scan stops
    /// at the first <c>--&gt;</c> — HTML comments don't nest — and an
    /// unterminated <c>&lt;!--</c> returns false so it degrades to prose, the
    /// pre-comment-slice behaviour.
    /// </summary>
    private bool TryScanHtmlComment(int startPos, int startLine, int startCol)
    {
      if (!MatchString("<!--")) return false;
      int close = _src.IndexOf("-->", _pos + 4, System.StringComparison.Ordinal);
      if (close < 0) return false;
      int len = close + 3 - _pos;
      string text = _src.Substring(_pos, len);
      AdvanceN(len);
      Emit(TokenType.HtmlComment, text, startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Tries to consume a hook reference of the form <c>?name</c> — a value used
    /// inside an expression to target a named hook (or a built-in like
    /// <c>?passage</c>/<c>?link</c>). The leading <c>?</c> is dropped from the
    /// emitted token's <see cref="Token.Value"/>. Follows reference's
    /// <c>hookName</c> pattern, <c>\?(anyLetter+)\b</c>: the longest run of name
    /// characters that ends at a word boundary. Without one, this returns false
    /// so the caller skips the <c>?</c>. Only reached in expression context — in
    /// body prose a <c>?</c> is plain text.
    /// </summary>
    private bool TryScanHookRef(int startPos, int startLine, int startCol)
    {
      int nameStart = _pos + 1;
      int end = nameStart;
      while (end < _src.Length && NameLetters.IsAny(_src[end])) end++;
      while (end > nameStart && NameLetters.IsWord(_src[end - 1]) == (end < _src.Length && NameLetters.IsWord(_src[end]))) end--;
      if (end == nameStart) return false;
      string name = _src.Substring(nameStart, end - nameStart);
      AdvanceN(end - _pos);
      Emit(TokenType.HookRef, name, startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Tries to consume the <c>2bind</c> two-way bind operator (precedence 6).
    /// Required because <c>2bind</c> begins with a digit and would otherwise
    /// tokenize as <c>NumberLiteral("2") + Identifier("bind")</c>. Matches only
    /// when <c>2bind</c>, in any letter case, isn't followed by another
    /// identifier-continuation char.
    /// </summary>
    private bool TryScanTwoBind(int startPos, int startLine, int startCol)
    {
      if (!IsAt(_pos, "2bind")) return false;
      int after = _pos + 5;
      if (after < _src.Length && IsIdContinue(_src[after])) return false;
      AdvanceN(5);
      Emit(TokenType.Operator, "2bind", startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Tries to consume a symbolic operator. Two-character forms
    /// (<c>&lt;=</c>, <c>&gt;=</c>, <c>==</c>, <c>!=</c>) are checked before
    /// the single-character set (<c>+ - * / % &lt; &gt; =</c>) so the longer
    /// match wins. Returns false (without consuming) on any other character so
    /// the caller can advance and continue scanning.
    /// </summary>
    private bool TryScanSymbolOperator(int startPos, int startLine, int startCol)
    {
      if (_pos + 1 < _src.Length)
      {
        string two = _src.Substring(_pos, 2);
        if (two == "<=" || two == ">=" || two == "==" || two == "!=")
        {
          AdvanceN(2);
          Emit(TokenType.Operator, two, startPos, startLine, startCol);
          return true;
        }
        // Reference Harlowe catches reversed forms with a precise hint, as an
        // error token. See the `incorrectOperator` pattern in ts/markup/patterns.ts.
        if (two == "=<" || two == "=>")
        {
          AdvanceN(2);
          Emit(TokenType.Error, two == "=<" ? "use '<=' instead of '=<'" : "use '>=' instead of '=>'",
            startPos, startLine, startCol);
          return true;
        }
      }

      // Reference's spread is `\.\.\.(?!\.)`, so `....` starts with a stray dot.
      if (_pos + 2 < _src.Length && _src[_pos] == '.' && _src[_pos + 1] == '.' && _src[_pos + 2] == '.'
          && (_pos + 3 >= _src.Length || _src[_pos + 3] != '.'))
      {
        AdvanceN(3);
        Emit(TokenType.Operator, "...", startPos, startLine, startCol);
        return true;
      }

      char c = _src[_pos];
      switch (c)
      {
        case '+': case '*': case '/': case '%':
        case '<': case '>':
          Advance();
          Emit(TokenType.Operator, c.ToString(), startPos, startLine, startCol);
          return true;
        case '=':
          // Bare `=` is the documented Harlowe shorthand for `to` — reference
          // ts/markup/patterns.ts defines the `to` pattern as
          // `either('to'+wb, '=')`, so `(set: $x = 5)` is identical to
          // `(set: $x to 5)`. The two-char forms `==`, `<=`, `>=` are
          // handled above and don't reach here.
          Advance();
          Emit(TokenType.Operator, "to", startPos, startLine, startCol);
          return true;
        case '-':
          // `--` is the comment marker; reference's rule order puts `comment`
          // ahead of both `subtraction` and the `-type` typeSignature, so
          // `5--3` is 5 with a commented-out 3, never 5 - (-3). A spaced
          // `- -3` still reaches the operator arm below.
          // COMMENT-MARKUP GUARD 2 of 3 (see guard 1 in ScanBody). Suppressed
          // under Harlowe 3, where the two hyphens fall through to the
          // operator arm as subtraction-then-negation and `5--3` is 8.
          if (_profile.CommentMarkup && Peek(1) == '-')
          {
            AdvanceN(2);
            Emit(TokenType.Comment, "--", startPos, startLine, startCol);
            return true;
          }
          if (TryScanTypeSuffix(startPos, startLine, startCol)) return true;
          Advance();
          Emit(TokenType.Operator, "-", startPos, startLine, startCol);
          return true;
      }

      return false;
    }

    /// <summary>
    /// Tries to consume an ordinal accessor of the form <c>\d+(st|nd|rd|th)</c>
    /// optionally followed by <c>last</c> (e.g. <c>1st</c>, <c>2nd</c>,
    /// <c>2ndlast</c>), or a range of two such positions joined by <c>to</c>
    /// (<c>1stto3rd</c>, <c>2ndlasttolast</c>), in any letter case, as
    /// <see cref="Ordinals"/> reads them. Required because ordinals begin with
    /// a digit and would otherwise tokenize as
    /// <see cref="TokenType.NumberLiteral"/> followed by a separate identifier.
    /// Matches only when the full text is not followed by another
    /// identifier-continuation char, so <c>1stnope</c> falls through to the
    /// number-literal path. A letter-led name (<c>last</c>,
    /// <c>lastto1st</c>) is a whole word already, so it tokenizes as a normal
    /// <see cref="TokenType.Identifier"/> through
    /// <see cref="ScanIdentifierOrKeyword"/>.
    /// </summary>
    private bool TryScanOrdinal(int startPos, int startLine, int startCol)
    {
      int length = Ordinals.RangeLength(_src, _pos);
      if (length == 0) length = Ordinals.OrdinalLength(_src, _pos);
      if (length == 0) return false;
      int end = _pos + length;
      if (end < _src.Length && IsIdContinue(_src[end])) return false;
      string text = _src.Substring(_pos, length);
      AdvanceN(length);
      Emit(TokenType.Identifier, text, startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Tries to consume the <c>-type</c> TypedVar suffix (precedence 14). Returns
    /// true when <c>-</c> is immediately followed by the literal word <c>type</c>
    /// (no intervening whitespace; <c>type</c> not followed by an identifier
    /// continuation char). Emits one fused <see cref="TokenType.Operator"/> token
    /// with value <c>"-type"</c>. On no match, returns false so the caller emits
    /// <c>-</c> as binary subtraction or unary minus.
    /// </summary>
    private bool TryScanTypeSuffix(int startPos, int startLine, int startCol)
    {
      if (!IsAt(_pos + 1, "type")) return false;
      int after = _pos + 5;
      if (after < _src.Length && IsIdContinue(_src[after])) return false;
      AdvanceN(5);
      Emit(TokenType.Operator, "-type", startPos, startLine, startCol);
      return true;
    }

    /// <summary>
    /// Consumes a run of plain prose. Always advances past at least the
    /// current character (which the caller has already determined doesn't
    /// start any markup) and then keeps appending until the next character
    /// that <see cref="IsBodySpecial"/> recognises. Adjacent <c>Text</c>
    /// tokens may result when a markup attempt fails (e.g. <c>(</c> not
    /// followed by a macro name); the parser is expected to merge them.
    /// </summary>
    private void ScanText(int startPos, int startLine, int startCol)
    {
      var sb = new StringBuilder();
      sb.Append(_src[_pos]);
      Advance();

      while (_pos < _src.Length)
      {
        char c = _src[_pos];
        if (IsBodySpecial(c)) break;
        if (c == '\\' && Peek(1) == '\n') break;
        // A scheme://… URL mid-prose is swallowed whole so its slashes don't
        // pair into italics (the boundary case is handled by ScanBody before
        // ScanText runs; this catches a URL after some leading prose).
        int urlLen = MatchUrlLength(_pos);
        if (urlLen > 0) { sb.Append(_src, _pos, urlLen); AdvanceN(urlLen); continue; }
        // A doubled '' / // begins inline formatting markup; stop the prose run
        // so the next dispatch emits a FormatDelimiter. Single ' and / stay
        // prose (apostrophes, slashes), so this can't fragment ordinary text —
        // only a real delimiter breaks the run.
        if (IsFormatDelimiterStart(_pos)) break;
        // A doubled -- begins comment markup (single '-' stays prose), so the
        // next dispatch emits a Comment token.
        // COMMENT-MARKUP GUARD 3 of 3 (see guard 1 in ScanBody). Under
        // Harlowe 3 the run must NOT break here — breaking without guard 1
        // would re-dispatch onto a '-' that no longer emits a Comment,
        // fragmenting one prose run into several and making the em-dash's
        // meaning depend on its position in the line.
        if (_profile.CommentMarkup && c == '-' && Peek(1) == '-') break;
        sb.Append(c);
        Advance();
      }

      Emit(TokenType.Text, sb.ToString(), startPos, startLine, startCol);
    }

    /// <summary>
    /// Returns true if <paramref name="c"/> could start a body-mode markup
    /// construct and should therefore terminate a <see cref="ScanText"/> run.
    /// Note this is a coarse filter: a true result only means "stop here and
    /// re-dispatch" — the dispatcher may still fall back to text if the
    /// markup attempt fails.
    /// </summary>
    private static bool IsBodySpecial(char c)
    {
      switch (c)
      {
        case '(': case '[': case ']': case '<': case '|': case '$': case '_': case '\n':
        case '{': case '}': case '*': case '`':
          return true;
        default:
          return false;
      }
    }

    /// <summary>
    /// True if <paramref name="c"/> goes on with the identifier before it.
    /// </summary>
    private static bool IsIdContinue(char c) => NameLetters.IsStrict(c);

    /// <summary>
    /// ASCII digit test (<c>'0'</c>–<c>'9'</c>) for number-literal and ordinal
    /// scanning. Deliberately narrower than <see cref="char.IsDigit(char)"/>,
    /// which also matches non-ASCII decimal digits (Arabic-Indic U+0660–0669,
    /// fullwidth U+FF10–FF19, Devanagari, …). Harlowe's number grammar is
    /// ASCII-only (the <c>\d</c> in reference's <c>ts/markup/patterns.ts</c>),
    /// and the parser reads a <see cref="TokenType.NumberLiteral"/> it can't
    /// parse as a value too large for a double, so a non-ASCII digit reaching
    /// one would silently become Infinity. With this gate the digit falls
    /// through to identifier/text handling instead.
    /// </summary>
    private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

    /// <summary>
    /// ASCII-alpha test used for the HTML tag-name lead. WHATWG HTML restricts
    /// element names to ASCII letters; <see cref="char.IsLetter(char)"/> would
    /// also match Unicode letter categories and let non-HTML prose get scooped
    /// up as a single HtmlTag token.
    /// </summary>
    private static bool IsAsciiAlpha(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    /// <summary>
    /// Returns the character at <c>_pos + offset</c>, or <c>'\0'</c> if that
    /// position is past end-of-input. Does not advance the cursor.
    /// </summary>
    private char Peek(int offset = 0)
    {
      int i = _pos + offset;
      return i < _src.Length ? _src[i] : '\0';
    }

    /// <summary>
    /// Consumes one character. Increments line and resets column on a newline,
    /// otherwise increments the column. Caller must guarantee <c>_pos</c> is
    /// in range.
    /// </summary>
    private void Advance()
    {
      char c = _src[_pos];
      _pos++;
      if (c == '\n') { _line++; _col = 1; }
      else { _col++; }
    }

    /// <summary>
    /// Consumes <paramref name="n"/> characters, preserving line/column
    /// tracking by routing through <see cref="Advance"/>.
    /// </summary>
    private void AdvanceN(int n)
    {
      for (int i = 0; i < n; i++) Advance();
    }

    /// <summary>
    /// Returns true if the source from the current position starts with
    /// <paramref name="s"/>. Does not advance the cursor and is safe near
    /// end-of-input.
    /// </summary>
    private bool MatchString(string s) => MatchStringAt(_pos, s);

    /// <summary>
    /// Returns true if the source starting at <paramref name="pos"/> begins with
    /// <paramref name="s"/>. Position-explicit variant of <see cref="MatchString"/>
    /// for lookahead that doesn't start at the cursor (e.g. URL-scheme probing).
    /// Does not advance the cursor and is safe near end-of-input.
    /// </summary>
    private bool MatchStringAt(int pos, string s)
    {
      if (pos + s.Length > _src.Length) return false;
      for (int i = 0; i < s.Length; i++)
        if (_src[pos + i] != s[i]) return false;
      return true;
    }

    /// <summary>
    /// Appends a token to the output list. The position arguments are the
    /// start of the token, captured before any consumption — not the current
    /// cursor — so error messages point at the token's first character.
    /// </summary>
    private void Emit(TokenType type, string value, int pos, int line, int col)
    {
      _tokens.Add(new Token(type, value, pos, line, col));
    }

    /// <summary>
    /// One entry on the mode stack. <c>Mode</c> is the lexer state;
    /// <c>ParenDepth</c> counts unmatched grouping <c>(</c>s inside an
    /// Expression frame so a closing <c>)</c> can be disambiguated as
    /// <see cref="TokenType.ParenClose"/> (depth &gt; 0) vs
    /// <see cref="TokenType.MacroClose"/> (depth == 0, pop the frame).
    /// </summary>
    private class Frame
    {
      public TokenizerMode Mode;
      public int ParenDepth;

      /// <summary>For an Expression frame, the index of its <see cref="TokenType.MacroOpen"/>.</summary>
      public int Opener;

      /// <summary>For a code hook's Body frame, the index of its <c>[</c> token. -1 for every other frame.</summary>
      public int CodeHookOpener = -1;

      /// <summary>The markup fronts to go back to when this code hook closes.</summary>
      public MarkupFronts OuterFronts;
    }
  }

  /// <summary>
  /// Internal lexer state. Body mode emits prose/markup tokens; Expression
  /// mode emits literals/operators/etc. and is entered between a macro's
  /// opening colon and matching close paren.
  /// </summary>
  internal enum TokenizerMode
  {
    Body,
    Expression
  }
}
