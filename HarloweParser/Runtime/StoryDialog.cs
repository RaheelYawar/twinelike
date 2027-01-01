using System;
using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A dialog the story opened with <c>(alert:)</c>, <c>(dialog:)</c>,
  /// <c>(confirm:)</c> or <c>(prompt:)</c>, which the story waits for. Draw it
  /// over the page, in <see cref="RenderResult.Dialog"/>, and when the player
  /// presses a button, pass its <see cref="DialogButton.Id"/> to
  /// <see cref="StorySession.DispatchEvent"/>: the result has the page carried on
  /// from there, and maybe another dialog.
  ///
  /// <para>Until then nothing on the page works, and the story's timed hooks wait.
  /// What's in the dialog does work: a link, region or control in
  /// <see cref="Message"/> is used as one on the page is.
  /// <see cref="StorySession.Goto"/>, <see cref="StorySession.Undo"/>,
  /// <see cref="StorySession.Redo"/>, <see cref="StorySession.Restart"/> and
  /// loading close the dialog unanswered. <see cref="StorySession.Render"/>
  /// starts the turn again, so the story asks again, and so does loading a save
  /// made while the dialog was open.</para>
  ///
  /// <para>A host that doesn't ask for <see cref="OutputFeatures.Dialogs"/> gets
  /// the dialog as a page instead, with its buttons as click regions.</para>
  /// </summary>
  public sealed class StoryDialog
  {
    /// <summary>What the dialog says, to draw as a page is drawn.</summary>
    public readonly RenderResult Message;

    /// <summary>A <c>(prompt:)</c>'s text field, which goes under the message. Pass what the player types to <see cref="StorySession.EnterText"/>. Null for the rest.</summary>
    public readonly InputControl Field;

    /// <summary>The buttons, in order. There's always at least one.</summary>
    public readonly IReadOnlyList<DialogButton> Buttons;

    internal StoryDialog(RenderResult message, InputControl field, DialogButton[] buttons)
    {
      Message = message;
      Field = field;
      Buttons = Array.AsReadOnly(buttons);
    }
  }

  /// <summary>A button in a <see cref="StoryDialog"/>.</summary>
  public sealed class DialogButton
  {
    /// <summary>What to pass to <see cref="StorySession.DispatchEvent"/> when it's pressed. It works once.</summary>
    public readonly string Id;

    /// <summary>Its text, as it is, with nothing in it read as markup.</summary>
    public readonly string Label;

    /// <summary>True for the button the Enter key presses in a <c>(confirm:)</c> or <c>(prompt:)</c>, and an <c>(alert:)</c>'s only one.</summary>
    public readonly bool IsConfirm;

    internal DialogButton(string id, string label, bool isConfirm)
    {
      Id = id;
      Label = label;
      IsConfirm = isConfirm;
    }
  }
}
