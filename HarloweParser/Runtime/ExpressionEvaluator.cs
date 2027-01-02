using System.Collections.Generic;
using Harlowe.Ast.Expression;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Walks an <see cref="IExpressionNode"/> tree and produces a single
  /// <see cref="HarloweValue"/>. Implements <see cref="IExpressionVisitor"/>
  /// using a "current value" slot (<see cref="_result"/>) because the visitor
  /// pattern returns void; the public entry point is <see cref="Evaluate"/>.
  ///
  /// <para>
  /// <b>Error propagation discipline.</b> Every operator handler short-circuits
  /// on a <see cref="HarloweValueKind.Error"/> operand and returns that error
  /// unchanged. This keeps a single bad sub-expression from compounding into
  /// cascading "real" type errors and matches Harlowe's authoring model: a
  /// broken expression renders an inline error at the spot it happened, the
  /// rest of the passage continues.
  /// </para>
  /// </summary>
  public class ExpressionEvaluator : IExpressionVisitor
  {
    private readonly IVariableStore _store;
    private readonly IEvaluationContext _context;
    private readonly IMacroInvoker _macros;
    private readonly MacroRegistry _registry;
    private readonly IRng _rng;
    private readonly HarloweProfile _profile;
    private HarloweValue _result;

    public ExpressionEvaluator(IVariableStore store, IEvaluationContext context, IMacroInvoker macros, IRng rng = null, HarloweProfile profile = null)
    {
      _store = store;
      _context = context;
      _macros = macros;
      _registry = macros as MacroRegistry;
      _profile = profile ?? HarloweProfile.V3;
      // The `random` data name draws from here. Callers with a session pass
      // MacroContext.Rng so draws share the session stream (and so undo/redo/
      // load replay reproduces them via the Moment's recorded RNG state);
      // standalone evaluation gets a fresh time-seeded stream, like
      // MacroContext's own default.
      _rng = rng ?? new MulberryRng();
    }

    // 1-based random position, reference's `State.random() * length | 0` draw
    // (compilePropertyIndex in ts/internaltypes/varref.ts). Callers guarantee
    // count >= 1.
    private int RandomIndex(int count) => (int)(_rng.NextDouble() * count) + 1;

    // The empty-container `random` error, shared by the read, write and
    // (move:)-source paths. Reference interpolates `objectName(obj)` into this
    // sentence, and objectName renders a zero-length container as "an empty
    // array"/"an empty string" (see the `an empty array` early return in
    // ts/utils/operationutils.ts), so the finished message says "empty" twice.
    private static HarloweValue EmptyRandomError(string containerNoun)
      => HarloweValue.OfError($"I can't get a random value from an empty {containerNoun}, because it's empty.");

    /// <summary>
    /// Evaluate <paramref name="node"/> and return the produced value. Always
    /// returns a non-null <see cref="HarloweValue"/>; failures come back as
    /// <see cref="HarloweValueKind.Error"/> rather than thrown exceptions.
    /// </summary>
    public HarloweValue Evaluate(IExpressionNode node)
    {
      if (node == null) return HarloweValue.OfError("missing expression");
      if (_registry != null) _registry.EvaluationDepth++;
      node.Accept(this);
      if (_registry != null) _registry.EvaluationDepth--;
      return _result ?? HarloweValue.OfError("expression produced no value");
    }

    public void Visit(LiteralNode node)
    {
      switch (node.Kind)
      {
        case LiteralKind.Number: _result = HarloweValue.OfNumber((double)node.Value); break;
        case LiteralKind.String: _result = HarloweValue.OfString((string)node.Value); break;
        case LiteralKind.Bool: _result = HarloweValue.OfBool((bool)node.Value); break;
        case LiteralKind.Colour:
        {
          // Value is the raw lexeme; the tokenizer only emits valid forms, so
          // a null here is a parser-construction bug surfaced in-prose.
          var colour = ColourValue.FromLexeme((string)node.Value);
          _result = colour != null
            ? HarloweValue.OfColour(colour)
            : HarloweValue.OfError($"malformed colour literal '{node.Value}'");
          break;
        }
        case LiteralKind.Datatype:
        {
          // Value is the raw lexeme; FromLexeme canonicalises it, and the
          // tokenizer only emits names it accepts, so null is a construction bug.
          var datatype = DatatypeValue.FromLexeme((string)node.Value);
          _result = datatype != null
            ? HarloweValue.OfDatatype(datatype)
            : HarloweValue.OfError($"unknown datatype '{node.Value}'");
          break;
        }
        default: _result = HarloweValue.OfError("unknown literal kind"); break;
      }
    }

    public void Visit(IdentifierNode node)
    {
      switch (node.Name)
      {
        case "it":
          _result = ReadIt();
          break;
        case "pos":
          // The 1-indexed lambda iteration position, bound by LambdaInvoker
          // while a clause runs, and nowhere else, so not in a (for:) loop's
          // hook, as in 3.3.9. Documented reference idiom:
          // `(altered: via it + (str: pos), "A","B","C")` → "A1","B2","C3".
          _result = _store.Pos ?? HarloweValue.OfError("'pos' can only be used in lambdas that aren't 'when' lambdas.");
          break;
        case "time" when _registry?.Context?.EvaluatingOnly != null:
          _result = HarloweValue.OfError($"'time' can't be used in {_registry.Context.EvaluatingOnly}.");
          break;
        case "time":
          _result = _context != null ? _context.Time : HarloweValue.OfError("'time' is unavailable outside a story session");
          break;
        case "visit":
        case "visits":
          _result = _context != null ? _context.Visits : HarloweValue.OfError("'visits' is unavailable outside a story session");
          break;
        case "turn":
        case "turns":
          _result = _context != null ? _context.Turns : HarloweValue.OfError("'turns' is unavailable outside a story session");
          break;
        case "exit":
        case "exits":
          _result = Exits.Read(_registry?.Context);
          break;
        default:
          _result = HarloweValue.OfError($"unknown identifier '{node.Name}'");
          break;
      }
    }

    public void Visit(VariableRefNode node)
      => _result = ReadVariable(node.Name, node.IsTemporary) ?? UnsetError(node);

    /// <summary>
    /// A variable's value as story code reads it: what's stored, or 0 for a
    /// story variable that was never set when the profile has that default.
    /// Null means there's no value to read. The read never creates the variable.
    /// </summary>
    internal HarloweValue ReadVariable(string name, bool isTemporary)
    {
      var value = _store.Get(name, isTemporary);
      if (value == null && !isTemporary && _profile.UnsetReadsAsZero) return HarloweValue.OfNumber(0);
      return value;
    }

    /// <summary>The value of <c>it</c>: what's bound, the profile's default when nothing is, or an error.</summary>
    private HarloweValue ReadIt()
    {
      if (_store.It != null) return _store.It;
      return _profile.UnsetReadsAsZero ? HarloweValue.OfNumber(0) : ItNotSetError();
    }

    private static HarloweValue ItNotSetError() => HarloweValue.OfError("'it' is not yet set");

    private static HarloweValue UnsetError(VariableRefNode v)
      => HarloweValue.OfError($"{(v.IsTemporary ? "_" : "$")}{v.Name} is not set");

    public void Visit(UnaryOpNode node)
    {
      // Dispatch on operator first so `its` can hold onto the operand's AST
      // shape — `its name` needs to see IdentifierNode("name") as a key, not
      // evaluate it into an "unknown identifier" error, and `its (it)`
      // evaluates its bracketed one.
      switch (node.Operator)
      {
        case "its":
        {
          var it = ReadIt();
          if (it.IsError) { _result = it; return; }
          // Property access does not rebind `it`; `'s`/`of`/`its` are pure reads.
          _result = ResolveProperty(it, node.Operand);
          return;
        }
        case "not":
        {
          var operand = Evaluate(node.Operand);
          if (operand.IsError) { _result = operand; return; }
          if (operand.Kind != HarloweValueKind.Bool) { _result = TypeError("not", operand); return; }
          _result = HarloweValue.OfBool(!operand.AsBool);
          return;
        }
        case "-":
        {
          var operand = Evaluate(node.Operand);
          if (operand.IsError) { _result = operand; return; }
          if (operand.Kind != HarloweValueKind.Number) { _result = TypeError("unary -", operand); return; }
          _result = HarloweValue.OfNumber(-operand.AsNumber);
          return;
        }
        case "+":
        {
          var operand = Evaluate(node.Operand);
          if (operand.IsError) { _result = operand; return; }
          if (operand.Kind != HarloweValueKind.Number) { _result = TypeError("unary +", operand); return; }
          _result = operand;
          return;
        }
        case "bind":
        case "2bind":
          _result = Bind(node.Operand, node.Operator == "2bind");
          return;
        case "...":
        {
          // A spread at the top of a macro argument is expanded by
          // EvaluateMacroArguments and never reaches here. Anywhere else only a
          // datatype can be spread, giving a datatype of its own, like ...num.
          var type = Evaluate(node.Operand);
          _result = type.IsError ? type
            : type.Kind == HarloweValueKind.Datatype ? HarloweValue.OfDatatype(type.AsDatatype.AsSpread())
            : HarloweValue.OfError("a spread '...' value can only be given directly to a macro");
          return;
        }
        default:
          _result = HarloweValue.OfError($"unsupported unary operator '{node.Operator}'");
          return;
      }
    }

    public void Visit(BinaryOpNode node)
    {
      // 'to' and 'into' are assignment forms — the target side must be a
      // variable reference or a property chain rooted in one, not an evaluated
      // value. Handle them before either side is evaluated. Reference's runner
      // calls `setIt` on the destination of a `to`, before its value runs, and
      // on the source of an `into`.
      if (node.Operator == "to") { AssignTo(node.Left, node.Right, bindItToTarget: true); return; }
      if (node.Operator == "into") { AssignTo(node.Right, node.Left, bindItToTarget: false); return; }

      // The variable side of `-type` is a name, not a value to read, and a
      // spread type isn't a value either. A type that is itself a chain, such
      // as another `-type`, goes down the loop below.
      if (node.Operator == "-type" && !(node.Left is BinaryOpNode)) { _result = EvaluateTypedVar(node); return; }

      // `of` keeps its accessor, the left side, as a node, as `'s` keeps its
      // right in Combine.
      if (node.Operator == "of")
      {
        var container = Evaluate(node.Right);
        _result = ResolveProperty(container, node.Left);
        return;
      }

      // `a + b + c` parses with a left side as deep as the chain is long, so
      // that side is evaluated in a loop: recursing once per operator
      // overflowed the stack on about 1,500 operands. The nodes down the left
      // side are combined from the bottom up, each exactly as on its own.
      if (!(node.Left is BinaryOpNode first) || !InChain(first))
      {
        // A left side outside any chain is no comparison, so the one elision
        // possible here is from the right: `5 and 3 < 4`.
        if (IsLogical(node.Operator) && AsComparison(node.Right) is BinaryOpNode after)
        {
          if (IsAmbiguous(after)) { _result = AmbiguityError(node.Operator); return; }
          var swapped = EvaluateSwapped(node.Operator, after);
          _result = CombineElidedRight(node.Operator, after, swapped, new List<HarloweValue> { Evaluate(node.Left) });
          return;
        }
        _result = Combine(node, Evaluate(node.Left));
        return;
      }
      var spine = new List<BinaryOpNode> { node };
      IExpressionNode bottom = first;
      bool logical = IsLogical(node.Operator);
      while (bottom is BinaryOpNode op && InChain(op))
      {
        spine.Add(op);
        logical |= IsLogical(op.Operator);
        bottom = op.Left;
      }
      if (logical) { _result = EvaluateLogicalChain(spine, bottom); return; }
      var value = Evaluate(bottom);
      for (int i = spine.Count - 1; i >= 0; i--) value = Combine(spine[i], value);
      _result = value;
    }

    private static bool IsLogical(string op) => op == "and" || op == "or";

    /// <summary>
    /// <paramref name="node"/> when it is a comparison an <c>and</c> or
    /// <c>or</c> can see: one the author didn't put in parentheses, since
    /// reference's runner sees a group as one token and never looks inside it.
    /// </summary>
    private static BinaryOpNode AsComparison(IExpressionNode node)
      => node is BinaryOpNode b && !b.Grouped && ComparisonOperators.Contains(b.Operator) ? b : null;

    /// <summary>
    /// True when <paramref name="node"/> is an unparenthesised <c>and</c> or
    /// <c>or</c> of the same kind as <paramref name="logical"/>, which
    /// reference's <c>getElisionOperands</c> splits into its operands.
    /// </summary>
    private static bool SplitsInto(IExpressionNode node, string logical)
      => node is BinaryOpNode b && !b.Grouped && b.Operator == logical;

    /// <summary>
    /// Reference refuses to elide an <c>is not</c>: <c>$a is not 3 or 4</c>
    /// reads two ways in English, so it is an error either way round.
    /// </summary>
    private static bool IsAmbiguous(BinaryOpNode comparison)
      => comparison.Operator == "is not" || comparison.Operator == "is not a" || comparison.Operator == "untypifies";

    private static HarloweValue AmbiguityError(string logical)
      => HarloweValue.OfError($"This use of \"is not\" and \"{logical}\" is grammatically ambiguous.");

    /// <summary>
    /// Reference's <c>comparisonReverser</c> in <c>ts/twinescript/runner.ts</c>:
    /// the comparison that means the same with its sides swapped. The rest map
    /// to themselves, <c>is not in</c> included, as in reference. The
    /// <c>typifies</c> reversals of <c>is a</c> never run (see
    /// <see cref="EvaluateSwapped"/>).
    /// </summary>
    private static string ReverseComparison(string op)
    {
      switch (op)
      {
        case ">": return "<";
        case "<": return ">";
        case ">=": return "<=";
        case "<=": return ">=";
        case "contains": return "is in";
        case "does not contain": return "is not in";
        case "is in": return "contains";
        case "is a": return "typifies";
        case "typifies": return "is a";
        case "is not a": return "untypifies";
        case "untypifies": return "is not a";
        default: return op;
      }
    }

    /// <summary>
    /// One step down an <c>and</c>/<c>or</c> chain, as
    /// <see cref="EvaluateLogicalChain"/> plans it on the way down and
    /// combines it on the way back up.
    /// </summary>
    private struct ChainStep
    {
      public int Index;
      /// <summary>The comparison an elided side reuses, or null for a plain step.</summary>
      public BinaryOpNode Comparison;
      /// <summary>For an elision from the right, the last node its left side splits through.</summary>
      public int End;
      public bool FromRight;
      /// <summary>For an elision from the right, the swapped comparison's value.</summary>
      public HarloweValue Swapped;
    }

    /// <summary>
    /// Evaluates a chain holding <c>and</c> or <c>or</c>, inferring the
    /// comparisons an author left out, as reference's runner does in its
    /// <c>and</c>/<c>or</c> arm (<c>ts/twinescript/runner.ts</c>):
    ///
    /// <list type="bullet">
    /// <item>A comparison on the left only, <c>$a is 3 or 4</c>, puts the
    /// right side through it against <c>it</c>, which the left side's
    /// comparison has just set: <c>$a is 3 or it is 4</c>.</item>
    /// <item>A comparison on the right only, <c>3 and 4 &lt; 5</c>, is swapped
    /// and evaluated first, <c>5 &gt; 4</c>, and then each operand of the left
    /// side goes through the swapped comparison: <c>5 &gt; 4 and it &gt; 3</c>.
    /// The left side is never evaluated whole.</item>
    /// <item>An operand that is a boolean stands for itself, so
    /// <c>3 is 4 or true</c> is true.</item>
    /// <item>An <c>is not</c> to elide is an error, and the sides of it are
    /// never evaluated.</item>
    /// </list>
    ///
    /// <para>A side is a comparison when its top operator is one, or it is an
    /// unparenthesised <c>and</c>/<c>or</c> of the same kind with a comparison
    /// among its operands (reference's <c>isComparisonOp</c>); the first such
    /// comparison is the one reused. Like the plain chain loop in
    /// <see cref="Visit(BinaryOpNode)"/>, this walks the left spine in a loop,
    /// so a chain of thousands of operands needs no deeper stack: it finds each
    /// node's comparisons from the bottom up, plans the steps from the top down
    /// (a swapped comparison runs before anything below it), and combines them
    /// from the bottom up.</para>
    /// </summary>
    private HarloweValue EvaluateLogicalChain(List<BinaryOpNode> spine, IExpressionNode bottom)
    {
      int n = spine.Count;
      // leftComparison[i]: the comparison reference's isComparisonOp finds in
      // spine[i]'s left side; wholeComparison[i], the one it finds in
      // spine[i] itself when a same-kind parent splits through it.
      var leftComparison = new BinaryOpNode[n];
      var wholeComparison = new BinaryOpNode[n];
      for (int i = n - 1; i >= 0; i--)
      {
        var op = spine[i];
        if (!IsLogical(op.Operator)) continue;
        BinaryOpNode found = i + 1 < n && SplitsInto(spine[i + 1], op.Operator)
          ? wholeComparison[i + 1]
          : AsComparison(i + 1 < n ? spine[i + 1] : bottom);
        leftComparison[i] = found;
        wholeComparison[i] = found ?? AsComparison(op.Right);
      }

      var steps = new List<ChainStep>(n);
      HarloweValue value = default;
      bool stopped = false;
      int s = 0;
      while (s < n)
      {
        var op = spine[s];
        var step = new ChainStep { Index = s };
        if (IsLogical(op.Operator))
        {
          var before = leftComparison[s];
          var after = AsComparison(op.Right);
          if (before != null && after == null)
          {
            if (IsAmbiguous(before)) { value = AmbiguityError(op.Operator); stopped = true; break; }
            step.Comparison = before;
          }
          else if (before == null && after != null)
          {
            if (IsAmbiguous(after)) { value = AmbiguityError(op.Operator); stopped = true; break; }
            int end = s;
            while (end + 1 < n && SplitsInto(spine[end + 1], op.Operator)) end++;
            step.Comparison = after;
            step.FromRight = true;
            step.End = end;
            step.Swapped = EvaluateSwapped(op.Operator, after);
            steps.Add(step);
            s = end + 1;
            continue;
          }
        }
        steps.Add(step);
        s++;
      }

      if (!stopped) value = Evaluate(bottom);
      for (int f = steps.Count - 1; f >= 0; f--)
      {
        var step = steps[f];
        var op = spine[step.Index];
        if (step.Comparison == null)
          value = Combine(op, value);
        else if (!step.FromRight)
          value = CombineElidedLeft(op, step.Comparison, value);
        else
        {
          var operands = new List<HarloweValue> { value };
          for (int j = step.End; j > step.Index; j--) operands.Add(Evaluate(spine[j].Right));
          value = CombineElidedRight(op.Operator, step.Comparison, step.Swapped, operands);
        }
      }
      return value;
    }

    /// <summary>
    /// The comparison on the right of an <c>and</c>/<c>or</c> with its sides
    /// swapped and its operator reversed, evaluated: <c>$b &lt; 3</c> runs as
    /// <c>3 &gt; $b</c>, which leaves <c>it</c> at 3. Reference rebuilds the
    /// tokens as the ones after the comparison, its reversal, then the ones
    /// before it, and two cases fail there before anything runs:
    ///
    /// <list type="bullet">
    /// <item>A comparison with nothing on its left, <c>3 and &lt; 4</c>, has
    /// nothing on its right once swapped. 3.3.9 compares that missing side as
    /// 0, because its comparison arm builds the missing-side error without
    /// returning it, so <c>$a &gt; 1 and &lt; 5 or &gt; 10</c> quietly drops its
    /// <c>&gt; 10</c>. 4.0-unstable returns the error, and so does this under
    /// every profile, as for <c>2 +</c>.</item>
    /// <item><c>is a</c> reverses to <c>typifies</c>, which has no row in
    /// reference's <c>precedenceTable</c>, so the swapped tokens don't parse:
    /// <c>5 and 6 is a num</c> is a syntax error in 3.3.9 and 4.0-unstable
    /// alike, and leaves <c>it</c> alone. From the left, <c>5 is a num or
    /// str</c>, it works.</item>
    /// </list>
    /// </summary>
    private HarloweValue EvaluateSwapped(string logical, BinaryOpNode comparison)
    {
      string written = comparison.SourceOperator ?? comparison.Operator;
      if (comparison.Left is IdentifierNode id && id.Implicit)
        return HarloweValue.OfError($"I need usable code to be right of {written}.");
      string reversed = ReverseComparison(comparison.Operator);
      if (reversed == "typifies" || reversed == "untypifies")
        return HarloweValue.OfError($"This use of \"{written}\" and \"{logical}\" can't be inferred, so write \"__ {written} __ {logical} __ {written} __\".");
      // Reference swaps a copy of the comparison's token with the reversed
      // operator, and the copy keeps the token's `negate`, so a negated
      // inequality is negated again: `10 and 4 is not < 5` compares `5 > 4`
      // and is true in 3.3.9 and 4.0-unstable alike. The operands on the left
      // are compared without it, `5 <= 10`.
      if (IsNegatedInequality(comparison)) reversed = NegateInequality(reversed);
      return Evaluate(new BinaryOpNode { Operator = reversed, Left = comparison.Right, Right = comparison.Left });
    }

    /// <summary>True for an inequality written with a <c>not</c>, such as <c>is not &lt;</c>.</summary>
    private static bool IsNegatedInequality(BinaryOpNode comparison)
    {
      string op = comparison.Operator;
      return (op == "<" || op == "<=" || op == ">" || op == ">=")
        && comparison.SourceOperator != null
        && comparison.SourceOperator.IndexOf(" not ", System.StringComparison.Ordinal) >= 0;
    }

    /// <summary>Reference's <c>inequalityNegator</c> in <c>ts/twinescript/runner.ts</c>.</summary>
    private static string NegateInequality(string op)
    {
      switch (op)
      {
        case ">": return "<=";
        case "<": return ">=";
        case ">=": return "<";
        default: return ">";
      }
    }

    /// <summary>
    /// An <c>and</c>/<c>or</c> whose left side holds the comparison and whose
    /// right doesn't: <c>$a &gt; 2 and 3</c> is <c>$a &gt; 2 and it &gt; 3</c>.
    /// Both sides run before either error is reported, as in reference.
    /// </summary>
    private HarloweValue CombineElidedLeft(BinaryOpNode node, BinaryOpNode comparison, HarloweValue left)
    {
      var right = Evaluate(node.Right);
      var elided = ElideStep(node.Operator, comparison.Operator, HarloweValue.OfBool(node.Operator == "and"), right);
      if (left.IsError) return left;
      if (elided.IsError) return elided;
      return Logical(node.Operator, left, elided);
    }

    /// <summary>
    /// An <c>and</c>/<c>or</c> whose right side holds the comparison and whose
    /// left doesn't, once the swapped comparison has run and the left side's
    /// operands after it. An error from the swapped comparison wins, as it
    /// does in reference, which runs the operands all the same.
    /// </summary>
    private HarloweValue CombineElidedRight(string logical, BinaryOpNode comparison, HarloweValue swapped, List<HarloweValue> operands)
    {
      if (swapped.IsError) return swapped;
      string reversed = ReverseComparison(comparison.Operator);
      var elided = HarloweValue.OfBool(logical == "and");
      for (int i = 0; i < operands.Count; i++) elided = ElideStep(logical, reversed, elided, operands[i]);
      if (elided.IsError) return elided;
      return Logical(logical, swapped, elided);
    }

    /// <summary>
    /// One step of reference's <c>elidedComparisonOperator</c> reduction. A
    /// boolean or error operand replaces what came before; anything else is
    /// compared against <c>it</c> and joined on. The comparison is the bare
    /// operation, so it leaves <c>it</c> alone.
    /// </summary>
    private HarloweValue ElideStep(string logical, string comparison, HarloweValue result, HarloweValue operand)
    {
      if (operand.Kind == HarloweValueKind.Bool || operand.IsError) return operand;
      if (result.IsError) return result;
      var it = ReadIt();
      if (it.IsError) return it;
      var compared = Apply(comparison, it, operand);
      return compared.IsError ? compared : Logical(logical, result, compared);
    }

    private static HarloweValue Logical(string op, HarloweValue left, HarloweValue right)
    {
      if (left.Kind != HarloweValueKind.Bool) return TypeError(op, left);
      if (right.Kind != HarloweValueKind.Bool) return TypeError(op, right);
      return HarloweValue.OfBool(op == "and" ? left.AsBool && right.AsBool : left.AsBool || right.AsBool);
    }

    /// <summary>
    /// True for a node that evaluates its left side as an ordinary value
    /// before its right, or instead of it: every operator but the assignments
    /// and <c>of</c>, which evaluate the right side first or never. A
    /// <c>-type</c> whose type isn't itself an operator, such as a spread
    /// <c>...num</c>, is evaluated whole.
    /// </summary>
    private static bool InChain(BinaryOpNode node)
    {
      string op = node.Operator;
      if (op == "to" || op == "into" || op == "of") return false;
      return op != "-type" || node.Left is BinaryOpNode;
    }

    /// <summary>
    /// The comparison operators, reference's <c>comparisonOpTypes</c> in
    /// <c>ts/twinescript/runner.ts</c>, by the names the parser gives them.
    /// </summary>
    internal static readonly HashSet<string> ComparisonOperators = new HashSet<string>
    {
      "<", "<=", ">", ">=", "is", "is not", "contains", "does not contain",
      "is in", "is not in", "is a", "is not a", "matches", "does not match",
    };

    /// <summary>The value of <paramref name="node"/>, given its left side's.</summary>
    private HarloweValue Combine(BinaryOpNode node, HarloweValue left)
    {
      // Property access keeps the accessor side as a node, so an
      // IdentifierNode is a key or property name rather than evaluated as an
      // unknown identifier, unless it's in brackets.
      if (node.Operator == "'s") return ResolveProperty(left, node.Right);
      if (node.Operator == "-type") return TypedVar(node, left, isRest: false);

      if (left.IsError) return left;
      var right = Evaluate(node.Right);
      // A comparison sets `it` to its left side once both sides have run, as
      // reference's runner does (`section.Identifiers.it = leftOp`), even when
      // the right side is an error. So `(print: 2 < 3)(print: it)` shows true2,
      // and `$a > 2 and it < 5` reads $a.
      if (ComparisonOperators.Contains(node.Operator)) _store.SetIt(left);
      if (right.IsError) return right;
      return Apply(node.Operator, left, right);
    }

    /// <summary>
    /// The operation itself, on two values that aren't errors. Unlike
    /// <see cref="Combine"/>, a comparison here leaves <c>it</c> alone, as
    /// reference's bare <c>Operations</c> calls do.
    /// </summary>
    private HarloweValue Apply(string op, HarloweValue left, HarloweValue right)
    {
      if ((left.Kind == HarloweValueKind.Determiner || right.Kind == HarloweValueKind.Determiner)
          && ComparisonOperators.Contains(op))
      {
        // Two determiners compare every value with every other, and a start
        // or end every run, so the work is counted as `matches` counts it.
        var context = _registry?.Context;
        var work = new MatchWork(context, MaxDeterminerSteps);
        var compared = CompareDetermined(op, left, right, work);
        work.Charge(context);
        return work.TooDeep ? HarloweValue.OfError(TooDeepMessage) : compared;
      }

      switch (op)
      {
        case "+": return OpAdd(left, right);
        case "-": return OpSubtract(left, right);
        case "*": return OpNumeric("*", left, right, (a, b) => a * b);
        case "/":
          if (left.Kind == HarloweValueKind.Number && right.Kind == HarloweValueKind.Number && right.AsNumber == 0.0)
            return HarloweValue.OfError("division by zero");
          return OpNumeric("/", left, right, (a, b) => a / b);

        case "%":
          // Matches reference Harlowe (the "%" entry in
          // ts/twinescript/operations.ts): numbers only (no coercion), error
          // on divisor zero, otherwise delegate to the native modulo. C# `%`
          // semantics match JS `%` semantics: truncated, sign follows the
          // dividend.
          if (left.Kind == HarloweValueKind.Number && right.Kind == HarloweValueKind.Number && right.AsNumber == 0.0)
            return HarloweValue.OfError("modulo by zero");
          return OpNumeric("%", left, right, (a, b) => a % b);

        case "<": return OpCompare("<", left, right, (a, b) => a < b);
        case "<=": return OpCompare("<=", left, right, (a, b) => a <= b);
        case ">": return OpCompare(">", left, right, (a, b) => a > b);
        case ">=": return OpCompare(">=", left, right, (a, b) => a >= b);

        case "is": return HarloweValue.OfBool(left.Equals(right));
        case "is not": return HarloweValue.OfBool(!left.Equals(right));

        case "and":
        case "or":
          return Logical(op, left, right);

        case "contains": return OpContains(left, right);
        case "is in": return OpContains(right, left);
        case "does not contain": return OpNegate(OpContains(left, right));
        case "is not in": return OpNegate(OpContains(right, left));

        case "is a": return OpIsA(left, right);
        case "is not a": return OpNegate(OpIsA(left, right));
        case "matches": return OpMatchesValue(left, right, negate: false);
        case "does not match": return OpMatchesValue(left, right, negate: true);

        default:
          return HarloweValue.OfError($"unsupported binary operator '{op}'");
      }
    }

    /// <summary>
    /// A comparison with a determiner on either side, 3.3.9's
    /// <c>comparisonOp</c> wrapper in <c>twinescript/operations</c>
    /// (<c>comparisonOp</c> in <c>ts/twinescript/operations.ts</c> on the
    /// 4.0-unstable branch). <c>some of $a is 3</c> is true when any value
    /// is 3, <c>all of $a is 3</c> when every one is, each value compared in
    /// the determiner's place. Every value is compared even once the answer is
    /// known, so an error from a later one still wins: <c>some of (a:1,"x") &gt; 0</c>
    /// is an error. <c>start of $s is "ab"</c> is true when some run at the
    /// start of <c>$s</c>, the empty one included, is "ab"; a negative
    /// comparison is true only when no run makes it false. A string's runs
    /// are cut by UTF-16 code unit as 3.3.9's <c>slice</c> cuts them, while
    /// <c>some</c> and <c>all</c> go by code point.
    /// </summary>
    private HarloweValue CompareDetermined(string op, HarloweValue left, HarloweValue right, MatchWork work)
    {
      bool onLeft = left.Kind == HarloweValueKind.Determiner;
      if (!onLeft && right.Kind != HarloweValueKind.Determiner)
        return work.Step() ? Apply(op, left, right) : HarloweValue.OfError(TooDeepMessage);
      var determiner = (onLeft ? left : right).AsDeterminer;
      var other = onLeft ? right : left;

      if (!determiner.IsStartOrEnd)
      {
        bool all = determiner.Determiner == "all";
        bool result = all;
        var items = determiner.Items;
        for (int i = 0; i < items.Count; i++)
        {
          var compared = onLeft ? CompareDetermined(op, items[i], right, work) : CompareDetermined(op, left, items[i], work);
          if (compared.IsError) return compared;
          result = all ? result && compared.AsBool : result || compared.AsBool;
        }
        return HarloweValue.OfBool(result);
      }

      string disallowed = DisallowedWithStartOrEnd(op);
      if (disallowed != null)
        return HarloweValue.OfError($"I can't use '{disallowed}' with the 'start' or 'end' of {determiner.Determined.ObjectName}.");

      bool fromEnd = determiner.Determiner == "end";
      if (other.Kind == HarloweValueKind.Determiner)
      {
        if (other.AsDeterminer.IsStartOrEnd)
          return HarloweValue.OfError("I can't compare one value's 'start' or 'end' with another value's 'start' or 'end'.");
        // 3.3.9 then cuts the runs from the other determiner's values, still
        // from the start or the end, and compares each with this one, so
        // `start of "abcdef" is some of "ag"` asks whether a run at the start
        // of "ag" is `start of "abcdef"`.
        determiner = other.AsDeterminer;
        onLeft = !onLeft;
      }

      bool negative = IsNegativeComparison(op);
      var determined = determiner.Determined;
      // An empty string is false to 3.3.9's `i.string || i.array`, so its one
      // run is an empty array, which no string is.
      bool asText = determined.Kind == HarloweValueKind.String && determined.AsString.Length > 0;
      int length = asText ? determined.AsString.Length : determiner.Items.Count;
      var partner = onLeft ? right : left;
      if ((op == "is" || op == "is not") && partner.Kind != HarloweValueKind.Determiner)
      {
        // Only the run as long as the other value can equal it, so that one
        // is compared alone rather than every run built.
        if (!work.Step()) return HarloweValue.OfError(TooDeepMessage);
        bool found = asText
          ? TextRunIs(determined.AsString, partner, fromEnd)
          : ItemsRunIs(determiner.Items, partner, fromEnd);
        return HarloweValue.OfBool(found != negative);
      }
      for (int l = 0; l <= length; l++)
      {
        // A run costs its length to build.
        if (!work.Step(l + 1)) return HarloweValue.OfError(TooDeepMessage);
        HarloweValue run;
        if (asText)
        {
          string text = determined.AsString;
          run = HarloweValue.OfString(fromEnd ? text.Substring(length - l) : text.Substring(0, l));
        }
        else
          run = HarloweValue.OfArray(determiner.Items.GetRange(fromEnd ? length - l : 0, l));
        var compared = onLeft ? CompareDetermined(op, run, right, work) : CompareDetermined(op, left, run, work);
        if (compared.IsError) return compared;
        if (compared.AsBool != negative) return compared;
      }
      return HarloweValue.OfBool(negative);
    }

    /// <summary>Whether <paramref name="text"/> starts, or ends, with <paramref name="partner"/>, UTF-16 unit for unit as 3.3.9 cuts its runs.</summary>
    private static bool TextRunIs(string text, HarloweValue partner, bool fromEnd)
    {
      if (partner.Kind != HarloweValueKind.String) return false;
      string wanted = partner.AsString;
      if (wanted.Length > text.Length) return false;
      return string.CompareOrdinal(text, fromEnd ? text.Length - wanted.Length : 0, wanted, 0, wanted.Length) == 0;
    }

    /// <summary>Whether <paramref name="items"/> start, or end, with the values of the array <paramref name="partner"/>.</summary>
    private static bool ItemsRunIs(List<HarloweValue> items, HarloweValue partner, bool fromEnd)
    {
      if (partner.Kind != HarloweValueKind.Array) return false;
      var wanted = partner.AsArray;
      if (wanted.Count > items.Count) return false;
      int offset = fromEnd ? items.Count - wanted.Count : 0;
      for (int i = 0; i < wanted.Count; i++)
        if (!items[offset + i].Equals(wanted[i])) return false;
      return true;
    }

    /// <summary>
    /// The name 3.3.9 gives a comparison that can't take a <c>start</c> or
    /// <c>end</c>, or null for one that can: <c>is</c>, <c>matches</c> and
    /// their negations.
    /// </summary>
    private static string DisallowedWithStartOrEnd(string op)
    {
      switch (op)
      {
        case "is":
        case "is not":
        case "matches":
        case "does not match":
          return null;
      }
      return op;
    }

    /// <summary>The comparisons 3.3.9 builds by negating another, for which a determiner's answer starts true.</summary>
    private static bool IsNegativeComparison(string op)
      => op == "is not" || op == "does not contain" || op == "is not in" || op == "is not a" || op == "does not match";

    /// <summary>
    /// Builds the value of <c>type-type variable</c>, reference's
    /// <c>TypedVar.create</c>. A leading <c>...</c> on the type makes it a spread
    /// variable. The variable side has to be a plain variable.
    /// </summary>
    private HarloweValue EvaluateTypedVar(BinaryOpNode node)
    {
      bool isRest = node.Left is UnaryOpNode spread && spread.Operator == "...";
      var datatype = Evaluate(isRest ? ((UnaryOpNode)node.Left).Operand : node.Left);
      return TypedVar(node, datatype, isRest);
    }

    /// <summary>The typed variable <paramref name="node"/> makes, given its type's value.</summary>
    private static HarloweValue TypedVar(BinaryOpNode node, HarloweValue datatype, bool isRest)
    {
      if (datatype.IsError) return datatype;
      if (isRest && datatype.Kind != HarloweValueKind.Datatype)
        return HarloweValue.OfError("A spread typed variable needs a plain datatype, like ...num-type _a.");
      if (node.Right is VariableRefNode variable)
      {
        // Reference's TypedVar.create: a type can't hold a value that can't be
        // stored, but for a typed variable name, as a pattern may.
        var unstorable = FindUnstorable(datatype, 0);
        if (unstorable != null && unstorable.Kind != HarloweValueKind.TypedVar)
          return HarloweValue.OfError($"The -type syntax can't have {UnstorableTypeName(unstorable)} to its left.");
        return HarloweValue.OfTypedVar(new TypedVarValue(datatype, variable.Name, variable.IsTemporary, isRest));
      }
      return HarloweValue.OfError(node.Right is BinaryOpNode chain && (chain.Operator == "'s" || chain.Operator == "of")
        ? "I can only restrict the datatypes of variables, not data names or anything else."
        : "The -type syntax must have a variable to its right.");
    }

    /// <summary>
    /// A <c>(set:)</c> or <c>(put:)</c> with a typed destination. The value is
    /// checked against the type, the restriction is recorded, and then the value
    /// is stored, reference's order in <c>AssignmentRequest.set</c>.
    /// </summary>
    private void AssignTyped(BinaryOpNode typedNode, IExpressionNode valueNode, bool bindItToTarget)
    {
      var typedValue = EvaluateTypedVar(typedNode);
      if (typedValue.IsError) { _result = typedValue; return; }
      var typed = typedValue.AsTypedVar;

      HarloweValue value;
      if (bindItToTarget)
      {
        _store.SetIt(ReadVariable(typed.Name, typed.IsTemporary)
          ?? UnsetError(new VariableRefNode { Name = typed.Name, IsTemporary = typed.IsTemporary }));
        value = Evaluate(valueNode);
      }
      else
      {
        value = EvaluateIntoSource(valueNode);
      }
      if (value.IsError) { _result = value; return; }
      _result = StoreTyped(typed, value) ?? value;
    }

    /// <summary>
    /// Checks <paramref name="value"/> against a typed destination, records the
    /// restriction and stores the value. <c>any</c> restricts nothing. A
    /// <c>const</c> variable may take this one value even if it had another,
    /// because defining the type clears it, and only in the current scope, as
    /// 3.3.9's <c>defineType</c> does. Returns the error, or null.
    /// </summary>
    private HarloweValue StoreTyped(TypedVarValue typed, HarloweValue value)
    {
      if (!Matches(value, typed.Datatype, _registry?.Context))
        return HarloweValue.OfError($"I can't put {value.ObjectName} into {typed.VariableSource} because it doesn't match {typed.VariableSource}'s datatype, {typed.Datatype.ObjectName}.");

      var type = typed.Datatype;
      bool isAny = type.Kind == HarloweValueKind.Datatype && type.AsDatatype.Name == "any";
      bool isConst = type.Kind == HarloweValueKind.Datatype && type.AsDatatype.Name == "const";
      if (!isAny)
      {
        var existing = _store.GetTypeRestriction(typed.Name, typed.IsTemporary);
        if (existing != null && !existing.Equals(type))
        {
          string noun = typed.IsTemporary ? "temp variable" : "variable";
          return HarloweValue.OfError($"I can't redefine the type of the {noun} {typed.VariableSource} to {type.ObjectName}, as it is already {existing.ObjectName}.");
        }
        _store.DefineType(typed.Name, typed.IsTemporary, type);
      }
      if (isConst)
      {
        var storable = UnstorableError(value);
        if (storable != null) return storable;
        var named = NamedForStorage(value, typed.VariableSource);
        _store.SetInCurrentScope(typed.Name, typed.IsTemporary, named);
        _registry?.Context?.VariableWritten(typed.Name, typed.IsTemporary);
        return null;
      }
      return WriteVariable(typed.Name, typed.IsTemporary, value);
    }

    /// <summary>
    /// Stores a whole variable, applying reference's <c>canSet</c> first: nothing
    /// unstorable, and nothing its type restriction refuses. Returns the error,
    /// or null.
    /// </summary>
    private HarloweValue WriteVariable(string name, bool isTemporary, HarloweValue value)
    {
      // Setting one variable can open a dialog, through a meter that follows it, and the next waits for the answer.
      if (_registry?.Context?.Dialog != null) return MacroContext.Waiting;
      return StoreVariable(_store, name, isTemporary, value, _registry?.Context);
    }

    internal static HarloweValue StoreVariable(IVariableStore store, string name, bool isTemporary, HarloweValue value, MacroContext context)
    {
      var refusal = UnstorableError(value) ?? RestrictionError(store, name, isTemporary, value, context);
      if (refusal != null) return refusal;
      store.Set(name, isTemporary, NamedForStorage(value, (isTemporary ? "_" : "$") + name));
      context?.VariableWritten(name, isTemporary);
      return null;
    }

    /// <summary>The variable's type restriction refusing <paramref name="value"/>, or null.</summary>
    private HarloweValue RestrictionError(string name, bool isTemporary, HarloweValue value)
      => RestrictionError(_store, name, isTemporary, value, _registry?.Context);

    private static HarloweValue RestrictionError(IVariableStore store, string name, bool isTemporary, HarloweValue value, MacroContext context)
    {
      var restriction = store.GetTypeRestriction(name, isTemporary);
      if (restriction == null) return null;
      string variable = (isTemporary ? "_" : "$") + name;
      if (restriction.Kind == HarloweValueKind.Datatype && restriction.AsDatatype.Name == "const")
      {
        return store.Get(name, isTemporary) != null
          ? HarloweValue.OfError($"I can't alter {variable} because it's been restricted to a constant value.")
          : null;
      }
      return Matches(value, restriction, context)
        ? null
        : HarloweValue.OfError($"I can't set {variable} to {value.ObjectName} because it's been restricted to {restriction.ToSource()}-type data.");
    }

    /// <summary>
    /// A custom macro takes the name of the variable it's stored in, for error
    /// messages. One that's already named is copied first, as reference's
    /// <c>VarRef.set()</c> does, so the variables hold separate macros.
    /// </summary>
    private static HarloweValue NamedForStorage(HarloweValue value, string variable)
    {
      if (value.Kind != HarloweValueKind.CustomMacro) return value;
      var macro = value.AsCustomMacro;
      if (macro.KnownName != null)
      {
        macro = macro.Copy();
        value = HarloweValue.OfCustomMacro(macro);
      }
      macro.KnownName = variable;
      return value;
    }

    /// <summary>A typed variable name, bound variable, hook name or determiner can't be kept in a variable, even inside a collection. Returns reference's error, or null.</summary>
    internal static HarloweValue UnstorableError(HarloweValue value)
    {
      var unstorable = FindUnstorable(value, 0);
      if (unstorable == null) return null;
      return HarloweValue.OfError(ReferenceEquals(unstorable, value)
        ? $"{value.ObjectName} can't be stored."
        : $"{value.ObjectName} can't be stored because it holds {unstorable.ObjectName}.");
    }

    /// <summary>What kind of value this is, for one that can't be stored and isn't a typed variable name.</summary>
    private static string UnstorableTypeName(HarloweValue value)
      => value.Kind == HarloweValueKind.Determiner ? value.AsDeterminer.TypeName
        : value.Kind == HarloweValueKind.VarBind ? InputControls.BoundVariable
        : "a hook name (like ?this)";

    /// <summary>The value, or the first one it holds, that can't be stored: a typed variable name, bound variable, hook name or determiner. Null when there is none.</summary>
    internal static HarloweValue FindUnstorable(HarloweValue value) => FindUnstorable(value, 0);

    private static HarloweValue FindUnstorable(HarloweValue value, int depth)
    {
      if (depth >= MaxMatchDepth) return null;
      switch (value.Kind)
      {
        case HarloweValueKind.TypedVar:
        case HarloweValueKind.HookName:
        case HarloweValueKind.Determiner:
        case HarloweValueKind.VarBind:
          return value;
        case HarloweValueKind.Array:
          var items = value.AsArray;
          for (int i = 0; i < items.Count; i++)
          {
            var found = FindUnstorable(items[i], depth + 1);
            if (found != null) return found;
          }
          return null;
        case HarloweValueKind.Dataset:
          var members = value.AsDataset;
          for (int i = 0; i < members.Count; i++)
          {
            var found = FindUnstorable(members[i], depth + 1);
            if (found != null) return found;
          }
          return null;
        case HarloweValueKind.Datamap:
          foreach (var kv in value.AsDatamap)
          {
            var found = FindUnstorable(kv.Value, depth + 1);
            if (found != null) return found;
          }
          return null;
      }
      return null;
    }

    private void AssignTo(IExpressionNode targetNode, IExpressionNode valueNode, bool bindItToTarget)
    {
      if (targetNode is BinaryOpNode typedTarget && typedTarget.Operator == "-type")
      {
        AssignTyped(typedTarget, valueNode, bindItToTarget);
        return;
      }
      if (!(targetNode is VariableRefNode target))
      {
        AssignToProperty(targetNode, valueNode, bindItToTarget);
        return;
      }
      HarloweValue value;
      if (bindItToTarget)
      {
        // Reference sets `it` to the assignment target's CURRENT value before
        // the right-hand side runs (`setIt` in runner.ts), so `(set: $x to it +
        // 1)` reads $x. It's never restored: after the assignment `it` is still
        // the old value, unless the right side wrote it again, as a comparison
        // does. A target with no value sets the read's error, which only
        // surfaces if something reads `it`.
        _store.SetIt(ReadVariable(target.Name, target.IsTemporary) ?? UnsetError(target));
        value = Evaluate(valueNode);
      }
      else
      {
        value = EvaluateIntoSource(valueNode);
      }
      if (value.IsError) { _result = value; return; }
      _result = WriteVariable(target.Name, target.IsTemporary, value) ?? value;
    }

    /// <summary>
    /// Evaluates the source of a <c>(put:)</c> or <c>(unpack:)</c> and sets
    /// <c>it</c> as the <c>into</c> half of reference's <c>setIt</c> does:
    /// to the value read when the source is read through a <c>VarRef</c>, even
    /// when that is an error, and not otherwise. Each part is evaluated once,
    /// exactly as <see cref="Evaluate"/> would.
    /// </summary>
    private HarloweValue EvaluateIntoSource(IExpressionNode sourceNode)
    {
      var value = ReadThroughRef(sourceNode, out bool madeRef);
      if (madeRef) _store.SetIt(value);
      return value;
    }

    /// <summary>
    /// Evaluates <paramref name="node"/>, and says whether 3.3.9 reads it
    /// through a <c>VarRef</c>: a variable, even an unset one, an identifier
    /// such as <c>visits</c>, or a data name its <c>VarRef.create</c> accepts.
    /// That refuses a name the value can't have, such as <c>(a: 1)'s foo</c>,
    /// <c>0th</c>, a dataset's <c>1st</c> or any name of a number, but checks
    /// no read but the last, so <c>_unset's 1st</c> and
    /// <c>(a: (a: 7))'s 2nd's 1st</c> make one whose read fails. (4.0-unstable
    /// checks every read, which 3.3.9's measured <c>it</c> contradicts.)
    /// </summary>
    private HarloweValue ReadThroughRef(IExpressionNode node, out bool madeRef)
    {
      IExpressionNode containerNode;
      IExpressionNode accessor;
      if (node is BinaryOpNode owner && owner.Operator == "'s")
      {
        containerNode = owner.Left;
        accessor = owner.Right;
      }
      else if (node is BinaryOpNode belonging && belonging.Operator == "of")
      {
        containerNode = belonging.Right;
        accessor = belonging.Left;
      }
      else if (node is UnaryOpNode its && its.Operator == "its")
      {
        containerNode = null;
        accessor = its.Operand;
      }
      else
      {
        madeRef = node is VariableRefNode || (node is IdentifierNode id && IsIdentifier(id.Name));
        return Evaluate(node);
      }

      bool containerRef = false;
      var container = containerNode == null ? ReadIt() : ReadThroughRef(containerNode, out containerRef);
      if (container.IsError)
      {
        madeRef = containerRef;
        return container;
      }
      var result = ResolveProperty(container, accessor, out var key);
      if (key != null && key.IsError) madeRef = false;
      else madeRef = !result.IsError
        || NameCompiles(container, key ?? HarloweValue.OfString(WrittenName(accessor)));
      return result;
    }

    /// <summary>The identifiers reference has, which an unknown bare word isn't.</summary>
    private static bool IsIdentifier(string name)
    {
      switch (name)
      {
        case "it":
        case "pos":
        case "time":
        case "visit":
        case "visits":
        case "turn":
        case "turns":
        case "exit":
        case "exits":
          return true;
        default:
          return false;
      }
    }

    /// <summary>
    /// Whether 3.3.9's <c>compilePropertyIndex</c> accepts <paramref name="key"/>
    /// as a data name of <paramref name="container"/>, once reading it has
    /// failed. A sequence takes a non-zero position or range, <c>random</c>
    /// when it isn't empty, and <c>length</c> and the determiners; a datamap
    /// any name <see cref="CheckDataName"/> accepts; a dataset its length and
    /// determiners, and an array of positions each of its positions.
    /// Numbers, booleans and values with a fixed list of names refuse a name
    /// the read didn't find. Anything else, such as a
    /// changer, makes the <c>VarRef</c>.
    /// </summary>
    private bool NameCompiles(HarloweValue container, HarloweValue key)
    {
      // An array of positions compiles one position at a time, one level
      // deep, so an array inside it is a single name.
      if (key.Kind != HarloweValueKind.Array) return PositionCompiles(container, key);
      var positions = key.AsArray;
      for (int i = 0; i < positions.Count; i++)
        if (!PositionCompiles(container, positions[i])) return false;
      return true;
    }

    /// <summary>One name or position for <see cref="NameCompiles"/>.</summary>
    private bool PositionCompiles(HarloweValue container, HarloweValue key)
    {
      switch (container.Kind)
      {
        case HarloweValueKind.Datamap:
          return CheckDataName(container, key, out _) == null;
        case HarloweValueKind.Array:
        case HarloweValueKind.String:
        {
          if (key.Kind == HarloweValueKind.Number) return key.AsNumber != 0;
          if (key.Kind != HarloweValueKind.String) return false;
          string name = key.AsString;
          if (Ordinals.TryParse(name, out int position, out _)) return position != 0;
          if (Ordinals.TryParseRange(name, out _, out _)) return true;
          if (name == "random")
            return container.Kind == HarloweValueKind.Array ? container.AsArray.Count > 0 : container.AsString.Length > 0;
          return name == "length" || IsDeterminerName(name, ordered: true);
        }
        case HarloweValueKind.Dataset:
          return key.Kind == HarloweValueKind.String && (key.AsString == "length" || IsDeterminerName(key.AsString, ordered: false));
        case HarloweValueKind.Number:
        case HarloweValueKind.Bool:
        case HarloweValueKind.Colour:
        case HarloweValueKind.Gradient:
        case HarloweValueKind.CustomMacro:
        case HarloweValueKind.TypedVar:
        case HarloweValueKind.HookName:
          return false;
        default:
          return true;
      }
    }

    /// <summary>
    /// Assignment into a property-chain target — <c>(set: $person's name to "Bob")</c>,
    /// <c>(put: 5 into $dm's key)</c>, <c>(set: 1st of $arr to 5)</c>. Mirrors
    /// reference Harlowe's <c>set()</c> in <c>ts/internaltypes/varref.ts</c>:
    /// the chain is resolved against current values first, then the write
    /// rebuilds it copy-on-write — every container level is shallow-cloned
    /// before mutation (the per-level clone-and-reassign walk in varref.ts's
    /// <c>#mutateRight</c>), and the rebuilt root goes through the normal
    /// <see cref="IVariableStore.Set"/> so delta capture for save/undo sees
    /// it. Untouched siblings keep their references, as in reference. The
    /// target path is resolved and validated BEFORE the value expression
    /// runs, so an error — anywhere — means zero mutation.
    /// </summary>
    private void AssignToProperty(IExpressionNode targetNode, IExpressionNode valueNode, bool bindItToTarget)
    {
      // `to` is (set:)'s operator and `into` is (put:)'s; name the macro the
      // author wrote in the not-a-variable error, as reference does.
      string macroName = bindItToTarget ? "(set:)" : "(put:)";
      var pathError = ResolveAssignmentTarget(targetNode, macroName, out var root, out var steps, out var oldValue);
      if (pathError != null) { _result = pathError; return; }

      HarloweValue value;
      if (bindItToTarget)
      {
        // As with bare variables, `it` becomes the destination's CURRENT value
        // before the right-hand side runs (reference's setIt on the `to` arm),
        // so `(set: $arr's 1st to it + 1)` increments the element. A new
        // datamap key / append slot sets an error that only surfaces if
        // something reads it: unlike a variable, a missing slot has no
        // default under any profile.
        _store.SetIt(oldValue ?? ItNotSetError());
        value = Evaluate(valueNode);
      }
      else
      {
        value = EvaluateIntoSource(valueNode);
      }
      if (value.IsError) { _result = value; return; }
      FinishPropertyWrite(root, steps, value);
    }

    /// <summary>
    /// The front half of a property write, shared by RHS-evaluating
    /// assignment ((set:)/(put:)) and pre-evaluated assignment ((move:)'s
    /// destination): decompose the chain, read the root, resolve the write
    /// path. Returns the error to surface, or null with the chain captured.
    /// </summary>
    private HarloweValue ResolveAssignmentTarget(IExpressionNode targetNode, string macroName,
        out VariableRefNode root, out List<WriteStep> steps, out HarloweValue oldValue, bool mayLeaveHole = false)
    {
      steps = null;
      oldValue = null;
      if (!TryDecomposeAssignmentTarget(targetNode, out root, out var accessors))
        return HarloweValue.OfError($"I can't {macroName} that value, if it isn't stored in a variable.");
      var rootValue = ReadVariable(root.Name, root.IsTemporary);
      if (rootValue == null) return UnsetError(root);
      steps = new List<WriteStep>(accessors.Count);
      return ResolveWritePath(rootValue, accessors, steps, out oldValue, mayLeaveHole);
    }

    /// <summary>
    /// The back half of a property write: the value-dependent string-slot
    /// checks (one string position takes exactly one code point — the string
    /// branch of reference varref.ts's set()), the copy-on-write rebuild and
    /// the root store write. Like reference's, it leaves <c>it</c> alone.
    /// </summary>
    private void FinishPropertyWrite(VariableRefNode root, List<WriteStep> steps, HarloweValue value)
    {
      var last = steps[steps.Count - 1];
      if (last.Kind == WriteKind.StringPositions)
      {
        if (value.Kind != HarloweValueKind.String)
        {
          _result = HarloweValue.OfError($"I can't put this non-string value, {value.ObjectName}, in a string.");
          return;
        }
        if (CodePointCount(value.AsString) != last.Indices.Count)
        {
          _result = HarloweValue.OfError($"{Capitalised(value.ObjectName)} is not the right length to fit into this string location.");
          return;
        }
      }
      else if (last.Kind == WriteKind.ArrayPositions || last.Kind == WriteKind.DatamapNames)
      {
        // 3.3.9 sets each position to the value's item at the same place. A
        // value that isn't an array or string it sets at a JavaScript key
        // made of the positions, which for one array position is that
        // position, so the value goes there whole, and otherwise names none.
        // Where it has too few items 3.3.9 sets the rest to JavaScript's
        // undefined, which prints "undefined"; here it's an error.
        var items = SingleOrSequenceItems(last, value);
        if (items == null)
        {
          // Nothing changes, but reference's set() still refuses what can't
          // be stored, and a constant.
          _result = UnstorableError(value) ?? RestrictionError(root.Name, root.IsTemporary, steps[0].Container) ?? value;
          return;
        }
        int wanted = last.Kind == WriteKind.DatamapNames ? last.Keys.Count : last.Indices.Count;
        if (items.Count < wanted)
        {
          _result = HarloweValue.OfError($"I can't set {wanted} positions or data names to {value.ObjectName}, because it has only {items.Count} value{(items.Count == 1 ? "" : "s")}.");
          return;
        }
        if (last.Kind == WriteKind.ArrayPositions)
        {
          var holeError = LeftHole(last.Container.AsArray.Count, last.Indices);
          if (holeError != null) { _result = holeError; return; }
        }
      }
      else if (last.Kind == WriteKind.StringIndex)
      {
        if (value.Kind != HarloweValueKind.String)
        {
          _result = HarloweValue.OfError($"I can't put this non-string value, {value.ToSource()}, in a string.");
          return;
        }
        if (CodePointCount(value.AsString) != 1)
        {
          _result = HarloweValue.OfError($"{value.ToSource()} is not the right length to fit into this string location.");
          return;
        }
      }
      var writeError = WriteVariable(root.Name, root.IsTemporary, ApplyWrite(steps, value));
      if (writeError != null) { _result = writeError; return; }
      _result = value;
    }

    /// <summary>
    /// One level of a property-assignment write chain: the container value the
    /// level was resolved against plus the slot to rebuild — a datamap key, a
    /// 1-based array index (<see cref="IsAppend"/> for the Count+1 growth
    /// slot), or a 1-based string code-point index, from-end forms already
    /// converted. Captured by <see cref="ResolveWritePath"/>, consumed
    /// deepest-first by <see cref="ApplyWrite"/>.
    /// </summary>
    private struct WriteStep
    {
      public HarloweValue Container;
      public WriteKind Kind;
      public DataName Key;
      public int Index;
      public bool IsAppend;

      /// <summary>For a (move:) source written from the end (<c>last</c> is 1, <c>2ndlast</c> is 2), which reference recounts against the container at delete time. Zero otherwise.</summary>
      public int FromEndOrdinal;

      /// <summary>The 1-based positions of an array of positions, <c>$a's (a: 1, 3)</c>, in the order written.</summary>
      public List<int> Indices;

      /// <summary>Each of <see cref="Indices"/>' <see cref="FromEndOrdinal"/>, for a (move:) source.</summary>
      public List<int> FromEndOrdinals;

      /// <summary>The data names of an array of them, <c>$d's (a: "a", "b")</c>, in the order written.</summary>
      public List<DataName> Keys;
    }

    /// <summary>
    /// The kind of slot a <see cref="WriteStep"/> rebuilds. The last three are
    /// an array of positions or data names, which take a value's items one
    /// each, in order.
    /// </summary>
    private enum WriteKind { DatamapKey, ArrayIndex, StringIndex, ArrayPositions, StringPositions, DatamapNames }

    /// <summary>
    /// The values an array-of-positions <paramref name="step"/> writes:
    /// <see cref="SequenceItems"/>, or <paramref name="value"/> whole at an
    /// array's one position.
    /// </summary>
    private static List<HarloweValue> SingleOrSequenceItems(WriteStep step, HarloweValue value)
      => SequenceItems(value)
        ?? (step.Kind == WriteKind.ArrayPositions && step.Indices.Count == 1 ? new List<HarloweValue> { value } : null);

    /// <summary>
    /// A value's items, for writing to several positions at once: an array's
    /// values, or a string's characters. Null for any other value.
    /// </summary>
    private static List<HarloweValue> SequenceItems(HarloweValue value)
    {
      if (value.Kind == HarloweValueKind.Array) return value.AsArray;
      if (value.Kind != HarloweValueKind.String) return null;
      var characters = CodePoints.Split(value.AsString);
      var items = new List<HarloweValue>(characters.Count);
      for (int i = 0; i < characters.Count; i++) items.Add(HarloweValue.OfString(characters[i]));
      return items;
    }

    /// <summary>
    /// Writing <paramref name="indices"/> into an array of
    /// <paramref name="count"/> values may lengthen it, in any order, but
    /// must leave no empty position, which 3.3.9 allows but can't then read or
    /// save. Returns the error, or null.
    /// </summary>
    private static HarloweValue LeftHole(int count, List<int> indices)
    {
      int highest = count;
      var named = new HashSet<int>();
      for (int i = 0; i < indices.Count; i++)
      {
        if (indices[i] > highest) highest = indices[i];
        named.Add(indices[i]);
      }
      for (int position = count + 1; position <= highest; position++)
      {
        if (!named.Contains(position))
          return HarloweValue.OfError($"array index {highest} is out of range (1..{position})");
      }
      return null;
    }

    /// <summary>
    /// Walks a property-access chain down its container side to a variable
    /// base: <c>'s</c> keeps its container on the left, <c>of</c> is the
    /// mirrored form with the container on the right. Accessors come back in
    /// application order (the root's accessor first); each stays a whole node
    /// — the accessor side of a <c>'s</c>/<c>of</c> is one computed accessor
    /// even when it is itself an expression, evaluated exactly once later.
    /// False when the base isn't a variable or the node isn't a chain at all.
    /// </summary>
    private static bool TryDecomposeAssignmentTarget(IExpressionNode node, out VariableRefNode root, out List<IExpressionNode> accessors)
    {
      root = null;
      accessors = null;
      var list = new List<IExpressionNode>();
      var cur = node;
      while (cur is BinaryOpNode bin && (bin.Operator == "'s" || bin.Operator == "of"))
      {
        if (bin.Operator == "'s") { list.Add(bin.Right); cur = bin.Left; }
        else { list.Add(bin.Left); cur = bin.Right; }
      }
      if (list.Count == 0 || !(cur is VariableRefNode v)) return false;
      list.Reverse();
      root = v;
      accessors = list;
      return true;
    }

    /// <summary>
    /// <c>bind</c> or <c>2bind</c>: reference's <c>VarBind.create</c>. A chain's
    /// computed names are worked out now, and everything but the last name has
    /// to be there to read, as its <c>compilePropertyChain</c> needs.
    /// </summary>
    private HarloweValue Bind(IExpressionNode operand, bool isTwoWay)
    {
      if (operand is VariableRefNode variable) return BoundTo(variable, variable, isTwoWay);
      if (operand is IdentifierNode) return HarloweValue.OfError("I can't 'bind' identifiers, only variables.");
      if (!TryDecomposeAssignmentTarget(operand, out var root, out var accessors))
      {
        var value = Evaluate(operand);
        return value.IsError ? value : HarloweValue.OfError($"I can only 'bind' a variable, not {value.ObjectName}.");
      }

      // A save is read before its variables are back, and was checked when it was made.
      bool isSave = _registry?.Context != null && _registry.Context.IsRestoringSave;
      IExpressionNode target = root;
      var container = isSave ? null : Evaluate(root);
      for (int i = 0; i < accessors.Count; i++)
      {
        if (container != null && container.IsError) return container;
        var name = BoundName(accessors[i], container, out var error);
        if (error != null) return error;
        target = new BinaryOpNode { Operator = "'s", Left = target, Right = name };
        if (container != null && i < accessors.Count - 1) container = ResolveProperty(container, name);
      }
      return BoundTo(target, root, isTwoWay);
    }

    private HarloweValue BoundTo(IExpressionNode target, VariableRefNode root, bool isTwoWay)
      => HarloweValue.OfVarBind(new VarBindValue(target, root, isTwoWay, root.IsTemporary ? _store.CaptureScopeChain() : null));

    /// <summary>One data name of a bound chain, with its value in place of an expression. <paramref name="container"/> is what it's read from, or null when that isn't known.</summary>
    private IExpressionNode BoundName(IExpressionNode accessor, HarloweValue container, out HarloweValue error)
    {
      error = null;
      string written = WrittenName(accessor);
      var key = written != null ? HarloweValue.OfString(written) : Evaluate(accessor);
      if (key.IsError)
      {
        error = key;
        return null;
      }
      if (container != null && !TakesPropertyArray(container.Kind))
      {
        error = HarloweValue.OfError($"You can't get any data values, let alone {key.ObjectName}, from {container.ObjectName}.");
        return null;
      }
      switch (key.Kind)
      {
        case HarloweValueKind.Number:
          return new LiteralNode { Kind = LiteralKind.Number, Value = key.AsNumber };
        case HarloweValueKind.String:
          if (IsRandomPosition(key, container)) return RandomPosition(container, out error);
          return written != null ? accessor : new LiteralNode { Kind = LiteralKind.String, Value = key.AsString };
        case HarloweValueKind.Array:
          var names = new List<IExpressionNode>();
          foreach (var item in key.AsArray)
          {
            if (item.Kind != HarloweValueKind.Number && item.Kind != HarloweValueKind.String) break;
            if (IsRandomPosition(item, container))
            {
              var position = RandomPosition(container, out error);
              if (error != null) return null;
              names.Add(position);
              continue;
            }
            names.Add(new LiteralNode { Kind = item.Kind == HarloweValueKind.Number ? LiteralKind.Number : LiteralKind.String, Value = item.Raw });
          }
          if (names.Count == key.AsArray.Count) return new MacroCallNode { Name = "a", Arguments = names };
          break;
      }
      error = HarloweValue.OfError($"I can't use {key.ObjectName} as a data name to 'bind'.");
      return null;
    }

    private static bool IsRandomPosition(HarloweValue name, HarloweValue container)
      => name.Kind == HarloweValueKind.String && name.AsString == "random" && container != null
        && (container.Kind == HarloweValueKind.Array || container.Kind == HarloweValueKind.String);

    /// <summary>The position <c>random</c> stands for in a bound chain, which stays the same from then on.</summary>
    private LiteralNode RandomPosition(HarloweValue container, out HarloweValue error)
    {
      bool isArray = container.Kind == HarloweValueKind.Array;
      int count = isArray ? container.AsArray.Count : CodePointCount(container.AsString);
      error = count > 0 ? null : EmptyRandomError(isArray ? "array" : "string");
      return count > 0 ? new LiteralNode { Kind = LiteralKind.Number, Value = (double)RandomIndex(count) } : null;
    }

    /// <summary>A bound variable's value now, or the error reading it gives.</summary>
    internal HarloweValue ReadBound(VarBindValue bind)
    {
      using (bind.Scopes != null ? _store.EnterScopeChain(bind.Scopes, newScope: false) : null)
        return Evaluate(bind.Target);
    }

    /// <summary>Sets a bound variable as an assignment would, and returns the error or null.</summary>
    internal HarloweValue WriteBound(VarBindValue bind, HarloweValue value)
    {
      using (bind.Scopes != null ? _store.EnterScopeChain(bind.Scopes, newScope: false) : null)
      {
        AssignEvaluatedTo(bind.Target, value);
        return _result.IsError ? _result : null;
      }
    }

    /// <summary>
    /// Resolves each accessor of an assignment target against current values,
    /// capturing one <see cref="WriteStep"/> per level and the final slot's
    /// current value in <paramref name="oldValue"/> (null for a new datamap
    /// key or an array append). Pure reads — nothing is mutated here, and a
    /// computed accessor is evaluated exactly once. Intermediate levels use
    /// the read path's rules and wordings (they are reads, as in reference);
    /// the final level applies the <c>canSet</c> rules from reference
    /// varref.ts. One deliberate divergence: an array write allows 1..Count
    /// (replace) plus Count+1 (append — reference's no-hole growth case) and
    /// errors beyond, where reference grows a sparse JS array whose holes
    /// error on read and break its own serialisation.
    /// With <paramref name="mayLeaveHole"/>, for a check before the write, a
    /// position further on passes, since an assignment before it may fill the gap.
    /// Returns the error to surface, or null on success.
    /// </summary>
    private HarloweValue ResolveWritePath(HarloweValue rootValue, List<IExpressionNode> accessors, List<WriteStep> steps, out HarloweValue oldValue, bool mayLeaveHole = false)
    {
      oldValue = null;
      var container = rootValue;
      for (int i = 0; i < accessors.Count; i++)
      {
        if (container.IsError) return container;
        bool isLast = i == accessors.Count - 1;
        var accessor = accessors[i];
        var step = new WriteStep { Container = container };
        HarloweValue child = null;

        switch (container.Kind)
        {
          case HarloweValueKind.Datamap:
          {
            var map = container.AsDatamap;
            var keyValue = WrittenName(accessor) is string written ? HarloweValue.OfString(written) : Evaluate(accessor);
            if (keyValue.IsError) return keyValue;
            if (keyValue.Kind == HarloweValueKind.Array)
            {
              var namesError = ResolveWriteNames(container, keyValue.AsArray, isLast, ref step, out child);
              if (namesError != null) return namesError;
              break;
            }
            var nameError = CheckDataName(container, keyValue, out var key);
            if (nameError != null) return nameError;
            bool exists = map.TryGetValue(key, out var existing);
            // A missing key errors mid-chain but is created by the final
            // write (reference: plain Map.set).
            if (!exists && !isLast) return MissingDataName(key);
            // Reference's canSet, which it applies at every level: a number
            // name can be read, but nothing can be written through one.
            if (key.IsNumber)
              return HarloweValue.OfError($"{Capitalised(container.ObjectName)} can only have string data names, not {keyValue.ObjectName}.");
            step.Kind = WriteKind.DatamapKey;
            step.Key = key;
            if (exists) child = existing;
            break;
          }
          case HarloweValueKind.Array:
          {
            var arr = container.AsArray;
            var arrayKey = WrittenName(accessor) != null ? null : Evaluate(accessor);
            if (arrayKey != null && arrayKey.IsError) return arrayKey;
            if (arrayKey != null && arrayKey.Kind == HarloweValueKind.Array)
            {
              var positionsError = ResolveWritePositions(container, arrayKey.AsArray, isLast, ref step, out child);
              if (positionsError != null) return positionsError;
              break;
            }
            var indexError = ResolveWriteIndex(container, accessor, arrayKey, isLast, "array", arr.Count, out int index);
            if (indexError != null) return indexError;
            step.Kind = WriteKind.ArrayIndex;
            step.Index = index;
            if (isLast && index == arr.Count + 1)
            {
              step.IsAppend = true;
            }
            else if (index >= 1 && index <= arr.Count)
            {
              child = arr[index - 1];
            }
            else if (!isLast || index < 1 || !mayLeaveHole)
            {
              int upper = isLast ? arr.Count + 1 : arr.Count;
              return HarloweValue.OfError($"array index {index} is out of range (1..{upper})");
            }
            break;
          }
          case HarloweValueKind.String:
          {
            string s = container.AsString;
            int count = CodePointCount(s);
            var stringKey = WrittenName(accessor) != null ? null : Evaluate(accessor);
            if (stringKey != null && stringKey.IsError) return stringKey;
            if (stringKey != null && stringKey.Kind == HarloweValueKind.Array)
            {
              var positionsError = ResolveWritePositions(container, stringKey.AsArray, isLast, ref step, out child);
              if (positionsError != null) return positionsError;
              break;
            }
            var indexError = ResolveWriteIndex(container, accessor, stringKey, isLast, "string", count, out int index);
            if (indexError != null) return indexError;
            if (index < 1 || index > count)
              return HarloweValue.OfError($"string index {index} is out of range (1..{count})");
            step.Kind = WriteKind.StringIndex;
            step.Index = index;
            child = IndexString(s, index);
            break;
          }
          case HarloweValueKind.Colour:
            // Colours are immutable; reference's canSet catch-all.
            return HarloweValue.OfError("I can't modify the colour");
          case HarloweValueKind.Gradient:
            return HarloweValue.OfError("I can't modify a gradient");
          default:
          {
            string desc;
            if (WrittenName(accessor) is string written) desc = $"'{written}'";
            else
            {
              var keyValue = Evaluate(accessor);
              if (keyValue.IsError) return keyValue;
              desc = DescribeKey(keyValue);
            }
            return HarloweValue.OfError($"a {container.Kind} doesn't have data names, let alone {desc}");
          }
        }

        steps.Add(step);
        if (isLast) { oldValue = child; return null; }
        container = child;
      }
      return HarloweValue.OfError("missing assignment target accessor");
    }

    /// <summary>
    /// Resolves one array/string write accessor to a 1-based index (from-end
    /// forms converted against <paramref name="count"/>; bounds NOT checked —
    /// the caller applies its own replace/append rule). <paramref name="key"/>
    /// is the accessor's value when it's computed, null for a written name; a
    /// computed string is read as a name, as reference's
    /// <c>compilePropertyIndex</c> reads it. Returns the error to surface, or
    /// null. <c>length</c> is unassignable at any level of a write chain;
    /// <c>random</c> draws a fresh in-range position (reference compiles it to
    /// a concrete index before canSet ever sees it, which is why reference
    /// also allows assigning through it); a non-position name gets reference's
    /// canSet wording when it is the slot being assigned, the read path's
    /// unknown-property wording mid-chain. A negative number counts from the
    /// end.
    /// </summary>
    private HarloweValue ResolveWriteIndex(HarloweValue container, IExpressionNode accessor, HarloweValue key, bool isLast, string containerNoun, int count, out int index)
    {
      index = 0;
      string name = WrittenName(accessor) ?? (key.Kind == HarloweValueKind.String ? key.AsString : null);
      if (name != null) return ResolveWriteName(container, name, isLast, containerNoun, count, out index);
      if (key.Kind != HarloweValueKind.Number)
        return isLast
          ? HarloweValue.OfError($"the {containerNoun} can only have position data names ('3rd', '1st', (5), etc.), not {DescribeKey(key)}.")
          : HarloweValue.OfError($"{containerNoun} index must be a Number, not a {key.Kind}");
      double n = key.AsNumber;
      if (n == 0) return ZerothError(container);
      if (n != System.Math.Floor(n))
        return HarloweValue.OfError($"{containerNoun} index must be a whole number; got {HarloweValue.FormatNumber(n)}");
      index = n < 0 && -n <= count ? count + (int)n + 1 : (int)n;
      return null;
    }

    /// <summary>The name half of <see cref="ResolveWriteIndex"/>: <c>last</c>, <c>2nd</c>, <c>random</c> and the like.</summary>
    private HarloweValue ResolveWriteName(HarloweValue container, string name, bool isLast, string containerNoun, int count, out int index)
    {
      index = 0;
      if (name == "length" || IsDeterminerName(name, ordered: true))
        return HarloweValue.OfError($"I can't forcibly alter the '{name}' of the {containerNoun}.");
      if (name == "random")
      {
        if (count == 0)
          return EmptyRandomError(containerNoun);
        index = RandomIndex(count);
        return null;
      }
      if (!Ordinals.TryParse(name, out int ordIdx, out bool fromEnd))
        return isLast
          ? HarloweValue.OfError($"the {containerNoun} can only have position data names ('3rd', '1st', (5), etc.), not '{name}'.")
          : HarloweValue.OfError($"{containerNoun} has no property '{name}'");
      // Reference's compilePropertyIndex refuses 0th and 0thlast alike, so
      // 0thlast can't name the slot past the end.
      if (ordIdx == 0) return NoZerothError(container);
      index = fromEnd ? count - ordIdx + 1 : ordIdx;
      return null;
    }

    /// <summary>
    /// An array of positions as a write target, <c>(set: $a's (a: 1, 3) to (a: 8, 9))</c>:
    /// each position is resolved as it would be alone, and
    /// <paramref name="child"/> gets the values there now, as an array or a
    /// string, or null when the last level adds a position. Mid-chain every
    /// position must hold a value, since what's written below comes back up
    /// through them, as reference's set() writes the changed values back.
    /// </summary>
    private HarloweValue ResolveWritePositions(HarloweValue container, List<HarloweValue> positions, bool isLast, ref WriteStep step, out HarloweValue child)
    {
      child = null;
      bool isString = container.Kind == HarloweValueKind.String;
      string noun = isString ? "string" : "array";
      int count = isString ? CodePointCount(container.AsString) : container.AsArray.Count;
      var indices = new List<int>(positions.Count);
      bool allThere = true;
      for (int i = 0; i < positions.Count; i++)
      {
        var position = positions[i];
        if (position.Kind != HarloweValueKind.String && position.Kind != HarloweValueKind.Number)
          return PositionNameError(container, position);
        var indexError = ResolveWriteIndex(container, null, position, true, noun, count, out int index);
        if (indexError != null) return indexError;
        if (index < 1 || (index > count && (isString || !isLast)))
          return HarloweValue.OfError($"{noun} index {index} is out of range (1..{count})");
        if (index > count) allThere = false;
        indices.Add(index);
      }
      step.Kind = isString ? WriteKind.StringPositions : WriteKind.ArrayPositions;
      step.Indices = indices;
      if (!allThere) return null;
      if (isString)
      {
        var characters = CodePoints.Split(container.AsString);
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < indices.Count; i++) text.Append(characters[indices[i] - 1]);
        child = HarloweValue.OfString(text.ToString());
      }
      else
      {
        var values = new List<HarloweValue>(indices.Count);
        for (int i = 0; i < indices.Count; i++) values.Add(container.AsArray[indices[i] - 1]);
        child = HarloweValue.OfArray(values);
      }
      return null;
    }

    /// <summary>
    /// An array of data names as a write target, <c>(set: $d's (a: "a", "b") to (a: 8, 9))</c>:
    /// each must be a string, and the last level may add one. <paramref name="child"/>
    /// gets the values there now, or null when a name is new.
    /// </summary>
    private HarloweValue ResolveWriteNames(HarloweValue container, List<HarloweValue> names, bool isLast, ref WriteStep step, out HarloweValue child)
    {
      child = null;
      var map = container.AsDatamap;
      var keys = new List<DataName>(names.Count);
      var values = new List<HarloweValue>(names.Count);
      for (int i = 0; i < names.Count; i++)
      {
        var nameError = CheckDataName(container, names[i], out var key);
        if (nameError != null) return nameError;
        bool exists = map.TryGetValue(key, out var existing);
        if (!exists && !isLast) return MissingDataName(key);
        if (key.IsNumber)
          return HarloweValue.OfError($"{Capitalised(container.ObjectName)} can only have string data names, not {names[i].ObjectName}.");
        keys.Add(key);
        if (exists) values.Add(existing);
      }
      step.Kind = WriteKind.DatamapNames;
      step.Keys = keys;
      if (values.Count == keys.Count) child = HarloweValue.OfArray(values);
      return null;
    }

    // Describes a computed accessor key for a write-path error: string keys
    // read as names, everything else by kind.
    private static string DescribeKey(HarloweValue key)
      => key.Kind == HarloweValueKind.String ? $"'{key.AsString}'" : $"a {key.Kind}";

    /// <summary>
    /// Rebuilds the resolved chain around <paramref name="value"/>, deepest
    /// level first: each container is shallow-cloned, the new child installed,
    /// and the clone becomes the next level up's child — the copy-on-write
    /// walk of reference varref.ts's <c>#mutateRight</c>. Returns the rebuilt
    /// root value for the store write. Untouched siblings keep their
    /// references, which is what keeps the clones cheap.
    /// </summary>
    private static HarloweValue ApplyWrite(List<WriteStep> steps, HarloweValue value)
    {
      var child = value;
      for (int i = steps.Count - 1; i >= 0; i--)
      {
        var step = steps[i];
        switch (step.Kind)
        {
          case WriteKind.DatamapKey:
          {
            var map = new Dictionary<DataName, HarloweValue>(step.Container.AsDatamap);
            map[step.Key] = child;
            child = HarloweValue.OfDatamap(map);
            break;
          }
          case WriteKind.ArrayIndex:
          {
            var arr = new List<HarloweValue>(step.Container.AsArray);
            if (step.IsAppend) arr.Add(child);
            else arr[step.Index - 1] = child;
            child = HarloweValue.OfArray(arr);
            break;
          }
          case WriteKind.ArrayPositions:
          {
            // Each position takes the item at its place in the value, which
            // FinishPropertyWrite has checked has enough of them and leaves no
            // empty position. Mid-chain, the value is what was read through
            // these positions, changed below.
            var arr = new List<HarloweValue>(step.Container.AsArray);
            var items = SingleOrSequenceItems(step, child);
            for (int j = 0; j < step.Indices.Count; j++)
            {
              int index = step.Indices[j];
              while (arr.Count < index) arr.Add(null);
              arr[index - 1] = items[j];
            }
            child = HarloweValue.OfArray(arr);
            break;
          }
          case WriteKind.StringPositions:
          {
            var characters = CodePoints.Split(step.Container.AsString);
            var replacements = CodePoints.Split(child.AsString);
            for (int j = 0; j < step.Indices.Count; j++) characters[step.Indices[j] - 1] = replacements[j];
            child = HarloweValue.OfString(string.Concat(characters));
            break;
          }
          case WriteKind.DatamapNames:
          {
            var map = new Dictionary<DataName, HarloweValue>(step.Container.AsDatamap);
            var items = SequenceItems(child);
            for (int j = 0; j < step.Keys.Count; j++) map[step.Keys[j]] = items[j];
            child = HarloweValue.OfDatamap(map);
            break;
          }
          default:
            // StringIndex: child is always a String here — a string's element
            // is a one-code-point string, and the deepest level's value was
            // gated by the caller's string-slot checks.
            child = HarloweValue.OfString(CodePoints.ReplaceAt(step.Container.AsString, step.Index, child.AsString));
            break;
        }
      }
      return child;
    }

    /// <summary>
    /// Reference's assignment-discipline pre-pass: the typeChecker halves of
    /// (set:)/(put:)/(move:)/(unpack:) in <c>ts/macrolib/commands.ts</c>
    /// check every argument BEFORE any argument runs, so
    /// <c>(set: $a to 1, 5 into $b)</c> assigns nothing at all. Two checks
    /// per argument: the assignment operator (a non-assignment argument is
    /// rejected too, reference's AssignmentRequest type signature), and the
    /// destination's shape — reference's XOR gate: (set:)/(put:) reject a
    /// pattern-shaped destination, (unpack:) requires one. Returns the error,
    /// or null when the macro isn't one of the four or every argument passes.
    /// </summary>
    public HarloweValue ValidateAssignmentOperators(string macroName, List<IExpressionNode> args)
    {
      if (args == null || args.Count == 0) return null;
      if (!IsAssignmentMacro(macroName)) return null;
      string name = MacroNames.Normalize(macroName);
      for (int i = 0; i < args.Count; i++)
      {
        var bin = args[i] as BinaryOpNode;
        string op = bin != null && (bin.Operator == "to" || bin.Operator == "into") ? bin.Operator : null;
        // `to` keeps its destination on the left, `into` on the right.
        var dest = op == "to" ? bin.Left : op == "into" ? bin.Right : null;
        switch (name)
        {
          case "set":
            if (op == "into") return HarloweValue.OfError("Please say 'to' when using the (set:) macro.");
            if (op == null) return HarloweValue.OfError("(set:) requires a 'to' assignment for each of its arguments.");
            if (IsPatternShapedDest(dest))
              return HarloweValue.OfError("Please use the (set:) macro with just single variables to the left of 'to'.");
            break;
          case "put":
            if (op == "to") return HarloweValue.OfError("Please say 'into' when using the (put:) or (unpack:) macro.");
            if (op == null) return HarloweValue.OfError("(put:) requires an 'into' assignment for each of its arguments.");
            if (IsPatternShapedDest(dest))
              return HarloweValue.OfError("Please use the (put:) macro with just single variables to the right of 'into'.");
            break;
          case "unpack":
            if (op == "to") return HarloweValue.OfError("Please say 'into' when using the (put:) or (unpack:) macro.");
            if (op == null) return HarloweValue.OfError("(unpack:) requires an 'into' assignment for each of its arguments.");
            if (!IsPatternShapedDest(dest))
              return HarloweValue.OfError("Please use the (unpack:) macro with arrays, datamaps or string patterns containing variables to the right of 'into'.");
            break;
          default:
            if (op == "to") return HarloweValue.OfError("Please say 'into' when using the (move:) macro.");
            if (op == null) return HarloweValue.OfError("(move:) requires an 'into' assignment for each of its arguments.");
            break;
        }
      }
      return null;
    }

    private static bool IsAssignmentMacro(string macroName)
    {
      if (macroName == null) return false;
      string name = MacroNames.Normalize(macroName);
      return name == "set" || name == "put" || name == "move" || name == "unpack";
    }

    /// <summary>One assignment of several, ready to be made.</summary>
    private struct PendingAssignment
    {
      /// <summary>Where it goes, with its computed data names worked out.</summary>
      public IExpressionNode Target;

      /// <summary>The target's type and variable, when it has a <c>-type</c>.</summary>
      public TypedVarValue Typed;

      /// <summary>What to store, or null when <see cref="Source"/> says.</summary>
      public HarloweValue Value;

      /// <summary>A variable or data name that's only read when it's this one's turn.</summary>
      public IExpressionNode Source;
    }

    /// <summary>
    /// The arguments of a <c>(set:)</c>, <c>(put:)</c>, <c>(unpack:)</c> or
    /// <c>(move:)</c> with more than one. Reference makes an
    /// <c>AssignmentRequest</c> of each and then runs them in order, so
    /// <c>(set: $a to 1, $b to $a + 1)</c> adds to the old <c>$a</c>, and an
    /// error in any of them leaves every variable alone. A source that's only a
    /// variable or data name stays a <c>VarRef</c>, read when it's its turn:
    /// <c>(set: $a to 1, $b to $a)</c> gives both 1.
    /// </summary>
    private HarloweValue AssignInTurn(string name, List<IExpressionNode> arguments, List<HarloweValue> into)
    {
      var pending = new List<PendingAssignment>(arguments.Count);
      for (int i = 0; i < arguments.Count; i++)
      {
        if (!(arguments[i] is BinaryOpNode node)) return HarloweValue.OfError($"({name}:) requires an assignment for each of its arguments.");
        var error = PrepareAssignment(name, node, out var assignment);
        if (error != null) return error;
        pending.Add(assignment);
      }

      // Making them doesn't change what `it` is.
      var it = _store.It;
      HarloweValue failure = null;
      for (int i = 0; i < pending.Count && failure == null; i++)
      {
        Assign(name, pending[i]);
        if (_result.IsError) failure = _result;
        else into.Add(_result);
      }
      _store.SetIt(it);
      return failure;
    }

    private void Assign(string name, PendingAssignment assignment)
    {
      if (name == "move")
      {
        MoveAssign(new BinaryOpNode { Operator = "into", Left = assignment.Source, Right = assignment.Target });
        return;
      }
      var value = assignment.Value ?? Evaluate(assignment.Source);
      if (value.IsError) _result = value;
      else if (name == "unpack") ExecutePattern(assignment.Target, value, null, null);
      else if (assignment.Typed != null) _result = StoreTyped(assignment.Typed, value) ?? value;
      else AssignEvaluatedTo(assignment.Target, value);
    }

    /// <summary>Works out one assignment without making it. Returns the error that stops them all, or null.</summary>
    private HarloweValue PrepareAssignment(string name, BinaryOpNode node, out PendingAssignment assignment)
    {
      bool isSet = name == "set";
      var targetNode = isSet ? node.Left : node.Right;
      var sourceNode = isSet ? node.Right : node.Left;
      assignment = new PendingAssignment { Target = targetNode };

      HarloweValue old = null;
      if (targetNode is BinaryOpNode typedTarget && typedTarget.Operator == "-type")
      {
        var typed = EvaluateTypedVar(typedTarget);
        if (typed.IsError) return typed;
        assignment.Typed = typed.AsTypedVar;
        var variable = new VariableRefNode { Name = assignment.Typed.Name, IsTemporary = assignment.Typed.IsTemporary };
        old = ReadVariable(variable.Name, variable.IsTemporary) ?? UnsetError(variable);
      }
      else if (targetNode is VariableRefNode variable) old = ReadVariable(variable.Name, variable.IsTemporary) ?? UnsetError(variable);
      else if (!IsPatternShapedDest(targetNode))
      {
        assignment.Target = WithNamesWorkedOut(targetNode);
        var error = ResolveAssignmentTarget(assignment.Target, "(" + name + ":)", out _, out _, out old, mayLeaveHole: true);
        if (error != null) return error;
      }

      if (isSet) _store.SetIt(old ?? ItNotSetError());
      sourceNode = WithNamesWorkedOut(sourceNode);
      var value = ReadThroughRef(sourceNode, out bool madeRef);
      if (!isSet && madeRef) _store.SetIt(value);
      if (name == "move" || (madeRef && (sourceNode is VariableRefNode || TryDecomposeAssignmentTarget(sourceNode, out _, out _))))
      {
        assignment.Source = sourceNode;
        return value.IsError && !madeRef ? value : null;
      }
      assignment.Value = value;
      return value.IsError ? value : null;
    }

    /// <summary>
    /// A variable's data name with each computed part, such as <c>($i)</c> or
    /// <c>random</c>, replaced by what it comes to now. Any other node, and a
    /// part that can't be read, comes back as it is.
    /// </summary>
    private IExpressionNode WithNamesWorkedOut(IExpressionNode node)
    {
      if (!TryDecomposeAssignmentTarget(node, out var root, out var accessors)) return node;
      bool isComputed = false;
      for (int i = 0; i < accessors.Count; i++)
      {
        string written = WrittenName(accessors[i]);
        isComputed |= written == null || written == "random";
      }
      if (!isComputed) return node;

      IExpressionNode workedOut = root;
      var container = Evaluate(root);
      for (int i = 0; i < accessors.Count; i++)
      {
        var name = accessors[i];
        if (container != null && !container.IsError)
        {
          name = BoundName(name, container, out var error);
          if (error != null) name = accessors[i];
          container = i < accessors.Count - 1 ? ResolveProperty(container, name) : null;
        }
        workedOut = new BinaryOpNode { Operator = "'s", Left = workedOut, Right = name };
      }
      return workedOut;
    }

    /// <summary>
    /// A destructuring pattern in the AST: a literal <c>(a:)</c>, <c>(dm:)</c>
    /// or string pattern call, or a spread one, in destination position. Reference's shared set/put/unpack
    /// registration keys its XOR dest-shape gate off this — (set:)/(put:)
    /// reject it, (unpack:) requires it; every other destination shape keeps
    /// its own downstream error.
    /// </summary>
    private static bool IsPatternShapedDest(IExpressionNode node)
    {
      bool isSpread = node is UnaryOpNode spread && spread.Operator == "...";
      if (!((isSpread ? ((UnaryOpNode)node).Operand : node) is MacroCallNode call)) return false;
      string n = MacroNames.Normalize(call.Name);
      return Macros.PatternMacro.IsPatternMacro(n) || !isSpread && (n == "a" || n == "array" || n == "dm" || n == "datamap");
    }

    /// <summary>
    /// Evaluates one argument of a macro call. A (move:) <c>into</c> argument
    /// executes move semantics — copy the source, then delete a
    /// data-structure source slot — and an (unpack:) <c>into</c> argument
    /// destructures the source into its pattern, instead of the plain
    /// (put:)-style assignment the generic <c>into</c> operator performs;
    /// every other macro's arguments evaluate normally. Callers pre-scan the
    /// whole list with <see cref="ValidateAssignmentOperators"/> first.
    /// </summary>
    public HarloweValue EvaluateMacroArgument(string macroName, IExpressionNode arg)
    {
      if (arg is BinaryOpNode assign && assign.Operator == "into")
      {
        string name = MacroNames.Normalize(macroName);
        if (name == "move" || name == "unpack")
        {
          if (name == "move") MoveAssign(assign);
          else UnpackAssign(assign);
          return _result ?? HarloweValue.OfError("expression produced no value");
        }
      }
      return Evaluate(arg);
    }

    /// <summary>
    /// Evaluates a macro's whole argument list into <paramref name="into"/>,
    /// expanding each top-level <c>...</c> spread in place — reference's
    /// <c>spreadArguments</c> in <c>ts/macros.ts</c>, which runs before arity
    /// and type checks, so a spread can supply any number of arguments.
    /// Returns the first error, or null.
    /// </summary>
    public HarloweValue EvaluateMacroArguments(string macroName, List<IExpressionNode> arguments, List<HarloweValue> into)
    {
      // So no assignment is made while a dialog is open.
      if (_registry?.Context?.Dialog != null) return MacroContext.Waiting;
      if (arguments.Count > 1 && IsAssignmentMacro(macroName)) return AssignInTurn(MacroNames.Normalize(macroName), arguments, into);
      for (int i = 0; i < arguments.Count; i++)
      {
        if (arguments[i] is UnaryOpNode spread && spread.Operator == "...")
        {
          var spreadError = SpreadInto(spread.Operand, into);
          if (spreadError != null) return spreadError;
          continue;
        }
        var value = EvaluateMacroArgument(macroName, arguments[i]);
        if (value.IsError) return value;
        into.Add(value);
      }
      return null;
    }

    /// <summary>
    /// Calls the custom macro held in the variable <paramref name="name"/> names
    /// (<c>$m</c> or <c>_m</c>), reference's <c>variableCall</c> branch in
    /// <c>ts/twinescript/runner.ts</c>: an unreadable variable is the error, and
    /// the arguments then evaluate and spread like any macro's. Reads the
    /// variable through the profile's unset rule, so an unset <c>$m</c> under
    /// Harlowe 3 is the number 0 and fails as "isn't a custom macro".
    /// </summary>
    internal HarloweValue CallCustomMacro(string name, List<IExpressionNode> arguments)
    {
      bool isTemporary = name[0] == '_';
      string variable = name.Substring(1);
      var target = ReadVariable(variable, isTemporary);
      if (target == null)
        return HarloweValue.OfError(isTemporary
          ? $"There isn't a temp variable named _{variable} in this place."
          : $"${variable} is not set");

      var args = new List<HarloweValue>(arguments.Count);
      var argumentError = EvaluateMacroArguments(null, arguments, args);
      if (argumentError != null) return argumentError;

      var registry = _macros as MacroRegistry;
      if (registry == null || registry.Context == null)
        return HarloweValue.OfError("custom macros can't run without a macro registry");
      return CustomMacroRunner.Call(target, args, registry, registry.Context);
    }

    /// <summary>
    /// Appends the items of a spread operand: an array's elements, a dataset's
    /// values in sorted order, or a string's code points (JS spreads strings by
    /// code point). A datatype becomes its spread form, like <c>...num</c>.
    /// Returns the error, or null.
    /// </summary>
    private HarloweValue SpreadInto(IExpressionNode operand, List<HarloweValue> into)
    {
      var value = Evaluate(operand);
      if (value.IsError) return value;
      switch (value.Kind)
      {
        case HarloweValueKind.Array:
          if (into.Count + value.AsArray.Count > MaxTogether) return TooManyValues();
          into.AddRange(value.AsArray);
          return null;
        case HarloweValueKind.Dataset:
          if (into.Count + value.AsDataset.Count > MaxTogether) return TooManyValues();
          into.AddRange(Datasets.SpreadOrder(value.AsDataset));
          return null;
        case HarloweValueKind.String:
          if (into.Count + CodePoints.Count(value.AsString) > MaxTogether) return TooManyValues();
          var characters = CodePoints.Split(value.AsString);
          for (int i = 0; i < characters.Count; i++) into.Add(HarloweValue.OfString(characters[i]));
          return null;
        case HarloweValueKind.Datatype:
          into.Add(HarloweValue.OfDatatype(value.AsDatatype.AsSpread()));
          return null;
        default:
          return HarloweValue.OfError($"I can't spread out a {value.Kind}, because it is not a string, dataset, or array.");
      }
    }

    /// <summary>
    /// Executes one (move:) argument — <c>source into dest</c> — per
    /// reference's <c>AssignmentRequest.set(true)</c> in
    /// <c>ts/datatypes/assignmentrequest.ts</c>: read the source, assign the
    /// destination, then delete the source. A data-structure slot is spliced
    /// out (array position, datamap key, string character) and a whole variable
    /// is removed, as real 3.3.9 and 4.0 do, whatever the (move:) article says.
    /// The deletion re-fetches the containers from the store after the
    /// assignment (reference's delete() re-walks its compiled chain), with keys
    /// and indices frozen at the initial resolve so computed accessors run
    /// exactly once. A destination error aborts before any deletion. A deletion
    /// that can't happen is skipped silently, because reference ignores what
    /// <c>src.delete()</c> returns, so moving <c>length</c> or a colour data
    /// name just copies it.
    /// </summary>
    private void MoveAssign(BinaryOpNode node)
    {
      VariableRefNode srcRoot;
      HarloweValue value;
      bool deletable = true;
      List<WriteStep> frozen;
      if (node.Left is VariableRefNode srcVar)
      {
        srcRoot = srcVar;
        value = ReadVariable(srcVar.Name, srcVar.IsTemporary);
        if (value == null)
        {
          // Reference's VarRef for an unset variable is made, and its read
          // fails, so `it` holds that error.
          _result = UnsetError(srcVar);
          _store.SetIt(_result);
          return;
        }
        frozen = new List<WriteStep>();
      }
      else if (TryDecomposeAssignmentTarget(node.Left, out srcRoot, out var srcAccessors))
      {
        var srcRootValue = ReadVariable(srcRoot.Name, srcRoot.IsTemporary);
        if (srcRootValue == null) { _result = UnsetError(srcRoot); return; }
        frozen = new List<WriteStep>(srcAccessors.Count);
        var readError = ResolveSourcePath(srcRootValue, srcAccessors, frozen, out value, out deletable);
        if (readError != null) { _result = readError; return; }
      }
      else
      {
        _result = HarloweValue.OfError("I can't (move:) that value, if it isn't stored in a variable.");
        return;
      }

      // `into` sets `it` to its source when the source is a variable
      // (`setIt` in runner.ts), as a (move:)'s always is. A failed read through
      // a data name leaves `it` alone here, and the source is read before a
      // computed destination is: reference reads the destination first, and
      // sets `it` to a read error when only the last name failed.
      _store.SetIt(value);

      if (IsPatternShapedDest(node.Right))
      {
        // A pattern deletes one level deeper, from inside the collection, so
        // the variable itself stays. An undeletable source reads as a scalar,
        // which fails the pattern match before anything could be deleted.
        ExecutePattern(node.Right, value, deletable ? srcRoot : null, deletable ? frozen : null);
        return;
      }

      AssignEvaluatedTo(node.Right, value);
      if (_result.IsError) return;
      if (deletable)
      {
        var deleteError = DeleteSource(srcRoot, frozen);
        if (deleteError != null) { _result = deleteError; return; }
      }
      _result = value;
    }

    /// <summary>
    /// The delete tail of a (move:). An empty <paramref name="frozen"/> path
    /// means the whole variable. Otherwise the root is re-fetched, the path is
    /// re-resolved against the post-assignment store, and the slot is spliced
    /// out via <see cref="ApplyDelete"/>, with the rebuilt root written to the
    /// current scope as reference's delete() does. If the assignment reshaped
    /// the source so the slot can't be reached, nothing is deleted. A path
    /// through a string is an error, because reference's writeback into the
    /// immutable string throws. Returns that error, or null.
    ///
    /// <para>A variable with a type restriction keeps its value. 3.3.9's
    /// <c>delete()</c> calls <c>canSet</c> with no value, which a restriction
    /// refuses at the variable level, and <c>(move:)</c> ignores the refusal.
    /// 4.0 made this delete, so it's recorded as a version difference.</para>
    /// </summary>
    private HarloweValue DeleteSource(VariableRefNode srcRoot, List<WriteStep> frozen)
    {
      bool restricted = _store.GetTypeRestriction(srcRoot.Name, srcRoot.IsTemporary) != null;
      if (frozen.Count == 0)
      {
        if (!restricted) _store.Delete(srcRoot.Name, srcRoot.IsTemporary);
        return null;
      }
      var freshRoot = _store.Get(srcRoot.Name, srcRoot.IsTemporary);
      if (freshRoot == null) return null;
      var steps = new List<WriteStep>(frozen.Count);
      if (!TryReresolveForDelete(freshRoot, frozen, steps, out bool throughString)) return null;
      if (throughString)
        return HarloweValue.OfError("I can't move a value out of a character of a string, because a string's characters can't be changed individually.");
      if (!restricted)
      {
        _store.SetInCurrentScope(srcRoot.Name, srcRoot.IsTemporary, ApplyDelete(steps));
        _registry?.Context?.VariableWritten(srcRoot.Name, srcRoot.IsTemporary);
      }
      return null;
    }

    /// <summary>
    /// Executes one (unpack:) argument — <c>source into pattern</c>. The
    /// source is a plain read (unpack never deletes); the pattern walk and
    /// reversed execution live in <see cref="Destructure"/> and
    /// <see cref="ExecutePattern"/>. The pre-scan guarantees the destination
    /// is pattern-shaped.
    /// </summary>
    private void UnpackAssign(BinaryOpNode node)
    {
      var source = EvaluateIntoSource(node.Left);
      if (source.IsError) { _result = source; return; }
      ExecutePattern(node.Right, source, null, null);
    }

    /// <summary>
    /// One variable slot matched by a destructuring pattern: the destination
    /// AST (a variable or property chain), the source value bound to it, and
    /// — when the source lives in a variable — the frozen accessor path to
    /// its slot, for (move:)'s per-binding deletion.
    /// </summary>
    private struct PatternBinding
    {
      public IExpressionNode DestNode;
      public HarloweValue Value;
      public List<WriteStep> SrcSteps;

      /// <summary>For a spread position, one source path per gathered value, in ascending order.</summary>
      public List<List<WriteStep>> RestSteps;

      /// <summary>Set when the destination is a typed variable, which then also records its type.</summary>
      public TypedVarValue Typed;
    }

    /// <summary>
    /// Destructures <paramref name="source"/> against a pattern destination
    /// and executes the bindings in reverse — reference reverses so (move:)'s
    /// successive deletes can't shift array positions (it also means the
    /// first occurrence wins when one variable appears twice in a pattern).
    /// Each binding assigns via <see cref="AssignEvaluatedTo"/>, then — when
    /// the source lives in <paramref name="srcRoot"/> and the binding carries
    /// a slot path — deletes the source slot. A pattern that bound nothing
    /// (all positions were literals) is reference's "can't store" error.
    /// The caller has already set <c>it</c>, if the source is a variable.
    /// </summary>
    private void ExecutePattern(IExpressionNode pattern, HarloweValue source, VariableRefNode srcRoot, List<WriteStep> srcSteps)
    {
      var bindings = new List<PatternBinding>();
      var err = Destructure(pattern, source, srcSteps, bindings);
      if (err != null) { _result = err; return; }
      if (bindings.Count == 0)
      {
        string noun = source.Kind == HarloweValueKind.Datamap ? "datamap" : source.Kind == HarloweValueKind.String ? "string" : "array";
        _result = HarloweValue.OfError($"I can't store a new value inside the {noun} that isn't in a variable.");
        return;
      }
      for (int i = bindings.Count - 1; i >= 0; i--)
      {
        var binding = bindings[i];
        if (binding.Typed != null)
        {
          var typedError = StoreTyped(binding.Typed, binding.Value);
          if (typedError != null) { _result = typedError; return; }
        }
        else
        {
          AssignEvaluatedTo(binding.DestNode, binding.Value);
          if (_result.IsError) return;
        }
        if (srcRoot == null) continue;
        if (binding.SrcSteps != null && binding.SrcSteps.Count > 0)
        {
          var deleteError = DeleteSource(srcRoot, binding.SrcSteps);
          if (deleteError != null) { _result = deleteError; return; }
        }
        // A spread position's slots go highest first, so one delete can't shift the next.
        for (int r = (binding.RestSteps?.Count ?? 0) - 1; r >= 0; r--)
        {
          var deleteError = DeleteSource(srcRoot, binding.RestSteps[r]);
          if (deleteError != null) { _result = deleteError; return; }
        }
      }
      _result = source;
    }

    /// <summary>
    /// The recursive pattern walk of reference's <c>destructure()</c> in
    /// <c>ts/datatypes/assignmentrequest.ts</c>, over AST shapes instead of
    /// VarRef-bearing values: <c>(a:)</c>/<c>(dm:)</c> calls recurse
    /// positionally / by key (datamap-pattern keys evaluate normally, so a
    /// <c>$var</c> key uses its value — saner than reference's degenerate
    /// VarRef-as-Map-key there), variables and property chains become
    /// bindings, and any other position evaluates and must <c>matches</c> the
    /// source value — so a bare datatype there is a check that binds nothing
    /// (<c>(a: num, $x)</c>), as in reference. A typed variable binds after its
    /// type is checked, and a spread one (<c>...num-type _x</c>) gathers a run of
    /// matching values. A string pattern's typed variables each take the text
    /// they matched, which (move:) leaves in the source.
    /// Extra source values beyond the pattern are ignored, as in reference.
    /// <paramref name="srcSteps"/> is the frozen accessor path from the
    /// source root to <paramref name="source"/> — null when the source isn't
    /// in a variable — extended per level so (move:) knows each binding's
    /// delete path (reference's "VarRef of one level deeper"). Returns the
    /// error, or null with bindings appended in pattern order.
    /// </summary>
    private HarloweValue Destructure(IExpressionNode pattern, HarloweValue source,
        List<WriteStep> srcSteps, List<PatternBinding> bindings)
    {
      if (source.IsError) return source;

      if (pattern is BinaryOpNode typedPattern && typedPattern.Operator == "-type")
      {
        var typedValue = EvaluateTypedVar(typedPattern);
        if (typedValue.IsError) return typedValue;
        var typed = typedValue.AsTypedVar;
        if (!Matches(source, typed.Datatype, _registry?.Context)) return TypedMismatchError(typed, source);
        bindings.Add(new PatternBinding { DestNode = typedPattern.Right, Value = source, SrcSteps = srcSteps, Typed = typed });
        return null;
      }

      if (pattern is VariableRefNode
          || (pattern is BinaryOpNode chain && (chain.Operator == "'s" || chain.Operator == "of"))
          || (pattern is UnaryOpNode itsRef && itsRef.Operator == "its"))
      {
        bindings.Add(new PatternBinding { DestNode = pattern, Value = source, SrcSteps = srcSteps });
        return null;
      }

      if (pattern is UnaryOpNode spread && spread.Operator == "...")
      {
        // Outside an array a spread variable takes the one value, unrestricted,
        // as `..._r` in `(dm: "a", ..._r)` does in 3.3.9.
        if (spread.Operand is VariableRefNode)
        {
          bindings.Add(new PatternBinding { DestNode = spread.Operand, Value = source, SrcSteps = srcSteps });
          return null;
        }
        if (!IsPatternShapedDest(spread))
          return HarloweValue.OfError("spread values in (unpack:) patterns need a datatype or a variable, like ...num, ...num-type _a or ..._a");
      }

      if (pattern is MacroCallNode call)
      {
        string name = MacroNames.Normalize(call.Name);
        if (name == "a" || name == "array")
        {
          if (source.Kind != HarloweValueKind.Array) return MismatchError(call, source);
          var arr = source.AsArray;
          var args = call.Arguments;
          int valueIndex = 0;
          for (int i = 0; i < args.Count; i++)
          {
            if (valueIndex >= arr.Count)
            {
              // Reference's template always pluralises; ours is singular for 1.
              int missing = args.Count - i;
              return HarloweValue.OfError(
                $"I can't unpack this array because it needs {missing} more value{(missing == 1 ? "" : "s")}.");
            }
            if (args[i] is BinaryOpNode restNode && restNode.Operator == "-type"
                && restNode.Left is UnaryOpNode restSpread && restSpread.Operator == "...")
            {
              var typedValue = EvaluateTypedVar(restNode);
              if (typedValue.IsError) return typedValue;
              var restError = DestructureRest(typedValue.AsTypedVar, restNode.Right, source, srcSteps, ref valueIndex, bindings);
              if (restError != null) return restError;
              continue;
            }
            // A spread variable with no type, `..._rest`, is `...any-type
            // _rest`: reference's runner makes every variable in a 'to' or
            // 'into' destination an any-type typed variable, and the spread
            // makes that a rest. So it takes the remaining values and is then
            // restricted to arrays, as in 3.3.9.
            if (args[i] is UnaryOpNode varSpread && varSpread.Operator == "..." && varSpread.Operand is VariableRefNode restVariable)
            {
              var anyRest = new TypedVarValue(HarloweValue.OfDatatype(DatatypeValue.FromLexeme("any")),
                restVariable.Name, restVariable.IsTemporary, true);
              var restError = DestructureRest(anyRest, restVariable, source, srcSteps, ref valueIndex, bindings);
              if (restError != null) return restError;
              continue;
            }
            // A bare ...num is a check that binds nothing, and unlike a typed
            // spread its run can be empty, as in 3.3.9's destructure.
            if (args[i] is UnaryOpNode bareSpread && bareSpread.Operator == "...")
            {
              var spreadType = Evaluate(bareSpread.Operand);
              if (spreadType.IsError) return spreadType;
              if (spreadType.Kind == HarloweValueKind.Datatype)
              {
                var runType = HarloweValue.OfDatatype(spreadType.AsDatatype.AsSpread());
                while (valueIndex < arr.Count && Matches(arr[valueIndex], runType, _registry?.Context)) valueIndex++;
                continue;
              }
            }
            var childSteps = ExtendSteps(srcSteps, new WriteStep { Container = source, Kind = WriteKind.ArrayIndex, Index = valueIndex + 1 });
            var err = Destructure(args[i], arr[valueIndex], childSteps, bindings);
            if (err != null) return err;
            valueIndex++;
          }
          return null;
        }
        if (name == "dm" || name == "datamap")
        {
          if (source.Kind != HarloweValueKind.Datamap) return MismatchError(call, source);
          var map = source.AsDatamap;
          var args = call.Arguments;
          if (args.Count % 2 != 0)
            return HarloweValue.OfError("(dm:) patterns require an even number of arguments (key, value pairs)");
          for (int i = 0; i < args.Count; i += 2)
          {
            var keyValue = Evaluate(args[i]);
            if (keyValue.IsError) return keyValue;
            var nameError = CheckDataName(source, keyValue, out var key);
            if (nameError != null) return nameError;
            if (!map.TryGetValue(key, out var child))
              return HarloweValue.OfError($"I can't unpack this datamap because it needs a {DescribeName(key)} data name.");
            var childSteps = ExtendSteps(srcSteps, new WriteStep { Container = source, Kind = WriteKind.DatamapKey, Key = key });
            var err = Destructure(args[i + 1], child, childSteps, bindings);
            if (err != null) return err;
          }
          return null;
        }
      }

      var expected = Evaluate(pattern);
      if (expected.IsError) return expected;
      if (expected.Kind == HarloweValueKind.Datatype && expected.AsDatatype.IsPattern)
      {
        var variables = expected.AsDatatype.Pattern.TypedVars();
        if (variables.Count > 0) return DestructureString(expected, variables, source, bindings);
      }
      var context = _registry?.Context;
      var work = new MatchWork(context);
      bool matched = MatchesRecur(expected, source, 0, work);
      work.Charge(context);
      if (work.TooDeep) return HarloweValue.OfError(TooDeepMessage);
      if (!matched)
        return HarloweValue.OfError($"I tried to unpack, but {expected.ToSource()} in the pattern didn't match {source.ToSource()}.");
      return null;
    }

    /// <summary>Gives a string pattern's typed variables the text they matched, when the whole string matches.</summary>
    private HarloweValue DestructureString(HarloweValue pattern, List<TypedVarValue> variables, HarloweValue source, List<PatternBinding> bindings)
    {
      if (source.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"I can't put {source.ObjectName} into {pattern.ToSource()} because it isn't a string.");
      var context = _registry?.Context;
      var work = new MatchWork(context);
      var matcher = pattern.AsDatatype.Matcher(source.AsString, work);
      bool matches = matcher.MatchesToEnd(0);
      work.Charge(context);
      if (work.TooDeep) return HarloweValue.OfError(TooDeepMessage);
      if (!matches)
        return HarloweValue.OfError($"I can't put {source.ObjectName} because it doesn't match the pattern {pattern.ToSource()}.");
      for (int i = 0; i < variables.Count; i++)
        bindings.Add(new PatternBinding { Value = HarloweValue.OfString(matcher.Capture(i)), Typed = variables[i] });
      return null;
    }

    /// <summary>
    /// A <c>...num-type _x</c> position: gathers the run of values from
    /// <paramref name="valueIndex"/> that match, as an array bound to the
    /// variable <paramref name="dest"/>, whose type becomes an array of the
    /// spread type. An empty run doesn't match, which is 3.3.9's error for one.
    /// </summary>
    private HarloweValue DestructureRest(TypedVarValue rest, IExpressionNode dest, HarloweValue source, List<WriteStep> srcSteps,
        ref int valueIndex, List<PatternBinding> bindings)
    {
      var arr = source.AsArray;

      int start = valueIndex;
      while (valueIndex < arr.Count && Matches(arr[valueIndex], rest.Datatype, _registry?.Context)) valueIndex++;

      var slice = arr.GetRange(start, valueIndex - start);
      var arrayType = HarloweValue.OfArray(new List<HarloweValue> { HarloweValue.OfDatatype(rest.Datatype.AsDatatype.AsSpread()) });
      var typed = new TypedVarValue(arrayType, rest.Name, rest.IsTemporary, false);
      var sliceValue = HarloweValue.OfArray(slice);
      if (slice.Count == 0) return TypedMismatchError(typed, sliceValue);

      List<List<WriteStep>> restSteps = null;
      if (srcSteps != null)
      {
        restSteps = new List<List<WriteStep>>(slice.Count);
        for (int i = start; i < valueIndex; i++)
          restSteps.Add(ExtendSteps(srcSteps, new WriteStep { Container = source, Kind = WriteKind.ArrayIndex, Index = i + 1 }));
      }
      bindings.Add(new PatternBinding { DestNode = dest, Value = sliceValue, RestSteps = restSteps, Typed = typed });
      return null;
    }

    private static HarloweValue TypedMismatchError(TypedVarValue typed, HarloweValue value)
      => HarloweValue.OfError($"I can't put {value.ObjectName} into {typed.VariableSource} because it doesn't match {typed.VariableSource}'s datatype, {typed.Datatype.ObjectName}.");

    private static HarloweValue MismatchError(MacroCallNode pattern, HarloweValue source)
      => HarloweValue.OfError($"I tried to unpack, but the ({MacroNames.Normalize(pattern.Name)}:) pattern didn't match {source.ToSource()}.");

    // Copy-extend a frozen source path; null stays null (the source isn't in
    // a variable, so bindings under it have nothing to delete).
    private static List<WriteStep> ExtendSteps(List<WriteStep> steps, WriteStep next)
    {
      if (steps == null) return null;
      var list = new List<WriteStep>(steps.Count + 1);
      list.AddRange(steps);
      list.Add(next);
      return list;
    }

    /// <summary>
    /// Assigns an already-evaluated value into a bare-variable or
    /// property-chain target — (move:)'s destination half, which has no RHS
    /// expression of its own to evaluate.
    /// </summary>
    private void AssignEvaluatedTo(IExpressionNode targetNode, HarloweValue value)
    {
      if (targetNode is BinaryOpNode typedTarget && typedTarget.Operator == "-type")
      {
        var typedValue = EvaluateTypedVar(typedTarget);
        _result = typedValue.IsError ? typedValue : StoreTyped(typedValue.AsTypedVar, value) ?? value;
        return;
      }
      if (targetNode is VariableRefNode target)
      {
        _result = WriteVariable(target.Name, target.IsTemporary, value) ?? value;
        return;
      }
      var pathError = ResolveAssignmentTarget(targetNode, "(move:)", out var root, out var steps, out _);
      if (pathError != null) { _result = pathError; return; }
      FinishPropertyWrite(root, steps, value);
    }

    /// <summary>
    /// Resolves a (move:) source chain with the READ path's semantics and
    /// wordings (reference's <c>src.get()</c>), capturing one frozen
    /// <see cref="WriteStep"/> per level for the deletion to replay. Computed
    /// accessors are evaluated exactly once, here; from-end ordinals convert
    /// against the pre-assignment counts. Two accessor families read fine but
    /// can never be deleted — a sequential's <c>length</c> and a colour's
    /// data names — those return successfully with
    /// <paramref name="deletable"/> false. Returns the read error, or null with
    /// <paramref name="value"/> holding the source slot's value.
    /// </summary>
    private HarloweValue ResolveSourcePath(HarloweValue rootValue, List<IExpressionNode> accessors,
        List<WriteStep> frozen, out HarloweValue value, out bool deletable)
    {
      value = null;
      deletable = true;
      var container = rootValue;
      for (int i = 0; i < accessors.Count; i++)
      {
        if (container.IsError) return container;
        bool isLast = i == accessors.Count - 1;
        var accessor = accessors[i];
        var step = new WriteStep { Container = container };
        HarloweValue child;

        switch (container.Kind)
        {
          case HarloweValueKind.Datamap:
          {
            var map = container.AsDatamap;
            var keyValue = WrittenName(accessor) is string written ? HarloweValue.OfString(written) : Evaluate(accessor);
            if (keyValue.IsError) return keyValue;
            if (keyValue.Kind == HarloweValueKind.Array)
            {
              // Several names: their values, as an array. Mid-chain the move
              // only copies, as in 3.3.9, which can't delete through them.
              var names = keyValue.AsArray;
              var keys = new List<DataName>(names.Count);
              var values = new List<HarloweValue>(names.Count);
              for (int n = 0; n < names.Count; n++)
              {
                var namesError = CheckDataName(container, names[n], out var each);
                if (namesError != null) return namesError;
                if (!map.TryGetValue(each, out var eachValue)) return MissingDataName(each);
                keys.Add(each);
                values.Add(eachValue);
              }
              child = HarloweValue.OfArray(values);
              if (!isLast)
              {
                deletable = false;
                container = child;
                continue;
              }
              step.Kind = WriteKind.DatamapNames;
              step.Keys = keys;
              break;
            }
            var nameError = CheckDataName(container, keyValue, out var key);
            if (nameError != null) return nameError;
            if (!map.TryGetValue(key, out child))
              return MissingDataName(key);
            step.Kind = WriteKind.DatamapKey;
            step.Key = key;
            break;
          }
          case HarloweValueKind.Array:
          case HarloweValueKind.String:
          {
            bool isString = container.Kind == HarloweValueKind.String;
            string noun = isString ? "string" : "array";
            int count = isString ? CodePointCount(container.AsString) : container.AsArray.Count;
            int index;
            int fromEndOrdinal = 0;
            string name = WrittenName(accessor);
            HarloweValue keyValue = null;
            if (name == null)
            {
              keyValue = Evaluate(accessor);
              if (keyValue.IsError) return keyValue;
              if (keyValue.Kind == HarloweValueKind.String) name = keyValue.AsString;
            }
            if (keyValue != null && keyValue.Kind == HarloweValueKind.Array)
            {
              var positionsError = ResolveSourcePositions(container, keyValue.AsArray, ref step, out child, out bool canDelete);
              if (positionsError != null) return positionsError;
              if (!canDelete || !isLast) deletable = false;
              if (isLast)
              {
                value = child;
                if (deletable) frozen.Add(step);
                return null;
              }
              container = child;
              continue;
            }
            if (name != null)
            {
              if (name == "length")
              {
                // Reads fine; can never be deleted. That only matters when
                // this is the slot being moved — mid-chain, the next level
                // fails its own read on the Number.
                child = HarloweValue.OfNumber(count);
                if (isLast)
                {
                  deletable = false;
                  value = child;
                  return null;
                }
                container = child;
                continue;
              }
              if (IsDeterminerName(name, ordered: true))
              {
                // Reads as a determiner, which can't be stored, so the move
                // sets `it` to it and then fails at the destination, as
                // reference's set() does.
                child = HarloweValue.OfDeterminer(new DeterminerValue(name, container));
                deletable = false;
                if (isLast)
                {
                  value = child;
                  return null;
                }
                container = child;
                continue;
              }
              if (Ordinals.TryParseRange(name, out double rangeFrom, out double rangeTo))
              {
                // A slice reads as a copy and nothing is deleted through it:
                // reference's delete() in ts/internaltypes/varref.ts asks
                // canSet(), which refuses a range of positions, and (move:)
                // ignores that error (ts/datatypes/assignmentrequest.ts), so
                // `(move: $a's 1stto2nd into $b)` copies the slice and leaves
                // $a whole, and so does a path that goes on into the slice.
                child = Slice(container, rangeFrom, rangeTo);
                if (child.IsError) return child;
                deletable = false;
                if (isLast)
                {
                  value = child;
                  return null;
                }
                container = child;
                continue;
              }
              if (name == "random")
              {
                // Drawn once, here — the read and the later delete share the
                // frozen index, reference's compile-once model behind
                // `(move: $deck's random into $card)`.
                if (count == 0)
                  return EmptyRandomError(noun);
                index = RandomIndex(count);
              }
              else if (!Ordinals.TryParse(name, out int ordIdx, out bool fromEnd))
                return PositionNameError(container, name);
              else if (ordIdx == 0)
                return NoZerothError(container);
              else
              {
                index = fromEnd ? count - ordIdx + 1 : ordIdx;
                if (fromEnd) fromEndOrdinal = ordIdx;
              }
            }
            else
            {
              if (keyValue.Kind != HarloweValueKind.Number)
                return HarloweValue.OfError($"{noun} index must be a Number, not a {keyValue.Kind}");
              double n = keyValue.AsNumber;
              if (n == 0) return ZerothError(container);
              if (n != System.Math.Floor(n))
                return HarloweValue.OfError($"{noun} index must be a whole number; got {HarloweValue.FormatNumber(n)}");
              // A negative position counts from the end, recounted at delete
              // time as a written one is.
              index = n < 0 && -n <= count ? count + (int)n + 1 : (int)n;
              if (n < 0) fromEndOrdinal = (int)-n;
            }
            if (index < 1 || index > count)
              return HarloweValue.OfError($"{noun} index {index} is out of range (1..{count})");
            step.Kind = isString ? WriteKind.StringIndex : WriteKind.ArrayIndex;
            step.Index = index;
            step.FromEndOrdinal = fromEndOrdinal;
            child = isString ? IndexString(container.AsString, index) : container.AsArray[index - 1];
            break;
          }
          case HarloweValueKind.Dataset:
          {
            // Only its length and determiners can be read, and neither can
            // be deleted.
            string name;
            if (WrittenName(accessor) is string written) name = written;
            else
            {
              var keyValue = Evaluate(accessor);
              if (keyValue.IsError) return keyValue;
              if (keyValue.Kind == HarloweValueKind.Array)
              {
                var several = ResolvePositions(container, keyValue.AsArray);
                if (several.IsError) return several;
                deletable = false;
                if (isLast) { value = several; return null; }
                container = several;
                continue;
              }
              name = keyValue.Kind == HarloweValueKind.String ? keyValue.AsString : null;
            }
            if (name != null && IsDeterminerName(name, ordered: false))
              child = HarloweValue.OfDeterminer(new DeterminerValue(name, container));
            else if (name == "length")
              child = HarloweValue.OfNumber(container.AsDataset.Count);
            else
              return DatasetPropertyError();
            deletable = false;
            if (isLast)
            {
              value = child;
              return null;
            }
            container = child;
            continue;
          }
          case HarloweValueKind.Colour:
          case HarloweValueKind.Gradient:
          {
            string name;
            HarloweValue prop;
            if (WrittenName(accessor) is string written) name = written;
            else
            {
              var keyValue = Evaluate(accessor);
              if (keyValue.IsError) return keyValue;
              if (keyValue.Kind == HarloweValueKind.Array)
              {
                prop = ResolvePositions(container, keyValue.AsArray);
                if (prop.IsError) return prop;
                deletable = false;
                if (isLast) { value = prop; return null; }
                container = prop;
                continue;
              }
              if (keyValue.Kind != HarloweValueKind.String)
                return container.Kind == HarloweValueKind.Gradient ? NoGradientProperty(DescribeKey(keyValue)) : HarloweValue.OfError($"a colour has no property {DescribeKey(keyValue)}");
              name = keyValue.AsString;
            }
            prop = container.Kind == HarloweValueKind.Gradient ? container.AsGradient.GetProperty(name) : container.AsColour.GetProperty(name);
            if (prop == null)
              return container.Kind == HarloweValueKind.Gradient ? NoGradientProperty($"\"{name}\"") : HarloweValue.OfError($"a colour has no property '{name}'");
            // Readable, never deletable (reference's canSet catch-all).
            if (isLast)
            {
              deletable = false;
              value = prop;
              return null;
            }
            container = prop;
            continue;
          }
          default:
            return HarloweValue.OfError($"a {container.Kind} has no properties");
        }

        frozen.Add(step);
        if (isLast) { value = child; return null; }
        container = child;
      }
      return HarloweValue.OfError("missing assignment source accessor");
    }

    /// <summary>
    /// An array of positions as a (move:) source, <c>(move: $a's (a: 3, 1) into $b)</c>:
    /// <paramref name="child"/> gets the values, as <see cref="ResolvePositions"/>
    /// reads them, and <paramref name="step"/> the positions to delete, each
    /// with its from-end count for the recount at delete time. A
    /// <c>random</c> is drawn once, for both. <c>length</c> and a range read
    /// fine but can't be deleted, so <paramref name="canDelete"/> is then
    /// false and the move only copies, as 3.3.9's does.
    /// </summary>
    private HarloweValue ResolveSourcePositions(HarloweValue container, List<HarloweValue> positions, ref WriteStep step,
        out HarloweValue child, out bool canDelete)
    {
      child = null;
      canDelete = true;
      bool isString = container.Kind == HarloweValueKind.String;
      string noun = isString ? "string" : "array";
      var characters = isString ? CodePoints.Split(container.AsString) : null;
      int count = isString ? characters.Count : container.AsArray.Count;
      var indices = new List<int>(positions.Count);
      var fromEnds = new List<int>(positions.Count);
      var values = new List<HarloweValue>(positions.Count);
      for (int i = 0; i < positions.Count; i++)
      {
        var position = positions[i];
        int index;
        int fromEnd = 0;
        if (position.Kind == HarloweValueKind.String)
        {
          string name = position.AsString;
          if (name == "length" || Ordinals.TryParseRange(name, out _, out _))
          {
            var whole = ResolveIdentifierAccessor(container, name);
            if (whole.IsError) return whole;
            canDelete = false;
            values.Add(whole);
            continue;
          }
          if (name == "random")
          {
            if (count == 0) return EmptyRandomError(noun);
            index = RandomIndex(count);
          }
          else if (Ordinals.TryParse(name, out int ordinal, out bool fromTheEnd))
          {
            if (ordinal == 0) return NoZerothError(container);
            index = fromTheEnd ? count - ordinal + 1 : ordinal;
            if (fromTheEnd) fromEnd = ordinal;
          }
          else
          {
            // A determiner, or no name at all: the read's error.
            var read = ResolvePositions(container, new List<HarloweValue> { position });
            return read.IsError ? read : PositionNameError(container, position);
          }
        }
        else if (position.Kind == HarloweValueKind.Number)
        {
          double n = position.AsNumber;
          if (n == 0) return ZerothError(container);
          var at = NumberPosition(n, count);
          if (at == null) return ResolveValueAccessor(container, position);
          index = at.Value;
          if (n < 0) fromEnd = (int)-n;
        }
        else return PositionNameError(container, position);
        if (index < 1 || index > count)
          return HarloweValue.OfError($"{noun} index {index} is out of range (1..{count})");
        indices.Add(index);
        fromEnds.Add(fromEnd);
        values.Add(isString ? HarloweValue.OfString(characters[index - 1]) : container.AsArray[index - 1]);
      }
      if (isString)
      {
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < values.Count; i++) text.Append(values[i].Kind == HarloweValueKind.String ? values[i].AsString : values[i].ToHarloweString());
        child = HarloweValue.OfString(text.ToString());
      }
      else child = HarloweValue.OfArray(values);
      step.Kind = isString ? WriteKind.StringPositions : WriteKind.ArrayPositions;
      step.Indices = indices;
      step.FromEndOrdinals = fromEnds;
      return null;
    }

    /// <summary>
    /// Re-fetches the containers along a frozen (move:) source path against
    /// the post-assignment store state — reference's delete() re-walks its
    /// compiled chain, so an overlapping destination write is honoured — while
    /// keeping the initially-resolved keys, with from-end positions recounted
    /// as reference does. The deepest level follows reference's <c>canSet</c>:
    /// arrays and strings share position space, so either can lose the slot,
    /// and a slot that's no longer there is a no-op that still writes the
    /// container back. False when the path no longer reaches a container that
    /// can be deleted from; otherwise <paramref name="steps"/> is ready for
    /// <see cref="ApplyDelete"/>, unless <paramref name="throughString"/> says
    /// the writeback would have to land inside a string.
    /// </summary>
    private static bool TryReresolveForDelete(HarloweValue freshRoot, List<WriteStep> frozen, List<WriteStep> steps, out bool throughString)
    {
      throughString = false;
      var container = freshRoot;
      for (int i = 0; i < frozen.Count; i++)
      {
        bool deepest = i == frozen.Count - 1;
        var step = new WriteStep { Container = container, Kind = frozen[i].Kind, Key = frozen[i].Key, Index = frozen[i].Index };
        HarloweValue child = null;
        if (step.Kind == WriteKind.DatamapNames)
        {
          // Several names or positions only ever end a path; a pattern that
          // reads on into their values copies them, as 3.3.9 does.
          if (!deepest || container.Kind != HarloweValueKind.Datamap) return false;
          for (int k = 0; k < frozen[i].Keys.Count; k++) if (frozen[i].Keys[k].IsNumber) return false;
          step.Keys = frozen[i].Keys;
        }
        else if (step.Kind == WriteKind.ArrayPositions || step.Kind == WriteKind.StringPositions)
        {
          bool isString = container.Kind == HarloweValueKind.String;
          if (!deepest || (!isString && container.Kind != HarloweValueKind.Array)) return false;
          step.Kind = isString ? WriteKind.StringPositions : WriteKind.ArrayPositions;
          // ApplyDelete counts the from-end ones against the container.
          step.Indices = frozen[i].Indices;
          step.FromEndOrdinals = frozen[i].FromEndOrdinals;
        }
        else if (step.Kind == WriteKind.DatamapKey)
        {
          // Reference's delete() refuses a number name at any level, as its
          // set() does, and (move:) ignores the refusal.
          if (container.Kind != HarloweValueKind.Datamap || step.Key.IsNumber) return false;
          if (!container.AsDatamap.TryGetValue(step.Key, out child) && !deepest) return false;
        }
        else
        {
          bool isString = container.Kind == HarloweValueKind.String;
          if (!isString && container.Kind != HarloweValueKind.Array) return false;
          step.Kind = isString ? WriteKind.StringIndex : WriteKind.ArrayIndex;
          int count = isString ? CodePointCount(container.AsString) : container.AsArray.Count;
          if (frozen[i].FromEndOrdinal > 0) step.Index = count - frozen[i].FromEndOrdinal + 1;
          bool inRange = step.Index >= 1 && step.Index <= count;
          if (!inRange && !deepest) return false;
          if (inRange) child = isString ? IndexString(container.AsString, step.Index) : container.AsArray[step.Index - 1];
          if (isString && !deepest) throughString = true;
        }
        steps.Add(step);
        container = child;
      }
      return true;
    }

    /// <summary>
    /// Rebuilds a resolved chain with the deepest slot REMOVED — the delete
    /// mirror of <see cref="ApplyWrite"/>, per reference varref.ts's
    /// delete(): the array position is spliced out (no hole), the datamap key
    /// removed, the string code point excised; every level is shallow-cloned
    /// on the way up. Returns the rebuilt root value.
    /// </summary>
    private static HarloweValue ApplyDelete(List<WriteStep> steps)
    {
      HarloweValue child = null;
      for (int i = steps.Count - 1; i >= 0; i--)
      {
        var step = steps[i];
        bool deepest = i == steps.Count - 1;
        switch (step.Kind)
        {
          case WriteKind.DatamapKey:
          {
            var map = new Dictionary<DataName, HarloweValue>(step.Container.AsDatamap);
            if (deepest) map.Remove(step.Key);
            else map[step.Key] = child;
            child = HarloweValue.OfDatamap(map);
            break;
          }
          case WriteKind.ArrayIndex:
          {
            var arr = new List<HarloweValue>(step.Container.AsArray);
            if (!deepest) arr[step.Index - 1] = child;
            else if (step.Index >= 1 && step.Index <= arr.Count) arr.RemoveAt(step.Index - 1);
            child = HarloweValue.OfArray(arr);
            break;
          }
          case WriteKind.DatamapNames:
          {
            var map = new Dictionary<DataName, HarloweValue>(step.Container.AsDatamap);
            for (int k = 0; k < step.Keys.Count; k++) map.Remove(step.Keys[k]);
            child = HarloweValue.OfDatamap(map);
            break;
          }
          case WriteKind.ArrayPositions:
          {
            var arr = new List<HarloweValue>(step.Container.AsArray);
            RemovePositions(arr, step.Indices, step.FromEndOrdinals);
            child = HarloweValue.OfArray(arr);
            break;
          }
          case WriteKind.StringPositions:
          {
            var characters = CodePoints.Split(step.Container.AsString);
            RemovePositions(characters, step.Indices, step.FromEndOrdinals);
            child = HarloweValue.OfString(string.Concat(characters));
            break;
          }
          default:
          {
            // Only ever the deepest level: a path through a string is refused
            // before this runs.
            string text = step.Container.AsString;
            child = step.Index >= 1 && step.Index <= CodePointCount(text)
              ? HarloweValue.OfString(CodePoints.ReplaceAt(text, step.Index, ""))
              : step.Container;
            break;
          }
        }
      }
      return child;
    }

    /// <summary>
    /// Removes several positions as reference's <c>delete()</c> in
    /// <c>ts/internaltypes/varref.ts</c> does: the distinct positions, a
    /// from-end one kept as written, are sorted once from the highest down,
    /// then each is removed in turn, and <c>objectOrMapDelete</c> counts a
    /// from-end one against what's left. So
    /// <c>(move: $a's (a: -1, -2) into $b)</c> on <c>(a: 5, 6, 7)</c> leaves
    /// <c>(a: 6)</c>, as in 3.3.9, and a from-end position past the
    /// shrunk start removes nothing.
    /// </summary>
    private static void RemovePositions<T>(List<T> items, List<int> indices, List<int> fromEnds)
    {
      // Reference's compiled keys: 0-based from the start, negative from the end.
      var keys = new List<int>(indices.Count);
      var seen = new HashSet<int>();
      for (int k = 0; k < indices.Count; k++)
      {
        int key = fromEnds[k] > 0 ? -fromEnds[k] : indices[k] - 1;
        if (seen.Add(key)) keys.Add(key);
      }
      int count = items.Count;
      var order = new List<int>(keys.Count);
      for (int k = 0; k < keys.Count; k++) order.Add(k);
      // JavaScript's sort is stable, so ties keep their written order.
      order.Sort((a, b) =>
      {
        int byPosition = Counted(keys[b], count).CompareTo(Counted(keys[a], count));
        return byPosition != 0 ? byPosition : a.CompareTo(b);
      });
      for (int k = 0; k < order.Count; k++)
      {
        int at = Counted(keys[order[k]], items.Count);
        if (at >= 0 && at < items.Count) items.RemoveAt(at);
      }
    }

    /// <summary>Reference's <c>convertNegativeProp</c>: a from-end key in range counted from the start.</summary>
    private static int Counted(int key, int count) => key < 0 && -key <= count ? count + key : key;

    public void Visit(MacroCallNode node)
    {
      if (_macros == null)
      {
        _result = HarloweValue.OfError($"macro '{node.Name}' cannot be called: no macro registry configured");
        return;
      }
      if (MacroNames.IsCustomCall(node.Name))
      {
        _result = CallCustomMacro(node.Name, node.Arguments);
        return;
      }
      // Pre-check the macro name so an unknown call surfaces as a clean
      // in-prose error before any arg evaluation work. The historical
      // motivation also included blocking `to`/`into` leakage through arg
      // evaluation; the parser now enforces that restriction syntactically
      // (only (set:)/(put:) accept assignment args), so this guard is just
      // for the clean error message now.
      if (!_macros.Contains(node.Name))
      {
        _result = HarloweValue.OfError($"unknown macro '{node.Name}'");
        return;
      }
      string metadata = Macros.MetadataMacro.NameOf(node.Name);
      if (metadata != null)
      {
        _result = HarloweValue.OfError($"The ({metadata}:) macro can't be inside another macro.");
        return;
      }
      var operatorError = ValidateAssignmentOperators(node.Name, node.Arguments);
      if (operatorError != null) { _result = operatorError; return; }
      var args = new List<HarloweValue>(node.Arguments.Count);
      var argumentError = EvaluateMacroArguments(node.Name, node.Arguments, args);
      if (argumentError != null) { _result = argumentError; return; }

      // A command in an expression is a value, and only does something when it
      // reaches prose. An assignment has already happened by this point: 3.3.9
      // assigns while evaluating it, then refuses it as data.
      var role = _registry != null ? _registry.RoleOf(node.Name) : CommandRole.None;
      if (role == CommandRole.Operation)
      {
        _result = HarloweValue.OfError($"A ({BuiltinCommands.CanonicalName(node.Name)}:) operation can't be used as a value.");
        return;
      }
      if (role != CommandRole.None)
      {
        _result = _registry.CheckCall(node.Name, args)
          ?? _registry.CheckCommand(node.Name, args, _registry.Context)
          ?? HarloweValue.OfCommand(CommandValue.ForBuiltin(_registry.CommandName(node.Name), args));
        return;
      }

      _result = _macros.Invoke(node.Name, args) ?? HarloweValue.OfError($"macro '{node.Name}' returned no value");
      // Stamped with the registered spelling, so (TEXT_STYLE:) prints and is
      // named in errors as (text-style:), as reference names its changers.
      StampChangerSource(_result, _registry?.RegisteredName(node.Name) ?? node.Name, args);
    }

    /// <summary>
    /// Stamp a freshly-created Changer with the Harlowe source that built it —
    /// <c>(name:arg-source,…)</c> from the call node's name and each <em>evaluated</em>
    /// argument's <see cref="HarloweValue.ToSource()"/> (reference's resolved
    /// <c>params</c>). Mirrors reference's changer <c>macroName</c>+<c>params</c> →
    /// <c>TwineScript_ToSource</c>, which stamps at <em>creation</em> only: a macro can
    /// also <em>return</em> a changer it was handed — <c>(either: $a, $b)</c> — and
    /// restamping that shared object would rewrite the stored value's source to the
    /// outer call, which re-evaluates on load (nondeterministically, for
    /// <c>(either:)</c>). An already-stamped changer is therefore left untouched.
    /// Best-effort and non-throwing: if any argument has no source form,
    /// <see cref="Changer.Source"/> stays null and the changer simply can't be saved.
    /// Lets a changer stored in a variable round-trip through save/load.
    /// </summary>
    internal static HarloweValue ComposeChangers(Changer left, Changer right)
    {
      if (!left.CanCompose(right)) return HarloweValue.OfError(Changer.TooManyPatchesMessage);
      // Reference chains composed changers' source with `+`. If either operand
      // is unstamped the composite has no reliable source, so it can't be saved.
      var composed = left.Compose(right);
      string ls = left.Source, rs = right.Source;
      composed.Source = (ls != null && rs != null) ? ls + "+" + rs : null;
      return HarloweValue.OfChanger(composed);
    }

    internal static void StampChangerSource(HarloweValue result, string macroName, List<HarloweValue> args)
    {
      if (result == null || result.Kind != HarloweValueKind.Changer) return;
      var changer = result.AsChanger;
      // Made before, and only passed on by this macro, as (either:) passes on a
      // stored one. It keeps how it was made, even if that can't be saved.
      if (changer.Calls != null) return;
      // The display form first: it doesn't depend on every argument having a save form.
      changer.Calls = new List<ChangerCall> { ChangerCall.Of(macroName, args) };
      if (changer.Source != null) return;
      var sb = new System.Text.StringBuilder();
      sb.Append('(').Append(macroName).Append(':');
      for (int i = 0; i < args.Count; i++)
      {
        if (i > 0) sb.Append(',');
        string src = args[i].ToSource();
        if (src == null) return;
        sb.Append(src);
      }
      sb.Append(')');
      changer.Source = sb.ToString();
    }

    /// <summary>
    /// Makes a lambda, which <see cref="LambdaInvoker"/> runs when a macro
    /// takes it. A typed variable's type is read now, once, as 3.3.9
    /// makes the variable's <c>TypedVar</c> when it makes the lambda, so
    /// <c>$t-type _x where …</c> keeps the type <c>$t</c> had. A type that
    /// errors, or can't be stored, makes the lambda that error.
    /// </summary>
    public void Visit(LambdaNode node)
    {
      var parameterType = LambdaVariableType(node.ParameterDatatype);
      if (parameterType != null && parameterType.IsError) { _result = parameterType; return; }
      var makingType = LambdaVariableType(node.MakingDatatype);
      if (makingType != null && makingType.IsError) { _result = makingType; return; }
      _result = HarloweValue.OfLambda(new LambdaValue { Node = node, ParameterType = parameterType, MakingType = makingType });
    }

    /// <summary>The value of a lambda variable's type, or the error <c>-type</c> gives for it; null for an untyped variable.</summary>
    internal HarloweValue LambdaVariableType(IExpressionNode datatype)
    {
      if (datatype == null) return null;
      var type = Evaluate(datatype);
      if (type.IsError) return type;
      var unstorable = FindUnstorable(type, 0);
      if (unstorable != null && unstorable.Kind != HarloweValueKind.TypedVar)
        return HarloweValue.OfError($"The -type syntax can't have {UnstorableTypeName(unstorable)} to its left.");
      return type;
    }

    /// <summary>
    /// A hook reference (<c>?name</c>) evaluates to an opaque
    /// <see cref="HarloweValueKind.HookName"/> value — a selector spec, not a
    /// resolved node. Resolution against the render tree happens lazily inside
    /// the consuming revision/enchantment macros.
    /// </summary>
    public void Visit(HookRefNode node)
      => _result = HarloweValue.OfHookName(new HookNameValue { Name = node.Name });

    /// <summary>
    /// True while a save is being read back. Code hooks then keep only their
    /// source and parse on first use, because they were just lexed under the
    /// save format's profile and their contents belong to the story's.
    /// </summary>
    internal bool ReparseCodeHooks;

    public void Visit(CodeHookNode node)
      => _result = HarloweValue.OfCodeHook(new CodeHookValue(node.Source, ReparseCodeHooks && node.Source != null ? null : node.Children));

    /// <summary>
    /// Type-dispatched <c>+</c>. Reference Harlowe (the <c>"+"</c> entry in
    /// <c>ts/twinescript/operations.ts</c>) overloads <c>+</c> across primitive
    /// and collection types using <c>doNotCoerce</c> — both operands must have
    /// the same kind, but each kind has its own meaning of <c>+</c>:
    /// arithmetic for numbers, concatenation for strings and arrays, RHS-wins
    /// merge for datamaps, union for datasets, logical OR for booleans, changer
    /// composition for changers, additive blending for colours. The combinations
    /// we don't support yet (Gradient) fall through to the
    /// type-mismatch error.
    /// </summary>
    private static HarloweValue OpAdd(HarloweValue left, HarloweValue right)
    {
      if (left.Kind != right.Kind)
        return HarloweValue.OfError($"+ does not apply to {left.Kind} and {right.Kind}");

      switch (left.Kind)
      {
        case HarloweValueKind.Number:
          return HarloweValue.OfNumber(left.AsNumber + right.AsNumber);
        case HarloweValueKind.String:
          // A string added to itself doubles, and thirty doublings are more than memory holds.
          if ((long)left.AsString.Length + right.AsString.Length > Macros.StrRepeatedMacro.MaxResultLength)
            return HarloweValue.OfError($"I can't make a string longer than {Macros.StrRepeatedMacro.MaxResultLength} characters.");
          return HarloweValue.OfString(left.AsString + right.AsString);
        case HarloweValueKind.Bool:
          // Reference uses JS `||`; for booleans this is logical OR.
          return HarloweValue.OfBool(left.AsBool || right.AsBool);
        case HarloweValueKind.Colour:
          // Additive blend, reference colour.ts's "+": channels
          // min(round((l+r)*0.6), 255), alpha averaged.
          return HarloweValue.OfColour(left.AsColour.Mix(right.AsColour));
        case HarloweValueKind.Array:
        {
          if (left.AsArray.Count + right.AsArray.Count > MaxTogether) return TooManyValues();
          var combined = new List<HarloweValue>(left.AsArray.Count + right.AsArray.Count);
          combined.AddRange(left.AsArray);
          combined.AddRange(right.AsArray);
          return HarloweValue.OfArray(combined);
        }
        case HarloweValueKind.Datamap:
        {
          // Start with LHS entries; overwrite with RHS entries so RHS wins on
          // key collision (matches reference's Map(l) then r.forEach(set)).
          // No name check, as in reference, so 1 and "1" can end up together.
          var merged = new Dictionary<DataName, HarloweValue>(left.AsDatamap);
          foreach (var kv in right.AsDatamap) merged[kv.Key] = kv.Value;
          return HarloweValue.OfDatamap(merged);
        }
        case HarloweValueKind.Dataset:
          return Datasets.Union(left, right);
        case HarloweValueKind.Changer:
          return ComposeChangers(left.AsChanger, right.AsChanger);
        case HarloweValueKind.HookName:
          return HookNameValue.Add(left.AsHookName, right.AsHookName).OrError();
        default:
          return HarloweValue.OfError($"+ does not apply to {left.Kind} and {right.Kind}");
      }
    }

    /// <summary>The most values <c>+</c> or a spread puts together.</summary>
    private const int MaxTogether = 1 << 22;

    private static HarloweValue TooManyValues() => HarloweValue.OfError($"I can't put more than {MaxTogether} values together.");

    /// <summary>
    /// Type-dispatched <c>-</c>. Reference Harlowe (the <c>"-"</c> entry in
    /// <c>ts/twinescript/operations.ts</c>) overloads <c>-</c> with
    /// <c>doNotCoerce</c> — both operands must share kind — to mean "remove
    /// all instances of": <c>String - String</c> deletes every occurrence of
    /// the RHS substring, <c>Array - Array</c> filters out elements that
    /// appear anywhere in the RHS (by <c>is</c>-equality, our
    /// <see cref="HarloweValue.Equals"/>), and <c>Dataset - Dataset</c> is the
    /// set difference.
    ///
    /// <para>Note the reference comment: "Subtracting 1 element from an array
    /// requires it be wrapped in an (a:) macro." Authors write
    /// <c>$list - (a:item)</c>, not <c>$list - item</c>.</para>
    /// </summary>
    private static HarloweValue OpSubtract(HarloweValue left, HarloweValue right)
    {
      if (left.Kind != right.Kind)
        return HarloweValue.OfError($"- does not apply to {left.Kind} and {right.Kind}");

      switch (left.Kind)
      {
        case HarloweValueKind.Number:
          return HarloweValue.OfNumber(left.AsNumber - right.AsNumber);
        case HarloweValueKind.String:
        {
          // Reference: `l.split(r).join('')` — remove every occurrence. An
          // empty RHS means "remove nothing" (matches JS split-on-empty).
          // C#'s string.Replace throws on an empty pattern in .NET 5+, so
          // short-circuit empty RHS rather than depending on platform.
          if (right.AsString.Length == 0) return HarloweValue.OfString(left.AsString);
          return HarloweValue.OfString(left.AsString.Replace(right.AsString, string.Empty));
        }
        case HarloweValueKind.Array:
        {
          var srcL = left.AsArray;
          var srcR = right.AsArray;
          var kept = new List<HarloweValue>(srcL.Count);
          for (int i = 0; i < srcL.Count; i++)
          {
            bool drop = false;
            for (int j = 0; j < srcR.Count; j++)
            {
              if (srcL[i] != null && srcL[i].Equals(srcR[j])) { drop = true; break; }
              if (srcL[i] == null && srcR[j] == null) { drop = true; break; }
            }
            if (!drop) kept.Add(srcL[i]);
          }
          return HarloweValue.OfArray(kept);
        }
        case HarloweValueKind.Dataset:
          return Datasets.Difference(left, right);
        default:
          return HarloweValue.OfError($"- does not apply to {left.Kind} and {right.Kind}");
      }
    }

    private static HarloweValue OpNumeric(string op, HarloweValue left, HarloweValue right, System.Func<double, double, double> fn)
    {
      if (left.Kind != HarloweValueKind.Number) return TypeError(op, left);
      if (right.Kind != HarloweValueKind.Number) return TypeError(op, right);
      return HarloweValue.OfNumber(fn(left.AsNumber, right.AsNumber));
    }

    private static HarloweValue OpCompare(string op, HarloweValue left, HarloweValue right, System.Func<double, double, bool> fn)
    {
      if (left.Kind != HarloweValueKind.Number) return TypeError(op, left);
      if (right.Kind != HarloweValueKind.Number) return TypeError(op, right);
      return HarloweValue.OfBool(fn(left.AsNumber, right.AsNumber));
    }

    private static HarloweValue OpContains(HarloweValue container, HarloweValue item)
    {
      switch (container.Kind)
      {
        case HarloweValueKind.Array:
          var arr = container.AsArray;
          for (int i = 0; i < arr.Count; i++) if (arr[i].Equals(item)) return HarloweValue.OfBool(true);
          return HarloweValue.OfBool(false);
        case HarloweValueKind.Dataset:
          var set = container.AsDataset;
          for (int i = 0; i < set.Count; i++) if (set[i].Equals(item)) return HarloweValue.OfBool(true);
          return HarloweValue.OfBool(false);
        case HarloweValueKind.String:
          if (item.Kind != HarloweValueKind.String) return HarloweValue.OfError($"a String cannot contain a {item.Kind}");
          return HarloweValue.OfBool(container.AsString.Contains(item.AsString));
        case HarloweValueKind.Datamap:
          // Reference compares each name with `is`, so any value can be looked
          // for, and only a string or number can be found.
          if (item.Kind == HarloweValueKind.String) return HarloweValue.OfBool(container.AsDatamap.ContainsKey(DataName.Of(item.AsString)));
          if (item.Kind == HarloweValueKind.Number) return HarloweValue.OfBool(container.AsDatamap.ContainsKey(DataName.Of(item.AsNumber)));
          return HarloweValue.OfBool(false);
        default:
          return HarloweValue.OfError($"contains does not apply to {container.Kind}");
      }
    }

    // Negation wrapper for the `not`-spelled operators (`does not contain`,
    // `is not in`, `is not a`): preserves the positive form's error (e.g.
    // "a String cannot contain a Number") rather than flipping it to true.
    private static HarloweValue OpNegate(HarloweValue v)
      => v.IsError ? v : HarloweValue.OfBool(!v.AsBool);

    /// <summary>
    /// <c>is a</c> — reference's <c>isA</c> in
    /// <c>ts/utils/operationutils.ts</c>: the right side must be a datatype
    /// (anything carrying <c>isTypeOf</c>), and the answer is that type's
    /// verdict on the left. Deliberately narrower than <c>matches</c>, which
    /// takes a whole pattern on either side.
    /// </summary>
    private HarloweValue OpIsA(HarloweValue left, HarloweValue right)
    {
      if (right.Kind != HarloweValueKind.Datatype)
        return HarloweValue.OfError($"'is a' should only be used to compare type names, not a {right.Kind}");
      var context = _registry?.Context;
      var work = new MatchWork(context);
      bool isOfType = right.AsDatatype.IsTypeOf(left, work);
      work.Charge(context);
      return work.TooDeep ? HarloweValue.OfError(TooDeepMessage) : HarloweValue.OfBool(isOfType);
    }

    /// <summary>
    /// Matches the recursion caps elsewhere (the parsers, <c>ToSource</c>,
    /// <c>DeepCopyValue</c>, <c>(datapattern:)</c>). A value nested past this
    /// depth can genuinely reach the store — <c>DeepCopyValue</c> stops copying
    /// at its own cap rather than erroring, so a structure grown a level per
    /// turn survives — and an uncapped walk over one would be an uncatchable
    /// <see cref="System.StackOverflowException"/>, which this runtime's
    /// in-prose-errors-never-exceptions contract does not allow.
    /// </summary>
    private const int MaxMatchDepth = 256;

    private const string TooDeepMessage = "I was given values too large or nested too deeply to compare.";

    /// <summary>
    /// The most comparisons one <c>matches</c> makes, counting each ordering of a
    /// dataset it tries. Reference tries every ordering and locks up well before
    /// ten values, so this turns that hang into an in-prose error.
    /// </summary>
    private const long MaxMatchSteps = 4000000;

    /// <summary>
    /// The most comparisons one comparison with a determiner makes: whatever
    /// the render's budget allows. Each is a single cheap test, which 3.3.9
    /// makes without limit, so this stops only the hours-long ones.
    /// </summary>
    private const long MaxDeterminerSteps = (long)MacroContext.NestedRenderBudget * MatchStepsPerBudgetUnit;

    /// <summary>Comparisons that cost one unit of the render's budget, so that long <c>matches</c> in a loop can't run for minutes.</summary>
    private const int MatchStepsPerBudgetUnit = 16;

    /// <summary>What a <c>matches</c> may still compare once the render's budget is spent, so ordinary small checks keep working.</summary>
    private const long MinMatchSteps = 4096;

    /// <summary>The running count of one <c>matches</c>, limited by what the render can still afford.</summary>
    internal sealed class MatchWork
    {
      private readonly long _limit;

      /// <summary>Set when the values were nested too deeply, or took too many comparisons.</summary>
      public bool TooDeep;

      public long Steps;

      public MatchWork(MacroContext context, long most = MaxMatchSteps)
      {
        long affordable = context == null ? most : context.RemainingRenderBudget * (long)MatchStepsPerBudgetUnit;
        _limit = System.Math.Max(MinMatchSteps, System.Math.Min(most, affordable));
      }

      public bool Step() => Step(1);

      public bool Step(long count)
      {
        Steps += count;
        if (Steps <= _limit) return true;
        TooDeep = true;
        return false;
      }

      public void Charge(MacroContext context) => context?.SpendUpTo(Steps / MatchStepsPerBudgetUnit);
    }

    /// <summary><c>matches</c> as a plain test. Values too deep or too large to compare don't match.</summary>
    internal static bool Matches(HarloweValue left, HarloweValue right, MacroContext context)
    {
      var work = new MatchWork(context);
      bool matched = MatchesRecur(left, right, 0, work);
      work.Charge(context);
      return matched && !work.TooDeep;
    }

    /// <summary>
    /// The <c>matches</c>/<c>does not match</c> operator sites: runs the walk
    /// and turns a depth or size blow-out into an in-prose error rather than a
    /// bool. The <c>(unpack:)</c> pattern check does the same steps inline,
    /// since its non-match is an error with its own wording.
    /// </summary>
    private HarloweValue OpMatchesValue(HarloweValue left, HarloweValue right, bool negate)
    {
      var context = _registry?.Context;
      var work = new MatchWork(context);
      bool matched = MatchesRecur(left, right, 0, work);
      work.Charge(context);
      if (work.TooDeep) return HarloweValue.OfError(TooDeepMessage);
      return HarloweValue.OfBool(negate ? !matched : matched);
    }

    /// <summary>
    /// <c>matches</c> — reference's <c>matches</c> in
    /// <c>ts/utils/operationutils.ts</c>: structural equality, except that a
    /// datatype on <em>either</em> side is satisfied by the other side being of
    /// that type. That is what lets a data structure with datatypes in it serve
    /// as a pattern: <c>(a: 2, 3) matches (a: num, num)</c>.
    ///
    /// <para>Two datatypes match if either types the other, so
    /// <c>datatype matches num</c> is true (the <c>datatype</c> type accepts
    /// <c>num</c>) — reference's <c>||=</c> over both directions.</para>
    ///
    /// <para>A typed variable in a pattern matches by its type, and a spread
    /// datatype (<c>...num</c>) spans a run of array positions.</para>
    /// </summary>
    private static bool MatchesRecur(HarloweValue left, HarloweValue right, int depth, MatchWork work)
    {
      if (!work.Step()) return false;
      if (depth >= MaxMatchDepth) { work.TooDeep = true; return false; }

      if (left.Kind == HarloweValueKind.TypedVar) return MatchesRecur(left.AsTypedVar.Datatype, right, depth + 1, work);
      if (right.Kind == HarloweValueKind.TypedVar) return MatchesRecur(left, right.AsTypedVar.Datatype, depth + 1, work);

      if (left.Kind == HarloweValueKind.Datatype && left.AsDatatype.IsTypeOf(right, work)) return true;
      if (right.Kind == HarloweValueKind.Datatype && right.AsDatatype.IsTypeOf(left, work)) return true;

      if (left.Kind == HarloweValueKind.Array && right.Kind == HarloweValueKind.Array)
      {
        return MatchesArrays(left.AsArray, right.AsArray, depth, work);
      }

      if (left.Kind == HarloweValueKind.Dataset && right.Kind == HarloweValueKind.Dataset)
        return MatchesDatasets(left.AsDataset, right.AsDataset, depth, work);

      if (left.Kind == HarloweValueKind.Datamap && right.Kind == HarloweValueKind.Datamap)
      {
        // Reference sorts both entry lists and matches them pairwise, which for
        // string keys is exactly "same keys, values match" — a datatype can
        // never stand in for a key here, because our datamap keys are strings
        // rather than values.
        var lm = left.AsDatamap;
        var rm = right.AsDatamap;
        if (lm.Count != rm.Count) return false;
        foreach (var kv in lm)
        {
          if (!rm.TryGetValue(kv.Key, out var rv)) return false;
          if (!MatchesRecur(kv.Value, rv, depth + 1, work)) return false;
        }
        return true;
      }

      return left.Equals(right);
    }

    private static bool IsSpreadDatatype(HarloweValue value)
      => value.Kind == HarloweValueKind.Datatype && value.AsDatatype.IsSpread;

    /// <summary>
    /// The array walk in reference's <c>matches</c>. A spread datatype on either
    /// side takes as long a run from the other side as it can, which may be no
    /// run at all. Both sides have to be used up, so a spread left over when the
    /// other side runs out fails the match.
    /// </summary>
    private static bool MatchesArrays(List<HarloweValue> left, List<HarloweValue> right, int depth, MatchWork work)
    {
      int l = 0, r = 0;
      while (l < left.Count && r < right.Count)
      {
        if (IsSpreadDatatype(left[l]))
        {
          while (r < right.Count && MatchesRecur(left[l], right[r], depth + 1, work)) r++;
          l++;
        }
        else if (IsSpreadDatatype(right[r]))
        {
          while (l < left.Count && MatchesRecur(left[l], right[r], depth + 1, work)) l++;
          r++;
        }
        else
        {
          if (!MatchesRecur(left[l], right[r], depth + 1, work)) return false;
          l++;
          r++;
        }
      }
      return l >= left.Count && r >= right.Count;
    }

    /// <summary>
    /// Whether some ordering of <paramref name="right"/> matches
    /// <paramref name="left"/> as an array: reference's
    /// <c>permutations(...r).some(r =&gt; matches(l, r))</c>. With no datatype
    /// anywhere that's the same values, and with no spread datatype it's a
    /// one-to-one pairing. Neither needs every ordering. With a spread, the
    /// orderings are tried in turn, within <see cref="MaxMatchSteps"/>.
    /// </summary>
    private static bool MatchesDatasets(List<HarloweValue> left, List<HarloweValue> right, int depth, MatchWork work)
    {
      // A dataset level takes several calls where an array takes one, so it
      // counts for as many against the depth limit.
      depth += 3;
      if (!HasSpreadDatatype(left) && !HasSpreadDatatype(right))
      {
        if (left.Count != right.Count) return false;
        if (!Datasets.HoldsDatatype(left) && !Datasets.HoldsDatatype(right)) return Datasets.SameMembers(left, right);
        return PairsUp(left, right, depth, work);
      }

      // Heap's algorithm, as reference's `permutations` uses.
      var order = new List<HarloweValue>(right);
      if (MatchesArrays(left, order, depth, work)) return true;
      var counters = new int[order.Count];
      int i = 1;
      while (i < order.Count && !work.TooDeep)
      {
        if (counters[i] >= i)
        {
          counters[i] = 0;
          i++;
          continue;
        }
        int swap = i % 2 == 1 ? counters[i] : 0;
        var held = order[i];
        order[i] = order[swap];
        order[swap] = held;
        counters[i]++;
        i = 1;
        if (!work.Step()) return false;
        if (MatchesArrays(left, order, depth, work)) return true;
      }
      return false;
    }

    private static bool HasSpreadDatatype(List<HarloweValue> items)
    {
      for (int i = 0; i < items.Count; i++)
        if (IsSpreadDatatype(items[i])) return true;
      return false;
    }

    /// <summary>
    /// Whether each left value can be paired with its own right value that it
    /// matches: a maximum bipartite matching by augmenting paths.
    /// </summary>
    private static bool PairsUp(List<HarloweValue> left, List<HarloweValue> right, int depth, MatchWork work)
    {
      var partner = new int[right.Count];
      for (int i = 0; i < partner.Length; i++) partner[i] = -1;
      for (int l = 0; l < left.Count; l++)
      {
        var visited = new bool[right.Count];
        if (!TryPair(l, left, right, partner, visited, 0, depth, work)) return false;
      }
      return !work.TooDeep;
    }

    private static bool TryPair(int l, List<HarloweValue> left, List<HarloweValue> right, int[] partner, bool[] visited,
        int pathLength, int depth, MatchWork work)
    {
      // Each step of an augmenting path is a call, so a long one could overflow the stack.
      if (pathLength >= MaxMatchDepth) { work.TooDeep = true; return false; }
      for (int r = 0; r < right.Count; r++)
      {
        if (visited[r]) continue;
        bool matched = MatchesRecur(left[l], right[r], depth + 1, work);
        if (work.TooDeep) return false;
        if (!matched) continue;
        visited[r] = true;
        if (partner[r] < 0 || TryPair(partner[r], left, right, partner, visited, pathLength + 1, depth, work))
        {
          partner[r] = l;
          return true;
        }
        if (work.TooDeep) return false;
      }
      return false;
    }

    private static HarloweValue TypeError(string op, HarloweValue offender)
      => HarloweValue.OfError($"{op} does not apply to a {offender.Kind}");

    /// <summary>
    /// Resolve a property/key/index off <paramref name="container"/>. The
    /// accessor's AST shape matters: an <see cref="IdentifierNode"/> is treated
    /// as a name (datamap key, or reserved property like <c>length</c> on
    /// arrays/strings) unless it's in brackets; anything else is evaluated as
    /// a value and dispatched by container kind. Errors on the container short-circuit unchanged.
    /// </summary>
    private HarloweValue ResolveProperty(HarloweValue container, IExpressionNode accessor)
      => ResolveProperty(container, accessor, out _);

    /// <summary>
    /// The name a property <paramref name="accessor"/> names as written, as in
    /// <c>$a's name</c>, or null for one to evaluate. A name in brackets is
    /// evaluated, as reference's grouping makes it, so <c>$a's (it)</c> reads
    /// <c>it</c>'s value and <c>$a's (last)</c> is an error, as in 3.3.9.
    /// </summary>
    private static string WrittenName(IExpressionNode accessor)
      => accessor is IdentifierNode id && !id.Grouped ? id.Name : null;

    /// <summary>
    /// <see cref="ResolveProperty(HarloweValue, IExpressionNode)"/>, giving
    /// the value a computed <paramref name="accessor"/> evaluated to in
    /// <paramref name="key"/>, which is null for a name.
    /// </summary>
    private HarloweValue ResolveProperty(HarloweValue container, IExpressionNode accessor, out HarloweValue key)
    {
      key = null;
      if (container.IsError) return container;
      if (container.Kind == HarloweValueKind.HookName)
      {
        var step = WrittenName(accessor) is string stepName ? HarloweValue.OfString(stepName) : Evaluate(accessor);
        return step.IsError ? step : NarrowHookName(container, step);
      }

      if (WrittenName(accessor) is string written)
        return ResolveIdentifierAccessor(container, written);

      key = Evaluate(accessor);
      if (key.IsError) return key;
      // A computed string names a position or property as a written name
      // does: reference's compilePropertyIndex reads both the same way, so
      // `$a's ("last")` is `$a's last` and `$a's $k` with $k set to
      // "2ndtolast" is a range.
      if (key.Kind == HarloweValueKind.String)
        return ResolveIdentifierAccessor(container, key.AsString);
      // Reference reads each of an array's names before it looks at the
      // container, so any value with properties takes one.
      if (key.Kind == HarloweValueKind.Array && TakesPropertyArray(container.Kind))
        return ResolvePositions(container, key.AsArray);
      return ResolveValueAccessor(container, key);
    }

    /// <summary>
    /// What a property of a hook name selects: positions, ranges of them,
    /// <c>chars</c>, <c>lines</c>, <c>links</c> or <c>visited</c>. Anything but
    /// a position in an array of them is left out, as 3.3.9's jQuery finds no
    /// element for it, and only then is an unknown one an error.
    /// </summary>
    private static HarloweValue NarrowHookName(HarloweValue container, HarloweValue key)
    {
      if (key.Kind == HarloweValueKind.Array)
      {
        var positions = new List<double>(key.AsArray.Count);
        for (int i = 0; i < key.AsArray.Count; i++)
        {
          var error = StepOf(container, key.AsArray[i], out var one);
          if (error != null) return error;
          if (one.Kind == HookStepKind.Positions) positions.Add(one.Positions[0]);
        }
        return container.AsHookName.Narrowed(HookStep.AtEach(positions)).OrError();
      }
      return StepOf(container, key, out var step) ?? container.AsHookName.Narrowed(step).OrError();
    }

    private static HarloweValue StepOf(HarloweValue container, HarloweValue key, out HookStep step)
    {
      step = null;
      if (key.Kind == HarloweValueKind.Number)
      {
        if (key.AsNumber == 0) return ZerothError(container);
        step = HookStep.At(key.AsNumber);
        return null;
      }
      if (key.Kind == HarloweValueKind.String)
      {
        string name = key.AsString;
        switch (name)
        {
          case "chars": step = HookStep.Chars; return null;
          case "lines": step = HookStep.Lines; return null;
          case "links": step = HookStep.Links; return null;
          case "visited": step = HookStep.Visited; return null;
        }
        if (Ordinals.TryParse(name, out int index, out bool fromEnd))
        {
          if (index == 0) return NoZerothError(container);
          step = HookStep.At(fromEnd ? -(double)index : index);
          return null;
        }
        if (Ordinals.TryParseRange(name, out double from, out double to))
        {
          step = HookStep.Between(from, to);
          return null;
        }
      }
      string what = key.Kind == HarloweValueKind.String ? key.ToSource() : key.ObjectName;
      return HarloweValue.OfError($"You can only access position strings/numbers ('4th', 'last', '2ndlast', (2), etc.), slices ('1stTo2ndlast', '3rdTo5th'), 'chars', 'links', 'lines' and 'visited' of {container.ObjectName}, not {what}.");
    }

    private static HarloweValue NoGradientProperty(string what)
      => HarloweValue.OfError($"You can only get the 'angle' and 'stops' of a gradient, not {what}.");

    private static bool TakesPropertyArray(HarloweValueKind kind)
      => kind == HarloweValueKind.Array || kind == HarloweValueKind.String || kind == HarloweValueKind.Datamap
        || kind == HarloweValueKind.Colour || kind == HarloweValueKind.Gradient || kind == HarloweValueKind.Dataset
        || kind == HarloweValueKind.TypedVar || kind == HarloweValueKind.CustomMacro;

    /// <summary>
    /// An array of positions or data names, <c>$a's (a: 1, 3)</c> or
    /// <c>$d's (a: "a", "b")</c>: each is read as it would be alone, and the
    /// values come back as an array, or joined into a string for a string.
    /// 3.3.9 keeps each value whole, so <c>(a: (a: 1, 2), (a: 3, 4))'s (a: 1, 2)</c>
    /// has two values and <c>(a: 5, 6)'s (a: 1)</c> is <c>(a: 5)</c>, not
    /// 5; reference's <c>get()</c> in <c>ts/internaltypes/varref.ts</c> is the
    /// same loop. A determiner can't be one of the values, since it can't be
    /// stored.
    /// </summary>
    private HarloweValue ResolvePositions(HarloweValue container, List<HarloweValue> positions)
    {
      bool isString = container.Kind == HarloweValueKind.String;
      var text = isString ? new System.Text.StringBuilder() : null;
      var values = isString ? null : new List<HarloweValue>(positions.Count);
      // Split once, so many positions in a long string don't each walk it.
      var characters = isString ? CodePoints.Split(container.AsString) : null;
      for (int i = 0; i < positions.Count; i++)
      {
        var position = positions[i];
        int at = isString ? CharacterPosition(position, characters.Count) : 0;
        if (isString && at == 0 && characters.Count > 0
            && position.Kind == HarloweValueKind.String && position.AsString == "random")
          at = RandomIndex(characters.Count);
        if (at > 0)
        {
          text.Append(characters[at - 1]);
          continue;
        }
        HarloweValue value;
        if (container.Kind == HarloweValueKind.Datamap) value = ReadDataName(container, position);
        else if (position.Kind == HarloweValueKind.String) value = ResolveIdentifierAccessor(container, position.AsString);
        else if (position.Kind == HarloweValueKind.Number) value = ResolveValueAccessor(container, position);
        else value = PositionNameError(container, position);
        if (value.IsError) return value;
        if (value.Kind == HarloweValueKind.Determiner)
          return HarloweValue.OfError($"I can't use {value.ObjectName} as one of several values.");
        // A name like "length" gives a number, which 3.3.9 joins in as text.
        if (isString) text.Append(value.Kind == HarloweValueKind.String ? value.AsString : value.ToHarloweString());
        else values.Add(value);
      }
      return isString ? HarloweValue.OfString(text.ToString()) : HarloweValue.OfArray(values);
    }

    /// <summary>
    /// The 1-based position a number or a single ordinal names among
    /// <paramref name="count"/> characters, or 0 for anything else, a range,
    /// <c>random</c> or a position out of range among them, which the
    /// general path then reads or refuses.
    /// </summary>
    private static int CharacterPosition(HarloweValue position, int count)
    {
      if (position.Kind == HarloweValueKind.Number) return NumberPosition(position.AsNumber, count) ?? 0;
      if (position.Kind != HarloweValueKind.String || !Ordinals.TryParse(position.AsString, out int ordinal, out bool fromEnd))
        return 0;
      int index = fromEnd ? count - ordinal + 1 : ordinal;
      return index >= 1 && index <= count ? index : 0;
    }

    /// <summary>
    /// Reference's error for a value that names no position of an array or
    /// string, <c>youCanOnlyAccess</c> in <c>ts/internaltypes/varref.ts</c>.
    /// </summary>
    private static HarloweValue PositionNameError(HarloweValue container, HarloweValue position)
      => position.Kind == HarloweValueKind.String
        ? PositionNameError(container, position.AsString)
        : PositionNameErrorText(container, position.ObjectName);

    /// <summary>The same error for a name, quoted as reference's <c>toSource</c> quotes a string.</summary>
    private static HarloweValue PositionNameError(HarloweValue container, string name)
      => PositionNameErrorText(container, "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");

    private static HarloweValue PositionNameErrorText(HarloweValue container, string what)
      => HarloweValue.OfError($"You can only access position strings/numbers ('4th', 'last', '2ndlast', (2), etc.), slices ('1stTo2ndlast', '3rdTo5th'), 'length', 'some', 'any', 'all', 'start', 'end', and 'random' of {container.ObjectName}, not {what}.");

    /// <summary>
    /// The 1-based position a number names in a sequence of
    /// <paramref name="count"/>: a negative one counts from the end, so -1 is
    /// the last, reference's <c>convertNegativeProp</c>. Null when the number
    /// names no position there (0, a fraction, or past either end).
    /// </summary>
    private static int? NumberPosition(double n, int count)
    {
      if (n != System.Math.Floor(n) || n == 0) return null;
      if (n < 0) n = count + n + 1;
      if (n < 1 || n > count) return null;
      return (int)n;
    }

    /// <summary>Reference's wording for reading anything from a dataset but its length or a determiner.</summary>
    private static HarloweValue DatasetPropertyError()
      => HarloweValue.OfError("You can only access the 'length', 'some', 'any', and 'all' of a dataset. You can't access specific individual data values from datasets.");

    /// <summary>
    /// True when <paramref name="name"/> makes a determiner, reference's
    /// <c>Determiner</c> in <c>ts/internaltypes/varref.ts</c>: <c>some</c>,
    /// <c>all</c>, <c>start</c> or <c>end</c> of an array or string, and only
    /// the first two of a dataset, which has no order. Names are
    /// case-sensitive. <c>any</c> is <c>some</c> under Harlowe 3 and gone in
    /// Harlowe 4 (<see cref="HarloweProfile.AnyDeterminer"/>).
    /// </summary>
    private bool IsDeterminerName(string name, bool ordered)
    {
      switch (name)
      {
        case "some":
        case "all":
          return true;
        case "any":
          return _profile.AnyDeterminer;
        case "start":
        case "end":
          return ordered;
      }
      return false;
    }

    private HarloweValue ResolveIdentifierAccessor(HarloweValue container, string name)
    {
      switch (container.Kind)
      {
        case HarloweValueKind.CustomMacro:
        {
          if (name != "params") return HarloweValue.OfError($"a custom macro has no property '{name}'");
          var parameters = container.AsCustomMacro.Parameters;
          var list = new List<HarloweValue>(parameters.Count);
          for (int i = 0; i < parameters.Count; i++) list.Add(HarloweValue.OfTypedVar(parameters[i]));
          return HarloweValue.OfArray(list);
        }
        case HarloweValueKind.TypedVar:
          if (name == "name") return HarloweValue.OfString(container.AsTypedVar.Name);
          if (name == "datatype") return container.AsTypedVar.DatatypeProperty;
          return HarloweValue.OfError($"a typed variable name has no property '{name}'");
        case HarloweValueKind.Dataset:
          if (name == "length") return HarloweValue.OfNumber(container.AsDataset.Count);
          if (IsDeterminerName(name, ordered: false)) return HarloweValue.OfDeterminer(new DeterminerValue(name, container));
          return DatasetPropertyError();
        case HarloweValueKind.Datamap:
          return ReadDataName(container, HarloweValue.OfString(name));
        case HarloweValueKind.Array:
          if (name == "length") return HarloweValue.OfNumber(container.AsArray.Count);
          if (IsDeterminerName(name, ordered: true)) return HarloweValue.OfDeterminer(new DeterminerValue(name, container));
          if (name == "random")
          {
            if (container.AsArray.Count == 0)
              return EmptyRandomError("array");
            return IndexArray(container.AsArray, RandomIndex(container.AsArray.Count));
          }
          if (Ordinals.TryParse(name, out int aIdx, out bool aFromEnd))
          {
            if (aIdx == 0) return NoZerothError(container);
            int target = aFromEnd ? container.AsArray.Count - aIdx + 1 : aIdx;
            return IndexArray(container.AsArray, target);
          }
          if (Ordinals.TryParseRange(name, out double aFrom, out double aTo))
            return Slice(container, aFrom, aTo);
          return PositionNameError(container, name);
        case HarloweValueKind.String:
          // Strings count and index by Unicode code point, not UTF-16 code
          // unit — reference Harlowe spreads strings into code points (JS
          // `[...str]`), so an astral character (surrogate pair) is one
          // character, not two.
          if (name == "length") return HarloweValue.OfNumber(CodePointCount(container.AsString));
          // All but start and end are compared character by character.
          if (container.AsString.Length > MaxTogether && name != "start" && name != "end" && IsDeterminerName(name, ordered: true)
              && CodePointCount(container.AsString) > MaxTogether) return TooManyValues();
          if (IsDeterminerName(name, ordered: true)) return HarloweValue.OfDeterminer(new DeterminerValue(name, container));
          if (name == "random")
          {
            int chars = CodePointCount(container.AsString);
            if (chars == 0)
              return EmptyRandomError("string");
            return IndexString(container.AsString, RandomIndex(chars));
          }
          if (Ordinals.TryParse(name, out int sIdx, out bool sFromEnd))
          {
            if (sIdx == 0) return NoZerothError(container);
            int target = sFromEnd ? CodePointCount(container.AsString) - sIdx + 1 : sIdx;
            return IndexString(container.AsString, target);
          }
          if (Ordinals.TryParseRange(name, out double sFrom, out double sTo))
            return Slice(container, sFrom, sTo);
          return PositionNameError(container, name);
        case HarloweValueKind.Colour:
        {
          // r/g/b/a plus derived h/s/l — reference colour.ts's getProperty.
          // (lch/oklch data names are deferred with the LCH colour models.)
          var prop = container.AsColour.GetProperty(name);
          if (prop != null) return prop;
          return HarloweValue.OfError($"a colour has no property '{name}'");
        }
        case HarloweValueKind.Gradient:
          return container.AsGradient.GetProperty(name) ?? NoGradientProperty($"\"{name}\"");
        default:
          return HarloweValue.OfError($"a {container.Kind} has no properties");
      }
    }

    /// <summary>
    /// A range name's slice of an array or a string (code points), such as
    /// <c>$a's 2ndto4th</c>: reference's <c>get()</c> in
    /// <c>ts/internaltypes/varref.ts</c> hands the two positions to
    /// <c>subset()</c>, the arithmetic of <c>(subarray:)</c> and
    /// <c>(substring:)</c>, so a range past the end is cut short and a
    /// descending one is read forwards.
    /// </summary>
    private static HarloweValue Slice(HarloweValue container, double from, double to)
    {
      if (container.Kind == HarloweValueKind.String)
      {
        var codePoints = CodePoints.Split(container.AsString);
        string textError = Macros.Subset.TrySlice(from, to, codePoints.Count, "substring", out int textStart, out int textEnd);
        if (textError != null) return HarloweValue.OfError(textError);
        var text = new System.Text.StringBuilder();
        for (int i = textStart; i < textEnd; i++) text.Append(codePoints[i]);
        return HarloweValue.OfString(text.ToString());
      }
      var items = container.AsArray;
      string error = Macros.Subset.TrySlice(from, to, items.Count, "subarray", out int start, out int end);
      if (error != null) return HarloweValue.OfError(error);
      var slice = new List<HarloweValue>(System.Math.Max(0, end - start));
      for (int i = start; i < end; i++) slice.Add(Macros.ArrayMacroSupport.Cloned(items[i]));
      return HarloweValue.OfArray(slice);
    }

    private static HarloweValue ResolveValueAccessor(HarloweValue container, HarloweValue key)
    {
      switch (container.Kind)
      {
        case HarloweValueKind.Datamap:
          return ReadDataName(container, key);
        case HarloweValueKind.Array:
          if (key.Kind != HarloweValueKind.Number) return PositionNameError(container, key);
          if (key.AsNumber == 0) return ZerothError(container);
          return IndexArray(container.AsArray, NumberPosition(key.AsNumber, container.AsArray.Count) ?? key.AsNumber);
        case HarloweValueKind.String:
          if (key.Kind != HarloweValueKind.Number) return PositionNameError(container, key);
          if (key.AsNumber == 0) return ZerothError(container);
          return IndexString(container.AsString, NumberPosition(key.AsNumber, CodePointCount(container.AsString)) ?? key.AsNumber);
        case HarloweValueKind.Dataset:
          return DatasetPropertyError();
        default:
          return container.Kind == HarloweValueKind.Gradient ? NoGradientProperty(key.ObjectName) : HarloweValue.OfError($"a {container.Kind} has no properties");
      }
    }

    private static HarloweValue ZerothError(HarloweValue container)
      => HarloweValue.OfError($"You can't access elements at position 0 of {container.ObjectName}.");

    /// <summary>Reference's <c>noZeroth</c> error, for the ordinals 0th and 0thlast.</summary>
    private static HarloweValue NoZerothError(HarloweValue container)
      => HarloweValue.OfError($"You can't access the '0th' or '0thlast' position of {container.ObjectName}.");

    private static HarloweValue ReadDataName(HarloweValue map, HarloweValue key)
    {
      var nameError = CheckDataName(map, key, out var name);
      if (nameError != null) return nameError;
      if (map.AsDatamap.TryGetValue(name, out var v)) return v;
      return MissingDataName(name);
    }

    /// <summary>
    /// Reference's <c>isValidDatamapName</c>. A datamap's data names are
    /// strings and numbers, and a string that JavaScript reads as a number
    /// can't be used beside that number: once <c>1</c> is a name, <c>"1"</c>
    /// can be neither read nor added, and the other way round. Returns the
    /// error, or null with <paramref name="name"/> set.
    /// </summary>
    internal static HarloweValue CheckDataName(HarloweValue map, HarloweValue key, out DataName name)
    {
      if (key.Kind == HarloweValueKind.String) name = DataName.Of(key.AsString);
      else if (key.Kind == HarloweValueKind.Number) name = DataName.Of(key.AsNumber);
      else
      {
        name = default(DataName);
        return HarloweValue.OfError($"Only strings and numbers can be used as data names for {map.ObjectName}, not {key.ObjectName}.");
      }
      if (name.TryGetCounterpart(out var other) && map.AsDatamap.ContainsKey(other))
        return HarloweValue.OfError($"You mustn't use both {name.ObjectName} and {other.ObjectName} as data names in the same datamap.");
      return null;
    }

    private static HarloweValue MissingDataName(DataName name)
      => HarloweValue.OfError($"datamap has no key {DescribeName(name)}");

    /// <summary>How reference names a data name in an error: <c>'name'</c>, or <c>(2)</c> for a number.</summary>
    private static string DescribeName(DataName name)
      => name.IsNumber ? "(" + name.Text + ")" : "'" + name.Text + "'";

    private static string Capitalised(string s)
      => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

    // Harlowe arrays/strings are 1-based; non-integer or out-of-range indices error.
    private static HarloweValue IndexArray(List<HarloweValue> arr, double idx)
    {
      if (idx != System.Math.Floor(idx))
        return HarloweValue.OfError($"array index must be a whole number; got {HarloweValue.FormatNumber(idx)}");
      int i = (int)idx;
      if (i < 1 || i > arr.Count)
        return HarloweValue.OfError($"array index {i} is out of range (1..{arr.Count})");
      return arr[i - 1];
    }

    private static HarloweValue IndexString(string s, double idx)
    {
      if (idx != System.Math.Floor(idx))
        return HarloweValue.OfError($"string index must be a whole number; got {HarloweValue.FormatNumber(idx)}");
      int i = (int)idx;
      int count = CodePointCount(s);
      if (i < 1 || i > count)
        return HarloweValue.OfError($"string index {i} is out of range (1..{count})");
      // Walk to the i-th code point (1-based), returning the whole code point
      // — both halves of a surrogate pair — rather than a lone surrogate.
      int seen = 0;
      for (int p = 0; p < s.Length; p++)
      {
        bool pair = char.IsHighSurrogate(s[p]) && p + 1 < s.Length && char.IsLowSurrogate(s[p + 1]);
        if (++seen == i)
          return HarloweValue.OfString(pair ? s.Substring(p, 2) : s[p].ToString());
        if (pair) p++;
      }
      return HarloweValue.OfError($"string index {i} is out of range (1..{count})");
    }

    /// <summary>
    /// Counts Unicode code points in <paramref name="s"/> (surrogate pairs as
    /// one), matching reference Harlowe's code-point string model rather than
    /// .NET's UTF-16 code-unit <see cref="string.Length"/>. Delegates to the
    /// shared <see cref="CodePoints"/> helper.
    /// </summary>
    private static int CodePointCount(string s) => CodePoints.Count(s);
  }
}
