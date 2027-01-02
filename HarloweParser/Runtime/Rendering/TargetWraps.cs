using System.Collections.Generic;

namespace Harlowe.Runtime.Rendering
{
  /// <summary>
  /// Where an enchantment, a <c>(change:)</c> or an interaction puts its wrap,
  /// nested as 3.3.9 nests them. Reference wraps the target's own element each
  /// time (<c>e.wrap</c> in <c>ts/internaltypes/enchantment.ts</c>), and
  /// <c>updateEnchantments()</c> in <c>ts/section.ts</c> unwraps and rewraps
  /// each persistent enchantment in turn, so after any render the wraps around
  /// one target read, outermost first: every <c>(change:)</c>, in the order
  /// they ran, then every <c>(enchant:)</c> and click or hover macro, in the
  /// order their macros ran, then the hook's own changer, which reference puts
  /// on the hook's element itself. Recorded on 3.3.9.
  ///
  /// <para>
  /// A hook or a link is wrapped node and all, so its contents stay its
  /// children. A link's own changer sits on reference's
  /// <c>&lt;tw-expression&gt;</c>, outside the <c>&lt;tw-link&gt;</c>, so a
  /// link's wraps go inside it, a <c>(link-undo:)</c>'s label's included. The
  /// page can't be wrapped from outside, so its wraps go around its children,
  /// inside the page-wide wraps already there.
  /// </para>
  /// </summary>
  internal static class TargetWraps
  {
    /// <summary>Taken off a <c>(change:)</c>'s order, so it sorts outside every persistent wrap.</summary>
    private const long ChangeOffset = 1L << 62;

    /// <summary>The order of a <c>(change:)</c> applied <paramref name="order"/>th: outside every enchantment and interaction, inside every earlier <c>(change:)</c>.</summary>
    internal static long ChangeOrder(long order) => order - ChangeOffset;

    /// <summary>
    /// Whether a changer that <c>(enchant:)</c>, <c>(change:)</c> or an
    /// interaction puts on <paramref name="target"/> sets a passage transition:
    /// true for a passage link, a <c>(link-undo:)</c>'s label, and anything in
    /// either's label. Reference starts from the data on the link's
    /// <c>&lt;tw-expression&gt;</c>, its own changer's, and adds that of each
    /// <c>&lt;tw-enchantment&gt;</c> inside, in document order (the
    /// <c>passage-link</c> click event in <c>ts/macrolib/links.ts</c>). It runs a
    /// <c>(link:)</c>'s or <c>(link-show:)</c>'s click before it reads any.
    /// </summary>
    internal static bool InPassageLink(NodeParents parents, RenderNode target)
    {
      for (var node = target; node != null && !(node is RenderRoot); node = parents.TryGetParent(node, out var parent) ? parent as RenderNode : null)
        if (node is RenderLinkNode || (node is RenderHookNode hook && hook.IsUndoLabel)) return true;
      return false;
    }

    /// <summary>
    /// Places the wrap whose outermost node is <paramref name="outer"/> and
    /// innermost <paramref name="inner"/> around <paramref name="target"/>, at
    /// <paramref name="order"/> among its other wraps, and stamps every node of
    /// the wrap with both. Returns false, placing nothing, when the target
    /// isn't under <paramref name="root"/>.
    /// </summary>
    internal static bool Place(RenderRoot root, NodeParents parents, RenderNode target,
                               RenderNode outer, IRenderContainer inner, long order)
    {
      Stamp(outer, inner, target, order);
      if (ReferenceEquals(target, root))
      {
        IRenderContainer level = OpenPageLevel(root, order);
        inner.Children.AddRange(level.Children);
        level.Children.Clear();
        level.Children.Add(outer);
        parents?.Forget();
        return true;
      }

      if (parents == null) parents = new NodeParents(root);
      RenderNode below = target;
      // A hook's own changer stays on the hook, inside everything else.
      if (parents.TryGetParent(target, out var owner) && IsOwnLayer(owner, target)) below = (RenderNode)owner;
      if (!parents.TryGetParent(below, out var parent)) return false;
      while (IsWrapOf(parent, target, out long parentOrder) && parentOrder > order
             && parent.Children.Count == 1 && parents.TryGetParent((RenderNode)parent, out var up))
      {
        below = (RenderNode)parent;
        parent = up;
      }

      int at = parents.IndexOf(below);
      if (at < 0) return false;
      parent.Children[at] = outer;
      inner.Children.Add(below);
      parents.Moved(outer, parent, at);
      parents.Moved(below, inner, 0);
      for (var node = outer; !ReferenceEquals(node, inner); node = ((IRenderContainer)node).Children[0])
        parents.Moved(((IRenderContainer)node).Children[0], (IRenderContainer)node, 0);
      return true;
    }

    /// <summary>
    /// True when <paramref name="node"/> holds the styles on the element of
    /// <paramref name="target"/>. A link's label is a hook here, but in
    /// reference it's a link, whose own changer is on what's around it, and
    /// matched text is only text in a hook.
    /// </summary>
    internal static bool IsOwnLayer(IRenderContainer node, RenderNode target)
      => node is RenderStyleNode layer && layer.Children.Count == 1
        && (layer.IsOnTarget || (layer.IsAttachedChanger && target is RenderHookNode hook && hook.LabelRegionId == null && !hook.IsMatch));

    /// <summary>
    /// Merges <paramref name="css"/> into the styles on the element of
    /// <paramref name="target"/>, a hook or a link, as a changer composed after
    /// the one it has. <paramref name="replaces"/> says its contents are
    /// replaced, and the transition they had goes with them;
    /// <paramref name="transition"/> is for the whole element, outside its
    /// styles. Any of these can be null. Does nothing when the target isn't on
    /// the page.
    /// </summary>
    internal static void StyleOwn(RenderRoot root, NodeParents parents, RenderNode target, StyleSpec css, StyleSpec transition, bool replaces)
    {
      if (!parents.TryGetParent(target, out var parent)) return;
      var own = IsOwnLayer(parent, target) ? (RenderStyleNode)parent : null;
      if (own == null)
      {
        if (css == null && transition == null) return;
        bool isLink = target is RenderLinkNode || (target is RenderHookNode hook && hook.LabelRegionId != null);
        own = new RenderStyleNode { IsOnTarget = true, IsAttachedChanger = !isLink };
        int at = parents.IndexOf(target);
        parent.Children[at] = own;
        own.Children.Add(target);
        parents.Moved(own, parent, at);
        parents.Moved(target, own, 0);
      }

      if (replaces) own.Styles.RemoveAll(style => style?.Transition != null);
      if (css != null)
      {
        int at = own.Styles.FindIndex(style => style != null && style.Transition == null);
        if (at < 0) own.Styles.Add(css.Clone());
        else own.Styles[at] = StyleMerge.OnElement(own.Styles[at], css);
      }
      if (transition == null) return;
      var outer = transition.Clone();
      if (root.TransitionIds != null) outer.TransitionId = root.TransitionIds.Next();
      own.Styles.Insert(0, outer);
    }

    /// <summary>Takes off the layer an <c>(animate:)</c> put around <paramref name="target"/> before this <paramref name="render"/>. On the page's letters and lines, which are found anew each time, it's the one around the same text.</summary>
    internal static void TakeOffAnimation(RenderRoot root, NodeParents parents, RenderNode target, long render)
    {
      // The page's wraps are inside it, each holding all the rest, and so are an earlier match's around a whole line.
      bool isMatch = EnchantmentPass.IsMatchedText(target);
      if (isMatch || ReferenceEquals(target, root))
      {
        for (var holder = (IRenderContainer)target; holder.Children.Count == 1 && IsWrapHere(holder.Children[0]); holder = (IRenderContainer)holder.Children[0])
          if (IsOldAnimation(holder.Children[0], render))
          {
            var held = ((RenderStyleNode)holder.Children[0]).Children;
            holder.Children.Clear();
            holder.Children.AddRange(held);
            held.Clear();
            parents.Forget();
            return;
          }
        if (!isMatch) return;
      }

      if (!parents.TryGetParent(target, out var parent)) return;
      if (IsOwnLayer(parent, target) && !parents.TryGetParent((RenderNode)parent, out parent)) return;
      while (IsWrapHere(parent))
      {
        var wrap = (RenderNode)parent;
        if (!parents.TryGetParent(wrap, out parent)) return;
        if (!IsOldAnimation(wrap, render) || ((RenderStyleNode)wrap).Children.Count != 1) continue;
        var style = (RenderStyleNode)wrap;
        int at = parents.IndexOf(wrap);
        var inside = style.Children[0];
        style.Children.Clear();
        parent.Children[at] = inside;
        parents.Moved(inside, parent, at);
        return;
      }

      bool IsWrapHere(object node) => IsWrapOf(node, target, out _)
        || isMatch && node is RenderStyleNode layer && layer.Children.Count == 1 && EnchantmentPass.IsMatchedText(layer.WrapTarget);
    }

    private static bool IsOldAnimation(RenderNode node, long render)
      => node is RenderStyleNode style && style.AnimatedIn != 0 && style.AnimatedIn != render;

    /// <summary>Takes <paramref name="label"/> off the page without its wraps, and returns it with the styles on its own element.</summary>
    internal static RenderNode TakeOut(NodeParents parents, RenderNode label)
    {
      if (!parents.TryGetParent(label, out var parent)) return label;
      RenderNode taken = IsOwnLayer(parent, label) ? (RenderNode)parent : label;
      if (parents.TryGetParent(taken, out var holder)) holder.Children.Remove(taken);
      return taken;
    }

    /// <summary>Takes off the styles <see cref="StyleOwn"/> put on a link's <paramref name="label"/>, which reference unwraps once it's no link.</summary>
    internal static void TakeOffOwn(NodeParents parents, RenderNode label)
    {
      if (!parents.TryGetParent(label, out var own) || !(own is RenderStyleNode layer) || !layer.IsOnTarget || layer.IsAttachedChanger) return;
      if (!parents.TryGetParent(layer, out var parent)) return;
      int at = parents.IndexOf(layer);
      layer.Children.Clear();
      parent.Children[at] = label;
      parents.Moved(label, parent, at);
    }

    /// <summary>
    /// Takes off what was around <paramref name="label"/>, a
    /// <c>(link-undo:)</c>'s, only because it was a link: every wrap of it, and
    /// the passage transition of the command's own changer. Reference renders
    /// the string that takes the link's place straight into the command's
    /// element, so only that changer's styles stay.
    /// </summary>
    internal static void TakeOffLink(NodeParents parents, RenderNode label)
    {
      RenderNode outer = label;
      IRenderContainer parent;
      while (parents.TryGetParent(outer, out parent) && (IsWrapOf(parent, label, out _) || (ReferenceEquals(outer, label) && IsOwnLayer(parent, label)))) outer = (RenderNode)parent;
      if (parent == null) return;
      if (!ReferenceEquals(outer, label))
      {
        int at = parents.IndexOf(outer);
        parent.Children[at] = label;
        parents.Moved(label, parent, at);
      }

      // A {…} span around the command, or a (collapse:) on it, puts whitespace
      // layers between its changer and its output.
      while (parent is RenderHookNode layer && layer.Whitespace != WhitespaceMode.Inherit && parents.TryGetParent(layer, out var up))
        parent = up;
      if (parent is RenderStyleNode own) own.Styles.RemoveAll(style => style != null && style.PassageLink);
    }

    /// <summary>
    /// The container a page-wide wrap of <paramref name="order"/> wraps the
    /// children of: the innermost of the page-wide wraps that go outside it.
    /// Content rendered after a page-wide <c>(change:)</c> first moves inside
    /// it, as reference's wrap around <c>&lt;tw-story&gt;</c> holds it too.
    /// </summary>
    private static IRenderContainer OpenPageLevel(RenderRoot root, long order)
    {
      GatherPage(root);
      IRenderContainer level = root;
      while (level.Children.Count == 1 && IsWrapOf(level.Children[0], root, out long childOrder) && childOrder < order)
        level = (IRenderContainer)level.Children[0];
      return level;
    }

    /// <summary>
    /// Moves what was rendered after a page-wide wrap inside it, down to the
    /// innermost one, so the page's wraps hold the whole page. The passes run
    /// it before they wrap anything, as does each page-wide wrap.
    /// </summary>
    internal static void GatherPage(RenderRoot root)
    {
      if (root == null) return;
      IRenderContainer level = root;
      while (level.Children.Count > 0 && IsWrapOf(level.Children[0], root, out _))
      {
        var wrap = (IRenderContainer)level.Children[0];
        if (level.Children.Count > 1)
        {
          for (int i = 1; i < level.Children.Count; i++) wrap.Children.Add(level.Children[i]);
          level.Children.RemoveRange(1, level.Children.Count - 1);
        }
        level = wrap;
      }
    }

    private static void Stamp(RenderNode outer, IRenderContainer inner, RenderNode target, long order)
    {
      for (var node = outer; node != null; node = ReferenceEquals(node, inner) ? null : ((IRenderContainer)node).Children[0])
      {
        if (node is RenderStyleNode style)
        {
          style.WrapTarget = target;
          style.WrapOrder = order;
        }
        else if (node is RenderInteractiveNode region)
        {
          region.WrapTarget = target;
          region.WrapOrder = order;
        }
      }
    }

    /// <summary>True when <paramref name="node"/> is a wrap of <paramref name="target"/>, giving its order.</summary>
    internal static bool IsWrapOf(object node, RenderNode target, out long order)
    {
      if (node is RenderStyleNode style && style.WrapTarget != null && ReferenceEquals(style.WrapTarget, target))
      {
        order = style.WrapOrder;
        return true;
      }
      if (node is RenderInteractiveNode region && region.WrapTarget != null && ReferenceEquals(region.WrapTarget, target))
      {
        order = region.WrapOrder;
        return true;
      }
      order = 0;
      return false;
    }
  }

  /// <summary>
  /// Where each node under a root sits, recorded in one walk and kept as wraps
  /// go in, so wrapping many targets doesn't search the page for each. A node
  /// moved or made since, as a string target's occurrence wraps are, is found
  /// by walking again.
  /// </summary>
  internal sealed class NodeParents
  {
    private readonly IRenderContainer _root;
    private Dictionary<RenderNode, KeyValuePair<IRenderContainer, int>> _positions;

    public NodeParents(IRenderContainer root)
    {
      _root = root;
    }

    public bool TryGetParent(RenderNode node, out IRenderContainer parent)
    {
      if (TryGetPosition(node, out parent, out _)) return true;
      Record();
      return TryGetPosition(node, out parent, out _);
    }

    /// <summary>Where <paramref name="node"/> sits in its parent, or -1 when it isn't under the root.</summary>
    public int IndexOf(RenderNode node)
    {
      if (TryGetPosition(node, out _, out int index)) return index;
      Record();
      return TryGetPosition(node, out _, out index) ? index : -1;
    }

    /// <summary>Notes that <paramref name="node"/> now sits at <paramref name="index"/> in <paramref name="parent"/>.</summary>
    public void Moved(RenderNode node, IRenderContainer parent, int index)
    {
      if (_positions != null) _positions[node] = new KeyValuePair<IRenderContainer, int>(parent, index);
    }

    /// <summary>Records what's in <paramref name="container"/> again, after a change that stayed inside it.</summary>
    public void RecordIn(IRenderContainer container)
    {
      if (_positions != null) Record(container);
    }

    /// <summary>Drops what was recorded, after a change this map wasn't told about.</summary>
    public void Forget() => _positions = null;

    private bool TryGetPosition(RenderNode node, out IRenderContainer parent, out int index)
    {
      if (_positions != null && _positions.TryGetValue(node, out var at)
          && at.Value < at.Key.Children.Count && ReferenceEquals(at.Key.Children[at.Value], node))
      {
        parent = at.Key;
        index = at.Value;
        return true;
      }
      parent = null;
      index = -1;
      return false;
    }

    private void Record()
    {
      _positions = new Dictionary<RenderNode, KeyValuePair<IRenderContainer, int>>();
      Record(_root);
    }

    private void Record(IRenderContainer container)
    {
      var children = container.Children;
      for (int i = 0; i < children.Count; i++)
      {
        _positions[children[i]] = new KeyValuePair<IRenderContainer, int>(container, i);
        if (children[i] is IRenderContainer c) Record(c);
      }
    }
  }
}
