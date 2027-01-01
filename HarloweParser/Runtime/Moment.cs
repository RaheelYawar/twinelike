using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// One turn on the session timeline — the unit <see cref="StorySession"/>'s
  /// <c>_past</c>/<c>_present</c>/<c>_future</c> stacks move between. A Moment
  /// records the game state for its turn: the resting passage, the forward delta
  /// of story (<c>$</c>) variables changed during the turn, the intra-turn
  /// redirect trail, and the PRNG position. Mirrors reference Harlowe's Moment
  /// (ts/state/moment.ts).
  ///
  /// <para>Public fields per the project's DTO style. The sparse <see cref="Seed"/>/
  /// <see cref="SeedIter"/> RNG state and the <see cref="Visits"/> redirect trail are
  /// recorded by the timeline; <c>visits</c>/<c>(history:)</c> are derived from the
  /// trails rather than snapshotted, and <see cref="ForgetVisits"/> records a
  /// <c>(forget-visits:)</c>, and <see cref="MockVisits"/> and
  /// <see cref="MockTurns"/> the debug-mode <c>(mock-visits:)</c> and
  /// <c>(mock-turns:)</c>. Turns <c>(forget-undos:)</c> erased leave the
  /// timeline for <see cref="ForgottenTurns"/>.</para>
  /// </summary>
  public class Moment
  {
    /// <summary>The turn's resting passage — where navigation and undo land. Equals the last redirect target when <see cref="Visits"/> is set.</summary>
    public string PassageName;

    /// <summary>
    /// Forward delta of story (<c>$</c>) variables changed during this turn —
    /// only the changed vars, not a full store clone. A null value records a
    /// variable <c>(move:)</c> removed. Flattened oldest-first to reconstruct full
    /// state on undo/redo/load. Captured when the turn leaves the present slot.
    /// </summary>
    public Dictionary<string, HarloweValue> StoreDelta;

    /// <summary>
    /// Type restrictions put on story variables during this turn, by name, or
    /// null if none were. Flattened alongside <see cref="StoreDelta"/>, so undoing
    /// the turn lifts them.
    /// </summary>
    public Dictionary<string, HarloweValue> TypeDelta;

    /// <summary>
    /// The ordered passages entered during this turn when it spanned more than one
    /// (an auto-<c>(goto:)</c> redirect chain): entry first, each redirect target
    /// following, ending at <see cref="PassageName"/>. Null for a plain
    /// single-passage turn (entered = just <see cref="PassageName"/>), which lets
    /// such a Moment compress to a bare passage name in a save blob. Feeds the
    /// derived <c>(history:)</c>/<c>visits</c>. (Wired in a later step.)
    /// </summary>
    public List<string> Visits;

    /// <summary>
    /// PRNG seed string in effect at the end of this turn: set on the first Moment,
    /// to the session's initial seed or to the one a <c>(seed:)</c> there set, and on
    /// any later turn whose <c>(seed:)</c> changed it; null otherwise. A turn starts
    /// from the most recent seed recorded before it, so a <c>(seed:)</c> takes effect
    /// where it is when the turn is replayed. (Reference files the same value under
    /// the next turn's Moment, its <c>present.seed</c> when the turn ends.)
    /// </summary>
    public string Seed;

    /// <summary>PRNG draw position recorded for this turn — set only when the turn drew a random number or reseeded, so a turn that did neither stays compressible (null). A reseed always stamps it, so a later turn never pairs the new seed with the old stream's position. Restored as the next turn's <em>start</em> position on undo/redo.</summary>
    public int? SeedIter;

    /// <summary>
    /// How many turns from the start of the game have their visits forgotten,
    /// as this turn's <c>(forget-visits:)</c> left it: reference's
    /// <c>forgetVisits</c>. Null when the turn ran none. The count in effect is
    /// the largest any turn so far recorded, so undoing the turn brings the
    /// visits back.
    /// </summary>
    public int? ForgetVisits;

    /// <summary>
    /// The passages this turn's <c>(mock-visits:)</c> last named, reference's
    /// <c>mockVisits</c>, or null when the turn ran none. The latest turn to set
    /// them decides, so undoing the turn brings back the earlier ones.
    /// </summary>
    public List<string> MockVisits;

    /// <summary>
    /// The count this turn's <c>(mock-turns:)</c> last gave, reference's
    /// <c>mockTurns</c>, or null when the turn ran none. The latest turn to set
    /// it decides. Whole and not negative, Infinity included.
    /// </summary>
    public double? MockTurns;

    /// <summary>
    /// Opaque host data attached to this turn through <see cref="StorySession.TurnData"/>,
    /// or null when the host attached none. Not part of reference Harlowe's Moment:
    /// the runtime never reads it and story code can't see it. It rides the timeline
    /// with its turn — through undo/redo, discarded with an abandoned redo branch, and
    /// round-tripped by save/load (a blob carrying any is stamped
    /// <see cref="Saving.SaveBlobVersion.TurnData"/>).
    /// </summary>
    public string TurnData;

    /// <summary>True once the turn has begun to render, or when it came from a save, so rendering it again is a replay. See <see cref="MacroCall.IsReplay"/>.</summary>
    internal bool Played;
  }
}
