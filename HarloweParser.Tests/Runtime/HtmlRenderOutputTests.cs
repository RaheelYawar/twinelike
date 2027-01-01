using System;
using System.Globalization;
using System.Threading;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Tests for <see cref="HtmlRenderOutput"/> — the adapter that translates
  /// semantic <see cref="StyleSpec"/> events back to HTML for web consumers
  /// (and as the back-compat path for tests that assert HTML output).
  /// </summary>
  public class HtmlRenderOutputTests
  {
    private static (BufferedRenderOutput buf, ILinkLabelOutput sink) NewSink()
    {
      var buf = new BufferedRenderOutput();
      return (buf, new HtmlRenderOutput(buf));
    }

    [Fact]
    public void BeginLink_ForwardsTyped_LabelEscapedByTextChannel()
    {
      var (buf, sink) = NewSink();
      sink.BeginLink("P2");
      sink.Text("a<b");
      sink.EndLink();
      Assert.Equal(BufferedRenderOutput.Kind.BeginLink, buf.Entries[0].Kind);
      Assert.Equal("P2", buf.Entries[0].Target);
      Assert.Equal("a&lt;b", buf.Entries[1].Content);
      Assert.Equal(BufferedRenderOutput.Kind.EndLink, buf.Entries[2].Kind);
    }

    [Fact]
    public void Bold_EmitsBTags()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Bold = true });
      sink.Text("hi");
      sink.PopStyle();
      Assert.Equal("<b>hi</b>", buf.Text);
    }

    [Fact]
    public void Italic_EmitsITags()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Italic = true });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<i>x</i>", buf.Text);
    }

    [Fact]
    public void Underline_EmitsUTags()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Underline = true });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<u>x</u>", buf.Text);
    }

    [Fact]
    public void Strikethrough_EmitsSTags()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Strikethrough = true });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<s>x</s>", buf.Text);
    }

    [Fact]
    public void NestedPushes_NestTagsInOrder()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Bold = true });
      sink.PushStyle(new StyleSpec { Italic = true });
      sink.Text("x");
      sink.PopStyle();
      sink.PopStyle();
      Assert.Equal("<b><i>x</i></b>", buf.Text);
    }

    [Fact]
    public void MultipleFlagsOneSpec_EmitsMultipleTags()
    {
      // A single PushStyle with both bold and italic emits both <b> and <i>;
      // PopStyle closes both in reverse.
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Bold = true, Italic = true });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<b><i>x</i></b>", buf.Text);
    }

    [Fact]
    public void EmptySpec_EmitsNothing()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec());
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("x", buf.Text);
    }

    [Fact]
    public void Color_EmitsSpanWithStyle()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Color = "red" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"color: red;\">x</span>", buf.Text);
    }

    [Fact]
    public void BackgroundColor_EmitsSpanWithStyle()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { BackgroundColor = "yellow" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"background-color: yellow;\">x</span>", buf.Text);
    }

    [Fact]
    public void FontFamily_EmitsSpanWithStyle()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { FontFamily = "serif" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"font-family: serif;\">x</span>", buf.Text);
    }

    [Fact]
    public void FontSize_EmitsSpanWithStyle()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { FontSize = "120%" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"font-size: 120%;\">x</span>", buf.Text);
    }

    [Fact]
    public void FlagPlusValue_CollapsesToSingleSpan()
    {
      // When a value field is set, all flags fold into the same span's
      // style attribute rather than sandwiching the span between short tags.
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Bold = true, Color = "red" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"color: red; font-weight: bold;\">x</span>", buf.Text);
    }

    [Fact]
    public void UserSuppliedColor_IsAttributeEscaped()
    {
      // Defensive against a story variable like (text-color: $userInput) where
      // $userInput contains attribute-breaking characters.
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Color = "\"; alert(1) //" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("&quot;", buf.Text);
      Assert.DoesNotContain("alert(1) //\"", buf.Text);
    }

    [Fact]
    public void TextHtmlLinkError_PassThrough()
    {
      var (buf, sink) = NewSink();
      sink.Text("a");
      sink.Html("<br/>");
      sink.Link("text", "target");
      sink.Error("oops");
      Assert.Equal("a<br/>", buf.Text);
      // Link and Error stay on their own channels; not in the text stream.
      var entries = buf.Entries;
      Assert.Equal(BufferedRenderOutput.Kind.Link, entries[2].Kind);
      Assert.Equal(BufferedRenderOutput.Kind.Error, entries[3].Kind);
    }

    [Fact]
    public void Text_EscapesAngleBracketsAndAmpersand()
    {
      // The adapter emits HTML structure around prose; literal `<`, `>`, `&`
      // in story text would otherwise be eaten or misrendered by the browser.
      var (buf, sink) = NewSink();
      sink.Text("2 < 3 && 4 > 1");
      Assert.Equal("2 &lt; 3 &amp;&amp; 4 &gt; 1", buf.Text);
    }

    [Fact]
    public void Text_EscapesEmbeddedMarkupSoItCannotInject()
    {
      // A story variable rendered through Text() must not be able to inject
      // live HTML — even though IF authoring rarely sees untrusted content,
      // the adapter still treats Text as text-context, not raw HTML.
      var (buf, sink) = NewSink();
      sink.Text("<img src=x onerror=alert(1)>");
      Assert.Equal("&lt;img src=x onerror=alert(1)&gt;", buf.Text);
      Assert.DoesNotContain("<img", buf.Text);
    }

    [Fact]
    public void Html_StaysRawForAuthorEmbeddedMarkup()
    {
      // Html() is the explicit raw-passthrough channel; author HTML in
      // passage source reaches the browser intact.
      var (buf, sink) = NewSink();
      sink.Html("<br/>");
      Assert.Equal("<br/>", buf.Text);
    }

    [Fact]
    public void Text_InsideStyleSpan_IsStillEscaped()
    {
      // Escaping has to happen regardless of surrounding style tags — a span
      // wrapper doesn't change the content context.
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Bold = true });
      sink.Text("a < b");
      sink.PopStyle();
      Assert.Equal("<b>a &lt; b</b>", buf.Text);
    }

    [Fact]
    public void Text_NullOrEmpty_IsHandled()
    {
      var (buf, sink) = NewSink();
      sink.Text(string.Empty);
      sink.Text(null);
      Assert.Equal(string.Empty, buf.Text);
    }

    [Fact]
    public void PopStyle_WhenStackEmpty_NoOp()
    {
      // Defensive — extra pop shouldn't crash. Should never happen in normal
      // use, but the renderer should be forgiving.
      var (buf, sink) = NewSink();
      sink.PopStyle();
      Assert.Equal(string.Empty, buf.Text);
    }

    [Fact]
    public void EscapeAttribute_HandlesAllFiveSpecials()
    {
      Assert.Equal("&amp;", HtmlRenderOutput.EscapeAttribute("&"));
      Assert.Equal("&lt;", HtmlRenderOutput.EscapeAttribute("<"));
      Assert.Equal("&gt;", HtmlRenderOutput.EscapeAttribute(">"));
      Assert.Equal("&quot;", HtmlRenderOutput.EscapeAttribute("\""));
      Assert.Equal("&#39;", HtmlRenderOutput.EscapeAttribute("'"));
    }

    [Fact]
    public void EscapeAttribute_NullAndEmpty()
    {
      Assert.Equal(string.Empty, HtmlRenderOutput.EscapeAttribute(null));
      Assert.Equal(string.Empty, HtmlRenderOutput.EscapeAttribute(string.Empty));
    }

    // --- Interactive regions ---

    [Fact]
    public void BeginInteractive_EmitsAnchorWithRegionIdAndKind()
    {
      var (buf, sink) = NewSink();
      sink.BeginInteractive(new InteractiveRegion { Id = "r-3", Kind = InteractionKind.Click });
      sink.Text("cake");
      sink.EndInteractive();
      Assert.Equal("<a href=\"javascript:void(0)\" data-region-id=\"r-3\" data-interaction=\"Click\">cake</a>", buf.Text);
    }

    [Fact]
    public void BeginInteractive_EscapesUserSuppliedAttributeValues()
    {
      // Defensive: a hostile region id can't break out of the attribute.
      var (buf, sink) = NewSink();
      sink.BeginInteractive(new InteractiveRegion { Id = "\"><script>", Kind = InteractionKind.MouseOver });
      sink.Text("x");
      sink.EndInteractive();
      Assert.Contains("data-region-id=\"&quot;&gt;&lt;script&gt;\"", buf.Text);
    }

    [Fact]
    public void BeginInteractive_NullRegion_StillHonoursConfiguredHref()
    {
      // The defensive null-region path used to emit a bare `<a>` and silently
      // drop the configured _interactiveHref, defeating a CSP-strict consumer's
      // href override on the one path it most needed to apply. Now the
      // anchor is emitted with the configured href and empty data-* values
      // so the consumer's click-dispatch script sees a uniform shape.
      var (buf, sink) = NewSink();
      sink.BeginInteractive(null);
      sink.Text("x");
      sink.EndInteractive();
      Assert.Contains("href=\"javascript:void(0)\"", buf.Text);
      Assert.Contains("data-region-id=\"\"", buf.Text);
      Assert.EndsWith(">x</a>", buf.Text);
    }

    [Fact]
    public void BeginInteractive_NullRegion_EmitsEmptyDataInteraction()
    {
      // The defensive null-region path used to stamp `data-interaction="Click"`
      // (the default(InteractionKind) value) onto the anchor — making it
      // indistinguishable from a real click region to a dispatch script that
      // selects on `[data-interaction="Click"]`. Now the attribute is empty
      // so scripts can tell the placeholder anchor apart from a real one.
      var (buf, sink) = NewSink();
      sink.BeginInteractive(null);
      sink.EndInteractive();
      Assert.Contains("data-interaction=\"\"", buf.Text);
      Assert.DoesNotContain("data-interaction=\"Click\"", buf.Text);
    }

    [Fact]
    public void BeginInteractive_ConfigurableHref_OverridesDefault()
    {
      // A CSP-strict consumer can substitute an alternative href via the
      // constructor — empty string omits the attribute entirely.
      var buf = new BufferedRenderOutput();
      var sink = new HtmlRenderOutput(buf, "#");
      sink.BeginInteractive(new InteractiveRegion { Id = "r-1", Kind = InteractionKind.Click });
      sink.EndInteractive();
      Assert.Contains("href=\"#\"", buf.Text);
      Assert.DoesNotContain("javascript:", buf.Text);
    }

    [Fact]
    public void BeginInteractive_EmptyHref_OmitsTheAttributeEntirely()
    {
      var buf = new BufferedRenderOutput();
      var sink = new HtmlRenderOutput(buf, string.Empty);
      sink.BeginInteractive(new InteractiveRegion { Id = "r-1", Kind = InteractionKind.Click });
      sink.EndInteractive();
      Assert.DoesNotContain("href=", buf.Text);
      Assert.Contains("data-region-id=\"r-1\"", buf.Text);
    }

    [Fact]
    public void BeginInteractive_WhitespaceHref_TreatedAsEmpty()
    {
      // A whitespace-only configured href used to slip past the empty check
      // and emit `href=" "`, which browsers treat as a same-page navigation
      // on click — reloading the page and destroying session state. Now
      // collapses to the same omit-the-attribute path empty triggers.
      var buf = new BufferedRenderOutput();
      var sink = new HtmlRenderOutput(buf, "  ");
      sink.BeginInteractive(new InteractiveRegion { Id = "r-1", Kind = InteractionKind.Click });
      sink.EndInteractive();
      Assert.DoesNotContain("href=", buf.Text);
    }

    [Fact]
    public void Constructor_RejectsHtmlRenderOutputAsInner()
    {
      // Composing two HtmlRenderOutput adapters double-escapes Text/Error
      // while passing Html/PushStyle through once — the asymmetric corruption
      // produces `&amp;lt;` artifacts that are hard to track down. Surface
      // the misuse at construction time.
      var buf = new BufferedRenderOutput();
      var inner = new HtmlRenderOutput(buf);
      Assert.Throws<System.ArgumentException>(() => new HtmlRenderOutput(inner));
    }

    [Fact]
    public void Link_EscapesDisplayTextButPassesTargetThroughForSemanticResolution()
    {
      // Defense-in-depth: link display text is user-controlled prose and gets
      // the same Text-style escape so a downstream sink mirroring it into
      // innerHTML can't be XSSed. The target stays raw because it is a
      // passage-name reference the consumer resolves semantically; consumers
      // embedding it in an href attribute must attribute-escape at that point.
      var (buf, sink) = NewSink();
      sink.Link("<click>", "P\"><script>");
      var link = buf.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.Link);
      Assert.NotNull(link);
      Assert.Equal("&lt;click&gt;", link.Content);
      Assert.Equal("P\"><script>", link.Target);
    }

    [Fact]
    public void Error_HtmlEscapesMessage()
    {
      // Error messages embed user-controlled strings (variable names, datamap
      // keys, validator-rejected chars). A consumer that mirrors error
      // entries into innerHTML must not be XSSable through them.
      var (buf, sink) = NewSink();
      sink.Error("<img src=x onerror=alert(1)>");
      var err = buf.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.Error);
      Assert.NotNull(err);
      Assert.Equal("&lt;img src=x onerror=alert(1)&gt;", err.Content);
    }

    // --- v3.1 styling slice: new value fields ---

    [Fact]
    public void BackgroundImage_EmitsBackgroundImageAndSize()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { BackgroundImage = "sky.png" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"background-image: url(&quot;sky.png&quot;); background-size: cover;\">x</span>", buf.Text);
    }

    [Fact]
    public void BackgroundImage_UserSuppliedValue_IsEscaped()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { BackgroundImage = "\"); evil(\\\n" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"background-image: url(&quot;\\&quot;); evil(\\\\&quot;); background-size: cover;\">x</span>", buf.Text);
    }

    /// <summary>A layer's CSS in one attribute. <c>(css:)</c> comes last, where it wins, and no author's value takes in the declarations after it.</summary>
    [Theory]
    [InlineData("(css: 'color: red')[x]", "<span style=\"color: red;\">x</span>")]
    [InlineData("(css: 'opacity:1')+(opacity: 0.5)[x]", "<span style=\"opacity: 0.5; opacity:1;\">x</span>")]
    [InlineData("(css: 'color: red')+(text-style: 'bold')[x]", "<span style=\"font-weight: bold; color: red;\">x</span>")]
    [InlineData("(css: 'font-family:\"A\"')[x]", "<span style=\"font-family:&quot;A&quot;;\">x</span>")]
    [InlineData("|a>[x](enchant: ?a, (css: 'color: red'))", "<span style=\"color: red;\">x</span>")]
    [InlineData("(border: 'solid')[x]", "<span style=\"display: inline-block; border-style: solid; border-width: 2px;\">x</span>")]
    [InlineData("(border-size: 3)+(border: 'solid', 'none')+(border-colour: 'red')[x]", "<span style=\"display: inline-block; border-style: solid none; border-width: 3px; border-color: red;\">x</span>")]
    [InlineData("(corner-radius: 1, 2)[x]", "<span style=\"border-radius: 1px 2px; padding: 1px 2px;\">x</span>")]
    [InlineData("(corner-radius: 1, 2, 3, 4)[x]", "<span style=\"border-radius: 1px 2px 3px 4px; padding: 1px 2px 3px 4px;\">x</span>")]
    [InlineData("(border-colour: 'red', 'blue green')[x]", "<span style=\"border-color: red blue green;\">x</span>")]
    [InlineData("(border-colour: 'red /*', '*/ blue')[x]", "<span style=\"border-color: red /* */ blue;\">x</span>")]
    [InlineData("(font: 'url(a/*b) [')+(text-style: 'bold')[x]", "<span style=\"font-weight: bold;\">x</span>")]
    [InlineData("(font: '[URL( a')+(text-style: 'bold')[x]", "<span style=\"font-weight: bold;\">x</span>")]
    [InlineData("(font: '\"url(a\"')+(text-style: 'bold')[x]", "<span style=\"font-family: &quot;url(a&quot;; font-weight: bold;\">x</span>")]
    [InlineData("(text-colour: 'url(a\"b)')+(text-style: 'smear')[x]", "<span style=\"text-shadow: 0 0 0.02em #000, 0 0 0.08em currentColor; color: transparent;\">x</span>")]
    [InlineData("(border-colour: 'red /*')+(corner-radius: 5)[x]", "<span style=\"border-color: red /**/; border-radius: 5px; padding: 5px;\">x</span>")]
    [InlineData("(background: 'a) /*')+(text-style: 'bold')[x]", "<span style=\"background-image: url(&quot;a) /*&quot;); background-size: cover; font-weight: bold;\">x</span>")]
    [InlineData("(text-colour: 'rgb(1,2,[')+(font: 'O\"B')[x]", "<span style=\"color: rgb(1,2,[]); font-family: O&quot;B&quot;;\">x</span>")]
    [InlineData("(text-rotate: 30)+(text-rotate-x: 5)+(text-indent: 4)[x]", "<span style=\"display: inline-block; text-indent: 4px; transform: rotate(30deg) perspective(50vw) rotateX(5deg);\">x</span>")]
    [InlineData("(text-rotate: 30)+(text-style: 'mirror')[x]", "<span style=\"display: inline-block; transform: scaleX(-1) rotate(30deg);\">x</span>")]
    public void StyleAttribute_ReadsAsTheLayersStyles(string body, string html)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.StartNode = story.GetPassage("test").Pid;
      var (buf, sink) = NewSink();
      new StorySession(story).Render().ReplayTo(sink);
      Assert.Equal(html, buf.Text);
    }

    [Fact]
    public void Opacity_EmitsOpacityDeclaration()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Opacity = 0.5 });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"opacity: 0.5;\">x</span>", buf.Text);
    }

    [Theory]
    [InlineData(TextAlignment.Left, "left")]
    [InlineData(TextAlignment.Center, "center")]
    [InlineData(TextAlignment.Right, "right")]
    [InlineData(TextAlignment.Justify, "justify")]
    public void Alignment_EmitsTextAlign(TextAlignment a, string cssValue)
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Alignment = a });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"text-align: " + cssValue + "; display: block;\">x</span>", buf.Text);
    }

    [Fact]
    public void AnAlignBlock_EmitsItsWidthAndMargin()
    {
      Assert.Equal("<span style=\"text-align: center; max-width: 50%; margin-left: 17%; display: block;\">x</span>",
        Rendered(new StyleSpec { Alignment = TextAlignment.Center, AlignBlock = new AlignBlockSpec(50, 17) }));
      Assert.Equal("<span style=\"text-align: justify; max-width: 50%; display: block;\">x</span>",
        Rendered(new StyleSpec { Alignment = TextAlignment.Justify, AlignBlock = new AlignBlockSpec(50, 0) }));
      Assert.Equal("<span style=\"max-width: 50%; margin-left: 25%; display: block;\">x</span>",
        Rendered(new StyleSpec { AlignBlock = new AlignBlockSpec(50, 25) }));
    }

    [Fact]
    public void AnAlignedBox_IsABlockOnce()
    {
      string html = Rendered(new StyleSpec { Alignment = TextAlignment.Center, Box = new BoxSpec(50, 25, null) });
      Assert.Equal(html.IndexOf("display: block", StringComparison.Ordinal), html.LastIndexOf("display: block", StringComparison.Ordinal));
    }

    // --- v3.1: effects ---

    [Fact]
    public void Mark_EmitsHighlighterBackground()
    {
      var (buf, sink) = NewSink();
      var s = new StyleSpec();
      s.Effects.Add(TextEffect.Mark);
      sink.PushStyle(s);
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("background-color: hsla(50, 100%, 50%, 0.5);", buf.Text);
    }

    [Fact]
    public void Blur_EmitsTransparentColorAndTextShadow()
    {
      var (buf, sink) = NewSink();
      var s = new StyleSpec();
      s.Effects.Add(TextEffect.Blur);
      sink.PushStyle(s);
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("color: transparent;", buf.Text);
      Assert.Contains("text-shadow:", buf.Text);
    }

    [Fact]
    public void Mirror_EmitsTransformScaleX()
    {
      var (buf, sink) = NewSink();
      var s = new StyleSpec();
      s.Effects.Add(TextEffect.Mirror);
      sink.PushStyle(s);
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("transform: scaleX(-1);", buf.Text);
      Assert.Contains("display: inline-block;", buf.Text);
    }

    [Theory]
    [InlineData(TextEffect.Blink, "harlowe-blink")]
    [InlineData(TextEffect.FadeInOut, "harlowe-fade-in-out")]
    [InlineData(TextEffect.Shudder, "harlowe-shudder")]
    [InlineData(TextEffect.Rumble, "harlowe-rumble")]
    [InlineData(TextEffect.Sway, "harlowe-sway")]
    [InlineData(TextEffect.Buoy, "harlowe-buoy")]
    [InlineData(TextEffect.Fidget, "harlowe-fidget")]
    public void Animations_EmitAnimationDeclaration(TextEffect effect, string keyframeName)
    {
      var (buf, sink) = NewSink();
      var s = new StyleSpec();
      s.Effects.Add(effect);
      sink.PushStyle(s);
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("animation: " + keyframeName, buf.Text);
    }

    [Fact]
    public void FlagPlusEffect_CollapsesToSingleSpan()
    {
      // Bold + a mark effect should fold into one span, not bold-tags
      // around a span — the effect fields force the value-field path.
      var (buf, sink) = NewSink();
      var s = new StyleSpec { Bold = true };
      s.Effects.Add(TextEffect.Mark);
      sink.PushStyle(s);
      sink.Text("x");
      sink.PopStyle();
      Assert.StartsWith("<span style=\"", buf.Text);
      Assert.Contains("background-color: hsla(50, 100%, 50%, 0.5);", buf.Text);
      Assert.Contains("font-weight: bold;", buf.Text);
      Assert.EndsWith("</span>", buf.Text);
    }

    [Theory]
    [InlineData(TextEffect.Superscript, "vertical-align: super;")]
    [InlineData(TextEffect.Subscript, "vertical-align: sub;")]
    [InlineData(TextEffect.Condense, "letter-spacing: -0.08em;")]
    [InlineData(TextEffect.Expand, "letter-spacing: 0.08em;")]
    [InlineData(TextEffect.Outline, "1px 1px 0 #fff")]
    [InlineData(TextEffect.Shadow, "text-shadow: 0.08em 0.08em 0.08em #000;")]
    [InlineData(TextEffect.Emboss, "text-shadow: 0 1px 0 #fff, 0 -1px 0 #000;")]
    [InlineData(TextEffect.Smear, "0 0 0.08em currentColor")]
    [InlineData(TextEffect.Blurrier, "text-shadow: 0 0 0.2em currentColor;")]
    [InlineData(TextEffect.UpsideDown, "transform: scaleY(-1);")]
    public void Effect_EmitsItsCssRecipe(TextEffect effect, string expectedCss)
    {
      var (buf, sink) = NewSink();
      var s = new StyleSpec();
      s.Effects.Add(effect);
      sink.PushStyle(s);
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains(expectedCss, buf.Text);
    }

    [Fact]
    public void UnderlineAndStrike_FoldIntoOneTextDecoration_OnTheSpanPath()
    {
      // A value field forces the span path, where the two decoration flags
      // must merge into a single text-decoration declaration.
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Underline = true, Strikethrough = true, Color = "red" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("text-decoration: underline line-through;", buf.Text);
      Assert.Contains("color: red;", buf.Text);
    }

    [Fact]
    public void SuperscriptFlag_FoldsIntoSpan_WhenValueFieldPresent()
    {
      // Flag-only superscript takes the <sup> short-tag path; alongside a
      // value field it folds into the span as the parallel CSS recipe.
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Superscript = true, Color = "red" });
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("vertical-align: super;", buf.Text);
      Assert.Contains("font-size: 0.83em;", buf.Text);
    }

    // ----- what gives way to the rest of a layer -----

    [Theory]
    [InlineData(TextEffect.Superscript, "font-size: 2rem; vertical-align: super;")]
    [InlineData(TextEffect.Subscript, "font-size: 2rem; vertical-align: sub;")]
    public void RaisedOrLoweredText_WithASize_HasThatSize(TextEffect effect, string css)
    {
      Assert.Equal("<span style=\"" + css + "\">x</span>", Rendered(With(new StyleSpec { FontSize = "2rem" }, effect)));
      if (effect == TextEffect.Superscript)
        Assert.Equal("<span style=\"" + css + "\">x</span>", Rendered(new StyleSpec { FontSize = "2rem", Superscript = true }));
    }

    [Theory]
    [InlineData(TextEffect.Mirror)]
    [InlineData(TextEffect.UpsideDown)]
    [InlineData(TextEffect.Shudder)]
    [InlineData(TextEffect.Rumble)]
    [InlineData(TextEffect.Sway)]
    [InlineData(TextEffect.Buoy)]
    [InlineData(TextEffect.Fidget)]
    public void AMovingOrFlippedBlock_StaysABlock(TextEffect effect)
    {
      var blocks = new[]
      {
        new StyleSpec { Box = new BoxSpec(50, 25, null) },
        FloatBox(),
        new StyleSpec { Button = new ButtonSpec(100, null) },
        new StyleSpec { Alignment = TextAlignment.Center, AlignBlock = new AlignBlockSpec(50, 17) },
        new StyleSpec { Alignment = TextAlignment.Right },
      };
      foreach (var block in blocks)
      {
        string html = Rendered(With(block, effect));
        Assert.Contains("display: block;", html);
        Assert.DoesNotContain("inline-block", html);
      }
      // Text in a line has to be a block of its own to move or turn.
      Assert.Contains("display: inline-block;", Rendered(With(new StyleSpec { Color = "red" }, effect)));
    }

    // They hide the text and show its shadow, whose currentColor would be the hidden text's.
    [Theory]
    [InlineData(TextEffect.Smear, "0 0 0.02em #000, 0 0 0.08em ")]
    [InlineData(TextEffect.Blur, "0 0 0.08em ")]
    [InlineData(TextEffect.Blurrier, "0 0 0.2em ")]
    public void ABlurredColour_IsItsShadows(TextEffect effect, string shadow)
    {
      Assert.Contains("text-shadow: " + shadow + "red;", Rendered(With(new StyleSpec { Color = "red" }, effect)));
      Assert.Contains("text-shadow: " + shadow + "a&quot;b&quot;;", Rendered(With(new StyleSpec { Color = "a\"b" }, effect)));
      Assert.Contains("text-shadow: " + shadow + "currentColor;", Rendered(With(new StyleSpec(), effect)));
    }

    [Fact]
    public void ABoxesOwnBackgroundAndButton_FillIt()
    {
      // The button's width is capped at the box's.
      Assert.Equal(
        "<span class=\"enchantment-button\" style=\"background-color: red; display: block; width: 50%; max-width: 50%; margin-left: 25%; overflow-y: auto; padding: 1em; display: block; width: 100%;\">x</span>",
        Rendered(new StyleSpec { BackgroundColor = "red", Box = new BoxSpec(50, 25, null), Button = new ButtonSpec(100, null) }));
      var panel = FloatBox();
      panel.Button = new ButtonSpec(100, null);
      string html = Rendered(panel);
      Assert.Contains("max-width: 60vw;", html);
      Assert.EndsWith("display: block; width: 100%;\">x</span>", html);
    }

    private static StyleSpec With(StyleSpec style, TextEffect effect)
    {
      style.Effects.Add(effect);
      return style;
    }

    // ----- (box:) -----

    [Fact]
    public void Box_WritesTheDeclarationsHarloweGivesTheHook()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Box = new BoxSpec(50, 25, null) });
      sink.Text("x");
      sink.PopStyle();
      Assert.Equal("<span style=\"display: block; width: 50%; max-width: 50%; margin-left: 25%; overflow-y: auto; padding: 1em;\">x</span>", buf.Text);
    }

    [Theory]
    [InlineData(1, "3.5em")]
    [InlineData(2, "5em")]
    [InlineData(3, "6.5em")]
    [InlineData(int.MaxValue, "3221225472.5em")]
    public void BoxHeight_IsOneAndAHalfEmPerLinePlusTwo(int lines, string css)
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Box = new BoxSpec(100, 0, lines) });
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("overflow-y: auto; height: " + css + "; padding: 1em;", buf.Text);
    }

    [Fact]
    public void Box_ThirdWidth_PrintsNumbersAsJavaScriptDoes()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Box = new BoxSpec(1 / 3.0 * 100, 2 / 3.0 * 100, null) });
      sink.Text("x");
      sink.PopStyle();
      Assert.Contains("width: 33.33333333333333%; max-width: 33.33333333333333%; margin-left: 66.66666666666666%;", buf.Text);
    }

    [Fact]
    public void Box_FoldsIntoOneSpanWithFlags()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { Bold = true, Box = new BoxSpec(100, 0, null) });
      sink.Text("x");
      sink.PopStyle();
      Assert.StartsWith("<span style=\"display: block;", buf.Text);
      Assert.Contains("font-weight: bold;", buf.Text);
      Assert.EndsWith("x</span>", buf.Text);
    }

    [Fact]
    public void Box_NumbersStayInvariantUnderACommaDecimalCulture()
    {
      var prior = Thread.CurrentThread.CurrentCulture;
      try
      {
        Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
        var (buf, sink) = NewSink();
        sink.PushStyle(new StyleSpec { Box = new BoxSpec(12.5, 6.25, 1) });
        sink.Text("x");
        sink.PopStyle();
        Assert.Contains("width: 12.5%;", buf.Text);
        Assert.Contains("margin-left: 6.25%;", buf.Text);
        Assert.Contains("height: 3.5em;", buf.Text);
      }
      finally
      {
        Thread.CurrentThread.CurrentCulture = prior;
      }
    }

    // ----- (float-box:) -----

    private static string Rendered(params StyleSpec[] layers)
    {
      var (buf, sink) = NewSink();
      foreach (var layer in layers) sink.PushStyle(layer);
      sink.Text("x");
      for (int i = 0; i < layers.Length; i++) sink.PopStyle();
      return buf.Text;
    }

    private static StyleSpec FloatBox() => new StyleSpec { FloatBox = new FloatBoxSpec(20, 85.71428571428571, 60, 14.285714285714285) };

    [Fact]
    public void FloatBox_WritesTheDeclarationsHarloweGivesTheHook_BlackWithNothingAround()
    {
      Assert.Equal(
        "<span style=\"display: block; width: 60vw; max-width: 60vw; left: 20vw; overflow-y: auto; height: 14.285714285714285vh; position: fixed; top: 85.71428571428571vh; padding: 1em; background-color: #000;\">x</span>",
        Rendered(FloatBox()));
    }

    [Fact]
    public void FloatBox_TakesTheNearestBackgroundAroundIt()
    {
      string html = Rendered(new StyleSpec { BackgroundColor = "blue" }, new StyleSpec { Color = "red" }, FloatBox());
      Assert.EndsWith("padding: 1em; background-color: blue;\">x</span></span></span>", html);
    }

    [Theory]
    [InlineData("rgba(0, 0, 0, 0)")]
    [InlineData("transparent")]
    [InlineData("TRANSPARENT")]
    [InlineData("hsla(120, 50%, 50%, 0)")]
    public void FloatBox_SkipsATransparentBackgroundAroundIt(string transparent)
    {
      string html = Rendered(new StyleSpec { BackgroundColor = "blue" }, new StyleSpec { BackgroundColor = transparent }, FloatBox());
      Assert.Contains("padding: 1em; background-color: blue;\">x", html);
    }

    [Fact]
    public void FloatBox_ANearlyTransparentBackgroundStillCounts()
    {
      string html = Rendered(new StyleSpec { BackgroundColor = "rgba(0, 0, 0, 0.5)" }, FloatBox());
      Assert.Contains("background-color: rgba(0, 0, 0, 0.5);\">x", html);
    }

    [Fact]
    public void FloatBox_APoppedBackgroundDoesntReachALaterSibling()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { BackgroundColor = "red" });
      sink.Text("a");
      sink.PopStyle();
      sink.PushStyle(new StyleSpec());
      sink.PopStyle();
      sink.PushStyle(FloatBox());
      sink.Text("b");
      sink.PopStyle();
      Assert.Contains("background-color: #000;\">b", buf.Text);
    }

    [Fact]
    public void FloatBox_ItsOwnBackgroundWins()
    {
      var spec = FloatBox();
      spec.BackgroundColor = "red";
      string html = Rendered(new StyleSpec { BackgroundColor = "blue" }, spec);
      int first = html.IndexOf("background-color", System.StringComparison.Ordinal);
      Assert.Equal(-1, html.IndexOf("background-color: blue", first + 1, System.StringComparison.Ordinal));
      Assert.Contains("background-color: red;", html);
    }

    [Fact]
    public void FloatBox_ItsOwnTransparentBackgroundGivesWayToTheOneAround()
    {
      var spec = FloatBox();
      spec.BackgroundColor = "transparent";
      string html = Rendered(new StyleSpec { BackgroundColor = "blue" }, spec);
      Assert.EndsWith("padding: 1em; background-color: blue;\">x</span></span>", html);
      Assert.DoesNotContain("background-color: transparent", html);
    }

    [Fact]
    public void FloatBox_EmptyAndUnbalancedLayersKeepTheBackgroundsInStep()
    {
      var (buf, sink) = NewSink();
      sink.PushStyle(new StyleSpec { BackgroundColor = "blue" });
      sink.PushStyle(null);
      sink.PopStyle();
      sink.PushStyle(new StyleSpec());
      sink.PopStyle();
      sink.PushStyle(FloatBox());
      sink.Text("inside");
      sink.PopStyle();
      sink.PopStyle();
      sink.PopStyle();
      sink.PushStyle(FloatBox());
      sink.Text("outside");
      sink.PopStyle();
      Assert.Contains("background-color: blue;\">inside", buf.Text);
      Assert.Contains("background-color: #000;\">outside", buf.Text);
    }

    [Fact]
    public void FloatBox_AnAuthorBackgroundIsAttributeEscaped()
    {
      string html = Rendered(new StyleSpec { BackgroundColor = "a\"b" }, FloatBox());
      Assert.Contains("background-color: a&quot;b&quot;;\">x", html);
    }

    // ----- (button:) -----

    [Theory]
    [InlineData(100, null, "display: block; width: 100%;")]
    [InlineData(100, 0.0, "display: block; margin-left: 0%; width: 100%;")]
    [InlineData(60, 20.0, "display: block; margin-left: 20%; width: 60%;")]
    public void Button_GetsHarlowesClassAndItsWidth(double width, double? marginLeft, string css)
    {
      Assert.Equal(
        "<span class=\"enchantment-button\" style=\"" + css + "\">x</span>",
        Rendered(new StyleSpec { Button = new ButtonSpec(width, marginLeft) }));
    }

    [Fact]
    public void FloatBoxAndButton_FoldIntoOneSpanWithFlags()
    {
      Assert.Contains("font-weight: bold;", Rendered(new StyleSpec { Bold = true, FloatBox = new FloatBoxSpec(0, 0, 100, 100) }));
      string button = Rendered(new StyleSpec { Bold = true, Button = new ButtonSpec(100, null) });
      Assert.StartsWith("<span class=\"enchantment-button\" style=\"display: block; width: 100%; font-weight: bold;\">", button);
    }

    [Fact]
    public void FloatBoxAndButton_NumbersStayInvariantUnderACommaDecimalCulture()
    {
      var prior = Thread.CurrentThread.CurrentCulture;
      try
      {
        Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
        Assert.Contains("width: 12.5vw;", Rendered(new StyleSpec { FloatBox = new FloatBoxSpec(0.5, 0, 12.5, 7.5) }));
        Assert.Contains("margin-left: 12.5%; width: 75.5%;", Rendered(new StyleSpec { Button = new ButtonSpec(75.5, 12.5) }));
      }
      finally
      {
        Thread.CurrentThread.CurrentCulture = prior;
      }
    }

    [Fact]
    public void LinkButton_EndToEnd_WrapsTheClickRegion()
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = "(link: \"go\", (button:))[x]" });
      story.StartNode = story.GetPassage("test").Pid;
      var (buf, sink) = NewSink();
      new StorySession(story).Render().ReplayTo(sink);
      Assert.StartsWith("<span class=\"enchantment-button\" style=\"display: block; width: 100%;\"><a ", buf.Text);
      Assert.EndsWith(">go</a></span>", buf.Text);
    }
  }
}
