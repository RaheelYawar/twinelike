using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// Tests for the v3.1 styling-changer slice: <c>(text-color:)</c> /
  /// <c>(text-colour:)</c> / <c>(color:)</c> / <c>(colour:)</c>,
  /// <c>(background:)</c> / <c>(bg:)</c>, <c>(font:)</c>,
  /// <c>(text-size:)</c> / <c>(size:)</c>, <c>(opacity:)</c>, and
  /// <c>(align:)</c>. Each macro is a thin <see cref="StyleSpec"/> producer;
  /// the tests confirm the right semantic field lands on the emitted spec and
  /// that argument validation errors render in prose.
  /// </summary>
  public class StylingMacroTests
  {
    private static BufferedRenderOutput RenderRaw(string source)
    {
      var ast = new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(source));
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var store = new HarloweVariableStore();
      var ctx = new MacroContext { Store = store, Invoker = registry };
      registry.Context = ctx;

      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, registry, ctx).Render(ast);
      return buf;
    }

    private static StyleSpec FirstPushedStyle(BufferedRenderOutput buf)
    {
      var push = buf.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.PushStyle);
      Assert.NotNull(push);
      return push.Style;
    }

    private static void AssertError(BufferedRenderOutput buf, string contains)
    {
      var err = buf.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.Error);
      Assert.NotNull(err);
      Assert.Contains(contains, err.Content);
    }

    // --- (text-color:) and aliases ---

    [Theory]
    [InlineData("text-color")]
    [InlineData("text-colour")]
    [InlineData("color")]
    [InlineData("colour")]
    public void TextColor_AllAliases_SetColor(string macroName)
    {
      var buf = RenderRaw("(" + macroName + ": \"red\")[hi]");
      Assert.Equal("red", FirstPushedStyle(buf).Color);
    }

    [Fact]
    public void TextColor_NonString_EmitsError()
    {
      var buf = RenderRaw("(text-color: 5)[hi]");
      AssertError(buf, "requires a Colour or String");
    }

    [Theory]
    [InlineData("navy", "rgba(25, 25, 230, 1)")]        // built-in name
    [InlineData("#a4e", "rgba(170, 68, 238, 1)")]       // hex literal
    [InlineData("(rgb: 255, 0, 47)", "rgba(255, 0, 47, 1)")]
    [InlineData("(hsl: 120, 0.8, 0.5)", "rgba(25, 230, 25, 1)")]
    [InlineData("red + white", "rgba(255, 168, 168, 1)")] // a mixed colour
    public void TextColor_ColourValue_EmitsCssRgba(string expr, string expected)
    {
      // The typed-Colour arm: a Colour is emitted as its CSS rgba() form rather
      // than going through the author-string validator.
      var buf = RenderRaw("(text-colour: " + expr + ")[hi]");
      Assert.Equal(expected, FirstPushedStyle(buf).Color);
    }

    [Fact]
    public void TextColor_String_IsPassedThroughVerbatim()
    {
      // The String arm is our deliberate superset of reference (which takes only
      // a Colour): the author's own vocabulary reaches the engine untouched.
      Assert.Equal("hotpink", FirstPushedStyle(RenderRaw("(text-colour: \"hotpink\")[hi]")).Color);
    }

    // --- (background:) ---

    [Fact]
    public void Background_BareColourName_SetsBackgroundColor()
    {
      // The reference idiom: a bare colour keyword is a typed Colour value,
      // emitted as its CSS rgba() form.
      var buf = RenderRaw("(background: navy)[hi]");
      var s = FirstPushedStyle(buf);
      Assert.Equal("rgba(25, 25, 230, 1)", s.BackgroundColor);
      Assert.Null(s.BackgroundImage);
    }

    [Fact]
    public void Background_HexString_SetsBackgroundColor()
    {
      // A hex-shaped string is reference's other colour test (Colour.isHexString).
      var buf = RenderRaw("(background: \"#a4e\")[hi]");
      var s = FirstPushedStyle(buf);
      Assert.Equal("#a4e", s.BackgroundColor);
      Assert.Null(s.BackgroundImage);
    }

    [Fact]
    public void Background_CssFunctionString_SetsBackgroundColor()
    {
      // Reference's `/^\s*(?:\w+)\(/` colour test.
      var buf = RenderRaw("(background: \"rgb(0,0,255)\")[hi]");
      var s = FirstPushedStyle(buf);
      Assert.Equal("rgb(0,0,255)", s.BackgroundColor);
      Assert.Null(s.BackgroundImage);
    }

    [Fact]
    public void Background_ColourNameAsString_IsImageUrl()
    {
      // Reference-aligned (and a deliberate break from our old heuristic): a
      // plain string that isn't hex- or function-shaped is an image URL, so a
      // named colour must be written bare. Reference: "default to url(value)".
      var buf = RenderRaw("(background: \"navy\")[hi]");
      var s = FirstPushedStyle(buf);
      Assert.Equal("navy", s.BackgroundImage);
      Assert.Null(s.BackgroundColor);
    }

    [Fact]
    public void Background_GradientString_Errors()
    {
      // Gradients need the Gradient value type; say so rather than emitting
      // url(linear-gradient(…)) that the host silently drops.
      var buf = RenderRaw("(background: \"linear-gradient(red, blue)\")[hi]");
      AssertError(buf, "gradient");
    }

    [Fact]
    public void Background_RgbMacroResult_SetsBackgroundColor()
    {
      var buf = RenderRaw("(background: (rgb: 255, 0, 47))[hi]");
      Assert.Equal("rgba(255, 0, 47, 1)", FirstPushedStyle(buf).BackgroundColor);
    }

    [Fact]
    public void Background_ImageExtension_SetsBackgroundImage()
    {
      var buf = RenderRaw("(background: \"sky.png\")[hi]");
      var s = FirstPushedStyle(buf);
      Assert.Equal("sky.png", s.BackgroundImage);
      Assert.Null(s.BackgroundColor);
    }

    [Fact]
    public void Background_HttpUrl_SetsBackgroundImage()
    {
      var buf = RenderRaw("(background: \"https://example.com/bg\")[hi]");
      var s = FirstPushedStyle(buf);
      Assert.Equal("https://example.com/bg", s.BackgroundImage);
    }

    [Fact]
    public void Background_NonAsciiFilenameWithParens_IsImageUrl()
    {
      // The CSS-function test is JS `\w` — ASCII-only. A Unicode-aware
      // letter test would let `café(` reach the `(` and misroute this
      // filename to background-color.
      var buf = RenderRaw("(background: \"café(1).png\")[hi]");
      var s = FirstPushedStyle(buf);
      Assert.Equal("café(1).png", s.BackgroundImage);
      Assert.Null(s.BackgroundColor);
    }

    [Fact]
    public void Background_BgAlias_Works()
    {
      var buf = RenderRaw("(bg: yellow)[hi]");
      Assert.Equal("rgba(229, 230, 25, 1)", FirstPushedStyle(buf).BackgroundColor);
    }

    // --- (font:) ---

    [Fact]
    public void Font_SetsFontFamily()
    {
      var buf = RenderRaw("(font: \"Times New Roman\")[hi]");
      Assert.Equal("Times New Roman", FirstPushedStyle(buf).FontFamily);
    }

    [Fact]
    public void Font_NonString_EmitsError()
    {
      var buf = RenderRaw("(font: 5)[hi]");
      AssertError(buf, "String");
    }

    // --- (text-size:) ---

    [Fact]
    public void TextSize_IsAMultipleOfTheBaseSize_InRem()
    {
      var buf = RenderRaw("(text-size: 1.5)[hi]");
      Assert.Equal("1.5rem", FirstPushedStyle(buf).FontSize);
    }

    [Fact]
    public void TextSize_SizeAlias_Works()
    {
      var buf = RenderRaw("(size: 2)[hi]");
      Assert.Equal("2rem", FirstPushedStyle(buf).FontSize);
    }

    // 3.3.9 sets 24 × n pixels, so (text-size: 0.5) inside (text-size: 2) is
    // 12px, and of two added together the second wins (measured). Each layer
    // keeps its own multiple of the base size.
    [Theory]
    [InlineData("(text-size: 2)[a(text-size: 0.5)[b]]", "2rem 0.5rem")]
    [InlineData("(text-size: 2)+(text-size: 3)[x]", "3rem")]
    public void TextSize_InsideOrAfterAnother_IsItsOwnSize(string source, string expected)
    {
      var sizes = new List<string>();
      foreach (var e in RenderRaw(source).Entries)
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) sizes.Add(e.Style.FontSize);
      Assert.Equal(expected, string.Join(" ", sizes));
    }

    // As 3.3.9 writes it, -0 is 0, and isn't an error.
    [Fact]
    public void TextSize_NegativeZero_IsZero()
    {
      Assert.Equal("0rem", FirstPushedStyle(RenderRaw("(text-size: -0)[hi]")).FontSize);
    }

    // 3.3.9's messages, and it still shows the hook.
    [Theory]
    [InlineData("(text-size: \"big\")[hi]", "The (text-size:) macro's 1st value is the string \"big\", but should be a number between 0 and Infinity.")]
    [InlineData("(size: -1)[hi]", "The (size:) macro's 1st value is the number -1, but should be a number between 0 and Infinity.")]
    [InlineData("(text-size: -0.0001)[hi]", "The (text-size:) macro's 1st value is the number -0.0001, but should be a number between 0 and Infinity.")]
    public void TextSize_ANegativeNumberOrNonNumber_IsAnError(string source, string message)
    {
      var buf = RenderRaw(source);
      var err = buf.Entries.Find(e => e.Kind == BufferedRenderOutput.Kind.Error);
      Assert.NotNull(err);
      Assert.Equal(message, err.Content);
      Assert.Contains(buf.Entries, e => e.Kind == BufferedRenderOutput.Kind.Text && e.Content == "hi");
    }

    // --- (css:) ---

    /// <summary>The strings are what 3.3.9 puts in the hook's <c>style</c> attribute.</summary>
    [Theory]
    [InlineData("(css: 'color:red')[x]", "color:red;")]
    [InlineData("(css: 'color:red; ')[x]", "color:red; ")]
    [InlineData("(css: '')[x]", ";")]
    [InlineData("(css: 'garbage')[x]", "garbage;")]
    [InlineData("(css: 'color:red')+(css: 'opacity:0.5;')[x]", "color:red;opacity:0.5;")]
    [InlineData("(css: 'color:red')+(text-style: 'none')+(css: 'opacity:0.5')[x]", "color:red;opacity:0.5;")]
    [InlineData("(css: 'color:red')(print: 'x')", "color:red;")]
    public void Css_IsKeptAsWritten(string body, string css)
      => Assert.Equal(css, FirstPushedStyle(RenderRaw(body)).Css);

    [Theory]
    [InlineData("(css: 1)[x]", "requires a String")]
    [InlineData("(css: )[x]", "css")]
    [InlineData("(css: 'a', 'b')[x]", "css")]
    public void Css_TakesOneString(string body, string error)
      => AssertError(RenderRaw(body), error);

    [Fact]
    public void Css_EqualsOneThatOnlyLacksItsSemicolon()
      => Assert.Equal("true", RenderRaw("(print: (css: 'color:red') is (css: 'color:red;'))").Text);

    // --- (opacity:) ---

    [Fact]
    public void Opacity_SetsOpacity()
    {
      var buf = RenderRaw("(opacity: 0.25)[hi]");
      Assert.Equal(0.25, FirstPushedStyle(buf).Opacity);
    }

    [Fact]
    public void Opacity_Zero_IsAllowed()
    {
      var buf = RenderRaw("(opacity: 0)[hi]");
      Assert.Equal(0.0, FirstPushedStyle(buf).Opacity);
    }

    [Fact]
    public void Opacity_One_IsAllowed()
    {
      var buf = RenderRaw("(opacity: 1)[hi]");
      Assert.Equal(1.0, FirstPushedStyle(buf).Opacity);
    }

    [Fact]
    public void Opacity_OutOfRange_EmitsError()
    {
      var buf = RenderRaw("(opacity: 1.5)[hi]");
      AssertError(buf, "between 0 and 1");
    }

    [Fact]
    public void Opacity_Negative_EmitsError()
    {
      var buf = RenderRaw("(opacity: -0.1)[hi]");
      AssertError(buf, "between 0 and 1");
    }

    [Fact]
    public void Opacity_OutOfRange_MessageUsesInvariantNumber()
    {
      // The interpolated value must format invariantly (".") regardless of host
      // locale, consistent with every other Harlowe number formatting (cf.
      // HarloweValueTests.ToHarloweString_NumberUsesInvariantCulture).
      var prior = Thread.CurrentThread.CurrentCulture;
      try
      {
        Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
        var buf = RenderRaw("(opacity: 1.5)[hi]");
        AssertError(buf, "got 1.5");
      }
      finally { Thread.CurrentThread.CurrentCulture = prior; }
    }

    // --- (align:) ---

    [Theory]
    [InlineData("<==", TextAlignment.Left)]
    [InlineData("==>", TextAlignment.Right)]
    [InlineData("=><=", TextAlignment.Center)]
    [InlineData("<==>", TextAlignment.Justify)]
    // Arbitrary-length arrows map by shape, matching the reference regex.
    [InlineData("<======", TextAlignment.Left)]
    [InlineData("======>", TextAlignment.Right)]
    [InlineData("<=====>", TextAlignment.Justify)]
    [InlineData("==><==", TextAlignment.Center)]   // balanced (longer) → centre
    public void Align_ArrowSyntax_MapsToEnum(string arrow, TextAlignment expected)
    {
      var buf = RenderRaw("(align: \"" + arrow + "\")[hi]");
      Assert.Equal(expected, FirstPushedStyle(buf).Alignment);
    }

    // Measured on 3.3.9: a centred or justified block is half its container's width.
    [Theory]
    [InlineData("=><=", 25)]
    [InlineData("==><==", 25)]
    [InlineData("=><==", 17)]   // round(1/3*50)
    [InlineData("==><=", 33)]   // round(2/3*50)
    [InlineData("<==>", 0)]
    public void Align_CentredAndJustified_AreHalfWidthBlocks(string arrow, double margin)
    {
      var buf = RenderRaw("(align: \"" + arrow + "\")[hi]");
      Assert.Equal(new AlignBlockSpec(50, margin), FirstPushedStyle(buf).AlignBlock);
    }

    [Theory]
    [InlineData("<==")]
    [InlineData("==>")]
    public void Align_LeftAndRight_FillTheirContainer(string arrow)
    {
      var buf = RenderRaw("(align: \"" + arrow + "\")[hi]");
      Assert.Null(FirstPushedStyle(buf).AlignBlock);
    }

    [Fact]
    public void Align_DocumentedOffCentreExample_DoesNotError()
    {
      // Reference's own usage example — used to error in ours.
      var buf = RenderRaw("(align: \"=><==\")[hi]");
      Assert.Equal(TextAlignment.Center, FirstPushedStyle(buf).Alignment);
    }

    [Fact]
    public void Align_UnknownArrow_EmitsError()
    {
      // "===" has no direction marker — rejected by the arrow regex.
      var buf = RenderRaw("(align: \"===\")[hi]");
      AssertError(buf, "alignment");
    }

    [Fact]
    public void Align_NonString_EmitsError()
    {
      var buf = RenderRaw("(align: 5)[hi]");
      AssertError(buf, "String");
    }

    // --- CSS-injection guard ---

    [Theory]
    [InlineData("(text-color: \"red; background: blue\")[hi]")]
    [InlineData("(background: \"red; color: white\")[hi]")]
    [InlineData("(font: \"\\\"a\\fb\")[hi]")]
    [InlineData("(font: \"Arial; color: red\")[hi]")]
    [InlineData("(text-color: \"red\\n;hax\")[hi]")]
    [InlineData("(text-color: \"red}body{hax:1\")[hi]")]
    public void StyleValueWithCssStructuralChar_EmitsErrorAndDoesNotPushStyle(string source)
    {
      // A story variable holding `red; background: url(//evil)` must not
      // inject extra declarations into the style="..." attribute. Validation
      // is at the macro layer so the author sees an in-prose error rather
      // than silent injection.
      var buf = RenderRaw(source);
      AssertError(buf, "style value");
      foreach (var e in buf.Entries)
        Assert.NotEqual(BufferedRenderOutput.Kind.PushStyle, e.Kind);
    }

    [Theory]
    [InlineData("(text-color: \"\")[hi]")]
    [InlineData("(text-color: \"   \")[hi]")]
    [InlineData("(font: \"\")[hi]")]
    [InlineData("(background: \"\")[hi]")]
    public void EmptyStyleValue_EmitsErrorAndDoesNotPushStyle(string source)
    {
      // An empty (or all-whitespace) value used to pass the validator and
      // land in the HTML adapter as `color: ;` / `font-family: ;` —
      // malformed CSS. ((background:) already errored via its own check;
      // now all three agree at the validator.)
      var buf = RenderRaw(source);
      AssertError(buf, "value is empty");
      foreach (var e in buf.Entries)
        Assert.NotEqual(BufferedRenderOutput.Kind.PushStyle, e.Kind);
    }

    [Theory]
    [InlineData("(text-color: \"expression(alert(1))\")[hi]")]
    [InlineData("(background: \"javascript:alert(1)\")[hi]")]
    [InlineData("(background: \"JaVaScRiPt:alert(1)\")[hi]")]   // case-insensitive
    [InlineData("(font: \"vbscript:msgbox\")[hi]")]
    [InlineData("(text-color: \"behavior:url(evil.htc)\")[hi]")]
    [InlineData("(text-color: \"Ｊavascript:alert(1)\")[hi]")] // full-width J — earlier ASCII-only prefilter bypassed the scan
    public void StyleValueWithDeniedKeyword_EmitsErrorAndDoesNotPushStyle(string source)
    {
      // Defense-in-depth: even though ';' is blocked separately, CSS feature
      // payloads (legacy IE expression(), javascript:/vbscript: URI schemes,
      // behavior:/binding: hooks) shouldn't survive the validator. Modern
      // browsers ignore them, but non-browser CSS consumers might still run
      // them — the denylist makes the boundary explicit.
      var buf = RenderRaw(source);
      AssertError(buf, "disallowed CSS keyword");
      foreach (var e in buf.Entries)
        Assert.NotEqual(BufferedRenderOutput.Kind.PushStyle, e.Kind);
    }

    [Theory]
    [InlineData("(text-color: \"red；background:url(x)\")[hi]")]   // full-width semicolon U+FF1B → ASCII ; under NFKC
    [InlineData("(text-color: \"red｛...｝\")[hi]")]              // full-width braces U+FF5B / U+FF5D → { / } under NFKC
    public void StyleValueWithFullWidthStructuralChar_IsBlocked(string source)
    {
      // The structural-char check used to scan the raw value and miss any
      // NFKC-equivalent variant; only the keyword pass normalized. Now both
      // checks share the normalized form, so a full-width `；` (U+FF1B, the
      // declaration separator's compatibility variant) trips the structural
      // gate the same way ASCII `;` does.
      var buf = RenderRaw(source);
      AssertError(buf, "style value");
      foreach (var e in buf.Entries)
        Assert.NotEqual(BufferedRenderOutput.Kind.PushStyle, e.Kind);
    }

    [Fact]
    public void StyleValueWithUnpairedSurrogate_RejectsInProse()
    {
      // The tokenizer's \uHHHH escape decodes to a single char and may produce
      // an unpaired surrogate. The validator calls String.Normalize, which
      // throws ArgumentException on invalid Unicode. The runtime contract
      // requires in-prose errors, never thrown exceptions on the render path,
      // AND the validator must fail closed — a raw-value fallback would skip
      // the NFKC-equivalence defense (see surrogate+fullwidth-separator test
      // below).
      var buf = RenderRaw("(text-color: \"\\uD800abc\")[hi]");
      AssertError(buf, "malformed Unicode");
      foreach (var e in buf.Entries)
        Assert.NotEqual(BufferedRenderOutput.Kind.PushStyle, e.Kind);
    }

    [Fact]
    public void StyleValueWithSurrogateAndFullWidthSeparator_IsBlocked()
    {
      // Bypass scenario the closed-fail fix defends against: pairing an
      // unpaired surrogate (which makes Normalize throw) with a full-width
      // semicolon U+FF1B (which NFKC would have folded to ASCII `;`). If the
      // validator falls back to the raw value on the normalize failure, the
      // structural-char loop only sees the ASCII set and the full-width
      // separator survives — letting an attacker smuggle a `;` past the
      // declaration boundary into the inline style attribute.
      var buf = RenderRaw("(text-color: \"red\\uD800；evil:1\")[hi]");
      AssertError(buf, "malformed Unicode");
      foreach (var e in buf.Entries)
        Assert.NotEqual(BufferedRenderOutput.Kind.PushStyle, e.Kind);
    }

    // --- Composition across the new macros ---

    [Fact]
    public void Compose_ColorAndOpacity_ShareOneStyleLayer()
    {
      var buf = RenderRaw("(text-color: \"red\") + (opacity: 0.5) [hi]");
      var pushed = buf.Entries.FindAll(e => e.Kind == BufferedRenderOutput.Kind.PushStyle);
      Assert.Equal(new StyleSpec { Color = "red", Opacity = 0.5 }, Assert.Single(pushed).Style);
    }

    // --- v0.1.2 regression: (background:) url() input shape ---

    [Fact]
    public void Background_BareImagePath_StoresVerbatimSoHtmlRendersOneUrl()
    {
      // Author wrote a bare path. BackgroundImage holds the bare URL; the
      // HTML adapter wraps it in url(...) at emit time.
      var buf = RenderRaw("(background: \"art/sky.png\")[hi]");
      var style = FirstPushedStyle(buf);
      Assert.Equal("art/sky.png", style.BackgroundImage);
    }

    [Fact]
    public void Background_CssUrlShape_StripsTheWrapperSoHtmlDoesntDoubleWrap()
    {
      // Author wrote url(...). We strip the wrapper because BuildSpanTag adds
      // its own. Otherwise we'd emit background-image: url(url(art/sky.png)).
      var buf = RenderRaw("(background: \"url(art/sky.png)\")[hi]");
      var style = FirstPushedStyle(buf);
      Assert.Equal("art/sky.png", style.BackgroundImage);
    }

    [Fact]
    public void Background_CssUrlWithDoubleQuotes_StripsQuotesAndWrapper()
    {
      // url("...") is the canonical CSS shape; the quotes are also stripped
      // so the spec field holds the bare URL.
      var buf = RenderRaw("(background: 'url(\"art/sky.png\")')[hi]");
      var style = FirstPushedStyle(buf);
      Assert.Equal("art/sky.png", style.BackgroundImage);
    }

    [Fact]
    public void Background_QuotedPath_LosesItsQuotes()
      => Assert.Equal("art/my sky.png", FirstPushedStyle(RenderRaw("(background: '\"art/my sky.png\"')[hi]")).BackgroundImage);

    [Fact]
    public void Background_UppercaseUrlWrapper_AlsoStripped()
    {
      // The unwrap is case-insensitive — earlier the prefix match was strict
      // and `URL(foo.png)` survived unchanged, producing `url(URL(foo.png))`
      // in the emitted CSS.
      var buf = RenderRaw("(background: \"URL(art/sky.png)\")[hi]");
      var style = FirstPushedStyle(buf);
      Assert.Equal("art/sky.png", style.BackgroundImage);
    }

    [Fact]
    public void Background_EmptyUrlValue_EmitsInProseError()
    {
      // (background: "url()") used to silently produce a malformed
      // `background-image: url();` declaration. Now flagged at the macro.
      var buf = RenderRaw("(background: \"url()\")[hi]");
      AssertError(buf, "url() value is empty");
    }

    [Fact]
    public void Background_UrlWithTrailingJunk_EmitsInProseError()
    {
      // `url(art/sky.png)evil` — `LooksLikeImage` matches the `url(` prefix
      // but the value isn't a clean CSS url() shape (trailing content after
      // the close paren). An earlier UnwrapCssUrl required `EndsWith(")")`
      // and silently passed this through, producing double-wrapped
      // `background-image: url(url(art/sky.png)evil);` CSS. Reject at the
      // macro instead so the author sees a pointed diagnostic.
      var buf = RenderRaw("(background: \"url(art/sky.png)evil\")[hi]");
      AssertError(buf, "malformed url()");
    }

    [Fact]
    public void Background_BareUrlWithSurroundingWhitespace_StillRoutesAsImage()
    {
      // LooksLikeImage didn't trim before its prefix/suffix matchers, so a
      // value like `" url(art/sky.png) "` fell into the BackgroundColor
      // branch and emitted `background-color: <url>` (silently dropped by
      // browsers). Trim once up front so authors with stray whitespace get
      // the obvious behaviour.
      var buf = RenderRaw("(background: \"  url(art/sky.png)  \")[hi]");
      var style = FirstPushedStyle(buf);
      Assert.Equal("art/sky.png", style.BackgroundImage);
    }

    [Fact]
    public void Background_BarePathWithSurroundingWhitespace_StoresTrimmed()
    {
      var buf = RenderRaw("(background: \"  art/sky.png  \")[hi]");
      var style = FirstPushedStyle(buf);
      Assert.Equal("art/sky.png", style.BackgroundImage);
    }

  }
}
