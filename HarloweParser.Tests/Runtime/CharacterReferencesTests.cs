using System;
using System.Collections.Generic;
using System.Text;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Character references decode as Harlowe 3.3.9's browser decodes them, in
  /// the places it does, and a piece of only text keeps a reference without
  /// its semicolon as written. The rendering cases were recorded on the 3.3.9
  /// build.
  /// </summary>
  public class CharacterReferencesTests
  {
    [Theory]
    [InlineData("a &amp; b", "a & b")]
    [InlineData("&check; &lsqb;", "✓ [")]
    [InlineData("&NotEqualTilde;", "≂̸")]
    [InlineData("&Afr;", "𝔄")]
    [InlineData("&fjlig;", "fj")]
    [InlineData("&amp b", "& b")]
    [InlineData("&ampx", "&x")]
    [InlineData("&notit;", "¬it;")]
    [InlineData("&notin;", "∉")]
    [InlineData("&notin", "¬in")]
    [InlineData("&lt;b&gt;", "<b>")]
    public void Names_DecodeByTheLongestMatch(string text, string decoded)
    {
      Assert.Equal(decoded, CharacterReferences.Decode(text));
    }

    [Theory]
    [InlineData("&Amp;")]
    [InlineData("&xyz;")]
    [InlineData("& b")]
    [InlineData("a&")]
    [InlineData("&;")]
    [InlineData("&#x;")]
    [InlineData("&#;")]
    [InlineData("&#a;")]
    [InlineData("plain")]
    public void WhatIsntAReference_StaysAsWritten(string text)
    {
      Assert.Equal(text, CharacterReferences.Decode(text));
    }

    [Fact]
    public void ARunLongerThanAnyName_StaysAsWritten()
    {
      string text = "&" + new string('a', 40) + ";";
      Assert.Equal(text, CharacterReferences.Decode(text));
    }

    [Theory]
    [InlineData("&#65;", "A")]
    [InlineData("&#65", "A")]
    [InlineData("&#x41;", "A")]
    [InlineData("&#X41", "A")]
    [InlineData("&#x1F600;", "😀")]
    [InlineData("&#0;", "�")]
    [InlineData("&#xD800;", "�")]
    [InlineData("&#x110000;", "�")]
    [InlineData("&#99999999999;", "�")]
    [InlineData("&#128;", "€")]
    [InlineData("&#x9F;", "Ÿ")]
    [InlineData("&#129;", "\u0081")]
    [InlineData("&#9;", "\t")]
    public void Numbers_DecodeWithHtmlsReplacements(string text, string decoded)
    {
      Assert.Equal(decoded, CharacterReferences.Decode(text));
    }

    [Theory]
    [InlineData("?a=1&copy=2", "?a=1&copy=2")]
    [InlineData("&ampx", "&ampx")]
    [InlineData("&copy 2", "© 2")]
    [InlineData("&amp;x", "&x")]
    [InlineData("&notin;", "∉")]
    [InlineData("&#65x", "Ax")]
    public void AnAttributesValue_KeepsANameWithoutItsSemicolonBeforeALetterOrEquals(string value, string decoded)
    {
      Assert.Equal(decoded, CharacterReferences.DecodeAttribute(value));
    }

    [Fact]
    public void Null_Throws()
    {
      Assert.Throws<ArgumentNullException>(() => CharacterReferences.Decode(null));
      Assert.Throws<ArgumentNullException>(() => CharacterReferences.DecodeAttribute(null));
    }

    private static HarloweStory Story(string body, params string[] others)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      for (int i = 0; i + 1 < others.Length; i += 2) story.AddPassage(new HarlowePassage { Name = others[i], RawBody = others[i + 1] });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    private static RenderResult Render(string body, params string[] others) => new StorySession(Story(body, others)).Render();

    /// <summary>The text a render shows, link labels included, with <c>|</c> for an HTML tag.</summary>
    private static string Shown(RenderResult result)
    {
      var sb = new StringBuilder();
      foreach (var e in result.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.Text || e.Kind == BufferedRenderOutput.Kind.Link) sb.Append(e.Content);
        else if (e.Kind == BufferedRenderOutput.Kind.Html) sb.Append('|');
      }
      return sb.ToString();
    }

    [Theory]
    [InlineData("a&amp b", "a&amp b")]
    [InlineData("a&amp b &x;", "a& b &x;")]
    [InlineData("a&amp b\nc", "a& b\nc")]
    [InlineData("''x'' a&amp b", "x a& b")]
    [InlineData("x\n[a&amp b]", "x\na&amp b")]
    [InlineData("x\n[a&amp; b]", "x\na& b")]
    [InlineData("(print: \"a&amp b\")", "a&amp b")]
    [InlineData("(print: \"a&amp\nb\")", "a&\nb")]
    [InlineData("(print: \"a&amp; b &amp c\")", "a& b & c")]
    [InlineData("(print: \"''x'' a&amp b\")", "x a& b")]
    [InlineData("x(display: \"other\")y", "xa&amp by", "other", "a&amp b")]
    [InlineData("I&notit; x<br>", "I¬it; x|")]
    [InlineData("&amp=1 &ampx &AMP; &Amp; &fjlig;<br>", "&=1 &x & &Amp; fj|")]
    public void APieceOfOnlyText_KeepsAReferenceWithoutItsSemicolon(string body, string shown, string otherName = null, string other = null)
    {
      var result = otherName == null ? Render(body) : Render(body, otherName, other);
      Assert.Equal(shown, Shown(result));
    }

    [Fact]
    public void LinkLabels_AndTargets_AreDecoded()
    {
      var result = Render("[[a&amp b->x&amp;y]]", "x&y", "o");
      var link = Find(result, BufferedRenderOutput.Kind.Link);
      Assert.Equal("a& b", link.Content);
      Assert.Equal("x&y", link.Target);
    }

    [Theory]
    [InlineData("[[go->a&#39;b]]", "a'b")]
    [InlineData("[[go->&amp;copy]]", "&copy")]
    [InlineData("[[go->&copy]]", "&copy")]
    [InlineData("[[go->''&copy'']]", "\u00A9")]
    [InlineData("[[go->&amp;eacute;]]", "\u00E9")]
    public void ATarget_DecodesAsReferenceDoes(string body, string name)
      => Assert.Equal(name, Find(Render(body, name, "o"), BufferedRenderOutput.Kind.Link).Target);

    [Fact]
    public void ABrokenLinksLabel_IsDecoded()
    {
      var result = Render("[[a&amp b->nowhere]]");
      Assert.Equal("a& b", Find(result, BufferedRenderOutput.Kind.Text).Content);
      Assert.Contains("nowhere", Find(result, BufferedRenderOutput.Kind.Error).Content);
    }

    [Fact]
    public void ALinkMacrosLabel_IsDecoded()
    {
      Assert.Equal("a& b", Shown(Render("(link: \"a&amp b\")[x]")));
    }

    // With no tree to plant a link in, a link macro shows its label as text,
    // decoded as a planted label is.
    [Theory]
    [InlineData("(link-show: \"a&amp;b\", ?h)|h)[x]")]
    [InlineData("(link-undo: \"a&amp;b\")")]
    public void ALinkMacrosLabelOnAPlainOutput_IsDecoded(string source)
    {
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry };
      registry.Context = ctx;
      var output = new BufferedRenderOutput();
      new BodyRenderer(output, registry, ctx).Render(new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(source), source));
      Assert.StartsWith("a&b", output.Text);
    }

    [Theory]
    [InlineData("(link-undo: \"go\", \"a&amp b\")", "a&amp b")]
    [InlineData("(link-undo: \"go\", \"a&amp b\nc\")", "a& b\nc")]
    public void LinkUndosText_IsAPieceOfItsOwn(string body, string shown)
    {
      Assert.Equal(shown, Shown(Render(body)));
    }

    [Theory]
    [InlineData("(verbatim:)[a &amp; b]")]
    [InlineData("`a &amp; b`")]
    [InlineData("(verbatim-print: \"a &amp; b\")")]
    [InlineData("|a)[a &amp; b](verbatim:)(show: ?a)")]
    [InlineData("|a>[a &amp; b](verbatim:)(rerun: ?a)")]
    public void VerbatimText_StaysAsWritten(string body)
    {
      Assert.Contains("a &amp; b", Shown(Render(body)));
    }

    [Fact]
    public void HtmlAndErrors_StayAsWritten()
    {
      var result = Render("<img alt=\"&amp;\">(goto: \"a&amp;b\")");
      Assert.Equal("<img alt=\"&amp;\">", Find(result, BufferedRenderOutput.Kind.Html).Content);
      Assert.Contains("a&amp;b", Find(result, BufferedRenderOutput.Kind.Error).Content);
    }

    [Fact]
    public void AStringTarget_SearchesDecodedText()
    {
      Assert.Equal("a X b", Shown(Render("a &amp; b(replace: \"&\")[X]")));
    }

    [Fact]
    public void ASpan_CollapsesADecodedNoBreakSpace()
    {
      Assert.Equal("a b", Shown(Render("{a &nbsp; b}")));
    }

    [Fact]
    public void HtmlOutput_EscapesTheDecodedTextOnce()
    {
      var html = new BufferedRenderOutput();
      Render("a &amp; b").ReplayTo(new HtmlRenderOutput(html));
      Assert.Equal("a &amp; b", html.Text);
    }

    private static HarloweStory WithStartups(string body, params string[] startups)
    {
      var story = Story(body);
      for (int i = 0; i < startups.Length; i++)
        story.AddPassage(new HarlowePassage { Name = "s" + i, RawBody = startups[i], Tags = new List<string> { "startup" } });
      return story;
    }

    [Theory]
    [InlineData("s", "sa& b")]
    [InlineData(" ", " a& b")]
    [InlineData("(set: $q to 1)", "a& b")]
    [InlineData("", "a&amp b")]
    public void AStartupPassageWithContent_JoinsThePassagesPiece(string startup, string shown)
    {
      Assert.Equal(shown, Shown(new StorySession(WithStartups("a&amp b", startup)).Render()));
    }

    private static BufferedRenderOutput.Entry Find(RenderResult result, BufferedRenderOutput.Kind kind)
    {
      foreach (var e in result.Entries)
        if (e.Kind == kind) return e;
      throw new InvalidOperationException("no " + kind + " entry");
    }
  }
}
