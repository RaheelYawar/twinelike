using System.Collections.Generic;
using Harlowe.Ast.Expression;
using Harlowe.Parsing;
using Harlowe.Tokens;
using Harlowe.Twee;

namespace Harlowe.Runtime.Saving
{
  /// <summary>
  /// Converts Harlowe save state to and from a JSON blob. Two levels: a single
  /// <see cref="HarloweValue"/> ↔ Harlowe source (<see cref="Serialise(HarloweValue)"/>
  /// / <see cref="Deserialise(string, MacroRegistry, MacroContext)"/>), and a whole
  /// timeline ↔ blob (<see cref="SerialiseTimeline(IReadOnlyList{Moment}, Moment, string)"/> / <see cref="DeserialiseTimeline"/>).
  /// Source-based, matching reference Harlowe's variable store (<c>varscope.ts</c>
  /// saves each variable as <c>toSource(value)</c> and re-<c>eval</c>s it on load)
  /// rather than a tagged-JSON encoding; the blob layer reuses the project's
  /// <see cref="JsonWriter"/>/<see cref="JsonReader"/>.
  /// </summary>
  public static class SaveSerializer
  {
    /// <summary>
    /// Value → Harlowe source, or <c>null</c> when the value has no source form — an
    /// <see cref="HarloweValueKind.Error"/>, a changer, command or data name holding a
    /// non-finite number, or a Changer whose source was never stamped (see <see cref="HarloweValue.ToSource()"/>). A caller
    /// fails the save loudly on null rather than emitting unparseable source.
    /// </summary>
    public static string Serialise(HarloweValue value) => value?.ToSaveSource();

    /// <summary>
    /// Source → value: re-lex, parse, and evaluate the source back to a value.
    /// <paramref name="registry"/> supplies the macros that collection / changer
    /// source (<c>(a:…)</c>, <c>(dm:…)</c>, <c>(text-style:…)</c>, …) dispatches
    /// through; its <see cref="MacroRegistry.Context"/> is set to
    /// <paramref name="context"/> for the evaluation — the evaluator dispatches nested
    /// macro calls through the registry's context-less <c>Invoke</c>, which requires a
    /// non-null Context — and restored afterwards. A malformed or un-evaluable source
    /// yields an <see cref="HarloweValueKind.Error"/> value rather than throwing, so
    /// the caller surfaces it (our in-prose error policy).
    ///
    /// <para>The source is wrapped in a throwaway macro call so the tokenizer enters
    /// expression mode — top-level values like <c>"x"</c> or <c>42</c> lex as prose
    /// otherwise. The wrapper's name is consumed before argument parsing and never
    /// invoked; its single argument is the value expression.</para>
    ///
    /// <para>Re-lexed under <see cref="HarloweProfile.SaveFormat"/>, never the
    /// story's profile: the source came from <see cref="HarloweValue.ToSource()"/>,
    /// so it is engine-emitted and author compatibility policy has no bearing
    /// on it. A blob must read back the same way it was written, whatever
    /// major the story later declares.</para>
    /// </summary>
    public static HarloweValue Deserialise(string source, MacroRegistry registry, MacroContext context)
    {
      if (source == null) return HarloweValue.OfError("missing save value");
      if (registry == null) return HarloweValue.OfError("no macro registry for deserialisation");

      IExpressionNode node;
      try
      {
        string wrapped = "(v:" + source + ")";
        var tokens = new HarloweTokenizer(HarloweProfile.SaveFormat).Tokenize(wrapped);
        // The cursor gets the text too, so a code hook in the value keeps its source.
        var cursor = new TokenCursor(tokens, wrapped);
        cursor.Advance(); // consume the wrapper's MacroOpen so the parser is in expression mode
        var args = new HarloweExpressionParser().ParseArgumentList(cursor, false);
        if (args.Count != 1)
          return HarloweValue.OfError("save value did not parse to a single expression");
        node = args[0];
      }
      catch (HarloweParseException ex)
      {
        return HarloweValue.OfError("malformed save value: " + ex.Message);
      }

      var prior = registry.Context;
      int priorDepth = registry.EvaluationDepth;
      registry.Context = context;
      try
      {
        var evaluator = new ExpressionEvaluator(context?.Store, context?.EvaluationContext, registry, context?.Rng, HarloweProfile.SaveFormat)
        {
          ReparseCodeHooks = true,
        };
        return evaluator.Evaluate(node);
      }
      catch (System.Exception ex)
      {
        // The evaluator is meant to return Error values, never throw — but this is the
        // load boundary re-evaluating possibly-tampered blob source, so degrade any
        // unexpected throw (a buggy macro, or a var-ref behind a null store) to one
        // in-prose error rather than letting it crash the whole load. Mirrors the
        // parse guard above, honouring the non-throwing contract end to end.
        return HarloweValue.OfError("could not evaluate save value: " + ex.Message);
      }
      finally
      {
        registry.Context = prior;
        // A throw above skips the evaluator's own decrement.
        registry.EvaluationDepth = priorDepth;
      }
    }

    // ===== Timeline ↔ blob =====

    /// <summary>
    /// Serialise a timeline (completed turns <paramref name="past"/> then the live
    /// <paramref name="present"/>) to a JSON blob: a <see cref="SaveBlobVersion"/>
    /// wrapper around a moments array. The redo future is deliberately excluded — it
    /// lies ahead of the present and isn't part of saved history. Each moment with no
    /// variable changes, redirect trail, recorded RNG state, or turn data compresses to a bare
    /// passage-name string (reference's <c>#isEmpty()</c>); otherwise it's an object.
    /// Returns <c>null</c> if any stored value has no source form (a non-finite
    /// number, an unstamped changer, …) so the caller can fail the save loudly.
    ///
    /// <para>The blob is stamped with the lowest <see cref="SaveBlobVersion"/> that
    /// can represent it: <see cref="SaveBlobVersion.Mocks"/> when any turn or erased
    /// turn ran <c>(mock-visits:)</c>/<c>(mock-turns:)</c>,
    /// <see cref="SaveBlobVersion.ForgottenTurns"/> when turns were erased or forgot
    /// visits, <see cref="SaveBlobVersion.Seeds"/> when a turn reseeded (see the
    /// overload that takes the initial seed),
    /// <see cref="SaveBlobVersion.TypeRestrictions"/> when a saved turn restricted a
    /// variable's type, <see cref="SaveBlobVersion.DeletedVariables"/> when one
    /// removed a variable, <see cref="SaveBlobVersion.TurnData"/> when one carries
    /// host <see cref="Moment.TurnData"/>, and
    /// <see cref="SaveBlobVersion.Original"/> otherwise — so a timeline using
    /// none of them serialises byte-identically to builds that predate them.</para>
    /// </summary>
    public static string SerialiseTimeline(IReadOnlyList<Moment> past, Moment present)
      => SerialiseTimeline(past, present, null);

    /// <summary>
    /// <see cref="SerialiseTimeline(IReadOnlyList{Moment}, Moment)"/> for a session
    /// whose first turn started from <paramref name="initialSeed"/>. Each
    /// <see cref="Moment.Seed"/> is the seed at its turn's end, so when a
    /// <c>(seed:)</c> in the first turn changed it, the blob also records
    /// <paramref name="initialSeed"/> at its root, as <see cref="DeserialiseResult.InitialSeed"/>
    /// reads it back, and is stamped <see cref="SaveBlobVersion.Seeds"/>, as it is
    /// when any later turn reseeded.
    /// </summary>
    public static string SerialiseTimeline(IReadOnlyList<Moment> past, Moment present, string initialSeed)
      => SerialiseTimeline(past, present, initialSeed, null);

    /// <summary>
    /// <see cref="SerialiseTimeline(IReadOnlyList{Moment}, Moment, string)"/> for a
    /// session whose <c>(forget-undos:)</c> erased <paramref name="forgotten"/> from
    /// the start of its timeline. They are written at the root, under
    /// <c>forgotten</c>, as <see cref="DeserialiseResult.Forgotten"/> reads them
    /// back, and the blob is stamped <see cref="SaveBlobVersion.ForgottenTurns"/>
    /// (or <see cref="SaveBlobVersion.Mocks"/> when mock calls are present),
    /// as it is when a turn ran <c>(forget-visits:)</c>.
    /// </summary>
    public static string SerialiseTimeline(IReadOnlyList<Moment> past, Moment present, string initialSeed, ForgottenTurns forgotten)
    {
      var moments = new List<object>();
      bool hasTurnData = false;
      bool hasDeletion = false;
      bool hasTypes = false;
      if (past != null)
        for (int i = 0; i < past.Count; i++)
        {
          var m = SerialiseMoment(past[i], false);
          if (m == null) return null;
          moments.Add(m);
          if (past[i].TurnData != null) hasTurnData = true;
          if (RemovesAVariable(past[i])) hasDeletion = true;
          if (past[i].TypeDelta != null && past[i].TypeDelta.Count > 0) hasTypes = true;
        }
      if (present != null)
      {
        // A present saved after an undo keeps its record. An empty "vars" marks
        // one that set nothing, so a load doesn't take it for a turn to play.
        var m = SerialiseMoment(present, present.StoreDelta != null);
        if (m == null) return null;
        moments.Add(m);
        if (present.TurnData != null) hasTurnData = true;
        if (RemovesAVariable(present)) hasDeletion = true;
        if (present.TypeDelta != null && present.TypeDelta.Count > 0) hasTypes = true;
      }

      // Only the first turn holds a seed unless one reseeded; the first turn's
      // own seed differs from the one it started from only when it reseeded.
      var first = past != null && past.Count > 0 ? past[0] : present;
      bool writeInitialSeed = initialSeed != null && first != null && first.Seed != initialSeed;
      bool hasReseed = writeInitialSeed;
      if (past != null)
        for (int i = 1; i < past.Count; i++) if (past[i].Seed != null) hasReseed = true;
      if (present != null && present != first && present.Seed != null) hasReseed = true;

      bool hasForgetting = forgotten != null && forgotten.Count > 0;
      if (past != null)
        for (int i = 0; i < past.Count; i++) if (past[i].ForgetVisits.HasValue) hasForgetting = true;
      if (present != null && present.ForgetVisits.HasValue) hasForgetting = true;

      bool hasMocks = forgotten != null && forgotten.Count > 0 && HasMocks(forgotten.MockVisits, forgotten.MockTurns);
      if (past != null)
        for (int i = 0; i < past.Count; i++) if (HasMocks(past[i].MockVisits, past[i].MockTurns)) hasMocks = true;
      if (present != null && HasMocks(present.MockVisits, present.MockTurns)) hasMocks = true;

      int version = hasMocks ? SaveBlobVersion.Mocks
        : hasForgetting ? SaveBlobVersion.ForgottenTurns
        : hasReseed ? SaveBlobVersion.Seeds
        : hasTypes ? SaveBlobVersion.TypeRestrictions
        : hasDeletion ? SaveBlobVersion.DeletedVariables
        : hasTurnData ? SaveBlobVersion.TurnData
        : SaveBlobVersion.Original;
      var root = new Dictionary<string, object>
      {
        { "version", (long)version },
        { "moments", moments },
      };
      if (writeInitialSeed) root["seed"] = initialSeed;
      if (forgotten != null && forgotten.Count > 0)
      {
        var erased = SerialiseForgotten(forgotten);
        if (erased == null) return null;
        root["forgotten"] = erased;
      }
      return new JsonWriter().Write(root);
    }

    private static bool HasMocks(List<string> visits, double? turns) => visits != null || turns.HasValue;

    /// <summary>
    /// A <c>(mock-turns:)</c> count as JSON: a number, or the string
    /// <c>"Infinity"</c>, which JSON has no number for.
    /// </summary>
    private static object MockTurnsJson(double turns)
      => double.IsPositiveInfinity(turns) ? (object)"Infinity" : turns;

    /// <summary>Writes a turn's or the erased turns' mock calls into <paramref name="obj"/>.</summary>
    private static void WriteMocks(Dictionary<string, object> obj, List<string> visits, double? turns)
    {
      if (visits != null)
      {
        var list = new List<object>(visits.Count);
        for (int i = 0; i < visits.Count; i++) list.Add(visits[i]);
        obj["mockVisits"] = list;
      }
      if (turns.HasValue) obj["mockTurns"] = MockTurnsJson(turns.Value);
    }

    /// <summary>
    /// Reads <c>mockVisits</c> and <c>mockTurns</c> from <paramref name="obj"/>,
    /// either one absent leaving its value null. Returns the error, or null.
    /// </summary>
    private static string ReadMocks(Dictionary<string, object> obj, HarloweStory story, out List<string> visits, out double? turns)
    {
      visits = null;
      turns = null;
      if (obj.TryGetValue("mockVisits", out var visitsObj))
      {
        if (!(visitsObj is List<object> list) || list.Count == 0) return "mock visits are malformed";
        visits = new List<string>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
          if (!(list[i] is string passage)) return "mock visits are malformed";
          if (story.GetPassage(passage) == null) return $"saved passage '{passage}' no longer exists";
          visits.Add(passage);
        }
      }
      if (obj.TryGetValue("mockTurns", out var turnsObj))
      {
        if (turnsObj is string text && text == "Infinity") turns = double.PositiveInfinity;
        else if (turnsObj is double number && number >= 0 && number == System.Math.Floor(number)) turns = number;
        else return "mock turns are malformed";
      }
      return null;
    }

    /// <summary>The turns <c>(forget-undos:)</c> erased → an object; null if a value can't be serialised.</summary>
    private static Dictionary<string, object> SerialiseForgotten(ForgottenTurns forgotten)
    {
      var obj = new Dictionary<string, object> { { "count", (long)forgotten.Count } };
      var visits = new List<object>(forgotten.Visits.Count);
      for (int i = 0; i < forgotten.Visits.Count; i++)
      {
        var turn = new List<object>(forgotten.Visits[i].Count);
        for (int j = 0; j < forgotten.Visits[i].Count; j++) turn.Add(forgotten.Visits[i][j]);
        visits.Add(turn);
      }
      obj["visits"] = visits;
      if (forgotten.ForgetVisits > 0) obj["forgetVisits"] = (long)forgotten.ForgetVisits;
      var vars = SerialiseValues(forgotten.Store);
      var types = SerialiseValues(forgotten.Types);
      if (vars == null || types == null) return null;
      if (vars.Count > 0) obj["vars"] = vars;
      if (types.Count > 0) obj["types"] = types;
      if (forgotten.Seed != null) obj["seed"] = forgotten.Seed;
      if (forgotten.SeedIter.HasValue) obj["seedIter"] = (long)forgotten.SeedIter.Value;
      WriteMocks(obj, forgotten.MockVisits, forgotten.MockTurns);
      return obj;
    }

    /// <summary>Values by name → their source by name; null if one has no source form.</summary>
    private static Dictionary<string, object> SerialiseValues(Dictionary<string, HarloweValue> values)
    {
      var result = new Dictionary<string, object>();
      foreach (var kv in values)
      {
        string src = Serialise(kv.Value);
        if (src == null) return null;
        result[kv.Key] = src;
      }
      return result;
    }

    private static bool RemovesAVariable(Moment m)
    {
      if (m.StoreDelta == null) return false;
      foreach (var kv in m.StoreDelta)
        if (kv.Value == null) return true;
      return false;
    }

    /// <summary>
    /// One moment → a compressed passage-name string or a full object; null if a
    /// value can't be serialised. <paramref name="keepRecord"/> writes an empty
    /// delta as an empty <c>"vars"</c> rather than leaving it out.
    /// </summary>
    private static object SerialiseMoment(Moment m, bool keepRecord)
    {
      bool hasVars = m.StoreDelta != null && (m.StoreDelta.Count > 0 || keepRecord);
      bool hasVisits = m.Visits != null && m.Visits.Count > 0;
      bool hasSeed = m.Seed != null;
      bool hasSeedIter = m.SeedIter.HasValue;
      bool hasTurnData = m.TurnData != null;
      bool hasTypes = m.TypeDelta != null && m.TypeDelta.Count > 0;
      bool hasForgetVisits = m.ForgetVisits.HasValue;
      bool hasMocks = HasMocks(m.MockVisits, m.MockTurns);

      if (!hasVars && !hasVisits && !hasSeed && !hasSeedIter && !hasTurnData && !hasTypes && !hasForgetVisits && !hasMocks)
        return m.PassageName ?? string.Empty;

      var obj = new Dictionary<string, object> { { "passage", m.PassageName ?? string.Empty } };
      if (hasTypes)
      {
        var types = new Dictionary<string, object>();
        foreach (var kv in m.TypeDelta)
        {
          string src = Serialise(kv.Value);
          if (src == null) return null;
          types[kv.Key] = src;
        }
        obj["types"] = types;
      }
      if (hasVars)
      {
        var vars = new Dictionary<string, object>();
        foreach (var kv in m.StoreDelta)
        {
          if (kv.Value == null) { vars[kv.Key] = null; continue; } // removed by (move:)
          string src = Serialise(kv.Value);
          if (src == null) return null; // value has no source form → fail the whole save
          vars[kv.Key] = src;
        }
        obj["vars"] = vars;
      }
      if (hasVisits)
      {
        var visits = new List<object>(m.Visits.Count);
        for (int i = 0; i < m.Visits.Count; i++) visits.Add(m.Visits[i]);
        obj["visits"] = visits;
      }
      if (hasSeed) obj["seed"] = m.Seed;
      if (hasSeedIter) obj["seedIter"] = (long)m.SeedIter.Value;
      if (hasTurnData) obj["turnData"] = m.TurnData;
      if (hasForgetVisits) obj["forgetVisits"] = (long)m.ForgetVisits.Value;
      WriteMocks(obj, m.MockVisits, m.MockTurns);
      return obj;
    }

    /// <summary>
    /// Parse a blob back into a timeline, validating against <paramref name="story"/>
    /// (every referenced passage must still exist) and re-evaluating each saved value
    /// through <paramref name="registry"/>/<paramref name="context"/>. Atomic: a
    /// malformed blob, a newer format version, a vanished passage, or an
    /// un-restorable value yields a <see cref="DeserialiseResult"/> with
    /// <see cref="DeserialiseResult.Error"/> set and nothing half-built. On success
    /// the blob's last moment is the <see cref="DeserialiseResult.Present"/> and the
    /// rest are <see cref="DeserialiseResult.Past"/>.
    /// </summary>
    public static DeserialiseResult DeserialiseTimeline(string blob, HarloweStory story, MacroRegistry registry, MacroContext context)
    {
      if (blob == null) return Fail("empty save data");
      if (story == null) return Fail("no story to load into");

      object root;
      try { root = new JsonReader().Read(blob); }
      catch (HarloweParseException ex) { return Fail("corrupt save data: " + ex.Message); }

      if (!(root is Dictionary<string, object> dict)) return Fail("save data is not an object");
      if (!dict.TryGetValue("version", out var vObj) || !(vObj is double vNum))
        return Fail("save data has no version");
      // Compare the double directly — (int)vNum on an out-of-range value (e.g. 1e20)
      // is unspecified in C# and can wrap to a value that slips past this gate.
      if (vNum > SaveBlobVersion.Current)
        return Fail($"save data is from a newer version ({HarloweValue.FormatNumber(vNum)} > {SaveBlobVersion.Current})");
      if (!dict.TryGetValue("moments", out var mObj) || !(mObj is List<object> momentList) || momentList.Count == 0)
        return Fail("save data has no moments");

      bool allowDeletions = vNum >= SaveBlobVersion.DeletedVariables;
      bool allowTypes = vNum >= SaveBlobVersion.TypeRestrictions;
      var moments = new List<Moment>(momentList.Count);
      for (int i = 0; i < momentList.Count; i++)
      {
        var parsed = DeserialiseMoment(momentList[i], story, registry, context, allowDeletions, allowTypes, out string error);
        if (error != null) return Fail(error);
        moments.Add(parsed);
      }

      string initialSeed = null;
      if (dict.TryGetValue("seed", out var seedObj))
      {
        if (!(seedObj is string seedText)) return Fail("save data's seed is not a string");
        initialSeed = seedText;
      }
      ForgottenTurns forgotten = null;
      if (dict.TryGetValue("forgotten", out var forgottenObj))
      {
        forgotten = DeserialiseForgotten(forgottenObj, story, registry, context, out string error);
        if (error != null) return Fail(error);
      }
      var result = new DeserialiseResult
      {
        Present = moments[moments.Count - 1],
        Past = new List<Moment>(moments.Count - 1),
        InitialSeed = initialSeed,
        Forgotten = forgotten,
      };
      // A past turn has finished, so it has a record even when the blob holds its
      // passage alone. Without one, leaving it after an undo with no render would
      // record it again from the live state, losing the seed it set.
      for (int i = 0; i < moments.Count - 1; i++)
      {
        if (moments[i].StoreDelta == null) moments[i].StoreDelta = new Dictionary<string, HarloweValue>();
        result.Past.Add(moments[i]);
      }
      return result;
    }

    /// <summary>One blob moment → a <see cref="Moment"/>, or null with <paramref name="error"/> set on any validation/value failure.</summary>
    private static Moment DeserialiseMoment(object raw, HarloweStory story, MacroRegistry registry, MacroContext context, bool allowDeletions, bool allowTypes, out string error)
    {
      error = null;

      if (raw is string compressedPassage)
      {
        if (story.GetPassage(compressedPassage) == null)
        { error = $"saved passage '{compressedPassage}' no longer exists"; return null; }
        return new Moment { PassageName = compressedPassage };
      }

      if (!(raw is Dictionary<string, object> obj)) { error = "malformed moment in save data"; return null; }

      if (!obj.TryGetValue("passage", out var pObj) || !(pObj is string passage))
      { error = "moment is missing its passage name"; return null; }
      if (story.GetPassage(passage) == null)
      { error = $"saved passage '{passage}' no longer exists"; return null; }

      var moment = new Moment { PassageName = passage };

      if (obj.TryGetValue("vars", out var varsObj))
      {
        if (!(varsObj is Dictionary<string, object> varsDict)) { error = "moment variables are malformed"; return null; }
        moment.StoreDelta = new Dictionary<string, HarloweValue>();
        foreach (var kv in varsDict)
        {
          if (kv.Value == null && allowDeletions) { moment.StoreDelta[kv.Key] = null; continue; }
          if (!(kv.Value is string src)) { error = $"variable '{kv.Key}' is not a source string"; return null; }
          var value = Deserialise(src, registry, context);
          if (value.IsError) { error = $"could not restore variable '{kv.Key}': {value.ErrorMessage}"; return null; }
          // A custom macro's name is how its errors refer to it, and it isn't in the source.
          if (value.Kind == HarloweValueKind.CustomMacro) value.AsCustomMacro.KnownName = "$" + kv.Key;
          moment.StoreDelta[kv.Key] = value;
        }
      }

      if (obj.TryGetValue("types", out var typesObj))
      {
        if (!allowTypes || !(typesObj is Dictionary<string, object> typesDict))
        { error = "moment type restrictions are malformed"; return null; }
        moment.TypeDelta = new Dictionary<string, HarloweValue>();
        foreach (var kv in typesDict)
        {
          if (!(kv.Value is string src)) { error = $"the type of variable '{kv.Key}' is not a source string"; return null; }
          var type = Deserialise(src, registry, context);
          if (type.IsError) { error = $"could not restore the type of variable '{kv.Key}': {type.ErrorMessage}"; return null; }
          moment.TypeDelta[kv.Key] = type;
        }
      }

      if (obj.TryGetValue("visits", out var visitsObj))
      {
        if (!(visitsObj is List<object> visitsList)) { error = "moment redirect trail is malformed"; return null; }
        moment.Visits = new List<string>(visitsList.Count);
        for (int i = 0; i < visitsList.Count; i++)
        {
          if (!(visitsList[i] is string v)) { error = "redirect trail entry is not a passage name"; return null; }
          if (story.GetPassage(v) == null) { error = $"saved passage '{v}' no longer exists"; return null; }
          moment.Visits.Add(v);
        }
      }

      if (obj.TryGetValue("seed", out var seedObj))
      {
        if (!(seedObj is string seed)) { error = "moment RNG seed is malformed"; return null; }
        moment.Seed = seed;
      }
      if (obj.TryGetValue("seedIter", out var iterObj))
      {
        if (!(iterObj is double iterNum)) { error = "moment RNG position is malformed"; return null; }
        // A draw count is a non-negative int; reject out-of-range before the cast
        // (unspecified for an out-of-range double) so a corrupt blob can't feed
        // garbage into the RNG restore.
        if (iterNum < 0 || iterNum > int.MaxValue) { error = "moment RNG position is out of range"; return null; }
        moment.SeedIter = (int)iterNum;
      }

      if (obj.TryGetValue("turnData", out var turnDataObj))
      {
        if (!(turnDataObj is string turnData)) { error = "moment turn data is malformed"; return null; }
        moment.TurnData = turnData;
      }

      if (obj.TryGetValue("forgetVisits", out var forgetObj))
      {
        if (!TryReadCount(forgetObj, out int forget)) { error = "moment forgotten visits are malformed"; return null; }
        moment.ForgetVisits = forget;
      }

      error = ReadMocks(obj, story, out moment.MockVisits, out moment.MockTurns);
      if (error != null) return null;

      return moment;
    }

    /// <summary>A non-negative whole number that fits an int, as JSON gives it.</summary>
    private static bool TryReadCount(object raw, out int count)
    {
      count = 0;
      if (!(raw is double number) || number < 0 || number > int.MaxValue || number != System.Math.Floor(number)) return false;
      count = (int)number;
      return true;
    }

    /// <summary>The root's <c>forgotten</c> object → <see cref="ForgottenTurns"/>, or null with <paramref name="error"/> set.</summary>
    private static ForgottenTurns DeserialiseForgotten(object raw, HarloweStory story, MacroRegistry registry, MacroContext context, out string error)
    {
      error = null;
      const string malformed = "save data's forgotten turns are malformed";
      if (!(raw is Dictionary<string, object> obj)) { error = malformed; return null; }
      var forgotten = new ForgottenTurns();
      if (!obj.TryGetValue("count", out var countObj) || !TryReadCount(countObj, out forgotten.Count))
      { error = malformed; return null; }
      if (!obj.TryGetValue("visits", out var visitsObj) || !(visitsObj is List<object> visits) || visits.Count > forgotten.Count)
      { error = malformed; return null; }
      for (int i = 0; i < visits.Count; i++)
      {
        if (!(visits[i] is List<object> turn) || turn.Count == 0) { error = malformed; return null; }
        var entered = new List<string>(turn.Count);
        for (int j = 0; j < turn.Count; j++)
        {
          if (!(turn[j] is string passage)) { error = malformed; return null; }
          if (story.GetPassage(passage) == null) { error = $"saved passage '{passage}' no longer exists"; return null; }
          entered.Add(passage);
        }
        forgotten.Visits.Add(entered);
      }
      if (obj.TryGetValue("forgetVisits", out var forgetObj) && !TryReadCount(forgetObj, out forgotten.ForgetVisits))
      { error = malformed; return null; }
      if (obj.TryGetValue("vars", out var varsObj))
      {
        if (!(varsObj is Dictionary<string, object> vars)) { error = malformed; return null; }
        foreach (var kv in vars)
        {
          if (!(kv.Value is string src)) { error = $"variable '{kv.Key}' is not a source string"; return null; }
          var value = Deserialise(src, registry, context);
          if (value.IsError) { error = $"could not restore variable '{kv.Key}': {value.ErrorMessage}"; return null; }
          if (value.Kind == HarloweValueKind.CustomMacro) value.AsCustomMacro.KnownName = "$" + kv.Key;
          forgotten.Store[kv.Key] = value;
        }
      }
      if (obj.TryGetValue("types", out var typesObj))
      {
        if (!(typesObj is Dictionary<string, object> types)) { error = malformed; return null; }
        foreach (var kv in types)
        {
          if (!(kv.Value is string src)) { error = $"the type of variable '{kv.Key}' is not a source string"; return null; }
          var type = Deserialise(src, registry, context);
          if (type.IsError) { error = $"could not restore the type of variable '{kv.Key}': {type.ErrorMessage}"; return null; }
          forgotten.Types[kv.Key] = type;
        }
      }
      if (obj.TryGetValue("seed", out var seedObj))
      {
        if (!(seedObj is string seed)) { error = malformed; return null; }
        forgotten.Seed = seed;
      }
      if (obj.TryGetValue("seedIter", out var iterObj))
      {
        if (!TryReadCount(iterObj, out int iter)) { error = malformed; return null; }
        forgotten.SeedIter = iter;
      }
      error = ReadMocks(obj, story, out forgotten.MockVisits, out forgotten.MockTurns);
      if (error != null) return null;
      return forgotten;
    }

    private static DeserialiseResult Fail(string error) => new DeserialiseResult { Error = error };
  }
}
