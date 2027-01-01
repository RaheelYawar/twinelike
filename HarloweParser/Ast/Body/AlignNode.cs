using System.Collections.Generic;

namespace Harlowe.Ast.Body
{
  /// <summary>
  /// What follows a line with only an arrow on it, such as <c>==&gt;</c>, up to
  /// the next arrow or the end of its hook: reference's <c>align</c> markup. The
  /// arrow back to the left, <c>&lt;==</c>, is a <see cref="SilentMarkupNode"/>.
  /// </summary>
  public class AlignNode : IBodyNode
  {
    /// <summary>The arrow, without the whitespace around it.</summary>
    public string Arrow;

    /// <summary>The arrow's line as written. Null on a hand-built node.</summary>
    public string Marker;

    public List<IBodyNode> Children;

    public void Accept(IBodyVisitor visitor) => visitor.Visit(this);
  }
}
