using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(forget-undos: Number)</c> and <c>(forget-visits: Number)</c>, reference's
  /// commands in <c>ts/macrolib/commands.ts</c>, which hand the number to
  /// <c>State.forgetUndos</c> and <c>State.forgetVisits</c>. The session does
  /// the work: see <see cref="StorySession"/>'s <c>ForgetUndos</c> and
  /// <c>ForgetVisits</c>. Neither can have a changer attached.
  ///
  /// <para>When <c>(forget-undos:)</c> erases the last turn that could be undone,
  /// each <c>(link-undo:)</c> already on the page shows its second string
  /// instead, as reference's <c>forgetUndosEvent</c> makes it.</para>
  /// </summary>
  public class ForgetMacro : IMacro, ICommandCheck
  {
    private readonly bool _undos;

    /// <summary>A <c>(forget-undos:)</c> when <paramref name="undos"/> is true, else a <c>(forget-visits:)</c>.</summary>
    public ForgetMacro(bool undos)
    {
      _undos = undos;
    }

    public string Name => _undos ? "forget-undos" : "forget-visits";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Check(args);

    private HarloweValue Check(List<HarloweValue> args)
    {
      if (!WholeNumbers.IsWhole(args[0]))
        return HarloweValue.OfError($"The ({Name}:) macro's 1st value is {args[0].ObjectName}, but should be a whole number.");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = Check(args);
      if (error != null) return error;
      double count = args[0].AsNumber;
      if (!_undos)
      {
        context.ForgetVisits?.Invoke(count);
        return null;
      }
      if (context.ForgetUndos != null && context.ForgetUndos(count))
        LinkUndoMacro.ShowAlternatives(context);
      return null;
    }
  }
}
