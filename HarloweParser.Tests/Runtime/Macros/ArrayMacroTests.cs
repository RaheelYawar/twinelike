using System.Text;
using Harlowe.Runtime;
using Harlowe.Runtime.Saving;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// The array macros, against what the Harlowe 3.3.9 build does: the long
  /// names <c>(array:)</c> and <c>(datamap:)</c>, and <c>(subarray:)</c>,
  /// <c>(reversed:)</c>, <c>(shuffled:)</c>, <c>(rotated:)</c>,
  /// <c>(repeated:)</c>, <c>(interlaced:)</c>, <c>(permutations:)</c>,
  /// <c>(unique:)</c>, <c>(count:)</c> and <c>(nth:)</c>.
  /// </summary>
  public class ArrayMacroTests
  {
    private static HarloweStory Story(string body)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    /// <summary>The passage's text, with each error as <c>!</c>.</summary>
    private static string Shown(string body, int seed = 42)
    {
      var text = new StringBuilder();
      foreach (var entry in new StorySession(Story(body), seed).Render().Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append('!');
      }
      return text.ToString();
    }

    private static string FirstError(string body)
    {
      foreach (var entry in new StorySession(Story(body), 42).Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) return entry.Content;
      return null;
    }

    // ----- long names -----

    [Theory]
    [InlineData("(print: (array: 1, 2, 3))", "1,2,3")]
    [InlineData("(print: (Array: 1))", "1")]
    [InlineData("(print: (array:) is (a:))", "true")]
    [InlineData("(print: (datamap: \"a\", 1)'s a)", "1")]
    [InlineData("(print: (data-map: \"a\", 1)'s a)", "1")]
    [InlineData("(print: (datamap: \"a\", 1) is (dm: \"a\", 1))", "true")]
    [InlineData("(unpack: (array: 1, 2) into (array: $x, $y))(print: $x + $y)", "3")]
    [InlineData("(unpack: (datamap: \"a\", 1) into (datamap: \"a\", $q))(print: $q)", "1")]
    public void LongNames_AreTheSameMacros(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Fact]
    public void LongNames_NameThemselvesInErrors()
    {
      Assert.Contains("(datamap:)", FirstError("(print: (datamap: \"a\", 1, \"a\", 2))"));
      Assert.Contains("(datamap:)", FirstError("(print: (datamap: \"a\"))"));
      // The registered spelling: (data-map:) normalises to it.
      Assert.Contains("(datamap:)", FirstError("(print: (data-map: \"a\"))"));
    }

    [Fact]
    public void Datamap_ChecksItsPairsBeforeALeftoverName()
    {
      Assert.DoesNotContain("even number", FirstError("(print: (dm: true, 1, \"x\"))"));
      Assert.Contains("even number", FirstError("(print: (dm: \"a\", 1, \"x\"))"));
    }

    // ----- (subarray:) -----

    [Theory]
    [InlineData("2, 3", "2,3")]
    [InlineData("3, 2", "2,3")]
    [InlineData("-2, -1", "3,4")]
    [InlineData("2, 10", "2,3,4")]
    [InlineData("-10, 2", "1,2")]
    [InlineData("1, (num:\"Infinity\")", "1,2,3,4")]
    public void Subarray_TakesInclusivePositions(string positions, string shown)
    {
      Assert.Equal(shown, Shown("(print: (subarray: (a: 1, 2, 3, 4), " + positions + "))"));
    }

    [Theory]
    [InlineData("(print: (subarray: (a: 1, 2), 0, 2))", "must not be 0")]
    [InlineData("(print: (subarray: (a: 1, 2), 2, 0))", "must not be 0")]
    [InlineData("(print: (subarray: (a: 1, 2), 1.5, 2))", "2nd value")]
    [InlineData("(print: (subarray: \"abc\", 1, 2))", "1st value")]
    public void Subarray_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    [Theory]
    // Reference swaps by calling itself again, which checks a clamped 0 again.
    [InlineData("(print: (subarray: (a: 1, 2, 3), 2, -10))", "!")]
    [InlineData("(print: (subarray: (a:), 1, -1))", "!")]
    [InlineData("(print: (subarray: (a:), -1, 1))", "")]
    [InlineData("(print: (subarray: (a: 1, 2, 3), 2, 0 - (num:\"Infinity\")))", "!")]
    public void Subarray_ANegativePositionClampedToZero(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Fact]
    public void Substring_StillSharesTheArithmetic()
    {
      Assert.Equal("owl", Shown("(print: (substring: \"growl\", 3, 5))"));
      Assert.Equal("ow", Shown("(print: (substring: \"growl\", -2, 3))"));
      Assert.Contains("The substring index value must not be 0.", FirstError("(print: (substring: \"growl\", 0, 3))"));
    }

    // ----- (reversed:) and (shuffled:) -----

    [Theory]
    [InlineData("(print: (reversed: 1, 2, 3))", "3,2,1")]
    [InlineData("(print: (reversed:))", "")]
    [InlineData("(print: (reversed: ...(a: \"a\", \"b\")))", "b,a")]
    public void Reversed_ReversesItsValues(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Fact]
    public void Shuffled_DrawsAsHarlowe339Does()
    {
      // Real Harlowe 3.3.9, seeded "42" as the session is, shows exactly this.
      Assert.Equal(
        "1,4,3,5,2|3,1,8,4,2,5,7,6|62|c,b,a||9|7",
        Shown("(print: (shuffled: 1,2,3,4,5))|(print: (shuffled: 1,2,3,4,5,6,7,8))|(print: (random: 1, 100))|(print: (shuffled: \"a\",\"b\",\"c\"))|(print: (shuffled:))|(print: (shuffled: 9))|(print: (either: 1,2,3,4,5,6,7,8,9))"));
    }

    [Fact]
    public void Shuffled_IsReproducedAfterUndo()
    {
      var story = Story("(print: (shuffled: 1, 2, 3, 4, 5, 6))");
      story.AddPassage(new HarlowePassage { Name = "next", RawBody = "N" });
      var session = new StorySession(story, 9);
      string first = session.Render().Text;
      session.Goto("next");
      Assert.True(session.Undo());
      Assert.Equal(first, session.Render().Text);
    }

    [Fact]
    public void Shuffled_IsReproducedAfterASaveAndLoad()
    {
      var story = Story("(set: $s to (shuffled: 1, 2, 3, 4, 5, 6))");
      story.AddPassage(new HarlowePassage { Name = "saver", RawBody = "(save-game: \"s\")" });
      story.AddPassage(new HarlowePassage { Name = "show", RawBody = "(print: $s)|(print: (shuffled: 1, 2, 3, 4, 5, 6))" });
      var storage = new InMemorySaveStorage();
      var first = new StorySession(story, 7, storage);
      first.Render();
      first.Goto("saver");
      string before = first.Goto("show").Text;

      var later = new StorySession(story, storage);
      Assert.True(later.LoadGame("s"));
      Assert.Equal(before, later.Goto("show").Text);
    }

    // ----- (rotated:) -----

    [Theory]
    [InlineData("1", "3,1,2")]
    [InlineData("-1", "2,3,1")]
    [InlineData("4", "3,1,2")]
    [InlineData("-5", "3,1,2")]
    [InlineData("3", "1,2,3")]
    [InlineData("(num:\"Infinity\")", "1,2,3")]
    // 1e-7 is whole by reference's string test, and slices from 0.
    [InlineData("1e-7", "1,2,3")]
    public void Rotated_ShiftsRound(string by, string shown)
    {
      Assert.Equal(shown, Shown("(print: (rotated: " + by + ", 1, 2, 3))"));
    }

    [Fact]
    public void Rotated_NoValues_IsEmpty()
    {
      Assert.Equal("", Shown("(print: (rotated: 1))"));
    }

    [Theory]
    [InlineData("(print: (rotated: 0, 1, 2))", "by 0 positions")]
    [InlineData("(print: (rotated: 0))", "by 0 positions")]
    [InlineData("(print: (rotated: 1.5, 1, 2))", "1st value")]
    [InlineData("(print: (rotated: \"1\", 1, 2))", "1st value")]
    public void Rotated_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    // ----- (repeated:) and (interlaced:) -----

    [Theory]
    [InlineData("(print: (repeated: 2, 1, 2))", "1,2,1,2")]
    [InlineData("(print: (repeated: 0, 1))", "")]
    [InlineData("(print: (repeated: 3, \"a\"))", "a,a,a")]
    [InlineData("(print: (repeated: 2, ...(a: 1, 2)))", "1,2,1,2")]
    // Reference's while (number-- > 0) runs once for 1e-7.
    [InlineData("(print: (repeated: 1e-7, \"x\"))", "x")]
    public void Repeated_RepeatsItsValues(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Theory]
    [InlineData("(print: (repeated: 2))", "at least 2")]
    [InlineData("(print: (repeated: -1, 1))", "1st value")]
    [InlineData("(print: (repeated: 1.5, 1))", "1st value")]
    [InlineData("(print: (repeated: 200001, 1))", "more than 200000")]
    [InlineData("(print: (repeated: (num:\"Infinity\"), 1))", "more than 200000")]
    [InlineData("(print: (repeated: 100001, 1, 2))", "more than 200000")]
    [InlineData("(print: (repeated: 2, ...(a:)))", "at least 2")]
    [InlineData("(print: (repeated: 2, num-type $x))", "not valid data")]
    public void Repeated_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    [Fact]
    public void Repeated_InALoop_StopsAtTheWorkBudget()
    {
      Assert.Contains("stopped", FirstError("(for: each _i, ...(range: 1, 100))[(set: _x to (repeated: 200000, 1))]"));
    }

    [Theory]
    [InlineData("(print: (interlaced: (a: \"A\",\"B\",\"C\",\"D\"), (a: 1,2,3)))", "A,1,B,2,C,3")]
    [InlineData("(print: (interlaced: (a:), (a: 1)))", "")]
    [InlineData("(print: (interlaced: (a: 1,2), (a: 3,4), (a: 5,6)))", "1,3,5,2,4,6")]
    public void Interlaced_PairsUpValues(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Theory]
    [InlineData("(print: (interlaced: (a: 1, 2)))", "at least 2")]
    [InlineData("(print: (interlaced: (a: 1), 2))", "2nd value")]
    [InlineData("(print: (interlaced: ...(repeated: 3, (range: 1, 100000))))", "more than 200000")]
    public void Interlaced_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    // ----- (permutations:) -----

    [Theory]
    [InlineData("(print: (permutations:))", "")]
    [InlineData("(print: (permutations: \"a\"))", "a")]
    // Heap's algorithm, in reference's order: the doc example's "☆","♡","∪" as 1, 2, 3.
    [InlineData("(print: (permutations: 1, 2, 3))", "1,2,3,2,1,3,3,1,2,1,3,2,2,3,1,3,2,1")]
    [InlineData("(print: (permutations: 1,2,3,4)'s length)", "24")]
    [InlineData("(print: (permutations: 1,2,3,4)'s 5th)", "2,3,1,4")]
    public void Permutations_InReferencesOrder(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Fact]
    public void Permutations_OfFour_ExerciseTheOddPositionSwaps()
    {
      // Real 3.3.9's order; position 3 swaps with its counter, which three values never reach.
      Assert.Equal(
        "1,2,3,4,2,1,3,4,3,1,2,4,1,3,2,4,2,3,1,4,3,2,1,4,4,2,1,3,2,4,1,3,1,4,2,3,4,1,2,3,2,1,4,3,1,2,4,3,1,3,4,2,3,1,4,2,4,1,3,2,1,4,3,2,3,4,1,2,4,3,1,2,4,3,2,1,3,4,2,1,2,4,3,1,4,2,3,1,3,2,4,1,2,3,4,1",
        Shown("(print: (permutations: 1, 2, 3, 4))"));
      Assert.Equal("1,1,2,1,1,2,2,1,1,1,2,1,1,2,1,2,1,1", Shown("(print: (permutations: 1, 1, 2))"));
    }

    [Fact]
    public void Permutations_OfNineValues_IsTooMany()
    {
      Assert.Contains("more than 200000", FirstError("(print: (permutations: 1,2,3,4,5,6,7,8,9))"));
      Assert.Contains("more than 200000", FirstError("(print: (permutations: ...(range: 1, 66)))"));
      Assert.Equal("40320", Shown("(print: (permutations: 1,2,3,4,5,6,7,8)'s length)"));
    }

    // ----- (unique:) -----

    [Theory]
    [InlineData("(print: (unique: 1, 2, 1, 3, 2))", "1,2,3")]
    [InlineData("(print: (unique: (a: 1), (a: 1), (a: 2)))", "1,2")]
    [InlineData("(print: (unique:))", "")]
    [InlineData("(print: (unique: \"a\", \"A\", \"a\"))", "a,A")]
    [InlineData("(print: (unique: 0, -0))", "0")]
    [InlineData("(print: (unique: (dm: \"x\", 1), (dm: \"x\", 1))'s length)", "1")]
    [InlineData("(print: (unique: 1, \"1\", true, \"true\"))", "1,1,true,true")]
    [InlineData("(print: (unique: (num:\"Infinity\") - (num:\"Infinity\"), 1))", "1")]
    // A collection holding NaN isn't itself either, in (unique:) and (ds:) alike.
    [InlineData("(print: (unique: (a: (num:\"Infinity\") - (num:\"Infinity\")), 1))", "1")]
    [InlineData("(print: (ds: (a: (num:\"Infinity\") - (num:\"Infinity\")), 1))", "1")]
    public void Unique_KeepsFirstOccurrencesUnderIs(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Fact]
    public void Unique_OfManyNumbers_StaysFast()
    {
      Assert.Equal("20000", Shown("(print: (unique: ...(range: 1, 20000), ...(range: 1, 20000))'s length)"));
    }

    [Fact]
    public void Unique_OfManyArrays_StaysFast()
    {
      Assert.Equal("5000", Shown("(print: (unique: ...(altered: _n via (a: _n), ...(range: 1, 5000)))'s length)"));
    }

    // ----- clones -----

    [Theory]
    // Real 3.3.9: the six macros that clone give each slot its own custom macro; (a:) doesn't.
    [InlineData("(repeated: 2, $m)", "false")]
    [InlineData("(reversed: $m, $m)", "false")]
    [InlineData("(rotated: 1, $m, $m)", "false")]
    [InlineData("(subarray: (a: $m, $m), 1, 2)", "false")]
    [InlineData("(interlaced: (a: $m), (a: $m))", "false")]
    [InlineData("(shuffled: $m, $m)", "false")]
    [InlineData("(a: $m, $m)", "true")]
    // The clone is one level deep, so a macro inside an array stays shared.
    [InlineData("(repeated: 2, (a: $m))", "true")]
    public void CustomMacros_ClonedIntoEachSlotAsHarloweDoes(string array, string shared)
    {
      string compared = array.StartsWith("(repeated: 2, (a:") ? "$a's 1st's 1st is $a's 2nd's 1st" : "$a's 1st is $a's 2nd";
      Assert.Equal(shared, Shown("(set: $m to (macro: [(output-data: 1)]))(set: $a to " + array + ")(print: " + compared + ")"));
    }

    [Fact]
    public void AnUnnamedCustomMacro_RepeatedThenStored_NamesOnlyItsOwnSlot()
    {
      Assert.Equal("false", Shown("(set: $a to (repeated: 2, (macro: [(output-data: 1)])))(set: $x to $a's 1st)(print: $x is $a's 2nd)"));
    }

    // ----- (count:) -----

    [Theory]
    [InlineData("(print: (count: (a: 1, 2, 1), 1))", "2")]
    [InlineData("(print: (count: (a: 1, 2, 1), 1, 2))", "3")]
    [InlineData("(print: (count: \"Abracadabra\", \"a\"))", "4")]
    [InlineData("(print: (count: \"aaaa\", \"aa\"))", "2")]
    [InlineData("(print: (count: \"abc\", \"\"))", "0")]
    [InlineData("(print: (count: (a: (a: 1), (a: 1)), (a: 1)))", "2")]
    [InlineData("(print: (count: \"a\U0001F600b\U0001F600\", \"\U0001F600\"))", "2")]
    [InlineData("(print: (count: \"\U0001F600\U0001F600\U0001F600\", \"\U0001F600\U0001F600\"))", "1")]
    [InlineData("(print: (count: \"ß\", \"ss\"))", "0")]
    [InlineData("(print: (count: \"ab\", \"a\", \"a\"))", "2")]
    public void Count_CountsOccurrences(string source, string shown)
    {
      Assert.Equal(shown, Shown(source));
    }

    [Theory]
    [InlineData("(print: (count: \"abc\", 1))", "can't contain  the number 1 because it isn't also a string")]
    [InlineData("(print: (count: (dm: \"a\", 1), 1))", "datamap or dataset")]
    [InlineData("(print: (count: (ds: 1), 1))", "datamap or dataset")]
    [InlineData("(print: (count: 5, 1))", "can't contain values")]
    [InlineData("(print: (count: (a: 1)))", "at least 2")]
    [InlineData("(print: (count: \"\", 5))", "isn't also a string")]
    [InlineData("(print: (count: \"abc\", \"a\", 5))", "isn't also a string")]
    [InlineData("(print: (count: (range: 1, 200000), ...(range: 1, 200000)))", "stopped")]
    [InlineData("(print: (count: (str-repeated: 500000, \"a\"), ...(repeated: 100, \"b\")))", "stopped")]
    public void Count_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }

    // ----- (nth:) -----

    [Theory]
    [InlineData("1", "a")]
    [InlineData("2", "b")]
    [InlineData("4", "a")]
    [InlineData("5", "b")]
    // 10^21 - 1 rounds to 10^21, which leaves 1 over 3.
    [InlineData("1e21", "b")]
    // 3.3.9 picks no value and shows 0.
    [InlineData("(num:\"Infinity\")", "0")]
    public void Nth_CyclesThroughItsValues(string position, string shown)
    {
      Assert.Equal(shown, Shown("(print: (nth: " + position + ", \"a\", \"b\", \"c\"))"));
    }

    [Theory]
    [InlineData("(print: (nth: 0, \"a\"))", "positive whole number, not 0")]
    [InlineData("(print: (nth: -1, \"a\"))", "positive whole number, not -1")]
    [InlineData("(print: (nth: 1.5, \"a\"))", "1st value")]
    [InlineData("(print: (nth: 2))", "at least 2")]
    // 3.3.9 picks nothing for 1e-7; 4.0 refuses it, and that fix applies to both profiles.
    [InlineData("(print: (nth: 1e-7, \"a\"))", "positive whole number, not 1e-7")]
    public void Nth_Errors(string source, string message)
    {
      Assert.Equal("!", Shown(source));
      Assert.Contains(message, FirstError(source));
    }
  }
}
