namespace Harlowe.Runtime
{
  /// <summary>
  /// How a page leaves or arrives when a command changes passage, on
  /// <see cref="RenderResult.Depart"/> and <see cref="RenderResult.Arrive"/>.
  ///
  /// <para>Immutable, with value equality.</para>
  /// </summary>
  public sealed class PassageTransition
  {
    /// <summary>One of Harlowe's transition names in lower case with hyphens removed, as in <see cref="StyleSpec.Transition"/>. <c>"instant"</c> shows or hides the page at once.</summary>
    public readonly string Name;

    /// <summary>Milliseconds it takes: 0 for <c>"instant"</c>, otherwise what <c>(transition-time:)</c> set, or 800.</summary>
    public readonly double Time;

    public PassageTransition(string name, double time)
    {
      Name = name ?? throw new System.ArgumentNullException(nameof(name));
      Time = time;
    }

    public override bool Equals(object obj)
      => obj is PassageTransition other && Name == other.Name && Time.Equals(other.Time);

    public override int GetHashCode() => (Name.GetHashCode() * 397) ^ Time.GetHashCode();
  }

  /// <summary>
  /// The two transitions of one change of passage, as <c>showPassage</c> in
  /// <c>ts/engine.ts</c> takes them from a command's <c>passageT8n</c>: a depart
  /// that defaults to <c>instant</c>, an arrive that defaults to
  /// <c>dissolve</c>, and a time for both.
  /// </summary>
  internal sealed class PassageMove
  {
    /// <summary>A command with no transition of its own, so both of Harlowe's defaults.</summary>
    public static readonly PassageMove Plain = new PassageMove(null, null, null);

    private const double DefaultTime = 800;

    /// <summary>Null when the host moved the story, and so knows how the page it's showing leaves.</summary>
    public readonly PassageTransition Depart;
    public readonly PassageTransition Arrive;

    public PassageMove(string depart, string arrive, double? time)
      : this(Make(depart ?? "instant", time), Make(arrive ?? "dissolve", time))
    {
    }

    private PassageMove(PassageTransition depart, PassageTransition arrive)
    {
      Depart = depart;
      Arrive = arrive;
    }

    // 3.3.9 leaves an instantly departing page in the document for the time set, but invisible.
    private static PassageTransition Make(string name, double? time)
      => new PassageTransition(name, name == "instant" ? 0 : time ?? DefaultTime);

    /// <summary>
    /// This move with <paramref name="next"/> straight after it, from a command in
    /// the passage it led to. That passage never shows, so the page before leaves
    /// by the first move and the last passage arrives by the last, as measured on
    /// 3.3.9. A null <paramref name="first"/> is the host's own.
    /// </summary>
    public static PassageMove Then(PassageMove first, PassageMove next) => new PassageMove(first?.Depart, next.Arrive);
  }
}
