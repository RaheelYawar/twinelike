using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(dialog: [Bind], String or CodeHook, ...String) -> Command</c>, also
  /// <c>(alert:)</c>: a dialog with a message and a button for each string, or
  /// just "OK". The variable gets the text of the button pressed. The styles of a
  /// changer attached to it go on the message.
  /// </summary>
  public class DialogMacro : IMacro, ICommandCheck, ITakesBoundVariables
  {
    public DialogMacro(string name) => Name = name;

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
    {
      int message = args[0].Kind == HarloweValueKind.VarBind ? 1 : 0;
      if (message == 1 && args[0].AsVarBind.IsTwoWay)
        return HarloweValue.OfError("(dialog:) shouldn't be given two-way bound variables.");
      if (message == args.Count)
        return HarloweValue.OfError("(dialog:) needs a message string or codehook to display.");
      var error = DialogMacros.CheckMessage(Name, args, message);
      for (int i = message + 1; i < args.Count && error == null; i++)
      {
        error = InputControls.CheckType(Name, args, i, args[i].Kind == HarloweValueKind.String, "a string");
        if (error == null && args[i].AsString.Length == 0)
          error = HarloweValue.OfError($"(dialog:)'s {i - message}{MacroRegistry.OrdinalSuffix(i - message)} link text shouldn't be an empty string.");
      }
      return error;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => ((ICommandCheck)this).Check(args, context) ?? Open(args, context, null);

    /// <summary>Opens the dialog, with its values already checked, and sets the variable once it's answered. Returns the error, or null.</summary>
    internal static HarloweValue Open(List<HarloweValue> args, MacroContext context, Changer attached)
    {
      int message = args[0].Kind == HarloweValueKind.VarBind ? 1 : 0;
      var buttons = new string[System.Math.Max(1, args.Count - message - 1)];
      buttons[0] = "OK";
      for (int i = message + 1; i < args.Count; i++) buttons[i - message - 1] = args[i].AsString;

      var answer = context.Ask(new DialogRequest
      {
        Message = args[message],
        Attached = attached,
        Buttons = buttons,
        Confirm = buttons.Length == 1 ? 0 : -1,
      }, out var error);
      if (answer == null) return error;
      return message == 0 ? null : InputControls.Set(args[0].AsVarBind, HarloweValue.OfString(buttons[answer.Button]), context);
    }
  }

  /// <summary>
  /// <c>(confirm: String or CodeHook, [String], [String]) -> Boolean</c>: asks the
  /// player, and is <c>true</c> if they agree. The optional strings are the cancel
  /// button's text and then the confirm button's. A blank one leaves the cancel
  /// button out, and is an error for the other.
  /// </summary>
  public class ConfirmMacro : IMacro
  {
    public string Name => "confirm";
    public int MinArgs => 1;
    public int MaxArgs => 3;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = DialogMacros.CheckMessage(Name, args, 0);
      if (error != null) return error;
      var request = DialogMacros.Confirm(Name, args, 1, out error);
      if (error != null) return error;
      var answer = context.Ask(request, out error);
      return answer == null ? error : HarloweValue.OfBool(answer.Button == request.Confirm);
    }
  }

  /// <summary>
  /// <c>(prompt: String or CodeHook, String, [String], [String]) -> String</c>:
  /// asks the player for text, starting with the second string, which is also what
  /// it gives if they cancel. The optional strings are as for <c>(confirm:)</c>.
  /// </summary>
  public class PromptMacro : IMacro
  {
    public string Name => "prompt";
    public int MinArgs => 2;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = DialogMacros.CheckMessage(Name, args, 0)
        ?? InputControls.CheckType(Name, args, 1, args[1].Kind == HarloweValueKind.String, "a string");
      if (error != null) return error;
      var request = DialogMacros.Confirm(Name, args, 2, out error);
      if (error != null) return error;
      request.FieldText = args[1].AsString;
      var answer = context.Ask(request, out error);
      return answer == null ? error : HarloweValue.OfString(answer.Button == request.Confirm ? answer.Text : args[1].AsString);
    }
  }

  internal static class DialogMacros
  {
    private static readonly Regex Tag = new Regex("</?[a-zA-Z][^>]*>", RegexOptions.CultureInvariant);

    /// <summary>A button's label as a browser shows it: 3.3.9 writes the story's string as HTML, so a tag in it leaves no text.</summary>
    internal static string LabelText(string label) => CharacterReferences.DecodeText(Tag.Replace(label, string.Empty));

    internal static HarloweValue CheckMessage(string macroName, List<HarloweValue> args, int index)
      => InputControls.CheckType(macroName, args, index,
        args[index].Kind == HarloweValueKind.String || args[index].Kind == HarloweValueKind.CodeHook, "a string or a code hook");

    /// <summary>A question with a confirm button and, unless its text is blank, a cancel button, whose texts are at <paramref name="first"/>, cancel's first.</summary>
    internal static DialogRequest Confirm(string macroName, List<HarloweValue> args, int first, out HarloweValue error)
    {
      error = null;
      for (int i = first; i < args.Count && error == null; i++)
        error = InputControls.CheckType(macroName, args, i, args[i].Kind == HarloweValueKind.String, "a string");
      if (error != null) return null;
      string cancel = args.Count > first ? args[first].AsString : "Cancel";
      string confirm = args.Count > first + 1 ? args[first + 1].AsString : "OK";
      if (confirm.Length == 0) error = HarloweValue.OfError($"The text for ({macroName}:)'s confirm link can't be blank.");
      return new DialogRequest { Message = args[0], Buttons = cancel.Length == 0 ? new[] { confirm } : new[] { confirm, cancel }, Confirm = 0 };
    }
  }
}
