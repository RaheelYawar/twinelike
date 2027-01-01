namespace Harlowe.Ast.Expression
{
  /// <summary>
  /// A hook name — <c>?name</c> — appearing as a value inside a macro
  /// argument (<c>(replace: ?cake)</c>, <c>(set: $x to ?cake)</c>). Distinct
  /// from a hook <em>declaration</em> (<c>|name&gt;[...]</c> /
  /// <c>[...]&lt;name|</c>), which is body markup: a <see cref="HookRefNode"/>
  /// is a query the runtime resolves against rendered content.
  /// Built-in names (<c>?page</c>, <c>?passage</c>, <c>?link</c>) are ordinary
  /// names here, and what narrows one, <c>?cake's 1st</c>, is an ordinary
  /// <c>'s</c> around it.
  /// </summary>
  public class HookRefNode : IExpressionNode
  {
    /// <summary>The hook name without the leading <c>?</c>.</summary>
    public string Name;

    public void Accept(IExpressionVisitor visitor) => visitor.Visit(this);
  }
}
