using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(load-game: "Slot 1")</c>. A navigating side-effect (no Command type): on
  /// success it stages the deserialised timeline on
  /// <see cref="MacroContext.PendingLoad"/>, so the body renderer halts — as for
  /// <c>(goto:)</c> — and the session installs it and shows the loaded passage after
  /// the render. A missing slot is an in-prose error. For a save that can't be
  /// used, a dialog offers to delete it, in 3.3.9's words, and the story goes on
  /// without it. The session records either in <c>LastLoadError</c> for the host.
  ///
  /// <para>A <c>(load-game:)</c> reached while rendering a just-loaded passage is an
  /// error — the infinite-loop guard, matching reference's <c>section.loadedGame</c>
  /// (<c>"I can't use (load-game:) immediately after loading a game."</c>). It catches
  /// a passage that directly reloads itself. The guard clears on a navigation to a new
  /// turn (a host-driven <see cref="StorySession.Goto"/> / link click), so
  /// load→navigate→load is permitted. An in-passage <c>(goto:)</c> is an intra-turn
  /// redirect here (not a fresh passage as in reference) and keeps the guard armed —
  /// a known, deliberate divergence from reference.</para>
  /// </summary>
  public class LoadGameMacro : IMacro, ICommandCheck
  {
    public string Name => "load-game";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    // A slot that doesn't exist is only an error when the command runs.
    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => args[0].Kind == HarloweValueKind.String
        ? null
        : HarloweValue.OfError($"(load-game:) requires a string slot name, got {args[0].Kind}");

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      string slot = args[0].AsString;

      // Loop guard: a (load-game:) while rendering a just-loaded passage would reload
      // forever — error instead, matching reference's loadedGame guard.
      if (context.LoadedGame)
        return HarloweValue.OfError("I can't use (load-game:) immediately after loading a game.");

      if (context.PrepareLoad == null) return null; // no session wired (standalone render)

      var result = context.PrepareLoad(slot);
      if (!result.Ok)
        return result.IsSpoiled ? OfferToDelete(slot, result.Error, context) : HarloweValue.OfError(result.Error);

      context.PendingLoad = result;
      return null;
    }

    private static HarloweValue OfferToDelete(string slot, string reason, MacroContext context)
    {
      var answer = context.Ask(new DialogRequest
      {
        Message = HarloweValue.OfString("Sorry to interrupt... The story tried to load saved data, but there was a problem.\n" + reason
          + "\n\nThat data might have been saved from a different version of this story. Should I delete it?"
          + "\n(Type 'delete' and choose Yes to delete it.)"
          + "\n\nEither way, the story will now continue without loading the data."),
        IsPlainText = true,
        FieldText = string.Empty,
        Buttons = new[] { "Yes", "No" },
        Confirm = 0,
      }, out var refused);
      // Where no dialog can open, the reason is all there is to show.
      if (answer == null) return ReferenceEquals(refused, MacroContext.Waiting) ? refused : HarloweValue.OfError(reason);
      if (answer.Button == 0 && answer.Text == "delete") context.DeleteSave(slot);
      return null;
    }
  }
}
