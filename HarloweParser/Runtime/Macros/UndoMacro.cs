using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(undo: [String])</c>. Undoes the current turn, as reference's
  /// <c>(undo:)</c> in <c>ts/macrolib/commands.ts</c> does through
  /// <c>Engine.goBack</c>: the session returns to the previous turn and the
  /// passage stops where the command is, as for <c>(go-to:)</c>. The undone
  /// turn can be redone, which runs its <c>(undo:)</c> again.
  ///
  /// <para>When there is no turn to undo (<c>State.pastLength &lt; 1</c>: the
  /// first turn), the optional string is shown instead, as markup, and the
  /// passage carries on. Reference gives it to the command's descriptor as its
  /// <c>source</c>, so an attached changer applies to it: <c>(if: false)</c>
  /// and <c>(hidden:)</c> hide it, as measured on 3.3.9. When there is a turn
  /// to undo, an attached changer does nothing, <c>(if: false)</c> included.</para>
  /// </summary>
  public class UndoMacro : IMacro, ICommandCheck
  {
    public string Name => "undo";
    public int MinArgs => 0;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Check(args);

    private static HarloweValue Check(List<HarloweValue> args)
    {
      if (args.Count > 0 && args[0].Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (undo:) macro's 1st value is {args[0].ObjectName}, but should be (optional) a string.");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = Check(args);
      if (error != null) return error;
      if (!CanUndo(context))
        return args.Count > 0 ? args[0] : null;
      context.RequestUndo();
      return null;
    }

    /// <summary>Whether there is a turn to undo. Without a session there is none.</summary>
    internal static bool CanUndo(MacroContext context) => context.CanUndo != null && context.CanUndo();
  }
}
