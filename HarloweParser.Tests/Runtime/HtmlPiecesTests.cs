using System.Text;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// HTML a piece leaves open closes where the piece ends: the passage, a
  /// hook's contents or a printed string, as each is a separate piece of HTML
  /// in Harlowe. The cases were recorded on the Harlowe 3.3.9 build.
  /// </summary>
  public class HtmlPiecesTests
  {
    private static HarloweStory Story(string body, string other = null)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      if (other != null) story.AddPassage(new HarlowePassage { Name = "other", RawBody = other });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    private static RenderResult Render(string body, string other = null) => new StorySession(Story(body, other)).Render();

    /// <summary>The events, compactly: HTML as written, <c>'text'</c>, and <c>[</c> <c>]</c> around a style.</summary>
    private static string Events(RenderResult result) => Events(result.Entries);

    private static string Events(System.Collections.Generic.IReadOnlyList<BufferedRenderOutput.Entry> entries)
    {
      var sb = new StringBuilder();
      foreach (var e in entries)
      {
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Html: sb.Append(e.Content + " "); break;
          case BufferedRenderOutput.Kind.Text: sb.Append("'" + e.Content + "' "); break;
          case BufferedRenderOutput.Kind.PushStyle: sb.Append("[ "); break;
          case BufferedRenderOutput.Kind.PopStyle: sb.Append("] "); break;
          default: sb.Append(e.Kind + " "); break;
        }
      }
      return sb.ToString().TrimEnd();
    }

    [Theory]
    [InlineData("[a <b>x] y", "'a ' <b> 'x' </b> ' y'")]
    [InlineData("(print: \"<b>p\") q", "<b> 'p' </b> ' q'")]
    [InlineData("a <b>x", "'a ' <b> 'x' </b>")]
    [InlineData("[a <b><i>x] y", "'a ' <b> <i> 'x' </i> </b> ' y'")]
    [InlineData("[a [<b>x] y] z", "'a ' <b> 'x' </b> ' y' ' z'")]
    [InlineData("(display: \"other\") y", "<b> 'x' </b> ' y'", "<b>x")]
    [InlineData("(print: [<b>x]) y", "<b> 'x' </b> ' y'")]
    [InlineData("(collapse:)[<b>x] y", "<b> 'x' </b> ' y'")]
    public void WhatAPieceLeavesOpen_ClosesAtItsEnd(string body, string events, string other = null)
    {
      Assert.Equal(events, Events(Render(body, other)));
    }

    [Theory]
    [InlineData("[a <b>x</b> y] z", "'a ' <b> 'x' </b> ' y' ' z'")]
    [InlineData("[a <b>x <i>y</b> z</i>] w", "'a ' <b> 'x ' <i> 'y' </b> ' z' </i> ' w'")]
    [InlineData("[a <b>x</b >y] z", "'a ' <b> 'x' </b > 'y' ' z'")]
    [InlineData("[a <B>x</b>] y", "'a ' <B> 'x' </b> ' y'")]
    [InlineData("[a </i>x] y", "'a ' </i> 'x' ' y'")]
    public void AnEndTag_ClosesTheNearestOfItsNameAndWhatsInsideIt(string body, string events)
    {
      Assert.Equal(events, Events(Render(body)));
    }

    [Theory]
    [InlineData("[a <b/>x] y", "'a ' <b/> 'x' ' y'")]
    [InlineData("[a <br>x <img src=\"a.png\"> <hr>] y", "'a ' <br> 'x ' <img src=\"a.png\"> ' ' <hr> ' y'")]
    [InlineData("[<p>a <p>b] c", "<p> 'a ' <p> 'b' ' c'")]
    [InlineData("[a <b>x</p>y] z", "'a ' <b> 'x' </p> 'y' </b> ' z'")]
    [InlineData("[<style>x</style>y] z", "<style>x</style> 'y' ' z'")]
    public void VoidSelfClosingAndWholeElementsAndP_AreLeftAlone(string body, string events)
    {
      Assert.Equal(events, Events(Render(body)));
    }

    [Theory]
    [InlineData("[a <style>x] b", "'a ' <style> 'x' </style> ' b'")]
    [InlineData("[a <b>x <style>y</b>z] w", "'a ' <b> 'x ' <style> 'y' </b> 'z' </style> </b> ' w'")]
    [InlineData("[a <style><b>x] w", "'a ' <style> <b> 'x' </style> ' w'")]
    [InlineData("[a <SCRIPT type=\"x\">q</script >b] c", "'a ' <SCRIPT type=\"x\"> 'q' </script > 'b' ' c'")]
    [InlineData("a ''<style>x'' b", "'a ' [ <style> 'x' ] ' b' </style>")]
    public void InsideAnOpenScriptOrStyle_OtherTagsAreText(string body, string events)
    {
      Assert.Equal(events, Events(Render(body)));
    }

    [Fact]
    public void ASpan_ContinuesItsParentsPiece()
    {
      Assert.Equal("'a ' <b> 'x' ' y' </b>", Events(Render("a {<b>x} y")));
    }

    [Fact]
    public void ASpanOnAPlainOutput_ContinuesItsParentsPieceToo()
    {
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry };
      registry.Context = ctx;
      var output = new BufferedRenderOutput();
      const string source = "a {<b>x [<i>y]} z";
      new BodyRenderer(output, registry, ctx).Render(new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(source), source));
      Assert.Equal("'a ' <b> 'x ' <i> 'y' </i> ' z' </b>", Events(output.Entries));
    }

    [Fact]
    public void ARevealedHook_IsAPiece()
    {
      var session = new StorySession(Story("(link: \"go\")[<b>x] y"));
      var first = session.Render();
      string region = null;
      foreach (var e in first.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) region = e.Region.Id;
      Assert.Equal("<b> 'x' </b> ' y'", Events(session.DispatchEvent(region)));
    }

    [Theory]
    [InlineData("<span style=\"color:red\">s", "<span style=\"color:red\"> 's' </span> 'x'")]
    [InlineData("<b>s", "<b> 's' </b> <b> 'x' </b>")]
    [InlineData("<span style=\"color:red\"><b>s", "<span style=\"color:red\"> <b> 's' </b> </span> <b> 'x' </b>")]
    [InlineData("<font color=\"red\">s", "<font color=\"red\"> 's' </font> <font color=\"red\"> 'x' </font>")]
    [InlineData("<div style=\"color:red\">s", "<div style=\"color:red\"> 'sx' </div>")]
    [InlineData("<p style=\"color:red\">s<span>t", "<p style=\"color:red\"> 's' <span> 'tx' </span>")]
    [InlineData("<style>s", "<style> 'sx' </style>")]
    [InlineData("<span>s</span>", "<span> 's' </span> 'x'")]
    public void AStartupPassage_EndsAsABrowserEndsItsElement(string startup, string events)
    {
      var story = Story("x");
      story.AddPassage(new HarlowePassage { Name = "s", RawBody = startup, Tags = new System.Collections.Generic.List<string> { "startup" } });
      Assert.Equal(events, Events(new StorySession(story).Render()));
    }

    [Fact]
    public void EachStartupPassage_EndsItsOwnElement()
    {
      var story = Story("x");
      story.AddPassage(new HarlowePassage { Name = "s1", RawBody = "<span>s", Tags = new System.Collections.Generic.List<string> { "startup" } });
      story.AddPassage(new HarlowePassage { Name = "s2", RawBody = "<i>t", Tags = new System.Collections.Generic.List<string> { "startup" } });
      Assert.Equal("<span> 's' </span> <i> 't' </i> <i> 'x' </i>", Events(new StorySession(story).Render()));
    }

    // Inside the style the first left open, the second's start tag and its <b>
    // are text, and its </style> ends it: 3.3.9 shows y and x plain (recorded).
    [Theory]
    [InlineData("<b>t</style>u", "<style> <b> 't' </style> 'ux'")]
    [InlineData("t</style><b>u", "<style> 't' </style> <b> 'u' </b> <b> 'x' </b>")]
    [InlineData("<b>t", "<style> <b> 'tx' </style>")]
    public void AStartupPassage_CarriesOnInsideAStyleTheOneBeforeLeftOpen(string second, string events)
    {
      var story = Story("x");
      story.AddPassage(new HarlowePassage { Name = "s1", RawBody = "<style>", Tags = new System.Collections.Generic.List<string> { "startup" } });
      story.AddPassage(new HarlowePassage { Name = "s2", RawBody = second, Tags = new System.Collections.Generic.List<string> { "startup" } });
      Assert.Equal(events, Events(new StorySession(story).Render()));
    }
  }
}
