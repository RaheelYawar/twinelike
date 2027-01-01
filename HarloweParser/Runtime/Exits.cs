using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The <c>exits</c> keyword: how many ways on the page has at this moment.
  /// Reference's <c>get exits()</c> in <c>ts/section.ts</c> counts the elements
  /// that are on the page when it's read, so it doesn't see a link written
  /// after it.
  /// </summary>
  internal static class Exits
  {
    /// <summary>
    /// The count, or an error where there's no page. Passage links that lead
    /// somewhere and <c>(link:)</c>-family links count once each, but not
    /// <c>(link-undo:)</c>, and a <c>(click:)</c>-family macro counts once for
    /// each place on the page it's armed on. A link that <c>(click: ?link)</c>
    /// wraps counts as the area only.
    /// </summary>
    public static HarloweValue Read(MacroContext context)
    {
      var root = context?.LiveRoot;
      if (root == null) return HarloweValue.OfError("'exits' is unavailable outside a story session");
      if (context.EvaluatingOnly != null) return HarloweValue.OfError($"'exit' and 'exits' can't be used in {context.EvaluatingOnly}.");

      int areas = 0;
      HashSet<RenderNode> wrapped = null;
      var links = new HashSet<string>();
      for (int i = 0; i < context.Interactions.Count; i++)
      {
        var interaction = context.Interactions[i];
        if (interaction.LabelTarget)
        {
          links.Add(interaction.RegionId);
          continue;
        }
        if (!context.TrySpendOnTargetWalk(root)) return HarloweValue.OfError(MacroContext.OverBudgetMessage);
        if (interaction.Target == null)
        {
          areas += TextOccurrenceFinder.Count(root, interaction.StringTarget);
          continue;
        }
        var targets = HookResolver.Matches(root, interaction.Target, context);
        for (int j = 0; j < targets.Count; j++)
        {
          var node = targets[j].Node;
          // Nothing arms an empty hook, other than the page itself.
          if (node != null && !ReferenceEquals(node, root) && !(node is IRenderContainer container && !RenderNodes.IsEmpty(container))) continue;
          areas++;
          if (node == null) continue;
          if (wrapped == null) wrapped = new HashSet<RenderNode>();
          wrapped.Add(node);
        }
      }

      var found = new List<RenderNode>();
      RenderNodes.CollectWhere(root, node => (node is RenderLinkNode
          || node is RenderHookNode hook && !hook.IsUndoLabel && hook.LabelRegionId != null && links.Contains(hook.LabelRegionId))
        && (wrapped == null || !wrapped.Contains(node)), found);
      return HarloweValue.OfNumber(areas + found.Count);
    }
  }
}
