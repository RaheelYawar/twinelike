using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(input: [Bind], [String], [String]) -> Command</c>, a text field, and
  /// <c>(input-box: [Bind], [String], [Number], [String]) -> Command</c>, one of
  /// several lines. The first string is a sizing line such as <c>"=XX="</c> or
  /// the text it starts with, and after a sizing line the last string is that
  /// text. A number is the box's height in lines, 3 if there's none. The
  /// variable is set to the text at once, and at every key after that.
  ///
  /// <para>With <c>2bind</c>, a string the variable already holds is the text
  /// instead, and the field shows whatever string it's set to later. In
  /// <c>(force-input:)</c> and <c>(force-input-box:)</c> the text is what the
  /// player is made to type, and starts hidden.</para>
  ///
  /// <para>Measured on 3.3.9. With a height but no string before it,
  /// <c>(input-box: bind $v, 5, "text")</c>, 3.3.9 makes a box of two lines and
  /// drops the text. Here it has five lines and the text.</para>
  /// </summary>
  public class TextFieldMacro : IMacro, IControlMacro
  {
    private const int DefaultRows = 3;

    private readonly bool _isForced;
    private readonly bool _isBox;

    public TextFieldMacro(string name, bool isForced, bool isBox)
    {
      Name = name;
      _isForced = isForced;
      _isBox = isBox;
    }

    public string Name { get; }
    public int MinArgs => _isForced || _isBox ? 1 : 0;
    public int MaxArgs => _isBox ? 4 : 3;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Read(args, out _);

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => InputControls.Run(this, args, context);

    /// <summary>What the arguments say. The text is null when none was given.</summary>
    private struct Parts
    {
      public VarBindValue Bind;
      public double MarginLeft, Width;
      public int Rows;
      public string Text;
    }

    private HarloweValue Read(List<HarloweValue> args, out Parts parts)
    {
      parts = new Parts { Width = 100, Rows = DefaultRows };
      int i = 0;
      if (args.Count > 0 && args[0].Kind == HarloweValueKind.VarBind) parts.Bind = args[i++].AsVarBind;

      if (i < args.Count && args[i].Kind == HarloweValueKind.String)
      {
        string first = args[i++].AsString;
        if (SizingLine.TryParse(first, out double marginLeft, out double width))
        {
          parts.MarginLeft = marginLeft;
          parts.Width = width;
        }
        else
        {
          parts.Text = first;
        }
      }
      else if (i < args.Count && i == 0)
      {
        return InputControls.CheckType(Name, args, 0, false, InputControls.BoundVariable + " or a string");
      }

      if (_isBox && i < args.Count && args[i].Kind == HarloweValueKind.Number)
      {
        if (!WholeNumbers.IsPositive(args[i]))
          return InputControls.CheckType(Name, args, i, false, "a positive whole number of lines");
        double rows = args[i++].AsNumber;
        parts.Rows = rows >= int.MaxValue ? int.MaxValue : (int)rows;
      }

      if (i < args.Count && args[i].Kind != HarloweValueKind.String)
        return InputControls.CheckType(Name, args, i, false, "a string");
      if (i < args.Count && parts.Text == null) parts.Text = args[i++].AsString;
      if (i < args.Count)
        return HarloweValue.OfError($"An incorrect combination of values was given to this ({Name}:) macro.");
      if (_isForced && parts.Text == null)
        return HarloweValue.OfError($"The ({Name}:) macro requires a string of text to forcibly input.");
      return null;
    }

    IInputControl IControlMacro.Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error)
    {
      Read(args, out var parts);
      // 3.3.9 gets stuck at a line break a field can't show, so a forced text has none.
      string whole = _isForced ? Fitting(parts.Text, _isBox) : parts.Text ?? string.Empty;
      string text = _isForced ? string.Empty : whole;
      error = null;
      if (parts.Bind != null)
      {
        var held = parts.Bind.IsTwoWay ? InputControls.Get(parts.Bind, context) : null;
        if (held != null && held.Kind == HarloweValueKind.String)
          text = _isForced ? CodePoints.First(whole, held.AsString.Length) : held.AsString;
        error = InputControls.Set(parts.Bind, HarloweValue.OfString(text), context);
        if (error != null) return null;
      }
      return new TextField(parts.Bind, attached, _isBox ? parts.Rows : (int?)null, parts.Width, parts.MarginLeft,
        text, _isForced ? whole : null);
    }

    /// <summary>A field of one line drops line breaks, as a browser's does. The variable keeps those it had.</summary>
    internal static string Fitting(string text, bool isBox)
    {
      text = text.Replace("\r\n", "\n").Replace('\r', '\n');
      return isBox ? text : BodyRenderer.WithoutLineBreaks(text);
    }

    private sealed class TextField : PageControl
    {
      private readonly int? _rows;
      private readonly double _width;
      private readonly double _marginLeft;
      private readonly string _forced;
      private string _text;

      public TextField(VarBindValue bind, Changer attached, int? rows, double width, double marginLeft, string text, string forced)
        : base(bind, null, attached)
      {
        _rows = rows;
        _width = width;
        _marginLeft = marginLeft;
        _forced = forced;
        _text = Fitting(text);
      }

      protected override InputControl State => InputControl.TextEntry(Id, _rows, _width, _marginLeft, _text, _forced);

      private string Fitting(string text) => TextFieldMacro.Fitting(text, _rows != null);

      public override bool EnterText(string text)
      {
        string typed = Fitting(text);
        _text = _forced == null ? typed : CodePoints.First(_forced, typed.Length);
        bool asTyped = _text == text;
        Store(HarloweValue.OfString(_text));
        return asTyped;
      }

      // Reference shows as much of a forced text as the variable's string is long.
      private string Shown(HarloweValue value) => _forced == null ? Fitting(value.AsString) : CodePoints.First(_forced, value.AsString.Length);

      protected override bool IsNew(HarloweValue value) => value.Kind == HarloweValueKind.String && Shown(value) != _text;

      protected override void Take(HarloweValue value)
      {
        _text = Shown(value);
        Update();
      }
    }
  }
}
