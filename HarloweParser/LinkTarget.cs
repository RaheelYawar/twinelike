using System.Collections.Generic;
using System.Text;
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
      if (!BodyRenderer.MayContainMarkup(source))
      {
        name = BodyRenderer.WithoutLineBreaks(CharacterReferences.DecodePiece(source));
        return true;
      }
      var text = new StringBuilder();
      bool known = AppendText(new HarloweBodyParser().Parse(new HarloweTokenizer(profile).Tokenize(source), source).Children, text);
      name = known ? text.ToString() : null;
      return known;
    }

    private static bool AppendText(List<IBodyNode> nodes, StringBuilder into)
    {
      if (nodes == null) return true;
      for (int i = 0; i < nodes.Count; i++)
      {
        switch (nodes[i])
        {
          case TextNode text:
            into.Append(text.Verbatim ? text.Content : CharacterReferences.DecodeText(text.Content));
            break;
          case VerbatimNode verbatim:
            into.Append(verbatim.Text);
            break;
          // None of these has any text, a line break being a <br>.
          case NewlineNode _:
          case CommentNode _:
          case HtmlNode _:
          case HorizontalRuleNode _:
            break;
          case FormatNode format:
            if (!AppendText(format.Children, into)) return false;
            break;
          case HookNode hook when !hook.IsHidden:
            if (!AppendText(hook.Children, into)) return false;
            break;
          case ListNode list when list.Items != null:
            foreach (var item in list.Items)
              if (!AppendText(item?.Children, into)) return false;
            break;
          default:
            return false;
        }
      }
      return true;
    }
  }
}
