using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Semantic description of one styling layer — emitted through
  /// <see cref="IRenderOutput.PushStyle"/> by <see cref="Changer.Apply"/> when a
  /// changer wraps a hook. Engine integrations translate this to whatever
  /// their text renderer accepts: HTML <c>&lt;span&gt;</c> for the web,
  /// TextMeshPro tags for Unity, BBCode for Godot, ANSI escapes for a
  /// terminal, and so on.
  ///
  /// <para>A layer is one element in Harlowe's terms. A composition's changers
  /// all style the same one, as in <c>(box: "=XX=")+(bg: blue)+(button:)</c>, so
  /// its fields hold together: the background fills the box, and so does the
  /// button. An animation, a mirror or an upside-down effect moves or turns the
  /// whole block where the layer has a box, float box, button or alignment, so
  /// <c>(text-style: "mirror")+(align: "==&gt;")</c> puts the text at the left
  /// edge. Only a composition's transition is a layer of its own, inside its
  /// styles, as Harlowe puts it in an element of its own.</para>
  ///
  /// <para>Named-flag fields cover the canonical typographic styles; value
  /// fields carry user-supplied strings (color names, font families) that
  /// styling macros pass through verbatim. <see cref="Effects"/> carries the
  /// semantic effect names from variadic <c>(text-style:)</c> (mark, outline,
  /// blur, shudder, …) that don't have a primitive flag. Unset value fields
  /// are <c>null</c>; unset flags are <c>false</c>; <see cref="Effects"/> is
  /// always non-null but may be empty — the field is <c>readonly</c> and
  /// initialized to a fresh empty list at construction, so consumers can
  /// iterate it without null-guarding (mutate via <c>Add</c>/<c>Clear</c>;
  /// reassignment is a compile error). A consumer should ignore fields it
  /// doesn't render rather than treating them as errors — Harlowe macros may
  /// set styles the host engine has no equivalent for.</para>
  ///
  /// <para>Equality is structural so changers that compose to the same
  /// styling stack compare equal regardless of construction path.</para>
  /// </summary>
  public class StyleSpec
  {
    public bool Bold;
    public bool Italic;
    public bool Underline;
    public bool Strikethrough;

    /// <summary>
    /// Superscript, set by the <c>^^text^^</c> inline markup. A primitive flag
    /// (rendered as a semantic <c>&lt;sup&gt;</c> by <see cref="HtmlRenderOutput"/>),
    /// kept distinct from <see cref="TextEffect.Superscript"/> — which the
    /// <c>(text-style: "superscript")</c> macro uses and which renders as a
    /// <c>vertical-align</c> span. Reference Harlowe keeps the markup and the
    /// macro distinct the same way (<c>^^</c> → <c>&lt;sup&gt;</c> per its
    /// style-markup table; the macro → CSS per <c>stylechangers.ts</c>).
    /// </summary>
    public bool Superscript;

    /// <summary>CSS-style color string (e.g. <c>"red"</c>, <c>"#ff8800"</c>, <c>"rgb(255,0,0)"</c>). Unparsed — engines map as-is.</summary>
    public string Color;

    /// <summary>Background color, same format as <see cref="Color"/>. Set by <c>(background:)</c> when given a colour-shaped string. A layer has this or <see cref="TextEffect.Mark"/>, not both, and either fills its box, float box or button.</summary>
    public string BackgroundColor;

    /// <summary>Background image URL. Set by <c>(background:)</c> when given a URL-shaped string. Drawn over the layer's <see cref="BackgroundColor"/> when it has both. Engines without an image channel may drop this.</summary>
    public string BackgroundImage;

    /// <summary>A gradient or stripes to fill the background with, from <c>(background:)</c>. Drawn over the layer's <see cref="BackgroundColor"/> when it has both. A layer has this or <see cref="BackgroundImage"/>, not both.</summary>
    public GradientSpec BackgroundGradient;

    /// <summary>Font family name, e.g. <c>"Times New Roman"</c>.</summary>
    public string FontFamily;

    /// <summary>
    /// Font size as a CSS length, kept as a string so unit choice is the
    /// macro's call, not the spec's. <c>(text-size: n)</c> gives <c>"n rem"</c>
    /// (<c>"1.5rem"</c>): n times the story's base text size, whatever the size
    /// around it, as Harlowe sets 24 × n pixels, 24 being its base. Read
    /// <c>rem</c> as a multiple of your own base size.
    ///
    /// <para>Beside a superscript or subscript, it's the size of that raised or
    /// lowered text, in place of the 0.83em it has without one. What Harlowe
    /// measures in em on the same layer, a box's padding and lines and how far
    /// an animation moves, grows with it: <c>(box: "X", 2)+(text-size: 2)</c> is
    /// 5em tall at 48 pixels, so 240.</para>
    /// </summary>
    public string FontSize;

    /// <summary>
    /// Opacity in the range 0..1, or <c>null</c> if unset. Set by
    /// <c>(opacity:)</c>. It fades all of the layer, its background included. A
    /// layer that has <see cref="TextEffect.Blink"/> or
    /// <see cref="TextEffect.FadeInOut"/> doesn't have one, since they animate
    /// the opacity itself.
    /// </summary>
    public double? Opacity;

    /// <summary>Text alignment, or <c>null</c> if unset. Set by <c>(align:)</c>. The hook is a block on lines of its own, as wide as its container unless <see cref="AlignBlock"/> or a box, float box or button says otherwise.</summary>
    public TextAlignment? Alignment;

    /// <summary>
    /// The width and left margin of a hook that <c>(align:)</c> centres or
    /// justifies, half its container's width in Harlowe, or <c>null</c> for an
    /// aligned hook that fills its container. Also <c>null</c> on a layer with a
    /// <see cref="Box"/>, <see cref="FloatBox"/> or <see cref="Button"/>, whose own
    /// width and margin already count it. A composed layer can have one with any
    /// <see cref="Alignment"/>: <c>(align: "=&gt;&lt;=")+(align: "==&gt;")</c> is
    /// right-aligned text in the centred half.
    /// </summary>
    public AlignBlockSpec AlignBlock;

    /// <summary>
    /// The number of columns in the row this layer is, or 0 for any other layer.
    /// A row is a block on lines of its own, and holds nothing but a layer with a
    /// <see cref="Column"/> for each. A host without columns can show them one
    /// under another.
    /// </summary>
    public int ColumnCount;

    /// <summary>The column this layer is, or <c>null</c> for any other layer.</summary>
    public ColumnSpec Column;

    /// <summary>
    /// How the hook appears, from <c>(transition:)</c>: one of Harlowe's
    /// transition names in lower case with hyphens removed, such as
    /// <c>"dissolve"</c>, <c>"fade"</c> or <c>"slideleft"</c>. Harlowe's
    /// transitions last 800 ms unless <see cref="TransitionTime"/> says otherwise.
    /// On a layer with <see cref="PassageLink"/>, how the link itself or what's in
    /// its label appears, not the passage it leads to.
    /// </summary>
    public string Transition;

    /// <summary>Milliseconds the transition takes, from <c>(transition-time:)</c>. On a layer with <see cref="PassageLink"/>, the passage transition takes that long too, and this can be the only transition field set. Any other layer with it has a <see cref="Transition"/>.</summary>
    public double? TransitionTime;

    /// <summary>Milliseconds before the transition starts, from <c>(transition-delay:)</c>. The hook is hidden until then. Set only with a <see cref="Transition"/>.</summary>
    public double? TransitionDelay;

    /// <summary>From <c>(transition-skip:)</c>: milliseconds to advance the transition by on each frame the player holds a key, mouse button or touch, the delay included, as 3.3.9's <c>transitionIn</c> does on each animation frame. Set only with a <see cref="Transition"/>.</summary>
    public double? TransitionSkip;

    /// <summary>
    /// Which rendering this layer's <see cref="Transition"/> belongs to, so a
    /// host plays it once: when an id first appears, and not again on a later
    /// result that still shows it. A hook gets a new id each time it renders
    /// anew (the passage's render, a reveal, <c>(show:)</c>, <c>(rerun:)</c>, a
    /// timed hook's render, each target of a revision) and keeps it while it
    /// stays shown. An <c>(enchant:)</c> or <c>(change:)</c> layer gets one
    /// only where the same render made or wrote into the hook it applies to,
    /// or the hook or passage around it, as 3.3.9 plays such a transition
    /// expedited by the time since then, and keeps it until that hook is
    /// written into again. Ids only grow for a session's life, so none comes
    /// back. 0 where nothing is to play: on a layer without
    /// <see cref="Transition"/>, on an armed region's layers, and on an
    /// enchantment's over what was shown before.
    /// </summary>
    public long TransitionId;

    /// <summary>How the current passage leaves when the link is followed, from <c>(transition-depart:)</c>. Same names as <see cref="Transition"/>. Set only on a layer with <see cref="PassageLink"/>, which says when it counts.</summary>
    public string TransitionDepart;

    /// <summary>How the next passage arrives when the link is followed, from <c>(transition-arrive:)</c>. Same names as <see cref="Transition"/>. Set only on a layer with <see cref="PassageLink"/>, which says when it counts.</summary>
    public string TransitionArrive;

    /// <summary>
    /// True on the transition layer of a passage link's changer: one attached to
    /// a <c>[[link]]</c>, <c>(link-goto:)</c> or <c>(link-undo:)</c>, one that
    /// <c>(enchant:)</c> or <c>(change:)</c> put on such a link or on something in
    /// its label, or the styling of a click or hover region there. Following the
    /// link plays the <see cref="TransitionDepart"/>, <see cref="TransitionArrive"/>
    /// and <see cref="TransitionTime"/> of the marked layers around it and in its
    /// label, each from the last one pushed that sets it, and Harlowe's
    /// <c>"instant"</c>, <c>"dissolve"</c> and 800 ms where none is set. A layer
    /// without the mark takes no part, such as one of a hook the link is in, or of
    /// a hook in its label. A host that takes labels as flat text doesn't get the
    /// layers in them: see <see cref="ILinkLabelOutput"/>. The mark styles nothing
    /// by itself, so <see cref="IsEmpty"/> ignores it.
    /// </summary>
    public bool PassageLink;

    /// <summary>
    /// From <c>(action:)</c> on a passage link, a <c>(link-undo:)</c>,
    /// <c>(link-show:)</c> or <c>(cycling-link:)</c>: what else the player can do
    /// to the link in this layer, as well as click it, or null for nothing. Follow
    /// the link or dispatch its region then, as for a click. For a
    /// <c>(link:)</c> or a <c>(click:)</c>, <see cref="InteractiveRegion.Kind"/>
    /// says it instead.
    /// </summary>
    public InteractionKind? LinkAction;

    /// <summary>From <c>(box:)</c>: the hook is a block of the given width, margin and height, or <c>null</c> when it isn't a box. A composed layer has a box or a float box, not both, and it already holds what the composition's buttons and alignments do to its width and margin.</summary>
    public BoxSpec Box;

    /// <summary>From <c>(float-box:)</c>: the hook is a panel fixed to the window, or <c>null</c> when it isn't one.</summary>
    public FloatBoxSpec FloatBox;

    /// <summary>From <c>(button:)</c>: the links in the hook are drawn as buttons, or <c>null</c> when they aren't. Beside a <see cref="Box"/> or <see cref="FloatBox"/>, the button fills it.</summary>
    public ButtonSpec Button;

    /// <summary>
    /// Effect names from variadic <c>(text-style:)</c> that don't have a primitive flag — order preserved for diagnostic clarity; engines may ignore unsupported entries. <c>readonly</c> so the non-null invariant is enforced at the type system: callers mutate via <c>Add</c>/<c>Clear</c>/index, never by reassigning the field.
    ///
    /// <para>The library's own changers leave at most one of each of these: superscript and subscript; condense and expand; outline, shadow, emboss, smear, blur and blurrier; mirror and upside-down; and the seven animations, blink, fade-in-out, shudder, rumble, sway, buoy and fidget.</para>
    /// </summary>
    public readonly List<TextEffect> Effects = new List<TextEffect>();

    /// <summary>
    /// The marks of the game's own changers, added with
    /// <see cref="HostMacros.AddChanger"/>, in the order they were written. One
    /// of each name: a later <c>(wave: 5)</c> replaces a <c>(wave: 3)</c> in the
    /// same composition. Empty, never null, and filled like <see cref="Effects"/>.
    /// </summary>
    public readonly List<HostStyle> HostStyles = new List<HostStyle>();

    /// <summary>
    /// The lines of <c>(border:)</c>, or <c>null</c> without one. Any side can be
    /// <see cref="BorderLine.None"/>, which draws nothing and takes no room, and
    /// so can all four. A layer with a line on some side,
    /// <see cref="TextIndent"/> or <see cref="Rotations"/> sets its text as one
    /// block within the line, as CSS's <c>inline-block</c> does, unless something
    /// else here makes it a block of its own.
    /// </summary>
    public Sides<BorderLine> BorderLines;

    /// <summary>How thick <see cref="BorderLines"/> are, from <c>(border-size:)</c>, in CSS pixels: Harlowe's text is 24 of them tall before any sizing. <c>null</c> is Harlowe's own 2. Nothing by itself.</summary>
    public Sides<double> BorderWidths;

    /// <summary>The colours of <see cref="BorderLines"/>, from <c>(border-colour:)</c>, each as in <see cref="Color"/>. <c>null</c> is the colour of the text. Nothing by itself.</summary>
    public Sides<string> BorderColors;

    /// <summary>How round the corners of the border and background are, from <c>(corner-radius:)</c>, or <c>null</c>.</summary>
    public CornerRadii CornerRadius;

    /// <summary>The space a <c>(corner-radius:)</c> puts inside each side, in CSS pixels, or <c>null</c>. It replaces the 1em of a <see cref="Box"/> or <see cref="FloatBox"/>.</summary>
    public Sides<double> Padding;

    /// <summary>How far the first line of the text starts from its left, from <c>(text-indent:)</c>, in CSS pixels, or <c>null</c>.</summary>
    public double? TextIndent;

    /// <summary>
    /// How <c>(text-rotate:)</c> and its variants turn the block, around its
    /// middle and without moving the text around it. They're in the order
    /// written and apply from the last to the first, like the functions of a CSS
    /// <c>transform</c>, and a <see cref="TextEffect.Mirror"/> or
    /// <see cref="TextEffect.UpsideDown"/> after them all. Harlowe draws a turn
    /// around X or Y in perspective, seen from half the window's width away. A
    /// flat host can add up those around Z. Empty, never null.
    /// </summary>
    public readonly List<TextRotation> Rotations = new List<TextRotation>();

    /// <summary>
    /// What <c>(hover-style:)</c> changes about the layer while the pointer is
    /// over it, or <c>null</c>. <see cref="Hovered"/> gives the whole layer as it
    /// looks then. Each layer with one goes by its own text, so a hook in another
    /// can have both hovered. On a layer around a link it's the link's.
    /// <see cref="HtmlRenderOutput"/> leaves it out.
    /// </summary>
    public StyleSpec Hover;

    /// <summary>
    /// The CSS of <c>(css:)</c>, as the author wrote it, each call's ended with
    /// a semicolon and joined to the one before. Null without one. In Harlowe it
    /// wins over every other field of its layer, wherever it was written. It may
    /// hold anything, so a host that isn't a web page can ignore it or look for
    /// the few properties it cares about.
    /// </summary>
    public string Css;

    /// <summary>
    /// True on a layer around the whole page: one that <c>(enchant:)</c> or
    /// <c>(change:)</c> aimed at <c>?page</c> or <c>?passage</c>, or the styling
    /// of a click or hover region there, as in <c>(click: ?page, (bg: black))</c>.
    /// Harlowe puts such a layer on the page's own element, so a host may paint
    /// its background over its whole page, blank space included. It styles
    /// nothing by itself, so <see cref="IsEmpty"/> ignores it.
    /// </summary>
    public bool WholePage;

    /// <summary>True iff every field but the marks, <see cref="WholePage"/> and <see cref="PassageLink"/>, is unset. A no-op spec; a renderer can skip emitting events for one.</summary>
    public bool IsEmpty =>
      !Bold && !Italic && !Underline && !Strikethrough && !Superscript &&
      Color == null && BackgroundColor == null && BackgroundImage == null && BackgroundGradient == null &&
      FontFamily == null && FontSize == null &&
      Opacity == null && Alignment == null && AlignBlock == null && ColumnCount == 0 && Column == null &&
      Transition == null && TransitionTime == null && TransitionDelay == null && TransitionSkip == null &&
      TransitionDepart == null && TransitionArrive == null && TransitionId == 0 &&
      Box == null && FloatBox == null && Button == null &&
      BorderLines == null && BorderWidths == null && BorderColors == null && CornerRadius == null && Padding == null &&
      TextIndent == null && Rotations.Count == 0 &&
      Hover == null && LinkAction == null && Css == null && (Effects == null || Effects.Count == 0) && HostStyles.Count == 0;

    public override bool Equals(object obj)
    {
      if (!(obj is StyleSpec other)) return false;
      if (Bold != other.Bold
          || Italic != other.Italic
          || Underline != other.Underline
          || Strikethrough != other.Strikethrough
          || Superscript != other.Superscript
          || Color != other.Color
          || BackgroundColor != other.BackgroundColor
          || BackgroundImage != other.BackgroundImage
          || !Equals(BackgroundGradient, other.BackgroundGradient)
          || FontFamily != other.FontFamily
          || FontSize != other.FontSize
          || Opacity != other.Opacity
          || Alignment != other.Alignment
          || !Equals(AlignBlock, other.AlignBlock)
          || ColumnCount != other.ColumnCount
          || !Equals(Column, other.Column)
          || Transition != other.Transition
          || TransitionTime != other.TransitionTime
          || TransitionDelay != other.TransitionDelay
          || TransitionSkip != other.TransitionSkip
          || TransitionDepart != other.TransitionDepart
          || TransitionArrive != other.TransitionArrive
          || TransitionId != other.TransitionId
          || !Equals(Box, other.Box)
          || !Equals(FloatBox, other.FloatBox)
          || !Equals(Button, other.Button)
          || !Equals(BorderLines, other.BorderLines)
          || !Equals(BorderWidths, other.BorderWidths)
          || !Equals(BorderColors, other.BorderColors)
          || !Equals(CornerRadius, other.CornerRadius)
          || !Equals(Padding, other.Padding)
          || TextIndent != other.TextIndent
          || !Equals(Hover, other.Hover)
          || Css != other.Css
          || WholePage != other.WholePage
          || PassageLink != other.PassageLink
          || LinkAction != other.LinkAction
          || Rotations.Count != other.Rotations.Count
          || HostStyles.Count != other.HostStyles.Count)
        return false;
      for (int i = 0; i < Rotations.Count; i++)
        if (!Rotations[i].Equals(other.Rotations[i])) return false;
      for (int i = 0; i < HostStyles.Count; i++)
        if (!HostStyles[i].Equals(other.HostStyles[i])) return false;
      return EffectsEqual(Effects, other.Effects);
    }

    public override int GetHashCode()
    {
      int h = 17;
      h = (h * 397) ^ Bold.GetHashCode();
      h = (h * 397) ^ Italic.GetHashCode();
      h = (h * 397) ^ Underline.GetHashCode();
      h = (h * 397) ^ Strikethrough.GetHashCode();
      h = (h * 397) ^ Superscript.GetHashCode();
      h = (h * 397) ^ (Color?.GetHashCode() ?? 0);
      h = (h * 397) ^ (BackgroundColor?.GetHashCode() ?? 0);
      h = (h * 397) ^ (BackgroundImage?.GetHashCode() ?? 0);
      h = (h * 397) ^ (BackgroundGradient?.GetHashCode() ?? 0);
      h = (h * 397) ^ (FontFamily?.GetHashCode() ?? 0);
      h = (h * 397) ^ (FontSize?.GetHashCode() ?? 0);
      h = (h * 397) ^ Opacity.GetHashCode();
      h = (h * 397) ^ Alignment.GetHashCode();
      h = (h * 397) ^ (AlignBlock?.GetHashCode() ?? 0);
      h = (h * 397) ^ ColumnCount;
      h = (h * 397) ^ (Column?.GetHashCode() ?? 0);
      h = (h * 397) ^ (Transition?.GetHashCode() ?? 0);
      h = (h * 397) ^ TransitionTime.GetHashCode();
      h = (h * 397) ^ TransitionDelay.GetHashCode();
      h = (h * 397) ^ TransitionSkip.GetHashCode();
      h = (h * 397) ^ (TransitionDepart?.GetHashCode() ?? 0);
      h = (h * 397) ^ (TransitionArrive?.GetHashCode() ?? 0);
      h = (h * 397) ^ TransitionId.GetHashCode();
      h = (h * 397) ^ (Box?.GetHashCode() ?? 0);
      h = (h * 397) ^ (FloatBox?.GetHashCode() ?? 0);
      h = (h * 397) ^ (Button?.GetHashCode() ?? 0);
      h = (h * 397) ^ (BorderLines?.GetHashCode() ?? 0);
      h = (h * 397) ^ (BorderWidths?.GetHashCode() ?? 0);
      h = (h * 397) ^ (BorderColors?.GetHashCode() ?? 0);
      h = (h * 397) ^ (CornerRadius?.GetHashCode() ?? 0);
      h = (h * 397) ^ (Padding?.GetHashCode() ?? 0);
      h = (h * 397) ^ TextIndent.GetHashCode();
      for (int i = 0; i < Rotations.Count; i++) h = (h * 397) ^ Rotations[i].GetHashCode();
      h = (h * 397) ^ (Hover?.GetHashCode() ?? 0);
      h = (h * 397) ^ (Css?.GetHashCode() ?? 0);
      h = (h * 397) ^ WholePage.GetHashCode();
      h = (h * 397) ^ PassageLink.GetHashCode();
      h = (h * 397) ^ LinkAction.GetHashCode();
      if (Effects != null)
      {
        h = (h * 397) ^ Effects.Count;
        for (int i = 0; i < Effects.Count; i++)
          h = (h * 397) ^ (int)Effects[i];
      }
      for (int i = 0; i < HostStyles.Count; i++) h = (h * 397) ^ HostStyles[i].GetHashCode();
      return h;
    }

    private static bool EffectsEqual(List<TextEffect> a, List<TextEffect> b)
    {
      int ac = a?.Count ?? 0;
      int bc = b?.Count ?? 0;
      if (ac != bc) return false;
      for (int i = 0; i < ac; i++)
        if (a[i] != b[i]) return false;
      return true;
    }

    /// <summary>
    /// This layer while the pointer is over it: <see cref="Hover"/> put over the
    /// rest as a later changer in the same composition would be, so it replaces a
    /// colour but adds to the <see cref="Rotations"/>. The layer itself when it
    /// has no <see cref="Hover"/>.
    /// </summary>
    public StyleSpec Hovered()
    {
      if (Hover == null) return this;
      var merge = new StyleMerge();
      merge.Add(this);
      merge.Add(Hover);
      var hovered = merge.Result();
      hovered.Hover = null;
      return hovered;
    }

    /// <summary>
    /// Field-by-field copy. The copy's <see cref="Effects"/> is the fresh
    /// empty list the field initializer produced; items are appended one at a
    /// time so the copy and the original have independent lists.
    /// <see cref="AlignBlock"/>, <see cref="Column"/>, <see cref="Box"/>,
    /// <see cref="FloatBox"/>, <see cref="Button"/>, the sides and the corners
    /// are immutable, so the two share them. Used by the
    /// render tree when it stamps a styling layer onto a node.
    /// </summary>
    public StyleSpec Clone()
    {
      var copy = new StyleSpec
      {
        Bold = Bold,
        Italic = Italic,
        Underline = Underline,
        Strikethrough = Strikethrough,
        Superscript = Superscript,
        Color = Color,
        BackgroundColor = BackgroundColor,
        BackgroundImage = BackgroundImage,
        BackgroundGradient = BackgroundGradient,
        FontFamily = FontFamily,
        FontSize = FontSize,
        Opacity = Opacity,
        Alignment = Alignment,
        AlignBlock = AlignBlock,
        ColumnCount = ColumnCount,
        Column = Column,
        Transition = Transition,
        TransitionTime = TransitionTime,
        TransitionDelay = TransitionDelay,
        TransitionSkip = TransitionSkip,
        TransitionDepart = TransitionDepart,
        TransitionArrive = TransitionArrive,
        TransitionId = TransitionId,
        Box = Box,
        FloatBox = FloatBox,
        Button = Button,
        BorderLines = BorderLines,
        BorderWidths = BorderWidths,
        BorderColors = BorderColors,
        CornerRadius = CornerRadius,
        Padding = Padding,
        TextIndent = TextIndent,
        Hover = Hover?.Clone(),
        Css = Css,
        WholePage = WholePage,
        PassageLink = PassageLink,
        LinkAction = LinkAction,
      };
      for (int i = 0; i < Effects.Count; i++) copy.Effects.Add(Effects[i]);
      for (int i = 0; i < Rotations.Count; i++) copy.Rotations.Add(Rotations[i]);
      for (int i = 0; i < HostStyles.Count; i++) copy.HostStyles.Add(HostStyles[i].Copy());
      return copy;
    }
  }
}
