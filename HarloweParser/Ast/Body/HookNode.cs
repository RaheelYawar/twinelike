using System.Collections.Generic;

namespace Harlowe.Ast.Body
{
  /// <summary>
  /// Where a hook's name is anchored relative to its bracket block.
  /// <see cref="None"/> means the hook is anonymous.
  /// </summary>
  public enum HookAnchor
  {
    /// <summary>Anonymous hook with no name attached.</summary>
    None,
    /// <summary>Name appears after the brackets: <c>[content]&lt;name|</c>.</summary>
    Left,
    /// <summary>Name appears before the brackets: <c>|name&gt;[content]</c>.</summary>
    Right
  }

  /// <summary>
  /// A hook — a bracketed region of passage content (<c>[ ... ]</c>) that can
  /// be addressed and operated on by macros. Hooks are Harlowe's unit of
  /// "addressable content"; a macro can render, suppress, repeat, replace,
  /// style, or otherwise transform a hook.
  ///
  /// <para>Hooks come in four shapes the parser must accept:</para>
  /// <list type="number">
  /// <item><c>(if: $x)[content]</c> — anonymous, attached to a macro via <see cref="MacroNode.AttachedHook"/>.</item>
  /// <item><c>|greeting&gt;[content]</c> — named with a right anchor.</item>
  /// <item><c>[content]&lt;greeting|</c> — named with a left anchor.</item>
  /// <item><c>[content]</c> — bare anonymous hook, targetable later by position or selector.</item>
  /// </list>
  ///
  /// Hooks can contain any body content, including more hooks and macros, so
  /// <see cref="Children"/> is a list of <see cref="IBodyNode"/>.
  /// </summary>
  public class HookNode : IBodyNode
  {
    /// <summary>The hook's name without the <c>|</c> delimiters; <c>null</c> for anonymous hooks.</summary>
    public string Name;

    /// <summary>Where the name is anchored relative to the brackets.</summary>
    public HookAnchor Anchor;

    /// <summary>The body nodes contained inside the brackets.</summary>
    public List<IBodyNode> Children;

    /// <summary>The opener as written when this is an unclosed hook (<c>[=</c>, <c>[==</c>, …), which runs to the end of its container and has no <c>]</c>. Null for an ordinary hook.</summary>
    public string UnclosedMarker;

    /// <summary>True for a hook named with a parenthesis, <c>|name)[…]</c> or <c>[…](name|</c>. It renders nothing until <c>(show:)</c> reveals it.</summary>
    public bool IsHidden;

    /// <summary>
    /// The text between the brackets, as written, which <c>(verbatim:)</c>
    /// shows. Null when the parser had no passage text, and for an unclosed
    /// <c>[=</c> hook; then <see cref="Twee.MarkupPrinter"/> prints the
    /// children instead.
    /// </summary>
    public string Source;

    /// <summary>
    /// For a hook the renderer made to show a <c>(verbatim:)</c> or <c>(collapse:)</c>
    /// view, the hook as written, which <c>(rerun:)</c> renders again. Null otherwise.
    /// </summary>
    internal HookNode ViewOf;

    /// <summary>With <see cref="ViewOf"/>: the view collapses, so a rerun while the passage renders does too.</summary>
    internal bool ViewCollapses;

    /// <summary>A view of the contents alone, for a changer that gives the hook's element itself (<see cref="Runtime.OwnHook"/>).</summary>
    internal bool IsContents;

    /// <summary>
    /// True for contents that run in the temp scope their renderer has open,
    /// rather than one of their own: a click's, a <c>(live:)</c> hook's or a loop
    /// pass's. So what <c>(link: "p")[(set: _x to 1)]</c> sets is there for the
    /// next click, as in 3.3.9.
    /// </summary>
    internal bool SharesScope;

    public void Accept(IBodyVisitor visitor) => visitor.Visit(this);
  }
}
