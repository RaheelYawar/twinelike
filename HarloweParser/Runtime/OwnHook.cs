using Harlowe.Ast.Body;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The element of a hook whose changer doesn't simply render its contents in
  /// it. In reference the hook is on the page before its changer runs, so it
  /// stands there with its name whatever the changer does: empty beside a
  /// revision or a <c>(click:)</c>, whose content goes elsewhere or comes
  /// later, holding the link of a <c>(link:)</c>, or every pass of a
  /// <c>(for:)</c>.
  /// </summary>
  internal sealed class OwnHook
  {
    private readonly string _name;
    private readonly HookAnchor _anchor;
    private readonly HiddenHookContent _original;
    private readonly HiddenHookContent _hidden;
    private RenderHookNode _node;
    private bool _opened;

    /// <summary>
    /// One to open where the changer is. <paramref name="original"/> is what a
    /// <c>(rerun:)</c> renders in it, and <paramref name="hidden"/>, what a
    /// <c>(show:)</c> does when it waits for a click.
    /// </summary>
    public OwnHook(string name, HookAnchor anchor, HiddenHookContent original, HiddenHookContent hidden)
    {
      _name = name;
      _anchor = anchor;
      _original = original;
      _hidden = hidden;
    }

    /// <summary>One that's already being written, as a <c>(live:)</c> hook is when its time comes.</summary>
    public OwnHook(RenderHookNode node)
    {
      _node = node;
    }

    /// <summary>For a link that a false condition leaves nothing to show, what a <c>(show:)</c> renders once the link has been used.</summary>
    public HiddenHookContent HiddenOnceUsed;

    /// <summary>True for a hook written hidden, whose link shows only once a click it's composed with is made.</summary>
    public bool HoldsLinkBack;

    public RenderHookNode Open(RenderTreeBuilder builder)
    {
      if (_node != null) return _node;
      builder.BeginHook(_name, _anchor, _hidden);
      _node = (RenderHookNode)builder.CurrentContainer;
      _node.Original = _original;
      _opened = true;
      return _node;
    }

    public void Close(RenderTreeBuilder builder)
    {
      if (!_opened) return;
      builder.EndHook();
      _opened = false;
    }

    /// <summary>Leaves it empty, for a changer that renders the contents somewhere else.</summary>
    public void Plant(RenderTreeBuilder builder)
    {
      if (builder == null) return;
      Open(builder);
      Close(builder);
    }
  }
}
