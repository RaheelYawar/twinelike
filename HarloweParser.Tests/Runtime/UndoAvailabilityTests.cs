using Harlowe.Runtime;
using Harlowe.Twee;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  // CanUndo and CanRedo say whether Undo and Redo would succeed, without
  // changing anything, so a host can enable its back and forward buttons.
  public class UndoAvailabilityTests
  {
    private static StorySession Session(params string[] lines)
      => new StorySession(new TweeReader().Read(string.Join("\n", lines)));

    private const string Data = "{ \"ifid\": \"00000000-0000-4000-8000-0000000000A1\", \"format\": \"Harlowe\", \"format-version\": \"3.3.9\", \"start\": \"A\" }";

    private static StorySession ThreePassages()
      => Session(":: StoryData", Data, "", ":: A", "a [[B]]", "", ":: B", "b [[C]]", "", ":: C", "c");

    [Fact]
    public void ANewSession_CanNeither_BeforeAndAfterItsFirstRender()
    {
      var session = ThreePassages();
      Assert.False(session.CanUndo);
      Assert.False(session.CanRedo);
      session.Render();
      Assert.False(session.CanUndo);
      Assert.False(session.CanRedo);
    }

    [Fact]
    public void TheyFollowGotoUndoAndRedo()
    {
      var session = ThreePassages();
      session.Render();
      session.Goto("B");
      Assert.True(session.CanUndo);
      Assert.False(session.CanRedo);

      Assert.True(session.Undo());
      Assert.False(session.CanUndo);
      Assert.True(session.CanRedo);

      Assert.True(session.Redo());
      Assert.True(session.CanUndo);
      Assert.False(session.CanRedo);
    }

    [Fact]
    public void AGotoClearsTheRedoFuture()
    {
      var session = ThreePassages();
      session.Render();
      session.Goto("B");
      session.Undo();
      Assert.True(session.CanRedo);
      session.Goto("C");
      Assert.False(session.CanRedo);
      Assert.False(session.Redo());
    }

    [Fact]
    public void ARedirectWithinTheFirstTurn_LeavesNothingToUndo()
    {
      var session = Session(":: StoryData", Data, "", ":: A", "(goto: \"B\")", "", ":: B", "b");
      session.Render();
      Assert.False(session.CanUndo);
      Assert.False(session.CanRedo);
      Assert.False(session.Undo());
    }

    [Fact]
    public void ARefusedGoto_ChangesNeither()
    {
      var session = ThreePassages();
      session.Render();
      session.Goto("B");
      session.Undo();
      Assert.False(session.CanUndo);
      Assert.True(session.CanRedo);
      session.Goto("Nowhere");
      Assert.False(session.CanUndo);
      Assert.True(session.CanRedo);
    }

    [Fact]
    public void ALoadRestoresTheSavedTurns()
    {
      var session = ThreePassages();
      session.Render();
      session.Goto("B");
      session.Goto("C");
      Assert.True(session.SaveGame("slot"));
      session.Undo();
      session.Undo();

      Assert.True(session.LoadGame("slot"));
      Assert.True(session.CanUndo);
      Assert.False(session.CanRedo);
      Assert.False(session.Redo());
      Assert.True(session.Undo());
    }

    [Fact]
    public void AFailedLoad_ChangesNeither()
    {
      var session = ThreePassages();
      session.Render();
      session.Goto("B");
      session.Undo();
      Assert.False(session.LoadGame("no such slot"));
      Assert.False(session.CanUndo);
      Assert.True(session.CanRedo);
    }
  }
}
