using System.Collections.Generic;
using Harlowe.Ast.Body;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Walks a <see cref="PassageBody"/>, executes command macros, and pushes
  /// the visible output through an <see cref="IRenderOutput"/>. Implements
  /// <see cref="IBodyVisitor"/>; the public entry point is <see cref="Render"/>.
  ///
  /// <para>
  /// <b>Conditional rendering.</b> <c>(if:)</c>, <c>(unless:)</c>,
  /// <c>(else-if:)</c>, and <c>(else:)</c> return conditional <em>Changers</em>
  /// (reference Harlowe's model), so they flow through the same attached-hook
  /// path as styling changers and compose via <c>+</c>. Whether the hook
  /// rendered feeds <see cref="MacroContext.LastConditional"/> through
  /// <see cref="UpdateConditionalPairing"/>, which implements reference
  /// <c>section.ts</c>'s <c>lastHookShown</c> rules. Attached booleans hide or
  /// show the hook and feed the same pairing.
  /// </para>
  ///
  /// <para>
  /// <b>Changer rendering.</b> When an expression yields a
  /// <see cref="HarloweValueKind.Changer"/> and has an
  /// <see cref="MacroNode.AttachedHook"/>, the changer's open HTML is emitted,
  /// the hook contents are rendered, and the close HTML follows — see
  /// <see cref="Changer.Apply"/>. A changer with no hook of its own goes
  /// through <see cref="FollowChanger"/>, which combines it across a <c>+</c>
  /// and attaches it to the next hook or command, or reports that it can't.
  /// </para>
  ///
  /// <para>
  /// <b>Goto handling.</b> A successful <c>(goto:)</c> sets
  /// <see cref="MacroContext.PendingGoto"/>; the renderer checks that flag
  /// before each sibling node and inside hook recursion, aborting render the
  /// moment it appears. The session reads the flag after render to navigate.
  /// </para>
  ///
  /// <para>
  /// <b>Errors.</b> Argument-evaluation errors and macro-returned errors are
  /// pushed through <see cref="IRenderOutput.Error"/>; they never throw. An
  /// unset temp variable in body position, or an unset story variable under
  /// Harlowe 4, emits an error and the surrounding passage continues to render.
  /// </para>
  /// </summary>
  public class BodyRenderer : IBodyVisitor
  {
    private readonly IRenderOutput _output;
    private readonly MacroRegistry _registry;
    private readonly MacroContext _context;
    private readonly ExpressionEvaluator _evaluator;

    // How many {…} spans lexically enclose the node being rendered. Printed
    // output inside one is marked to keep its whitespace, and a hook rendered
    // elsewhere (a revision or click) remembers whether its source was inside.
    private int _collapseDepth;

    // Set while a command with (collapse:) attached runs: its own printed text
    // collapses rather than keeping its whitespace, as reference marks the
    // expression element itself. Output printed further in goes through a
    // renderer of its own.
    private bool _collapsesOwnPrint;

    // True for a renderer whose output sits in printed output inside a span,
    // which keeps its whitespace: see CollapsesWhenRendered.
    private bool _inPrintedOutput;

    // The HTML each piece this renderer started leaves open, closed where the
    // piece ends: each render it starts and each hook's contents. A {…} on a
    // plain sink shares its parent's, since a span is no piece of its own.
    private HtmlPieces _pieces = new HtmlPieces();

    // Whether the current piece's text has its character references decoded:
    // false only in a piece that's only text, as jQuery takes one, which
    // Render and a hook's contents decide. See CharacterReferences.
    private bool _decodes = true;

    public BodyRenderer(IRenderOutput output, MacroRegistry registry, MacroContext context)
    {
      _output = output;
      _registry = registry;
      _context = context;
      _evaluator = new ExpressionEvaluator(context.Store, context.EvaluationContext, registry, context.Rng, context.Profile);
    }

    /// <summary>A renderer whose content starts inside a collapsing span, as a displayed passage does when a collapsing command shows it.</summary>
    internal BodyRenderer(IRenderOutput output, MacroRegistry registry, MacroContext context, bool insideCollapse, bool inPrintedOutput = false)
      : this(output, registry, context)
    {
      _collapseDepth = insideCollapse ? 1 : 0;
      _inPrintedOutput = insideCollapse && inPrintedOutput;
    }

    /// <summary>
    /// Render <paramref name="body"/> into the output sink. Aborts early on
    /// <see cref="MacroContext.PendingGoto"/>. Safe with a null body or null
    /// children list.
    /// </summary>
    public void Render(PassageBody body) => RenderPiece(body, isLabel: false);

    private void RenderPiece(PassageBody body, bool isLabel)
    {
      if (body == null || body.Children == null) return;
      _pieces.Begin(_context);
      bool priorDecodes = _decodes;
      _decodes = isLabel || !IsPlainPiece(body.Children);
      RenderChildren(body.Children);
      _decodes = priorDecodes;
      _pieces.End(_output, _context);
    }

    /// <summary>
    /// Renders a page's passages as one piece of HTML, as reference renders them:
    /// each but the passage itself inside a <c>&lt;tw-include&gt;</c> element of
    /// its own, which closes what it left open as a browser closes it (see
    /// <see cref="HtmlPieces.BeginInclude"/>). So any of those makes the piece
    /// more than text, and its references are decoded.
    /// </summary>
    internal void RenderPage(PageParts parts)
    {
      if (parts.Count == 0) return;
      _pieces.Begin(_context);
      bool priorDecodes = _decodes;
      _decodes = parts.HasIncluded || !IsPlainPiece(parts[0].Nodes);
      parts.IsReplay = _context.IsReplay;
      RenderParts(parts, 0, 0);
      _decodes = priorDecodes;
      _pieces.End(_output, _context);
    }

    // One passage held by another can sit in a column, an alignment and a list
    // at once, which takes the stack of about four hooks.
    private const int RestNesting = 4;

    /// <summary>
    /// Renders what an unclosed marker or heading holds of the page after its own
    /// passage, directly in a heading of <paramref name="headingLevel"/> unless
    /// that's 0. Each passage can hold the next, so they count as nested.
    /// </summary>
    internal void RenderRest(PageParts parts, int from, int headingLevel)
    {
      if (_context.RenderNesting > MacroContext.MaxRenderNesting - RestNesting)
      {
        _output.Error(CustomMacroRunner.TooDeepMessage);
        return;
      }
      _context.RenderNesting += RestNesting;
      RenderParts(parts, from, headingLevel);
      _context.RenderNesting -= RestNesting;
    }

    private void RenderParts(PageParts parts, int from, int headingLevel)
    {
      bool replay = _context.IsReplay;
      for (int i = from; i < parts.Count; i++)
      {
        var part = parts[i];
        var nodes = parts.NodesOf(i, out bool holdsRest);
        if (headingLevel > 0 && !part.IsIncluded) nodes = PageParts.EndingHeading(nodes, headingLevel);
        // A passage inside a startup passage's hook may still be new when that one isn't.
        _context.IsReplay = part.IsStartup ? replay || parts.StartupsReplay : replay && (parts.IsReplay || !parts.StartupsReplay);
        if (part.IsIncluded) _pieces.BeginInclude();
        RenderChildren(nodes);
        if (part.IsIncluded) _pieces.End(_output, _context);
        if (holdsRest) break;
      }
      _context.IsReplay = replay;
    }

    /// <summary>
    /// True for a piece that's only text, which jQuery takes as text without
    /// parsing it, so its references stay as written: see
    /// <see cref="CharacterReferences"/>. A comment counts as nothing, as
    /// reference's renderer leaves it out.
    /// </summary>
    private static bool IsPlainPiece(List<IBodyNode> children)
    {
      if (children == null) return true;
      string only = null;
      System.Text.StringBuilder joined = null;
      foreach (var child in children)
      {
        if (child is CommentNode) continue;
        var text = child as TextNode;
        if (text == null) return false;
        if (only == null)
        {
          only = text.Content;
        }
        else
        {
          if (joined == null) joined = new System.Text.StringBuilder(only);
          joined.Append(text.Content);
        }
      }
      return !CharacterReferences.MarksHtml(joined != null ? joined.ToString() : only);
    }

    private void RenderChildren(List<IBodyNode> children)
    {
      // A hook rendered after the passage marks where reference's first new
      // node ends: before a leading line break, which is a <br> there; before a
      // leading expression's attached hook, which is its own element there;
      // otherwise after the leading text run or construct.
      var unit = _sentinelUnit;
      _sentinelUnit = null;
      int lead = -1, leadEnd = -1;
      if (unit != null)
      {
        FindLead(children, out lead, out leadEnd);
        if (lead < 0) PlantEnd(unit);
      }

      if (_levels.Count == 0) _levelsRoot = (_output as Rendering.RenderTreeBuilder)?.CurrentContainer;
      var level = new Level { Nodes = children, IsSpan = _nextLevelIsSpan };
      _levels.Add(level);
      _nextLevelIsSpan = false;

      var priorSiblings = _siblings;
      int priorIndex = _siblingIndex;
      var priorPlanned = _planned;
      _siblings = children;
      _planned = null;
      List<string> tables = null;
      for (int i = 0; i < children.Count; i++)
      {
        level.Index = i;
        if (unit != null && unit.End == null && leadEnd >= 0 && i > leadEnd) PlantEnd(unit);
        // Under an open dialog, the text after it shows, and nothing runs.
        bool waiting = _context.Dialog != null;
        if (waiting && (RunsCode(children[i]) || _planned != null && _planned.ContainsKey(i))) continue;
        if (_context.RenderBlocked && !waiting) break;
        _siblingIndex = i;
        if (unit != null && i == lead)
        {
          if (children[i] is NewlineNode) PlantEnd(unit);
          else if (children[i] is MacroNode || children[i] is VariableNode || children[i] is ChangerChainNode) _plantBeforeHook = unit;
        }
        if (_planned != null && _planned.TryGetValue(i, out var planned))
        {
          planned?.Invoke();
          continue;
        }
        if (_frameBlocked && RunsCode(children[i])) continue;
        if (children[i] is HtmlNode tag) TrackTable(tag.RawHtml, ref tables);
        else if (children[i] is NewlineNode && BetweenTableTags(tables)) continue;
        children[i].Accept(this);
      }
      if (unit != null && unit.End == null) PlantEnd(unit);
      if (unit != null && ReferenceEquals(_plantBeforeHook, unit)) _plantBeforeHook = null;
      _levels.RemoveAt(_levels.Count - 1);
      _siblings = priorSiblings;
      _siblingIndex = priorIndex;
      _planned = priorPlanned;
    }

    /// <summary>
    /// Notes a table or SVG tag, for <see cref="BetweenTableTags"/>, as
    /// reference's renderer keeps its <c>HTMLTableStack</c>: one for each sibling
    /// list, whose end tags take off the last tag whatever its name.
    /// </summary>
    private static void TrackTable(string html, ref List<string> tables)
    {
      if (html == null || html.EndsWith("/>", System.StringComparison.Ordinal)) return;
      bool isEnd = html.StartsWith("</", System.StringComparison.Ordinal);
      int from = isEnd ? 2 : 1, to = from;
      while (to < html.Length && (char.IsLetterOrDigit(html[to]) || html[to] == '_')) to++;
      if (to == from) return;
      switch (html.Substring(from, to - from).ToLowerInvariant())
      {
        case "table": case "thead": case "tbody": case "tr": case "tfoot": case "td": case "th": case "svg":
          if (!isEnd) (tables ?? (tables = new List<string>())).Add(html.ToLowerInvariant());
          else if (tables != null && tables.Count > 0) tables.RemoveAt(tables.Count - 1);
          break;
      }
    }

    /// <summary>
    /// True where a line break would only push a table apart, so it doesn't show.
    /// Reference looks for <c>td</c> or <c>th</c> anywhere in the last tag, so one
    /// does show in a <c>&lt;table width="50%"&gt;</c>.
    /// </summary>
    private static bool BetweenTableTags(List<string> tables)
    {
      if (tables == null || tables.Count == 0) return false;
      string last = tables[tables.Count - 1];
      return last.IndexOf("td", System.StringComparison.Ordinal) < 0 && last.IndexOf("th", System.StringComparison.Ordinal) < 0;
    }

    // ----- Collapsing what renders after the passage -----

    /// <summary>A hook rendered after the passage, collapsed on its own once it finishes.</summary>
    private sealed class CollapseUnit
    {
      public Rendering.RenderHookNode Content;
      public Rendering.RenderSentinelNode End;
      /// <summary>Whether its content collapses, from where it was written, or null to decide by where it sits.</summary>
      public bool? Collapses;
    }

    /// <summary>One sibling list being rendered, and the position in it.</summary>
    private sealed class Level
    {
      public List<IBodyNode> Nodes;
      public int Index;
      public bool IsSpan;

      // The next index with static text, if it's past Index, and what was found there.
      private int _static = -1;
      private bool? _inSpan;

      /// <summary>Whether the next static text in this list is in a <c>{…}</c> of its own, or null for none.</summary>
      public bool? NextStaticTextInSpan()
      {
        if (Nodes != null && _static <= Index)
        {
          _inSpan = null;
          for (_static = Index + 1; _static < Nodes.Count; _static++)
          {
            _inSpan = StaticTextInSpan(Nodes[_static]);
            if (_inSpan != null) break;
          }
        }
        return _inSpan;
      }
    }

    // Whether the hook RenderHookInto is about to visit collapses, from where it
    // was written. Null for any other hook.
    private bool? _pendingCollapses;
    // Handed from Visit(HookNode) to the RenderChildren call it makes.
    private CollapseUnit _sentinelUnit;
    // A unit whose leading expression is running: its sentinel goes before that
    // expression's attached hook, if one renders in place.
    private CollapseUnit _plantBeforeHook;
    // Set by Visit(CollapsedNode) for the sibling list it renders next.
    private bool _nextLevelIsSpan;
    // The sibling lists this renderer is inside, outermost first, and the
    // container the outermost one writes into.
    private readonly List<Level> _levels = new List<Level>();
    private Rendering.IRenderContainer _levelsRoot;

    /// <summary>The first child that renders anything, and the last of the text run it begins, or both -1 for none.</summary>
    private static void FindLead(List<IBodyNode> children, out int lead, out int leadEnd)
    {
      lead = leadEnd = -1;
      for (int i = 0; i < children.Count; i++)
      {
        if (children[i] is CommentNode) continue;
        lead = leadEnd = i;
        if (children[i] is TextNode)
          while (leadEnd + 1 < children.Count && children[leadEnd + 1] is TextNode) leadEnd++;
        return;
      }
    }

    private void PlantEnd(CollapseUnit unit)
    {
      if (unit.End == null) unit.End = (_output as Rendering.RenderTreeBuilder)?.PlantSentinel();
    }

    /// <summary>
    /// Collapses a hook that finished rendering after the passage, as reference's
    /// <c>Section.execute</c> collapses each render at its end, then removes its
    /// sentinel. A render outside the page, such as one in a custom macro's body,
    /// is left for the render that prints its output.
    /// </summary>
    private void FinishUnit(CollapseUnit unit, Rendering.RenderTreeBuilder builder)
    {
      if (_context.UsesCollapsedWhitespace && ReferenceEquals(builder.Root, _context.LiveRoot))
      {
        if (!Rendering.WhitespaceCollapser.CollapseRendered(builder.Root, unit.Content, unit.End, unit.Collapses,
            PendingTextAfter(), _levelsRoot, _context))
          _context.ShowTargetWalkRefusal(builder.Root);
      }
      if (unit.End != null && !Rendering.RenderNodes.RemoveDescendant(unit.Content, unit.End)
          && !RemoveFromDetached(unit.Content.Hidden?.Detached, unit.End))
        Rendering.RenderNodes.RemoveDescendant(builder.Root, unit.End);
    }

    /// <summary>Removes <paramref name="node"/> from content a <c>(hide:)</c> set aside, which <c>(show:)</c> would otherwise put back with it.</summary>
    private static bool RemoveFromDetached(List<Rendering.RenderNode> detached, Rendering.RenderNode node)
    {
      if (detached == null) return false;
      if (detached.Remove(node)) return true;
      for (int i = 0; i < detached.Count; i++)
        if (detached[i] is Rendering.IRenderContainer container && Rendering.RenderNodes.RemoveDescendant(container, node)) return true;
      return false;
    }

    /// <summary>
    /// Whether static text is still to come after the hook just rendered, in the
    /// sibling lists this renderer is inside. Reference has that text on the page
    /// already, while expressions and hooks still to run are empty elements, so
    /// only text outside them counts.
    /// </summary>
    private Rendering.WhitespaceCollapser.PendingText PendingTextAfter()
    {
      for (int k = _levels.Count - 1; k >= 0; k--)
      {
        bool? inSpan = _levels[k].NextStaticTextInSpan();
        if (inSpan == null) continue;
        if (inSpan == true) return Rendering.WhitespaceCollapser.PendingText.InSpan;
        for (int j = k; j >= 0; j--)
          if (_levels[j].IsSpan) return Rendering.WhitespaceCollapser.PendingText.InSpan;
        return Rendering.WhitespaceCollapser.PendingText.AtRenderRoot;
      }
      return Rendering.WhitespaceCollapser.PendingText.None;
    }

    /// <summary>Whether the first static text in <paramref name="nodes"/> is in a <c>{…}</c> of its own, or null for no text.</summary>
    private static bool? StaticTextInSpan(List<IBodyNode> nodes, int from)
    {
      bool? found = null;
      for (int i = from; nodes != null && i < nodes.Count && found == null; i++) found = StaticTextInSpan(nodes[i]);
      return found;
    }

    private static bool? StaticTextInSpan(IBodyNode node)
    {
      bool? found = null;
      switch (node)
      {
        case TextNode text: return string.IsNullOrEmpty(text.Content) ? (bool?)null : false;
        case VerbatimNode _:
        case ParseErrorNode _: return false;
        case FormatNode format: return StaticTextInSpan(format.Children, 0);
        case CollapsedNode collapsed: return StaticTextInSpan(collapsed.Children, 0) == null ? (bool?)null : true;
        case HeadingNode heading: return StaticTextInSpan(heading.Children, 0);
        case AlignNode align: return StaticTextInSpan(align.Children, 0);
        case ListNode list:
          for (int i = 0; list.Items != null && i < list.Items.Count && found == null; i++) found = StaticTextInSpan(list.Items[i]?.Children, 0);
          return found;
        case RestOfPageNode rest:
          for (int i = rest.From; i < rest.Parts.Count && found == null; i++) found = StaticTextInSpan(rest.Parts[i].Nodes, 0);
          return found;
        case ColumnsNode row:
          for (int i = 0; row.Columns != null && i < row.Columns.Count && found == null; i++) found = StaticTextInSpan(row.Columns[i]?.Children, 0);
          return found;
        default: return null;
      }
    }

    /// <summary>
    /// Notes whether the hook just written in a <c>{…}</c> loses its last space.
    /// Reference collapses each hook as it ends, while the macros and hooks
    /// after it are still empty, so the space stays only if static text is to
    /// come in the span, or the hook has some after its first node.
    /// </summary>
    private void NoteEnd(List<IBodyNode> children, Rendering.RenderTreeBuilder builder)
    {
      if (builder == null || children == null || _context.CollapseEachRender || _inPrintedOutput) return;
      int span = _levels.Count - 1;
      while (span >= 0 && !_levels[span].IsSpan) span--;
      if (span < 0) return;
      var hook = (Rendering.RenderHookNode)builder.CurrentContainer;
      if (!Rendering.WhitespaceCollapser.EndsInSpace(hook)) return;
      FindLead(children, out _, out int leadEnd);
      hook.LosesLastSpace = StaticTextInSpan(children, leadEnd + 1) == null
        && PendingTextAfter() != Rendering.WhitespaceCollapser.PendingText.InSpan;
    }

    // Set by an (output:) outside any custom macro, for the rest of its hook or
    // passage. Reference blocks the frame's remaining code there, while prose
    // already in the page stays.
    private bool _frameBlocked;

    // The node list being rendered and the current position in it, so a changer
    // or boolean with no hook of its own can look at what follows it. _planned
    // holds what a later position does instead of rendering its node, and a
    // null action removes the node.
    private List<IBodyNode> _siblings;
    private int _siblingIndex;
    private Dictionary<int, System.Action> _planned;

    private static bool RunsCode(IBodyNode node)
      => node is MacroNode || node is ChangerChainNode || node is VariableNode || node is HookNode || node is LinkNode;

    private void Plan(int index, System.Action action)
    {
      if (_planned == null) _planned = new Dictionary<int, System.Action>();
      _planned[index] = action;
    }

    private void PlanRemoved(int from, int to)
    {
      for (int i = from; i <= to; i++) Plan(i, null);
    }

    /// <summary>An expression that's been evaluated and won't print, whose hook is still ordinary content.</summary>
    private void PlanSpent(int index)
    {
      var node = _siblings[index];
      Plan(index, () => RenderGapAndHook(GapOf(node), HookOf(node)));
    }

    private void RenderGapAndHook(string gap, IBodyNode hook)
    {
      if (hook == null) return;
      if (!string.IsNullOrEmpty(gap)) _output.Text(WithoutEscapedLines(gap));
      hook.Accept(this);
    }

    /// <summary>The whitespace a page shows for a gap as written, in which every backslash belongs to an escaped line break.</summary>
    private static string WithoutEscapedLines(string gap)
    {
      if (gap.IndexOf('\\') < 0) return gap;
      var sb = new System.Text.StringBuilder(gap.Length);
      for (int i = 0; i < gap.Length; i++)
      {
        bool next = i + 1 < gap.Length && gap[i + 1] == '\\';
        if (gap[i] == '\n' && next) i++;
        else if (gap[i] == '\\') i += i + 2 < gap.Length && gap[i + 2] == '\\' ? 2 : 1;
        else sb.Append(gap[i]);
      }
      return sb.ToString();
    }

    private static HookNode HookOf(IBodyNode node)
      => node is MacroNode macro ? macro.AttachedHook : (node as ChangerChainNode)?.AttachedHook;

    private static string GapOf(IBodyNode node)
      => node is MacroNode macro ? macro.HookGap : (node as ChangerChainNode)?.HookGap;

    /// <summary>The next position after <paramref name="index"/> holding something other than reference's <c>nextNonWhitespace</c> skips.</summary>
    private int NextContent(int index)
    {
      int next = index + 1;
      while (next < _siblings.Count && RendersNoContent(_siblings[next])) next++;
      return next;
    }

    /// <summary>Whitespace, line breaks, and comments, which leave no element in reference's DOM.</summary>
    private static bool RendersNoContent(IBodyNode node)
      => node is NewlineNode || node is CommentNode
        || (node is TextNode text && string.IsNullOrWhiteSpace(text.Content))
        || (node is HtmlNode html && HtmlPieces.IsLineBreakTag(html.RawHtml));

    private static bool IsPlus(IBodyNode node) => node is TextNode text && text.Content.Trim() == "+";

    private static bool IsExpression(IBodyNode node)
      => node is MacroNode || node is VariableNode || node is ChangerChainNode || node is LinkNode;

    /// <summary>
    /// Finds what a changer with no hook of its own applies to, following the
    /// loop in reference's <c>runExpression</c>. A <c>+</c> and another
    /// expression combine with it, and a hook or command after that takes the
    /// result. Reference evaluates the next expression either way, so an
    /// expression that can't attach is spent: it reports in the changer's place
    /// and doesn't run again, while a hook written after it still renders.
    /// </summary>
    private void FollowChanger(Changer changer, string macroName)
    {
      // Errors name the changer as reference does, by the main name of the
      // macro that made it, so (either: (colour: red)) is a (text-colour:) one.
      string name = changer.DisplayName ?? MacroNames.CanonicalChangerName(macroName != null ? _registry.RegisteredName(macroName) : null);
      if (_siblings == null)
      {
        _output.Error(UnattachedChangerError(name));
        return;
      }

      int at = _siblingIndex;
      while (true)
      {
        int nearest = NextContent(at);
        int candidate = nearest;
        if (nearest < _siblings.Count && IsPlus(_siblings[nearest]))
        {
          candidate = NextContent(nearest);
          if (candidate < _siblings.Count && IsExpression(_siblings[candidate]))
          {
            var right = EvaluateAdjacent(_siblings[candidate]);
            if (right.IsError)
            {
              // Reference leaves the + in the page when the right side errors.
              _output.Error(right.Value.ErrorMessage);
              PlanSpent(candidate);
              return;
            }
            PlanRemoved(at + 1, candidate - 1);
            if (!right.IsChanger)
            {
              _output.Error(CombineError(name, right));
              PlanSpent(candidate);
              return;
            }
            var joined = ExpressionEvaluator.ComposeChangers(changer, right.Value.AsChanger);
            if (joined.IsError)
            {
              _output.Error(joined.ErrorMessage);
              PlanSpent(candidate);
              return;
            }
            changer = joined.AsChanger;
            var ownHook = HookOf(_siblings[candidate]);
            if (ownHook != null)
            {
              var composed = changer;
              Plan(candidate, () => ApplyChangerHook(composed, ownHook, macroName));
              return;
            }
            Plan(candidate, null);
            at = candidate;
            continue;
          }
        }

        if (candidate < _siblings.Count && IsExpression(_siblings[candidate]))
        {
          AttachToExpression(changer, name, candidate);
          return;
        }
        if (candidate < _siblings.Count && _siblings[candidate] is HookNode following)
        {
          // Only the whitespace before a + goes, so `(a:) + [b]` keeps its + in the page.
          PlanRemoved(at + 1, nearest - 1);
          var attached = changer;
          Plan(candidate, () => ApplyChangerHook(attached, following, macroName));
          return;
        }
        _output.Error(UnattachedChangerError(name));
        return;
      }
    }

    /// <summary>
    /// A changer directly before an expression. A command takes it and runs at
    /// its own position, so whitespace between them stays. Anything else is an
    /// error in the changer's place.
    /// </summary>
    private void AttachToExpression(Changer changer, string name, int index)
    {
      var node = _siblings[index];
      var adjacent = EvaluateAdjacent(node);
      if (adjacent.IsError)
      {
        _output.Error(adjacent.Value.ErrorMessage);
        PlanSpent(index);
        return;
      }
      if (adjacent.Attach != null)
      {
        Plan(index, () =>
        {
          var run = changer;
          if (!WritesIntoCutContent)
          {
            // A (for:) first in the changer that fails takes the command's
            // place, and the command doesn't run, as 4.0 has it for every
            // command ("if run() returns an error, then that should be
            // considered instead" in section.ts) and 3.3.9 for a custom one.
            run = changer.ForRun(_context, out string error);
            if (error != null)
            {
              _output.Error(error);
              RenderGapAndHook(GapOf(node), HookOf(node));
              return;
            }
          }
          // A command (output:) makes keeps the changer as written, as
          // ApplyChangerHook's does.
          adjacent.Attach(run.HasOutputPatch ? changer : run);
          RenderGapAndHook(GapOf(node), HookOf(node));
        });
        return;
      }
      _output.Error(adjacent.IsChanger
        ? $"Changers like ({name}:) need to be combined using + between them."
        : $"{Capitalised(adjacent.ObjectName)} can't have changers like ({name}:) attached.");
      PlanSpent(index);
    }

    private static string CombineError(string name, AdjacentExpression right)
    {
      string left = name != null ? $"a ({name}:) changer" : "a changer";
      string hint = right.IsCommand
        ? $"If you want to attach this changer to {right.ObjectName}, remove the + between them."
        : "Changers can only be added to other changers.";
      return $"I can't combine {left} with {right.ObjectName}. {hint}";
    }

    private static string Capitalised(string text)
      => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    /// <summary>An expression next to a changer, evaluated but not yet run.</summary>
    private sealed class AdjacentExpression
    {
      /// <summary>What it evaluated to. Null for an assignment, which has no value.</summary>
      public HarloweValue Value;

      /// <summary>How errors name an assignment, which reference calls an operation.</summary>
      public string OperationName;

      /// <summary>Runs the command with a changer attached. Null when it can't take one.</summary>
      public System.Action<Changer> Attach;

      public bool IsError => Value != null && Value.IsError;
      public bool IsChanger => Value != null && Value.Kind == HarloweValueKind.Changer;
      public bool IsCommand => Value != null && Value.Kind == HarloweValueKind.Command;
      public string ObjectName => OperationName ?? Value.ObjectName;
    }

    private AdjacentExpression EvaluateAdjacent(IBodyNode node)
    {
      switch (node)
      {
        case LinkNode link:
          return FromValue(string.IsNullOrEmpty(link.Text ?? link.Target)
            ? HarloweValue.OfError(Macros.LinkMacroSupport.EmptyTextMessage)
            : HarloweValue.OfCommand(CommandValue.ForLink(link.Text, link.Target)));
        case VariableNode variable:
          return FromValue(_evaluator.ReadVariable(variable.Name, variable.IsTemporary)
            ?? HarloweValue.OfError($"{(variable.IsTemporary ? "_" : "$")}{variable.Name} is not set"));
        case ChangerChainNode chain:
          return FromValue(_evaluator.Evaluate(chain.Expression));
        default:
          return EvaluateAdjacentMacro((MacroNode)node);
      }
    }

    private AdjacentExpression FromValue(HarloweValue value)
    {
      var adjacent = new AdjacentExpression { Value = value };
      if (value.Kind != HarloweValueKind.Command) return adjacent;
      var command = value.AsCommand;
      switch (command.Kind)
      {
        case CommandKind.Hook:
          adjacent.Attach = changer => RunCommand(command, changer);
          break;
        case CommandKind.Link:
          adjacent.Attach = changer =>
          {
            if (!RefusesTransition(changer))
              ApplyToCommand(changer, renderer => renderer.Visit(command.Link), aroundLink: true);
          };
          break;
        case CommandKind.Builtin:
          var role = _registry.RoleOf(command.BuiltinName);
          if (role == CommandRole.Takes)
            adjacent.Attach = changer =>
            {
              // (undo:) takes a changer only for the text it shows when there
              // is no turn to undo. An undo is a command that changes passage.
              if (BuiltinCommands.CanonicalName(command.BuiltinName) == "undo" && Macros.UndoMacro.CanUndo(_context))
                RunMove(command, changer);
              // The link takes the changer's styles; what it reveals takes all of it.
              else if (BuiltinCommands.CanonicalName(command.BuiltinName) == "link-show" && !changer.HasOutputPatch)
                ApplyToCommand(changer.WithTransitionDeferred(), renderer => renderer.Plant(() => Macros.LinkShowMacro.Plant(command.Arguments, _context, changer)));
              // So does (link-undo:)'s link, and undoing with it plays the
              // changer's passage transition. When nothing can be undone there's
              // no link, and its second string takes all of the changer. Which it
              // shows is settled now, even if a click shows it later.
              else if (BuiltinCommands.CanonicalName(command.BuiltinName) == "link-undo" && Macros.LinkUndoMacro.ShowsLink(_context) && !changer.HasOutputPatch)
                ApplyToCommand(changer.WithTransitionDeferred(), renderer => renderer.Plant(() => Macros.LinkUndoMacro.Show(command.Arguments, _context, true, changer)), aroundLink: true);
              else if (BuiltinCommands.CanonicalName(command.BuiltinName) == "link-storylet") ShowStoryletLink(command, changer);
              else if (changer.IsVerbatim) ApplyToCommand(changer, renderer => renderer.RunVerbatim(command.BuiltinName, command.Arguments));
              else ApplyToCommand(changer, renderer => renderer.RunBuiltin(command.BuiltinName, command.Arguments));
            };
          else if (role == CommandRole.Opens)
            adjacent.Attach = changer => ApplyToCommand(changer.WithoutStyles(), renderer => renderer.Plant(() => Macros.DialogMacro.Open(command.Arguments, _context, changer)));
          else if (role == CommandRole.Controls)
            adjacent.Attach = changer => RunControl(command, changer);
          else if (role == CommandRole.Reveals)
            adjacent.Attach = changer => RevealWith(changer, command.BuiltinName, command.Arguments);
          else if (role == CommandRole.Moves)
            adjacent.Attach = changer => RunMove(command, changer);
          break;
      }
      return adjacent;
    }

    /// <summary>
    /// Reference's <c>(link-goto:)</c> and <c>(link-storylet:)</c> refuse a hook
    /// transition, which would have no effect on a passage link, and show only
    /// the error.
    /// </summary>
    private bool RefusesTransition(Changer changer)
    {
      if (!changer.HasHookTransition) return false;
      _output.Error("Please attach (transition-depart:) or (transition-arrive:) to a passage link, not (transition:).");
      return true;
    }

    /// <summary>A <c>(link-storylet:)</c> with a changer before it, which its last string takes when there's no such storylet.</summary>
    private void ShowStoryletLink(CommandValue command, Changer changer)
    {
      if (RefusesTransition(changer)) return;
      var shown = _registry.Invoke(command.BuiltinName, command.Arguments, _context);
      if (shown.IsError) _output.Error(shown.ErrorMessage);
      else if (shown.Kind == HarloweValueKind.Command) ApplyToCommand(changer, renderer => renderer.Visit(shown.AsCommand.Link), aroundLink: true);
      else if (shown.AsString.Length == 0) ApplyToCommand(changer, renderer => { });
      else
      {
        var text = new List<HarloweValue> { shown };
        if (changer.IsVerbatim) ApplyToCommand(changer, renderer => renderer.RunVerbatim("print", text));
        else ApplyToCommand(changer, renderer => renderer.RunBuiltin("print", text));
      }
    }

    /// <summary>
    /// An input control with a changer before it. It's made first, which sets
    /// the variable whatever the changer then does with it.
    /// </summary>
    private void RunControl(CommandValue command, Changer changer)
    {
      var control = _registry.ControlMacro(command.BuiltinName).Make(command.Arguments, _context, changer, out var error);
      if (control == null) _output.Error(error.ErrorMessage);
      else ApplyToCommand(control.DefersTransition ? changer.WithTransitionDeferred() : changer, renderer => renderer.Plant(() =>
      {
        control.Show(_context);
        return null;
      }));
    }

    private AdjacentExpression EvaluateAdjacentMacro(MacroNode macro)
    {
      var arguments = macro.Arguments ?? new List<Ast.Expression.IExpressionNode>();
      if (MacroNames.IsCustomCall(macro.Name))
        return FromValue(_evaluator.CallCustomMacro(macro.Name, arguments));

      // An assignment takes effect when it's evaluated, even though it then
      // can't attach: 3.3.9 assigns and reports the error.
      if (BuiltinCommands.RoleOf(macro.Name) == CommandRole.Operation)
      {
        var error = _evaluator.ValidateAssignmentOperators(macro.Name, arguments)
          ?? _evaluator.EvaluateMacroArguments(macro.Name, arguments, new List<HarloweValue>());
        if (error != null) return new AdjacentExpression { Value = error };
        return new AdjacentExpression { OperationName = $"a ({BuiltinCommands.CanonicalName(macro.Name)}:) operation" };
      }

      string metadata = Macros.MetadataMacro.NameOf(macro.Name);
      if (metadata != null)
      {
        var values = new List<HarloweValue>();
        var error = _evaluator.EvaluateMacroArguments(macro.Name, arguments, values) ?? _registry.Invoke(macro.Name, values, _context);
        return error.IsError ? new AdjacentExpression { Value = error } : new AdjacentExpression { OperationName = $"a ({metadata}:) macro" };
      }

      return FromValue(_evaluator.Evaluate(new Ast.Expression.MacroCallNode
      {
        Name = macro.Name,
        Arguments = arguments,
        Line = macro.Line,
        Column = macro.Column,
      }));
    }

    /// <summary>
    /// Applies a changer to a command's output. <c>(output:)</c> instead takes
    /// the command's place as the macro's result, with nothing to show, because
    /// a built-in command has no hook for it to capture.
    /// </summary>
    private void ApplyToCommand(Changer changer, System.Action<BodyRenderer> run, bool aroundLink = false)
    {
      // As in ApplyChangerHook: the command runs on its own.
      if (WritesIntoCutContent)
      {
        run(this);
        return;
      }

      if (changer.HasOutputPatch)
      {
        CaptureOutput(changer, new HookNode { Children = new List<IBodyNode>() });
        return;
      }
      if (changer.Live != null)
      {
        // Reference's own refusal, and the command doesn't run.
        _output.Error("I currently can't attach (live:) or (event:) macros to commands - only hooks.");
        return;
      }
      bool insideCollapse = CollapsesWhenRendered(changer);
      IBodyNode command = new CommandRun(run);
      if (changer.AwaitsError)
      {
        // (verbatim:) is in what the command runs, as below.
        var contents = new List<IBodyNode> { command };
        PlantErrorHook(changer, new HookNode { Children = contents, Source = string.Empty }, WithContent(changer, contents));
        return;
      }
      if (changer.Content.Count > 0)
      {
        var content = WithContent(changer, new List<IBodyNode> { command });
        run = renderer => renderer.RenderChildren(content);
        command = new CommandRun(run);
      }
      if (changer.Collapses && !RendersLater(changer))
      {
        // In a span, as a hook with it is, with the command's own printed text
        // collapsing too: reference marks the expression element itself. A
        // command a click shows later doesn't collapse, as in 3.3.9.
        command = new CollapsedNode { Children = new List<IBodyNode> { new CommandRun(renderer => renderer.RunCollapsing(run)) } };
      }
      changer.ApplyToCommand(_output, target => RenderHookInto(command, target, insideCollapse), _context, aroundLink);
    }

    /// <summary>
    /// Whether what this renderer writes sits inside a collapsing span: a <c>{…}</c>
    /// around it, or the output of a command with <c>(collapse:)</c> attached.
    /// Markup it prints is written there too, as 3.3.9 measured:
    /// <c>|t&gt;[old]{(print: "(replace: ?t)[a   b]")}</c> collapses <c>?t</c>.
    /// </summary>
    private bool InsideCollapse => _collapseDepth > 0 || _collapsesOwnPrint;

    /// <summary>
    /// Whether output printed here keeps its whitespace: inside a span, apart
    /// from a collapsing command's own output, whose expression collapses itself.
    /// </summary>
    private bool PrintsKeepWhitespace => _collapseDepth > 0 && !_collapsesOwnPrint;

    /// <summary>
    /// Whether a hook <paramref name="changer"/> renders later, or into another
    /// hook, collapses. Reference decides by where the hook is written
    /// ("this uses the **original** target" in <c>section.ts</c>), through
    /// printed output, so a revision written in markup printed inside a span
    /// collapses where it lands. But <c>collapse()</c> skips text inside a
    /// <c>&lt;tw-expression&gt;</c>, so a hook rendered in place, in printed
    /// output, keeps its whitespace: <c>{(print: "(link: 'go')[a   b]")}</c>
    /// shows <c>a   b</c> once clicked, as 3.3.9 measured.
    /// </summary>
    private bool CollapsesWhenRendered(Changer changer)
      => _collapseDepth > 0 && (!_inPrintedOutput || changer.HasRevision);

    /// <summary>
    /// Whether <paramref name="changer"/> renders its hook somewhere its own
    /// <c>(collapse:)</c> no longer reaches. Reference collapses a
    /// <c>[collapsing=true]</c> element in the content a render makes, so a click
    /// or a delay shows the hook too late, and a revision a later render runs
    /// marks a target outside that content: 3.3.9 keeps <c>a   b</c> for
    /// <c>|t&gt;[old](link: "go")[(replace: ?t) + (collapse:)[a   b]]</c>.
    /// </summary>
    private bool RendersLater(Changer changer)
      => changer.HasInteraction || (changer.HasRevision && _context.CollapseEachRender);

    private void RunCollapsing(System.Action<BodyRenderer> run)
    {
      bool prior = _collapsesOwnPrint;
      _collapsesOwnPrint = true;
      try
      {
        run(this);
      }
      finally
      {
        _collapsesOwnPrint = prior;
      }
    }

    /// <summary>
    /// <c>(show:)</c> or <c>(rerun:)</c> with a changer written before it. The changer goes on the
    /// hooks it reveals rather than around the command. <c>(output:)</c> takes
    /// the command's place, as with any other built-in command.
    /// </summary>
    private void RevealWith(Changer changer, string name, List<HarloweValue> args)
    {
      if (changer.HasOutputPatch)
      {
        CaptureOutput(changer, new HookNode { Children = new List<IBodyNode>() });
        return;
      }
      if (BuiltinCommands.CanonicalName(name) == "rerun") Macros.RerunMacro.Rerun(args, _context, _output, changer);
      else Macros.ShowMacro.Reveal(args, _context, _output, changer);
    }

    /// <summary>Lets a command go through the changer pipeline in the place of a hook.</summary>
    private sealed class CommandRun : IBodyNode
    {
      private readonly System.Action<BodyRenderer> _run;

      public CommandRun(System.Action<BodyRenderer> run) { _run = run; }

      public void Accept(IBodyVisitor visitor) => _run((BodyRenderer)visitor);
    }

    /// <summary>
    /// A built-in command with <c>(verbatim:)</c> attached, which shows the
    /// source reference gives it as text: <c>(print:)</c>'s printed text, as
    /// <c>(verbatim-print:)</c> shows it, and <c>(display:)</c>'s passage as
    /// written. Commands with no source of their own run as usual.
    /// </summary>
    private void RunVerbatim(string name, List<HarloweValue> args)
    {
      var host = _registry.HostCommand(name);
      if (host != null)
      {
        // What the game's command gives is text, as (print:)'s would be.
        var result = host.Run(args, _context);
        if (result == null) return;
        if (result.IsError) _output.Error(result.ErrorMessage);
        else RunBuiltin("verbatim-print", new List<HarloweValue> { result });
        return;
      }
      switch (BuiltinCommands.CanonicalName(name))
      {
        case "print":
          RunBuiltin("verbatim-print", args);
          return;
        case "display":
          var passage = args.Count == 1 && args[0].Kind == HarloweValueKind.String ? _context.FindPassage?.Invoke(args[0].AsString) : null;
          if (passage == null) break;
          string text = passage.RawBody ?? string.Empty;
          var refused = Macros.ArrayMacroSupport.OverBudget("display", _context, text.Length);
          if (refused != null)
          {
            _output.Error(refused.ErrorMessage);
            return;
          }
          if (text.Length == 0) return;
          var printed = BeginPrintedOutput();
          _output.Text(text);
          printed?.EndWhitespace();
          return;
        case "undo":
          // The text (undo:) shows when there is no turn to undo, which is
          // the only time it takes a changer, prints as (print:)'s would.
          if (args.Count == 1 && args[0].Kind == HarloweValueKind.String)
          {
            RunBuiltin("verbatim-print", args);
            return;
          }
          break;
        case "link-undo":
          // On the first turn (link-undo:) shows its optional second string as
          // markup, so (verbatim:) prints it literally, as for (undo:).
          if (!Macros.LinkUndoMacro.ShowsLink(_context)
              && args.Count == 2
              && args[0].Kind == HarloweValueKind.String && args[0].AsString.Length > 0
              && args[1].Kind == HarloweValueKind.String)
          {
            RunBuiltin("verbatim-print", new List<HarloweValue> { args[1] });
            return;
          }
          break;
      }
      RunBuiltin(name, args);
    }

    /// <summary>Plants the link of a <c>(link-show:)</c> or <c>(link-undo:)</c> with a changer written before it, which what the link reveals, or what takes its place, needs too. An input control goes in the same way.</summary>
    private void Plant(System.Func<HarloweValue> plant)
    {
      var priorOutput = _context.Output;
      _context.Output = _output;
      // Printed output, as the command's own run through InvokeBuiltin is.
      var preserved = BeginPrintedOutput();
      var error = plant();
      preserved?.EndWhitespace();
      _context.Output = priorOutput;
      if (error != null && error.IsError) _output.Error(error.ErrorMessage);
    }

    /// <summary>
    /// A command that changes passage, now or on a click, or another of the
    /// <see cref="CommandRole.Moves"/> role. It takes the passage
    /// transitions of the changer attached to it, and ignores the rest,
    /// <c>(if: false)</c> included. An <c>(output:)</c> still makes the custom
    /// macro's result, or stops the passage, but the command runs all the same,
    /// as measured on 3.3.9.
    /// </summary>
    private void RunMove(CommandValue command, Changer attached)
    {
      if (attached.HasOutputPatch) CaptureOutput(attached, new HookNode { Children = new List<IBodyNode>() });
      var prior = _context.AttachedMove;
      var priorTransition = _context.AttachedTransition;
      _context.AttachedMove = attached.PassageMove();
      _context.AttachedTransition = attached.Transition;
      RunBuiltin(command.BuiltinName, command.Arguments);
      _context.AttachedMove = prior;
      _context.AttachedTransition = priorTransition;
    }

    /// <summary>A built-in command, with its arguments already evaluated, printing what it returns.</summary>
    private void RunBuiltin(string name, List<HarloweValue> args)
    {
      var result = InvokeBuiltin(name, args);
      if (result == null) return;
      if (result.IsError)
      {
        _output.Error(result.ErrorMessage);
        return;
      }
      if (_context.RenderBlocked) return;
      var printed = BeginPrintedOutput();
      bool priorPrinted = _inPrintedOutput;
      if (printed != null) _inPrintedOutput = true;
      EmitMacroResult(result);
      _inPrintedOutput = priorPrinted;
      printed?.EndWhitespace();
    }

    /// <summary>
    /// An attached <c>false</c> hides the next hook and <c>true</c> shows it,
    /// and neither removes the whitespace between. A boolean prints nothing
    /// itself, because reference's <c>runExpression</c> prints only strings,
    /// numbers, data structures and values with a print form.
    /// </summary>
    private void PlanBooleanHook(bool shown)
    {
      if (_siblings == null) return;
      int next = NextContent(_siblingIndex);
      if (next >= _siblings.Count || !(_siblings[next] is HookNode hook)) return;
      Plan(next, () => ApplyBoolean(shown, hook));
    }

    private void ApplyBoolean(bool shown, HookNode hook)
    {
      if (shown) hook.Accept(this);
      else PlantHiddenHook(hook);
      _context.LastConditional = shown;
    }

    public void Visit(TextNode node)
      => Write(_decodes && !node.Verbatim ? CharacterReferences.DecodeText(node.Content) : node.Content);

    public void Visit(NewlineNode node) => Write("\n");

    /// <summary>Writes text that's in the source itself, which an earlier <c>(change:)</c> can reach.</summary>
    private void Write(string text)
    {
      var reach = _context.LaterChanges?.OfText();
      if (reach != null && _output is Rendering.RenderTreeBuilder builder) builder.Text(text, reach);
      else _output.Text(text);
    }

    public void Visit(VariableNode node)
    {
      var value = _evaluator.ReadVariable(node.Name, node.IsTemporary);
      if (value == null)
      {
        string sigil = node.IsTemporary ? "_" : "$";
        _output.Error($"{sigil}{node.Name} is not set");
        return;
      }
      if (value.IsError) { _output.Error(value.ErrorMessage); return; }
      if (RefusedInName(value)) return;
      // A bare changer can't be displayed: it attaches to what follows, or errors.
      if (value.Kind == HarloweValueKind.Changer)
      {
        FollowChanger(value.AsChanger, null);
        return;
      }
      if (value.Kind == HarloweValueKind.Bool)
      {
        PlanBooleanHook(value.AsBool);
        return;
      }
      var preserved = BeginPrintedOutput();
      bool priorPrinted = _inPrintedOutput;
      if (preserved != null) _inPrintedOutput = true;
      EmitPrinted(value);
      _inPrintedOutput = priorPrinted;
      preserved?.EndWhitespace();
    }

    public void Visit(HtmlNode node)
    {
      // 3.3.9 writes <br/> as <br></br>, and a browser makes </br> a line
      // break of its own. Its collapse() sees that one as an ordinary break.
      if (HtmlPieces.IsLineBreakTag(node.RawHtml) && !_pieces.InRawText)
      {
        bool closing = node.RawHtml[1] == '/';
        if (!closing) _output.Html(node.RawHtml);
        if (closing || node.RawHtml.EndsWith("/>", System.StringComparison.Ordinal)) Write("\n");
        return;
      }
      _output.Html(node.RawHtml);
      _pieces.Track(node.RawHtml);
    }

    /// <summary>
    /// A <c>[[…]]</c> link or a <c>(link-goto:)</c>, following <c>link-goto</c>
    /// in reference's <c>ts/macrolib/links.ts</c>. Its target is worked out
    /// first (<see cref="ResolveTarget"/>), then its label renders as markup
    /// inside the link, in a scope of its own, as a printed string does.
    ///
    /// <para>A target that isn't a passage (<see cref="MacroContext.PassageExists"/>,
    /// which is null and skipped with no story wired, as in standalone renderer
    /// tests) emits the label as prose plus an in-prose error, and <em>no</em>
    /// <see cref="IRenderOutput.Link"/> event at all, so nothing downstream can
    /// make it clickable. A followed dead link used to strand the session on a
    /// passage that doesn't exist and write that name into the save, after
    /// which the blob could never be loaded again. Reference instead renders an
    /// unclickable red <c>&lt;tw-broken-link&gt;</c> and no error. We have no
    /// HTML to give the host, and modelling "broken link" as its own render
    /// channel isn't worth the surface, so the un-navigable half is reproduced
    /// structurally and the visible half through the error channel, which hosts
    /// already silence in production builds if they want reference's quieter
    /// behaviour.</para>
    /// </summary>
    public void Visit(LinkNode node)
    {
      // A link is a (link-goto:) command, which can't be in a passage name.
      if (RefusedInName(isChanger: false)) return;

      string text = node.Text ?? node.Target;
      if (string.IsNullOrEmpty(text))
      {
        _output.Error(Macros.LinkMacroSupport.EmptyTextMessage);
        return;
      }
      string target = string.IsNullOrEmpty(node.Target) ? text : node.Target;

      // "if a passage exists with the unevaluated passage name of the link
      // (for instance, "**Balcony**") then that's used instead", with the
      // label as written if rendering it would make any elements.
      bool verbatim = false;
      if (node.TargetIsName)
      {
        // A (link-storylet:), whose label is always markup.
      }
      else if (text == target && _context.PassageExists != null && _context.PassageExists(text))
      {
        verbatim = MakesElements(text, out bool overBudget);
        if (overBudget)
        {
          _output.Error("Printing stopped: " + MacroContext.OverBudgetMessage);
          return;
        }
      }
      else
      {
        target = ResolveTarget(target, _registry, _context, out string error);
        if (error != null)
        {
          _output.Error(error);
          return;
        }
      }

      var missing = _context.MissingPassageError("link to", target);
      if (missing != null)
      {
        var printed = BeginPrintedOutput();
        ShowLabel(text, verbatim, _output);
        printed?.EndWhitespace();
        _output.Error(missing.ErrorMessage);
        return;
      }

      if (verbatim || !MayContainMarkup(text))
      {
        _output.Link(verbatim ? text : CharacterReferences.DecodeText(text), target);
        return;
      }
      var output = _output as ILinkLabelOutput ?? new OutputFeatureAdapter(_output);
      output.BeginLink(target);
      ShowLabel(text, false, output);
      output.EndLink();
    }

    private void ShowLabel(string text, bool verbatim, IRenderOutput output)
    {
      if (verbatim) output.Text(text);
      else new BodyRenderer(output, _registry, _context, InsideCollapse, PrintsKeepWhitespace).RenderPrintedMarkup(text, isLabel: true);
    }

    /// <summary>
    /// Plants the link of a <c>(link:)</c>-family macro with its label rendered
    /// as markup, as reference writes it inside the <c>&lt;tw-link&gt;</c>, and
    /// returns the label. See <see cref="Rendering.RenderTreeBuilder.BeginLinkLabel"/>.
    /// <paramref name="isVerbatim"/> shows it as written instead.
    /// </summary>
    internal static Rendering.RenderHookNode PlantLink(Rendering.RenderTreeBuilder builder, string regionId, string text, MacroContext context, bool isVerbatim = false)
    {
      var label = builder.BeginLinkLabel(regionId);
      PrintLabel(text, builder, context, isVerbatim);
      builder.EndLinkLabel();
      return label;
    }

    /// <summary>Shows a link's label, on its own where there's no link to put it in: a <c>(link-undo:)</c> or <c>(link-show:)</c> written to a plain sink, or the end of a <c>(seq-link:)</c>.</summary>
    internal static void PrintLabel(string text, IRenderOutput output, MacroContext context, bool isVerbatim = false)
    {
      if (isVerbatim)
      {
        output.Text(text);
      }
      else if (MayContainMarkup(text) && context.Invoker is MacroRegistry registry)
      {
        bool insideCollapse = context.UsesCollapsedWhitespace && output is Rendering.RenderTreeBuilder builder && builder.InsideCollapse;
        new BodyRenderer(output, registry, context, insideCollapse).RenderPrintedMarkup(text, isLabel: true);
      }
      else
      {
        output.Text(CharacterReferences.DecodeText(text));
      }
    }

    /// <summary>
    /// Collapses the <c>{…}</c> spans in <paramref name="label"/>, which a click
    /// or a write to a variable has just filled. Nothing else in it collapses,
    /// inside a span or not, as measured on 3.3.9, unless
    /// <paramref name="collapses"/> is null, for a label that collapses with the
    /// span it's in. While the passage itself renders, the collapse at its end
    /// does this.
    /// </summary>
    internal static void CollapseLabel(Rendering.RenderHookNode label, MacroContext context, bool? collapses = false)
    {
      if (!context.CollapseEachRender || !context.UsesCollapsedWhitespace) return;
      if (!Rendering.WhitespaceCollapser.CollapseRendered(context.LiveRoot, label, null, collapses,
          Rendering.WhitespaceCollapser.PendingText.None, null, context))
        context.ShowTargetWalkRefusal(context.LiveRoot);
    }

    /// <summary>What a link's target is called in the errors for what it can't hold.</summary>
    private const string PassageNamePlace = "a link's passage name";

    /// <summary>
    /// The passage a link's target names: the text it shows when it renders, as
    /// in <c>[[Go-&gt;$next]]</c> or <c>[[Go-&gt;(either: "A", "B")]]</c>, which
    /// is never on the page. Nothing in it may change the game, so a changer or
    /// command there is an error, and <paramref name="error"/> is the first
    /// error of any kind, which takes the whole link's place. A temp variable
    /// set there stays set after the link: reference's <c>evaluateTwineMarkup</c>
    /// shares the scope it's in, unlike the <c>renderInto</c> of printed markup.
    /// </summary>
    internal static string ResolveTarget(string target, MacroRegistry registry, MacroContext context, out string error)
    {
      error = null;
      target = CharacterReferences.Unescape(target);
      if (!MayContainMarkup(target)) return WithoutLineBreaks(CharacterReferences.DecodePiece(target));

      var shown = new BufferedRenderOutput();
      string priorPlace = context.EvaluatingOnly;
      context.EvaluatingOnly = PassageNamePlace;
      try
      {
        new BodyRenderer(shown, registry, context).RenderPrintedMarkup(target, ownTemps: false);
      }
      finally
      {
        context.EvaluatingOnly = priorPlace;
      }

      var name = new System.Text.StringBuilder();
      for (int i = 0; i < shown.Entries.Count; i++)
      {
        var entry = shown.Entries[i];
        if (entry.Kind == BufferedRenderOutput.Kind.Error)
        {
          error = entry.Content;
          return null;
        }
        if (entry.Kind == BufferedRenderOutput.Kind.Text) name.Append(entry.Content);
      }
      return WithoutLineBreaks(name.ToString());
    }

    /// <summary>The text of markup whose line breaks are each a <c>&lt;br&gt;</c>, which has none.</summary>
    internal static string WithoutLineBreaks(string text) => text.Replace("\n", string.Empty);

    /// <summary>
    /// Reports a changer or command in markup that's only rendered for its text,
    /// and returns true: reference's <c>evaluateOnly</c>, in <c>section.ts</c>'s
    /// <c>runExpression</c>.
    /// </summary>
    private bool RefusedInName(bool isChanger)
    {
      if (_context.EvaluatingOnly == null) return false;
      _output.Error($"I can't work out what {_context.EvaluatingOnly} should evaluate to, because it contains a {(isChanger ? "changer" : "command")}.");
      return true;
    }

    private bool RefusedInName(HarloweValue value)
      => (value.Kind == HarloweValueKind.Changer || value.Kind == HarloweValueKind.Command)
        && RefusedInName(value.Kind == HarloweValueKind.Changer);

    /// <summary>
    /// True when rendering <paramref name="text"/>, a link's target, would make
    /// anything but text. Parsing it counts against the render budget.
    /// </summary>
    private bool MakesElements(string text, out bool overBudget)
    {
      overBudget = false;
      text = CharacterReferences.Unescape(text);
      if (text.IndexOf('\n') >= 0) return true;
      if (!MayContainMarkup(text)) return false;
      overBudget = !_context.TrySpendOnSplice(text.Length + MacroContext.NestedRenderOverhead);
      if (overBudget) return false;
      var body = ParseMarkup(text, isLabel: false);
      for (int i = 0; i < body.Children.Count; i++)
        if (!(body.Children[i] is TextNode || body.Children[i] is CommentNode)) return true;
      return false;
    }

    private PassageBody ParseMarkup(string source, bool isLabel)
      => new Parsing.HarloweBodyParser().Parse(new Tokens.HarloweTokenizer(_context.Profile).Tokenize(source, startsMidLine: isLabel), source);

    public void Visit(ParseErrorNode node) => _output.Error(node.Message);

    // A comment renders as nothing — reference's renderer eliminates the
    // commented-out token and emits nothing for htmlComment.
    public void Visit(CommentNode node) { }

    /// <summary>
    /// Render a hook's contents. When the output is a
    /// <see cref="Rendering.RenderTreeBuilder"/>, the contents are bracketed as
    /// a <see cref="Rendering.RenderHookNode"/> — the addressable unit revision
    /// and enchantment macros target. Anonymous hooks still produce a node
    /// (with a null name) so position/string targeting can find them. When the
    /// output is a plain sink (a unit-test buffer, an expression-position
    /// <c>(display:)</c> capture) there is no tree to build into, so the hook
    /// renders flat — exactly the pre-render-tree behaviour.
    ///
    /// <para>Pushes a fresh temp-variable scope for the hook body so authors
    /// who write <c>(set: _x to ...)</c> inside a hook see Harlowe's
    /// documented hook-scoped semantics: a freshly-declared temp variable
    /// dies on hook exit, but <c>(set:)</c> of an outer-scoped temp variable
    /// still updates the outer binding. Matches reference Harlowe
    /// (ts/internaltypes/varscope.ts).</para>
    /// </summary>
    public void Visit(HookNode node)
    {
      bool? collapses = _pendingCollapses;
      _pendingCollapses = null;
      // One after a dialog that's open shows once it's answered.
      if (_context.Dialog != null) return;
      // In printed output inside a span, a hook rendered later keeps its
      // whitespace: reference's collapse() skips text inside <tw-expression>.
      if (collapses == null && _inPrintedOutput) collapses = false;
      if (node.IsHidden)
      {
        PlantHiddenHook(node);
        return;
      }

      // The parser limits nesting within one source, but a recursive display
      // or print multiplies it, so the running total is checked here. Reference
      // has the same guard in renderInto, with this wording.
      if (_context.RenderNesting >= MacroContext.MaxRenderNesting)
      {
        _output.Error(CustomMacroRunner.TooDeepMessage);
        return;
      }
      _context.RenderNesting++;

      var builder = _output as Rendering.RenderTreeBuilder;
      builder?.BeginHook(node.Name, node.Anchor);
      if (builder != null && node.IsContents) ((Rendering.RenderHookNode)builder.CurrentContainer).IsLayer = true;
      // A named hook can be rerun: it keeps itself as written, with the temp
      // variables it's written among, before its own scope is pushed.
      if (builder != null && node.Name != null)
        ((Rendering.RenderHookNode)builder.CurrentContainer).Original = OriginalFor(node.ViewOf ?? node, node.ViewCollapses);
      // After the passage, every hook's render collapses on its own when it ends.
      CollapseUnit unit = null;
      if (builder != null && _context.CollapseEachRender)
        unit = new CollapseUnit { Content = (Rendering.RenderHookNode)builder.CurrentContainer, Collapses = collapses };
      // A hook is its own conditional scope. Reference Harlowe renders each
      // hook in a fresh stack frame whose lastHookShown starts unset, so a
      // conditional inside a hook can neither pair with an (else:) outside it
      // nor leak its show/hide decision back out. Start the hook body with a
      // cleared pairing and restore the outer value on exit.
      var priorConditional = _context.LastConditional;
      bool priorBlocked = _frameBlocked;
      _context.LastConditional = null;
      _frameBlocked = false;
      _pieces.Begin(_context);
      bool priorDecodes = _decodes;
      _decodes = !IsPlainPiece(node.Children);
      using (node.SharesScope ? null : _context.Store.PushTempScope())
      {
        _sentinelUnit = unit;
        if (node.Children != null) RenderChildren(node.Children);
        _sentinelUnit = null;
      }
      _decodes = priorDecodes;
      _pieces.End(_output, _context);
      _frameBlocked = priorBlocked;
      _context.LastConditional = priorConditional;
      NoteEnd(node.Children, builder);
      builder?.EndHook();
      if (unit != null) FinishUnit(unit, builder);
      _context.RenderNesting--;
    }

    /// <summary>
    /// Render an inline-formatted span (<c>''bold''</c> / <c>//italic//</c>) by
    /// bracketing its content in the matching <see cref="StyleSpec"/> flag —
    /// the same style channel <c>(text-style: "bold"/"italic")</c> uses, so the
    /// render tree wraps it in a <see cref="Rendering.RenderStyleNode"/> that
    /// enchant/revision macros can target. Unlike a hook, an inline format span
    /// is not its own temp-variable or conditional scope and never touches
    /// <see cref="MacroContext.LastConditional"/>, matching reference Harlowe
    /// (style markup does not affect <c>lastHookShown</c>).
    /// </summary>
    public void Visit(FormatNode node)
    {
      if (RendersNothing(node.Children)) return;
      _output.PushStyle(StyleFor(node.Format));
      RenderChildren(node.Children);
      _output.PopStyle();
    }

    /// <summary>
    /// True for a span with no content to render, like <c>****</c>. Reference's
    /// <c>renderTag</c> drops the element when its rendered HTML is empty, and
    /// only comments and other empty spans render to nothing at that stage.
    /// An unclosed <c>{=</c> doesn't go through <c>renderTag</c>, so it counts
    /// as content.
    /// </summary>
    private static bool RendersNothing(List<IBodyNode> children)
    {
      if (children == null) return true;
      for (int i = 0; i < children.Count; i++)
      {
        if (children[i] is CommentNode) continue;
        if (children[i] is FormatNode format && RendersNothing(format.Children)) continue;
        if (children[i] is CollapsedNode collapsed && collapsed.UnclosedMarker == null && RendersNothing(collapsed.Children)) continue;
        return false;
      }
      return true;
    }

    /// <summary>
    /// Render a collapsing-whitespace span. On a render tree the span is a
    /// marked hook that <see cref="Rendering.WhitespaceCollapser"/> processes
    /// once the whole passage has run, because a later macro can still target
    /// text inside it. A plain sink has no tree to mark, so the span renders
    /// into a local one, collapses, and replays.
    /// </summary>
    public void Visit(CollapsedNode node)
    {
      _context.UsesCollapsedWhitespace = true;
      if (node.Children == null) return;

      // A span nests like a hook, so it shares the hook nesting limit.
      if (_context.RenderNesting >= MacroContext.MaxRenderNesting)
      {
        _output.Error(CustomMacroRunner.TooDeepMessage);
        return;
      }
      _context.RenderNesting++;

      if (_output is Rendering.RenderTreeBuilder builder)
      {
        builder.BeginSpan();
        _collapseDepth++;
        _nextLevelIsSpan = true;
        // A span written in printed output collapses its own contents, as
        // reference's collapse() stops at the nearer collapsing element.
        bool priorPrinted = _inPrintedOutput;
        _inPrintedOutput = false;
        RenderChildren(node.Children);
        _inPrintedOutput = priorPrinted;
        _collapseDepth--;
        builder.EndWhitespace();
      }
      else
      {
        var local = new Rendering.RenderTreeBuilder();
        local.BeginSpan();
        var inner = new BodyRenderer(local, _registry, _context) { _collapseDepth = 1, _pieces = _pieces, _decodes = _decodes };
        inner.RenderChildren(node.Children);
        local.EndWhitespace();
        Rendering.WhitespaceCollapser.Apply(local.Root);
        Rendering.RenderTreeFlusher.Flush(local.Root, _output);
      }
      _context.RenderNesting--;
    }

    /// <summary>
    /// Prints a verbatim span as written. Inside <c>{…}</c> its whitespace is
    /// kept, as reference's <c>collapse()</c> treats <c>&lt;tw-verbatim&gt;</c>
    /// like printed output.
    /// </summary>
    public void Visit(VerbatimNode node)
    {
      var preserved = BeginPrintedOutput();
      Write(node.Text);
      preserved?.EndWhitespace();
    }

    public void Visit(HorizontalRuleNode node) => _output.Html("<hr>");

    /// <summary>
    /// A list, as reference's renderer writes it: one <c>&lt;ul&gt;</c> or
    /// <c>&lt;ol&gt;</c>, more opened or closed as an item's depth changes, and
    /// each item in an <c>&lt;li&gt;</c>. Every tag is its own
    /// <see cref="IRenderOutput.Html"/> event and they always balance, where
    /// reference closes one level more than it opened. Items have no temp or
    /// conditional scope of their own, so an <c>(if:)</c> in one item pairs
    /// with an <c>(else:)</c> in the next.
    /// </summary>
    public void Visit(ListNode node)
    {
      if (node.Items == null) return;
      string open = node.Ordered ? "<ol>" : "<ul>";
      string close = node.Ordered ? "</ol>" : "</ul>";
      _output.Html(open);
      int depth = 1;
      foreach (var item in node.Items)
      {
        if (item == null) continue;
        int itemDepth = System.Math.Max(1, item.Depth);
        for (; depth < itemDepth; depth++) _output.Html(open);
        for (; depth > itemDepth; depth--) _output.Html(close);
        _output.Html("<li>");
        if (item.Children != null) RenderChildren(item.Children);
        _output.Html("</li>");
      }
      for (; depth > 0; depth--) _output.Html(close);
    }

    /// <summary>
    /// A heading's element around its contents. Like a list's, its tags are
    /// <see cref="IRenderOutput.Html"/> events that always balance, and it has no
    /// scope of its own. One that holds the rest of the page ends where
    /// <see cref="EndHeading"/> says, when a heading in the passage ends it early.
    /// </summary>
    public void Visit(HeadingNode node)
    {
      bool priorEnded = _headingEnded;
      _headingEnded = false;
      _output.Html("<" + HeadingTag(node.Level) + ">");
      if (node.Children != null) RenderChildren(node.Children);
      if (!_headingEnded) _output.Html("</" + HeadingTag(node.Level) + ">");
      _headingEnded = priorEnded;
    }

    // Set once the heading being rendered has ended before its own contents did.
    private bool _headingEnded;

    internal void EndHeading(int level)
    {
      _output.Html("</" + HeadingTag(level) + ">");
      _headingEnded = true;
    }

    private static string HeadingTag(int level) => "h" + System.Math.Min(6, System.Math.Max(1, level));

    /// <summary>The same styling as <c>(align:)</c>, except that justified text fills its container: reference's renderer gives only centred text a width.</summary>
    public void Visit(AlignNode node)
    {
      if (node.Children == null) return;
      // An arrow so far off-centre that its margin rounds to 0 gets no style at all.
      bool styled = Macros.AlignMacro.TryRead(node.Arrow, out var alignment, out var block)
        && !(alignment == TextAlignment.Center && block.MarginLeftPercent == 0);
      if (styled)
        _output.PushStyle(new StyleSpec { Alignment = alignment, AlignBlock = alignment == TextAlignment.Justify ? null : block });
      RenderChildren(node.Children);
      if (styled) _output.PopStyle();
    }

    /// <summary>A layer for the row, and one in it for each column, empty ones included, as reference gives each its element.</summary>
    public void Visit(ColumnsNode node)
    {
      if (node.Columns == null || node.Columns.Count == 0) return;
      double total = 0;
      foreach (var column in node.Columns) total += CountOf('|', column?.Arrow);
      _output.PushStyle(new StyleSpec { ColumnCount = node.Columns.Count });
      foreach (var column in node.Columns)
      {
        string arrow = column?.Arrow ?? string.Empty;
        int left = 0;
        while (left < arrow.Length && arrow[left] == '=') left++;
        int bars = CountOf('|', arrow);
        _output.PushStyle(new StyleSpec { Column = new ColumnSpec(total == 0 ? 0 : bars / total * 100, left, arrow.Length - left - bars) });
        if (column?.Children != null) RenderChildren(column.Children);
        _output.PopStyle();
      }
      _output.PopStyle();
    }

    private static int CountOf(char c, string text)
    {
      int count = 0;
      if (text != null)
        foreach (char t in text) if (t == c) count++;
      return count;
    }

    /// <summary>
    /// The <see cref="Ast.Body.InlineFormat"/> → <see cref="StyleSpec"/> mapping
    /// (the runtime half of the centralized format mapping; the delimiter half
    /// lives in <see cref="Ast.Body.InlineFormats"/>). The throwing default is a
    /// developer invariant guard — a <c>FormatNode</c> only ever carries a value
    /// the tokenizer + parser produced, so an unmapped format means a new markup
    /// type was wired up without a style here, caught loudly by tests rather than
    /// rendering silently unstyled. Not reachable from author input, so it does
    /// not breach the in-prose-error policy.
    /// </summary>
    private static StyleSpec StyleFor(Ast.Body.InlineFormat format)
    {
      var spec = new StyleSpec();
      switch (format)
      {
        case Ast.Body.InlineFormat.Bold: spec.Bold = true; break;
        case Ast.Body.InlineFormat.Italic: spec.Italic = true; break;
        case Ast.Body.InlineFormat.Strike: spec.Strikethrough = true; break;
        // Superscript markup is a semantic primitive (renders <sup>), kept
        // distinct from the (text-style:"superscript") macro's CSS effect —
        // matching reference, which renders ^^ as <sup> but the macro as a span.
        case Ast.Body.InlineFormat.Superscript: spec.Superscript = true; break;
        // Reference documents these as "identical to italics and boldface by
        // default", and a host has no use for a separate semantic flag.
        case Ast.Body.InlineFormat.Emphasis: spec.Italic = true; break;
        case Ast.Body.InlineFormat.Strong: spec.Bold = true; break;
        default:
          throw new System.ArgumentOutOfRangeException(
            nameof(format), format, "no StyleSpec mapping for this InlineFormat");
      }
      return spec;
    }

    /// <summary>
    /// A variable with a hook after it. The pairing gate wants the syntactic
    /// front macro name, which is null for a stored changer, so its hides
    /// preserve the pairing (reference gates on the expression's name).
    /// </summary>
    public void Visit(ChangerChainNode node)
    {
      var result = _evaluator.Evaluate(node.Expression);
      if (result == null) return;
      FinishExpression(result, node.AttachedHook, node.HookGap, FrontMacroName(node.Expression));
    }

    public void Visit(MacroNode node)
    {
      if (MacroNames.IsCustomCall(node.Name))
      {
        var arguments = node.Arguments ?? new List<Ast.Expression.IExpressionNode>();
        FinishExpression(_evaluator.CallCustomMacro(node.Name, arguments), node.AttachedHook, node.HookGap, node.Name);
        return;
      }

      // Pre-check the macro name so an unknown call surfaces as a clean
      // in-prose error rather than the arity / type errors a no-op registry
      // dispatch would otherwise produce. `to`/`into` mutation leakage is
      // no longer a concern here: the parser only emits assignment binary
      // ops at the top of (set:)/(put:) argument positions, so arg evaluation
      // for any other macro can't trigger a hidden assignment.
      if (!_registry.Contains(node.Name))
      {
        _output.Error($"unknown macro '{node.Name}'");
        RenderGapAndHook(node.HookGap, node.AttachedHook);
        return;
      }

      var args = new List<HarloweValue>(node.Arguments != null ? node.Arguments.Count : 0);
      if (node.Arguments != null)
      {
        // Reference's typeChecker runs before any argument executes, so a
        // wrong assignment operator anywhere means nothing assigns.
        var argumentError = _evaluator.ValidateAssignmentOperators(node.Name, node.Arguments)
          ?? _evaluator.EvaluateMacroArguments(node.Name, node.Arguments, args);
        if (argumentError != null)
        {
          _output.Error(argumentError.ErrorMessage);
          RenderGapAndHook(node.HookGap, node.AttachedHook);
          return;
        }
      }

      if (_context.EvaluatingOnly != null && _registry.IsCommand(node.Name))
      {
        RefusedInName(isChanger: false);
        return;
      }

      var result = InvokeBuiltin(node.Name, args);
      // A custom command keeps its changer and saves through its source, and a
      // composed one needs both halves stamped. Other changers here are used
      // and dropped, so they skip the cost of building one.
      if (result != null && result.Kind == HarloweValueKind.Changer
          && (result.AsChanger.HasOutputPatch || PlusFollows()))
        ExpressionEvaluator.StampChangerSource(result, _registry.RegisteredName(node.Name), args);
      FinishExpression(result, node.AttachedHook, node.HookGap, node.Name);
    }

    private bool PlusFollows()
    {
      if (_siblings == null) return false;
      int next = NextContent(_siblingIndex);
      return next < _siblings.Count && IsPlus(_siblings[next]);
    }

    /// <summary>
    /// Runs a built-in macro. It sees this renderer's output, so a command like
    /// <c>(display:)</c> renders structured content straight into the page. The
    /// sink is cleared afterwards so argument evaluation, which has no renderer
    /// around it, takes the buffered path. Whatever a macro writes here keeps
    /// its whitespace inside <c>{…}</c>, like reference's
    /// <c>&lt;tw-expression&gt;</c> content.
    /// </summary>
    private HarloweValue InvokeBuiltin(string name, List<HarloweValue> args)
    {
      var priorOutput = _context.Output;
      bool priorInside = _context.RendersInsideCollapse, priorPrinted = _context.RendersInPrintedOutput;
      _context.Output = _output;
      // A passage (display:) shows here is written here, inside any span.
      _context.RendersInsideCollapse = InsideCollapse;
      _context.RendersInPrintedOutput = PrintsKeepWhitespace;
      var preserved = BeginPrintedOutput();
      try { return _registry.Invoke(name, args, _context); }
      finally
      {
        preserved?.EndWhitespace();
        _context.Output = priorOutput;
        _context.RendersInsideCollapse = priorInside;
        _context.RendersInPrintedOutput = priorPrinted;
      }
    }

    /// <summary>
    /// What an expression's result does in prose, following reference's
    /// <c>runExpression</c>. A changer takes the hook and removes the whitespace
    /// before it. An error replaces the expression and a boolean shows or hides
    /// the hook, and both leave that whitespace. Other values print in place,
    /// with the whitespace and hook after them as ordinary content.
    ///
    /// <para>The conditional pairing (<see cref="MacroContext.LastConditional"/>,
    /// reference's <c>lastHookShown</c>) changes only when an attached expression
    /// shows or hides a hook, so an intervening <c>(set:)</c> or prose leaves an
    /// <c>(if:)</c>…<c>(else:)</c> pair intact.</para>
    /// </summary>
    private void FinishExpression(HarloweValue result, HookNode hook, string gap, string macroName)
    {
      if (result != null && result.IsError)
      {
        _output.Error(result.ErrorMessage);
        RenderGapAndHook(gap, hook);
        return;
      }

      // (goto:) and any macro that triggered a navigation aborts now.
      if (_context.RenderBlocked) return;

      if (result != null && RefusedInName(result)) return;

      if (result != null && result.Kind == HarloweValueKind.Changer)
      {
        if (hook != null) ApplyChangerHook(result.AsChanger, hook, macroName);
        else FollowChanger(result.AsChanger, macroName);
        return;
      }

      if (result != null && result.Kind == HarloweValueKind.Bool)
      {
        if (hook == null)
        {
          PlanBooleanHook(result.AsBool);
          return;
        }
        if (!string.IsNullOrEmpty(gap)) _output.Text(gap);
        ApplyBoolean(result.AsBool, hook);
        return;
      }

      if (result != null)
      {
        var printed = BeginPrintedOutput();
        bool priorPrinted = _inPrintedOutput;
        if (printed != null) _inPrintedOutput = true;
        EmitMacroResult(result);
        _inPrintedOutput = priorPrinted;
        printed?.EndWhitespace();
      }
      RenderGapAndHook(gap, hook);
    }

    /// <summary>
    /// The changer as it runs here (<see cref="Changer.ForRun"/>), its (for:)
    /// loops picking their values and the changers after a failing one left
    /// out, so every part of the renderer sees what ran. A (for:) first in it
    /// that failed shows its error here, where the changer is.
    /// </summary>
    private Changer ForRun(Changer changer)
    {
      var run = changer.ForRun(_context, out string error);
      if (error != null) _output.Error(error);
      return run;
    }

    /// <summary>
    /// Apply a changer to its hook and record the show/hide outcome.
    /// <paramref name="macroName"/> is the applying expression's front macro
    /// name, or null when it has none (a stored changer in a variable).
    /// </summary>
    private void ApplyChangerHook(Changer changer, IBodyNode hook, string macroName)
    {
      // In content a revision has emptied out of its target, reference's
      // changer can't find its hook any more, which still renders on its own.
      if (WritesIntoCutContent)
      {
        hook.Accept(this);
        return;
      }
      var run = ForRun(changer);

      // The command (output:) makes keeps the changer as written, to run it
      // each time the command runs, as reference's CustomCommand does.
      if (run.HasOutputPatch)
      {
        CaptureOutput(changer, hook);
        return;
      }
      changer = run;

      // (hook:) names the hook, on a copy, since the AST is shared, and before
      // any path looks at it, so a hidden or timed hook takes the name too.
      string hookName = changer.NameFor((hook as HookNode)?.IsHidden == true);
      if (hookName != null && hook is HookNode named)
      {
        hook = new HookNode
        {
          Name = hookName,
          Anchor = named.Anchor == HookAnchor.None ? HookAnchor.Left : named.Anchor,
          IsHidden = named.IsHidden,
          UnclosedMarker = named.UnclosedMarker,
          Source = named.Source,
          Children = named.Children,
        };
      }

      if (changer.AwaitsError && hook is HookNode waiting)
      {
        PlantErrorHook(changer, waiting, ViewChildren(changer, waiting.Children, waiting.Source, later: true));
        return;
      }
      var live = changer.Live;
      if (live != null)
      {
        PlantLiveHook(changer, hook as HookNode, live);
        // Reference's live descriptor is disabled, which only a conditional's
        // own name lets reach the (else:) pairing.
        UpdateConditionalPairing(macroName, false);
        return;
      }

      if (hook is HookNode written && written.IsHidden)
      {
        ApplyToHiddenHook(changer, written, macroName);
        return;
      }

      // Captured now: a click's deferred render runs after this renderer has
      // left the {…} span the macro was written in.
      bool insideCollapse = CollapsesWhenRendered(changer);
      var shownHook = ViewFor(changer, hook, later: RendersLater(changer));
      var own = OwnHookFor(changer, ref shownHook);
      bool shown = changer.ApplyToHook(_output, target => RenderHookInto(shownHook, target, insideCollapse), _context, own);
      // Hidden, it keeps its own contents: reference stores the source without
      // (verbatim:), so a later (show:) renders it as usual.
      if (!shown) PlantHiddenHook(hook, collapses: changer.Collapses, empty: changer.LoopsOverNothing);
      UpdateConditionalPairing(macroName, shown && Shows(changer));
    }

    /// <summary>Whether a changer shows its hook, as an <c>(else:)</c> after it sees it: one waiting for a click hasn't shown, and a link has.</summary>
    private static bool Shows(Changer changer) => changer.IsEnabled && !changer.AwaitsEvent;

    /// <summary>
    /// For a changer that doesn't simply render the hook where it's written,
    /// the hook's own element, and its contents in place of the whole
    /// <paramref name="hook"/>. Null for any other.
    /// </summary>
    private OwnHook OwnHookFor(Changer changer, ref IBodyNode hook)
    {
      if (!(hook is HookNode whole) || !(_output is Rendering.RenderTreeBuilder) || !changer.NeedsOwnHook) return null;
      // It comes after a leading expression, as the hook does in RenderHookInto.
      if (_plantBeforeHook != null) PlantEnd(_plantBeforeHook);
      _plantBeforeHook = null;
      hook = new HookNode { Source = whole.Source, Children = whole.Children, UnclosedMarker = whole.UnclosedMarker, IsContents = true, SharesScope = changer.OpensScope };
      if (whole.Name == null && changer.HookName == null) return new OwnHook(null, whole.Anchor, null, null);
      var written = whole.ViewOf ?? whole;
      // Waiting for a click is being hidden, in reference as here, unless there's a link to show.
      bool waits = changer.HasInteraction && !changer.HasLinkInteraction && !changer.LoopsOverNothing;
      return new OwnHook(whole.Name, whole.Anchor, OriginalFor(written, whole.ViewCollapses), waits ? HiddenContentFor(written, null, changer.Collapses) : null)
      {
        HiddenOnceUsed = changer.HasLinkInteraction && (!changer.IsEnabled || changer.AwaitsEvent) ? HiddenContentFor(written, null, changer.Collapses) : null
      };
    }

    /// <summary>
    /// The hook as <paramref name="changer"/> renders it, which differs only
    /// with <c>(verbatim:)</c> or <c>(collapse:)</c> in it. See <see cref="ViewChildren"/>.
    /// </summary>
    private static IBodyNode ViewFor(Changer changer, IBodyNode hook, bool later)
    {
      if (!(hook is HookNode written)) return hook;
      var children = ViewChildren(changer, written.Children, written.Source, later);
      if (ReferenceEquals(children, written.Children)) return hook;
      return new HookNode
      {
        Name = written.Name,
        Anchor = written.Anchor,
        IsHidden = written.IsHidden,
        UnclosedMarker = written.UnclosedMarker,
        Source = written.Source,
        Children = children,
        ViewOf = written.ViewOf ?? written,
        ViewCollapses = changer.Collapses && !later,
      };
    }

    /// <summary>
    /// What a hook's contents become under <paramref name="changer"/>: with
    /// <c>(verbatim:)</c>, its <paramref name="source"/> as plain text, as
    /// reference's <c>verbatim()</c> makes text nodes of it; with
    /// <c>(collapse:)</c>, the contents in a span that collapses as <c>{…}</c>
    /// does; with both, the source collapsed. The same list otherwise. A null
    /// <paramref name="source"/> (an unclosed <c>[=</c> hook) prints the children
    /// back as markup. Every render path copies a hook's children, so live,
    /// clicked and revealed renders all see the same contents.
    ///
    /// <para>A hook that renders <paramref name="later"/>, after a click or a
    /// delay, doesn't collapse by its own <c>(collapse:)</c>: reference sets
    /// <c>[collapsing=true]</c> on the hook and collapses only at the end of the
    /// passage's render, and a later render looks at the hook's parents alone,
    /// so 3.3.9 shows <c>(collapse:) + (link: "go")[a   b]</c> as <c>a   b</c>
    /// once clicked.</para>
    /// </summary>
    private static List<IBodyNode> ViewChildren(Changer changer, List<IBodyNode> children, string source, bool later = false)
    {
      if (changer == null) return children;
      bool verbatim = changer.IsVerbatim, collapses = changer.Collapses && !later;
      if (!verbatim && !collapses) return WithContent(changer, children);
      var view = children;
      if (verbatim)
      {
        string text = source ?? new Twee.MarkupPrinter().Print(new PassageBody { Children = children ?? new List<IBodyNode>() });
        view = text.Length == 0 ? new List<IBodyNode>() : new List<IBodyNode> { new TextNode { Content = text, Verbatim = true } };
      }
      view = WithContent(changer, view);
      if (collapses) view = new List<IBodyNode> { new CollapsedNode { Children = view } };
      return view;
    }

    /// <summary>
    /// <paramref name="children"/> with what the changer's <c>(append-with:)</c>
    /// and its kin add around them, or put in their place. The same list with none.
    /// </summary>
    private static List<IBodyNode> WithContent(Changer changer, List<IBodyNode> children)
    {
      var content = changer.Content;
      if (content.Count == 0) return children;
      bool verbatim = changer.IsVerbatim;
      var whole = new List<IBodyNode>(children ?? new List<IBodyNode>());
      for (int i = 0; i < content.Count; i++)
      {
        var added = verbatim ? (IBodyNode)new TextNode { Content = content[i].Source, Verbatim = true } : new AddedContent(content[i]);
        if (content[i].Mode == RevisionMode.Replace) whole.Clear();
        whole.Insert(content[i].Mode == RevisionMode.Prepend ? 0 : whole.Count, added);
      }
      return whole;
    }

    /// <summary>What an <c>(append-with:)</c> or its kin adds, among the nodes of the hook it joins. It can add itself again, so it counts as a nested render.</summary>
    private sealed class AddedContent : IBodyNode
    {
      private readonly ContentPatch _content;

      public AddedContent(ContentPatch content) { _content = content; }

      public void Accept(IBodyVisitor visitor)
      {
        if (visitor is BodyRenderer renderer) renderer.RenderAdded(_content);
        else for (int i = 0; i < _content.Children.Count; i++) _content.Children[i].Accept(visitor);
      }
    }

    private void RenderAdded(ContentPatch content)
    {
      var refusal = _context.EnterNestedRender(content.Source.Length);
      if (refusal != NestedRenderRefusal.None)
      {
        _output.Error(refusal == NestedRenderRefusal.TooDeep ? CustomMacroRunner.TooDeepMessage : "Printing stopped: " + MacroContext.OverBudgetMessage);
        return;
      }
      RenderChildren(content.Children);
      _context.ExitNestedRender();
    }

    /// <summary>
    /// True when this renderer writes directly into content that a revision
    /// has taken off its target, so a changer here has lost its hook. See
    /// <see cref="Rendering.RenderTreeBuilder.WritesIntoCutContent"/>.
    /// </summary>
    private bool WritesIntoCutContent => _output is Rendering.RenderTreeBuilder builder && builder.WritesIntoCutContent();

    /// <summary>
    /// A changer attached to a hook written hidden, measured on 3.3.9. The hook
    /// stays hidden, and an <c>(else:)</c> still pairs with the changer's own
    /// condition. Styles, revisions and <c>(for:)</c> don't apply when it's
    /// shown. A <c>(link:)</c> shows its label once the hook is revealed. A
    /// <c>(click:)</c> on another hook is armed now, and fills this one, or
    /// shows the label of a link it's composed with.
    /// </summary>
    private void ApplyToHiddenHook(Changer changer, HookNode hook, string macroName)
    {
      UpdateConditionalPairing(macroName, Shows(changer));

      var revealed = changer.HasLinkInteraction ? changer : null;
      if (!changer.AwaitsEvent || !(_output is Rendering.RenderTreeBuilder builder))
      {
        PlantHiddenHook(hook, revealed, collapses: changer.Collapses);
        return;
      }

      bool insideCollapse = CollapsesWhenRendered(changer);
      var body = new HookNode { Children = ViewChildren(changer, hook.Children, hook.Source, later: true), SharesScope = changer.OpensScope };
      builder.BeginHook(hook.Name, hook.Anchor, HiddenContentFor(hook, revealed, changer.Collapses));
      if (hook.Name != null) ((Rendering.RenderHookNode)builder.CurrentContainer).Original = OriginalFor(hook, changer.Collapses);
      var own = new OwnHook((Rendering.RenderHookNode)builder.CurrentContainer) { HoldsLinkBack = true };
      changer.ApplyToHook(_output, target => RenderHookInto(body, target, insideCollapse), _context, own);
      builder.EndHook();
    }

    /// <summary>
    /// A named hook that's hidden stays on the page, empty, so a later
    /// <c>(replace:)</c> can fill it and <c>(show:)</c> can reveal it, as
    /// reference keeps the hidden <c>&lt;tw-hook&gt;</c> in the DOM.
    /// <paramref name="shownThrough"/> is a changer to apply when it's revealed.
    /// An <paramref name="empty"/> one, whose loop has no values, isn't hidden: a
    /// <c>(show:)</c> does nothing and a <c>(rerun:)</c> fills it.
    /// </summary>
    private void PlantHiddenHook(IBodyNode hook, Changer shownThrough = null, bool collapses = false, bool empty = false)
    {
      if (!(hook is HookNode named) || named.Name == null) return;
      if (!(_output is Rendering.RenderTreeBuilder builder)) return;
      var hidden = empty ? null : HiddenContentFor(named, shownThrough, collapses);
      builder.BeginHook(named.Name, named.Anchor, hidden);
      // A rerun renders it as its reveal does: 3.3.9 shows a hook a (link:) hid
      // as the link again when it's rerun.
      ((Rendering.RenderHookNode)builder.CurrentContainer).Original = shownThrough != null ? hidden : OriginalFor(named, collapses);
      builder.EndHook();
    }

    /// <summary>
    /// A hook with <c>(live:)</c>, <c>(after:)</c>, <c>(event:)</c> or <c>(more:)</c> attached. It's planted
    /// empty and hidden, so <c>(show:)</c> and revisions can still reach it,
    /// and registered for <see cref="StorySession.Tick(double)"/> to render when its
    /// time comes or its condition is true, with the temp variables in view here and the rest of the
    /// changer. A live hook in a custom macro's body never renders, as
    /// reference's <c>inDOM</c> check stops one whose section isn't on the page.
    /// </summary>
    private void PlantLiveHook(Changer changer, HookNode hook, LiveSpec live)
    {
      var node = PlantWaiting(changer, hook);
      if (node == null || _context.CurrentCustomMacro != null) return;
      if (_context.LiveHooks.Count >= MacroContext.MaxLiveHooks)
      {
        _output.Error($"There are too many (live:), (after:) and (event:) hooks running on this passage. Only {MacroContext.MaxLiveHooks} can run at once.");
        return;
      }

      var scopes = _context.Store.CaptureScopeChain();
      var context = _context;
      _context.LiveHooks.Add(new LiveHook
      {
        Node = node,
        Delay = live.Delay,
        Remaining = live.Delay,
        After = live.After,
        Skip = live.Skip,
        Check = live.IsEvent ? () => IsDue(live.When, scopes, context) : (System.Func<HarloweValue>)null,
        Render = RenderLater(changer, ViewChildren(changer, hook.Children, hook.Source, later: true), node, scopes, passesReplace: true),
      });
    }

    /// <summary>
    /// A hook with <c>(after-error:)</c> attached. It's planted as a timed hook
    /// is, and shows when the next error does (<see cref="MacroContext.ShowErrorHooks"/>).
    /// </summary>
    private void PlantErrorHook(Changer changer, HookNode hook, List<IBodyNode> contents)
    {
      var node = PlantWaiting(changer, hook);
      if (node == null || _context.CurrentCustomMacro != null || _context.LiveRoot == null) return;
      _context.ErrorHooks.Add(new LiveHook { Node = node, Render = RenderLater(changer, contents, node, _context.Store.CaptureScopeChain(), passesReplace: false) });
      _context.LiveRoot.ErrorShown = _context.ShowErrorHooks;
    }

    /// <summary>Puts <paramref name="hook"/> on the page empty and hidden, for a timed or error hook. Null without a page.</summary>
    private Rendering.RenderHookNode PlantWaiting(Changer changer, HookNode hook)
    {
      if (hook == null || !(_output is Rendering.RenderTreeBuilder builder)) return null;
      builder.BeginHook(hook.Name, hook.Anchor, HiddenContentFor(hook, null, changer.Collapses));
      var node = (Rendering.RenderHookNode)builder.CurrentContainer;
      builder.EndHook();
      return node;
    }

    /// <summary>What renders <paramref name="contents"/> into the planted <paramref name="node"/> once it's due, in <paramref name="scopes"/>.</summary>
    private System.Action<Rendering.RenderHookNode, Rendering.RenderRoot> RenderLater(Changer changer, List<IBodyNode> contents, Rendering.RenderHookNode node, object scopes, bool passesReplace)
    {
      var body = new HookNode { Children = contents, SharesScope = true };
      var registry = _registry;
      var context = _context;
      return (target, root) =>
        {
          var roots = new List<Rendering.RenderNode> { root };
          bool insideCollapse = Rendering.RenderNodes.IsInsideCollapse(roots, target, out var owner);
          var into = new Rendering.RenderTreeBuilder(target, owner ?? root);
          var renderer = new BodyRenderer(into, registry, context) { _collapseDepth = insideCollapse ? 1 : 0 };
          var priorOutput = context.Output;
          context.Output = into;
          try
          {
            using (context.Store.EnterScopeChain(scopes, newScope: false))
              changer.ApplyLive(node, root, into, output => renderer.RenderHookInto(body, output, insideCollapse), context, passesReplace);
          }
          finally
          {
            context.Output = priorOutput;
            into.FinishBase();
          }
        };
    }

    /// <summary>
    /// Whether an <c>(event:)</c> hook's condition is true now, with the temp
    /// variables in <paramref name="scopes"/>, or an error. Without
    /// <paramref name="when"/> it's a <c>(more:)</c>, which asks whether the
    /// passage has no exits left.
    /// </summary>
    private static HarloweValue IsDue(LambdaValue when, object scopes, MacroContext context)
    {
      if (when == null)
      {
        var exits = Exits.Read(context);
        return exits.IsError ? exits : HarloweValue.OfBool(exits.AsNumber == 0);
      }
      var priorOutput = context.Output;
      var priorConditional = context.LastConditional;
      context.Output = null;
      try
      {
        using (context.Store.EnterScopeChain(scopes))
          return LambdaInvoker.EvalWhen(when, context);
      }
      finally
      {
        context.Output = priorOutput;
        context.LastConditional = priorConditional;
      }
    }

    /// <summary>
    /// What a hidden hook renders when it's shown: its contents, in the temp
    /// variables in view here, as reference stores <c>tempVariables</c> on the
    /// element. The contents go in an anonymous hook, so the hook's name isn't
    /// on the page twice.
    /// </summary>
    private Rendering.HiddenHookContent HiddenContentFor(HookNode hook, Changer shownThrough, bool collapses = false)
    {
      var scopes = _context.Store.CaptureScopeChain();
      var registry = _registry;
      var context = _context;
      var body = new HookNode { Children = ViewChildren(shownThrough, hook.Children, hook.Source, later: true), SharesScope = shownThrough != null && shownThrough.OpensScope };
      // Revealed while the passage renders, a hook a (collapse:) hid collapses,
      // as reference's collapse() at the passage's end finds it; a (verbatim:) or
      // (collapse:) on the (show:) asks for the same. A link shows it later.
      void RenderView(IRenderOutput target, bool insideCollapse, bool verbatim, bool collapse)
      {
        var renderer = new BodyRenderer(target, registry, context) { _collapseDepth = insideCollapse ? 1 : 0 };
        var children = hook.Children ?? new List<IBodyNode>();
        if (verbatim)
        {
          // An unclosed [= hook has no source of its own, so its children are printed back.
          string text = hook.Source ?? new Twee.MarkupPrinter().Print(new PassageBody { Children = children });
          children = text.Length == 0 ? new List<IBodyNode>() : new List<IBodyNode> { new TextNode { Content = text, Verbatim = true } };
        }
        // A link's own contents run where the hook is written.
        using (context.Store.EnterScopeChain(scopes, newScope: shownThrough == null))
        {
          if (shownThrough != null)
          {
            var later = verbatim ? new HookNode { Children = children, SharesScope = body.SharesScope } : body;
            // A link goes in the hook itself, as it does when the hook isn't hidden.
            var into = (target as Rendering.RenderTreeBuilder)?.CurrentContainer as Rendering.RenderHookNode;
            if (into != null && shownThrough.NeedsOwnHook) shownThrough.ApplyToHook(target, inner => renderer.RenderHookInto(later, inner, insideCollapse), context, new OwnHook(into));
            else shownThrough.Apply(target, inner => renderer.RenderHookInto(later, inner, insideCollapse), context);
            return;
          }
          if ((collapse || collapses) && !context.CollapseEachRender)
            children = new List<IBodyNode> { new CollapsedNode { Children = children } };
          renderer.RenderHookInto(new HookNode { Children = children }, target, insideCollapse);
        }
      }
      return new Rendering.HiddenHookContent
      {
        Cost = ContentCost(hook.Children),
        Render = (target, insideCollapse) => RenderView(target, insideCollapse, false, false),
        RenderView = RenderView,
      };
    }

    /// <summary>
    /// What <c>(rerun:)</c> renders into a named hook: <paramref name="written"/>'s
    /// contents, in the temp scope chain here, before the hook's own scope is
    /// pushed, as reference keeps the scope the hook is written in. The scopes
    /// are live, so a later <c>(set:)</c> of a temp variable shows, as measured. A
    /// hook that <paramref name="collapses"/> collapses when it reruns while the
    /// passage renders, as 3.3.9 shows <c>(collapse:)|a&gt;[ $x   y ]</c> rerun as
    /// <c>2 y</c>.
    /// </summary>
    private Rendering.HiddenHookContent OriginalFor(HookNode written, bool collapses)
    {
      var scopes = _context.Store.CaptureScopeChain();
      var registry = _registry;
      var context = _context;
      var children = written.Children ?? new List<IBodyNode>();
      // A (verbatim:) or (collapse:) on the (rerun:) asks for the same views a
      // reveal gives, as reference passes the command's descriptor to both.
      void RenderView(IRenderOutput target, bool insideCollapse, bool verbatim, bool collapse)
      {
        var renderer = new BodyRenderer(target, registry, context) { _collapseDepth = insideCollapse ? 1 : 0 };
        var view = children;
        if (verbatim)
        {
          string text = written.Source ?? new Twee.MarkupPrinter().Print(new PassageBody { Children = children });
          view = text.Length == 0 ? new List<IBodyNode>() : new List<IBodyNode> { new TextNode { Content = text, Verbatim = true } };
        }
        if ((collapse || collapses) && !context.CollapseEachRender)
          view = new List<IBodyNode> { new CollapsedNode { Children = view } };
        using (context.Store.EnterScopeChain(scopes))
          renderer.RenderHookInto(new HookNode { Children = view }, target, insideCollapse);
      }
      return new Rendering.HiddenHookContent
      {
        CostOf = () => ContentCost(children),
        Render = (target, insideCollapse) => RenderView(target, insideCollapse, false, false),
        RenderView = RenderView,
      };
    }

    /// <summary>A rough measure of a hook's size: its nodes and text. Bounded by the parser's nesting limit.</summary>
    private static int ContentCost(List<IBodyNode> nodes)
    {
      if (nodes == null) return 0;
      long cost = nodes.Count;
      for (int i = 0; i < nodes.Count && cost < int.MaxValue; i++)
      {
        switch (nodes[i])
        {
          case TextNode text: cost += text.Content?.Length ?? 0; break;
          case HookNode hook: cost += ContentCost(hook.Children); break;
          case FormatNode format: cost += ContentCost(format.Children); break;
          case CollapsedNode collapsed: cost += ContentCost(collapsed.Children); break;
          case ListNode list when list.Items != null:
            for (int k = 0; k < list.Items.Count && cost < int.MaxValue; k++)
              cost += 1 + ContentCost(list.Items[k]?.Children);
            break;
          case RestOfPageNode rest:
            for (int k = rest.From; k < rest.Parts.Count && cost < int.MaxValue; k++)
              cost += ContentCost(rest.Parts[k].Nodes);
            break;
          case HeadingNode heading: cost += ContentCost(heading.Children); break;
          case AlignNode align: cost += ContentCost(align.Children); break;
          case ColumnsNode row when row.Columns != null:
            for (int k = 0; k < row.Columns.Count && cost < int.MaxValue; k++)
              cost += 1 + ContentCost(row.Columns[k]?.Children);
            break;
          case MacroNode macro when macro.AttachedHook != null: cost += ContentCost(macro.AttachedHook.Children); break;
          case ChangerChainNode chain when chain.AttachedHook != null: cost += ContentCost(chain.AttachedHook.Children); break;
        }
      }
      return (int)System.Math.Min(cost, int.MaxValue);
    }

    /// <summary>
    /// The hook attached to <c>(output:)</c>: it doesn't render, and becomes the
    /// running custom macro's result, a command holding the hook, its changer
    /// and the temp variables in view. With no macro running, reference
    /// suppresses the hook and blocks the rest of this frame's code, with no error.
    /// </summary>
    private void CaptureOutput(Changer changer, IBodyNode hook)
    {
      var frame = _context.CurrentCustomMacro;
      if (frame == null)
      {
        _frameBlocked = true;
        return;
      }
      var children = hook is HookNode hookNode ? hookNode.Children : new List<IBodyNode> { hook };
      // The hook as written, so a (verbatim:) on the command shows its own text.
      string source = (hook as HookNode)?.Source;
      frame.Output = HarloweValue.OfCommand(CommandValue.ForHook(
        changer, new CodeHookValue(source == null ? null : "[" + source + "]", children ?? new List<IBodyNode>()), _context.Store.CaptureTemps()));
      frame.Done = true;
    }

    /// <summary>
    /// Runs a command that has reached prose. <c>(output-data:)</c> and
    /// <c>(error:)</c> hand their value to the running custom macro, which stops
    /// its body. A custom command renders its hook through its changer, with the
    /// temp variables it captured added to the ones in view here.
    /// <paramref name="attached"/> is a changer written just before the command.
    /// The two are one composition, and it comes after the command's own, so
    /// its styles win: <c>(text-colour: red)($m:)</c> is red whatever colour
    /// the macro's <c>(output:)</c> hook has.
    /// </summary>
    private void RunCommand(CommandValue command, Changer attached = null)
    {
      if (command.Kind == CommandKind.Link)
      {
        Visit(command.Link);
        return;
      }
      if (command.Kind == CommandKind.Builtin)
      {
        RunBuiltin(command.BuiltinName, command.Arguments);
        return;
      }

      if (command.Kind != CommandKind.Hook)
      {
        var frame = _context.CurrentCustomMacro;
        if (frame == null)
        {
          string name = command.Kind == CommandKind.OutputData ? "output-data" : "error";
          _output.Error($"({name}:) should only be used inside a code hook passed to (macro:).");
          return;
        }
        frame.Output = command.Kind == CommandKind.OutputData
          ? command.Data
          : HarloweValue.OfError(command.Data.AsString);
        frame.Done = true;
        return;
      }

      // (output:) takes the command's hook as its own result. Reference's capture
      // reads only the hook, so the temps come from where (output:) is running.
      if (attached != null && attached.HasOutputPatch)
      {
        CaptureOutput(attached, new HookNode { Children = command.Hook.ChildrenFor(_context.Profile), Source = command.Hook.InnerSource });
        return;
      }

      // A command can print itself more than once, so without this charge its
      // renders would double at every level of nesting.
      var refusal = _context.EnterCustomMacro(command.Hook.Source.Length);
      if (refusal != NestedRenderRefusal.None)
      {
        _output.Error(refusal == NestedRenderRefusal.TooDeep
          ? CustomMacroRunner.TooDeepMessage
          : "Printing stopped: " + MacroContext.OverBudgetMessage);
        return;
      }
      try
      {
        if (attached != null && !attached.CanCompose(command.Changer))
        {
          _output.Error(Changer.TooManyPatchesMessage);
          return;
        }
        using (_context.Store.PushCapturedTemps(command.Temps))
        {
          // The command's own changer runs each time the command does, with
          // the temp variables it captured in view, and its first changer's
          // error takes the command's place, as in reference's runCommand.
          // An attached changer has run already.
          var own = command.Changer.ForRun(_context, out string error);
          if (error != null)
          {
            _output.Error(error);
            return;
          }
          // 3.3.9 runs an attached changer on a descriptor the command's own has
          // already been run on (TwineScript_Attach in the build's
          // datatypes/customcommand). 4.0's runCommand has them the other way
          // round, with no word of why, so 3.3.9's order holds under every profile.
          var changer = attached != null ? own.Compose(attached.LoopingOverTemps(command.Temps)) : own;
          if (changer.Live != null)
          {
            // Reference's refusal, as for a built-in command, and the
            // command doesn't run.
            _output.Error("I currently can't attach (live:) or (event:) macros to commands - only hooks.");
            return;
          }
          bool insideCollapse = CollapsesWhenRendered(changer);
          var hook = new HookNode { Children = ViewChildren(changer, command.Hook.ChildrenFor(_context.Profile), command.Hook.Source, later: RendersLater(changer)) };
          changer.Apply(_output, target => RenderHookInto(hook, target, insideCollapse), _context);
        }
      }
      finally
      {
        _context.ExitCustomMacro();
      }
    }

    /// <summary>Renders a dialog's message, a string of markup or a code hook, in a scope of its own.</summary>
    internal static void RenderMessage(HarloweValue message, Rendering.RenderTreeBuilder builder, MacroContext context, bool isVerbatim)
    {
      if (isVerbatim)
      {
        builder.Text(message.Kind == HarloweValueKind.String ? message.AsString : message.AsCodeHook.InnerSource);
        return;
      }
      var renderer = new BodyRenderer(builder, (MacroRegistry)context.Invoker, context, false);
      if (message.Kind == HarloweValueKind.String) renderer.RenderPrintedMarkup(message.AsString);
      else renderer.RenderCodeHook(message.AsCodeHook);
    }

    /// <summary>Renders a printed code hook's contents, in its own scope, under the limits on nested renders.</summary>
    private void RenderCodeHook(CodeHookValue hook)
    {
      var refusal = _context.EnterNestedRender(hook.Source.Length);
      if (refusal != NestedRenderRefusal.None)
      {
        _output.Error(refusal == NestedRenderRefusal.TooDeep
          ? CustomMacroRunner.TooDeepMessage
          : "Printing stopped: " + MacroContext.OverBudgetMessage);
        return;
      }

      var priorConditional = _context.LastConditional;
      _context.LastConditional = null;
      try
      {
        using (_context.Store.PushTempScope())
          // Printed markup is where the print is written, so inside a span, or a
          // collapsing command's own output, a hook in it collapses where it lands.
          new BodyRenderer(_output, _registry, _context, InsideCollapse, PrintsKeepWhitespace).Render(new PassageBody { Children = hook.ChildrenFor(_context.Profile) });
      }
      finally
      {
        _context.LastConditional = priorConditional;
        _context.ExitNestedRender();
      }
    }

    /// <summary>
    /// Record a changer-attached hook's show/hide outcome on
    /// <see cref="MacroContext.LastConditional"/> — reference <c>section.ts</c>'s
    /// <c>lastHookShown</c> rules: a <em>shown</em> hook sets it true (any
    /// attached expression, not just conditionals); a <em>hidden</em> hook sets
    /// it false only when the applying expression's front macro name is
    /// <c>if</c>/<c>unless</c>/<c>else</c>. Reference gates the false-write on
    /// its name whitelist with <c>elseif</c> excluded ("(else-if:) must be
    /// special-cased, so that it doesn't affect lastHookShown, instead
    /// preserving the value of the original (if:)"), so hides from an
    /// <c>(else-if:)</c>, from a stored changer in a variable, or from a
    /// composition fronted by a non-conditional all preserve the prior value.
    /// </summary>
    private void UpdateConditionalPairing(string macroName, bool shown)
    {
      if (shown)
      {
        _context.LastConditional = true;
        return;
      }
      if (macroName == null) return;
      string name = MacroNames.Normalize(macroName);
      if (name == "if" || name == "unless" || name == "else" || name == "testfalse")
        _context.LastConditional = false;
    }

    /// <summary>The front macro name of a changer-chain expression — the leftmost <see cref="Ast.Expression.MacroCallNode"/> of a <c>+</c> chain; null for a variable reference, matching reference's expression-name gate.</summary>
    private static string FrontMacroName(Ast.Expression.IExpressionNode expr)
    {
      while (expr is Ast.Expression.BinaryOpNode b) expr = b.Left;
      return (expr as Ast.Expression.MacroCallNode)?.Name;
    }

    /// <summary>The reference error for a changer used bare in prose (<c>section.ts</c>: "The (X:) changer should be stored in a variable or attached to a hook."). A stored changer with no creation source gets the generic form.</summary>
    private static string UnattachedChangerError(string name)
    {
      return name != null
        ? $"The ({name}:) changer should be stored in a variable or attached to a hook."
        : "This changer should be stored in a variable or attached to a hook.";
    }

    /// <summary>
    /// Render <paramref name="hook"/> into <paramref name="target"/>. When the
    /// target is this renderer's own output, reuse this renderer; otherwise
    /// spin up a sub-renderer sharing the registry and context. The latter is
    /// how a revision changer renders its hook into each target's placeholder,
    /// and a click its deferred hook. The whitespace layer and the hook's own
    /// node it opens there count as that builder's layers.
    ///
    /// <para>Whitespace follows where the hook was <em>written</em>, wherever
    /// it lands (reference's "lexical rather than dynamic position"). A hook
    /// written inside <c>{…}</c> collapses even when rendered outside it, and
    /// one written outside keeps its whitespace when rendered into a span.</para>
    /// </summary>
    private void RenderHookInto(IBodyNode hook, IRenderOutput target, bool insideCollapse)
    {
      if (hook == null) return;
      if (ReferenceEquals(target, _output))
      {
        // An attached hook renders in place, as reference's own element after
        // its expression's, so a leading expression's first node ends here.
        if (_plantBeforeHook != null) PlantEnd(_plantBeforeHook);
        _plantBeforeHook = null;
        _pendingCollapses = insideCollapse;
        hook.Accept(this);
        _pendingCollapses = null;
        return;
      }

      var renderer = new BodyRenderer(target, _registry, _context) { _collapseDepth = insideCollapse ? 1 : 0, _pendingCollapses = insideCollapse };
      var builder = target as Rendering.RenderTreeBuilder;
      if (builder == null)
      {
        hook.Accept(renderer);
        return;
      }
      // The whitespace layer and the hook's own node are layers of whatever
      // this renders into, not content: reference has no element for either.
      bool marked = !insideCollapse && !_context.UsesCollapsedWhitespace;
      if (!marked)
      {
        builder.BeginWhitespace(insideCollapse ? Rendering.WhitespaceMode.Collapse : Rendering.WhitespaceMode.Preserve);
        builder.ExtendLayers();
      }
      builder.NextHookIsLayer = hook is HookNode;
      hook.Accept(renderer);
      builder.NextHookIsLayer = false;
      if (!marked) builder.EndWhitespace();
    }

    /// <summary>
    /// Inside a <c>{…}</c> span, opens a hook that keeps printed content's
    /// whitespace and returns the builder to close it on. Null, with nothing
    /// opened, everywhere else.
    /// </summary>
    private Rendering.RenderTreeBuilder BeginPrintedOutput()
    {
      if (_collapseDepth == 0 || _collapsesOwnPrint) return null;
      var builder = _output as Rendering.RenderTreeBuilder;
      builder?.BeginWhitespace(Rendering.WhitespaceMode.Preserve);
      return builder;
    }

    private void EmitMacroResult(HarloweValue result)
    {
      switch (result.Kind)
      {
        case HarloweValueKind.String:
        case HarloweValueKind.Number:
        case HarloweValueKind.Array:
        case HarloweValueKind.Datamap:
        case HarloweValueKind.Dataset:
        case HarloweValueKind.Colour:
        case HarloweValueKind.Gradient:
        case HarloweValueKind.Datatype:
        case HarloweValueKind.CodeHook:
        case HarloweValueKind.CustomMacro:
        case HarloweValueKind.Command:
        case HarloweValueKind.Lambda:
          EmitPrinted(result);
          return;
      }
    }

    /// <summary>
    /// Prints a value into prose. Strings render as markup, as in reference's
    /// <c>#runExpression</c>, which hands the printed text to <c>renderInto</c>.
    /// Arrays and datasets print their items that way, comma-separated, a
    /// dataset in the order its values were added. Every other value's text has
    /// no markup in it and goes out as it stands. A value can be nested far
    /// deeper than the call stack allows, so past
    /// <see cref="HarloweValue.MaxPrintDepth"/> levels this reports an error,
    /// as reference does when its own printing runs out of stack.
    /// </summary>
    private void EmitPrinted(HarloweValue value, int depth = 0)
    {
      switch (value.Kind)
      {
        case HarloweValueKind.String:
          if (value.AsString.Length == 0) return;
          if (value.IsLiteralText) _output.Text(value.AsString);
          else RenderPrintedMarkup(value.AsString);
          return;
        case HarloweValueKind.Array:
        case HarloweValueKind.Dataset:
          if (depth >= HarloweValue.MaxPrintDepth)
          {
            _output.Error("This value is nested too deeply to print.");
            return;
          }
          var items = (List<HarloweValue>)value.Raw;
          for (int i = 0; i < items.Count; i++)
          {
            if (i > 0) _output.Text(",");
            // A command in an array prints as a description instead of running.
            if (items[i].Kind == HarloweValueKind.Command) _output.Text(items[i].ToHarloweString());
            else EmitPrinted(items[i], depth + 1);
          }
          return;
        case HarloweValueKind.CodeHook:
          RenderCodeHook(value.AsCodeHook);
          return;
        case HarloweValueKind.Command:
          RunCommand(value.AsCommand);
          return;
        default:
          _output.Text(value.ToHarloweString());
          return;
      }
    }

    /// <summary>
    /// Renders <paramref name="source"/> into <paramref name="output"/> as
    /// <c>(print:)</c> renders a string, for a macro that shows markup somewhere
    /// other than where it runs.
    /// </summary>
    internal static void PrintMarkup(string source, IRenderOutput output, MacroContext context)
    {
      if (!(context.Invoker is MacroRegistry registry))
      {
        output.Text(CharacterReferences.DecodePiece(source));
        return;
      }
      new BodyRenderer(output, registry, context).RenderPrintedMarkup(source);
    }

    /// <summary>
    /// Parses a printed string and renders it in place, in its own temp-variable
    /// and conditional scope (reference's <c>renderInto</c> pushes a new stack
    /// frame). A variable can print itself, so this shares the nested-render
    /// limits with <c>(display:)</c>; the depth error is reference's wording for
    /// the same situation.
    ///
    /// <para>A link's label renders the same way, but inside the link's own
    /// element, so it's always more than text, with its references decoded, and
    /// no list or rule starts at its start.</para>
    /// </summary>
    private void RenderPrintedMarkup(string source, bool isLabel = false, bool ownTemps = true)
    {
      if (!MayContainMarkup(source))
      {
        _output.Text(isLabel ? CharacterReferences.DecodeText(source) : CharacterReferences.DecodePiece(source));
        return;
      }

      var refusal = _context.EnterNestedRender(source.Length);
      if (refusal != NestedRenderRefusal.None)
      {
        _output.Error(refusal == NestedRenderRefusal.TooDeep
          ? CustomMacroRunner.TooDeepMessage
          : "Printing stopped: " + MacroContext.OverBudgetMessage);
        return;
      }

      var priorConditional = _context.LastConditional;
      _context.LastConditional = null;
      try
      {
        var body = ParseMarkup(source, isLabel);
        using (ownTemps ? _context.Store.PushTempScope() : null)
          // Printed markup is where the print is written, so inside a span, or a
          // collapsing command's own output, a hook in it collapses where it lands.
          new BodyRenderer(_output, _registry, _context, InsideCollapse, PrintsKeepWhitespace).RenderPiece(body, isLabel);
      }
      catch (HarloweParseException ex)
      {
        _output.Error(ex.Message);
      }
      finally
      {
        _context.LastConditional = priorConditional;
        _context.ExitNestedRender();
      }
    }

    /// <summary>
    /// False when <paramref name="text"/> can't contain markup, so it can skip
    /// parsing and the nested-render budget. Tests for the characters that start
    /// body markup, the same set as the tokenizer's <c>IsBodySpecial</c>, plus
    /// the doubled delimiters <c>''</c>, <c>//</c>, <c>~~</c>, <c>^^</c> and
    /// <c>--</c>, the last of which also covers a <c>---</c> rule; the
    /// <c>0.</c> of a numbered list, <c>#</c> of a heading and <c>=</c> of an
    /// arrow or column, which only start one after a line break, whitespace or
    /// another marker; and a backslash beside a line break.
    /// </summary>
    internal static bool MayContainMarkup(string text)
    {
      for (int i = 0; i < text.Length; i++)
      {
        char c = text[i];
        switch (c)
        {
          case '(': case '[': case ']': case '<': case '|': case '$': case '_': case '{': case '}':
          case '*': case '`':
            return true;
          case '\'': case '/': case '~': case '^': case '-':
            if (i + 1 < text.Length && text[i + 1] == c) return true;
            break;
          case '0':
            if (i + 1 < text.Length && text[i + 1] == '.' && (i == 0 || char.IsWhiteSpace(text[i - 1]))) return true;
            break;
          case '#': case '=':
            if (i == 0 || char.IsWhiteSpace(text[i - 1])) return true;
            break;
          case '\\':
            if (i > 0 && text[i - 1] == '\n' || i + 1 < text.Length && text[i + 1] == '\n') return true;
            break;
        }
      }
      return false;
    }
  }
}
