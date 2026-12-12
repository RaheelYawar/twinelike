using System.Collections.Generic;
using System.Text;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// <c>(seed:)</c>, reference's command in <c>ts/macrolib/commands.ts</c>.
  /// Every expected output was measured on real Harlowe 3.3.9; the bench's
  /// macros and nav suites hold the same cases.
  /// </summary>
  public class SeedMacroTests
  {
    private static BufferedRenderOutput RenderRaw(string source)
    {
      var profile = HarloweProfile.V3;
      var ast = new HarloweBodyParser().Parse(new HarloweTokenizer(profile).Tokenize(source));
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      // Time-seeded, as a story starts: (seed:) must make the draws after it fixed.
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry, Profile = profile, Rng = new MulberryRng() };
      registry.Context = ctx;
      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, registry, ctx).Render(ast);
      return buf;
    }

    private static List<string> Errors(BufferedRenderOutput buf)
    {
      var errors = new List<string>();
      foreach (var entry in buf.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors.Add(entry.Content);
      return errors;
    }

    private static HarloweStory Story(params string[] bodies)
    {
      var sb = new StringBuilder();
      sb.Append("<html><body><tw-storydata name=\"T\" startnode=\"1\" ifid=\"TEST-IFID\" creator=\"\" creator-version=\"\">");
      for (int i = 0; i < bodies.Length; i++)
        sb.Append($"<tw-passagedata pid=\"{i + 1}\" name=\"P{i + 1}\" tags=\"\">{bodies[i]}</tw-passagedata>");
      sb.Append("</tw-storydata></body></html>");
      return new HarloweStory(sb.ToString());
    }

    private static string Region(RenderResult result, int index)
    {
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive && index-- == 0) return entry.Region.Id;
      return null;
    }

    [Theory]
    // The manual's example.
    [InlineData("(seed:\"aeiouy\")(random:1,10) (random:1,10) (random:1,10)", "3 2 6")]
    // The same string restarts the same stream.
    [InlineData("(seed:\"A\")(random:1,1000) (random:1,1000) (seed:\"A\")(random:1,1000) (random:1,1000)", "397 178 397 178")]
    [InlineData("(seed:\"q\")(set: $x to (random:1,1000))(seed:\"q\")(print: $x is (random:1,1000))", "true")]
    // Every random feature draws from it.
    [InlineData("(seed:\"apple\")(either:\"a\",\"b\",\"c\",\"d\",\"e\")(either:\"a\",\"b\",\"c\",\"d\",\"e\")(either:\"a\",\"b\",\"c\",\"d\",\"e\")", "ebc")]
    [InlineData("(seed:\"apple\")(print: (shuffled: 1,2,3,4,5,6))", "4,3,1,5,2,6")]
    [InlineData("(seed:\"apple\")(print: (a:1,2,3,4,5,6,7,8,9)'s random)(print: random of (a:1,2,3,4,5,6,7,8,9))", "93")]
    [InlineData("(seed:\"q\")(for: each _i, 1, 2, 3)[(random:1,1000) ]", "754 157 272 ")]
    // The string is hashed by UTF-16 code unit, the empty one included.
    [InlineData("(seed:\"\")(random:1,1000)", "427")]
    [InlineData("(seed:\"😀\")(random:1,1000)", "128")]
    [InlineData("(seed:\"Hello World\")(random:1,1000000)(random:1,1000000)", "223297120359")]
    [InlineData("(SEED:\"q\")(random:1,1000)", "754")]
    // A command: stored, it reseeds each time it's shown.
    [InlineData("(set: $c to (seed:\"q\"))$c(random:1,1000) $c(random:1,1000)", "754 754")]
    [InlineData("(print: (seed:\"q\"))", "[A (seed:) command]")]
    [InlineData("(print: (seed:\"q\") is (seed:\"q\"))(print: (seed:\"q\") is (seed:\"r\"))", "truefalse")]
    [InlineData("(source: (seed:\"q\"))", "")]
    // A hook after it is just a hook, and a hidden one doesn't run.
    [InlineData("(seed:\"q\")[x](random:1,1000)", "x754")]
    [InlineData("(if: false)[(seed:\"q\")](seed:\"q\")(random:1,1000)", "754")]
    public void Seed_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    [InlineData("(seed:1)")]
    [InlineData("(set: $c to (seed:1))")]
    public void NonString_Errors(string source)
    {
      var errors = Errors(RenderRaw(source));
      Assert.Single(errors);
      Assert.Equal("The (seed:) macro's 1st value is the number 1, but should be a string.", errors[0]);
    }

    [Theory]
    [InlineData("(seed:)")]
    [InlineData("(seed:\"a\",\"b\")")]
    public void WrongArgumentCount_Errors(string source)
      => Assert.Single(Errors(RenderRaw(source)));

    [Fact]
    public void AttachedChanger_ErrorsAndDoesNotReseed()
    {
      // 3.3.9 refuses the changer and skips the command, so the draw is the
      // first of "r"'s stream, not of "q"'s (754).
      var buf = RenderRaw("(seed:\"r\")(text-style:\"bold\")(seed:\"q\")(random:1,1000)");
      var errors = Errors(buf);
      Assert.Single(errors);
      Assert.Contains("can't have changers like (text-style:) attached", errors[0]);
      Assert.Equal("57", buf.Text);
    }

    [Fact]
    public void SeedCarriesAcrossTurns()
    {
      var session = new StorySession(Story("(seed:\"q\")(random:1,1000)", "(random:1,1000)"), 5);
      Assert.Equal("754", session.Render().Text);
      Assert.Equal("157", session.Goto("P2").Text);
    }

    [Fact]
    public void Undo_ReplaysATurnAfterAReseed()
    {
      // P2 starts at the seed P1 set, though P1 drew nothing after it.
      var session = new StorySession(Story("(seed:\"q\")", "(random:1,1000) (random:1,1000)", "(random:1,1000)"), 5);
      session.Render();
      Assert.Equal("754 157", session.Goto("P2").Text);
      Assert.Equal("272", session.Goto("P3").Text);
      Assert.True(session.Undo());
      Assert.Equal("754 157", session.Render().Text);
      Assert.Equal("272", session.Goto("P3").Text);
    }

    [Fact]
    public void Undo_ReplaysDrawsBeforeAReseedInTheSameTurn()
    {
      // The turn starts at the previous turn's seed; its own (seed:) takes
      // effect only where it is.
      var session = new StorySession(Story("(seed:\"q\")", "(random:1,1000) (seed:\"r\")(random:1,1000)", "x"), 5);
      session.Render();
      Assert.Equal("754 57", session.Goto("P2").Text);
      session.Goto("P3");
      Assert.True(session.Undo());
      Assert.Equal("754 57", session.Render().Text);
    }

    [Fact]
    public void Undo_ToAFirstTurnThatReseeds()
    {
      var session = new StorySession(Story("(seed:\"q\")(random:1,1000)", "(seed:\"r\")(random:1,1000)", "(random:1,1000)"), 5);
      Assert.Equal("754", session.Render().Text);
      Assert.Equal("57", session.Goto("P2").Text);
      Assert.Equal("923", session.Goto("P3").Text);
      Assert.True(session.Undo());
      Assert.Equal("57", session.Render().Text);
      Assert.True(session.Undo());
      Assert.Equal("754", session.Render().Text);
      Assert.True(session.Redo());
      Assert.Equal("57", session.Render().Text);
    }

    [Fact]
    public void Undo_ToAFirstTurnThatDrawsBeforeReseeding_KeepsItsFirstDraw()
    {
      // The first turn starts from the session's own seed, not the one it set.
      var session = new StorySession(Story("(set: $a to (random:1,1000000000))(seed:\"q\")(print: $a)", "x"), 5);
      string first = session.Render().Text;
      session.Goto("P2");
      Assert.True(session.Undo());
      Assert.Equal(first, session.Render().Text);
    }

    [Fact]
    public void ARestoredTurnThatReseedsDifferently_IsRecordedAgain()
    {
      // P2 first reseeds with "r", then, re-rendered after an undo, the player
      // takes the other link, which reseeds with "s": P3 must follow "s".
      var session = new StorySession(Story(
        "(seed:\"q\")",
        "(link:\"r\")[(seed:\"r\")](link:\"s\")[(seed:\"s\")]",
        "(random:1,1000)"), 5);
      session.Render();
      var p2 = session.Goto("P2");
      session.DispatchEvent(Region(p2, 0));
      string afterR = session.Goto("P3").Text;
      Assert.True(session.Undo());
      var again = session.Render();
      session.DispatchEvent(Region(again, 1));
      string afterS = session.Goto("P3").Text;

      var reference = new StorySession(Story("(seed:\"s\")(random:1,1000)"), 5);
      Assert.Equal(reference.Render().Text, afterS);
      Assert.NotEqual(afterR, afterS);
    }

    [Fact]
    public void SaveAndLoad_KeepTheSeedTheFirstTurnStartedFrom()
    {
      // The first turn draws, then reseeds: after a load into a session with
      // another seed, undoing to it must replay the draw from the original seed.
      var story = Story("(set: $a to (random:1,1000000000))(seed:\"q\")(print: $a)", "(random:1,1000)");
      var first = new StorySession(story, 5);
      string drawn = first.Render().Text;
      Assert.Equal("754", first.Goto("P2").Text);
      string save = first.SaveGameToString();
      Assert.Contains("\"version\":5", save.Replace(" ", ""));

      var second = new StorySession(story, 6, (Harlowe.Runtime.Saving.ISaveStorage)null);
      Assert.True(second.LoadGameFromString(save));
      Assert.Equal("754", second.Render().Text);
      Assert.True(second.Undo());
      Assert.Equal(drawn, second.Render().Text);
    }

    [Fact]
    public void SaveAndLoad_ThenUndoToATurnThatDrawsBeforeReseeding()
    {
      // The draw before the reseed replays from the first turn's stream.
      var story = Story("(random:1,1000)", "(random:1,1000) (seed:\"r\")(random:1,1000)", "(random:1,1000)");
      var first = new StorySession(story, 5);
      first.Render();
      string second = first.Goto("P2").Text;
      first.Goto("P3");
      string save = first.SaveGameToString();

      var loaded = new StorySession(story, 6, (Harlowe.Runtime.Saving.ISaveStorage)null);
      Assert.True(loaded.LoadGameFromString(save));
      loaded.Render();
      Assert.True(loaded.Undo());
      Assert.Equal(second, loaded.Render().Text);
    }

    [Fact]
    public void ALoadedReseed_SurvivesUndoAndGotoWithoutARender()
    {
      // P2 reseeds and sets nothing, so the save holds its seed but no
      // variables. Leaving it after an undo keeps that seed, as without a load.
      var story = Story("(set: $x to 1)", "(seed: \"x\")", "(random: 1, 1000)");
      var first = new StorySession(story, 5);
      first.Render();
      first.Goto("P2");
      first.Goto("P3");
      string save = first.SaveGameToString();
      Assert.True(first.Undo());
      string expected = first.Goto("P3").Text;

      var loaded = new StorySession(story, 6, (Harlowe.Runtime.Saving.ISaveStorage)null);
      Assert.True(loaded.LoadGameFromString(save));
      Assert.True(loaded.Undo());
      Assert.Equal(expected, loaded.Goto("P3").Text);
      Assert.Contains("\"seed\":\"x\"", loaded.SaveGameToString().Replace(" ", ""));
    }

    [Fact]
    public void UndoWithoutRenderThenGoto_AfterAReseed()
    {
      var session = new StorySession(Story("(seed:\"q\")(random:1,1000)", "(seed:\"r\")(random:1,1000)", "(random:1,1000)"), 5);
      session.Render();
      session.Goto("P2");
      string third = session.Goto("P3").Text;
      Assert.True(session.Undo());
      Assert.Equal(third, session.Goto("P3").Text);
    }

    [Fact]
    public void ALoadedGame_GoesOnWithoutARender()
    {
      // A host may navigate from a loaded turn without rendering it first.
      var story = Story("(seed:\"q\")(random:1,1000)", "(random:1,1000)", "(random:1,1000)");
      var first = new StorySession(story, 5);
      first.Render();
      first.Goto("P2");
      string save = first.SaveGameToString();
      string third = first.Goto("P3").Text;

      var loaded = new StorySession(story, 6, (Harlowe.Runtime.Saving.ISaveStorage)null);
      Assert.True(loaded.LoadGameFromString(save));
      Assert.Equal(third, loaded.Goto("P3").Text);
    }

    [Fact]
    public void ASaveWithoutAReseed_KeepsItsOlderVersion()
    {
      var session = new StorySession(Story("(random:1,1000)", "x"), 5);
      session.Render();
      session.Goto("P2");
      Assert.Contains("\"version\":1", session.SaveGameToString().Replace(" ", ""));
    }

    [Fact]
    public void SaveAndLoad_KeepTheSeed()
    {
      var story = Story("(seed:\"q\")", "(random:1,1000) (random:1,1000)", "(random:1,1000)");
      var first = new StorySession(story, 5);
      first.Render();
      Assert.Equal("754 157", first.Goto("P2").Text);
      string save = first.SaveGameToString();
      Assert.Contains("\"q\"", save);

      var second = new StorySession(story, 6, (Harlowe.Runtime.Saving.ISaveStorage)null);
      Assert.True(second.LoadGameFromString(save));
      Assert.Equal("754 157", second.Render().Text);
      Assert.Equal("272", second.Goto("P3").Text);
    }
  }
}
