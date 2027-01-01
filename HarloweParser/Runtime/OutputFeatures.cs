using System;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Optional output features a host can ask to see in
  /// <see cref="RenderResult"/>, through
  /// <see cref="StorySession.OutputFeatures"/>. Apart from
  /// <see cref="Dialogs"/>, only hosts that walk
  /// <see cref="RenderResult.Entries"/> need them: anything delivered to an
  /// adapter is decided by the capability interfaces the adapter implements.
  /// </summary>
  [Flags]
  public enum OutputFeatures
  {
    /// <summary>Every entry is a core <see cref="IRenderOutput"/> channel.</summary>
    None = 0,

    /// <summary>A link with a structured label appears as a <see cref="BufferedRenderOutput.Kind.BeginLink"/> … <see cref="BufferedRenderOutput.Kind.EndLink"/> bracket instead of one flat <see cref="BufferedRenderOutput.Kind.Link"/> entry. See <see cref="ILinkLabelOutput"/>.</summary>
    LinkLabels = 1,

    /// <summary>Text fields, dropdowns, checkboxes and meters appear as <see cref="BufferedRenderOutput.Kind.BeginControl"/> … <see cref="BufferedRenderOutput.Kind.EndControl"/> brackets, instead of the nearest thing in core channels. See <see cref="IControlOutput"/>.</summary>
    Controls = 2,

    /// <summary>A dialog the story opens is in <see cref="RenderResult.Dialog"/>, over the page, instead of taking the page's place. See <see cref="StoryDialog"/>.</summary>
    Dialogs = 4
  }
}
