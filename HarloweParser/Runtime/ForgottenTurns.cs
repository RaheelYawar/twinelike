using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The turns <c>(forget-undos:)</c> erased from the start of a
  /// <see cref="StorySession"/>'s timeline, flattened into one record, as
  /// reference flattens them into the timeline's first moment
  /// (<c>forgetUndos</c> in <c>ts/state.ts</c>, with <c>pastVisits</c> and
  /// <c>turns</c> in <c>ts/state/moment.ts</c>). The turns can't be returned to,
  /// but what they did stays: their variables, the random stream's position,
  /// their count for <c>turns</c>, and their visits for <c>visits</c> and
  /// <c>(history:)</c>. Host <see cref="Moment.TurnData"/> on them is dropped
  /// with them.
  ///
  /// <para>Public fields per the project's DTO style. A save writes it at the
  /// blob's root, stamped <see cref="Saving.SaveBlobVersion.ForgottenTurns"/>.</para>
  /// </summary>
  public class ForgottenTurns
  {
    /// <summary>How many turns were erased. <c>turns</c> counts them.</summary>
    public int Count;

    /// <summary>
    /// The passages each of the latest erased turns entered, oldest first: its
    /// resting passage, or its redirect trail. The visits of the
    /// <see cref="Count"/> minus <c>Visits.Count</c> turns before them were
    /// forgotten by <c>(forget-visits:)</c> for good, and are gone.
    /// </summary>
    public List<List<string>> Visits = new List<List<string>>();

    /// <summary>The <c>(forget-visits:)</c> count the erased turns had reached, which can no longer be undone. 0 when none ran.</summary>
    public int ForgetVisits;

    /// <summary>The story variables the erased turns left, by name. A variable they removed is absent.</summary>
    public Dictionary<string, HarloweValue> Store = new Dictionary<string, HarloweValue>();

    /// <summary>The type restrictions the erased turns put on story variables, by name.</summary>
    public Dictionary<string, HarloweValue> Types = new Dictionary<string, HarloweValue>();

    /// <summary>The seed at the end of the last erased turn that recorded one, or null.</summary>
    public string Seed;

    /// <summary>The random stream's position at the end of the last erased turn that drew, or null.</summary>
    public int? SeedIter;

    /// <summary>The passages the last erased turn to run <c>(mock-visits:)</c> named, or null.</summary>
    public List<string> MockVisits;

    /// <summary>The count the last erased turn to run <c>(mock-turns:)</c> gave, or null.</summary>
    public double? MockTurns;

    /// <summary>A copy to add more turns to, which leaves this one as it is.</summary>
    internal ForgottenTurns Copy() => new ForgottenTurns
    {
      Count = Count,
      Visits = new List<List<string>>(Visits),
      ForgetVisits = ForgetVisits,
      Store = new Dictionary<string, HarloweValue>(Store),
      Types = new Dictionary<string, HarloweValue>(Types),
      Seed = Seed,
      SeedIter = SeedIter,
      MockVisits = MockVisits,
      MockTurns = MockTurns,
    };
  }
}
