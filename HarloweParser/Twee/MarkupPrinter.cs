using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Harlowe.Ast.Body;
using Harlowe.Ast.Expression;
using Harlowe.Parsing;
using Harlowe.Runtime;

namespace Harlowe.Twee
{
  /// <summary>
  /// Walks a body or expression AST and emits Harlowe markup text. Used by
  /// <see cref="TweeWriter"/> to canonicalize dirty passages on save;
  /// also useful as a debugging aid for inspecting an AST in source form.
  ///
  /// <para><b>Round-trip property.</b> For any AST produced by
  /// <see cref="HarloweBodyParser"/> /
  /// <see cref="HarloweExpressionParser"/>, the output
  /// of this printer parses back to an equivalent AST. The output is
  /// canonical (no insignificant whitespace, no original formatting), not
  /// byte-identical to the source — that's what
  /// <see cref="HarlowePassage.RawBody"/> is for.</para>
  ///
  /// <para><b>Operator parenthesization.</b> Driven by the same precedence
  /// tables the parser uses (lower order = tighter binding; left-associative).
  /// Parens go around a child <see cref="BinaryOpNode"/> when its order is
  /// looser than the parent — strictly looser on the left, equal-or-looser on
  /// the right (because left-associativity already groups equal-precedence
  /// runs leftward). Around a <see cref="BinaryOpNode"/> operand of a
  /// <see cref="UnaryOpNode"/>, parens go on equal-or-looser order.</para>
  ///
  /// <para><b>String literals.</b> Always double-quoted; the tokenizer
  /// decodes the JS-spec escape set (<c>\n</c>/<c>\r</c>/<c>\t</c>/<c>\\</c>/
  /// <c>\"</c>/etc.) so the printer can re-encode any value round-trippably
  /// without picking a delimiter per string. <see cref="AppendStringLiteral"/>
  /// escapes <c>\</c>, <c>"</c>, and the control characters that can't sit
  /// raw inside a double-quoted string.</para>
  /// </summary>
  public class MarkupPrinter : IBodyVisitor, IExpressionVisitor
  {
    /// <summary>
    /// Binary operator → precedence order. Mirrors
    /// <c>HarloweExpressionParser.BinaryOps</c>; kept here as a private copy
    /// so the parser doesn't need to expose its internals. Lower order =
    /// tighter binding.
    /// </summary>
    private static readonly Dictionary<string, int> BinaryOps = new Dictionary<string, int>
    {
      { "to", 16 }, { "into", 16 },
      { "where", 15 }, { "when", 15 }, { "via", 15 }, { "making", 15 }, { "each", 15 },
      { "-type", 14 },
      { "and", 13 }, { "or", 13 },
      { "is", 12 }, { "is not", 12 },
      { "contains", 11 }, { "does not contain", 11 }, { "is in", 11 }, { "is not in", 11 },
      { "is a", 10 }, { "is not a", 10 }, { "matches", 10 }, { "does not match", 10 },
      { "<", 9 }, { "<=", 9 }, { ">=", 9 }, { ">", 9 },
      { "+", 8 }, { "-", 8 },
      { "*", 7 }, { "/", 7 }, { "%", 7 },
      { "of", 4 },
      { "'s", 3 },
    };

    private static readonly Dictionary<string, int> UnaryPrefixOps = new Dictionary<string, int>
    {
      { "...", 6 }, { "bind", 6 }, { "2bind", 6 },
      { "not", 5 }, { "+", 5 }, { "-", 5 },
      { "its", 3 },
    };

    private StringBuilder _sb;

    /// <summary>
    /// Print a full passage body. Walks every child of
    /// <paramref name="body"/> in order; a <c>null</c> input yields an empty
    /// string for symmetry with the renderer.
    /// </summary>
    public string Print(PassageBody body)
    {
      _sb = new StringBuilder();
      if (body?.Children != null)
        foreach (var child in body.Children) child.Accept(this);
      return _sb.ToString();
    }

    /// <summary>Print a single body node (e.g. a hook or macro in isolation).</summary>
    public string Print(IBodyNode node)
    {
      _sb = new StringBuilder();
      node?.Accept(this);
      return _sb.ToString();
    }

    /// <summary>Print a single expression node — useful for diagnostics and tests.</summary>
    public string Print(IExpressionNode node)
    {
      _sb = new StringBuilder();
      node?.Accept(this);
      return _sb.ToString();
    }

    // ----- IBodyVisitor -----

    public void Visit(TextNode node) => _sb.Append(node.Content);

    public void Visit(NewlineNode node) => _sb.Append('\n');

    public void Visit(VariableNode node)
    {
      _sb.Append(node.IsTemporary ? '_' : '$');
      _sb.Append(node.Name);
    }

    public void Visit(Ast.Body.HtmlNode node) => _sb.Append(node.RawHtml);

    /// <summary>
    /// Emits the captured <see cref="ParseErrorNode.OriginalSource"/> if the
    /// loader populated it — that lets a programmatically constructed
    /// parse-error passage round-trip even when its carrying
    /// <see cref="HarlowePassage.RawBody"/> is null. Otherwise emits nothing
    /// (per-node body-parser recovery has no source text to fall back on) so
    /// the writer doesn't smuggle a synthetic error message back into the
    /// document.
    /// </summary>
    public void Visit(ParseErrorNode node)
    {
      if (!string.IsNullOrEmpty(node.OriginalSource))
        _sb.Append(node.OriginalSource);
    }

    /// <summary>
    /// Emits the comment's captured source verbatim (<c>--</c> marker plus
    /// the eliminated construct, or a whole <c>&lt;!-- … --&gt;</c>) so an
    /// author's notes survive re-canonicalization. A hand-built node with no
    /// source emits nothing — a comment is semantically invisible, so
    /// there's nothing to reconstruct.
    /// </summary>
    public void Visit(Ast.Body.CommentNode node)
    {
      if (!string.IsNullOrEmpty(node.OriginalSource))
        _sb.Append(node.OriginalSource);
    }

    /// <summary>
    /// Emits the canonical link form. <c>[[name]]</c> when <c>Text == Target</c>
    /// or there's no <c>Text</c>; otherwise <c>[[text-&gt;target]]</c>, which
    /// keeps an empty label empty. The <c>&lt;-</c> form is never emitted —
    /// the parser folds both arrow directions into the same AST shape so the
    /// canonical output picks one direction.
    /// </summary>
    public void Visit(LinkNode node)
    {
      _sb.Append("[[");
      if (node.Text == node.Target || node.Text == null)
      {
        _sb.Append(node.Target ?? string.Empty);
      }
      else
      {
        _sb.Append(node.Text);
        _sb.Append("->");
        _sb.Append(node.Target);
      }
      _sb.Append("]]");
    }

    /// <summary>
    /// Emits a hook with its anchor in the canonical position:
    /// <c>|name&gt;[content]</c> for right-anchored, <c>[content]&lt;name|</c>
    /// for left-anchored, <c>[content]</c> for anonymous. A hidden hook writes
    /// its name with a parenthesis in place of the arrow.
    /// </summary>
    public void Visit(HookNode node)
    {
      if (node.Anchor == HookAnchor.Right)
      {
        _sb.Append('|').Append(node.Name).Append(node.IsHidden ? ')' : '>');
      }
      _sb.Append(node.UnclosedMarker ?? "[");
      if (node.Children != null)
        foreach (var child in node.Children) child.Accept(this);
      if (node.UnclosedMarker != null) return;
      _sb.Append(']');
      if (node.Anchor == HookAnchor.Left)
      {
        _sb.Append(node.IsHidden ? '(' : '<').Append(node.Name).Append('|');
      }
    }

    /// <summary>
    /// Emits an inline-formatted span back to its canonical markup —
    /// <c>''…''</c> for bold, <c>//…//</c> for italic — so a dirty passage
    /// round-trips through the same delimiters the parser folded.
    /// </summary>
    public void Visit(FormatNode node)
    {
      string delim = Ast.Body.InlineFormats.Delimiter(node.Format);
      _sb.Append(delim);
      if (node.Children != null)
        foreach (var child in node.Children) child.Accept(this);
      _sb.Append(delim);
    }

    /// <summary>
    /// Emits a collapsing span as it was written: <c>{…}</c> for a matched
    /// pair, or the unclosed marker (<c>{=</c>, <c>{==</c>, …) with no closer.
    /// </summary>
    public void Visit(CollapsedNode node)
    {
      _sb.Append(node.UnclosedMarker ?? "{");
      if (node.Children != null)
        foreach (var child in node.Children) child.Accept(this);
      if (node.UnclosedMarker == null) _sb.Append('}');
    }

    public void Visit(VerbatimNode node) => _sb.Append(node.Delimiter).Append(node.Text).Append(node.Delimiter);

    /// <summary>
    /// Emits each item's marker as written, its content, and the line break
    /// that ended it. A hand-built item with no marker gets the plain one for
    /// its depth. An item that doesn't end its line is followed by the next
    /// marker on the same line, which is how <c>* * a</c> reads back.
    /// </summary>
    public void Visit(ListNode node)
    {
      if (node.Items == null) return;
      foreach (var item in node.Items)
      {
        if (item == null) continue;
        if (item.Marker != null) _sb.Append(item.Marker);
        else
        {
          for (int i = 0; i < System.Math.Max(1, item.Depth); i++) _sb.Append(node.Ordered ? "0." : "*");
          _sb.Append(' ');
        }
        if (item.Children != null)
          foreach (var child in item.Children) child.Accept(this);
        if (item.EndsLine) _sb.Append('\n');
      }
    }

    /// <summary>Emits the heading's marker as written, or <c>#</c>s and a space for a hand-built one, its content, and the line break that ended it.</summary>
    public void Visit(HeadingNode node)
    {
      if (node.Marker != null) _sb.Append(node.Marker);
      else _sb.Append('#', System.Math.Min(6, System.Math.Max(1, node.Level))).Append(' ');
      if (node.Children != null)
        foreach (var child in node.Children) child.Accept(this);
      if (node.EndsLine) _sb.Append('\n');
    }

    /// <summary>Emits the arrow's line as written, then what it aligns.</summary>
    public void Visit(AlignNode node)
    {
      EmitLine(node.Marker ?? node.Arrow ?? "==>");
      if (node.Children != null)
        foreach (var child in node.Children) child.Accept(this);
    }

    /// <summary>Emits each column's line as written, then what's in it.</summary>
    public void Visit(ColumnsNode node)
    {
      if (node.Columns == null) return;
      foreach (var column in node.Columns)
      {
        if (column == null) continue;
        EmitLine(column.Marker ?? column.Arrow ?? "=|=");
        if (column.Children != null)
          foreach (var child in column.Children) child.Accept(this);
      }
    }

    private void EmitLine(string line)
    {
      _sb.Append(line);
      if (!line.EndsWith("\n", System.StringComparison.Ordinal)) _sb.Append('\n');
    }

    /// <summary>
    /// Emits the rule as written. A rule always ends its line, so a last-line
    /// rule gains a line break here: it's harmless at the end of a passage, and
    /// stops anything appended after it from turning the rule into prose.
    /// </summary>
    public void Visit(HorizontalRuleNode node)
    {
      EmitLine(node.OriginalSource ?? "---\n");
    }

    /// <summary>
    /// Emits a body-position macro: <c>(name: args)</c>, immediately followed
    /// by an attached hook (no whitespace) when present. The body parser's
    /// whitespace-skipping lookahead means the spacing here is purely
    /// canonical — the original may have had any amount of whitespace before
    /// the hook.
    /// </summary>
    public void Visit(MacroNode node)
    {
      EmitMacroCall(node.Name, node.Arguments);
      EmitAttachedHook(node.HookGap, node.AttachedHook);
    }

    /// <summary>Emits <c>$var</c>, the whitespace written after it, and its hook.</summary>
    public void Visit(ChangerChainNode node)
    {
      node.Expression.Accept((IExpressionVisitor)this);
      EmitAttachedHook(node.HookGap, node.AttachedHook);
    }

    /// <summary>The whitespace is kept because it renders unless the expression turns out to be a changer.</summary>
    private void EmitAttachedHook(string gap, HookNode hook)
    {
      if (hook == null) return;
      _sb.Append(gap);
      hook.Accept(this);
    }

    // ----- IExpressionVisitor -----

    public void Visit(LiteralNode node)
    {
      switch (node.Kind)
      {
        case LiteralKind.Number:
          // Round-trip precision (shared with value display) so a dirty
          // passage's numeric literals reserialize without truncation; the
          // tokenizer accepts the exponent forms this can emit.
          _sb.Append(HarloweValue.FormatNumber((double)node.Value));
          break;
        case LiteralKind.String:
          AppendStringLiteral((string)node.Value);
          break;
        case LiteralKind.Bool:
          _sb.Append((bool)node.Value ? "true" : "false");
          break;
        case LiteralKind.Colour:
        case LiteralKind.Datatype:
          // The raw lexeme ("red", "#a4e", "number"), preserved by the parser
          // so the author's spelling round-trips verbatim.
          _sb.Append((string)node.Value);
          break;
      }
    }

    /// <summary>An implicit <c>it</c>, the left side of <c>(print: &lt; 4)</c>, prints as nothing, and a bracketed one keeps its brackets.</summary>
    public void Visit(IdentifierNode node)
    {
      if (node.Implicit) return;
      if (node.Grouped) _sb.Append('(').Append(node.Name).Append(')');
      else _sb.Append(node.Name);
    }

    public void Visit(VariableRefNode node)
    {
      _sb.Append(node.IsTemporary ? '_' : '$');
      _sb.Append(node.Name);
    }

    /// <summary>
    /// Emits <c>Left OP Right</c> with precedence-driven parens around the
    /// children when needed. <c>'s</c> is the only operator that is
    /// close-bound on the left (no leading space); every other operator —
    /// including the word-operators <c>of</c>, <c>is</c>, etc. — gets a
    /// single space on each side.
    ///
    /// <para>The operator is printed from
    /// <see cref="BinaryOpNode.SourceOperator"/> when the author's spelling
    /// differed from the canonical one, so <c>is an array</c> doesn't come back
    /// as <c>is a array</c>. Precedence still keys off the canonical
    /// <see cref="BinaryOpNode.Operator"/>, since spelling can't change
    /// binding.</para>
    /// </summary>
    public void Visit(BinaryOpNode node)
    {
      // `a + b + c` parses with a left side as deep as the chain is long, so
      // the left side is printed in a loop while it needs no parentheses:
      // recursing once per operator overflowed the stack. One in parentheses
      // recurses, and the parser caps how deeply source parentheses nest.
      var spine = new List<BinaryOpNode> { node };
      var bottom = node;
      while (bottom.Left is BinaryOpNode left
             && !BinaryChildNeedsParens(left, bottom.Operator, BinaryOps[bottom.Operator], isRight: false)
             && !KeepsItsParens(left, bottom.Operator))
      {
        spine.Add(left);
        bottom = left;
      }
      EmitBinaryChild(bottom.Left, bottom.Operator, BinaryOps[bottom.Operator], isRight: false);
      for (int i = spine.Count - 1; i >= 0; i--)
      {
        var op = spine[i];
        if (op.Operator == "'s")
        {
          _sb.Append("'s ");
        }
        else if (op.Operator == "-type")
        {
          // Written straight after the type: `num-type _a`.
          _sb.Append("-type ");
        }
        else if (i == spine.Count - 1 && IsImplicitIt(bottom.Left))
        {
          // Nothing on the left to space the operator from: `(print: < 4)`.
          _sb.Append(op.SourceOperator ?? op.Operator).Append(' ');
        }
        else
        {
          _sb.Append(' ').Append(op.SourceOperator ?? op.Operator).Append(' ');
        }
        EmitBinaryChild(op.Right, op.Operator, BinaryOps[op.Operator], isRight: true);
      }
    }

    /// <summary>
    /// Emits <c>OP operand</c>. Sign and spread operators (<c>+</c>,
    /// <c>-</c>, <c>...</c>) are close-bound to the operand; word operators
    /// (<c>not</c>, <c>its</c>, <c>bind</c>, <c>2bind</c>) get a trailing
    /// space.
    /// </summary>
    public void Visit(UnaryOpNode node)
    {
      int ourOrder = UnaryPrefixOps[node.Operator];
      string op = node.Operator;
      if (op == "+" || op == "-" || op == "...")
        _sb.Append(op);
      else
        _sb.Append(op).Append(' ');
      EmitUnaryChild(node.Operand, ourOrder);
    }

    public void Visit(MacroCallNode node) => EmitMacroCall(node.Name, node.Arguments);

    /// <summary>Emits a code hook as it was written, or from its nodes when the parser had no source.</summary>
    public void Visit(CodeHookNode node)
    {
      if (node.Source != null)
      {
        _sb.Append(node.Source);
        return;
      }
      _sb.Append('[');
      if (node.Children != null)
        foreach (var child in node.Children) child.Accept(this);
      _sb.Append(']');
    }

    /// <summary>
    /// Emits a hook reference: <c>?name</c>, with each ordinal step appended as
    /// a <c>'s</c> accessor (<c>?cake's 1st</c>, <c>?cake's last</c>,
    /// <c>?cake's 2ndlast</c>). The parser folds exactly these forms back into
    /// <see cref="HookRefNode.Steps"/>, so the output round-trips.
    /// </summary>
    public void Visit(HookRefNode node)
    {
      _sb.Append('?').Append(node.Name);
      if (node.Steps == null) return;
      for (int i = 0; i < node.Steps.Count; i++)
      {
        _sb.Append("'s ").Append(OrdinalText(node.Steps[i]));
      }
    }

    /// <summary>
    /// Emits canonical lambda shapes: <c>_x where _x &gt; 5</c>,
    /// <c>where it &gt; 5</c> (implicit-it), <c>_x via _x * 2</c>,
    /// <c>_running making _x via _running + _x</c>, <c>making _n via _n + 1</c>,
    /// <c>each _x</c> and <c>each _x where _x &gt; 1</c>, with a typed variable
    /// as <c>num-type _x</c>. Lambda children are written at the loosest
    /// binary level — Harlowe doesn't have a lambda-vs-binary ambiguity inside
    /// a clause body.
    /// </summary>
    public void Visit(LambdaNode node)
    {
      int start = _sb.Length;
      if (node.IsEach) _sb.Append("each");
      if (node.ParameterName != null)
      {
        if (_sb.Length > start) _sb.Append(' ');
        EmitLambdaVariable(node.ParameterDatatype, node.ParameterName, node.ParameterIsTemporary);
      }
      if (node.MakingName != null)
      {
        if (_sb.Length > start) _sb.Append(' ');
        _sb.Append("making ");
        EmitLambdaVariable(node.MakingDatatype, node.MakingName, node.MakingIsTemporary);
      }

      // Clauses reparse in any order, as reference's Lambda.create adds each
      // to the lambda on its left. A fold keeps its `where` last, the
      // (folded:) filter idiom (`… making _t via _t + _i where _i > 0`), and
      // other lambdas filter, then transform (`where … via …`).
      EmitLambdaClause(start, "when", node.WhenClause);
      bool viaFirst = node.MakingName != null;
      if (!viaFirst) EmitLambdaClause(start, "where", node.WhereClause);
      EmitLambdaClause(start, "via", node.ViaClause);
      if (viaFirst) EmitLambdaClause(start, "where", node.WhereClause);
    }

    /// <summary>One of a lambda's clauses, after a space when the lambda that began at <paramref name="start"/> has something before it.</summary>
    private void EmitLambdaClause(int start, string keyword, IExpressionNode clause)
    {
      if (clause == null) return;
      if (_sb.Length > start) _sb.Append(' ');
      _sb.Append(keyword).Append(' ');
      clause.Accept(this);
    }

    /// <summary>A lambda's variable, <c>_x</c>, or <c>num-type _x</c> when it has a type.</summary>
    private void EmitLambdaVariable(IExpressionNode datatype, string name, bool isTemporary)
    {
      var variable = new VariableRefNode { Name = name, IsTemporary = isTemporary };
      if (datatype == null) variable.Accept(this);
      else new BinaryOpNode { Operator = "-type", Left = datatype, Right = variable }.Accept(this);
    }

    // ----- helpers -----

    /// <summary>
    /// Renders one hook-reference ordinal step in canonical Harlowe form:
    /// <c>last</c> for the back-anchored first, <c>Nthlast</c> for other
    /// back-anchored indices, <c>Nst</c>/<c>Nnd</c>/<c>Nrd</c>/<c>Nth</c>
    /// forwards. The suffix is decorative to the tokenizer but kept correct so
    /// the printed form reads naturally.
    /// </summary>
    private static string OrdinalText(Ast.Expression.HookRefStep step)
    {
      if (step.FromEnd && step.Index == 1) return "last";
      string suffix = OrdinalSuffix(step.Index);
      return step.Index + suffix + (step.FromEnd ? "last" : string.Empty);
    }

    private static string OrdinalSuffix(int n)
    {
      int mod100 = n % 100;
      if (mod100 >= 11 && mod100 <= 13) return "th";
      switch (n % 10)
      {
        case 1: return "st";
        case 2: return "nd";
        case 3: return "rd";
        default: return "th";
      }
    }

    private void EmitMacroCall(string name, List<IExpressionNode> args)
    {
      _sb.Append('(').Append(name).Append(':');
      EmitArgList(args);
      _sb.Append(')');
    }

    private void EmitArgList(List<IExpressionNode> args)
    {
      if (args == null || args.Count == 0) return;
      _sb.Append(' ');
      for (int i = 0; i < args.Count; i++)
      {
        if (i > 0) _sb.Append(", ");
        args[i].Accept(this);
      }
    }

    /// <summary>
    /// Wraps a binary child in parens if dropping them would change how the
    /// printed form re-parses. The paren rule depends on the PARENT's
    /// associativity:
    ///
    /// <list type="bullet">
    /// <item>Left-associative parent (the common case): left-side child can
    /// drop parens at equal precedence (left-grouping is implicit), right-
    /// side child needs parens at equal precedence so it doesn't get
    /// re-grouped into the left.</item>
    /// <item>Right-associative parent (currently <c>of</c>): right-side
    /// child can drop parens at equal precedence (right-grouping is
    /// implicit), left-side child needs parens at equal precedence to
    /// preserve its explicit grouping.</item>
    /// </list>
    ///
    /// In all cases, a strictly-looser child (greater order) always needs
    /// parens — the parent must visibly bind tighter.
    /// </summary>
    private void EmitBinaryChild(IExpressionNode child, string parentOp, int ourOrder, bool isRight)
    {
      // A `not` unary on the right of `is` would re-tokenize as the single
      // fused operator `is not` (the tokenizer fuses `is` + `not`), silently
      // inverting the expression. `3 is (not false)` must print with parens so
      // it does not become `3 is not false`. `not` is the only word-unary, and
      // `is` is the only binary operator that fuses with a following `not`.
      if (isRight && child is UnaryOpNode notUnary && notUnary.Operator == "not" && parentOp == "is")
      {
        _sb.Append('(');
        child.Accept(this);
        _sb.Append(')');
        return;
      }

      if (child is BinaryOpNode bin
          && (BinaryChildNeedsParens(bin, parentOp, ourOrder, isRight) || KeepsItsParens(bin, parentOp)
              || (isRight && (parentOp == "is" || parentOp == "is not") && StartsWithImplicitIt(bin))))
      {
        _sb.Append('(');
        child.Accept(this);
        _sb.Append(')');
        return;
      }
      child.Accept(this);
    }

    /// <summary>
    /// True when the author's parentheses around <paramref name="child"/> change
    /// what <paramref name="parentOp"/> means, so they must survive even where
    /// precedence alone wouldn't need them. That is only so under <c>and</c> and
    /// <c>or</c>, where a group is opaque to elided comparisons:
    /// <c>(3 &lt; 4) and 5</c> is an error, <c>3 &lt; 4 and 5</c> is true.
    /// </summary>
    private static bool KeepsItsParens(BinaryOpNode child, string parentOp)
      => child.Grouped && (parentOp == "and" || parentOp == "or")
         && (child.Operator == "and" || child.Operator == "or" || ExpressionEvaluator.ComparisonOperators.Contains(child.Operator));

    private static bool IsImplicitIt(IExpressionNode node) => node is IdentifierNode id && id.Implicit;

    /// <summary>
    /// True when <paramref name="node"/> prints starting with an implicit
    /// <c>it</c>, so an inequality sign comes first. After <c>is</c> that sign
    /// would lex as part of one <c>is &lt;</c> token, so <c>3 is (&lt; 4)</c>
    /// keeps its parentheses.
    /// </summary>
    private static bool StartsWithImplicitIt(BinaryOpNode node)
    {
      IExpressionNode n = node;
      while (n is BinaryOpNode b) n = b.Left;
      return IsImplicitIt(n);
    }

    /// <summary>True when <paramref name="child"/>, an operand of <paramref name="parentOp"/>, needs parentheses to parse back the same.</summary>
    private static bool BinaryChildNeedsParens(BinaryOpNode child, string parentOp, int ourOrder, bool isRight)
    {
      if (!BinaryOps.TryGetValue(child.Operator, out int childOrder)) return false;
      bool parentIsRightAssoc = HarloweExpressionParser.RightAssociativeOps.Contains(parentOp);
      // Equal-precedence side that does NOT match the parent's
      // associativity needs explicit parens.
      bool equalSideNeedsParens = parentIsRightAssoc ? !isRight : isRight;
      return childOrder > ourOrder || (childOrder == ourOrder && equalSideNeedsParens);
    }

    /// <summary>
    /// Wraps a unary's operand in parens when the operand is a binary whose
    /// order is equal-or-looser than the unary's. The parser parses a unary's
    /// operand at <c>order - 1</c>, so equal-order would re-bind to the outer
    /// context without parens.
    /// </summary>
    private void EmitUnaryChild(IExpressionNode operand, int ourOrder)
    {
      if (operand is BinaryOpNode bin
          && BinaryOps.TryGetValue(bin.Operator, out int childOrder)
          && childOrder >= ourOrder)
      {
        _sb.Append('(');
        operand.Accept(this);
        _sb.Append(')');
        return;
      }
      operand.Accept(this);
    }

    /// <summary>
    /// Emit a string literal as a double-quoted, backslash-escaped Harlowe
    /// string. Round-trips through <see cref="Harlowe.Tokens.HarloweTokenizer"/> because the
    /// tokenizer's escape decoder reverses every sequence we produce here.
    /// <c>\</c> and <c>"</c> get backslash escapes; <c>\n</c>/<c>\r</c>/
    /// <c>\t</c> become their named escapes so the emitted source stays on a
    /// single line; other control characters are <c>\xHH</c>-escaped so the
    /// output remains printable ASCII. Other characters (including <c>'</c>,
    /// which no longer needs special handling) pass through verbatim.
    /// </summary>
    private void AppendStringLiteral(string s) => AppendStringLiteralTo(_sb, s);

    /// <summary>
    /// The standalone, instance-free form of <see cref="AppendStringLiteral"/>: a
    /// double-quoted, backslash-escaped Harlowe string literal for an arbitrary
    /// value. Used by <see cref="HarloweValue.ToSource()"/> to serialise string values
    /// (and datamap keys) round-trippably without an AST node or a printer instance.
    /// </summary>
    public static string StringLiteral(string s)
    {
      var sb = new StringBuilder();
      AppendStringLiteralTo(sb, s);
      return sb.ToString();
    }

    private static void AppendStringLiteralTo(StringBuilder sb, string s)
    {
      sb.Append('"');
      if (s != null)
      {
        for (int i = 0; i < s.Length; i++)
        {
          char c = s[i];
          switch (c)
          {
            case '\\': sb.Append("\\\\"); break;
            case '"':  sb.Append("\\\""); break;
            case '\n': sb.Append("\\n"); break;
            case '\r': sb.Append("\\r"); break;
            case '\t': sb.Append("\\t"); break;
            default:
              if (c < 0x20 || c == 0x7f)
                sb.Append("\\x").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
              else
                sb.Append(c);
              break;
          }
        }
      }
      sb.Append('"');
    }
  }
}
