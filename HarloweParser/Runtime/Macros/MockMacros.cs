using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(mock-visits: ...String)</c>, reference's command in
  /// <c>ts/macrolib/commands.ts</c>, which sets <c>State.mockVisits</c>: from
  /// here on, <c>(history:)</c> starts with the named passages, and
  /// <c>visits</c> counts them, though nobody visited them. Only in debug mode
  /// (<see cref="StorySession.DebugMode"/>). A later call replaces the earlier
  /// one's passages, and undoing the turn that made it brings the earlier ones
  /// back. It can't have a changer attached.
  ///
  /// <para>The checks run in 3.3.9's order, measured: the values' types, then
  /// debug mode, then that each passage exists, its name matched exactly.
  /// Outside debug mode it is an error wherever it's made, <c>(print:)</c>
  /// included. It needs at least one name, as reference's <c>rest(String)</c>
  /// type does in 3.3.9 and 4.0, though the manual says <c>(mock-visits:)</c>
  /// clears them.</para>
  /// </summary>
  public class MockVisitsMacro : IMacro, ICommandCheck
  {
    public string Name => "mock-visits";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Check(args, context);

    private static HarloweValue Check(List<HarloweValue> args, MacroContext context)
    {
      for (int i = 0; i < args.Count; i++)
        if (args[i].Kind != HarloweValueKind.String)
          return HarloweValue.OfError($"The (mock-visits:) macro's {i + 1}{MacroRegistry.OrdinalSuffix(i + 1)} value is {args[i].ObjectName}, but should be a string.");
      if (!MockMacros.InDebugMode(context))
        return MockMacros.DebugOnly("mock-visits");
      for (int i = 0; i < args.Count; i++)
        if (context.PassageExists != null && !context.PassageExists(args[i].AsString))
          return HarloweValue.OfError($"I can't mock-visit '{args[i].AsString}' because no passage with that name exists.");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = Check(args, context);
      if (error != null) return error;
      var names = new List<string>(args.Count);
      for (int i = 0; i < args.Count; i++) names.Add(args[i].AsString);
      context.MockVisits?.Invoke(names);
      return null;
    }
  }

  /// <summary>
  /// <c>(mock-turns: Number)</c>, reference's command in
  /// <c>ts/macrolib/commands.ts</c>, which sets <c>State.mockTurns</c>: from here
  /// on, <c>turns</c> is that much higher. Only in debug mode
  /// (<see cref="StorySession.DebugMode"/>). A later call replaces the count, so
  /// <c>(mock-turns: 0)</c> takes it away, and undoing the turn that made it
  /// brings the earlier count back. It can't have a changer attached.
  ///
  /// <para>Its number is checked before debug mode, as in 3.3.9, and must be a
  /// whole number, not negative; Infinity is allowed.</para>
  /// </summary>
  public class MockTurnsMacro : IMacro, ICommandCheck
  {
    public string Name => "mock-turns";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Check(args, context);

    private static HarloweValue Check(List<HarloweValue> args, MacroContext context)
    {
      if (!WholeNumbers.IsNonNegative(args[0]))
        return HarloweValue.OfError($"The (mock-turns:) macro's 1st value is {args[0].ObjectName}, but should be a whole number between 0 and Infinity.");
      if (!MockMacros.InDebugMode(context))
        return MockMacros.DebugOnly("mock-turns");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = Check(args, context);
      if (error != null) return error;
      context.MockTurns?.Invoke(args[0].AsNumber);
      return null;
    }
  }

  /// <summary>What the two debug-only macros share.</summary>
  internal static class MockMacros
  {
    /// <summary>
    /// True when the session is in debug mode, or while a save blob is
    /// deserialising stored values: a stored <c>(mock-visits:)</c> or
    /// <c>(mock-turns:)</c> command still restores cleanly on load (and still
    /// errors if run in prose outside debug mode).
    /// </summary>
    internal static bool InDebugMode(MacroContext context)
      => context != null && (context.IsRestoringSave || (context.DebugMode != null && context.DebugMode()));

    /// <summary>Reference's <c>debugonly</c> error.</summary>
    internal static HarloweValue DebugOnly(string name)
      => HarloweValue.OfError($"({name}:) cannot be used outside of debug mode.");
  }
}
