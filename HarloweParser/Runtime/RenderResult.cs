using System;
using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// The output produced by <see cref="StorySession.Render"/> or
  /// <see cref="StorySession.Goto"/>. Carries the name of the passage that was
  /// rendered and the structured output from the body renderer.
  ///
  /// <para>
  /// <see cref="Text"/> is a convenience accessor for engines that only need
  /// the prose string. Engines that need structured rendering — separate link
  /// buttons, inline error styling, raw HTML pass-through — should walk
  /// <see cref="Entries"/> instead.
  /// </para>
  /// </summary>
  public class RenderResult
  {
    /// <summary>The passage that was rendered to produce this result.</summary>
    public string PassageName;

    /// <summary>
    /// False when the result renders a passage from its start: from
    /// <see cref="StorySession.Render"/>, <see cref="StorySession.Goto"/>, or a
    /// <see cref="StorySession.DispatchEvent"/>, <see cref="StorySession.Tick(double, bool)"/>
    /// or use of a control that went to a passage, undid a turn or loaded a game. True when it's the
    /// page already shown, changed or not, including a refused
    /// <see cref="StorySession.Goto"/>. <see cref="PassageName"/> can't tell
    /// these apart, since a navigation can land on the passage already shown.
    /// </summary>
    public bool InPlace;

    /// <summary>
    /// True when <c>(restart:)</c> or <see cref="StorySession.Restart"/> started
    /// the story over on the way to this page, so a game can put what it keeps
    /// beside the story back too.
    /// </summary>
    public bool Restarted;

    /// <summary>
    /// The addresses <c>(open-url:)</c> and <c>(goto-url:)</c> asked to open
    /// since the last result, in order, for the host to open as it sees fit.
    /// Never null, and usually empty. See <see cref="UrlRequest"/> about
    /// stories you don't trust. Showing a passage again, after an undo or a
    /// load, asks again, as in Harlowe.
    /// </summary>
    public IReadOnlyList<UrlRequest> Urls = Array.Empty<UrlRequest>();

    /// <summary>
    /// True when the player used a <c>(link-fullscreen:)</c> or
    /// <c>(checkbox-fullscreen:)</c>, which ask the host to fill the screen, or
    /// to go back to a window when it does already. Once it has, call
    /// <see cref="StorySession.SetFullscreen"/>.
    /// </summary>
    public bool TogglesFullscreen;

    /// <summary>
    /// What <c>(scroll:)</c>s asked to scroll to since the last result, in order.
    /// Never null, and usually empty. Showing a passage again asks again.
    /// </summary>
    public IReadOnlyList<ScrollRequest> Scrolls = Array.Empty<ScrollRequest>();

    /// <summary>
    /// The dialog that's open over this page, which has to be answered before
    /// the story goes on, or null. Only set when the session's
    /// <see cref="StorySession.OutputFeatures"/> include
    /// <see cref="OutputFeatures.Dialogs"/>. Without it, this result is the
    /// dialog itself, as a page of text and click regions.
    /// </summary>
    public StoryDialog Dialog;

    /// <summary>
    /// How the page shown until now leaves, when a command in it changed passage:
    /// a <c>(goto:)</c>, <c>(undo:)</c> or <c>(load-game:)</c>, or a click or hover
    /// one such as <c>(click-goto:)</c>, with the <c>(transition-depart:)</c> and
    /// <c>(transition-time:)</c> attached to it, or Harlowe's instant.
    ///
    /// <para>Null when <see cref="InPlace"/> is true, and when the host or a link
    /// moved the story: on a <see cref="StorySession.Goto"/>, on a
    /// <see cref="StorySession.Render"/>, whether it's the first or follows an
    /// undo, a redo or the host's own load, and on a click on a
    /// <c>(link-undo:)</c>. A link's own layers say how the
    /// page leaves then: see <see cref="StyleSpec.PassageLink"/>.</para>
    /// </summary>
    public PassageTransition Depart;

    /// <summary>
    /// How this page arrives, when a command changed passage, or null, as for
    /// <see cref="Depart"/>. It can be set when <see cref="Depart"/> is null: when
    /// the host or a link leads to a passage that goes straight on to another, the
    /// last passage arrives as the last command says.
    /// </summary>
    public PassageTransition Arrive;

    /// <summary>
    /// Concatenated prose: all <c>Text</c> and <c>Html</c> fragments joined in
    /// source order. Links and errors are not included here; inspect
    /// <see cref="Entries"/> to find them.
    /// </summary>
    public string Text;

    /// <summary>
    /// Ordered log of every render event emitted during this passage render:
    /// prose text, HTML pass-through, navigation links, and in-prose errors.
    /// Walk this list for structured rendering. Holds only core
    /// <see cref="IRenderOutput"/> channels unless the session's
    /// <see cref="StorySession.OutputFeatures"/> asks for more.
    /// </summary>
    public List<BufferedRenderOutput.Entry> Entries;

    /// <summary>The entries with the page's controls in them, when <see cref="Entries"/> has lowered them. Null otherwise.</summary>
    internal List<BufferedRenderOutput.Entry> WithControls;

    /// <summary>
    /// Replay <see cref="Entries"/>, including any edits the host made to the
    /// list, through <paramref name="output"/>. An output implementing
    /// <see cref="ILinkLabelOutput"/> receives structured link labels as
    /// brackets whatever the session's <see cref="StorySession.OutputFeatures"/>;
    /// any other output receives them as flat links. An unmatched link or control
    /// bracket in a hand-built list is repaired, so a label is never lost. Null-safe on
    /// <paramref name="output"/> and <see cref="Entries"/>.
    ///
    /// <para>An output implementing <see cref="IControlOutput"/> receives the
    /// page's controls too. On a page that has any, edits to
    /// <see cref="Entries"/> reach such an output only when the session's
    /// <see cref="StorySession.OutputFeatures"/> include
    /// <see cref="OutputFeatures.Controls"/>.</para>
    /// </summary>
    public void ReplayTo(IRenderOutput output)
    {
      if (output == null || Entries == null) return;
      var entries = WithControls != null && output is IControlOutput ? WithControls : Entries;
      var sink = new OutputFeatureAdapter(output);
      int openLinks = 0, openControls = 0;
      for (int i = 0; i < entries.Count; i++)
      {
        var entry = entries[i];
        if (entry.Kind == BufferedRenderOutput.Kind.BeginLink)
        {
          openLinks++;
        }
        else if (entry.Kind == BufferedRenderOutput.Kind.EndLink)
        {
          if (openLinks == 0) continue;
          openLinks--;
        }
        else if (entry.Kind == BufferedRenderOutput.Kind.BeginControl)
        {
          openControls++;
        }
        else if (entry.Kind == BufferedRenderOutput.Kind.EndControl)
        {
          if (openControls == 0) continue;
          openControls--;
        }
        entry.ReplayTo(sink);
      }
      for (; openControls > 0; openControls--) sink.EndControl();
      for (; openLinks > 0; openLinks--) sink.EndLink();
    }
  }
}
