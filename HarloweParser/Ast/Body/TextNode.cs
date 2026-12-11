namespace Harlowe.Ast.Body
{
  /// <summary>
  /// A run of literal prose between markup, as written. The renderer decodes
  /// character references such as <c>&amp;amp;</c> in it as a browser does,
  /// except in a piece of only text, which Harlowe leaves alone.
  /// </summary>
  public class TextNode : IBodyNode
  {
    public string Content;

    /// <summary>Set on the text a <c>(verbatim:)</c> view shows, which renders as written, references included.</summary>
    internal bool Verbatim;

    public void Accept(IBodyVisitor visitor) => visitor.Visit(this);
  }
}
