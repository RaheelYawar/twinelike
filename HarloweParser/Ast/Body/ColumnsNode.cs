using System.Collections.Generic;

namespace Harlowe.Ast.Body
{
  /// <summary>
  /// A row of columns: reference's <c>column</c> markup. Each starts with a line
  /// like <c>|==</c>, <c>=||=</c> or <c>==|</c>, and the row ends at
  /// <c>|==|</c>, a <see cref="SilentMarkupNode"/>, or the end of its hook.
  /// </summary>
  public class ColumnsNode : IBodyNode
  {
    /// <summary>The columns from left to right.</summary>
    public List<ColumnNode> Columns;

    public void Accept(IBodyVisitor visitor) => visitor.Visit(this);
  }

  /// <summary>One column of a <see cref="ColumnsNode"/>.</summary>
  public class ColumnNode
  {
    /// <summary>The line that starts the column, without the whitespace around it. Its <c>|</c>s give the width, as a share of the row's, and the <c>=</c>s on each side the margins.</summary>
    public string Arrow;

    /// <summary>The line as written. Null on a hand-built column.</summary>
    public string Marker;

    public List<IBodyNode> Children;
  }
}
