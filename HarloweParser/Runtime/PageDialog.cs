using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>What a macro wants to ask the player.</summary>
  internal sealed class DialogRequest
  {
    /// <summary>A string of markup or a code hook.</summary>
    public HarloweValue Message;

    /// <summary>True when nothing in the message is markup.</summary>
    public bool IsPlainText;

    /// <summary>The changer attached to the command, whose styles go on the message. Null for none.</summary>
    public Changer Attached;

    /// <summary>What a text field starts with. Null for no field.</summary>
    public string FieldText;

    /// <summary>The buttons' labels, as the story gives them.</summary>
    public string[] Buttons;

    /// <summary>The button that Enter presses, or -1.</summary>
    public int Confirm = -1;
  }

  /// <summary>What the player answered.</summary>
  internal sealed class DialogAnswer
  {
    public int Button;

    /// <summary>What was in the text field, or null without one.</summary>
    public string Text;
  }

  /// <summary>A dialog that's open, or is being played again on the way to one that is.</summary>
  internal sealed class PageDialog
  {
    public readonly DialogRequest Request;

    /// <summary>The message. Macros in it that look for hooks look on the page, as in 3.3.9.</summary>
    public readonly RenderRoot Root;

    public readonly string FieldId;
    public readonly string[] ButtonIds;

    /// <summary>What's in the text field now.</summary>
    public string FieldText;

    /// <summary>The links in the message, which aren't on the page.</summary>
    public List<Interaction> Links = new List<Interaction>();

    public readonly Dictionary<string, Interaction> ClickHandlers = new Dictionary<string, Interaction>();

    public PageDialog(DialogRequest request, MacroContext context, RenderRoot root)
    {
      Request = request;
      Root = root;
      FieldText = request.FieldText == null ? null : Macros.TextFieldMacro.Fitting(request.FieldText, false);
      FieldId = request.FieldText == null ? null : context.AllocateRegionId();
      ButtonIds = new string[request.Buttons.Length];
      for (int i = 0; i < ButtonIds.Length; i++) ButtonIds[i] = context.AllocateRegionId();
    }

    public InputControl Field => FieldId == null ? null : InputControl.TextEntry(FieldId, null, 100, 0, FieldText, null);

    public DialogButton[] Buttons()
    {
      var buttons = new DialogButton[ButtonIds.Length];
      for (int i = 0; i < buttons.Length; i++)
        buttons[i] = new DialogButton(ButtonIds[i], Macros.DialogMacros.LabelText(Request.Buttons[i]), i == Request.Confirm);
      return buttons;
    }
  }
}
