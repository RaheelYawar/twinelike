using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(seed: "apple")</c>. A command that restarts the random stream from
  /// the given string, so every random feature after it, <c>(random:)</c>,
  /// <c>(either:)</c>, <c>(shuffled:)</c> and the <c>random</c> data name,
  /// gives the values 3.3.9 gives after the same call:
  /// <c>(seed: "aeiouy")(random: 1, 10) (random: 1, 10) (random: 1, 10)</c> is
  /// <c>3 2 6</c>. Giving the same string again restarts the same stream.
  /// Reference's <c>(seed:)</c> in <c>ts/macrolib/commands.ts</c> calls
  /// <c>State.setSeed</c>, which is <c>setPRNG(seed)</c> at position 0;
  /// <see cref="MulberryRng"/> is the same mulberry32 over a MurmurHash3 of
  /// the string's UTF-16 code units.
  ///
  /// <para>Like reference's, it is a command that can't have changers attached
  /// (<c>attachable: false</c>), and stored in a variable it reseeds each time
  /// the variable is shown. The session records the new seed with the turn,
  /// so undo, redo and saves reproduce the draws after it. Added in Harlowe
  /// 3.3.0, so it is registered under every profile.</para>
  /// </summary>
  public class SeedMacro : IMacro, ICommandCheck
  {
    public string Name => "seed";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => args[0].Kind == HarloweValueKind.String
        ? null
        : HarloweValue.OfError($"The (seed:) macro's 1st value is {args[0].ObjectName}, but should be a string.");

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      if (context != null && context.Rng != null) context.Rng.SetSeed(args[0].AsString, 0);
      return null;
    }
  }
}
