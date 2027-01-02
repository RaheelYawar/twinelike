using System;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary><c>(current-date:)</c>, <c>(current-time:)</c>, <c>(weekday:)</c> and <c>(monthday:)</c>, which read <see cref="StorySession.Now"/>.</summary>
  public class DateMacroTests
  {
    private static StorySession Open(string body, DateTime? now = null)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      var session = new StorySession(story, 42) { OutputFeatures = OutputFeatures.Dialogs };
      if (now != null) session.Now = () => now.Value;
      return session;
    }

    private static string Shown(RenderResult page)
    {
      var text = new StringBuilder();
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text) text.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) text.Append("!");
      return text.ToString();
    }

    /// <summary>What 3.3.9 shows with its clock at that time.</summary>
    [Theory]
    [InlineData("(current-date:)", "Wed Dec 31 1969")]
    [InlineData("(current-time:)", "4:00 PM")]
    [InlineData("(weekday:)", "Wednesday")]
    [InlineData("(monthday:)", "31")]
    [InlineData("(print: (monthday:) + 1)", "32")]
    [InlineData("(print: (source: (current-date:)))", "\"Wed Dec 31 1969\"")]
    [InlineData("(monthday: 1)", "!")]
    public void AsInABrowser(string body, string expected)
      => Assert.Equal(expected, Shown(Open(body, new DateTime(1969, 12, 31, 16, 0, 0)).Render()));

    [Theory]
    [InlineData(0, 5, "12:05 AM")]
    [InlineData(12, 0, "12:00 PM")]
    [InlineData(23, 59, "11:59 PM")]
    public void TheTimeIsOnATwelveHourClock(int hour, int minute, string expected)
      => Assert.Equal(expected, Shown(Open("(current-time:)", new DateTime(2027, 1, 4, hour, minute, 30)).Render()));

    [Fact]
    public void ADayBelowTenHasAZeroInADate()
      => Assert.Equal("Mon Jan 04 2027 4", Shown(Open("(current-date:) (monthday:)", new DateTime(2027, 1, 4)).Render()));

    /// <summary>The page is played again after a dialog, and what it showed before must still hold.</summary>
    [Fact]
    public void ADialogDoesNotMoveTheClock()
    {
      var session = Open("(set: $a to (current-time:))(alert: \"x\")(print: $a) (current-time:)");
      var times = new[] { new DateTime(2027, 1, 4, 9, 0, 0), new DateTime(2027, 1, 4, 10, 0, 0) };
      int asked = 0;
      session.Now = () => times[asked++];
      string ok = session.Render().Dialog.Buttons[0].Id;
      Assert.Equal("9:00 AM 10:00 AM", Shown(session.DispatchEvent(ok)));
      Assert.Equal(2, asked);
    }

    [Fact]
    public void WithoutAClockItIsTheSystems()
    {
      var before = DateTime.Now.Date;
      string shown = Shown(Open("(monthday:)").Render());
      Assert.Contains(shown, new[] { before.Day.ToString(), DateTime.Now.Day.ToString() });
      Assert.Throws<ArgumentNullException>(() => Open("").Now = null);
    }
  }
}
