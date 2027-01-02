using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The text reference's <c>printBuiltinValue</c> in
  /// <c>ts/utils/operationutils.ts</c> makes of a value, which <c>(print:)</c>
  /// renders as markup and <c>(verbatim-print:)</c> shows as it is.
  ///
  /// <para>Written apart from <see cref="HarloweValue.ToHarloweString()"/>, which
  /// is what a value looks like once rendered. This is the markup before
  /// rendering, as 3.3.9 showed it: a changer is
  /// <c>`[A (text-style:) changer]`</c> with its verbatim backticks, a colour
  /// is a <c>&lt;tw-colour&gt;</c> element styled with
  /// <c>rgba(230,25,25,1);</c>, a datamap is an HTML table, and datamaps and
  /// datasets keep the order they were made in. 4.0's <c>toCSSString</c> puts
  /// spaces in the <c>rgba()</c> and no semicolon after it; this keeps 3.3.9's
  /// form under every profile.</para>
  ///
  /// <para>Bounded like <see cref="DisplaySource"/>: by nesting and by the
  /// render's remaining work budget.</para>
  /// </summary>
  internal sealed class PrintedText
  {
    private readonly StringBuilder _text = new StringBuilder();
    private readonly long _limit;
    private string _error;

    private PrintedText(long limit)
    {
      _limit = limit;
    }

    /// <summary>The printed text as a string, or an in-prose error. <paramref name="macro"/> names the macro in a budget error.</summary>
    internal static HarloweValue Of(HarloweValue value, string macro, MacroContext context)
    {
      var walker = new PrintedText(context == null ? long.MaxValue : context.RemainingRenderBudget);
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

    /// <summary>The printed text with no budget, or null when the value can't be printed. For tests and diagnostics.</summary>
    internal static string Of(HarloweValue value)
    {
      var walker = new PrintedText(long.MaxValue);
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
      if (depth >= HarloweValue.MaxPrintDepth) return Fail("This value is nested too deeply to print.");
      switch (value.Kind)
      {
        case HarloweValueKind.Number:
          return Write(HarloweValue.FormatNumber(value.AsNumber));
        case HarloweValueKind.String:
          return Write(value.AsString);
        case HarloweValueKind.Bool:
          return Write(value.AsBool ? "true" : "false");
        case HarloweValueKind.Array:
        case HarloweValueKind.Dataset:
        {
          var items = (List<HarloweValue>)value.Raw;
          for (int i = 0; i < items.Count; i++)
          {
            if (i > 0 && !Write(",")) return false;
            if (!Append(items[i], depth + 1)) return false;
          }
          return true;
        }
        case HarloweValueKind.Datamap:
        {
          if (!Write("<table class=datamap>")) return false;
          foreach (var entry in (Dictionary<DataName, HarloweValue>)value.Raw)
          {
            if (!Write("<tr><td>`") || !Write(entry.Key.Text) || !Write("`</td><td>`")) return false;
            if (!Append(entry.Value, depth + 1)) return false;
            if (!Write("`</td></tr>")) return false;
          }
          return Write("</table>");
        }
        case HarloweValueKind.Changer:
        {
          string name = value.AsChanger.DisplayName;
          return Write(name != null ? "`[A (" + name + ":) changer]`" : "`[A changer]`");
        }
        case HarloweValueKind.Command:
        {
          return Write("`" + value.AsCommand.PrintedName + "`");
        }
        case HarloweValueKind.Lambda:
          return Write("`[A lambda]`");
        case HarloweValueKind.Datatype:
          return Write("`" + ((DatatypeValue)value.Raw).ToPrintedString() + "`");
        case HarloweValueKind.TypedVar:
          return Write("`[A typed variable name]`");
        case HarloweValueKind.CustomMacro:
          return Write("`[" + ((CustomMacroValue)value.Raw).ObjectName + "]`");
        case HarloweValueKind.Colour:
          return Write("<tw-colour style='background-color:" + Css((ColourValue)value.Raw) + "'></tw-colour>");
        case HarloweValueKind.Gradient:
          return Write("<tw-colour style='background:" + ((GradientValue)value.Raw).Spec.Css + "'></tw-colour>");
        case HarloweValueKind.CodeHook:
          return Write(((CodeHookValue)value.Raw).InnerSource);
        case HarloweValueKind.Error:
          return Fail(value.ErrorMessage);
      }
      // Reference's fallback for a value with no print form, a hook name among them.
      return Fail("I don't know how to print this value yet.");
    }

    /// <summary>3.3.9's <c>toCSSString</c>: <c>rgba(r,g,b,a);</c>, with no spaces.</summary>
    private static string Css(ColourValue colour)
      => "rgba(" + HarloweValue.FormatNumber(colour.R) + "," + HarloweValue.FormatNumber(colour.G) + ","
        + HarloweValue.FormatNumber(colour.B) + "," + HarloweValue.FormatNumber(colour.A) + ");";
  }
}
