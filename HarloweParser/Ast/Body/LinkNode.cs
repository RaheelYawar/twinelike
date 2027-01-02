namespace Harlowe.Ast.Body
{
  /// <summary>
  /// A passage-to-passage link written with double-bracket syntax:
  /// <c>[[Just target]]</c>, <c>[[display text-&gt;target]]</c>, or
  /// <c>[[target&lt;-display text]]</c>. When <see cref="Text"/> is omitted in
  /// source, the parser sets it equal to <see cref="Target"/>.
  /// </summary>
  public class LinkNode : IBodyNode
  {
    /// <summary>The label, as written. It's markup, which renders inside the link.</summary>
    public string Text;

    /// <summary>
    /// The passage to go to when clicked, as written. It's markup too, and the
    /// text it renders to is the passage's name, as in <c>[[Go-&gt;$next]]</c>.
    /// </summary>
    public string Target;

    /// <summary>
    /// 1-based line of the opening <c>[[</c> in the passage body, or <c>0</c>
    /// when unknown (a hand-built AST). Carried so a diagnostic can point the
    /// author at the link — see <see cref="HarloweStory.GetBrokenLinks"/>.
    /// </summary>
    public int Line;

    /// <summary>1-based column of the opening <c>[[</c>; <c>0</c> when unknown.</summary>
    public int Column;

    /// <summary>Whether <see cref="Target"/> is the passage's name itself rather than markup, as a <c>(link-storylet:)</c>'s is.</summary>
    internal bool TargetIsName;

    public void Accept(IBodyVisitor visitor) => visitor.Visit(this);
  }
}
