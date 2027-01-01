using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(align: "==&gt;")[hook]</c>. Returns a <see cref="Changer"/> that sets
  /// <see cref="StyleSpec.Alignment"/> on its wrapped hook. Accepts Harlowe's
  /// arrow syntax — the same regex reference Harlowe uses,
  /// <c>^(==+&gt;|&lt;=+|=+&gt;&lt;=+|&lt;==+&gt;)$</c>, so arrows of any length
  /// work:
  /// <list type="bullet">
  /// <item><c>&lt;==</c>, <c>&lt;====</c> → <see cref="TextAlignment.Left"/></item>
  /// <item><c>==&gt;</c>, <c>====&gt;</c> → <see cref="TextAlignment.Right"/></item>
  /// <item><c>=&gt;&lt;=</c> → <see cref="TextAlignment.Center"/> (true centre)</item>
  /// <item><c>&lt;==&gt;</c>, <c>&lt;====&gt;</c> → <see cref="TextAlignment.Justify"/></item>
  /// </list>
  /// The last two are half their container's width, on
  /// <see cref="StyleSpec.AlignBlock"/>. A centred block's left margin is the
  /// reference's <c>round(centerIndex / (length - 2) * 50)</c> percent, 25 for a
  /// balanced arrow, so <c>=&gt;&lt;==</c> is left of the middle and
  /// <c>==&gt;&lt;=</c> right of it. Any string the regex rejects produces an
  /// in-prose error.
  /// </summary>
  public class AlignMacro : IMacro
  {
    private static readonly Regex ArrowPattern = new Regex(@"^(==+>|<=+|=+><=+|<==+>)$");

    public string Name => "align";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var arg = args[0];
      if (arg.IsError) return arg;
      if (arg.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"(align:) requires a String, got {arg.Kind}");

      string arrow = arg.AsString;
      if (!TryRead(arrow, out var alignment, out var block))
        return HarloweValue.OfError(
          $"(align:) requires an alignment arrow (e.g. \"==>\", \"<==\", \"=><=\"), not \"{arrow}\"");

      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec
      {
        Alignment = alignment,
        AlignBlock = block,
      }));
    }

    /// <summary>What an arrow means, as <c>(align:)</c> reads it. False for anything else.</summary>
    internal static bool TryRead(string arrow, out TextAlignment alignment, out AlignBlockSpec block)
    {
      alignment = TextAlignment.Left;
      block = null;
      if (arrow == null || !ArrowPattern.IsMatch(arrow)) return false;

      int center = arrow.IndexOf("><", StringComparison.Ordinal);
      if (center >= 0)
      {
        alignment = TextAlignment.Center;
        block = new AlignBlockSpec(50, Math.Round(center / (double)(arrow.Length - 2) * 50, MidpointRounding.AwayFromZero));
      }
      else if (arrow[0] == '<' && arrow[arrow.Length - 1] == '>')
      {
        alignment = TextAlignment.Justify;
        block = new AlignBlockSpec(50, 0);
      }
      else if (arrow.IndexOf('>') >= 0)
      {
        alignment = TextAlignment.Right;
      }
      return true;
    }
  }
}
