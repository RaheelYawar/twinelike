using Harlowe.Ast.Expression;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Runtime wrapper around a parsed <see cref="LambdaNode"/>. Lambdas are
  /// opaque values until a consuming macro (<c>(find:)</c>, <c>(altered:)</c>,
  /// <c>(folded:)</c>, ...) invokes them; the wrapper exists so the tagged
  /// union has somewhere to point.
  ///
  /// <para>
  /// Lambdas in Harlowe see the caller's variable store at invocation time
  /// rather than closing over construction-time bindings, so no environment
  /// snapshot is needed here: just the AST, and the types of its typed
  /// variables, which 3.3.9 reads when it makes the lambda.
  /// <see cref="LambdaInvoker"/> handles parameter binding and clause
  /// evaluation.
  /// </para>
  /// </summary>
  public class LambdaValue
  {
    public LambdaNode Node;

    /// <summary>
    /// The type of a typed item variable, <c>num-type _x</c>, read once when
    /// the lambda was made, as 3.3.9 makes the variable's <c>TypedVar</c>
    /// then; null when the variable has no type, or the lambda was built from
    /// <see cref="Node"/> alone, which reads the type when the lambda runs.
    /// </summary>
    public HarloweValue ParameterType;

    /// <summary>The same for the <c>making</c> variable, <c>making num-type _n</c>.</summary>
    public HarloweValue MakingType;

    /// <summary>
    /// Identity, as reference's <c>is()</c> compares lambdas (<c>other === this</c>
    /// in <c>ts/datatypes/lambda.ts</c>). Each evaluation makes a new lambda, so
    /// one written once and evaluated twice, as in a loop, makes two that differ,
    /// as their types may.
    /// </summary>
    public override bool Equals(object obj) => ReferenceEquals(this, obj);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
  }
}
