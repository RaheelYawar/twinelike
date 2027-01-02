using System;
using System.Collections.Generic;
using System.Globalization;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(current-date:)</c>, <c>(current-time:)</c>, <c>(weekday:)</c> and
  /// <c>(monthday:)</c>, which read the clock the host can set as
  /// <see cref="StorySession.Now"/>. They're written as 3.3.9 writes them, in
  /// English whatever the player's language: <c>Thu Jan 01 1970</c>,
  /// <c>12:30 AM</c>, <c>Thursday</c>, <c>1</c>.
  /// </summary>
  public class DateMacro : IMacro
  {
    private readonly Func<DateTime, HarloweValue> _read;

    private DateMacro(string name, Func<DateTime, HarloweValue> read)
    {
      Name = name;
      _read = read;
    }

    public string Name { get; }
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => _read(context.Now?.Invoke() ?? DateTime.Now);

    public static DateMacro Date() => new DateMacro("current-date", now => Written(now, "ddd MMM dd yyyy"));

    public static DateMacro Time() => new DateMacro("current-time", now => Written(now, "h:mm tt"));

    public static DateMacro Weekday() => new DateMacro("weekday", now => Written(now, "dddd"));

    public static DateMacro Monthday() => new DateMacro("monthday", now => HarloweValue.OfNumber(now.Day));

    private static HarloweValue Written(DateTime now, string format) => HarloweValue.OfString(now.ToString(format, CultureInfo.InvariantCulture));
  }
}
