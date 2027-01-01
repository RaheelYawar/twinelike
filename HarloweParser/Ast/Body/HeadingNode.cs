using System.Collections.Generic;

namespace Harlowe.Ast.Body
{
  /// <summary>A heading, <c># Title</c>, which holds the rest of its line: reference's <c>heading</c> markup, an <c>&lt;h1&gt;</c> to <c>&lt;h6&gt;</c>.</summary>
  public class HeadingNode : IBodyNode
  {
    /// <summary>1 to 6, the number of <c>#</c>s.</summary>
    public int Level;

    /// <summary>The marker as written, with the whitespace around it. Null on a hand-built heading.</summary>
    public string Marker;

    public List<IBodyNode> Children;

    /// <summary>True when the line break that ends the heading belongs to it. It never renders.</summary>
    public bool EndsLine;

    public void Accept(IBodyVisitor visitor) => visitor.Visit(this);
  }
}
