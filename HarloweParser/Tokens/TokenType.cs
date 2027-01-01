namespace Harlowe.Tokens
{
  /// <summary>
  /// Categorises a single lexical unit produced by <see cref="HarloweTokenizer"/>.
  /// Some token types only appear inside passage-body context (markup like
  /// <see cref="HookOpen"/>, <see cref="LinkOpen"/>); others only appear inside
  /// expression context — the area between a macro's opening colon and its
  /// closing paren — where the tokenizer is reading values rather than prose
  /// (<see cref="StringLiteral"/>, <see cref="Operator"/>, etc.).
  /// </summary>
  public enum TokenType
  {
    /// <summary>Literal prose between markup. Body context only.</summary>
    Text,

    /// <summary>A line break in passage prose. Harlowe treats blank lines as paragraph breaks at render time.</summary>
    Newline,

    /// <summary>A story-scoped variable reference, e.g. <c>$hp</c>. The Value omits the leading <c>$</c>.</summary>
    Variable,

    /// <summary>A passage-scoped (temporary) variable, e.g. <c>_loop</c>. The Value omits the leading <c>_</c>.</summary>
    TempVariable,

    /// <summary>The opening of a macro call: <c>(name:</c>. The Value holds the macro name. Pushes the tokenizer into expression mode.</summary>
    MacroOpen,

    /// <summary>The closing <c>)</c> of a macro call. Pops the tokenizer back to its prior mode.</summary>
    MacroClose,

    /// <summary>The opening <c>[</c> of a hook (a bracketed content region).</summary>
    HookOpen,

    /// <summary>The closing <c>]</c> of a hook.</summary>
    HookClose,

    /// <summary>
    /// An unclosed hook opener, <c>[=</c> with any number of <c>=</c>
    /// (reference's <c>unclosedHook</c>): the hook holds everything after it in
    /// the enclosing hook or passage. The Value holds the marker as written.
    /// </summary>
    HookOpenUnclosed,

    /// <summary>A left-anchored hook name: <c>&lt;name|</c>. The name attaches to the hook on its left.</summary>
    HookNameLeft,

    /// <summary>A right-anchored hook name: <c>|name&gt;</c>. The name attaches to the hook on its right.</summary>
    HookNameRight,

    /// <summary>A hook reference used as a value inside an expression: <c>?name</c>. The Value omits the leading <c>?</c>. Distinct from the <see cref="HookNameLeft"/>/<see cref="HookNameRight"/> hook <em>declarations</em> in body markup.</summary>
    HookRef,

    /// <summary>The <c>[[</c> that opens a Twine link.</summary>
    LinkOpen,

    /// <summary>The <c>]]</c> that closes a Twine link.</summary>
    LinkClose,

    /// <summary>The <c>-&gt;</c> separator in <c>[[text-&gt;target]]</c>.</summary>
    LinkArrowRight,

    /// <summary>The <c>&lt;-</c> separator in <c>[[target&lt;-text]]</c>.</summary>
    LinkArrowLeft,

    /// <summary>A quoted string inside a macro argument list.</summary>
    StringLiteral,

    /// <summary>A numeric literal inside a macro argument list.</summary>
    NumberLiteral,

    /// <summary>The keywords <c>true</c> or <c>false</c> inside an expression.</summary>
    BoolLiteral,

    /// <summary>
    /// A colour literal inside an expression: a built-in name (<c>red</c>,
    /// <c>navy</c> — reference's <c>colour</c> hue-name list in
    /// <c>ts/markup/patterns.ts</c>) or a hex form (<c>#a4e</c>/<c>#691212</c>).
    /// Value is the raw lexeme, preserved for round-trip printing.
    /// </summary>
    ColourLiteral,

    /// <summary>
    /// A datatype name inside an expression: <c>num</c>, <c>string</c>,
    /// <c>even</c>, <c>empty</c>, … (reference's <c>datatype</c> rule in
    /// <c>ts/markup/patterns.ts</c>, which "MUST line up with every type in
    /// datatypes.ts"). Value is the raw lexeme, preserved for round-trip
    /// printing; the runtime canonicalises the long spellings
    /// (<c>number</c>→<c>num</c>). Matched case-insensitively and whole-word,
    /// and — like every keyword — outranked by property-name position, so
    /// <c>$dm's num</c> still reads <c>num</c> as a data key.
    /// </summary>
    DatatypeLiteral,

    /// <summary>An identifier inside an expression — typically a value-returning macro name or keyword.</summary>
    Identifier,

    /// <summary>An operator inside an expression: <c>+</c>, <c>-</c>, <c>is</c>, <c>to</c>, <c>and</c>, etc.</summary>
    Operator,

    /// <summary>The <c>,</c> that separates macro arguments or collection items.</summary>
    Comma,

    /// <summary>An expression-context <c>(</c> used for grouping (not a macro opener).</summary>
    ParenOpen,

    /// <summary>An expression-context <c>)</c> matching a <see cref="ParenOpen"/>.</summary>
    ParenClose,

    /// <summary>An expression-context <c>[</c> used inside collection or indexer syntax.</summary>
    BracketOpen,

    /// <summary>An expression-context <c>]</c> matching a <see cref="BracketOpen"/>.</summary>
    BracketClose,

    /// <summary>A raw HTML tag in passage body — passed through verbatim because Harlowe permits inline HTML.</summary>
    HtmlTag,

    /// <summary>
    /// An inline text-formatting delimiter in passage body: <c>''</c>, <c>//</c>,
    /// <c>~~</c>, <c>^^</c>, <c>*</c> or <c>**</c>. The Value is the literal
    /// delimiter. The tokenizer records each pair in <see cref="Token.Partner"/>,
    /// the body parser folds pairs into a <see cref="Ast.Body.FormatNode"/>, and
    /// a delimiter with no partner is literal text.
    /// </summary>
    FormatDelimiter,

    /// <summary>
    /// A whole <c>`…`</c> span (reference's folded <c>verbatim</c> token). The
    /// Value holds the source including both runs of graves. Everything inside
    /// is literal text, and an opener with no closer stays a plain
    /// <see cref="Text"/> token.
    /// </summary>
    Verbatim,

    /// <summary>
    /// A line of three or more hyphens (reference's <c>hr</c>). The Value holds
    /// the line as written, including the line break it consumes.
    /// </summary>
    HorizontalRule,

    /// <summary>
    /// A list item's marker at the start of a line: <c>*</c>s (reference's
    /// <c>bulleted</c>) or <c>0.</c>s (<c>numbered</c>), then whitespace. The
    /// Value holds the marker as written, whitespace on both sides included.
    /// </summary>
    ListMarker,

    /// <summary>
    /// A heading's one to six <c>#</c>s at the start of a line (reference's
    /// <c>heading</c>). The Value holds them as written, with the whitespace on
    /// both sides.
    /// </summary>
    HeadingMarker,

    /// <summary>
    /// A line with only an alignment arrow on it, such as <c>==&gt;</c>
    /// (reference's <c>align</c>). The Value holds the line as written,
    /// including the line break it consumes.
    /// </summary>
    Aligner,

    /// <summary>
    /// A line that starts a column, such as <c>=|=</c>, or ends a row of them,
    /// <c>|==|</c> (reference's <c>column</c>). The Value holds the line as
    /// written, including the line break it consumes.
    /// </summary>
    ColumnMarker,

    /// <summary>
    /// A line break with a backslash on either side or both, which joins the two
    /// lines (reference's <c>escapedLine</c>).
    /// </summary>
    EscapedLine,

    /// <summary>
    /// The <c>--</c> comment marker (reference's <c>comment</c> pattern in
    /// <c>ts/markup/patterns.ts</c>, Harlowe 4.0). Emitted in both body and
    /// expression modes; the parsers implement its "eliminate the next
    /// fully-wrapped token" semantics (reference's renderer skip and
    /// <c>runner.ts</c> slice-out). In expression mode it outranks the
    /// <c>-</c> operator and the <c>-type</c> suffix, matching reference's
    /// rule order. Suppressed inside <c>[[…]]</c> links, whose interior is a
    /// plain text run.
    /// </summary>
    Comment,

    /// <summary>
    /// A whole <c>&lt;!-- … --&gt;</c> HTML comment, consumed as one token
    /// (reference's <c>htmlCommentFront</c>/<c>htmlCommentBack</c> fold). The
    /// Value holds the full source including delimiters. Body mode only —
    /// reference documents that HTML comments cannot be used inside macro
    /// calls. Renders as nothing (reference's <c>htmlComment</c> renderer
    /// case is an empty <c>break</c>). An unterminated <c>&lt;!--</c> is not
    /// a comment and stays prose.
    /// </summary>
    HtmlComment,

    /// <summary>
    /// The <c>{</c> that opens a span of collapsing whitespace (reference's
    /// <c>collapsedFront</c>). The body parser pairs it with a
    /// <see cref="CollapseClose"/>; an unmatched one degrades to literal text.
    /// </summary>
    CollapseOpen,

    /// <summary>The <c>}</c> that closes a collapsing span (reference's <c>collapsedBack</c>). Literal text when nothing is open.</summary>
    CollapseClose,

    /// <summary>
    /// An unclosed collapsing marker, <c>{=</c> with any number of <c>=</c>
    /// (reference's <c>unclosedCollapsed</c>): everything after it in the
    /// enclosing hook or passage collapses. The Value holds the marker as
    /// written.
    /// </summary>
    CollapseUnclosed,

    /// <summary>
    /// A lex-time authoring mistake inside an expression — a common wrong
    /// operator spelling (<c>gt</c>, <c>=&gt;</c>, <c>or a</c>, …, reference's
    /// <c>incorrectOperator</c> rule in <c>ts/markup/patterns.ts</c>, which
    /// likewise lexes to an <c>error</c> token) or a malformed hex colour. The
    /// Value is the corrective message. The expression parser raises it when it
    /// reaches the token, so the error stays in place of the one macro that
    /// contains it and the rest of the passage still parses.
    /// </summary>
    Error,

    /// <summary>Sentinel emitted once the input is exhausted.</summary>
    EndOfFile
  }
}
