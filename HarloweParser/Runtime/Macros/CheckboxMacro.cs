using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(checkbox: Bind, String) -> Command</c>: a box the player ticks, which
  /// sets the variable to <c>true</c> or <c>false</c>, and a label of markup
  /// beside it. It starts unticked and sets the variable to <c>false</c>, or with
  /// <c>2bind</c> takes the boolean the variable holds, now and whenever it's set.
  /// A click on a link in the label ticks the box too, as in 3.3.9.
  /// </summary>
  public class CheckboxMacro : IMacro, IControlMacro
  {
    public string Name => "checkbox";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => InputControls.CheckType(Name, args, 0, args[0].Kind == HarloweValueKind.VarBind, InputControls.BoundVariable)
        ?? InputControls.CheckType(Name, args, 1, args[1].Kind == HarloweValueKind.String, "a string");

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => InputControls.Run(this, args, context);

    IInputControl IControlMacro.Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error)
    {
      var bind = args[0].AsVarBind;
      var held = bind.IsTwoWay ? InputControls.Get(bind, context) : null;
      bool isChecked = held != null && held.Kind == HarloweValueKind.Bool && held.AsBool;
      error = InputControls.Set(bind, HarloweValue.OfBool(isChecked), context);
      return error != null ? null : new Checkbox(bind, attached, args[1].AsString, isChecked);
    }

    private sealed class Checkbox : PageControl
    {
      private bool _isChecked;

      public Checkbox(VarBindValue bind, Changer attached, string label, bool isChecked) : base(bind, label, attached)
      {
        _isChecked = isChecked;
      }

      protected override InputControl State => InputControl.Checkbox(Id, _isChecked);

      public override bool SetChecked(bool isChecked)
      {
        if (_isChecked == isChecked) return true;
        _isChecked = isChecked;
        Store(HarloweValue.OfBool(isChecked));
        return true;
      }

      public override void Activate() => SetChecked(!_isChecked);

      protected override bool IsNew(HarloweValue value) => value.Kind == HarloweValueKind.Bool && value.AsBool != _isChecked;

      protected override void Take(HarloweValue value)
      {
        _isChecked = value.AsBool;
        Update();
      }
    }
  }
}
