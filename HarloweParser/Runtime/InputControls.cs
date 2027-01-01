using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A command that makes something the player sets a variable with. Reference
  /// sets the variable when the command runs, before anything shows, so
  /// <c>(if: false)(cycling-link: bind $v, "a", "b")</c> sets <c>$v</c> and
  /// shows nothing. So making the control and showing it are separate here.
  /// </summary>
  internal interface IControlMacro : ICommandCheck, ITakesBoundVariables
  {
    /// <summary>
    /// Makes the control and sets the variable it's bound to, or returns null
    /// with the <paramref name="error"/> that takes its place. The arguments
    /// have passed <see cref="ICommandCheck.Check"/>. <paramref name="attached"/>
    /// is the changer written before the command, or null.
    /// </summary>
    IInputControl Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error);
  }

  /// <summary>A macro that may be given a <c>bind $v</c>. To any other it's an error.</summary>
  internal interface ITakesBoundVariables
  {
  }

  /// <summary>What an <see cref="IControlMacro"/> made.</summary>
  internal interface IInputControl
  {
    /// <summary>True for a link, which passes an attached changer's transition on to what a click shows, as reference's <c>transitionDeferred</c> does.</summary>
    bool DefersTransition { get; }

    /// <summary>
    /// Writes it into <see cref="MacroContext.Output"/>. Showing it again, as a
    /// <c>(for:)</c> attached to the command does, moves it, since reference
    /// replaces what the command showed before.
    /// </summary>
    void Show(MacroContext context);
  }

  /// <summary>Something on the page that keeps up with its variable, such as a link with a <c>2bind</c>.</summary>
  internal interface IFollowsVariable
  {
    /// <summary>Where it is, if it's still on the page.</summary>
    Rendering.RenderNode Place { get; }

    /// <summary>The variable was written to, whole or in part, whether or not its value changed.</summary>
    void VariableWritten();
  }

  internal static class InputControls
  {
    /// <summary>The error for the argument at <paramref name="index"/>, or null if it <paramref name="fits"/>.</summary>
    internal static HarloweValue CheckType(string macroName, List<HarloweValue> args, int index, bool fits, string expected)
      => fits ? null : HarloweValue.OfError(
        $"The ({macroName}:) macro's {index + 1}{MacroRegistry.OrdinalSuffix(index + 1)} value is {args[index].ObjectName}, but should be {expected}.");

    internal const string BoundVariable = "a bound variable (like bind $this)";

    /// <summary>Sets a bound variable, as <c>(set:)</c> would. Returns the error, or null.</summary>
    internal static HarloweValue Set(VarBindValue bind, HarloweValue value, MacroContext context)
      => Evaluator(context).WriteBound(bind, value);

    /// <summary>A bound variable's value, or an error when it can't be read.</summary>
    internal static HarloweValue Get(VarBindValue bind, MacroContext context)
      => Evaluator(context).ReadBound(bind);

    private static ExpressionEvaluator Evaluator(MacroContext context)
      => new ExpressionEvaluator(context.Store, context.EvaluationContext, context.Invoker, context.Rng, context.Profile);

    /// <summary>Runs an <see cref="IControlMacro"/> written with no changer before it.</summary>
    internal static HarloweValue Run(IControlMacro macro, List<HarloweValue> args, MacroContext context)
    {
      var error = macro.Check(args, context);
      if (error != null) return error;
      if (context.Output == null)
        return HarloweValue.OfError($"({((IMacro)macro).Name}:) can only be used in passage prose in this engine");
      var control = macro.Make(args, context, null, out error);
      if (control == null) return error;
      control.Show(context);
      return null;
    }
  }
}
