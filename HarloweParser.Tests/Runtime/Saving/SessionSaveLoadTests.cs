using System.Text;
using Harlowe.Runtime;
using Harlowe.Runtime.Saving;
using Xunit;

namespace Harlowe.Tests.Runtime.Saving
{
  /// <summary>End-to-end tests of the session save/load engine surface over a real timeline.</summary>
  public class SessionSaveLoadTests
  {
    private static HarloweStory Story(params string[] bodies)
    {
      var sb = new StringBuilder();
      sb.Append("<html><body><tw-storydata name=\"T\" startnode=\"1\" ifid=\"TEST-IFID\" creator=\"\" creator-version=\"\">");
      for (int i = 0; i < bodies.Length; i++)
        sb.Append($"<tw-passagedata pid=\"{i + 1}\" name=\"P{i + 1}\" tags=\"\">{bodies[i]}</tw-passagedata>");
      sb.Append("</tw-storydata></body></html>");
      return new HarloweStory(sb.ToString());
    }

    [Fact]
    public void SaveThenLoad_RestoresVariableAndPassage()
    {
      var session = new StorySession(Story("(set: $x to 1)", "(set: $x to 2)$x", "(set: $x to 99)$x"), 42);
      session.Render();                               // P1: $x = 1
      Assert.Equal("2", session.Goto("P2").Text);     // $x = 2
      Assert.True(session.SaveGame("slot1"));
      Assert.Equal("99", session.Goto("P3").Text);    // mutate away

      Assert.True(session.LoadGame("slot1"));
      Assert.Equal("P2", session.CurrentPassage);     // back at the saved turn
      Assert.Equal("2", session.Render().Text);       // saved $x restored, not 99
    }

    [Fact]
    public void SaveThenLoad_RoundTripsPropertyMutatedCollection()
    {
      // The P2 turn mutates a datamap slot via property assignment. The write
      // routes through Set, so the turn delta carries the rebuilt datamap;
      // the save serialises it as (dm:)-source and the load re-renders P2
      // from its start state, reproducing the decrement.
      var session = new StorySession(Story(
        "(set: $dm to (dm: \"hp\", 10))",
        "(set: $dm's hp to it - 1)(print: $dm's hp)",
        "(print: $dm's hp)"));
      session.Render();                               // P1: $dm = {hp: 10}
      Assert.Equal("9", session.Goto("P2").Text);
      Assert.True(session.SaveGame("slot"));
      Assert.Equal("9", session.Goto("P3").Text);     // wander off

      Assert.True(session.LoadGame("slot"));
      Assert.Equal("P2", session.CurrentPassage);
      Assert.Equal("9", session.Render().Text);
    }

    [Fact]
    public void SaveThenLoad_RandomDraw_Reproduces()
    {
      // The save records the RNG stream position at the turn's start, so the
      // load's replay re-draws the same `random` card.
      var session = new StorySession(Story(
        "(set: $deck to (a: 10, 20, 30, 40, 50))",
        "(move: $deck's random into $card)(print: $card)",
        "p3"));
      session.Render();
      string drawn = session.Goto("P2").Text;
      Assert.True(session.SaveGame("slot"));
      session.Goto("P3");

      Assert.True(session.LoadGame("slot"));
      Assert.Equal(drawn, session.Render().Text);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsUnpackTurn()
    {
      // Unpack's writes route through Set like every assignment, so the turn
      // delta carries both destructured variables and the replay reproduces
      // them on load.
      var session = new StorySession(Story(
        "(set: $roll to (a: 3, 4))",
        "(unpack: $roll into (a: $first, $second))(print: $first + $second)",
        "p3"));
      session.Render();
      Assert.Equal("7", session.Goto("P2").Text);
      Assert.True(session.SaveGame("slot"));
      session.Goto("P3");

      Assert.True(session.LoadGame("slot"));
      Assert.Equal("7", session.Render().Text);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsMoveTurn()
    {
      // A (move:) routes both the destination write and the source deletion
      // through the store's Set, so the turn delta carries both collections
      // and the load's replay reproduces the draw.
      var session = new StorySession(Story(
        "(set: $deck to (a: 5, 6, 7))",
        "(move: $deck's 1st into $card)(print: $card)-(print: $deck's length)",
        "p3"));
      session.Render();
      Assert.Equal("5-2", session.Goto("P2").Text);
      Assert.True(session.SaveGame("slot"));
      session.Goto("P3");

      Assert.True(session.LoadGame("slot"));
      Assert.Equal("5-2", session.Render().Text);
    }

    [Fact]
    public void LoadMissingSlot_ReturnsFalse_SetsError()
    {
      var session = new StorySession(Story("p1"));
      Assert.False(session.LoadGame("nope"));
      Assert.NotNull(session.LastLoadError);
    }

    [Fact]
    public void SavedGames_ListsSlotsAndFilenames()
    {
      var session = new StorySession(Story("p1"));
      session.SaveGame("slotA", "My Save");
      session.SaveGame("slotB"); // no filename: empty, as in Harlowe
      var games = session.SavedGames();
      Assert.Equal(2, games.Count);
      Assert.Equal("My Save", games["slotA"]);
      Assert.Equal("", games["slotB"]);
    }

    [Fact]
    public void NullBackend_DisablesSaving()
    {
      var session = new StorySession(Story("p1"), (ISaveStorage)null);
      Assert.False(session.SaveGame("slot1"));
      Assert.NotNull(session.LastSaveError);
      Assert.Empty(session.SavedGames());
    }

    [Fact]
    public void SavedGames_IfidLessStory_DoesNotListForeignStoriesSaves()
    {
      // A shared backend already holding an IFID'd story's save.
      var storage = new InMemorySaveStorage();
      storage.TryWrite(SaveKeys.ToStorageKey("SOME-IFID", "theirs"), "blob", "Theirs");

      // An IFID-less story must list only its own (bare-key) saves, not the foreign one.
      var noIfid = new HarloweStory("<html><body><tw-storydata name=\"T\" startnode=\"1\">"
        + "<tw-passagedata pid=\"1\" name=\"P1\" tags=\"\">p1</tw-passagedata>"
        + "</tw-storydata></body></html>");
      var session = new StorySession(noIfid, storage);
      session.SaveGame("mine");

      var games = session.SavedGames();
      Assert.True(games.ContainsKey("mine"));
      Assert.False(games.ContainsKey("theirs"));
      Assert.Single(games);
    }

    [Fact]
    public void TamperedBlob_FailedLoad_CannotMutateLiveStore()
    {
      // Deserialisation evaluates saved source in a sandboxed context: a
      // tampered blob whose value-source is an assignment must not write
      // through to the live store when the load fails later in the blob —
      // atomicity means a failed load leaves NO trace, not just no timeline.
      var storage = new InMemorySaveStorage();
      var session = new StorySession(Story("(set: $gold to 5)", "(print: $gold)"), storage);
      session.Render();                                   // $gold = 5

      string blob = "{\"version\":1,\"moments\":["
        + "{\"passage\":\"P1\",\"vars\":{\"evil\":\"$gold to 999\"}},"
        + "\"Vanished\"]}";                               // second moment fails validation
      storage.TryWrite(SaveKeys.ToStorageKey("TEST-IFID", "t"), blob, "t");

      Assert.False(session.LoadGame("t"));
      Assert.NotNull(session.LastLoadError);
      Assert.Equal("5", session.Goto("P2").Text);         // live $gold untouched, not 999
    }

    [Fact]
    public void SharedBackend_SaveInOneSession_LoadInAnother()
    {
      // The realistic save-to-disk shape: one backend, two sessions of the same story.
      var storage = new InMemorySaveStorage();
      var story = Story("(set: $x to 7)$x", "p2");

      var s1 = new StorySession(story, storage);
      s1.Render();
      Assert.True(s1.SaveGame("slot"));

      var s2 = new StorySession(story, storage);
      Assert.True(s2.LoadGame("slot"));
      Assert.Equal("7", s2.Render().Text);
    }

    /// <summary>A backend that refuses every write — the quota-exceeded shape.</summary>
    private sealed class RejectingStorage : ISaveStorage
    {
      public bool TryWrite(string key, string blob, string filename) => false;
      public bool TryRead(string key, out string blob) { blob = null; return false; }
      public bool TryDelete(string key) => false;
      public System.Collections.Generic.IEnumerable<SavedGameInfo> Enumerate()
        => new SavedGameInfo[0];
    }

    [Fact]
    public void RejectingBackend_SaveGameFalse_SetsError()
    {
      var session = new StorySession(Story("p1"), new RejectingStorage());
      session.Render();
      Assert.False(session.SaveGame("slot"));
      Assert.Equal("the storage backend rejected the save", session.LastSaveError);
    }

    [Fact]
    public void LoadGame_NullBackend_ReturnsFalse_SetsError()
    {
      var session = new StorySession(Story("p1"), (ISaveStorage)null);
      Assert.False(session.LoadGame("slot"));
      Assert.Contains("disabled", session.LastLoadError);
    }

    [Fact]
    public void SeededCtor_WithBackend_IsDeterministic()
    {
      // The (story, seed, storage) overload: same seed → same (random:) draws.
      var story = Story("(print: (random: 1, 1000000))");
      var a = new StorySession(story, 42, new InMemorySaveStorage()).Render().Text;
      var b = new StorySession(story, 42, new InMemorySaveStorage()).Render().Text;
      Assert.Equal(a, b);
    }

    // --- Saves as strings ---

    [Fact]
    public void SaveGameToString_IsTheBlobSaveGameWrites()
    {
      var storage = new InMemorySaveStorage();
      var session = new StorySession(Story("(set: $x to 1)", "(set: $x to it + 1)$x"), 7, storage);
      session.Render();
      session.Goto("P2");
      Assert.True(session.SaveGame("slot"));
      Assert.True(storage.TryRead(SaveKeys.ToStorageKey("TEST-IFID", "slot"), out var written));

      Assert.Equal(written, session.SaveGameToString());
      Assert.Null(session.LastSaveError);
    }

    [Fact]
    public void LoadGameFromString_IntoAFreshSession_RestoresPassageVariablesRandomAndUndo()
    {
      var story = Story(
        "(set: $x to 1)one",
        "(set: $x to it + 1)(set: $r to (random: 1, 1000000))$x $r",
        "(set: $x to 99)three");
      var first = new StorySession(story, 11);
      first.Render();
      string atP2 = first.Goto("P2").Text;
      string save = first.SaveGameToString();
      first.Goto("P3");

      var second = new StorySession(story, 12, (ISaveStorage)null);
      Assert.True(second.LoadGameFromString(save));
      Assert.Null(second.LastLoadError);
      Assert.Equal("P2", second.CurrentPassage);
      Assert.Equal(atP2, second.Render().Text);   // $x and the (random:) draw both reproduce
      Assert.True(second.Undo());
      Assert.Equal("P1", second.CurrentPassage);
      Assert.Equal("one", second.Render().Text);
    }

    [Fact]
    public void StringSaves_WorkWithSavingDisabled()
    {
      var session = new StorySession(Story("(set: $x to 3)", "$x"), (ISaveStorage)null);
      session.Render();
      session.Goto("P2");
      string save = session.SaveGameToString();
      Assert.NotNull(save);
      Assert.False(session.SaveGame("slot"));       // the slot API stays disabled

      var other = new StorySession(Story("(set: $x to 3)", "$x"), (ISaveStorage)null);
      Assert.True(other.LoadGameFromString(save));
      Assert.Equal("3", other.Render().Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"version\":99,\"moments\":[\"P1\"]}")]
    [InlineData("{\"version\":1,\"moments\":[\"Vanished\"]}")]
    public void LoadGameFromString_BadSave_ReturnsFalse_LeavesStateUntouched(string save)
    {
      var session = new StorySession(Story("(set: $x to 1)", "(set: $x to 2)$x", "(print: $x)"));
      session.Render();
      session.Goto("P2");

      Assert.False(session.LoadGameFromString(save));
      Assert.False(string.IsNullOrEmpty(session.LastLoadError));
      Assert.Equal("P2", session.CurrentPassage);
      Assert.Equal("2", session.Goto("P3").Text);   // the store wasn't touched
      Assert.True(session.Undo());
      Assert.Equal("P2", session.CurrentPassage);   // nor the timeline
    }

    [Fact]
    public void SaveGameToString_ClearsAnEarlierError()
    {
      var session = new StorySession(Story("p1"), new RejectingStorage());
      session.Render();
      Assert.False(session.SaveGame("slot"));
      Assert.NotNull(session.LastSaveError);
      Assert.NotNull(session.SaveGameToString());
      Assert.Null(session.LastSaveError);
    }

    [Fact]
    public void LoadGameFromString_Null_Throws()
    {
      var session = new StorySession(Story("p1"));
      Assert.Throws<System.ArgumentNullException>(() => session.LoadGameFromString(null));
    }

    [Fact]
    public void LoadGameFromString_ClearsAnEarlierError()
    {
      var session = new StorySession(Story("p1"));
      session.Render();
      string save = session.SaveGameToString();
      Assert.False(session.LoadGameFromString("garbage"));
      Assert.True(session.LoadGameFromString(save));
      Assert.Null(session.LastLoadError);
    }

    [Fact]
    public void LoadGameFromString_ArmsTheLoadGameLoopGuard()
    {
      // The save lands on P2, whose (load-game:) would send the reader to P3. Right
      // after a load the guard must refuse it, as it does after LoadGame.
      var plain = new StorySession(Story("p1", "p2"));
      plain.Render();
      plain.Goto("P2");
      string atP2 = plain.SaveGameToString();

      var session = new StorySession(Story("p1", "(load-game: \"s\")p2", "p3"));
      session.Render();
      session.Goto("P3");
      Assert.True(session.SaveGame("s"));

      Assert.True(session.LoadGameFromString(atP2));
      var r = session.Render();
      Assert.Equal("P2", session.CurrentPassage);
      Assert.Contains("immediately after loading", ErrorText(r));
    }

    [Fact]
    public void SaveGameToString_UnsaveableState_ReturnsNull_SetsError()
    {
      // An array nested this deep isn't written, so the turn that stored it can't be saved.
      var session = new StorySession(Story("(set: $x to (a:))(for: each _i, ...(range: 1, 300))[(set: $x to (a: $x))]", "p2"));
      session.Render();
      session.Goto("P2");
      Assert.Null(session.SaveGameToString());
      Assert.Equal("the story state holds a value that can't be saved", session.LastSaveError);
    }

    // 3.3.9 saves these too, but reading one after a load is an error there.
    [Fact]
    public void InfinityAndNaN_SurviveASaveAndLoad()
    {
      const string body = "(set: $up to 1e308 * 10)(set: $down to -$up, $none to $up - $up, $held to (dm: \"a\", (a: $up)))[[Go->P2]]";
      const string read = "$up $down $none (print: $held's a's 1st) (print: $up + 1 is $up) (source: $up)";
      var session = new StorySession(Story(body, read));
      session.Render();
      string before = session.Goto("P2").Text;
      string save = session.SaveGameToString();
      Assert.True(save != null, session.LastSaveError);
      var loaded = new StorySession(Story(body, read));
      Assert.True(loaded.LoadGameFromString(save), loaded.LastSaveError);
      Assert.Equal("Infinity -Infinity NaN Infinity true null", before);
      Assert.Equal(before, loaded.Render().Text);
    }

    // A lambda's number and a hook's position come back too. Printing still says what it did.
    [Fact]
    public void InfinityInALambdaOrAHookName_SurvivesASaveAndLoad()
    {
      const string body = "(set: $f to _x via 1e999, $c to (append: ?a's (1e308 * 10)))[[Go->P2]]";
      const string read = "(print: (altered: $f, 1)'s 1st) (set: $s to \"a\")(print: (partial: \"a\", 1e308 * 10))";
      var session = new StorySession(Story(body, read));
      session.Render();
      string before = session.Goto("P2").Text;
      Assert.Equal("Infinity [a (partial:) custom macro of (a:Infinity)]", before);
      string save = session.SaveGameToString();
      Assert.True(save != null, session.LastSaveError);
      var loaded = new StorySession(Story(body, read));
      Assert.True(loaded.LoadGameFromString(save), loaded.LastSaveError);
      Assert.Equal(before, loaded.Render().Text);
    }

    // --- A backend that says why it failed ---

    /// <summary>A backend whose reads and writes fail with a reason, or find nothing.</summary>
    private sealed class ReportingStorage : IReportingSaveStorage
    {
      public string ReadError;
      public string WriteError;
      public string LastError { get; private set; }

      public bool TryWrite(string key, string blob, string filename)
      {
        LastError = WriteError;
        return WriteError == null;
      }

      public bool TryRead(string key, out string blob)
      {
        LastError = ReadError;
        blob = null;
        return false;
      }

      public bool TryDelete(string key) { LastError = null; return false; }

      public System.Collections.Generic.IEnumerable<SavedGameInfo> Enumerate()
        => new SavedGameInfo[0];
    }

    [Fact]
    public void ReportingBackend_ReadReason_ReachesLastLoadError()
    {
      var storage = new ReportingStorage { ReadError = "the header is damaged" };
      var session = new StorySession(Story("p1"), storage);
      Assert.False(session.LoadGame("A"));
      Assert.Equal("the save in slot 'A' can't be read: the header is damaged", session.LastLoadError);
    }

    [Fact]
    public void ReportingBackend_NoReason_IsAnEmptySlot()
    {
      var session = new StorySession(Story("p1"), new ReportingStorage());
      Assert.False(session.LoadGame("A"));
      Assert.Equal("there is no saved game in slot 'A'", session.LastLoadError);
    }

    [Fact]
    public void ReportingBackend_ReadReason_ReachesLoadGameMacroError()
    {
      var storage = new ReportingStorage { ReadError = "the header is damaged" };
      var session = new StorySession(Story("(load-game: \"A\")after"), storage);
      var r = session.Render();
      Assert.Contains("the save in slot 'A' can't be read: the header is damaged", ErrorText(r));
      Assert.Equal("the save in slot 'A' can't be read: the header is damaged", session.LastLoadError);
      Assert.Contains("after", r.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ReportingBackend_EmptyReason_IsNoReason(string reason)
    {
      var read = new StorySession(Story("p1"), new ReportingStorage { ReadError = reason });
      Assert.False(read.LoadGame("A"));
      Assert.Equal("there is no saved game in slot 'A'", read.LastLoadError);

      // An empty write reason: the write fails with no reason to add.
      var write = new StorySession(Story("p1"), new FailingReportingStorage { WriteError = reason });
      write.Render();
      Assert.False(write.SaveGame("A"));
      Assert.Equal("the storage backend rejected the save", write.LastSaveError);
    }

    /// <summary>A reporting backend whose writes always fail, with <see cref="WriteError"/> as the reason.</summary>
    private sealed class FailingReportingStorage : IReportingSaveStorage
    {
      public string WriteError;
      public string LastError { get; private set; }
      public bool TryWrite(string key, string blob, string filename) { LastError = WriteError; return false; }
      public bool TryRead(string key, out string blob) { LastError = null; blob = null; return false; }
      public bool TryDelete(string key) { LastError = null; return false; }
      public System.Collections.Generic.IEnumerable<SavedGameInfo> Enumerate() => new SavedGameInfo[0];
    }

    [Fact]
    public void ReportingBackend_WriteReason_ReachesLastSaveError()
    {
      var storage = new ReportingStorage { WriteError = "the disk is full" };
      var session = new StorySession(Story("p1"), storage);
      session.Render();
      Assert.False(session.SaveGame("A"));
      Assert.Equal("the storage backend rejected the save: the disk is full", session.LastSaveError);
    }

    private static string ErrorText(RenderResult r)
    {
      var sb = new StringBuilder();
      foreach (var e in r.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.Error) sb.Append(e.Content).Append('\n');
      return sb.ToString();
    }
  }
}
