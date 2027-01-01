namespace Harlowe.Ast.Expression
{
  /// <summary>
  /// A lambda expression: the right-hand side of a macro argument that consumes
  /// behaviour rather than a fixed value. Covers every permutation Harlowe
  /// recognises with a single node carrying nullable clauses, since the variant
  /// space is small and AST consumers benefit from one Visit overload.
  ///
  /// <para>
  /// The surface shapes, all expressed by setting fields below:
  /// </para>
  /// <list type="bullet">
  /// <item><description><c>_x where _x &gt; 5</c> — explicit parameter + predicate.</description></item>
  /// <item><description><c>where it &gt; 5</c> — implicit parameter (the evaluator
  /// binds <c>it</c> at invocation).</description></item>
  /// <item><description><c>_x making _total via _total + _x</c> — fold lambda
  /// with an item parameter and an accumulator; the item parameter can be left
  /// out, <c>making _n via _n + 1</c>.</description></item>
  /// <item><description><c>each _x</c>, alone or followed by clauses.</description></item>
  /// </list>
  /// <para>
  /// The variables are temp variables, optionally typed (<c>num-type _x</c>), as
  /// 3.3.9 requires; the parser refuses a story variable.
  /// </para>
  ///
  /// <para>
  /// Lambdas see the caller's scope at invocation time (no closure capture).
  /// The runtime wrapper is <see cref="Harlowe.Runtime.LambdaValue"/>, a
  /// reference to this node and the values of its variables' types.
  /// </para>
  /// </summary>
  public class LambdaNode : IExpressionNode
  {
    /// <summary>Bound parameter name without sigil. Null for the implicit-<c>it</c> form.</summary>
    public string ParameterName;

    /// <summary>True if the parameter was written as a temporary (<c>_x</c>) rather than a story (<c>$x</c>) variable.</summary>
    public bool ParameterIsTemporary;

    /// <summary>Unused, always null: a typed parameter's type is <see cref="ParameterDatatype"/>.</summary>
    public string ParameterType;

    /// <summary>
    /// The type of a typed parameter, the <c>num</c> of <c>num-type _x where _x &gt; 1</c>, as an expression,
    /// evaluated when the lambda is made into <see cref="Harlowe.Runtime.LambdaValue.ParameterType"/>. Null
    /// when untyped. A value of another type is an error, as reference's <c>setArgument</c> in
    /// <c>ts/datatypes/lambda.ts</c> makes it.
    /// </summary>
    public IExpressionNode ParameterDatatype;

    /// <summary>Accumulator parameter for fold lambdas (<c>_running making _x via ...</c>). Null outside the fold shape.</summary>
    public string MakingName;

    /// <summary>True if the accumulator parameter was written as a temporary variable.</summary>
    public bool MakingIsTemporary;

    /// <summary>Unused, always null: a typed accumulator's type is <see cref="MakingDatatype"/>.</summary>
    public string MakingType;

    /// <summary>The type of a typed accumulator, the <c>num</c> of <c>_x making num-type _n via …</c>. Null when untyped.</summary>
    public IExpressionNode MakingDatatype;

    /// <summary>Predicate clause (<c>where ...</c>). Null when absent. A lambda can have both this and <see cref="ViaClause"/>, as in <c>_x where _x &gt; 1 via _x * 2</c>.</summary>
    public IExpressionNode WhereClause;

    /// <summary>Transform clause (<c>via ...</c>). Null when absent.</summary>
    public IExpressionNode ViaClause;

    /// <summary>The condition of a <c>when ...</c> lambda, which <c>(event:)</c> takes. Such a lambda has no variable and no other clause. Null in any other.</summary>
    public IExpressionNode WhenClause;

    /// <summary>
    /// True when the lambda starts with <c>each</c>: <c>each _x</c>, which is <c>_x where true</c>, or
    /// <c>each _x</c> with clauses after it, like <c>each _x where _x &gt; 1</c>. A macro that takes a
    /// <c>where</c> lambda takes one, as 3.3.9's type check counts <c>each</c> as <c>where</c>.
    /// </summary>
    public bool IsEach;

    /// <summary>
    /// The lambda as written, trimmed, which <c>(source:)</c> shows, as
    /// reference keeps <c>this.source = source.trim()</c>. Null when the parser
    /// had no passage text to slice it from.
    /// </summary>
    public string Source;

    public void Accept(IExpressionVisitor visitor) => visitor.Visit(this);
  }
}
