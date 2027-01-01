using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary><c>(hooks-named: "red")</c>: the hook name <c>?red</c>, from a string, which can be one <c>?</c> can't spell.</summary>
  public class HooksNamedMacro : IMacro
  {
    public string Name => "hooks-named";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (hooks-named:) macro's 1st value is {args[0].ObjectName}, but should be a string.");
      return args[0].AsString.Length == 0
        ? HarloweValue.OfError("(hooks-named:) can't be given an empty string.")
        : HarloweValue.OfHookName(new HookNameValue { Name = args[0].AsString });
    }
  }
}
