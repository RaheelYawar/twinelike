using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(meter: Bind, Number, String, [String], [Colour]) -> Command</c>: a bar
  /// showing the variable's number as a share of a maximum. The first string is a
  /// sizing line, which also says where the bar fills from: the left when it
  /// starts there, the middle when there's space on both sides, else the right.
  /// Then come a label of markup and the bar's colour or gradient. The bar and the label
  /// render again at every write to the variable, and stay as they are while it
  /// isn't a number. It never sets the variable, so it takes <c>bind</c> and not
  /// <c>2bind</c>.
  /// </summary>
  public class MeterMacro : IMacro, IControlMacro
  {
    public string Name => "meter";
    public int MinArgs => 3;
    public int MaxArgs => 5;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
    {
      var error = InputControls.CheckType(Name, args, 0, args[0].Kind == HarloweValueKind.VarBind, InputControls.BoundVariable)
        ?? InputControls.CheckType(Name, args, 1, args[1].Kind == HarloweValueKind.Number && args[1].AsNumber > 0, "a positive number")
        ?? InputControls.CheckType(Name, args, 2, args[2].Kind == HarloweValueKind.String, "a string");
      if (error != null) return error;
      bool labelled = args.Count > 3 && args[3].Kind == HarloweValueKind.String;
      if (args.Count > 3 && !labelled)
        error = InputControls.CheckType(Name, args, 3, IsFill(args[3]), "a string, a colour or a gradient");
      if (error == null && args.Count > 4)
        error = !labelled ? HarloweValue.OfError("The (meter:) macro's label goes before its colour.")
          : InputControls.CheckType(Name, args, 4, IsFill(args[4]), "a colour or a gradient");
      if (error != null) return error;
      if (args[0].AsVarBind.IsTwoWay)
        return HarloweValue.OfError("(meter:) shouldn't be given two-way bound variables. Change the \"2bind\" keyword to just \"bind\".");
      if (labelled && string.IsNullOrWhiteSpace(args[3].AsString))
        return HarloweValue.OfError("The label string given to (meter:) can't be empty or only whitespace.");
      if (!SizingLine.TryParse(args[2].AsString, out _, out _))
        return HarloweValue.OfError($"The (meter:) macro requires {SizingLine.Requirement}, not \"{args[2].AsString}\".");
      return null;
    }

    private static bool IsFill(HarloweValue value) => value.Kind == HarloweValueKind.Colour || value.Kind == HarloweValueKind.Gradient;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => InputControls.Run(this, args, context);

    IInputControl IControlMacro.Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error)
    {
      var bind = args[0].AsVarBind;
      var value = InputControls.Get(bind, context);
      error = value.IsError ? value
        : value.Kind != HarloweValueKind.Number
          ? HarloweValue.OfError($"(meter:) can only be bound to a variable holding a number, not {value.ObjectName}.")
          : null;
      if (error != null) return null;
      string label = args.Count > 3 && args[3].Kind == HarloweValueKind.String ? args[3].AsString : null;
      var last = args[args.Count - 1];
      SizingLine.TryParse(args[2].AsString, out double marginLeft, out double width);
      return new Meter(bind, attached, label, value.AsNumber, args[1].AsNumber, width, marginLeft,
        last.Kind == HarloweValueKind.Colour ? last.AsColour.ToCssString() : null,
        last.Kind == HarloweValueKind.Gradient ? last.AsGradient.Spec : null);
    }

    private sealed class Meter : PageControl
    {
      private readonly double _maximum;
      private readonly double _width;
      private readonly double _marginLeft;
      private readonly string _color;
      private readonly GradientSpec _gradient;
      private readonly bool _hasLabel;
      private double _value;

      public Meter(VarBindValue bind, Changer attached, string label, double value, double maximum, double width, double marginLeft, string color, GradientSpec gradient)
        : base(bind, label, attached)
      {
        _value = value;
        _maximum = maximum;
        _width = width;
        _marginLeft = marginLeft;
        _color = color;
        _gradient = gradient;
        _hasLabel = label != null;
      }

      protected override InputControl State => InputControl.Meter(Id, _width, _marginLeft, Fill, Alignment, _color, Gradient, _hasLabel);

      // Past its maximum the bar stays full, and 3.3.9 squeezes the gradient instead.
      private GradientSpec Gradient
        => _gradient == null || _gradient.InPixels ? _gradient
          : _gradient.Stretched(_value > _maximum && !double.IsInfinity(_value) ? _maximum / _value : 1, Alignment == TextAlignment.Right ? 270 : 90);

      private double Fill
      {
        get
        {
          double share = _value / _maximum;
          return double.IsNaN(share) ? 0 : Math.Max(0, Math.Min(1, share)) * 100;
        }
      }

      private TextAlignment Alignment
        => _marginLeft == 0 ? TextAlignment.Left
          : Math.Ceiling(_marginLeft + _width) < 100 ? TextAlignment.Center : TextAlignment.Right;

      protected override bool Follows => true;

      // The label can show anything, so it renders again even when the number is the same.
      protected override bool IsNew(HarloweValue value) => value.Kind == HarloweValueKind.Number && (_hasLabel || value.AsNumber != _value);

      protected override void Take(HarloweValue value)
      {
        _value = value.AsNumber;
        Update();
        RenderLabelAgain();
      }
    }
  }
}
