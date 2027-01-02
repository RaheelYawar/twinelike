using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(test-true:)</c> and <c>(test-false:)</c>: stand in for a changer while
  /// its passage is tested. They take anything, and show or hide the hook
  /// whatever a changer before them says (<c>ts/macrolib/stylechangers.ts</c>).
  /// </summary>
  public class TestChangerMacro : IMacro, ITakesHookNames
  {
    private readonly bool _shows;

    public TestChangerMacro(string name, bool shows)
    {
      Name = name;
      _shows = shows;
    }

    public string Name { get; }
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => HarloweValue.OfChanger(Changer.FromPatches(new EnabledPatch { Value = _shows }));
  }

  /// <summary><c>(ignore:)</c>: stands in for a command while its passage is tested. It takes anything and does nothing.</summary>
  public class IgnoreMacro : IMacro, ITakesHookNames
  {
    public string Name => "ignore";
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => null;
  }

  /// <summary><c>(debug:)</c>: opens the debug panel in a browser. There's none here, so it does nothing.</summary>
  public class DebugMacro : IMacro
  {
    public string Name => "debug";
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => null;
  }

  /// <summary><c>(assert: condition)</c>: an error when the condition is false, and nothing otherwise.</summary>
  public class AssertMacro : IMacro
  {
    public string Name => "assert";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Bool) return HarloweValue.OfError($"(assert:) requires a Boolean, got {args[0].Kind}");
      return args[0].AsBool ? null : HarloweValue.OfError("An assertion failed");
    }
  }

  /// <summary>
  /// <c>(assert-exists: target)</c>: an error when the passage has no such hook
  /// or text. In 3.3.9 the source after the macro counts too, but not what it
  /// prints. Here the page is checked as it is once the render ends.
  /// </summary>
  public class AssertExistsMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "assert-exists";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => EnchantmentMacroSupport.ValidateTarget(args[0], "(assert-exists:)", out _, out string text)
        ?? (text == string.Empty ? HarloweValue.OfError("(assert-exists:) mustn't be given an empty string.") : null);

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      EnchantmentMacroSupport.ValidateTarget(args[0], "(assert-exists:)", out var hooks, out string text);
      var root = MacroContext.ResolveLiveRoot(context, context.Output);
      if (root == null || Exists(root, hooks, text, context)) return null;

      string message = $"I didn't see any {(hooks != null ? "hooks matching" : "text occurrences of")} {args[0].ToSource()} in this passage.";
      if (!(context.Output is RenderTreeBuilder builder)) return HarloweValue.OfError(message);
      builder.BeginHook(null, Ast.Body.HookAnchor.None);
      var place = (RenderHookNode)builder.CurrentContainer;
      builder.EndHook();
      context.AtRenderEnd(() =>
      {
        if (Exists(root, hooks, text, context)) return;
        place.Children.Add(new RenderErrorNode { Message = message });
        root.ErrorShown?.Invoke();
      });
      return null;
    }

    private static bool Exists(RenderRoot root, HookNameValue hooks, string text, MacroContext context)
    {
      if (!context.TrySpendOnTargetWalk(root)) return true;
      return text != null ? TextOccurrenceFinder.Count(root, text) > 0 : HookResolver.Resolve(root, hooks, context).Count > 0;
    }
  }

  /// <summary>
  /// <c>(after-error:)</c>: its hook waits, hidden, for the next error to show
  /// anywhere on the page, then shows once. Errors before it don't count.
  /// </summary>
  public class AfterErrorMacro : IMacro
  {
    public string Name => "after-error";
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => HarloweValue.OfChanger(Changer.FromPatches(new AfterErrorPatch()));
  }
}
