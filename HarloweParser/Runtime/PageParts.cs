using System.Collections.Generic;
using Harlowe.Ast.Body;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The passages that make one page: those tagged <c>startup</c> in the first
  /// turn, those tagged <c>header</c>, the passage itself, and those tagged
  /// <c>footer</c>.
  /// </summary>
  internal sealed class PageParts
  {
    internal struct Part
    {
      public List<IBodyNode> Nodes;
      public bool IsStartup;
      /// <summary>False for the passage itself.</summary>
      public bool IsIncluded;
    }

    private readonly List<Part> _parts = new List<Part>();

    /// <summary>True when the startup passages have run before, even if the passage hasn't.</summary>
    public bool StartupsReplay;

    /// <summary>Whether an unclosed <c>[=</c> or <c>{=</c> in one part takes in the parts after it (<see cref="HarloweProfile.UnclosedMarkupRunsOn"/>).</summary>
    public bool UnclosedMarkupRunsOn;

    /// <summary>What <see cref="MacroContext.IsReplay"/> was when the page began to render.</summary>
    public bool IsReplay;

    public int Count => _parts.Count;
    public Part this[int index] => _parts[index];

    /// <summary>True when there's anything but the passage itself.</summary>
    public bool HasIncluded => _parts.Exists(part => part.IsIncluded);

    /// <summary>Adds a passage, unless it's an included one with nothing in it.</summary>
    public void Add(PassageBody body, bool isIncluded, bool isStartup = false)
    {
      var nodes = body?.Children;
      if (nodes == null || isIncluded && nodes.Count == 0) return;
      _parts.Add(new Part { Nodes = nodes, IsIncluded = isIncluded, IsStartup = isStartup });
    }

    /// <summary>
    /// The nodes of the part at <paramref name="index"/>, with the rest of the
    /// page inside them if it leaves a marker or a heading open.
    /// 3.3.9 puts the next part last among this one's own nodes before it renders
    /// either, so it lands wherever a node at this part's end would: in the hook,
    /// or in the alignment, column or line around it. A heading that no line
    /// break ends holds the rest as well, in any version: Harlowe writes no end
    /// tag for it, and a browser won't end the passage's own element, or an
    /// alignment or column, while a heading is open in it.
    /// </summary>
    public List<IBodyNode> NodesOf(int index, out bool holdsRest)
    {
      var nodes = _parts[index].Nodes;
      holdsRest = index + 1 < _parts.Count && (UnclosedMarkupRunsOn && HasUnclosedMarker(nodes) || EndsInHeading(nodes));
      return holdsRest ? WithLast(nodes, new RestOfPageNode(this, index + 1)) : nodes;
    }

    /// <summary>True when one of the markers is at this level, rather than inside a hook or a span, which end before the passage does.</summary>
    private static bool HasUnclosedMarker(List<IBodyNode> nodes)
    {
      if (nodes == null) return false;
      for (int i = 0; i < nodes.Count; i++)
      {
        switch (nodes[i])
        {
          case CollapsedNode collapsed when collapsed.UnclosedMarker != null:
          case HookNode hook when hook.UnclosedMarker != null:
          case MacroNode macro when macro.AttachedHook?.UnclosedMarker != null:
          case ChangerChainNode chain when chain.AttachedHook?.UnclosedMarker != null:
          case HeadingNode heading when HasUnclosedMarker(heading.Children):
          case AlignNode align when HasUnclosedMarker(align.Children):
            return true;
          case ListNode list when list.Items != null:
            foreach (var item in list.Items)
              if (HasUnclosedMarker(item?.Children)) return true;
            break;
          case ColumnsNode row when row.Columns != null:
            foreach (var column in row.Columns)
              if (HasUnclosedMarker(column?.Children)) return true;
            break;
        }
      }
      return false;
    }

    /// <summary>True when the last line is a heading that no line break ends, alone or in an alignment or column. A list item's end tag closes its heading.</summary>
    private static bool EndsInHeading(List<IBodyNode> nodes)
    {
      switch (nodes == null || nodes.Count == 0 ? null : nodes[nodes.Count - 1])
      {
        case HeadingNode heading: return !heading.EndsLine;
        case AlignNode align: return EndsInHeading(align.Children);
        case ColumnsNode row when row.Columns != null && row.Columns.Count > 0: return EndsInHeading(row.Columns[row.Columns.Count - 1]?.Children);
        default: return false;
      }
    }

    /// <summary><paramref name="nodes"/>, with the heading they're in, at <paramref name="level"/>, ended by the first heading of their own, as a browser ends one heading where another starts.</summary>
    public static List<IBodyNode> EndingHeading(List<IBodyNode> nodes, int level)
    {
      int first = nodes.FindIndex(node => node is HeadingNode);
      if (first < 0) return nodes;
      var copy = new List<IBodyNode>(nodes);
      copy.Insert(first, new HeadingEndNode(level));
      return copy;
    }

    /// <summary>A copy of <paramref name="nodes"/> with one more, in whatever its last node leaves open. The nodes around it are copies too, because the passage's own are shown again elsewhere.</summary>
    private static List<IBodyNode> WithLast(List<IBodyNode> nodes, RestOfPageNode added)
    {
      var copy = nodes == null ? new List<IBodyNode>() : new List<IBodyNode>(nodes);
      int last = copy.Count - 1;
      switch (last < 0 ? null : copy[last])
      {
        case CollapsedNode collapsed when collapsed.UnclosedMarker != null:
          copy[last] = new CollapsedNode { UnclosedMarker = collapsed.UnclosedMarker, Children = WithLast(collapsed.Children, added) };
          break;
        case HookNode hook when hook.UnclosedMarker != null:
          copy[last] = WithLast(hook, added);
          break;
        case MacroNode macro when macro.AttachedHook?.UnclosedMarker != null:
          copy[last] = new MacroNode
          {
            Name = macro.Name, Arguments = macro.Arguments, HookGap = macro.HookGap, Line = macro.Line, Column = macro.Column,
            AttachedHook = WithLast(macro.AttachedHook, added),
          };
          break;
        case ChangerChainNode chain when chain.AttachedHook?.UnclosedMarker != null:
          copy[last] = new ChangerChainNode { Expression = chain.Expression, HookGap = chain.HookGap, AttachedHook = WithLast(chain.AttachedHook, added) };
          break;
        case HeadingNode heading when !heading.EndsLine:
          copy[last] = WithLastOnLine(heading, added);
          break;
        case ListNode list when list.Items != null && list.Items.Count > 0 && !list.Items[list.Items.Count - 1].EndsLine:
          var items = new List<ListItemNode>(list.Items);
          var item = items[items.Count - 1];
          var line = item.Children == null ? new List<IBodyNode>() : new List<IBodyNode>(item.Children);
          if (line.Count > 0 && line[line.Count - 1] is HeadingNode open) line[line.Count - 1] = WithLastOnLine(open, added);
          else line.Add(added);
          items[items.Count - 1] = new ListItemNode { Depth = item.Depth, Marker = item.Marker, Children = line };
          copy[last] = new ListNode { Ordered = list.Ordered, Items = items };
          break;
        case AlignNode align:
          copy[last] = new AlignNode { Arrow = align.Arrow, Marker = align.Marker, Children = WithLast(align.Children, added) };
          break;
        case ColumnsNode row when row.Columns != null && row.Columns.Count > 0:
          var columns = new List<ColumnNode>(row.Columns);
          var column = columns[columns.Count - 1];
          columns[columns.Count - 1] = new ColumnNode { Arrow = column.Arrow, Marker = column.Marker, Children = WithLast(column.Children, added) };
          copy[last] = new ColumnsNode { Columns = columns };
          break;
        default:
          copy.Add(added);
          break;
      }
      return copy;
    }

    private static HookNode WithLast(HookNode hook, RestOfPageNode added) => new HookNode
    {
      Name = hook.Name, Anchor = hook.Anchor, IsHidden = hook.IsHidden, UnclosedMarker = hook.UnclosedMarker, Children = WithLast(hook.Children, added),
    };

    /// <summary>In a heading every node is on its own, so an unclosed marker at its end is empty and the added node goes after it.</summary>
    private static HeadingNode WithLastOnLine(HeadingNode heading, RestOfPageNode added)
    {
      added.HeadingLevel = heading.Level;
      var children = heading.Children == null ? new List<IBodyNode>() : new List<IBodyNode>(heading.Children);
      children.Add(added);
      return new HeadingNode { Level = heading.Level, Marker = heading.Marker, Children = children };
    }
  }

  /// <summary>The parts of a page from one of them on, where an unclosed marker or heading in the part before holds them.</summary>
  internal sealed class RestOfPageNode : IBodyNode
  {
    public readonly PageParts Parts;
    public readonly int From;

    /// <summary>The level of the heading these are directly in, or 0.</summary>
    public int HeadingLevel;

    public RestOfPageNode(PageParts parts, int from)
    {
      Parts = parts;
      From = from;
    }

    public void Accept(IBodyVisitor visitor)
    {
      if (visitor is BodyRenderer renderer)
      {
        renderer.RenderRest(Parts, From, HeadingLevel);
        return;
      }
      for (int i = From; i < Parts.Count; i++)
        foreach (var node in Parts[i].Nodes) node.Accept(visitor);
    }
  }

  /// <summary>Ends the heading around it early: see <see cref="PageParts.EndingHeading"/>.</summary>
  internal sealed class HeadingEndNode : IBodyNode
  {
    private readonly int _level;

    public HeadingEndNode(int level) { _level = level; }

    public void Accept(IBodyVisitor visitor) => (visitor as BodyRenderer)?.EndHeading(_level);
  }
}
