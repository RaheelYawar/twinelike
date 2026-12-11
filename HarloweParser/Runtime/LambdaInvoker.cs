using Harlowe.Ast.Expression;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Shared utility every lambda-consuming macro routes through. Binds the
  /// lambda's parameter to one item, binds the implicit <c>it</c> and
  /// <c>pos</c> identifiers for the iteration, runs the appropriate clause
  /// through a fresh <see cref="ExpressionEvaluator"/> built from the
  /// caller's <see cref="MacroContext"/>, and restores the prior bindings
  /// before returning. Errors short-circuit; the lambda sees the caller's
  /// variable store at invocation time rather than at construction time, so
  /// no closure capture is needed.
  ///
  /// <para>
  /// Shipped: <see cref="EvalPredicate"/> for <c>where</c>-clause lambdas
  /// (<c>(find:)</c>, <c>(all-pass:)</c>, <c>(some-pass:)</c>,
  /// <c>(none-pass:)</c>), <see cref="EvalTransform"/> for <c>via</c>-clause
  /// lambdas (<c>(altered:)</c>), and <see cref="EvalFold"/> for
  /// <c>making</c>+<c>via</c> fold lambdas (<c>(folded:)</c>). Body-position
  /// iteration for <c>(for:)</c> binds inline in <c>Changer.Apply</c> rather
  /// than routing here.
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
    /// Bind <paramref name="item"/> to the lambda's parameter (or to the
    /// <c>it</c> slot when the parameter is implicit), bind <c>pos</c> to
    /// <paramref name="pos"/>, evaluate the <c>where</c> clause, and return
    /// its boolean result. A non-boolean clause result or a clause-side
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
        // variable, and `it` is still set to it.
        var typeError = CheckType(node.ParameterDatatype, node.ParameterName, node.ParameterIsTemporary, item, ctx, null);
        if (typeError != null) return typeError;
        ctx.Store.SetIt(item);
        return HarloweValue.OfBool(true);
      }

      var result = EvaluateClause(lambda, item, pos, ctx, node.WhereClause);
      if (result.IsError) return result;
      if (result.Kind != HarloweValueKind.Bool)
        return HarloweValue.OfError($"This lambda's 'where' clause must evaluate to true or false, not {result.ObjectName}.");
      // A comparison in the clause moved `it`; 3.3.9's apply() puts the item
      // back once the `where` clause has run.
      ctx.Store.SetIt(item);
      return result;
    }

    /// <summary>
    /// Bind <paramref name="item"/> to the lambda's parameter (or to the
    /// <c>it</c> slot) and <c>pos</c> to <paramref name="pos"/>, evaluate
    /// the <c>via</c> clause, and return its result. Used by
    /// transform-flavoured macros (<c>(altered:)</c>, etc.). Unlike
    /// <see cref="EvalPredicate"/>, the result kind is unconstrained — a
    /// transform can produce any value.
    /// </summary>
    public static HarloweValue EvalTransform(LambdaValue lambda, HarloweValue item, int pos, MacroContext ctx)
    {
      if (item.IsError) return item;
      if (lambda == null || lambda.Node == null) return HarloweValue.OfError("missing lambda");
      if (lambda.Node.ViaClause == null) return HarloweValue.OfError("lambda has no 'via' clause");
      return EvaluateClause(lambda, item, pos, ctx, lambda.Node.ViaClause);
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
      var typeError = CheckType(node.ParameterDatatype, node.ParameterName, node.ParameterIsTemporary, item, ctx, evaluator)
        ?? CheckType(node.MakingDatatype, node.MakingName, node.MakingIsTemporary, accumulator, ctx, evaluator);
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
    /// For a typed lambda variable, <c>num-type _x</c>, the error when
    /// <paramref name="value"/> isn't of its type, reference's
    /// <c>setArgument</c> in <c>ts/datatypes/lambda.ts</c>, which sets the
    /// variable through a <c>TypedVar</c>; null when it is, or the variable
    /// has no type. The type is evaluated each time, in the caller's scope.
    /// </summary>
    internal static HarloweValue CheckType(IExpressionNode datatype, string name, bool isTemporary, HarloweValue value, MacroContext ctx, ExpressionEvaluator evaluator)
    {
      if (datatype == null || name == null) return null;
      evaluator = evaluator ?? new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker, ctx.Rng, ctx.Profile);
      var type = evaluator.Evaluate(datatype);
      if (type.IsError) return type;
      if (ExpressionEvaluator.Matches(value, type, ctx)) return null;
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
    /// Shared binding-and-evaluation core for predicate and transform
    /// clauses. Sets <c>it</c> to the item, as reference's <c>apply()</c>
    /// does, and never restores it, so after a macro runs a lambda <c>it</c>
    /// is the last item it saw, or what a comparison in the clause left
    /// there. <c>pos</c> is bound to the iteration position for the clause
    /// only, and the named parameter on top when the lambda has one. Errors
    /// propagate as-is — the caller layer adds clause-kind validation.
    /// </summary>
    private static HarloweValue EvaluateClause(LambdaValue lambda, HarloweValue item, int pos, MacroContext ctx, IExpressionNode clause)
    {
      var tooDeep = TooDeep(ctx);
      if (tooDeep != null) return tooDeep;
      var node = lambda.Node;
      var evaluator = new ExpressionEvaluator(ctx.Store, ctx.EvaluationContext, ctx.Invoker, ctx.Rng, ctx.Profile);
      var typeError = CheckType(node.ParameterDatatype, node.ParameterName, node.ParameterIsTemporary, item, ctx, evaluator);
      if (typeError != null) return typeError;

      ctx.Store.SetIt(item);
      using (ctx.Store.PushPosBinding(pos))
      {
        if (node.ParameterName == null)
          return evaluator.Evaluate(clause);
        using (ctx.Store.PushBinding(node.ParameterName, node.ParameterIsTemporary, item))
          return evaluator.Evaluate(clause);
      }
    }
  }
}
