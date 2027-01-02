using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Rendering
{
  /// <summary>
  /// Finds what a <see cref="HookNameValue"/> selects in a render tree, the
  /// analogue of <c>hooks()</c> in reference's <c>ts/datatypes/hookset.ts</c>.
  /// A hook name is a query, so this runs afresh every time a macro uses one.
  ///
  /// <para>
  /// A name matches every <see cref="RenderHookNode"/> of that name, in page
  /// order. <c>?passage</c> and <c>?page</c> both match the root, and
  /// <c>?link</c> every link. Each <see cref="HookStep"/> then picks from the
  /// matches, or from what they hold.
  /// </para>
  ///
  /// <para>
  /// A character or a line has no node of its own, so a macro that's about to
  /// change one gets it wrapped in an anonymous hook, as reference wraps it in
  /// a <c>&lt;tw-pseudo-hook&gt;</c>.
  /// </para>
  /// </summary>
  public static class HookResolver
  {
    /// <summary>
    /// The nodes <paramref name="name"/> selects in <paramref name="tree"/>, in
    /// page order, with characters and lines wrapped. Never null, and empty
    /// when either argument is null. Without a story session, no link counts as
    /// visited.
    /// </summary>
    public static IReadOnlyList<RenderNode> Resolve(RenderNode tree, HookNameValue name)
      => Resolve(tree, name, null);

    internal static IReadOnlyList<RenderNode> Resolve(RenderNode tree, HookNameValue name, MacroContext ctx, Action<RenderHookNode> tagWrap = null)
      => tree == null || name == null ? new List<RenderNode>() : HookWraps.Make(new Query(new[] { tree }, ctx).Select(name), ctx, tagWrap);

    /// <summary>
    /// As <see cref="Resolve(RenderNode, HookNameValue)"/> over several trees,
    /// taken in order as one page, for the macros that hide and show. Single
    /// characters are left out, since 3.3.9 hides none.
    /// </summary>
    internal static IReadOnlyList<RenderNode> Resolve(List<RenderNode> trees, HookNameValue name, MacroContext ctx)
    {
      var matches = new Query(trees, ctx).Select(name);
      matches.RemoveAll(match => match.Kind == HookMatchKind.Character);
      return HookWraps.Make(matches, ctx);
    }

    /// <summary>
    /// As <see cref="Resolve(RenderNode, HookNameValue)"/>, while the passage
    /// renders and the macro is at <paramref name="position"/>: without the
    /// matches that come after it in page order, which is what follows its
    /// subtree, leaving its ancestors and its own content. This is reference's
    /// filter on a revision's targets, which runs after the steps have picked,
    /// so <c>?a's last</c> can pick a later hook and come to nothing. A position
    /// not in <paramref name="tree"/> filters nothing. A <c>{…}</c> span hasn't
    /// collapsed yet, so its line breaks still divide lines.
    /// </summary>
    internal static IReadOnlyList<RenderNode> ResolveBefore(RenderNode tree, HookNameValue name, RenderNode position, MacroContext ctx)
    {
      if (tree == null || name == null) return new List<RenderNode>();
      var query = new Query(new[] { tree }, ctx) { SpansHaveLines = true };
      var matches = query.Select(name);
      if (matches.Count > 0) query.KeepBefore(matches, position);
      return HookWraps.Make(matches, ctx);
    }

    /// <summary>
    /// As <see cref="Resolve(RenderNode, HookNameValue)"/>, for an
    /// <c>(enchant-in:)</c>: a match that holds some of <paramref name="hooks"/>
    /// gives way to those, and only one inside them stays, as in reference's
    /// <c>enchantScope()</c>. So <c>?page</c> is the hook itself. The places
    /// among all the matches go in <paramref name="matchOf"/>.
    /// </summary>
    internal static IReadOnlyList<RenderNode> ResolveInside(RenderRoot page, HookNameValue name, MacroContext ctx, Action<RenderHookNode> tagWrap, HooksAround hooks, out List<int> matchOf)
    {
      var matches = new Query(new RenderNode[] { page }, ctx).Select(name);
      var kept = new List<HookMatch>();
      matchOf = new List<int>();
      for (int i = 0; i < matches.Count; i++)
      {
        var within = hooks.In(matches[i]);
        if (within != null)
        {
          for (int h = 0; h < within.Count; h++)
          {
            kept.Add(HookMatch.Of(within[h]));
            matchOf.Add(i);
          }
        }
        else if (hooks.Hold(matches[i].First.Node, matches[i].First.Parent))
        {
          kept.Add(matches[i]);
          matchOf.Add(i);
        }
      }
      return HookWraps.Make(kept, ctx, tagWrap);
    }

    /// <summary>The matches, with nothing wrapped and so the page left as it is.</summary>
    internal static List<HookMatch> Matches(RenderNode tree, HookNameValue name, MacroContext ctx)
      => new Query(new[] { tree }, ctx).Select(name);

    /// <summary>Counts the characters and the links that come before what's inside each of <paramref name="hooks"/> on the page, the hook itself among them when it's a link.</summary>
    internal static void CountBefore(RenderNode page, HashSet<RenderNode> hooks, Dictionary<RenderNode, int> characters, Dictionary<RenderNode, int> links)
    {
      int seenCharacters = 0, seenLinks = 0;
      for (var walk = new PageWalk(HookPiece.Whole(null, page)); walk.Next(out var piece);)
      {
        if (IsLink(piece.Node)) seenLinks++;
        if (hooks.Contains(piece.Node))
        {
          characters[piece.Node] = seenCharacters;
          links[piece.Node] = seenLinks;
        }
        if (!(piece.Node is RenderTextNode text) || text.Content == null) continue;
        for (int i = 0; i < text.Content.Length; i++)
          if (!char.IsWhiteSpace(text.Content[i]) && !(char.IsLowSurrogate(text.Content[i]) && i > 0 && char.IsHighSurrogate(text.Content[i - 1]))) seenCharacters++;
      }
    }

    private static bool IsLink(RenderNode node)
      // Passage links and live (link:)-family labels: reference's ?Link
      // matches created <tw-link> elements too. A consumed single-use label
      // has its tag cleared by the dispatch, so it stops matching here. And its
      // .enchantment-link, what a (click:) is on, unless that's the page or is
      // a link already.
      => IsOwnLink(node) || node is RenderInteractiveNode area && area.WrapTarget != null && !IsOwnLink(area.WrapTarget)
         && !area.Region.IsLink && !area.Region.WholePage && area.Region.Kind == InteractionKind.Click;

    private static bool IsOwnLink(RenderNode node)
      => node is RenderLinkNode || node is RenderHookNode hook && hook.LabelRegionId != null;

    /// <summary>What <c>?link</c> styles or fills for <paramref name="node"/>: for a click area, the hook or text it's on.</summary>
    private static RenderNode Linked(RenderNode node) => node is RenderInteractiveNode area ? area.WrapTarget : node;

    /// <summary>One hook reference's search of the page as it is now.</summary>
    private sealed class Query
    {
      private readonly IReadOnlyList<RenderNode> _trees;
      private readonly MacroContext _ctx;
      private Dictionary<RenderNode, int> _order;
      private HashSet<string> _visited;

      public bool SpansHaveLines;

      public Query(IReadOnlyList<RenderNode> trees, MacroContext ctx)
      {
        _trees = trees;
        _ctx = ctx;
      }

      public List<HookMatch> Select(HookNameValue name)
      {
        // The caller paid for one search of the page.
        _ctx?.SpendOnMoreTargetWalks(name.Size - 1);
        return Matching(name);
      }

      private List<HookMatch> Matching(HookNameValue name)
      {
        List<HookMatch> matches;
        if (name.Sum != null)
        {
          matches = new List<HookMatch>();
          for (int i = 0; i < name.Sum.Count; i++) matches.AddRange(Matching(name.Sum[i]));
          SortUnique(matches);
        }
        else matches = Named(name.Name ?? string.Empty);

        if (name.Steps != null)
          for (int i = 0; i < name.Steps.Count && matches.Count > 0; i++) matches = Narrow(matches, name.Steps[i]);
        return matches;
      }

      private List<HookMatch> Named(string name)
      {
        var matches = new List<HookMatch>();
        // A cross-passage ?page scope is a later concern.
        bool root = MacroNames.SameName(name, "passage") || MacroNames.SameName(name, "page");
        bool link = MacroNames.SameName(name, "link");
        for (int i = 0; i < _trees.Count; i++)
        {
          if (root) { if (_trees[i] != null) matches.Add(HookMatch.Of(_trees[i])); }
          else if (link) Collect(_trees[i], IsLink, matches);
          else Collect(_trees[i], node => node is RenderHookNode hook && hook.Name != null && MacroNames.SameName(hook.Name, name), matches);
        }
        return matches;
      }

      /// <summary>Everything under <paramref name="node"/>, itself included, that <paramref name="wanted"/> holds for, in page order. It looks inside what it finds, so nested hooks of one name all match.</summary>
      private static void Collect(RenderNode node, Func<RenderNode, bool> wanted, List<HookMatch> into)
      {
        for (var walk = new PageWalk(HookPiece.Whole(null, node)); walk.Next(out var piece);)
          if (wanted(piece.Node)) into.Add(HookMatch.Of(Linked(piece.Node)));
      }

      private List<HookMatch> Narrow(List<HookMatch> matches, HookStep step)
      {
        switch (step.Kind)
        {
          case HookStepKind.Positions: return At(matches, step.Positions);
          case HookStepKind.Range: return Between(matches, step.Positions[0], step.Positions[1]);
          case HookStepKind.Chars: return Characters(matches);
          case HookStepKind.Lines:
            if (CanRepeat(matches)) Number();
            var lines = new LineFinder(_trees, SpansHaveLines, _order).Find(matches);
            if (CanRepeat(matches)) SortUnique(lines);
            return lines;
          case HookStepKind.Visited: return Links(matches, IsVisited);
          default: return Links(matches, IsLink);
        }
      }

      private static List<HookMatch> At(List<HookMatch> matches, IReadOnlyList<double> positions)
      {
        var picked = new SortedSet<int>();
        for (int i = 0; i < positions.Count; i++)
        {
          double at = positions[i] < 0 ? matches.Count + positions[i] + 1 : positions[i];
          if (at >= 1 && at <= matches.Count && at == Math.Floor(at)) picked.Add((int)at - 1);
        }
        var found = new List<HookMatch>(picked.Count);
        foreach (int index in picked) found.Add(matches[index]);
        return found;
      }

      private static List<HookMatch> Between(List<HookMatch> matches, double from, double to)
      {
        if (from < 0) from += matches.Count + 1;
        if (to < 0) to += matches.Count + 1;
        double first = Math.Max(1, Math.Min(from, to)), last = Math.Min(matches.Count, Math.Max(from, to));
        return first > last ? new List<HookMatch>() : matches.GetRange((int)first - 1, (int)last - (int)first + 1);
      }

      private List<HookMatch> Links(List<HookMatch> matches, Func<RenderNode, bool> wanted)
      {
        var links = new List<HookMatch>();
        for (int i = 0; i < matches.Count; i++)
        {
          if (matches[i].Kind == HookMatchKind.Node) Collect(matches[i].Node, wanted, links);
          else if (matches[i].Kind == HookMatchKind.Line)
            for (int p = 0; p < matches[i].Pieces.Count; p++)
              if (matches[i].Pieces[p].IsWhole) Collect(matches[i].Pieces[p].Node, wanted, links);
        }
        if (CanRepeat(matches)) SortUnique(links);
        return links;
      }

      /// <summary>Whether one thing can be in <paramref name="matches"/> twice, as when one holds another. A line can hold a hook and what's in it.</summary>
      private static bool CanRepeat(List<HookMatch> matches)
        => matches.Count > 1 || matches.Count == 1 && matches[0].Kind == HookMatchKind.Line;

      private bool IsVisited(RenderNode node)
      {
        if (!(node is RenderLinkNode link)) return false;
        if (_visited == null)
        {
          _visited = new HashSet<string>();
          var history = _ctx?.EvaluationContext?.History?.AsArray;
          for (int i = 0; history != null && i < history.Count; i++) _visited.Add(history[i].AsString);
        }
        return link.Target != null && _visited.Contains(link.Target);
      }

      private List<HookMatch> Characters(List<HookMatch> matches)
      {
        var characters = new List<HookMatch>();
        for (int i = 0; i < matches.Count; i++)
        {
          if (matches[i].Kind == HookMatchKind.Character) characters.Add(matches[i]);
          else if (matches[i].Kind == HookMatchKind.Line)
            for (int p = 0; p < matches[i].Pieces.Count; p++) AddCharacters(matches[i].Pieces[p], characters);
          else if (matches[i].Node is IRenderContainer) AddCharacters(HookPiece.Whole(null, matches[i].Node), characters);
        }
        if (CanRepeat(matches)) SortUnique(characters);
        return characters;
      }

      private static void AddCharacters(HookPiece from, List<HookMatch> into)
      {
        for (var walk = new PageWalk(from); walk.Next(out var piece);)
        {
          if (!(piece.Node is RenderTextNode node)) continue;
          string text = node.Content ?? string.Empty;
          int end = piece.IsWhole ? text.Length : piece.Start + piece.Length;
          for (int at = piece.Start; at < end;)
          {
            int length = char.IsHighSurrogate(text[at]) && at + 1 < end && char.IsLowSurrogate(text[at + 1]) ? 2 : 1;
            if (!char.IsWhiteSpace(text[at]))
              into.Add(HookMatch.Of(new HookPiece(piece.Parent, node, at, length)));
            at += length;
          }
        }
      }

      /// <summary>Takes out the matches that come after <paramref name="position"/> and what it holds.</summary>
      public void KeepBefore(List<HookMatch> matches, RenderNode position)
      {
        Number();
        if (position == null || !_order.TryGetValue(position, out int end)) return;
        for (var walk = new PageWalk(HookPiece.Whole(null, position)); walk.Next(out _);) end++;
        matches.RemoveAll(match => _order[match.First.Node] >= end);
      }

      /// <summary>Puts <paramref name="matches"/> in page order, each once. A line comes before what's in it.</summary>
      private void SortUnique(List<HookMatch> matches)
      {
        if (matches.Count < 2) return;
        Number();
        matches.Sort(Compare);
        int kept = 1;
        for (int i = 1; i < matches.Count; i++)
          if (Compare(matches[i], matches[kept - 1]) != 0) matches[kept++] = matches[i];
        matches.RemoveRange(kept, matches.Count - kept);
      }

      private int Compare(HookMatch a, HookMatch b)
      {
        int order = Compare(a.First, b.First);
        if (order == 0) order = a.Kind.CompareTo(b.Kind);
        if (order != 0 || a.Kind != HookMatchKind.Line) return order;
        // Lines can start together and go on through different hooks.
        for (int i = 0; i < a.Pieces.Count && i < b.Pieces.Count; i++)
        {
          order = Compare(a.Pieces[i], b.Pieces[i]);
          if (order == 0) order = a.Pieces[i].Length.CompareTo(b.Pieces[i].Length);
          if (order != 0) return order;
        }
        return a.Pieces.Count.CompareTo(b.Pieces.Count);
      }

      private int Compare(HookPiece a, HookPiece b)
      {
        int order = _order[a.Node].CompareTo(_order[b.Node]);
        return order != 0 ? order : a.Start.CompareTo(b.Start);
      }

      private void Number()
      {
        if (_order != null) return;
        _order = new Dictionary<RenderNode, int>();
        for (int i = 0; i < _trees.Count; i++)
          for (var walk = new PageWalk(HookPiece.Whole(null, _trees[i])); walk.Next(out var piece);) _order[piece.Node] = _order.Count;
      }
    }

    /// <summary>
    /// Goes through a node and all it holds in page order. It keeps its own
    /// stack, because a story can nest the page deep and then search it from
    /// the bottom of as many renders.
    /// </summary>
    private sealed class PageWalk
    {
      private readonly Stack<HookPiece> _next = new Stack<HookPiece>();

      public PageWalk(HookPiece from)
      {
        if (from.Node != null) _next.Push(from);
      }

      public bool Next(out HookPiece piece)
      {
        piece = default;
        if (_next.Count == 0) return false;
        piece = _next.Pop();
        if (piece.Node is IRenderContainer container)
          for (int i = container.Children.Count - 1; i >= 0; i--) _next.Push(HookPiece.Whole(container, container.Children[i]));
        return true;
      }
    }

    /// <summary>
    /// Divides the matches' contents into lines, as the <c>lines</c> part of
    /// reference's <c>reducer</c> does. Everything between two line breaks is a
    /// line, across all the matches, so two hooks with no break in them share
    /// one. What holds a break can't go in a line whole: its own contents are
    /// divided, and it ends the line before it and starts a new one after it.
    /// Like <see cref="PageWalk"/>, it keeps its own stack.
    /// </summary>
    private sealed class LineFinder
    {
      private readonly bool _spansHaveLines;
      /// <summary>The containers with a line break in them.</summary>
      private readonly HashSet<object> _broken = new HashSet<object>();
      /// <summary>The containers in a <c>{…}</c> span, where a written line break is a space.</summary>
      private readonly HashSet<object> _collapsed = new HashSet<object>();
      private readonly Dictionary<RenderNode, int> _order;
      private readonly List<HookMatch> _lines = new List<HookMatch>();
      private List<HookPiece> _line = new List<HookPiece>();

      /// <summary><paramref name="order"/> numbers the page's nodes, and can be null for one hook.</summary>
      public LineFinder(IReadOnlyList<RenderNode> trees, bool spansHaveLines, Dictionary<RenderNode, int> order)
      {
        _spansHaveLines = spansHaveLines;
        _order = order;
        for (int i = 0; i < trees.Count; i++)
          if (trees[i] is IRenderContainer tree) NoteBreaks(tree);
      }

      public List<HookMatch> Find(List<HookMatch> matches)
      {
        for (int i = 0; i < matches.Count; i++)
        {
          if (matches[i].Kind == HookMatchKind.Line) Divide(new Division(matches[i].Pieces));
          else if (matches[i].Node is IRenderContainer container) Divide(new Division(ContentsOf(container)) { Page = container as RenderRoot });
        }
        EndLine();
        return _lines;
      }

      /// <summary>
      /// Puts a piece on the line. One from before the line's start, as from a
      /// hook inside the last one, starts another: the line goes where its
      /// first piece is, so it can't hold something around that.
      /// </summary>
      private void Add(HookPiece piece)
      {
        if (_order != null && _line.Count > 0 && _order[piece.Node] < _order[_line[0].Node]) EndLine();
        _line.Add(piece);
      }

      private void EndLine()
      {
        if (_line.Count == 0) return;
        _lines.Add(HookMatch.Of(_line));
        _line = new List<HookPiece>();
      }

      private static List<HookPiece> ContentsOf(IRenderContainer container)
      {
        var pieces = new List<HookPiece>(container.Children.Count);
        for (int i = 0; i < container.Children.Count; i++) pieces.Add(HookPiece.Whole(container, container.Children[i]));
        return pieces;
      }

      private void NoteBreaks(IRenderContainer tree)
      {
        var parents = new Dictionary<object, IRenderContainer>();
        var next = new Stack<IRenderContainer>();
        next.Push(tree);
        while (next.Count > 0)
        {
          var container = next.Pop();
          parents.TryGetValue(container, out var parent);
          bool collapsed = parent != null && _collapsed.Contains(parent);
          if (!_spansHaveLines && container is RenderHookNode hook && hook.Whitespace != WhitespaceMode.Inherit)
            collapsed = hook.Whitespace == WhitespaceMode.Collapse;
          if (collapsed) _collapsed.Add(container);
          bool found = false;
          for (int i = 0; i < container.Children.Count; i++)
          {
            if (container.Children[i] is IRenderContainer inner)
            {
              parents[inner] = container;
              next.Push(inner);
            }
            else found |= IsBreak(container.Children[i], collapsed);
          }
          if (!found) continue;
          var holder = container;
          while (holder != null && _broken.Add(holder)) parents.TryGetValue(holder, out holder);
        }
      }

      private static bool IsBreak(RenderNode node, bool collapsed)
        => node is RenderTextNode text ? !collapsed && (text.Content ?? string.Empty).IndexOf('\n') >= 0
          : node is RenderHtmlNode html && HtmlPieces.IsLineBreakTag(html.RawHtml);

      private bool HoldsBreak(HookPiece piece)
      {
        if (piece.Node is IRenderContainer) return _broken.Contains(piece.Node);
        bool collapsed = _collapsed.Contains(piece.Parent);
        if (piece.IsWhole) return IsBreak(piece.Node, collapsed);
        return !collapsed && ((RenderTextNode)piece.Node).Content.IndexOf('\n', piece.Start, piece.Length) >= 0;
      }

      /// <summary>Some of the page being divided, and how far that has come.</summary>
      private sealed class Division
      {
        public readonly List<HookPiece> Pieces;
        public HashSet<int> Tags;
        public int Next;

        /// <summary>The page, when these are directly in it.</summary>
        public RenderRoot Page;

        /// <summary>Whether what follows starts a new line.</summary>
        public bool EndsLine;

        public Division(List<HookPiece> pieces)
        {
          Pieces = pieces;
        }
      }

      private void Divide(Division all)
      {
        all.Tags = BrokenTags(all.Pieces);
        var open = new Stack<Division>();
        open.Push(all);
        while (open.Count > 0)
        {
          var at = open.Peek();
          if (at.Next == at.Pieces.Count)
          {
            open.Pop();
            if (at.EndsLine) EndLine();
            continue;
          }
          int i = at.Next++;
          var piece = at.Pieces[i];
          var node = piece.Node;
          if (at.Tags != null && at.Tags.Contains(i) || node is RenderHtmlNode html && HtmlPieces.IsLineBreakTag(html.RawHtml))
          {
            EndLine();
            continue;
          }
          // In reference the page's own wraps are outside the passage, and a layer has no element.
          bool pageWrap = at.Page != null && TargetWraps.IsWrapOf(node, at.Page, out _);
          bool noElement = pageWrap || node is RenderHookNode hook && hook.IsLayer;
          if (node is IRenderContainer container && (noElement || _broken.Contains(node)))
          {
            if (!noElement) EndLine();
            var contents = ContentsOf(container);
            open.Push(new Division(contents) { Tags = BrokenTags(contents), Page = pageWrap ? at.Page : null, EndsLine = !noElement });
            continue;
          }
          if (!(node is RenderTextNode text)) Add(piece);
          // Collapsing can leave a text node empty.
          else if (_collapsed.Contains(piece.Parent)) { if (!string.IsNullOrEmpty(text.Content)) Add(piece); }
          else AddText(piece, text.Content ?? string.Empty);
        }
      }

      private void AddText(HookPiece piece, string text)
      {
        int end = piece.IsWhole ? text.Length : piece.Start + piece.Length;
        int start = piece.Start;
        while (true)
        {
          int newline = start < end ? text.IndexOf('\n', start, end - start) : -1;
          int stop = newline < 0 ? end : newline;
          if (stop > start)
            Add(start == 0 && stop == text.Length ? HookPiece.Whole(piece.Parent, piece.Node) : new HookPiece(piece.Parent, piece.Node, start, stop - start));
          if (newline < 0) return;
          EndLine();
          start = newline + 1;
        }
      }

      /// <summary>
      /// An HTML element is its tags' siblings here, so this finds the tags of
      /// every element with a break in it: each ends a line, as such an
      /// element does in reference. Null when there are none.
      /// </summary>
      private HashSet<int> BrokenTags(List<HookPiece> pieces)
      {
        HashSet<int> tags = null;
        List<int> open = null;
        // How many of the open elements a break has been seen in: always the outermost ones.
        int broken = 0;
        for (int i = 0; i < pieces.Count; i++)
        {
          if (!(pieces[i].Node is RenderHtmlNode html) || HtmlPieces.IsLineBreakTag(html.RawHtml))
          {
            if (open == null || broken == open.Count) continue;
            if (!HoldsBreak(pieces[i])) continue;
            if (tags == null) tags = new HashSet<int>();
            for (; broken < open.Count; broken++) tags.Add(open[broken]);
            continue;
          }
          string name = HtmlPieces.OpenedBy(html.RawHtml, out bool closes);
          if (name == null) continue;
          if (!closes)
          {
            if (open == null) open = new List<int>();
            open.Add(i);
            continue;
          }
          for (int o = (open?.Count ?? 0) - 1; o >= 0; o--)
          {
            if (HtmlPieces.OpenedBy(((RenderHtmlNode)pieces[open[o]].Node).RawHtml, out _) != name) continue;
            if (o < broken)
            {
              tags.Add(i);
              broken = o;
            }
            open.RemoveRange(o, open.Count - o);
            break;
          }
        }
        return tags;
      }
    }
  }

  /// <summary>The hooks an <c>(enchant-in:)</c> or its kin works in, and what on the page is around them, as it stands before anything is wrapped.</summary>
  internal sealed class HooksAround
  {
    private readonly NodeParents _parents;
    private readonly HashSet<object> _hooks = new HashSet<object>();
    private readonly Dictionary<object, List<RenderNode>> _in = new Dictionary<object, List<RenderNode>>();
    private readonly Dictionary<object, bool> _held = new Dictionary<object, bool>();

    public HooksAround(IReadOnlyList<RenderNode> hooks, NodeParents parents)
    {
      _parents = parents;
      for (int i = 0; i < hooks.Count; i++)
      {
        _hooks.Add(hooks[i]);
        for (var node = hooks[i]; node != null && !(node is RenderRoot) && _parents.TryGetParent(node, out var parent); node = parent as RenderNode)
        {
          if (!_in.TryGetValue(parent, out var within)) _in[parent] = within = new List<RenderNode>();
          within.Add(hooks[i]);
        }
      }
    }

    /// <summary>Whether <paramref name="node"/> is inside one of the hooks, and isn't just one itself. <paramref name="parent"/> is what it's in, if known.</summary>
    public bool Hold(RenderNode node, IRenderContainer parent)
    {
      if (parent == null && !_parents.TryGetParent(node, out parent)) return false;
      var seen = new List<object>();
      bool held = false;
      for (object at = parent; at != null; at = !(at is RenderRoot) && _parents.TryGetParent((RenderNode)at, out var up) ? up : null)
      {
        if (_held.TryGetValue(at, out held)) break;
        seen.Add(at);
        held = _hooks.Contains(at);
        if (held) break;
      }
      for (int i = 0; i < seen.Count; i++) _held[seen[i]] = held;
      return held;
    }

    /// <summary>The hooks inside a match, or null for none.</summary>
    public List<RenderNode> In(HookMatch match)
    {
      List<RenderNode> within;
      if (match.Kind == HookMatchKind.Node) return _in.TryGetValue(match.Node, out within) ? within : null;
      if (match.Kind == HookMatchKind.Character) return null;
      List<RenderNode> found = null;
      for (int i = 0; i < match.Pieces.Count; i++)
      {
        var node = match.Pieces[i].Node;
        if (!_hooks.Contains(node) && !_in.ContainsKey(node)) continue;
        if (found == null) found = new List<RenderNode>();
        if (_hooks.Contains(node)) found.Add(node);
        if (_in.TryGetValue(node, out within)) found.AddRange(within);
      }
      return found;
    }
  }

  /// <summary>What a hook reference matched. The order here is how matches starting at one place sort.</summary>
  internal enum HookMatchKind { Line, Node, Character }

  /// <summary>One match of a hook reference: a node, or a line or a character, which have none until they're wrapped.</summary>
  internal struct HookMatch
  {
    public HookMatchKind Kind;

    /// <summary>What the match is, or what it starts with.</summary>
    public HookPiece First;

    /// <summary>All of a line.</summary>
    public List<HookPiece> Pieces;

    public RenderNode Node => Kind == HookMatchKind.Node ? First.Node : null;

    public static HookMatch Of(RenderNode node) => new HookMatch { Kind = HookMatchKind.Node, First = HookPiece.Whole(null, node) };
    public static HookMatch Of(HookPiece character) => new HookMatch { Kind = HookMatchKind.Character, First = character };
    public static HookMatch Of(List<HookPiece> line) => new HookMatch { Kind = HookMatchKind.Line, First = line[0], Pieces = line };
  }

  /// <summary>A node in its parent, or part of a text node's text.</summary>
  internal struct HookPiece
  {
    public readonly IRenderContainer Parent;
    public readonly RenderNode Node;
    public readonly int Start;

    /// <summary>How much of the text, or -1 for the whole node.</summary>
    public readonly int Length;

    public HookPiece(IRenderContainer parent, RenderNode node, int start, int length)
    {
      Parent = parent;
      Node = node;
      Start = start;
      Length = length;
    }

    public bool IsWhole => Length < 0;

    public static HookPiece Whole(IRenderContainer parent, RenderNode node) => new HookPiece(parent, node, 0, -1);
  }

  /// <summary>Puts an anonymous hook around each line and character a hook reference matched, and takes them off.</summary>
  internal static class HookWraps
  {
    /// <summary>
    /// Takes off the wraps among <paramref name="targets"/> once a macro has
    /// used them, text matches' included, as reference does straight away. Left
    /// on, each run of a macro that repeats would nest the text one deeper.
    /// </summary>
    public static void TakeOff(RenderRoot root, IEnumerable<object> targets)
      => TakeOff(new List<RenderNode> { root }, targets);

    /// <summary>As <see cref="TakeOff(RenderRoot, IEnumerable{object})"/>, from several trees.</summary>
    public static void TakeOff(List<RenderNode> trees, IEnumerable<object> targets)
    {
      HashSet<RenderNode> wraps = null;
      foreach (var target in targets)
      {
        if (!(target is RenderHookNode hook) || !hook.IsMatch) continue;
        if (wraps == null) wraps = new HashSet<RenderNode>();
        wraps.Add(hook);
      }
      for (int i = 0; wraps != null && i < trees.Count; i++) RenderNodes.UnwrapWhere(trees[i] as IRenderContainer, wraps.Contains);
    }

    /// <summary>
    /// The nodes for <paramref name="matches"/>, in the same order. Each new
    /// wrap goes to <paramref name="tagWrap"/>, so that the pass it's for can
    /// take it off again. What's in a line moves to where the line starts, as
    /// reference's <c>wrapAll</c> moves it, so a line across two hooks ends up
    /// in the first, and a line through part of an earlier one ends up in that.
    /// Each touched parent is rebuilt once, which keeps a page of characters
    /// linear.
    /// </summary>
    public static List<RenderNode> Make(List<HookMatch> matches, MacroContext ctx, Action<RenderHookNode> tagWrap = null)
    {
      var nodes = new List<RenderNode>(matches.Count);
      bool any = false;
      for (int i = 0; i < matches.Count && !any; i++) any = matches[i].Kind != HookMatchKind.Node;
      if (!any)
      {
        for (int i = 0; i < matches.Count; i++) nodes.Add(matches[i].Node);
        return nodes;
      }

      var texts = new Dictionary<RenderNode, SplitText>();
      var parents = new HashSet<IRenderContainer>();
      for (int i = 0; i < matches.Count; i++)
      {
        if (matches[i].Kind == HookMatchKind.Character) Note(matches[i].First, texts, parents);
        else if (matches[i].Kind == HookMatchKind.Line)
          for (int p = 0; p < matches[i].Pieces.Count; p++) Note(matches[i].Pieces[p], texts, parents);
      }
      foreach (var text in texts) text.Value.Split();

      // Lines come before the characters in them, so characters are wrapped first.
      var wraps = new RenderHookNode[matches.Count];
      for (int i = 0; i < matches.Count; i++)
      {
        if (matches[i].Kind == HookMatchKind.Node) continue;
        wraps[i] = new RenderHookNode { IsMatch = true };
        tagWrap?.Invoke(wraps[i]);
        if (matches[i].Kind == HookMatchKind.Character) texts[matches[i].First.Node].Wrap(matches[i].First.Start, wraps[i]);
      }

      // What the lines took out of its parent, and the line that stands there instead, if any.
      var moved = new Dictionary<RenderNode, RenderNode>();
      var holders = new Dictionary<RenderNode, RenderHookNode>();
      for (int i = 0; i < matches.Count; i++)
      {
        if (matches[i].Kind != HookMatchKind.Line) continue;
        var pieces = matches[i].Pieces;
        if (ctx != null && pieces.Count > 1) ctx.LinesMoved++;
        for (int p = 0; p < pieces.Count; p++)
        {
          if (!texts.TryGetValue(pieces[p].Node, out var text)) Move(pieces[p].Node, wraps[i], moved, holders);
          else
          {
            int end = pieces[p].IsWhole ? text.Length : pieces[p].Start + pieces[p].Length;
            for (int part = text.IndexAt(pieces[p].Start); part < text.Parts.Count && text.Starts[part] < end; part++)
              Move(text.Parts[part], wraps[i], moved, holders);
          }
        }
      }

      foreach (var parent in parents)
      {
        var children = parent.Children;
        var rebuilt = new List<RenderNode>(children.Count);
        for (int i = 0; i < children.Count; i++)
        {
          if (!texts.TryGetValue(children[i], out var text)) Keep(children[i], rebuilt, moved);
          else
            for (int part = 0; part < text.Parts.Count; part++) Keep(text.Parts[part], rebuilt, moved);
        }
        children.Clear();
        children.AddRange(rebuilt);
      }

      for (int i = 0; i < matches.Count; i++) nodes.Add(wraps[i] ?? matches[i].Node);
      return nodes;
    }

    private static void Note(HookPiece piece, Dictionary<RenderNode, SplitText> texts, HashSet<IRenderContainer> parents)
    {
      parents.Add(piece.Parent);
      if (!(piece.Node is RenderTextNode node)) return;
      if (!texts.TryGetValue(node, out var text)) texts[node] = text = new SplitText(node);
      if (!piece.IsWhole) text.CutAround(piece.Start, piece.Length);
    }

    private static void Move(RenderNode node, RenderHookNode line, Dictionary<RenderNode, RenderNode> moved, Dictionary<RenderNode, RenderHookNode> holders)
    {
      bool starts = line.Children.Count == 0;
      if (!holders.TryGetValue(node, out var earlier)) moved[node] = starts ? line : null;
      else
      {
        if (ReferenceEquals(earlier, line)) return;
        int at = earlier.Children.IndexOf(node);
        earlier.Children.RemoveAt(at);
        if (starts) earlier.Children.Insert(at, line);
      }
      holders[node] = line;
      line.Children.Add(node);
    }

    private static void Keep(RenderNode node, List<RenderNode> into, Dictionary<RenderNode, RenderNode> moved)
    {
      if (!moved.TryGetValue(node, out var line)) into.Add(node);
      else if (line != null) into.Add(line);
    }

    /// <summary>A text node being divided where matches start and end.</summary>
    private sealed class SplitText
    {
      private readonly RenderTextNode _node;
      private readonly string _text;
      private readonly HashSet<int> _cuts = new HashSet<int>();

      /// <summary>Where each of <see cref="Parts"/> starts in the text.</summary>
      public List<int> Starts;
      public List<RenderNode> Parts;

      public SplitText(RenderTextNode node)
      {
        _node = node;
        _text = node.Content ?? string.Empty;
      }

      public int Length => _text.Length;

      public void CutAround(int start, int length)
      {
        if (start > 0) _cuts.Add(start);
        if (start + length < _text.Length) _cuts.Add(start + length);
      }

      public void Split()
      {
        Starts = new List<int>(_cuts.Count + 1) { 0 };
        Starts.AddRange(_cuts);
        Starts.Sort();
        Parts = new List<RenderNode>(Starts.Count);
        if (Starts.Count == 1)
        {
          Parts.Add(_node);
          return;
        }
        for (int i = 0; i < Starts.Count; i++)
        {
          int end = i + 1 < Starts.Count ? Starts[i + 1] : _text.Length;
          Parts.Add(_node.Part(_text.Substring(Starts[i], end - Starts[i])));
        }
      }

      /// <summary>The part starting at <paramref name="start"/>, which a match does.</summary>
      public int IndexAt(int start) => Starts.BinarySearch(start);

      public void Wrap(int start, RenderHookNode wrap)
      {
        int part = IndexAt(start);
        wrap.Children.Add(Parts[part]);
        Parts[part] = wrap;
      }
    }
  }
}
