namespace Harlowe.Runtime
{
  /// <summary>
  /// Kind of interaction a click/hover macro registers on a region. Engine
  /// integrations map each kind to whatever native event their UI exposes —
  /// pointer click, hover-enter, hover-leave.
  /// </summary>
  public enum InteractionKind
  {
    /// <summary>Pointer click — <c>(click:)</c>, <c>(click-replace:)</c>, etc.</summary>
    Click,

    /// <summary>Pointer entered the region — <c>(mouseover:)</c>, <c>(mouseover-append:)</c>, etc.</summary>
    MouseOver,

    /// <summary>Pointer left the region — <c>(mouseout:)</c>, <c>(mouseout-append:)</c>, etc.</summary>
    MouseOut,

    /// <summary>Two clicks in quick succession: <c>(doubleclick-replace:)</c>, or <c>(action: "doubleclick")</c> on a link.</summary>
    DoubleClick
  }

  /// <summary>
  /// One region of rendered content that participates in an interaction —
  /// emitted around the wrapped content by
  /// <see cref="IRenderOutput.BeginInteractive"/> / <see cref="IRenderOutput.EndInteractive"/>
  /// and identified to the host engine by <see cref="Id"/>. The engine reports
  /// an event for this region back via <see cref="StorySession.DispatchEvent"/>,
  /// which fires the deferred prose into the target.
  ///
  /// <para>
  /// Ids are opaque tokens chosen by the runtime, unique across the whole
  /// session: every <see cref="StorySession.Render"/> or
  /// <see cref="StorySession.Goto"/> arms fresh ones, and an id from an earlier
  /// render is a no-op in <see cref="StorySession.DispatchEvent"/> rather than
  /// firing whatever the new passage armed. An interaction keeps its id across
  /// dispatches within one render.
  /// </para>
  ///
  /// <para>
  /// Regions nest. Several interactions on one hook nest the first outermost,
  /// and Harlowe fires the outermost region of a kind around the point of an
  /// event (<c>generalEnchantmentEvent</c> in <c>ts/macrolib/enchantments.ts</c>),
  /// page-wide ones included, except that a passage link or a <see cref="IsLink"/>
  /// region acts alone.
  /// </para>
  /// </summary>
  public class InteractiveRegion
  {
    /// <summary>Opaque dispatch key; pass back to <see cref="StorySession.DispatchEvent"/>.</summary>
    public string Id;

    /// <summary>Which interaction kind fires this region.</summary>
    public InteractionKind Kind;

    /// <summary>
    /// True when the region's target is <c>?page</c> or <c>?passage</c>, so the
    /// region is the whole page, which Harlowe styles as a block and takes
    /// events on anywhere, blank space included.
    /// </summary>
    public bool WholePage;

    /// <summary>True for a <c>(link:)</c>-family label, which Harlowe draws as a link.</summary>
    public bool IsLink;

    /// <summary>Field-by-field copy, independently observable from the original.</summary>
    public InteractiveRegion Clone() => new InteractiveRegion { Id = Id, Kind = Kind, WholePage = WholePage, IsLink = IsLink };
  }
}
