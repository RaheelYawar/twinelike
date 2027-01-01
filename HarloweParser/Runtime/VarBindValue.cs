using System.Collections.Generic;
using System.Text;
using Harlowe.Ast.Expression;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A bound variable, <c>bind $v</c> or <c>2bind $m's x</c>: reference's
  /// <c>ts/datatypes/varbind.ts</c>. An input macro such as
  /// <c>(cycling-link:)</c> sets the variable when the player uses it, and with
  /// <c>2bind</c> follows the variable too. No other macro takes one, and it
  /// can't be stored.
  /// </summary>
  internal sealed class VarBindValue
  {
    /// <summary>
    /// The variable, or the chain of data names from one. A computed name was
    /// worked out when the bind was made, so in <c>bind $a's ($i)</c> a later
    /// change to <c>$i</c> doesn't matter, and <c>random</c> is one position.
    /// </summary>
    public readonly IExpressionNode Target;

    /// <summary>The variable at the start of <see cref="Target"/>.</summary>
    public readonly VariableRefNode Root;

    /// <summary>True for <c>2bind</c>.</summary>
    public readonly bool IsTwoWay;

    /// <summary>For a temp variable, the scopes it's looked up and set in, those in view where the bind was written. Null for a story variable.</summary>
    public readonly object Scopes;

    public VarBindValue(IExpressionNode target, VariableRefNode root, bool isTwoWay, object scopes)
    {
      Target = target;
      Root = root;
      IsTwoWay = isTwoWay;
      Scopes = scopes;
    }

    public string ObjectName => (IsTwoWay ? "a two way bind to " : "a bind to ") + PathSource();

    /// <summary>As reference writes it: <c>bind $m's 'x'</c>, with a computed name in brackets. Null when a position isn't a number that can be written, as with <see cref="HarloweValue.ToSource()"/>.</summary>
    public string ToSource()
    {
      for (var node = Target; node is BinaryOpNode chain; node = chain.Left)
        if (!CanBeWritten(chain.Right)) return null;
      return (IsTwoWay ? "2bind " : "bind ") + PathSource();
    }

    private static bool CanBeWritten(IExpressionNode name)
    {
      if (name is LiteralNode literal) return !(literal.Value is double number) || !(double.IsNaN(number) || double.IsInfinity(number));
      if (name is MacroCallNode positions)
        for (int i = 0; i < positions.Arguments.Count; i++)
          if (!CanBeWritten(positions.Arguments[i])) return false;
      return true;
    }

    private string PathSource()
    {
      var names = new List<string>();
      for (var node = Target; node is BinaryOpNode chain; node = chain.Left) names.Add(NameSource(chain.Right));
      var path = new StringBuilder(Root.IsTemporary ? "_" : "$").Append(Root.Name);
      for (int i = names.Count - 1; i >= 0; i--) path.Append("'s ").Append(names[i]);
      return path.ToString();
    }

    private static string NameSource(IExpressionNode name)
    {
      if (name is IdentifierNode written) return "'" + written.Name + "'";
      if (name is LiteralNode literal) return "(" + LiteralSource(literal) + ")";
      var positions = (MacroCallNode)name;
      var sb = new StringBuilder("(a:");
      for (int i = 0; i < positions.Arguments.Count; i++)
      {
        if (i > 0) sb.Append(',');
        sb.Append(LiteralSource((LiteralNode)positions.Arguments[i]));
      }
      return sb.Append(')').ToString();
    }

    private static string LiteralSource(LiteralNode literal)
    {
      if (!(literal.Value is string text)) return HarloweValue.FormatNumber((double)literal.Value);
      return text.IndexOfAny(Awkward) < 0 ? "'" + text + "'" : Twee.MarkupPrinter.StringLiteral(text);
    }

    private static readonly char[] Awkward = { '\'', '\\', '\n', '\r' };
  }
}
