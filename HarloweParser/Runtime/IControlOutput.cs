namespace Harlowe.Runtime
{
  /// <summary>
  /// Optional output feature: receive the controls that macros such as
  /// <c>(input-box:)</c>, <c>(dropdown:)</c>, <c>(checkbox:)</c> and
  /// <c>(meter:)</c> put on the page. See <see cref="InputControl"/> for what to
  /// draw and what to do when the player uses one.
  ///
  /// <para>An output that doesn't implement this gets the nearest thing in core
  /// channels. A checkbox and a dropdown become click regions, as
  /// <c>[x] Gore</c> and the option chosen, and a click unticks the one and moves
  /// the other on to its next option. A meter is its label, or a percentage when
  /// it has none. A text field can't be lowered, so an error takes its place. A
  /// host that walks <see cref="RenderResult.Entries"/> opts in through
  /// <see cref="StorySession.OutputFeatures"/> instead.</para>
  ///
  /// <para>An adapter that wraps another output must implement and forward this
  /// interface too, or the output behind it only receives the lowered form.</para>
  /// </summary>
  public interface IControlOutput : IRenderOutput
  {
    /// <summary>A control goes here. What arrives until the matching <see cref="EndControl"/> is its label, as ordinary output. Only a checkbox or meter has one.</summary>
    void BeginControl(InputControl control);

    /// <summary>Close the control opened last. Always paired with a prior <see cref="BeginControl"/>.</summary>
    void EndControl();
  }
}
