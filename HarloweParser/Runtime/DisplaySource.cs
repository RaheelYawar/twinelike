using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The Harlowe source that <c>(source:)</c> and <c>(verbatim-source:)</c>
  /// show for a value, written as reference's <c>toSource</c> in
  /// <c>ts/utils/operationutils.ts</c> writes it, measured on 3.3.9: no spaces
  /// between arguments, strings as <c>JSON.stringify</c> escapes them, numbers as
  /// JavaScript prints them, changers and commands under their canonical names,
  /// lambdas as written, and colours by name where one fits.
  ///
  /// <para>This isn't the save format, <see cref="HarloweValue.ToSource()"/>, which
  /// must read back exactly: 3.3.9's form drops a named colour's alpha, so
  /// <c>(rgba: 230, 25, 25, 0.5)</c> shows as <c>red</c>. A hook name nested in a
  /// value uses its save source, the same text. A command a custom macro made has
  /// no form here: reference shows the call that made it, which isn't kept.</para>
  ///
  /// <para>The walk stops at <see cref="MaxDepth"/> levels of nesting and at the
  /// render's remaining work budget, so a value that shares one array many times
  /// over can't build an unbounded string.</para>
  /// </summary>
  internal sealed class DisplaySource
  {
    /// <summary>How deeply nested a value may be shown, the save format's own limit.</summary>
    internal const int MaxDepth = 256;

    private readonly StringBuilder _text = new StringBuilder();
    private readonly long _limit;
    private string _error;

    private DisplaySource(long limit)
    {
      _limit = limit;
    }

    /// <summary>
    /// The value's source as a string, or an in-prose error. <paramref name="macro"/>
    /// names the macro in a budget error; with no <paramref name="context"/> the
    /// walk has no budget, as in tests.
    /// </summary>
    internal static HarloweValue Of(HarloweValue value, string macro, MacroContext context)
    {
      var walker = new DisplaySource(context == null ? long.MaxValue : context.RemainingRenderBudget);
      if (!walker.Append(value, 0))
      {
        // What was built before stopping was work all the same.
        context?.SpendUpTo(walker._text.Length);
        return HarloweValue.OfError(walker._error ?? $"({macro}:) stopped: " + MacroContext.OverBudgetMessage);
      }
      if (context != null)
      {
        var refused = Macros.ArrayMacroSupport.OverBudget(macro, context, walker._text.Length);
        if (refused != null) return refused;
      }
      return HarloweValue.OfString(walker._text.ToString());
    }

    /// <summary>The source with no budget, or null when the value has none. For tests and diagnostics.</summary>
    internal static string Of(HarloweValue value)
    {
      var walker = new DisplaySource(long.MaxValue);
      return walker.Append(value, 0) ? walker._text.ToString() : null;
    }

    private bool Write(string text)
    {
      _text.Append(text);
      return _text.Length <= _limit;
    }

    private bool Fail(string message)
    {
      _error = message;
      return false;
    }

    private bool Append(HarloweValue value, int depth)
    {
      if (depth >= MaxDepth) return Fail("This value is nested too deeply to show as source.");
      switch (value.Kind)
      {
        case HarloweValueKind.Number:
          return Write(Number(value.AsNumber));
        case HarloweValueKind.String:
          return Write(StringLiteral(value.AsString));
        case HarloweValueKind.Bool:
          return Write(value.AsBool ? "true" : "false");
        case HarloweValueKind.Array:
          return AppendList("(a:", (List<HarloweValue>)value.Raw, depth);
        case HarloweValueKind.Dataset:
          return AppendList("(ds:", Datasets.SpreadOrder((List<HarloweValue>)value.Raw), depth);
        case HarloweValueKind.Datamap:
          return AppendDatamap((Dictionary<DataName, HarloweValue>)value.Raw, depth);
        case HarloweValueKind.Changer:
          return AppendChanger(value.AsChanger, depth);
        case HarloweValueKind.Command:
          return AppendCommand(value.AsCommand, depth);
        case HarloweValueKind.Lambda:
        {
          var node = ((LambdaValue)value.Raw).Node;
          return Write(node.Source ?? new Twee.MarkupPrinter().Print(node));
        }
        case HarloweValueKind.Colour:
          return Write(Colour((ColourValue)value.Raw));
        case HarloweValueKind.Gradient:
          return Write(((GradientValue)value.Raw).ToSource(Colour));
        case HarloweValueKind.Datatype:
          return Write(((DatatypeValue)value.Raw).ToSource());
        case HarloweValueKind.CodeHook:
          return Write(((CodeHookValue)value.Raw).Source);
        case HarloweValueKind.VarBind:
          string bind = value.AsVarBind.ToSource();
          return bind != null ? Write(bind) : Fail($"I can't show {value.ObjectName} as source.");
        case HarloweValueKind.TypedVar:
          return AppendTypedVar((TypedVarValue)value.Raw, depth);
        case HarloweValueKind.CustomMacro:
          return AppendCustomMacro((CustomMacroValue)value.Raw, depth);
        case HarloweValueKind.HookName:
        {
          string saved = value.ToSource(depth);
          return saved != null ? Write(saved) : Fail($"I can't show {value.ObjectName} as source.");
        }
        case HarloweValueKind.Error:
          return Fail(value.ErrorMessage);
      }
      return Fail($"I can't show {value.ObjectName} as source.");
    }

    /// <summary><c>num-type _a</c>, with <c>...</c> before a spread one.</summary>
    private bool AppendTypedVar(TypedVarValue typed, int depth)
    {
      if (typed.IsRest && !Write("...")) return false;
      if (!Append(typed.Datatype, depth + 1)) return false;
      return Write("-type " + typed.VariableSource);
    }

    /// <summary><c>(macro:num-type _a,[…])</c> with the body as written, or <c>(partial:…)</c> with what it was given.</summary>
    private bool AppendCustomMacro(CustomMacroValue macro, int depth)
    {
      if (depth >= MaxDepth) return Fail("This value is nested too deeply to show as source.");
      if (macro.IsPartial)
      {
        if (!Write("(partial:")) return false;
        bool target = macro.PartialTarget != null
          ? AppendCustomMacro(macro.PartialTarget, depth + 1)
          : Write(StringLiteral(macro.PartialName));
        if (!target) return false;
        for (int i = 0; i < macro.PrefilledArgs.Count; i++)
        {
          if (!Write(",")) return false;
          if (!Append(macro.PrefilledArgs[i], depth + 1)) return false;
        }
        return Write(")");
      }
      if (!Write("(macro:")) return false;
      for (int i = 0; i < macro.Parameters.Count; i++)
      {
        if (!AppendTypedVar(macro.Parameters[i], depth + 1)) return false;
        if (!Write(",")) return false;
      }
      return Write(macro.Body.Source + ")");
    }

    private bool AppendList(string opener, List<HarloweValue> items, int depth)
    {
      if (!Write(opener)) return false;
      for (int i = 0; i < items.Count; i++)
      {
        if (i > 0 && !Write(",")) return false;
        if (!Append(items[i], depth + 1)) return false;
      }
      return Write(")");
    }

    /// <summary>Names in the save format's order, which is reference's <c>mapEntriesSorter</c>.</summary>
    private bool AppendDatamap(Dictionary<DataName, HarloweValue> map, int depth)
    {
      if (!Write("(dm:")) return false;
      var names = NaturalOrder.DatamapNames(map, equalNamesReversed: true);
      for (int i = 0; i < names.Count; i++)
      {
        if (i > 0 && !Write(",")) return false;
        var name = names[i];
        if (!Write(name.IsNumber ? Number(name.Number) : StringLiteral(name.Text))) return false;
        if (!Write(",")) return false;
        if (!Append(map[name], depth + 1)) return false;
      }
      return Write(")");
    }

    /// <summary>Each call the changer was made from, joined with <c>+</c>, as reference's changer <c>toSource</c> joins its composed changers.</summary>
    private bool AppendChanger(Changer changer, int depth)
    {
      var calls = changer.Calls;
      if (calls == null)
        return changer.Source != null ? Write(changer.Source) : Fail("I can't show this changer as source.");
      for (int i = 0; i < calls.Count; i++)
      {
        if (i > 0 && !Write("+")) return false;
        if (!AppendCall(calls[i].Name, calls[i].Arguments, depth)) return false;
      }
      return true;
    }

    private bool AppendCall(string name, List<HarloweValue> arguments, int depth)
    {
      if (!Write("(" + name + ":")) return false;
      if (arguments != null)
      {
        for (int i = 0; i < arguments.Count; i++)
        {
          if (i > 0 && !Write(",")) return false;
          if (!Append(arguments[i], depth + 1)) return false;
        }
      }
      return Write(")");
    }

    private bool AppendCommand(CommandValue command, int depth)
    {
      switch (command.Kind)
      {
        case CommandKind.Builtin:
          return AppendCall(BuiltinCommands.CanonicalName(command.BuiltinName), command.Arguments, depth);
        case CommandKind.Link:
        {
          var arguments = new List<HarloweValue> { HarloweValue.OfString(command.Link.Text) };
          if (!command.LinkHasOneArgument) arguments.Add(HarloweValue.OfString(command.Link.Target));
          return AppendCall("link-goto", arguments, depth);
        }
        case CommandKind.OutputData:
          return AppendCall("output-data", new List<HarloweValue> { command.Data }, depth);
        case CommandKind.RaiseError:
          return AppendCall("error", new List<HarloweValue> { command.Data }, depth);
      }
      // Reference shows the custom macro call that made it, which isn't kept here.
      return Fail("I can't show a command made by a custom macro as source.");
    }

    /// <summary>
    /// <c>JSON.stringify</c> of a number, as reference's <c>toSource</c> ends with:
    /// JavaScript's own form, so <c>1e+21</c> and <c>1e-7</c>, with minus zero as
    /// <c>0</c> and NaN or Infinity as <c>null</c>.
    /// </summary>
    internal static string Number(double d)
    {
      if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
      return HarloweValue.FormatNumber(d == 0 ? 0 : d);
    }

    /// <summary>
    /// <c>JSON.stringify</c> of a string: a quote, a backslash and the controls
    /// below U+0020 escaped, using <c>\b</c>, <c>\f</c>, <c>\n</c>, <c>\r</c> and
    /// <c>\t</c> where they exist, and a lone surrogate as <c>\udxxx</c>. Everything
    /// else stays as it is, U+2028, U+2029 and DEL included.
    /// </summary>
    internal static string StringLiteral(string s)
    {
      var sb = new StringBuilder(s.Length + 2);
      sb.Append('"');
      for (int i = 0; i < s.Length; i++)
      {
        char c = s[i];
        switch (c)
        {
          case '"': sb.Append("\\\""); break;
          case '\\': sb.Append("\\\\"); break;
          case '\b': sb.Append("\\b"); break;
          case '\f': sb.Append("\\f"); break;
          case '\n': sb.Append("\\n"); break;
          case '\r': sb.Append("\\r"); break;
          case '\t': sb.Append("\\t"); break;
          default:
            if (c < 0x20) AppendEscape(sb, c);
            else if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
              sb.Append(c).Append(s[i + 1]);
              i++;
            }
            else if (char.IsSurrogate(c)) AppendEscape(sb, c);
            else sb.Append(c);
            break;
        }
      }
      return sb.Append('"').ToString();
    }

    private static void AppendEscape(StringBuilder sb, char c)
      => sb.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Reference <c>colour.ts</c>'s <c>toSource</c>: <c>transparent</c> when
    /// alpha is 0; <c>(lch:…)</c> when the colour carries canonical LCH; else
    /// from the colour's HSL, <c>white</c>, <c>black</c> or <c>gray</c> for those
    /// grays, a named hue for the ten Harlowe colours at lightness 0.5 and
    /// saturation in [0.8, 0.804), and <c>(hsl:…)</c> otherwise. A named colour
    /// drops its alpha, as 3.3.9 does. A gray's hue is 0 here and in 3.3.9, where
    /// 4.0's <c>RGBtoHSL</c> starts it at NaN.
    /// </summary>
    internal static string Colour(ColourValue colour)
    {
      if (colour.A == 0) return "transparent";
      if (colour.HasLch)
      {
        var lchSb = new StringBuilder("(lch:");
        lchSb.Append(HarloweValue.FormatNumber(colour.LchL)).Append(',');
        lchSb.Append(HarloweValue.FormatNumber(colour.LchC)).Append(',');
        lchSb.Append(HarloweValue.FormatNumber(colour.LchH));
        if (colour.A != 1) lchSb.Append(',').Append(HarloweValue.FormatNumber(colour.A));
        return lchSb.Append(')').ToString();
      }
      var (h, s, l) = colour.ToHsl();
      if (l == 1 && h == 0 && s == 0) return "white";
      if (l == 0 && h == 0 && s == 0) return "black";
      if (l >= 0.5 && l < 0.5334 && s == 0) return "gray";
      if (l == 0.5 && s >= 0.8 && s < 0.8040)
      {
        string named = NamedHue(h);
        if (named != null) return named;
      }
      var sb = new StringBuilder("(hsl:");
      sb.Append(HarloweValue.FormatNumber(h)).Append(',');
      sb.Append(HarloweValue.FormatNumber(s)).Append(',');
      sb.Append(HarloweValue.FormatNumber(l));
      if (colour.A != 1) sb.Append(',').Append(HarloweValue.FormatNumber(colour.A));
      return sb.Append(')').ToString();
    }

    /// <summary>Reference's hue table in <c>Colour.toSource</c>, which "MUST line up with that in Markup.js".</summary>
    private static string NamedHue(double hue)
    {
      switch ((int)hue)
      {
        case 0: return "red";
        case 30: return "orange";
        case 60: return "yellow";
        case 90: return "lime";
        case 120: return "green";
        case 180: return "cyan";
        case 210: return "blue";
        case 240: return "navy";
        case 270: return "purple";
        case 300: return "magenta";
        default: return null;
      }
    }
  }
}
