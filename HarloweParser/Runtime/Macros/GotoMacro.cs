using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(goto: "Some Passage")</c> and <c>(redirect:)</c>. Records the requested target on
  /// <see cref="MacroContext.PendingGoto"/>. The body renderer reads that flag
  /// after each macro and aborts further node processing when it is set,
  /// then signals the session to navigate.
  ///
  /// <para>Validates that the target passage exists before recording the goto
  /// (via <see cref="MacroContext.PassageExists"/>); a missing target surfaces
  /// an in-prose error instead of silently navigating to a blank result, which
  /// matches reference Harlowe's <c>Passages.hasValid</c> check. When no story
  /// is wired (standalone renderer tests leave <c>PassageExists</c> null), the
  /// check is skipped and the goto is recorded unconditionally.</para>
  ///
  /// <para><c>(redirect:)</c> changes passage within the turn, from a click or a
  /// timed hook too, so undoing the next turn goes back to the passage this one
  /// started in. On the first turn the <c>startup</c> passages run again.</para>
  /// </summary>
  public class GotoMacro : IMacro, ICommandCheck
  {
    private readonly bool _isRedirect;

    public GotoMacro(string name, bool isRedirect)
    {
      Name = name;
      _isRedirect = isRedirect;
    }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => CheckTarget(args[0], context);

    private HarloweValue CheckTarget(HarloweValue target, MacroContext context)
    {
      if (target.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"({Name}:) requires a String, got {target.Kind}");
      // "(goto:)" as the verb, matching reference's phrasing for the
      // (click-goto:) family ("I can't (click-goto:) the passage …").
      return context.MissingPassageError("(" + Name + ":)", target.AsString);
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var v = args[0];
      if (v.IsError) return v;
      var error = CheckTarget(v, context);
      if (error != null) return error;
      context.RequestGoto(v.AsString);
      context.PendingIsRedirect = _isRedirect;
      return null;
    }
  }
}
