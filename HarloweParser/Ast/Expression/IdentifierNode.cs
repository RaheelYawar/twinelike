namespace Harlowe.Ast.Expression
{
  /// <summary>
  /// A bare identifier inside an expression. Covers two related Harlowe
  /// concepts: <em>built-in identifiers</em> like <c>it</c>, <c>time</c>,
  /// <c>visit</c>, <c>passage</c>, and <em>data names</em> like the right-hand
  /// side of <c>$a's name</c> or the left-hand side of <c>name of $a</c>.
  ///
  /// <para>
  /// Distinct from <see cref="LiteralNode"/>: a literal carries a fixed value;
  /// an identifier is a <em>name</em> that the runtime resolves against either
  /// the built-in identifier set or the surrounding data structure. The
  /// distinction matters for the evaluator and for any static analysis.
  /// </para>
  /// </summary>
  public class IdentifierNode : IExpressionNode
  {
    /// <summary>The identifier text exactly as written, e.g. <c>"it"</c>, <c>"time"</c>, <c>"name"</c>.</summary>
    public string Name;

    /// <summary>
    /// True for the <c>it</c> the parser supplies when a comparison has nothing
    /// on its left, as in <c>(print: &lt; 4)</c> or the second half of
    /// <c>$a &gt; 3 and &lt; 10</c>. Reference's runner reads
    /// <c>section.Identifiers.it</c> for that missing side. The evaluator treats
    /// it as an ordinary <c>it</c>; only the markup printer reads the flag, so
    /// the passage reprints without an <c>it</c> the author never wrote.
    /// </summary>
    public bool Implicit;

    /// <summary>
    /// True when the identifier was written in brackets, as in <c>$a's (it)</c>.
    /// A bracketed identifier is a value to evaluate, as reference's grouping
    /// makes it, so as a property it names what it evaluates to: <c>$a's (it)</c>
    /// with <c>it</c> at 2 is <c>$a's 2nd</c>, and <c>$a's (last)</c> is an
    /// error, as a bare <c>last</c> is.
    /// </summary>
    public bool Grouped;

    public void Accept(IExpressionVisitor visitor) => visitor.Visit(this);
  }
}
