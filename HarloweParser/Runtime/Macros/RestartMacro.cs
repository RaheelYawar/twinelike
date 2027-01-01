using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(restart:)</c>, also <c>(reload:)</c>. Starts the story over from its
  /// first passage, keeping its saves. An error on the first turn, where it
  /// would never end.
  /// </summary>
  public class RestartMacro : IMacro
  {
    public RestartMacro(string name) => Name = name;

    public string Name { get; }
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (context.EvaluationContext == null) return HarloweValue.OfError("(restart:) is unavailable outside a story session");
      if (context.EvaluationContext.Turns.AsNumber <= 1)
        return HarloweValue.OfError("I mustn't (restart:) the story in the starting passage.");
      context.PendingRestart = true;
      return null;
    }
  }
}
