using System.Collections.Generic;

namespace Harlowe.Runtime.Rendering
{
  /// <summary>
  /// Finds what the page's <c>(scroll:)</c>s name, and where it lands in the
  /// entries the host gets. The flush tells it where each node it waits for
  /// begins and ends.
  /// </summary>
  internal sealed class ScrollFinder
  {
    private struct Step
    {
      public double Position;
      public RenderNode Target;

      // Null, without a target, for the page.
      public RenderStyleNode Box;
    }

    private readonly List<Step> _steps = new List<Step>();
    private readonly Dictionary<RenderNode, int> _begins = new Dictionary<RenderNode, int>();
    private readonly Dictionary<RenderNode, int> _ends = new Dictionary<RenderNode, int>();
    private readonly BufferedRenderOutput _output;

    public ScrollFinder(RenderRoot page, List<ScrollCall> calls, MacroContext context, BufferedRenderOutput output)
    {
      _output = output;
      var parents = new NodeParents(page);
      for (int i = 0; i < calls.Count; i++)
      {
        var inside = HookResolver.Matches(page, calls[i].In, context);
        if (calls[i].To == null) AddPlaces(inside, calls[i], parents);
        else AddTargets(inside, HookResolver.Matches(page, calls[i].To, context), calls[i], parents);
      }
    }

    /// <summary>A number scrolls the page, and a hook whose own element is a box. An enchantment's box is another element, which reference leaves alone.</summary>
    private void AddPlaces(List<HookMatch> inside, ScrollCall call, NodeParents parents)
    {
      for (int i = 0; i < inside.Count; i++)
      {
        var node = inside[i].Node;
        if (node is RenderRoot)
        {
          if (call.In.HasPage) _steps.Add(new Step { Position = call.Position });
        }
        else if (node != null && parents.TryGetParent(node, out var parent) && TargetWraps.IsOwnLayer(parent, node) && BoxOf((RenderStyleNode)parent) >= 0)
        {
          _steps.Add(new Step { Position = call.Position, Box = (RenderStyleNode)parent });
          WaitFor((RenderNode)parent);
        }
      }
    }

    /// <summary>The first target inside each of the hooks to scroll.</summary>
    private void AddTargets(List<HookMatch> inside, List<HookMatch> targets, ScrollCall call, NodeParents parents)
    {
      var firsts = new Dictionary<RenderNode, RenderNode>();
      for (int i = 0; i < inside.Count; i++)
        if (inside[i].Node != null) firsts[inside[i].Node] = null;
      for (int i = 0; i < targets.Count; i++)
      {
        var target = targets[i].First.Node;
        if (target == null) continue;
        RenderNode around;
        if (target is RenderRoot) around = call.In.HasPage && !call.To.HasPage ? target : null;
        else if (targets[i].Kind != HookMatchKind.Node && targets[i].First.Parent is RenderNode holder) around = holder;
        else around = parents.TryGetParent(target, out var parent) ? parent as RenderNode : null;
        for (; around != null; around = !(around is RenderRoot) && parents.TryGetParent(around, out var up) ? up as RenderNode : null)
          if (firsts.TryGetValue(around, out var first) && first == null) firsts[around] = target;
      }
      for (int i = 0; i < inside.Count; i++)
      {
        if (inside[i].Node == null || firsts[inside[i].Node] == null) continue;
        _steps.Add(new Step { Target = firsts[inside[i].Node] });
        WaitFor(firsts[inside[i].Node]);
        firsts[inside[i].Node] = null;
      }
    }

    private static int BoxOf(RenderStyleNode layer)
      => layer.Styles.FindLastIndex(style => style != null && (style.FloatBox != null || style.Box?.HeightLines != null));

    private void WaitFor(RenderNode node) => _begins[node] = -1;

    public void Enter(RenderNode node)
    {
      if (_begins.ContainsKey(node)) _begins[node] = _output.Entries.Count;
    }

    public void Leave(RenderNode node)
    {
      if (_begins.ContainsKey(node)) _ends[node] = _output.Entries.Count;
    }

    /// <summary>Notes what's in a link that's about to be written as one entry.</summary>
    public void InOneEntry(RenderLinkNode link)
    {
      var inside = new List<RenderNode>();
      RenderNodes.CollectWhere(link, _begins.ContainsKey, inside);
      for (int i = 0; i < inside.Count; i++)
      {
        _begins[inside[i]] = _output.Entries.Count;
        _ends[inside[i]] = _output.Entries.Count + 1;
      }
    }

    /// <summary>The requests, with each place in the flushed entries turned into one in what they were lowered to. Reference's hooks don't show when they're empty, so it can't scroll to one.</summary>
    public List<ScrollRequest> Requests(int[] lowered)
    {
      var requests = new List<ScrollRequest>();
      for (int i = 0; i < _steps.Count; i++)
      {
        var step = _steps[i];
        if (step.Target != null)
        {
          if (Shows(step.Target)) requests.Add(new ScrollRequest(lowered[_begins[step.Target]], 0, -1));
        }
        else if (step.Box == null) requests.Add(new ScrollRequest(-1, step.Position, -1));
        else if (_begins[step.Box] >= 0) requests.Add(new ScrollRequest(-1, step.Position, lowered[_begins[step.Box] + BoxOf(step.Box)]));
      }
      return requests;
    }

    private bool Shows(RenderNode node)
    {
      if (_begins[node] < 0 || !_ends.TryGetValue(node, out int end)) return false;
      for (int i = _begins[node]; i < end; i++)
      {
        var kind = _output.Entries[i].Kind;
        if (kind != BufferedRenderOutput.Kind.PushStyle && kind != BufferedRenderOutput.Kind.PopStyle
            && kind != BufferedRenderOutput.Kind.BeginInteractive && kind != BufferedRenderOutput.Kind.EndInteractive) return true;
      }
      return false;
    }
  }
}
