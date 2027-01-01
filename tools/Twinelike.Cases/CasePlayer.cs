using System;

namespace Twinelike.Cases
{
  /// <summary>
  /// Plays a file of cases and gives back what Twinelike shows, in the shape
  /// <c>tools/bench/record.mjs</c> writes for real Harlowe, so the two compare
  /// item by item whatever the player runs in.
  /// </summary>
  public static class CasePlayer
  {
    /// <summary>
    /// <paramref name="probe"/> is a suite's <c>probe</c> in <c>suites.json</c>,
    /// or <c>walks</c>, and <paramref name="style"/> its <c>style</c>, or null.
    /// A walk's story file is read with <paramref name="readFile"/>, which can be
    /// null for anything else. Returns null for a name it doesn't know.
    /// </summary>
    public static string Play(string probe, string cases, string style = null, Func<string, string> readFile = null)
    {
      var read = Json.Parse(cases);
      switch (probe)
      {
        case "markup": return Json.Write(Markup.Play(read, style ?? "markup"));
        case "clicks": return Json.Write(Steps.Clicks(read));
        case "nav": return Json.Write(Steps.Nav(read));
        case "live": return Json.Write(Steps.Live(read));
        case "styles": return Json.Write(Styles.Play(read));
        case "hover": return Json.Write(Styles.Play(read, hovered: true));
        case "spans": return Json.Write(Styles.Spans(read));
        case "link-t8n": return Json.Write(Styles.LinkTransitions(read));
        case "controls": return Json.Write(Controls.Play(read));
        case "moves": return Json.Write(Moves.Play(read));
        case "walks": return Json.Write(Walks.Play(read, readFile));
        default: return null;
      }
    }
  }
}
