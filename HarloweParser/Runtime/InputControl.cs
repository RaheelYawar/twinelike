using System;
using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>What an <see cref="InputControl"/> is, which says which of its fields matter.</summary>
  public enum InputControlKind
  {
    /// <summary><c>(input:)</c> or <c>(force-input:)</c>, a text field of one line. Uses <see cref="InputControl.Text"/>, the width and the margin.</summary>
    TextField,

    /// <summary><c>(input-box:)</c> or <c>(force-input-box:)</c>, a text field of several lines. Also uses <see cref="InputControl.Rows"/>.</summary>
    TextBox,

    /// <summary><c>(dropdown:)</c>, inline in the text. Uses <see cref="InputControl.Options"/> and <see cref="InputControl.Selected"/>.</summary>
    Dropdown,

    /// <summary><c>(checkbox:)</c>, inline in the text. Uses <see cref="InputControl.IsChecked"/>, and its label is the output up to <see cref="IControlOutput.EndControl"/>.</summary>
    Checkbox,

    /// <summary><c>(meter:)</c>, a bar that shows a number and takes no input. Uses <see cref="InputControl.FillPercent"/>, <see cref="InputControl.Alignment"/>, <see cref="InputControl.Color"/>, the width and the margin. Its label, if it has one, is the output up to <see cref="IControlOutput.EndControl"/>, drawn over the bar.</summary>
    Meter
  }

  /// <summary>
  /// A control on the page, from a macro such as <c>(input-box:)</c> or
  /// <c>(checkbox:)</c>, as it is when the page is rendered. When the player uses
  /// it, pass what they did to <see cref="StorySession.EnterText"/>,
  /// <see cref="StorySession.SetChecked"/> or
  /// <see cref="StorySession.ChooseOption"/> with its <see cref="Id"/>, which
  /// stays the same while the control is on the page.
  ///
  /// <para>Immutable: a later page has a new one.</para>
  /// </summary>
  public sealed class InputControl
  {
    /// <summary>What to call the session with. Never shared with another control or <see cref="InteractiveRegion"/> on the page.</summary>
    public readonly string Id;

    public readonly InputControlKind Kind;

    /// <summary>A text field's, text box's or meter's width, as a percentage (0–100) of its container's width. Each is a block on a line of its own. 0 for a dropdown or checkbox.</summary>
    public readonly double WidthPercent;

    /// <summary>The empty space to its left, as a percentage (0–100) of its container's width.</summary>
    public readonly double MarginLeftPercent;

    /// <summary>A text box's height in lines of text. 1 for a text field, and 0 for the rest.</summary>
    public readonly int Rows;

    /// <summary>The text in a text field or text box, as it is, with nothing in it read as markup. Null for the rest.</summary>
    public readonly string Text;

    /// <summary>
    /// For <c>(force-input:)</c> and <c>(force-input-box:)</c>, the whole text
    /// the player can only type out, one character per key, whatever they press.
    /// <see cref="StorySession.EnterText"/> works out how much of it shows, so a
    /// host has nothing to do but show <see cref="Text"/>. Null when the player
    /// types freely.
    /// </summary>
    public readonly string ForcedText;

    /// <summary>A dropdown's options, in order. An empty one is a separator, drawn as a line, that can't be chosen. Null for the rest.</summary>
    public readonly IReadOnlyList<string> Options;

    /// <summary>The index in <see cref="Options"/> of the one chosen. -1 when this isn't a dropdown.</summary>
    public readonly int Selected;

    /// <summary>Whether a checkbox is ticked.</summary>
    public readonly bool IsChecked;

    /// <summary>Whether the player can't use it, which only happens to a <c>(checkbox-fullscreen:)</c>, while <see cref="StorySession.Fullscreen"/> is <see cref="FullscreenState.Unavailable"/>.</summary>
    public readonly bool IsDisabled;

    /// <summary>How much of a meter is full, 0–100.</summary>
    public readonly double FillPercent;

    /// <summary>Which end a meter fills from: <see cref="TextAlignment.Left"/>, <see cref="TextAlignment.Right"/>, or <see cref="TextAlignment.Center"/> for both ways from the middle. Its label is aligned the same way.</summary>
    public readonly TextAlignment Alignment;

    /// <summary>The colour of a meter's bar, as <see cref="StyleSpec.Color"/> is written, or null for Harlowe's own, a grey that's half transparent.</summary>
    public readonly string Color;

    /// <summary>
    /// The gradient of a meter's bar, or null when it has a <see cref="Color"/>. It
    /// spans the whole meter, or half of it when the bar fills from the middle,
    /// which has it on both sides, going outward. The bar shows as much of it as
    /// it covers. Stripes keep their own angle and width.
    /// </summary>
    public readonly GradientSpec Gradient;

    /// <summary>Whether a meter was given a label, which an output without controls shows in its place.</summary>
    internal readonly bool HasLabel;

    private InputControl(string id, InputControlKind kind, double width, double margin, int rows, string text, string forced,
      IReadOnlyList<string> options, int selected, bool isChecked, double fill, TextAlignment alignment, string color, bool hasLabel, bool isDisabled = false, GradientSpec gradient = null)
    {
      Id = id;
      Kind = kind;
      WidthPercent = width;
      MarginLeftPercent = margin;
      Rows = rows;
      Text = text;
      ForcedText = forced;
      Options = options;
      Selected = selected;
      IsChecked = isChecked;
      FillPercent = fill;
      Alignment = alignment;
      Color = color;
      HasLabel = hasLabel;
      IsDisabled = isDisabled;
      Gradient = gradient;
    }

    /// <summary>How much text it holds.</summary>
    internal long Size
    {
      get
      {
        long size = (Text?.Length ?? 0) + (ForcedText?.Length ?? 0);
        if (Options != null)
          for (int i = 0; i < Options.Count; i++) size += Options[i].Length + 1;
        return size;
      }
    }

    /// <summary>A text field, or with <paramref name="rows"/> a text box.</summary>
    internal static InputControl TextEntry(string id, int? rows, double width, double margin, string text, string forced)
      => new InputControl(id, rows == null ? InputControlKind.TextField : InputControlKind.TextBox, width, margin, rows ?? 1, text, forced,
        null, -1, false, 0, TextAlignment.Left, null, false);

    internal static InputControl Dropdown(string id, IReadOnlyList<string> options, int selected)
      => new InputControl(id, InputControlKind.Dropdown, 0, 0, 0, null, null, options, selected, false, 0, TextAlignment.Left, null, false);

    internal static InputControl Checkbox(string id, bool isChecked, bool isDisabled = false)
      => new InputControl(id, InputControlKind.Checkbox, 0, 0, 0, null, null, null, -1, isChecked, 0, TextAlignment.Left, null, true, isDisabled);

    internal static InputControl Meter(string id, double width, double margin, double fill, TextAlignment alignment, string color, GradientSpec gradient, bool hasLabel)
      => new InputControl(id, InputControlKind.Meter, width, margin, 0, null, null, null, -1, false, fill, alignment, color, hasLabel, false, gradient);
  }
}
