using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// One macro call a changer was made from: the canonical name reference gives
  /// the changer, and the arguments as reference stores them. <c>(source:)</c>
  /// shows a changer from these (see <see cref="DisplaySource"/>).
  /// </summary>
  internal sealed class ChangerCall
  {
    internal readonly string Name;
    internal readonly List<HarloweValue> Arguments;

    internal ChangerCall(string name, List<HarloweValue> arguments)
    {
      Name = name;
      Arguments = arguments;
    }

    /// <summary>
    /// The call to <paramref name="macroName"/> with <paramref name="arguments"/>,
    /// under its canonical name. A few changers store their arguments changed,
    /// in <c>ts/macrolib/stylechangers.ts</c>: <c>(text-style:)</c>, the
    /// transition names, <c>(hook:)</c> and <c>(border:)</c> keep each name
    /// through <c>insensitiveName</c>, as in
    /// <c>new Changer(`text-style`, styleNames.map(insensitiveName))</c>,
    /// <c>(border-colour:)</c> keeps its colours' CSS, and
    /// <c>(live:)</c> keeps a delay only when it isn't 0
    /// (<c>delay ? [delay] : []</c>).
    /// </summary>
    internal static ChangerCall Of(string macroName, List<HarloweValue> arguments)
    {
      string name = MacroNames.CanonicalChangerName(macroName);
      var stored = new List<HarloweValue>(arguments.Count);
      for (int i = 0; i < arguments.Count; i++)
      {
        var argument = arguments[i];
        switch (name)
        {
          case "text-style":
          case "action":
          case "transition":
          case "transition-depart":
          case "transition-arrive":
          case "hook":
          case "border":
            if (argument.Kind == HarloweValueKind.String)
              argument = HarloweValue.OfString(InsensitiveName(argument.AsString));
            break;
          case "border-colour":
            if (argument.Kind == HarloweValueKind.Colour) argument = HarloweValue.OfString(argument.AsColour.ToCssString());
            break;
          case "live":
            if (argument.Kind == HarloweValueKind.Number && argument.AsNumber == 0) continue;
            break;
        }
        stored.Add(argument);
      }
      return new ChangerCall(name, stored);
    }

    /// <summary>Reference's <c>insensitiveName</c> in <c>ts/utils.ts</c>: lower case, without underscores or hyphens.</summary>
    internal static string InsensitiveName(string name)
    {
      var lower = name.ToLowerInvariant();
      var sb = new System.Text.StringBuilder(lower.Length);
      for (int i = 0; i < lower.Length; i++)
        if (lower[i] != '_' && lower[i] != '-') sb.Append(lower[i]);
      return sb.ToString();
    }
  }
}
