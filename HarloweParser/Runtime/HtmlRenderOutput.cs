using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Harlowe.Runtime
{
  /// <summary>
  /// <see cref="IRenderOutput"/> adapter that translates semantic
  /// <see cref="StyleSpec"/> events back to HTML. Wrap an inner output to
  /// produce browser-renderable markup. <see cref="Text"/> HTML-escapes its
  /// content before forwarding because the surrounding stream is HTML — raw
  /// <c>&lt;</c>/<c>&gt;</c>/<c>&amp;</c> in story prose would otherwise be
  /// eaten or interpreted by the browser, and a value-bearing variable could
  /// inject markup. <see cref="Html"/> is the raw-passthrough channel for
  /// author-embedded HTML and stays unescaped. <see cref="Link"/> and
  /// <see cref="Error"/> are typed entries on the inner output (not HTML
  /// fragments), but their author-facing text is still HTML-escaped:
  /// <see cref="Link"/> escapes its display-text argument (the target is
  /// forwarded raw), and <see cref="Error"/> escapes its message (see the
  /// XSS note below).
  ///
  /// <para>Mapping rules:
  /// <list type="bullet">
  /// <item>Bold/Italic/Underline/Strikethrough emit the canonical inline tags
  /// (<c>&lt;b&gt;</c>/<c>&lt;i&gt;</c>/<c>&lt;u&gt;</c>/<c>&lt;s&gt;</c>) when
  /// they are the only fields set on the spec — concise output for the
  /// common case.</item>
  /// <item>Any value field, opacity, alignment, layout (box, float box, button)
  /// or effect present collapses to a single <c>&lt;span style="..."&gt;</c>
  /// with all CSS properties packed in; primitive flags fold into the same span
  /// when this happens. A button's span also carries Harlowe's
  /// <c>enchantment-button</c> class.</item>
  /// <item><see cref="PopStyle"/> closes the tags emitted by the matching
  /// <see cref="PushStyle"/>, in reverse order — so a stack of pushes nests
  /// correctly.</item>
  /// </list>
  /// </para>
  ///
  /// <para>User-supplied values (Color/BackgroundColor/BackgroundImage/
  /// FontFamily/FontSize) are HTML-attribute-escaped via
  /// <see cref="EscapeAttribute"/> before being embedded into the
  /// <c>style="..."</c> attribute, which keeps them from breaking out of the
  /// attribute by closing the quote. CSS-structural characters (<c>;</c>,
  /// <c>{</c>, <c>}</c>, <c>\</c>, newlines) — which could inject additional
  /// declarations <em>inside</em> the attribute — are rejected one layer up at
  /// the macro boundary via <see cref="Macros.StyleValueValidator"/>, so by
  /// the time a value reaches this adapter the only escaping concern is HTML
  /// attribute context.</para>
  ///
  /// <para>A <c>(text-size:)</c> arrives as a <c>font-size</c> in <c>rem</c>,
  /// which the browser reads as a multiple of the root element's size, so a
  /// page gives its root the story's base text size.</para>
  ///
  /// <para><see cref="Error"/> messages may embed user-controlled strings
  /// (variable names, datamap keys, validator-rejected characters). They are
  /// HTML-escaped before being forwarded so a consumer that mirrors the
  /// channel into <c>innerHTML</c> can't be XSSed through a crafted variable
  /// name. The escape matches <see cref="Text"/>'s rule (the three between-tag
  /// characters), which keeps the inner buffer's text-and-error stream
  /// uniformly HTML-safe.</para>
  ///
  /// <para><b>Animation effects</b> (<c>blink</c>, <c>fade-in-out</c>,
  /// <c>shudder</c>, <c>rumble</c>, <c>sway</c>, <c>buoy</c>, <c>fidget</c>)
  /// emit <c>animation: harlowe-&lt;name&gt; ...;</c> declarations. The web
  /// consumer is expected to define matching <c>@keyframes</c> rules
  /// (<c>harlowe-blink</c>, <c>harlowe-shudder</c>, etc.) in their own
  /// stylesheet; this adapter does not inject them.</para>
  ///
  /// <para><b>Transitions</b> are named, not played: a span has the layer's in
  /// <c>data-t8n</c>, <c>data-t8n-time</c>, <c>data-t8n-delay</c>,
  /// <c>data-t8n-skip</c>, <c>data-t8n-depart</c> and <c>data-t8n-arrive</c>, for
  /// a page's own script or stylesheet to play. <c>data-passage-link</c> marks
  /// the spans whose times, departs and arrives a link's passage transition is
  /// made of: see <see cref="StyleSpec.PassageLink"/>.</para>
  ///
  /// <para><b>Buttons</b> from <c>(button:)</c> are spans with Harlowe's
  /// <c>enchantment-button</c> class and the button's width. Their look, in
  /// Harlowe's stylesheet <c>display: block; text-align: center; padding: 0 8px; border: 2px solid; border-radius: 16px;</c>,
  /// belongs to the links inside, which this adapter doesn't draw: passage
  /// links reach the inner output as <see cref="Link"/> or a
  /// <see cref="BeginLink"/>/<see cref="EndLink"/> bracket, and click regions
  /// are <c>&lt;a data-interaction="Click"&gt;</c> (hover regions are anchors
  /// too, and aren't buttons). So the page gives that look to
  /// <c>.enchantment-button a[data-interaction="Click"]</c> and to its own
  /// passage links inside <c>.enchantment-button</c>. It also gives it to
  /// <c>a[data-interaction="Click"] .enchantment-button</c>, for a one-shot
  /// <c>(change: ?link, (button:))</c> on a <c>(link:)</c>, which puts the
  /// button span inside the anchor.</para>
  ///
  /// <para><b>Controls</b> are form elements with the control's id in
  /// <c>data-control-id</c>, for the page's script to call the session with at
  /// each <c>input</c> event: an <c>&lt;input&gt;</c>, a <c>&lt;textarea&gt;</c>,
  /// a <c>&lt;select&gt;</c> whose option indexes are
  /// <see cref="InputControl.Options"/>'s, and a checkbox inside its
  /// <c>&lt;label&gt;</c>. A meter is a span whose background is its bar.</para>
  /// </summary>
  public class HtmlRenderOutput : ILinkLabelOutput, IControlOutput
  {
    /// <summary>
    /// Default <c>href</c> emitted on interactive anchors. <c>javascript:void(0)</c>
    /// keeps the anchor focusable and styled like a link without the
    /// scroll-to-top jump <c>href="#"</c> would cause when clicked. Consumers
    /// running under a strict Content-Security-Policy (which blocks
    /// <c>javascript:</c> URIs) should pass an alternative through the
    /// <c>interactiveHref</c> constructor parameter — e.g. <c>"#"</c> with a
    /// click-side <c>preventDefault</c>, or an empty string to omit the
    /// attribute entirely.
    /// </summary>
    public const string DefaultInteractiveHref = "javascript:void(0)";

    // Forwards to the host's sink, lowering what that sink can't receive. Its
    // label suppression also swallows this adapter's own tags, while _openTags
    // keeps balancing them.
    private readonly OutputFeatureAdapter _inner;
    private readonly string _interactiveHref;
    private readonly Stack<string[]> _openTags = new Stack<string[]>();

    // In step with _openTags: the nearest background colour that isn't
    // transparent, from each open layer outward, which a float box takes.
    private readonly Stack<string> _backgrounds = new Stack<string>();

    // Reference's test in parentColours (ts/utils.ts) for a
    // background that doesn't count: "transparent", or a colour function whose
    // last argument, its alpha, is 0. JavaScript's \w is ASCII, so it's spelled out.
    private static readonly Regex TransparentColour = new Regex(
      @"^[A-Za-z0-9_]+a\(.+?,\s*0\s*\)\z|^transparent\z",
      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public HtmlRenderOutput(IRenderOutput inner) : this(inner, DefaultInteractiveHref) { }

    /// <summary>
    /// Build an adapter forwarding to <paramref name="inner"/>. The
    /// <paramref name="interactiveHref"/> value is emitted on every
    /// <c>BeginInteractive</c> anchor; pass null, an empty string, or a
    /// whitespace-only string to omit the attribute (a whitespace-only href
    /// would otherwise be treated by browsers as a same-page navigation on
    /// click, which silently reloads the page and destroys session state).
    /// Whatever is supplied is HTML-attribute-escaped at emit time.
    ///
    /// <para>Throws when <paramref name="inner"/> is itself an
    /// <see cref="HtmlRenderOutput"/>: composing two adapters double-escapes
    /// <see cref="Text"/>/<see cref="Link"/>/<see cref="Error"/> while passing
    /// <see cref="Html"/>/<see cref="BeginInteractive"/>/<see cref="PushStyle"/>
    /// through once, producing asymmetric <c>&amp;amp;lt;</c> corruption that
    /// is hard to localize. This guard catches the direct case only — a
    /// passthrough adapter sitting between two HtmlRenderOutputs slips through,
    /// and arbitrary downstream adapters that also escape the same channels
    /// can double-escape regardless of this check. See the escaping contract
    /// on <see cref="IRenderOutput"/> for which channels HtmlRenderOutput
    /// escapes; downstream adapters should respect that split rather than
    /// re-escaping already-escaped channels.</para>
    /// </summary>
    public HtmlRenderOutput(IRenderOutput inner, string interactiveHref)
    {
      if (inner == null) throw new System.ArgumentNullException(nameof(inner));
      if (inner is HtmlRenderOutput)
        throw new System.ArgumentException(
          "HtmlRenderOutput cannot wrap another HtmlRenderOutput — Text and Error would double-escape while Html/PushStyle pass through once. Wrap the underlying buffer directly.",
          nameof(inner));
      _inner = new OutputFeatureAdapter(inner, EscapeText);
      _interactiveHref = string.IsNullOrWhiteSpace(interactiveHref) ? string.Empty : interactiveHref;
    }

    // Text / Link's display text / Error message all flow through EscapeText,
    // which is the single point that defines the escape-channel contract for
    // this adapter. Two invariants the adapter enforces uniformly on those
    // channels: (1) `<`, `>`, `&`, `"`, `'` are HTML-escaped before reaching
    // _inner; (2) a null input coerces to the empty string. The null→""
    // coercion is deliberate — downstream IRenderOutput implementations in
    // this repo treat empty and null identically (BufferedRenderOutput stores
    // either as Content; RenderTreeBuilder builds a RenderErrorNode either
    // way), and surfacing one shape rather than two simplifies the contract
    // for external adapters too. An adapter that legitimately needs to
    // distinguish "no message" from "empty message" should branch on its own
    // semantic state rather than relying on null sentinels through this
    // channel. Link's target stays raw — it's a passage-name reference the
    // consumer resolves semantically (lookup, navigation, dispatch);
    // consumers who embed target directly in an href are responsible for
    // attribute-escaping at that point.
    public void Text(string content) => _inner.Text(EscapeText(content));
    public void Html(string rawHtml) => _inner.Html(rawHtml);
    public void Link(string text, string target) => _inner.Link(EscapeText(text), target);
    public void Error(string message) => _inner.Error(EscapeText(message));

    // BeginLink/EndLink forward as typed entries like Link (target raw, per
    // the IRenderOutput escaping contract); the label content between them
    // arrives through Text/Html and is escaped by those channels. For an
    // inner sink without ILinkLabelOutput, _inner flattens the label into a
    // Link whose text is therefore already escaped exactly once.
    public void BeginLink(string target) => _inner.BeginLink(target);
    public void EndLink() => _inner.EndLink();

    /// <summary>
    /// Map an interactive region to an HTML <c>&lt;a&gt;</c> anchor with the
    /// region id stamped onto <c>data-region-id</c> and the interaction kind
    /// on <c>data-interaction</c>. The kind is exposed verbatim so a script
    /// can dispatch the right session event. The <c>href</c> attribute uses
    /// the value passed to the constructor (defaulting to
    /// <c>javascript:void(0)</c>); an empty/whitespace configured href omits
    /// the attribute, which is what CSP-strict consumers want.
    ///
    /// <para>One-shape policy: every call emits the same anchor template
    /// regardless of whether <paramref name="region"/> is null. A null region
    /// produces an anchor with empty <c>data-region-id</c> and
    /// <c>data-interaction</c> values — addressable in the DOM, focusable by
    /// keyboard, announced as a link, but undispatchable
    /// (<see cref="StorySession.DispatchEvent"/> with an empty id is a no-op).
    /// Deliberate over the alternative of emitting a bare <c>&lt;a&gt;</c> on
    /// null, which would be non-focusable / non-link / inaccessible and force
    /// consumers to handle two output shapes.</para>
    /// </summary>
    public void BeginInteractive(InteractiveRegion region)
    {
      var id = EscapeAttribute(region?.Id ?? string.Empty);
      // When region is null the interaction kind is genuinely unknown — emit
      // an empty data-interaction so a dispatch script can distinguish it
      // from a real region. Falling back to default(InteractionKind) would
      // stamp "Click" onto a region that isn't actually a click target,
      // tricking scripts that select on `[data-interaction="Click"]`.
      var kind = region != null
        ? EscapeAttribute(region.Kind.ToString())
        : string.Empty;
      var hrefAttr = _interactiveHref.Length == 0
        ? string.Empty
        : "href=\"" + EscapeAttribute(_interactiveHref) + "\" ";
      _inner.StyleTag("<a " + hrefAttr + "data-region-id=\"" + id + "\" data-interaction=\"" + kind + "\">");
    }

    public void EndInteractive() => _inner.StyleTag("</a>");

    // What closes each open control, innermost last.
    private readonly Stack<string> _controlEnds = new Stack<string>();

    /// <summary>Writes a control as the element the class summary gives for it.</summary>
    public void BeginControl(InputControl control)
    {
      if (control == null) throw new System.ArgumentNullException(nameof(control));
      _inner.InLabel(control);
      string id = " data-control-id=\"" + EscapeAttribute(control.Id) + "\"";
      string end = string.Empty;
      switch (control.Kind)
      {
        case InputControlKind.TextField:
          _inner.StyleTag("<input type=\"text\"" + id + " value=\"" + EscapeAttribute(control.Text) + "\" style=\"" + Placement(control) + "\">");
          break;
        case InputControlKind.TextBox:
          // A browser drops one line break straight after the tag.
          _inner.StyleTag("<textarea" + id + " rows=\"" + control.Rows.ToString(CultureInfo.InvariantCulture) + "\" style=\"" + Placement(control) + "\">\n"
            + EscapeText(control.Text) + "</textarea>");
          break;
        case InputControlKind.Dropdown:
          var menu = new StringBuilder("<select" + id + ">");
          for (int i = 0; i < control.Options.Count; i++)
          {
            string option = control.Options[i];
            menu.Append(option.Length == 0 ? "<option disabled>" : i == control.Selected ? "<option selected>" : "<option>")
              .Append(option.Length == 0 ? "\u2500\u2500\u2500" : EscapeText(option)).Append("</option>");
          }
          _inner.StyleTag(menu.Append("</select>").ToString());
          break;
        case InputControlKind.Checkbox:
          _inner.StyleTag("<label><input type=\"checkbox\"" + id + (control.IsChecked ? " checked" : string.Empty) + (control.IsDisabled ? " disabled>" : ">"));
          end = "</label>";
          break;
        case InputControlKind.Meter:
          _inner.StyleTag("<span" + id + " style=\"" + Placement(control) + "height:1.5em;" + Bar(control) + "\">");
          end = "</span>";
          break;
      }
      _controlEnds.Push(end);
    }

    public void EndControl()
    {
      if (_controlEnds.Count == 0) return;
      string end = _controlEnds.Pop();
      if (end.Length > 0) _inner.StyleTag(end);
    }

    private static string Placement(InputControl control)
      => "display:block;box-sizing:border-box;margin-left:" + Percent(control.MarginLeftPercent) + ";width:" + Percent(control.WidthPercent) + ";";

    private static string Bar(InputControl control)
    {
      string color = EscapeAttribute(control.Color ?? "hsla(0,0%,50%,0.5)");
      string side = control.Alignment == TextAlignment.Center ? "center" : control.Alignment == TextAlignment.Right ? "right" : "left";
      if (control.Gradient != null) return "text-align:" + side + ";" + GradientBar(control, side);
      return "text-align:" + side + ";background:linear-gradient(" + color + "," + color + ") " + side + "/" + Percent(control.FillPercent) + " 100% no-repeat;";
    }

    /// <summary>
    /// 3.3.9 stretches the gradient as the bar shrinks, so it always spans the
    /// whole meter and the bar shows part of it. A bar that fills from the middle
    /// has one on each half.
    /// </summary>
    private static string GradientBar(InputControl control, string side)
    {
      if (control.FillPercent == 0) return string.Empty;
      var drawn = control.Gradient.InPixels ? control.Gradient : control.Gradient.Stretched(100 / control.FillPercent, null);
      if (control.Alignment != TextAlignment.Center) return "background:" + EscapeAttribute(drawn.Css) + " " + side + "/" + Percent(control.FillPercent) + " 100% no-repeat;";
      var left = drawn.InPixels ? drawn : drawn.Stretched(1, 270);
      double half = control.FillPercent / 2, share = control.FillPercent / 100;
      string size = Percent(half) + " 100% no-repeat";
      return "background:" + EscapeAttribute(left.Css) + " " + Percent(100 - 100 / (2 - share)) + " 0/" + size + ","
        + EscapeAttribute(drawn.Css) + " " + Percent(100 / (2 - share)) + " 0/" + size + ";";
    }

    private static string Percent(double value) => HarloweValue.FormatNumber(value) + "%";

    public void PushStyle(StyleSpec style)
    {
      string around = _backgrounds.Count > 0 ? _backgrounds.Peek() : null;
      var tags = TagsFor(style, around);
      _openTags.Push(tags);
      string own = style?.BackgroundColor;
      _backgrounds.Push(own != null && !IsTransparent(own) ? own : around);
      for (int i = 0; i < tags.Length; i++)
        _inner.StyleTag(OpenTag(tags[i]));
    }

    public void PopStyle()
    {
      if (_openTags.Count == 0) return;
      var tags = _openTags.Pop();
      _backgrounds.Pop();
      for (int i = tags.Length - 1; i >= 0; i--)
        _inner.StyleTag(CloseTag(tags[i]));
    }

    private static bool IsTransparent(string colour) => TransparentColour.IsMatch(colour);

    /// <summary>
    /// Decide which HTML elements to emit for a spec. A flag-only spec uses
    /// the canonical short tags; anything else (value field, opacity,
    /// alignment, effect) collapses to a single <c>span</c> carrying inline
    /// CSS — primitive flags fold into the same span in that case.
    /// </summary>
    private static string[] TagsFor(StyleSpec style, string around)
    {
      if (style == null || style.IsEmpty) return new string[0];

      bool hasNonFlag =
           style.Color != null || style.BackgroundColor != null
        || style.BackgroundImage != null || style.BackgroundGradient != null || style.FontFamily != null
        || style.FontSize != null || style.Opacity != null
        || style.Alignment != null || style.AlignBlock != null || HasTransition(style)
        || style.ColumnCount != 0 || style.Column != null
        || style.Box != null || style.FloatBox != null || style.Button != null || style.Css != null
        || style.BorderLines != null || style.BorderWidths != null || style.BorderColors != null || style.CornerRadius != null
        || style.Padding != null || style.TextIndent != null || style.LinkAction != null || style.Rotations.Count > 0
        || (style.Effects != null && style.Effects.Count > 0);

      if (!hasNonFlag)
      {
        var list = new List<string>(5);
        if (style.Bold) list.Add("b");
        if (style.Italic) list.Add("i");
        if (style.Underline) list.Add("u");
        if (style.Strikethrough) list.Add("s");
        if (style.Superscript) list.Add("sup");
        return list.ToArray();
      }

      return new[] { BuildSpanTag(style, around) };
    }

    /// <summary>
    /// Build a span open tag with every flag, value field, opacity, alignment,
    /// and effect folded into a single <c>style="..."</c> attribute. Used when
    /// at least one non-flag is set; flags-only specs take the short-tag path.
    /// Effect CSS recipes are inlined here — keep them in sync with the
    /// <see cref="TextEffect"/> set.
    /// </summary>
    private static string BuildSpanTag(StyleSpec style, string around)
    {
      var sb = new StringBuilder();
      bool first = true;

      if (style.Color != null) AppendCss(sb, ref first, "color", style.Color, preEscaped: false);
      // A float box replaces a transparent background of its own with the one around it.
      if (style.BackgroundColor != null && !(style.FloatBox != null && IsTransparent(style.BackgroundColor)))
        AppendCss(sb, ref first, "background-color", style.BackgroundColor, preEscaped: false);
      if (style.BackgroundImage != null)
      {
        AppendCss(sb, ref first, "background-image", EscapeAttribute(Url(style.BackgroundImage)), preEscaped: true);
        AppendCss(sb, ref first, "background-size", "cover", preEscaped: true);
      }
      if (style.BackgroundGradient != null)
        AppendCss(sb, ref first, "background-image", style.BackgroundGradient.Css, preEscaped: false);
      if (style.FontFamily != null) AppendCss(sb, ref first, "font-family", style.FontFamily, preEscaped: false);
      if (style.FontSize != null) AppendCss(sb, ref first, "font-size", style.FontSize, preEscaped: false);
      if (style.Opacity != null) AppendCss(sb, ref first, "opacity", style.Opacity.Value.ToString("R", CultureInfo.InvariantCulture), preEscaped: true);
      if (style.Alignment != null) AppendCss(sb, ref first, "text-align", CssAlignment(style.Alignment.Value), preEscaped: true);
      if (style.AlignBlock != null)
      {
        AppendCss(sb, ref first, "max-width", HarloweValue.FormatNumber(style.AlignBlock.WidthPercent) + "%", preEscaped: true);
        if (style.AlignBlock.MarginLeftPercent != 0)
          AppendCss(sb, ref first, "margin-left", HarloweValue.FormatNumber(style.AlignBlock.MarginLeftPercent) + "%", preEscaped: true);
      }
      // text-align does nothing on an inline element. A box, float box or button is a block already.
      if ((style.Alignment != null || style.AlignBlock != null) && style.Box == null && style.FloatBox == null && style.Button == null)
        AppendCss(sb, ref first, "display", "block", preEscaped: true);
      if (style.ColumnCount != 0)
      {
        AppendCss(sb, ref first, "display", "flex", preEscaped: true);
        AppendCss(sb, ref first, "justify-content", "space-between", preEscaped: true);
      }
      if (style.Column != null)
      {
        AppendCss(sb, ref first, "width", HarloweValue.FormatNumber(style.Column.WidthPercent) + "%", preEscaped: true);
        AppendCss(sb, ref first, "margin-left", HarloweValue.FormatNumber(style.Column.MarginLeft) + "em", preEscaped: true);
        AppendCss(sb, ref first, "margin-right", HarloweValue.FormatNumber(style.Column.MarginRight) + "em", preEscaped: true);
      }
      if (style.Box != null) AppendBox(sb, ref first, style.Box);
      if (style.FloatBox != null) AppendFloatBox(sb, ref first, style.FloatBox, style.BackgroundColor, around);
      if (style.Button != null) AppendButton(sb, ref first, style.Button);
      if (style.Bold) AppendCss(sb, ref first, "font-weight", "bold", preEscaped: true);
      if (style.Italic) AppendCss(sb, ref first, "font-style", "italic", preEscaped: true);
      if (style.Underline || style.Strikethrough)
      {
        var dec = new StringBuilder();
        if (style.Underline) dec.Append("underline");
        if (style.Underline && style.Strikethrough) dec.Append(' ');
        if (style.Strikethrough) dec.Append("line-through");
        AppendCss(sb, ref first, "text-decoration", dec.ToString(), preEscaped: true);
      }
      if (style.Superscript)
      {
        // Flag-only superscript specs take the short-tag (<sup>) path; this is
        // the parallel CSS for the rare case it's folded into a span alongside a
        // value field — matching the (text-style:"superscript") effect recipe.
        AppendCss(sb, ref first, "vertical-align", "super", preEscaped: true);
        if (style.FontSize == null) AppendCss(sb, ref first, "font-size", "0.83em", preEscaped: true);
      }
      if (style.Effects != null)
      {
        for (int i = 0; i < style.Effects.Count; i++)
          AppendEffect(sb, ref first, style.Effects[i], style);
      }
      AppendBlockStyles(sb, ref first, style);
      // Last, where it wins over the rest, as in Harlowe.
      if (style.Css != null)
      {
        sb.Append(first ? "" : " ").Append(EscapeAttribute(style.Css));
        first = false;
      }
      // A button's look belongs to the links in it, which a page styles through
      // Harlowe's class: see AppendButton.
      string head = style.Button != null ? "span class=\"enchantment-button\"" : "span";
      sb.Insert(0, first ? head : head + " style=\"");
      if (!first) sb.Append("\"");
      // Transitions need a script or stylesheet to play, so they're only named
      // here, as reference's <tw-transition-container data-t8n> names them.
      AppendData(sb, "data-t8n", style.Transition);
      AppendData(sb, "data-t8n-time", Milliseconds(style.TransitionTime));
      AppendData(sb, "data-t8n-delay", Milliseconds(style.TransitionDelay));
      AppendData(sb, "data-t8n-skip", Milliseconds(style.TransitionSkip));
      AppendData(sb, "data-t8n-depart", style.TransitionDepart);
      AppendData(sb, "data-t8n-arrive", style.TransitionArrive);
      if (style.PassageLink) sb.Append(" data-passage-link");
      AppendData(sb, "data-action", style.LinkAction?.ToString().ToLowerInvariant());
      return sb.ToString();
    }

    /// <summary>
    /// A <c>(box:)</c>'s CSS, the declarations the Harlowe 3.3.9 build gives
    /// the hook, in its order: the height is <c>1.5 × lines + 2</c> em, and the
    /// <c>1em</c> padding is the value it applies a moment later.
    /// </summary>
    private static void AppendBox(StringBuilder sb, ref bool first, BoxSpec box)
    {
      string width = HarloweValue.FormatNumber(box.WidthPercent) + "%";
      AppendCss(sb, ref first, "display", "block", preEscaped: true);
      AppendCss(sb, ref first, "width", width, preEscaped: true);
      AppendCss(sb, ref first, "max-width", width, preEscaped: true);
      AppendCss(sb, ref first, "margin-left", HarloweValue.FormatNumber(box.MarginLeftPercent) + "%", preEscaped: true);
      AppendCss(sb, ref first, "overflow-y", "auto", preEscaped: true);
      if (box.HeightLines != null)
        AppendCss(sb, ref first, "height", HarloweValue.FormatNumber(1.5 * box.HeightLines.Value + 2) + "em", preEscaped: true);
      AppendCss(sb, ref first, "padding", "1em", preEscaped: true);
    }

    /// <summary>The border, corners, padding, indent and rotations, which set the text as a block.</summary>
    private static void AppendBlockStyles(StringBuilder sb, ref bool first, StyleSpec style)
    {
      bool bordered = style.BorderLines != null && !style.BorderLines.Equals(new Sides<BorderLine>(BorderLine.None, BorderLine.None, BorderLine.None, BorderLine.None));
      bool flipped = style.Effects.Contains(TextEffect.Mirror) || style.Effects.Contains(TextEffect.UpsideDown);
      if ((bordered || style.TextIndent != null || style.Rotations.Count > 0) && !flipped && !IsBlock(style))
        AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
      if (style.BorderLines != null)
      {
        var lines = style.BorderLines;
        AppendCss(sb, ref first, "border-style", Shorthand(lines.Top.ToString(), lines.Right.ToString(), lines.Bottom.ToString(), lines.Left.ToString()).ToLowerInvariant(), preEscaped: true);
        if (style.BorderWidths == null) AppendCss(sb, ref first, "border-width", "2px", preEscaped: true);
      }
      if (style.BorderWidths != null) AppendCss(sb, ref first, "border-width", Pixels(style.BorderWidths), preEscaped: true);
      if (style.BorderColors != null)
      {
        var colours = style.BorderColors;
        AppendCss(sb, ref first, "border-color", Shorthand(colours.Top, colours.Right, colours.Bottom, colours.Left), preEscaped: false);
      }
      if (style.CornerRadius != null)
      {
        var radii = style.CornerRadius;
        AppendCss(sb, ref first, "border-radius", Pixels(new Sides<double>(radii.TopLeft, radii.TopRight, radii.BottomRight, radii.BottomLeft)), preEscaped: true);
      }
      if (style.Padding != null) AppendCss(sb, ref first, "padding", Pixels(style.Padding), preEscaped: true);
      if (style.TextIndent != null) AppendCss(sb, ref first, "text-indent", HarloweValue.FormatNumber(style.TextIndent.Value) + "px", preEscaped: true);
      if (style.Rotations.Count > 0)
      {
        // One property with a flip's, which goes on last and so comes first.
        var turns = new StringBuilder();
        if (style.Effects.Contains(TextEffect.Mirror)) turns.Append("scaleX(-1) ");
        else if (flipped) turns.Append("scaleY(-1) ");
        for (int i = 0; i < style.Rotations.Count; i++)
        {
          var turn = style.Rotations[i];
          if (i > 0) turns.Append(' ');
          turns.Append(turn.Axis == RotationAxis.Z ? "rotate(" : turn.Axis == RotationAxis.X ? "perspective(50vw) rotateX(" : "perspective(50vw) rotateY(")
            .Append(HarloweValue.FormatNumber(turn.Degrees)).Append("deg)");
        }
        AppendCss(sb, ref first, "transform", turns.ToString(), preEscaped: true);
      }
    }

    private static string Pixels(Sides<double> sides)
      => Shorthand(HarloweValue.FormatNumber(sides.Top) + "px", HarloweValue.FormatNumber(sides.Right) + "px",
        HarloweValue.FormatNumber(sides.Bottom) + "px", HarloweValue.FormatNumber(sides.Left) + "px");

    /// <summary>The one to four values CSS needs for the sides, as the author gave them. A string with two colours in it only works that way.</summary>
    private static string Shorthand(string top, string right, string bottom, string left)
    {
      if (left != right) return top + " " + right + " " + bottom + " " + left;
      if (bottom != top) return top + " " + right + " " + bottom;
      return right != top ? top + " " + right : top;
    }

    /// <summary>True for a layer that's on lines of its own without any help.</summary>
    private static bool IsBlock(StyleSpec style)
      => style.Box != null || style.FloatBox != null || style.Button != null || style.Alignment != null || style.AlignBlock != null;

    /// <summary>
    /// A <c>(float-box:)</c>'s CSS, the declarations the Harlowe 3.3.9 build
    /// gives the hook, in its order, positioned against the window. Its
    /// background is its own if that isn't transparent, which the span already
    /// carries. Otherwise it's the nearest one around it that isn't, as
    /// reference's <c>parentColours</c> finds, else that function's black,
    /// since the page's own background is out of the adapter's sight.
    /// </summary>
    private static void AppendFloatBox(StringBuilder sb, ref bool first, FloatBoxSpec box, string own, string around)
    {
      string width = HarloweValue.FormatNumber(box.WidthPercent) + "vw";
      AppendCss(sb, ref first, "display", "block", preEscaped: true);
      AppendCss(sb, ref first, "width", width, preEscaped: true);
      AppendCss(sb, ref first, "max-width", width, preEscaped: true);
      AppendCss(sb, ref first, "left", HarloweValue.FormatNumber(box.LeftPercent) + "vw", preEscaped: true);
      AppendCss(sb, ref first, "overflow-y", "auto", preEscaped: true);
      AppendCss(sb, ref first, "height", HarloweValue.FormatNumber(box.HeightPercent) + "vh", preEscaped: true);
      AppendCss(sb, ref first, "position", "fixed", preEscaped: true);
      AppendCss(sb, ref first, "top", HarloweValue.FormatNumber(box.TopPercent) + "vh", preEscaped: true);
      AppendCss(sb, ref first, "padding", "1em", preEscaped: true);
      if (own == null || IsTransparent(own))
        AppendCss(sb, ref first, "background-color", around ?? "#000", preEscaped: false);
    }

    /// <summary>
    /// A <c>(button:)</c>'s CSS: the 3.3.9 build's <c>margin-left</c>, only
    /// with a sizing line, then <c>width</c>, after a <c>display: block</c> its
    /// stylesheet supplies, written here so the width applies on any page. The
    /// span also gets Harlowe's <c>enchantment-button</c> class, which the
    /// class summary's "Buttons" note says how to style.
    /// </summary>
    private static void AppendButton(StringBuilder sb, ref bool first, ButtonSpec button)
    {
      AppendCss(sb, ref first, "display", "block", preEscaped: true);
      if (button.MarginLeftPercent != null)
        AppendCss(sb, ref first, "margin-left", HarloweValue.FormatNumber(button.MarginLeftPercent.Value) + "%", preEscaped: true);
      AppendCss(sb, ref first, "width", HarloweValue.FormatNumber(button.WidthPercent) + "%", preEscaped: true);
    }

    private static bool HasTransition(StyleSpec style)
      => style.Transition != null || style.TransitionTime != null || style.TransitionDelay != null
        || style.TransitionSkip != null || style.TransitionDepart != null || style.TransitionArrive != null;

    private static string Milliseconds(double? ms)
      => ms == null ? null : HarloweValue.FormatNumber(ms.Value);

    private static void AppendData(StringBuilder sb, string name, string value)
    {
      if (value != null) sb.Append(' ').Append(name).Append("=\"").Append(EscapeAttribute(value)).Append('"');
    }

    private static void AppendCss(StringBuilder sb, ref bool first, string prop, string value, bool preEscaped)
    {
      if (!preEscaped)
      {
        value = Closed(value);
        if (value == null) return;
        value = EscapeAttribute(value);
      }
      if (!first) sb.Append(' ');
      sb.Append(prop).Append(": ").Append(value).Append(';');
      first = false;
    }

    /// <summary>A CSS <c>url()</c> of any path, with quotes around it so that none of its characters end it early.</summary>
    private static string Url(string path)
      => "url(\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "").Replace("\f", "") + "\")";

    /// <summary>
    /// An author's value with whatever it leaves open closed, as a browser reads
    /// one that's set by itself: <c>red /*</c> is red. Written beside other
    /// declarations, an open comment, quote or bracket would take those in.
    /// Null for a value with a <c>url(</c>, which no property this is for takes,
    /// so a browser ignores all of it.
    /// </summary>
    private static string Closed(string value)
    {
      var open = new List<char>();
      char quote = '\0';
      for (int i = 0; i < value.Length; i++)
      {
        char c = value[i];
        if (quote != '\0')
        {
          if (c == quote) quote = '\0';
        }
        else if (c == '/' && i + 1 < value.Length && value[i + 1] == '*')
        {
          i = value.IndexOf("*/", i + 2, System.StringComparison.Ordinal) + 1;
          if (i == 0)
          {
            value += "*/";
            break;
          }
        }
        else if (c == '"' || c == '\'') quote = c;
        else if (c == '(')
        {
          if (i >= 3 && string.Compare(value, i - 3, "url", 0, 3, System.StringComparison.OrdinalIgnoreCase) == 0) return null;
          open.Add(')');
        }
        else if (c == '[') open.Add(']');
        else if (open.Count > 0 && c == open[open.Count - 1]) open.RemoveAt(open.Count - 1);
      }
      if (quote != '\0') value += quote;
      for (int i = open.Count - 1; i >= 0; i--) value += open[i];
      return value;
    }

    private static string CssAlignment(TextAlignment a)
    {
      switch (a)
      {
        case TextAlignment.Left: return "left";
        case TextAlignment.Center: return "center";
        case TextAlignment.Right: return "right";
        case TextAlignment.Justify: return "justify";
      }
      return "left";
    }

    /// <summary>
    /// Inline CSS recipe for one <see cref="TextEffect"/>. Recipes match the
    /// reference Harlowe rendering where reasonable; animation effects assume
    /// the consumer has defined matching <c>@keyframes harlowe-*</c> rules.
    /// Each recipe is its own helper rather than a table to keep the
    /// per-effect notes legible — these recipes will get tuned as authors
    /// hit edge cases.
    ///
    /// <para>An effect shares its span with the rest of <paramref name="style"/>,
    /// and is written after it, so three declarations give way to what's there.
    /// Raised or lowered text with a size of its own keeps it. A span that's
    /// already a block stays one, since <c>inline-block</c> would set it in the
    /// line, with the text around it beside it. And a shadow that stands in for
    /// transparent text takes the layer's colour, because <c>currentColor</c> is
    /// transparent too by then.</para>
    /// </summary>
    private static void AppendEffect(StringBuilder sb, ref bool first, TextEffect effect, StyleSpec style)
    {
      bool sized = style.FontSize != null;
      bool block = IsBlock(style);
      string colour = style.Color != null && Closed(style.Color) is string closed ? EscapeAttribute(closed) : "currentColor";
      switch (effect)
      {
        case TextEffect.Mark:
          AppendCss(sb, ref first, "background-color", "hsla(50, 100%, 50%, 0.5)", preEscaped: true);
          break;
        case TextEffect.Superscript:
          AppendCss(sb, ref first, "vertical-align", "super", preEscaped: true);
          if (!sized) AppendCss(sb, ref first, "font-size", "0.83em", preEscaped: true);
          break;
        case TextEffect.Subscript:
          AppendCss(sb, ref first, "vertical-align", "sub", preEscaped: true);
          if (!sized) AppendCss(sb, ref first, "font-size", "0.83em", preEscaped: true);
          break;
        case TextEffect.Condense:
          AppendCss(sb, ref first, "letter-spacing", "-0.08em", preEscaped: true);
          break;
        case TextEffect.Expand:
          AppendCss(sb, ref first, "letter-spacing", "0.08em", preEscaped: true);
          break;
        case TextEffect.Outline:
          AppendCss(sb, ref first, "text-shadow",
              "-1px -1px 0 #fff, 1px -1px 0 #fff, -1px 1px 0 #fff, 1px 1px 0 #fff", preEscaped: true);
          break;
        case TextEffect.Shadow:
          AppendCss(sb, ref first, "text-shadow", "0.08em 0.08em 0.08em #000", preEscaped: true);
          break;
        case TextEffect.Emboss:
          AppendCss(sb, ref first, "text-shadow", "0 1px 0 #fff, 0 -1px 0 #000", preEscaped: true);
          break;
        case TextEffect.Smear:
          AppendCss(sb, ref first, "text-shadow", "0 0 0.02em #000, 0 0 0.08em " + colour, preEscaped: true);
          AppendCss(sb, ref first, "color", "transparent", preEscaped: true);
          break;
        case TextEffect.Blur:
          AppendCss(sb, ref first, "color", "transparent", preEscaped: true);
          AppendCss(sb, ref first, "text-shadow", "0 0 0.08em " + colour, preEscaped: true);
          break;
        case TextEffect.Blurrier:
          AppendCss(sb, ref first, "color", "transparent", preEscaped: true);
          AppendCss(sb, ref first, "text-shadow", "0 0 0.2em " + colour, preEscaped: true);
          AppendCss(sb, ref first, "user-select", "none", preEscaped: true);
          break;
        case TextEffect.Mirror:
          if (!block) AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
          if (style.Rotations.Count == 0) AppendCss(sb, ref first, "transform", "scaleX(-1)", preEscaped: true);
          break;
        case TextEffect.UpsideDown:
          if (!block) AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
          if (style.Rotations.Count == 0) AppendCss(sb, ref first, "transform", "scaleY(-1)", preEscaped: true);
          break;
        case TextEffect.Blink:
          AppendCss(sb, ref first, "animation", "harlowe-blink 1s steps(2) infinite", preEscaped: true);
          break;
        case TextEffect.FadeInOut:
          AppendCss(sb, ref first, "animation", "harlowe-fade-in-out 2s ease-in-out infinite alternate", preEscaped: true);
          break;
        case TextEffect.Shudder:
          if (!block) AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
          AppendCss(sb, ref first, "animation", "harlowe-shudder 0.1s linear infinite", preEscaped: true);
          break;
        case TextEffect.Rumble:
          if (!block) AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
          AppendCss(sb, ref first, "animation", "harlowe-rumble 0.1s linear infinite", preEscaped: true);
          break;
        case TextEffect.Sway:
          if (!block) AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
          AppendCss(sb, ref first, "animation", "harlowe-sway 4s ease-in-out infinite", preEscaped: true);
          break;
        case TextEffect.Buoy:
          if (!block) AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
          AppendCss(sb, ref first, "animation", "harlowe-buoy 2s ease-in-out infinite", preEscaped: true);
          break;
        case TextEffect.Fidget:
          if (!block) AppendCss(sb, ref first, "display", "inline-block", preEscaped: true);
          AppendCss(sb, ref first, "animation", "harlowe-fidget 4s linear infinite", preEscaped: true);
          break;
      }
    }

    private static string OpenTag(string tagDescriptor) => "<" + tagDescriptor + ">";

    private static string CloseTag(string tagDescriptor)
    {
      // For span tags the descriptor includes attributes; the close tag uses
      // just the element name.
      int sp = tagDescriptor.IndexOf(' ');
      string name = sp < 0 ? tagDescriptor : tagDescriptor.Substring(0, sp);
      return "</" + name + ">";
    }

    /// <summary>
    /// HTML-escape prose for text-context output. Only the three characters
    /// that have special meaning between tags need replacing — quote escaping
    /// is reserved for the attribute helper. Null or empty input returns the
    /// empty string; this is the single coercion point that the
    /// Text/Link/Error channels all share, so the adapter never forwards a
    /// null to its inner output through those channels.
    /// </summary>
    private static string EscapeText(string value)
    {
      if (string.IsNullOrEmpty(value)) return string.Empty;
      var sb = new StringBuilder(value.Length);
      for (int i = 0; i < value.Length; i++)
      {
        char c = value[i];
        switch (c)
        {
          case '&': sb.Append("&amp;"); break;
          case '<': sb.Append("&lt;"); break;
          case '>': sb.Append("&gt;"); break;
          default: sb.Append(c); break;
        }
      }
      return sb.ToString();
    }

    /// <summary>
    /// HTML-escape a user-supplied attribute value before embedding it in a
    /// <c>style="..."</c> attribute. Defensive against accidental injection
    /// when an author passes a story variable into a styling macro
    /// (<c>(text-color: $userInput)</c>). Escapes the five characters HTML
    /// recognises in attribute context.
    /// </summary>
    public static string EscapeAttribute(string value)
    {
      if (string.IsNullOrEmpty(value)) return string.Empty;
      var sb = new StringBuilder(value.Length);
      for (int i = 0; i < value.Length; i++)
      {
        char c = value[i];
        switch (c)
        {
          case '&': sb.Append("&amp;"); break;
          case '<': sb.Append("&lt;"); break;
          case '>': sb.Append("&gt;"); break;
          case '"': sb.Append("&quot;"); break;
          case '\'': sb.Append("&#39;"); break;
          default: sb.Append(c); break;
        }
      }
      return sb.ToString();
    }
  }
}
