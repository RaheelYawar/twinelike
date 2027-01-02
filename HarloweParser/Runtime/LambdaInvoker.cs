using Harlowe.Ast.Expression;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Shared utility every lambda-consuming macro routes through, reference's
  /// <c>apply()</c> in <c>ts/datatypes/lambda.ts</c>. Binds the lambda's
  /// parameter and <c>pos</c> to one item for the clause, sets the implicit
  /// <c>it</c>, runs the clauses through a fresh
  /// <see cref="ExpressionEvaluator"/> built from the caller's
  /// <see cref="MacroContext"/>, and restores the parameter and <c>pos</c>
  /// before returning. <c>it</c> is never restored, as in reference. Errors
  /// short-circuit; the lambda sees the caller's variable store at invocation
  /// time rather than at construction time, so no closure capture is needed.
  ///
  /// <para>
  /// Shipped: <see cref="EvalPredicate"/> for <c>where</c>-clause lambdas
  /// (<c>(find:)</c>, <c>(all-pass:)</c>, <c>(some-pass:)</c>,
  /// <c>(none-pass:)</c>), <see cref="EvalTransform"/> for <c>via</c>-clause
  /// lambdas (<c>(sorted:)</c>), <see cref="EvalWhereVia"/> for a
  /// <c>via</c> lambda that may also have a <c>where</c> clause
  /// (<c>(altered:)</c>, <c>(dm-altered:)</c>), <see cref="EvalFold"/> for
  /// <c>making</c>+<c>via</c> fold lambdas (<c>(folded:)</c>), and
  /// <see cref="EvalWhen"/> for <c>(event:)</c>'s <c>when</c>. <c>(for:)</c>
  /// filters its items through <see cref="EvalPredicate"/> when its lambda
  /// has a <c>where</c> clause or a typed variable, and binds the loop
  /// variable for the hook itself, in <c>Changer</c>.
  /// </para>
  ///
  /// <para>
  /// The <c>pos</c> parameter on each entry point is the
  /// 1-indexed iteration position. Callers supply <c>i + 1</c> from their
  /// item loop. The binding exposes <c>pos</c> as an identifier inside the
  /// lambda clause body, matching reference Harlowe (see the <c>pos</c>
  /// binding in <c>ts/datatypes/lambda.ts</c>'s <c>apply()</c>).
  /// </para>
  /// </summary>
  public static class LambdaInvoker
  {
    /// <summary>
    /// Bind <paramref name="item"/> to the lambda's parameter, set <c>it</c>
    /// to it and bind <c>pos</c> to <paramref name="pos"/>, evaluate the
    /// <c>where</c> clause, and return its boolean result. Afterwards <c>it</c>
    /// is the item again, unless the item is one JavaScript counts as false
    /// (see <see cref="Run"/>). A non-boolean clause result or a clause-side
    /// error surfaces as a <see cref="HarloweValueKind.Error"/> value; the
    /// caller is expected to short-circuit on it.
    /// </summary>
    public static HarloweValue EvalPredicate(LambdaValue lambda, HarloweValue item, int pos, MacroContext ctx)
    {
      if (item.IsError) return item;
      if (lambda == null || lambda.Node == null) return HarloweValue.OfError("missing lambda");
      var node = lambda.Node;
      if (node.WhereClause == null)
      {
        if (!node.IsEach) return HarloweValue.OfError("lambda has no 'where' clause");
        // `each _x` is `_x where true`: the item still has to suit a typed
        // variable, and `it` is still set to it. Reading a type can run a
        // macro that runs this lambda again, so the depth limit comes first.
        var tooDeep = TooDeep(ctx);
        if (tooDeep != null) return tooDeep;
        var typeError = CheckType(lambda, false, item, ctx, null);
        if (typeError != null) return typeError;
        ctx.Store.SetIt(item);
        return HarloweValue.OfBool(true);
      }
      return Run(lambda, item, pos, ctx, node.WhereClause, null);
    }

    /// <summary>
    /// Bind <paramref name="item"/> to the lambda's parameter, set <c>it</c>
    /// to it and bind <c>pos</c> to <paramref name="pos"/>, evaluate the
    /// <c>via</c> clause, and return its result. Used by transform-flavoured
    /// macros (<c>(sorted:)</c>, <c>(replaced:)</c>). Unlike
    /// <see cref="EvalPredicate"/>, the result kind is unconstrained — a
    /// transform can produce any value. Any <c>where</c> clause is ignored;
    /// <see cref="EvalWhereVia"/> runs both.
    /// </summary>
    public static HarloweValue EvalTransform(LambdaValue lambda, HarloweValue item, int pos, MacroContext ctx)
    {
      if (item.IsError) return item;
      if (lambda == null || lambda.Node == null) return HarloweValue.OfError("missing lambda");
      if (lambda.Node.ViaClause == null) return HarloweValue.OfError("lambda has no 'via' clause");
      return Run(lambda, item, pos, ctx, null, lambda.Node.ViaClause);
    }

    /// <summary>
    /// Run a <c>via</c> lambda that may also have a <c>where</c> clause on
    /// one item, as reference's <c>apply()</c> does for <c>(altered:)</c> and <c>(dm-altered:)</c>:
    /// the <c>where</c> clause runs, then the <c>via</c> clause runs even when
    /// the item was rejected, so whatever the <c>via</c> clause does to
    /// <c>it</c> or the random stream happens all the same:
    /// <c>(altered: _x where false via 3 &lt; 4, 5)(print: it)</c> shows 53.
    /// Returns the <c>via</c> result, or null for an item the <c>where</c>
    /// clause rejected. An error from the <c>where</c> clause, or a result
    /// that isn't a boolean, comes back as an error value. An error from the
    /// <c>via</c> clause comes back only for an item the <c>where</c> clause
    /// accepted, as reference drops a rejected item's <c>via</c> result.
    /// </summary>
    public static HarloweValue EvalWhereVia(LambdaValue lambda, HarloweValue item, int pos, MacroContext ctx)
    {
      if (item.IsError) return item;
      if (lambda == null || lambda.Node == null) return HarloweValue.OfError("missing lambda");
      if (lambda.Node.ViaClause == null) return HarloweValue.OfError("lambda has no 'via' clause");
      return Run(lambda, item, pos, ctx, lambda.Node.WhereClause, lambda.Node.ViaClause);
    }

    /// <summary>
    /// Bind <paramref name="item"/> to the lambda's item parameter and
    /// <paramref name="accumulator"/> to its <c>making</c> parameter, bind
    /// <c>pos</c> to <paramref name="pos"/>, evaluate the <c>via</c> clause,
    /// and return the result — the new accumulator value. Used by
    /// <c>(folded:)</c>. The lambda must carry both a <c>making</c> name and
    /// a <c>via</c> clause; anything else surfaces as an in-prose error.
    /// <c>it</c> becomes an error, because reference's <c>apply()</c> won't let
    /// a <c>making</c> lambda use it, and stays one after the fold.
    ///
    /// <para>A <c>where</c> clause, when present, filters the fold: it is
    /// evaluated under the same bindings, and a false result returns
    /// <paramref name="accumulator"/> unchanged — reference's (folded:)
    /// keeps the prior <c>making</c> value when the lambda yields
    /// <c>null</c> (the null-filter branch of its <c>reduce</c> in
    /// <c>ts/macrolib/datastructures.ts</c>). Callers never hand the seed
    /// value through here, so it is exempt from the filter, per 3.3.6.</para>
    /// </summary>
    public static HarloweValue EvalFold(LambdaValue lambda, HarloweValue accumulator, HarloweValue item, int pos, MacroContext ctx)
    {
      if (accumulator.IsError) return accumulator;
      if (item.IsError) return item;
      if (lambda == null || lambda.Node == null) return HarloweValue.OfError("missing lambda");

      var node = lambda.Node;
      if (node.MakingName == null) return HarloweValue.OfError("(folded:) lambda must have a 'making' clause");
      if (node.ViaClause == null) return HarloweValue.OfError("(folded:) lambda must have a 'via' clause");
      var tooDeep = TooDeep(ctx);
      if (tooDeep != null) return tooDeep;

      var evaluator = new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker, ctx.Rng, ctx.Profile);

      // The item variable takes its value first, then the accumulator, as in
      // reference's apply(), so a type error names the item's first.
      var typeError = CheckType(lambda, false, item, ctx, evaluator)
        ?? CheckType(lambda, true, accumulator, ctx, evaluator);
      if (typeError != null) return typeError;

      ctx.Store.SetIt(HarloweValue.OfError($"I can't use 'it', or an implied 'it', in {Describe(node)}"));
      using (ctx.Store.PushPosBinding(pos))
      using (ctx.Store.PushBinding(node.MakingName, node.MakingIsTemporary, accumulator))
      using (node.ParameterName != null
               ? ctx.Store.PushBinding(node.ParameterName, node.ParameterIsTemporary, item)
               : null)
      {
        if (node.WhereClause != null)
        {
          var keep = evaluator.Evaluate(node.WhereClause);
          if (keep.IsError) return keep;
          if (keep.Kind != HarloweValueKind.Bool)
            return HarloweValue.OfError($"This lambda's 'where' clause must evaluate to true or false, not {keep.ObjectName}.");
          if (!keep.AsBool) return accumulator;
        }
        return evaluator.Evaluate(node.ViaClause);
      }
    }

    /// <summary>
    /// Whether a <c>when</c> lambda's condition is true now. It has no item, so
    /// <c>it</c> is an error in it, and stays one afterwards, as in reference's
    /// <c>apply()</c>. A result that isn't a boolean is an error too, which 3.3.9
    /// words as for a <c>where</c> clause. A <c>where</c> lambda runs the same
    /// way, as one given as a passage's <c>storylet</c> with <c>(metadata:)</c>
    /// does.
    /// </summary>
    internal static HarloweValue EvalWhen(LambdaValue lambda, MacroContext ctx)
    {
      var tooDeep = TooDeep(ctx);
      if (tooDeep != null) return tooDeep;
      ctx.Store.SetIt(HarloweValue.OfError($"I can't use 'it', or an implied 'it', in {Describe(lambda.Node)}"));
      var verdict = new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker, ctx.Rng, ctx.Profile).Evaluate(lambda.Node.WhenClause ?? lambda.Node.WhereClause);
      if (verdict.IsError || verdict.Kind == HarloweValueKind.Bool) return verdict;
      return HarloweValue.OfError($"This lambda's 'where' clause must evaluate to true or false, not {verdict.ObjectName}.");
    }

    /// <summary>
    /// For a typed lambda variable, <c>num-type _x</c>, the error when
    /// <paramref name="value"/> isn't of its type, reference's
    /// <c>setArgument</c> in <c>ts/datatypes/lambda.ts</c>, which sets the
    /// variable through a <c>TypedVar</c>; null when it is, or the variable
    /// has no type. <paramref name="making"/> picks the <c>making</c> variable
    /// over the item variable. The type is the one read when the lambda was
    /// made; a lambda built from its node alone reads it now.
    /// </summary>
    internal static HarloweValue CheckType(LambdaValue lambda, bool making, HarloweValue value, MacroContext ctx, ExpressionEvaluator evaluator)
    {
      var node = lambda.Node;
      var datatype = making ? node.MakingDatatype : node.ParameterDatatype;
      string name = making ? node.MakingName : node.ParameterName;
      if (datatype == null || name == null) return null;
      var type = making ? lambda.MakingType : lambda.ParameterType;
      if (type == null)
      {
        evaluator = evaluator ?? new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker, ctx.Rng, ctx.Profile);
        type = evaluator.LambdaVariableType(datatype);
        if (type.IsError) return type;
      }
      if (ExpressionEvaluator.Matches(value, type, ctx)) return null;
      bool isTemporary = making ? node.MakingIsTemporary : node.ParameterIsTemporary;
      return HarloweValue.OfError($"I can't set {(isTemporary ? "_" : "$")}{name} to {value.ObjectName} because it's been restricted to {type.ToSource()}-type data.");
    }

    /// <summary>
    /// A lambda whose clause calls a macro that runs the same lambda again, as
    /// <c>(set: $f to _x via (altered: $f, _x))(altered: $f, 1)</c> does, would
    /// recurse until the host's stack ran out, a crash no host can catch. So a
    /// clause starts only within the limits a custom macro call has: an
    /// expression depth, and stack room where the runtime can tell.
    /// </summary>
    private static HarloweValue TooDeep(MacroContext ctx)
    {
      bool deep = ctx.Invoker is MacroRegistry registry && registry.EvaluationDepth > CustomMacroRunner.MaxEvaluationDepth;
      return deep || !CustomMacroRunner.HasStackRoom() ? HarloweValue.OfError(CustomMacroRunner.TooDeepMessage) : null;
    }

    /// <summary>
    /// Reference's name for a lambda in messages, its <c>objectName</c> in
    /// <c>ts/datatypes/lambda.ts</c>: the clauses it has, in a fixed order.
    /// </summary>
    internal static string Describe(LambdaNode node)
    {
      var sb = new System.Text.StringBuilder("a \"");
      if (node.MakingName != null) sb.Append("making ... ");
      if (node.IsEach) sb.Append("each ... ");
      if (node.WhereClause != null) sb.Append("where ... ");
      if (node.WhenClause != null) sb.Append("when ... ");
      if (node.ViaClause != null) sb.Append("via ... ");
      return sb.Append("\" lambda").ToString();
    }

    /// <summary>
    /// The binding-and-evaluation core of every lambda without a
    /// <c>making</c> clause, reference's <c>apply()</c>. It sets <c>it</c> to
    /// the item and never restores it, so after a macro runs a lambda <c>it</c>
    /// is the last item it saw, or what the last clause left there. Once a
    /// <c>where</c> clause has run, <c>it</c> goes back to the item, but only
    /// when JavaScript counts the item as true (reference's
    /// <c>if (loopArg &amp;&amp; …)</c>): after <c>0</c>, <c>""</c> or
    /// <c>false</c>, <c>it</c> keeps what the clause left there, so
    /// <c>(find: _x where 1 &lt; 2, 0)(print: it)</c> shows 01. <c>pos</c> and
    /// the named parameter are bound for the clauses only.
    ///
    /// <para>With a <c>where</c> clause, returns its verdict when there is no
    /// <paramref name="via"/>; otherwise the <c>via</c> result, or null when
    /// the <c>where</c> clause rejected the item. The <c>where</c> clause's
    /// error, or its non-boolean result, wins over the <c>via</c> clause's
    /// error, as reference's <c>where()</c> takes both results.</para>
    /// </summary>
    private static HarloweValue Run(LambdaValue lambda, HarloweValue item, int pos, MacroContext ctx, IExpressionNode where, IExpressionNode via)
    {
      var tooDeep = TooDeep(ctx);
      if (tooDeep != null) return tooDeep;
      var node = lambda.Node;
      var evaluator = new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker, ctx.Rng, ctx.Profile);
      var typeError = CheckType(lambda, false, item, ctx, evaluator);
      if (typeError != null) return typeError;

      ctx.Store.SetIt(item);
      using (ctx.Store.PushPosBinding(pos))
      using (node.ParameterName != null
               ? ctx.Store.PushBinding(node.ParameterName, node.ParameterIsTemporary, item)
               : null)
      {
        if (where == null) return evaluator.Evaluate(via);
        var verdict = evaluator.Evaluate(where);
        if (IsTruthy(item)) ctx.Store.SetIt(item);
        var result = via == null ? null : evaluator.Evaluate(via);
        if (verdict.IsError) return verdict;
        if (verdict.Kind != HarloweValueKind.Bool)
          return HarloweValue.OfError($"This lambda's 'where' clause must evaluate to true or false, not {verdict.ObjectName}.");
        if (via == null) return verdict;
        return verdict.AsBool ? result : null;
      }
    }

    /// <summary>
    /// Whether JavaScript counts <paramref name="value"/> as true: every value
    /// but <c>false</c>, the number 0 (and NaN) and the empty string.
    /// </summary>
    private static bool IsTruthy(HarloweValue value)
    {
      switch (value.Kind)
      {
        case HarloweValueKind.Bool: return value.AsBool;
        case HarloweValueKind.Number: return value.AsNumber != 0 && !double.IsNaN(value.AsNumber);
        case HarloweValueKind.String: return value.AsString.Length > 0;
        default: return true;
      }
    }
  }
}
