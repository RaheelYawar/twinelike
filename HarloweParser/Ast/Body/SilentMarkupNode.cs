namespace Harlowe.Ast.Body
{
  /// <summary>
  /// Markup that renders as nothing and only changes how the source around it
  /// reads: a line break escaped with a backslash, which joins the two lines, or
  /// the <c>&lt;==</c> or <c>|==|</c> that ends an alignment or a row of columns.
  /// Everything treats it as it does a comment.
  /// </summary>
  public class SilentMarkupNode : CommentNode
  {
  }
}
