namespace Harlowe.Runtime
{
  /// <summary>
  /// How the game's window is, as far as <c>(link-fullscreen:)</c> and
  /// <c>(checkbox-fullscreen:)</c> are concerned. Pass it to
  /// <see cref="StorySession.SetFullscreen"/>.
  /// </summary>
  public enum FullscreenState
  {
    /// <summary>The story can't change it. A <c>(link-fullscreen:)</c> shows its third string, if it has one, and a checkbox can't be used.</summary>
    Unavailable,

    /// <summary>It's in a window.</summary>
    Windowed,

    /// <summary>It fills the screen.</summary>
    Fullscreen
  }

  /// <summary>Something on the page that shows how the window is.</summary>
  internal interface IFollowsFullscreen
  {
    /// <summary>Where it is, if it's still on the page.</summary>
    Rendering.RenderNode Place { get; }

    void FullscreenChanged();
  }
}
