using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(dropdown: Bind, ...String) -> Command</c>: a menu of two or more
  /// options, which sets the variable to the one chosen. An empty string is a
  /// separator, and can't be the first or last. The variable first gets the
  /// first option as written, or with <c>2bind</c> stays at the one it holds.
  /// An option shows the text its markup makes, where an HTML tag is only text,
  /// and that's what the variable gets when the player chooses it, as in 3.3.9.
  ///
  /// <para>A <c>2bind</c> matches options as written, so setting the variable to
  /// <c>"//St//"</c> shows <c>St</c>, where 3.3.9 then shows none of them. An
  /// option isn't part of the page's text here, so a <c>(replace:)</c> can't
  /// change it.</para>
  /// </summary>
  public class DropdownMacro : IMacro, IControlMacro
  {
    public string Name => "dropdown";
    public int MinArgs => 2;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
    {
      var error = InputControls.CheckType(Name, args, 0, args[0].Kind == HarloweValueKind.VarBind, InputControls.BoundVariable);
      for (int i = 1; i < args.Count && error == null; i++)
        error = InputControls.CheckType(Name, args, i, args[i].Kind == HarloweValueKind.String, "a string");
      if (error != null) return error;
      if (args[1].AsString.Length == 0 || args[args.Count - 1].AsString.Length == 0)
        return HarloweValue.OfError("The first or last strings in a (dropdown:) can't be empty.");
      if (args.Count < 3)
        return HarloweValue.OfError("I need two or more strings to create a (dropdown:) menu, not just 1.");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => InputControls.Run(this, args, context);

    IInputControl IControlMacro.Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error)
    {
      var bind = args[0].AsVarBind;
      var options = new List<string>(args.Count - 1);
      long size = 0;
      for (int i = 1; i < args.Count; i++)
      {
        options.Add(args[i].AsString);
        size += MacroContext.LoopIterationCost + args[i].AsString.Length;
      }
      if (!context.TrySpendOnSplice(size))
      {
        error = HarloweValue.OfError(MacroContext.OverBudgetMessage);
        return null;
      }

      int first = bind.IsTwoWay ? Math.Max(0, IndexOf(options, InputControls.Get(bind, context))) : 0;
      error = InputControls.Set(bind, HarloweValue.OfString(options[first]), context);
      return error != null ? null : new Dropdown(bind, attached, options, first);
    }

    private static int IndexOf(List<string> options, HarloweValue value)
      => value.Kind == HarloweValueKind.String && value.AsString.Length > 0 ? options.IndexOf(value.AsString) : -1;

    private sealed class Dropdown : PageControl
    {
      private readonly List<string> _written;

      // The first place of each option, for a 2bind, whose variable can change thousands of times.
      private readonly Dictionary<string, int> _places = new Dictionary<string, int>();
      private readonly bool _isVerbatim;
      private IReadOnlyList<string> _shown;
      private int _selected;

      // The option the variable last matched. It isn't always the one chosen:
      // of two alike, a string names the first.
      private int _matched;

      public Dropdown(VarBindValue bind, Changer attached, List<string> options, int selected) : base(bind, null, attached)
      {
        _written = options;
        for (int i = 0; i < options.Count; i++)
          if (options[i].Length > 0 && !_places.ContainsKey(options[i])) _places.Add(options[i], i);
        _selected = _matched = selected;
        _isVerbatim = attached != null && attached.IsVerbatim;
      }

      protected override InputControl State => InputControl.Dropdown(Id, _shown, _selected);

      protected override void Prepare()
      {
        var shown = new string[_written.Count];
        for (int i = 0; i < shown.Length; i++)
        {
          shown[i] = IsSeparator(i) ? string.Empty : TextOf(_written[i]);
          if (shown[i].Length == 0 && !IsSeparator(i)) shown[i] = Blank;
        }
        _shown = Array.AsReadOnly(shown);
      }

      /// <summary>The text an option's markup makes, on one line, as a browser shows one.</summary>
      private string TextOf(string option)
      {
        var shown = new BufferedRenderOutput();
        if (!_isVerbatim) option = option.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        BodyRenderer.PrintLabel(option, shown, Context, _isVerbatim);
        var text = new StringBuilder();
        foreach (var entry in shown.Entries)
          if (entry.Kind == BufferedRenderOutput.Kind.Text || entry.Kind == BufferedRenderOutput.Kind.Link
              || entry.Kind == BufferedRenderOutput.Kind.Error) text.Append(entry.Content);
        return Trimmed(text);
      }

      private static string Trimmed(StringBuilder text)
      {
        var line = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
          char c = text[i];
          if (c != ' ' && c != '\n' && c != '\t' && c != '\r' && c != '\f') line.Append(c);
          else if (line.Length > 0 && line[line.Length - 1] != ' ') line.Append(' ');
        }
        if (line.Length > 0 && line[line.Length - 1] == ' ') line.Length--;
        return line.ToString();
      }

      /// <summary>An option with nothing to show, which can still be chosen, where an empty one is a separator.</summary>
      private const string Blank = " ";

      private bool IsSeparator(int index) => _written[index].Length == 0;

      public override bool Choose(int index)
      {
        if (index == _selected) return true;
        if (index < 0 || index >= _written.Count || IsSeparator(index)) return false;
        _selected = index;
        string chosen = _shown[index] == Blank ? string.Empty : _shown[index];
        if (PlaceOf(HarloweValue.OfString(chosen)) == index) _matched = index;
        Store(HarloweValue.OfString(chosen));
        return true;
      }

      public override void Activate()
      {
        int next = _selected;
        do next = (next + 1) % _written.Count;
        while (IsSeparator(next));
        Choose(next);
      }

      protected override bool IsNew(HarloweValue value)
      {
        int index = PlaceOf(value);
        return index >= 0 && index != _matched;
      }

      private int PlaceOf(HarloweValue value)
        => value.Kind == HarloweValueKind.String && _places.TryGetValue(value.AsString, out int index) ? index : -1;

      protected override void Take(HarloweValue value)
      {
        _selected = _matched = PlaceOf(value);
        Update();
      }
    }
  }
}
