using System;
using Harlowe.Runtime;
using Harlowe.Twee;
using Xunit;

namespace Harlowe.Tests.Twee
{
  // A story's JavaScript and stylesheet: read from Twine HTML and Twee, kept
  // out of the playable passages, set through the two properties, and written
  // back to Twee. The rules follow the Twee 3 spec's special tags, the Twine 2
  // HTML output spec, Tweego and Extwee.
  public class StoryCodeTests
  {
    private static HarloweStory Twee(params string[] lines) => new TweeReader().Read(string.Join("\n", lines));
    private static string Write(HarloweStory story) => new TweeWriter().Write(story);

    private static string Html(string children, string passages = "<tw-passagedata pid=\"1\" name=\"Start\" tags=\"\" position=\"0,0\">Hello.</tw-passagedata>")
      => "<html><body><tw-storydata name=\"S\" startnode=\"1\" format=\"Harlowe\" format-version=\"3.3.9\" ifid=\"00000000-0000-4000-8000-000000000001\">"
        + children + passages + "</tw-storydata></body></html>";

    private const string Data = "{ \"ifid\": \"00000000-0000-4000-8000-000000000002\", \"format\": \"Harlowe\", \"format-version\": \"3.3.9\", \"start\": \"Start\" }";

    // ----- HTML -----

    [Fact]
    public void Html_ReadsBothByType()
    {
      var story = new HarloweStory(Html("<style type=\"text/twine-css\">a { color: red; }</style><script type=\"text/twine-javascript\">window.x = 1;</script>"));
      Assert.Equal("a { color: red; }", story.StoryStylesheet);
      Assert.Equal("window.x = 1;", story.StoryJavaScript);
      Assert.True(story.HasStoryStylesheet);
      Assert.True(story.HasStoryJavaScript);
    }

    [Fact]
    public void Html_ReadsBothByIdAlone()
    {
      var story = new HarloweStory(Html("<style id=\"twine-user-stylesheet\">b {}</style><script id=\"twine-user-script\">y();</script>"));
      Assert.Equal("b {}", story.StoryStylesheet);
      Assert.Equal("y();", story.StoryJavaScript);
    }

    [Fact]
    public void Html_ReadsBothByRoleAlone_IgnoringCase()
    {
      var story = new HarloweStory(Html("<style role=\"StyleSheet\">c {}</style><script role=\"SCRIPT\">z();</script>"));
      Assert.Equal("c {}", story.StoryStylesheet);
      Assert.Equal("z();", story.StoryJavaScript);
    }

    [Fact]
    public void Html_TypeIgnoresCase()
    {
      var story = new HarloweStory(Html("<script type=\" TEXT/Twine-JavaScript \">w();</script>"));
      Assert.Equal("w();", story.StoryJavaScript);
    }

    [Fact]
    public void Html_IdMatchesExactly_AsHtmlIdsDo()
    {
      var story = new HarloweStory(Html("<script id=\"Twine-User-Script\">no();</script>"));
      Assert.Equal(string.Empty, story.StoryJavaScript);
    }

    [Fact]
    public void Html_TwineExport_AnElementWithAllThreeAttributesCountsOnce()
    {
      var story = new HarloweStory(Html("<script role=\"script\" id=\"twine-user-script\" type=\"text/twine-javascript\">once();</script>"));
      Assert.Equal("once();", story.StoryJavaScript);
    }

    [Fact]
    public void Html_WhitespaceOnlyElements_GiveNoCode()
    {
      var story = new HarloweStory(Html("<style role=\"stylesheet\" id=\"twine-user-stylesheet\" type=\"text/twine-css\">\n</style><script role=\"script\" id=\"twine-user-script\" type=\"text/twine-javascript\">\n  \n</script>"
        + "<style type=\"text/twine-css\"> </style><script type=\"text/twine-javascript\">\t</script>"));
      Assert.Equal(string.Empty, story.StoryStylesheet);
      Assert.Equal(string.Empty, story.StoryJavaScript);
      Assert.False(story.HasStoryStylesheet);
      Assert.False(story.HasStoryJavaScript);
    }

    [Fact]
    public void Html_AnEmptyElementBesideCode_AddsNoNewline()
    {
      var story = new HarloweStory(Html("<script type=\"text/twine-javascript\">\n</script><script type=\"text/twine-javascript\">a();</script>"));
      Assert.Equal("a();", story.StoryJavaScript);
    }

    [Fact]
    public void Html_SeveralElements_JoinWithNewlines()
    {
      var story = new HarloweStory(Html("<script type=\"text/twine-javascript\">a();</script><script type=\"text/twine-javascript\">b();</script>"));
      Assert.Equal("a();\nb();", story.StoryJavaScript);
    }

    [Fact]
    public void Html_OnlyDirectChildrenOfTheStoryCount()
    {
      var story = new HarloweStory(Html(string.Empty,
        "<tw-passagedata pid=\"1\" name=\"Start\" tags=\"\" position=\"0,0\"><script type=\"text/twine-javascript\">no();</script></tw-passagedata>"));
      Assert.Equal(string.Empty, story.StoryJavaScript);
    }

    [Fact]
    public void Html_UnmarkedElements_AreNotCode()
    {
      var story = new HarloweStory(Html("<script>plain();</script><style>p {}</style>"));
      Assert.Equal(string.Empty, story.StoryJavaScript);
      Assert.Equal(string.Empty, story.StoryStylesheet);
    }

    [Fact]
    public void Html_Archive_OnlyTheFirstStorysCodeCounts()
    {
      string first = "<tw-storydata name=\"A\" startnode=\"1\" format=\"Harlowe\" format-version=\"3.3.9\" ifid=\"00000000-0000-4000-8000-00000000000A\"><script type=\"text/twine-javascript\">first();</script><tw-passagedata pid=\"1\" name=\"One\">1</tw-passagedata></tw-storydata>";
      string second = "<tw-storydata name=\"B\" startnode=\"1\" format=\"Harlowe\" format-version=\"3.3.9\" ifid=\"00000000-0000-4000-8000-00000000000B\"><script type=\"text/twine-javascript\">second();</script><tw-passagedata pid=\"1\" name=\"Two\">2</tw-passagedata></tw-storydata>";
      var story = new HarloweStory(first + second);
      Assert.Equal("first();", story.StoryJavaScript);
    }

    [Fact]
    public void Html_CodeIsTakenRaw()
    {
      var story = new HarloweStory(Html("<script type=\"text/twine-javascript\">if (a &amp;&amp; b) { s = \"</p>\"; }</script>"));
      Assert.Equal("if (a &amp;&amp; b) { s = \"</p>\"; }", story.StoryJavaScript);
    }

    [Fact]
    public void Html_PassageDataTaggedScript_StaysPlayable()
    {
      var story = new HarloweStory(Html(string.Empty,
        "<tw-passagedata pid=\"1\" name=\"Start\" tags=\"\" position=\"0,0\">Hi.</tw-passagedata><tw-passagedata pid=\"2\" name=\"Code\" tags=\"script\" position=\"0,0\">x</tw-passagedata>"));
      Assert.NotNull(story.GetPassage("Code"));
      Assert.Equal(string.Empty, story.StoryJavaScript);
    }

    // ----- Twee -----

    [Fact]
    public void Twee_CodeBlocks_LeaveThePlayablePassages()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "(print: (passages:)'s length)", "",
        ":: Look [stylesheet]", "@media (min-width: 600px) { a { color: blue; } }", "", ":: Run [script]", "if (x) { y([[z]]); }");
      Assert.Equal(1, story.PassageCount);
      Assert.Null(story.GetPassage("Look"));
      Assert.Null(story.GetPassage("Run"));
      Assert.Empty(story.GetBrokenLinks());
      Assert.Empty(story.GetParseErrors());
      Assert.Equal("@media (min-width: 600px) { a { color: blue; } }", story.StoryStylesheet);
      Assert.Equal("if (x) { y([[z]]); }", story.StoryJavaScript);
      Assert.Equal("1", new StorySession(story).Render().Text);
    }

    [Fact]
    public void Twee_SeveralBlocksOfAKind_JoinWithNewlines_LeavingOutEmptyOnes()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: A [script]", "a();", "", ":: Blank [script]", "  ", "", ":: B [script]", "b();");
      Assert.Equal("a();\nb();", story.StoryJavaScript);
    }

    [Fact]
    public void Twee_ABlockWithBothTags_IsAScript()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: Both [script stylesheet]", "both();");
      Assert.Equal("both();", story.StoryJavaScript);
      Assert.Equal(string.Empty, story.StoryStylesheet);
    }

    [Fact]
    public void Twee_MatchingIsByTagNotName()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: Story JavaScript", "Just a passage.");
      Assert.NotNull(story.GetPassage("Story JavaScript"));
      Assert.Equal(string.Empty, story.StoryJavaScript);
    }

    [Fact]
    public void Twee_StoryTitleAndStoryData_WinOverTheTags()
    {
      var story = Twee(":: StoryTitle [stylesheet]", "The Title", "", ":: StoryData [script]", Data, "", ":: Start", "x");
      Assert.Equal("The Title", story.StoryName);
      Assert.Equal("Harlowe", story.Format);
      Assert.Equal(string.Empty, story.StoryJavaScript);
      Assert.Equal(string.Empty, story.StoryStylesheet);
    }

    [Fact]
    public void Twee_PidsStayConsecutive()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: Code [script]", "c();", "", ":: Next", "y");
      Assert.Equal("1", story.GetPassage("Start").Pid);
      Assert.Equal("2", story.GetPassage("Next").Pid);
    }

    [Fact]
    public void Twee_ANameUsedByCodeAndAPassage_Throws()
    {
      Assert.Throws<HarloweParseException>(() => Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: Start [script]", "c();"));
      Assert.Throws<HarloweParseException>(() => Twee(":: StoryData", Data, "", ":: Code [script]", "c();", "", ":: Code [stylesheet]", "p {}"));
    }

    [Fact]
    public void Twee_AScriptTaggedStartup_NeverRuns()
    {
      var story = Twee(":: StoryData", Data, "", ":: Init [script startup]", "(set: $x to 5)", "", ":: Start", "$x");
      Assert.Equal("0", new StorySession(story).Render().Text);
    }

    [Fact]
    public void Twee_AStartNamingACodePassage_IsUnresolved()
    {
      string data = "{ \"ifid\": \"00000000-0000-4000-8000-000000000003\", \"format\": \"Harlowe\", \"format-version\": \"3.3.9\", \"start\": \"Code\" }";
      var story = Twee(":: StoryData", data, "", ":: Code [script]", "c();", "", ":: Other", "x");
      Assert.Null(story.GetStartPassage());
    }

    // ----- Setters -----

    [Fact]
    public void Setters_NullEmptyAndWhitespace_Clear()
    {
      var story = new HarloweStory();
      story.StoryJavaScript = "a();";
      Assert.Equal("a();", story.StoryJavaScript);
      story.StoryJavaScript = null;
      Assert.Equal(string.Empty, story.StoryJavaScript);
      story.StoryJavaScript = "b();";
      story.StoryJavaScript = "   ";
      Assert.Equal(string.Empty, story.StoryJavaScript);
      Assert.False(story.HasStoryJavaScript);
      story.StoryStylesheet = string.Empty;
      Assert.Equal(string.Empty, story.StoryStylesheet);
    }

    [Fact]
    public void Setters_SettingOneKind_LeavesTheOther()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: Both [script stylesheet]", "both();", "", ":: Look [stylesheet]", "p {}");
      story.StoryStylesheet = "q {}";
      Assert.Equal("q {}", story.StoryStylesheet);
      Assert.Equal("both();", story.StoryJavaScript);
      story.StoryJavaScript = "new();";
      Assert.Equal("new();", story.StoryJavaScript);
      Assert.Equal("q {}", story.StoryStylesheet);
    }

    // ----- Round-trip -----

    [Fact]
    public void RoundTrip_TweeCodeComesBackUnchanged()
    {
      string source = string.Join("\n", ":: StoryData", Data, "", ":: Start", "x", "",
        ":: Code \\[1\\] [script lib\\]x] {\"position\":\"10,20\"}", "c();", "", ":: Empty [stylesheet]", "", ":: Next", "y");
      string written = Write(new TweeReader().Read(source));
      Assert.Contains(":: Code \\[1\\] [script lib\\]x] {\"position\":\"10,20\"}\nc();", written);
      Assert.Contains(":: Empty [stylesheet]", written);
      var again = new TweeReader().Read(written);
      Assert.Equal("c();", again.StoryJavaScript);
      Assert.Equal(2, again.PassageCount);
      Assert.Equal(written, Write(again));
    }

    [Fact]
    public void RoundTrip_CssLineStartingWithDoubleColon_ComesBackWhole()
    {
      var story = new HarloweStory();
      story.AddPassage(new HarlowePassage { Name = "Start", Body = "x" });
      story.StoryStylesheet = "a {}\n::selection { color: red; }";
      var again = new TweeReader().Read(Write(story));
      Assert.Equal("a {}\n::selection { color: red; }", again.StoryStylesheet);
      Assert.Equal(1, again.PassageCount);
    }

    [Fact]
    public void RoundTrip_HtmlCode_IsWrittenUnderTweegosNames()
    {
      string written = Write(new HarloweStory(Html("<style type=\"text/twine-css\">p {}</style><script type=\"text/twine-javascript\">go();</script>")));
      Assert.Contains(":: Story Stylesheet [stylesheet]\np {}", written);
      Assert.Contains(":: Story JavaScript [script]\ngo();", written);
      Assert.True(written.IndexOf(":: Story Stylesheet", StringComparison.Ordinal) < written.IndexOf(":: Start", StringComparison.Ordinal));
    }

    [Fact]
    public void RoundTrip_HtmlWithoutCode_WritesNoCodePassages()
    {
      string written = Write(new HarloweStory(Html("<style type=\"text/twine-css\">\n</style><script type=\"text/twine-javascript\">\n</script>")));
      Assert.DoesNotContain("[script]", written);
      Assert.DoesNotContain("[stylesheet]", written);
    }

    [Fact]
    public void RoundTrip_AMadeUpNameSkipsOneAPassageHas()
    {
      var story = new HarloweStory(Html("<script type=\"text/twine-javascript\">go();</script>",
        "<tw-passagedata pid=\"1\" name=\"Start\" tags=\"\" position=\"0,0\">x</tw-passagedata><tw-passagedata pid=\"2\" name=\"Story JavaScript\" tags=\"\" position=\"0,0\">A passage.</tw-passagedata>"));
      string written = Write(story);
      Assert.Contains(":: Story JavaScript 2 [script]\ngo();", written);
      var again = new TweeReader().Read(written);
      Assert.Equal("go();", again.StoryJavaScript);
      Assert.NotNull(again.GetPassage("Story JavaScript"));
    }

    // A host can't see the code passages' names, so it can add or rename a
    // story passage onto one. The written Twee must still read back.
    [Fact]
    public void RoundTrip_APassageAddedUnderACodeBlocksName_RenamesTheCodeBlock()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: X [script] {\"position\":\"5,5\"}", "c();");
      story.AddPassage(new HarlowePassage { Name = "X", Body = "A passage." });
      string written = Write(story);
      Assert.Contains(":: X 2 [script] {\"position\":\"5,5\"}\nc();", written);
      var again = new TweeReader().Read(written);
      Assert.Equal("c();", again.StoryJavaScript);
      Assert.Equal("A passage.", again.GetPassage("X").RawBody);
      Assert.Equal(written, Write(again));
    }

    [Fact]
    public void RoundTrip_APassageRenamedToACodeBlocksName_RenamesTheCodeBlock()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: Other", "y", "", ":: Y [stylesheet]", "p {}");
      Assert.True(story.RenamePassage("Other", "Y"));
      string written = Write(story);
      Assert.Contains(":: Y 2 [stylesheet]\np {}", written);
      var again = new TweeReader().Read(written);
      Assert.Equal("p {}", again.StoryStylesheet);
      Assert.Equal("y", again.GetPassage("Y").RawBody);
    }

    [Fact]
    public void RoundTrip_ACodeBlocksNameWinsOverAMadeUpOne()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: Story Stylesheet [script]", "a();");
      story.StoryStylesheet = "p {}";
      string written = Write(story);
      Assert.Contains(":: Story Stylesheet [script]\na();", written);
      Assert.Contains(":: Story Stylesheet 2 [stylesheet]\np {}", written);
      var again = new TweeReader().Read(written);
      Assert.Equal("a();", again.StoryJavaScript);
      Assert.Equal("p {}", again.StoryStylesheet);
    }

    [Fact]
    public void RoundTrip_RenamingACodeBlock_LeavesAnothersNameAlone()
    {
      var story = Twee(":: StoryData", Data, "", ":: Start", "x", "", ":: X [script]", "a();", "", ":: X 2 [script]", "b();");
      story.AddPassage(new HarlowePassage { Name = "X", Body = "A passage." });
      string written = Write(story);
      Assert.Contains(":: X 3 [script]\na();", written);
      Assert.Contains(":: X 2 [script]\nb();", written);
      var again = new TweeReader().Read(written);
      Assert.Equal("a();\nb();", again.StoryJavaScript);
      Assert.Equal("A passage.", again.GetPassage("X").RawBody);
    }

    // ----- CountStoriesInHtml -----

    [Fact]
    public void Count_NullThrows()
    {
      Assert.Throws<ArgumentNullException>(() => HarloweStory.CountStoriesInHtml(null));
    }

    [Fact]
    public void Count_IsZeroForPagesThatArentStories()
    {
      Assert.Equal(0, HarloweStory.CountStoriesInHtml(string.Empty));
      Assert.Equal(0, HarloweStory.CountStoriesInHtml("<html><body><p>Not a story.</p></body></html>"));
      Assert.Equal(0, HarloweStory.CountStoriesInHtml("<html><!-- <tw-storydata name=\"x\"></tw-storydata> --></html>"));
      Assert.Equal(0, HarloweStory.CountStoriesInHtml("<html><script>var s = \"<tw-storydata></tw-storydata>\";</script></html>"));
    }

    [Fact]
    public void Count_CountsStoryElements()
    {
      Assert.Equal(1, HarloweStory.CountStoriesInHtml(Html(string.Empty)));
      Assert.Equal(1, HarloweStory.CountStoriesInHtml(TestFixture.TestFileHtml));
      string one = "<tw-storydata name=\"N\" startnode=\"1\"><tw-passagedata pid=\"1\" name=\"P\">p</tw-passagedata></tw-storydata>";
      Assert.Equal(3, HarloweStory.CountStoriesInHtml(one + one + one));
    }
  }
}
