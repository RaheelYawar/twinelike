using System.Collections.Generic;
using Harlowe.Ast.Body;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Tokens;

namespace Harlowe
{
  /// <summary>
  /// Reads the passage a link names without playing the story. A link's target
  /// is markup (see <see cref="BodyRenderer.Visit(LinkNode)"/>), so
  /// <c>[[Go-&gt;''Cellar'']]</c> names "Cellar", while the target of
  /// <c>[[Go-&gt;$next]]</c> is only known once it renders.
  /// </summary>
  internal static class LinkTarget
  {
    /// <summary>False when <paramref name="target"/> holds anything whose text depends on the story's state.</summary>
    public static bool TryGetName(string target, HarloweProfile profile, out string name)
    {
      string source = CharacterReferences.Unescape(target ?? string.Empty);
      if (BodyRenderer.MayContainMarkup(source)
          && !IsFixed(new HarloweBodyParser().Parse(new HarloweTokenizer(profile).Tokenize(source), source).Children))
      {
        name = null;
        return false;
      }
      // Rendered as a playing story renders it, so the two can't disagree. What
      // passed above reads no variable and calls no macro, so it needs no story.
      var context = new MacroContext { Store = new HarloweVariableStore(), Profile = profile };
      name = BodyRenderer.ResolveTarget(target ?? string.Empty, null, context, out string error);
      return error == null;
    }

    /// <summary>True when nothing in <paramref name="nodes"/> can render differently from one time to the next.</summary>
    private static bool IsFixed(List<IBodyNode> nodes)
    {
      if (nodes == null) return true;
      for (int i = 0; i < nodes.Count; i++)
      {
        switch (nodes[i])
        {
          case TextNode _:
          case VerbatimNode _:
          case NewlineNode _:
          case CommentNode _:
          case HtmlNode _:
          case HorizontalRuleNode _:
            break;
          case FormatNode format:
            if (!IsFixed(format.Children)) return false;
            break;
          case CollapsedNode collapsed:
            if (!IsFixed(collapsed.Children)) return false;
            break;
          case HookNode hook:
            if (!hook.IsHidden && !IsFixed(hook.Children)) return false;
            break;
          case ListNode list when list.Items != null:
            foreach (var item in list.Items)
              if (!IsFixed(item?.Children)) return false;
            break;
          default:
            return false;
        }
      }
      return true;
    }
  }
}
