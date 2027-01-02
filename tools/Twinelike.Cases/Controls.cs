using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Harlowe;
using Harlowe.Runtime;

namespace Twinelike.Cases
{
  /// <summary>
  /// Cases <c>{ source, do: [step, …] }</c>, where a step is <c>click N</c>,
  /// <c>type N text</c>, <c>check N</c>, <c>choose N option</c> or <c>wait ms</c>,
  /// on the page's Nth link, text field, checkbox or dropdown, or <c>button N</c>,
  /// in a dialog. With a dialog open, each is done in it, unless the step starts
  /// with <c>page</c>. Writes the page after each, with its controls and dialog as
  /// <c>record controls</c> writes them.
  /// </summary>
  internal static class Controls
  {
    public static List<List<string>> Play(Json cases)
    {
      var output = new List<List<string>>();
      foreach (var c in cases.Items)
      {
        var story = new HarloweStory { FormatVersion = "3.3.9" };
        story.AddPassage(new HarlowePassage { Name = "test", RawBody = c["source"].Text });
        story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
        story.StartNode = story.GetPassage("test").Pid;
        var session = new StorySession(story, 42) { OutputFeatures = OutputFeatures.LinkLabels | OutputFeatures.Controls | OutputFeatures.Dialogs };
        session.SetFullscreen(FullscreenState.Windowed);
        var host = new Host(session);
        var log = new List<string> { host.Page() };
        foreach (var step in c["do"].Items) log.Add(host.Do(step.Text) ? host.Page() : "(nothing there)");
        output.Add(log);
      }
      return output;
    }

    /// <summary>A host that keeps what the player did to a control when the session returns nothing to draw.</summary>
    private sealed class Host
    {
      private readonly StorySession _session;
      private RenderResult _page;
      private readonly Dictionary<string, string> _used = new Dictionary<string, string>();

      // The dialog the step is done in, or null for the page.
      private StoryDialog _acted;

      public Host(StorySession session)
      {
        _session = session;
        _page = session.Render();
      }

      public bool Do(string step)
      {
        bool onPage = step.StartsWith("page ", StringComparison.Ordinal);
        if (onPage) step = step.Substring(5);
        _acted = onPage ? null : _page.Dialog;
        var words = step.Split(new[] { ' ' }, 3);
        int at = int.Parse(words[1], CultureInfo.InvariantCulture);
        switch (words[0])
        {
          case "wait":
            for (int ms = 0; ms < at; ms++) _page = _session.Tick(1) ?? _page;
            return true;
          case "button":
            if (_acted == null || at >= _acted.Buttons.Count) return false;
            Show(_session.DispatchEvent(_acted.Buttons[at].Id));
            return true;
          case "click":
            var link = At(at, e => e.Kind == BufferedRenderOutput.Kind.Link || e.Kind == BufferedRenderOutput.Kind.BeginLink
              || (e.Kind == BufferedRenderOutput.Kind.BeginInteractive && (e.Region.Kind == InteractionKind.Click || e.Region.IsLink)));
            if (link == null) return false;
            if (link.Region != null && link.Region.Kind != InteractionKind.Click) return true;
            Show(link.Region != null ? _session.DispatchEvent(link.Region.Id) : _session.Goto(link.Target));
            return true;
          case "type":
            var field = Control(at, InputControlKind.TextField, InputControlKind.TextBox);
            // A browser takes the line breaks out before a script sees the text.
            string text = field?.Kind == InputControlKind.TextField ? words[2].Replace("\n", "") : words[2];
            return field != null && Use(field, text, _session.EnterText(field.Id, text));
          case "check":
            var box = Control(at, InputControlKind.Checkbox, InputControlKind.Checkbox);
            return box != null && Use(box, IsChecked(box) ? "" : "x", _session.SetChecked(box.Id, !IsChecked(box)));
          default:
            var menu = Control(at, InputControlKind.Dropdown, InputControlKind.Dropdown);
            return menu != null && Use(menu, words[2], _session.ChooseOption(menu.Id, int.Parse(words[2], CultureInfo.InvariantCulture)));
        }
      }

      private bool Use(InputControl control, string now, RenderResult result)
      {
        if (result == null) _used[control.Id] = now;
        else Show(result);
        return true;
      }

      private void Show(RenderResult page)
      {
        _page = page;
        _used.Clear();
      }

      private BufferedRenderOutput.Entry At(int n, Func<BufferedRenderOutput.Entry, bool> counts)
      {
        foreach (var e in _acted != null ? _acted.Message.Entries : _page.Entries)
          if (counts(e) && n-- == 0) return e;
        // A dialog's own field comes after its message.
        if (_acted?.Field != null)
        {
          var field = new BufferedRenderOutput.Entry { Kind = BufferedRenderOutput.Kind.BeginControl, Control = _acted.Field };
          if (counts(field) && n == 0) return field;
        }
        return null;
      }

      private InputControl Control(int n, InputControlKind kind, InputControlKind orKind)
        => At(n, e => e.Control != null && (e.Control.Kind == kind || e.Control.Kind == orKind))?.Control;

      private bool IsChecked(InputControl control) => _used.TryGetValue(control.Id, out var used) ? used.Length > 0 : control.IsChecked;

      /// <summary>The page as the host shows it, and a note when a page the session draws afresh differs.</summary>
      public string Page()
      {
        string shown = Write(_page);
        if (_used.Count == 0) return shown;
        var held = new Dictionary<string, string>(_used);
        _used.Clear();
        string fresh = Write(_session.DispatchEvent(null));
        foreach (var used in held) _used.Add(used.Key, used.Value);
        return shown == fresh ? shown : shown + "⟦should be " + fresh + "⟧";
      }

      private string Write(RenderResult page)
      {
        string written = Write(page.Entries);
        var dialog = page.Dialog;
        if (dialog == null) return written;
        written += "⟦dialog:" + Write(dialog.Message.Entries);
        if (dialog.Field != null) written += "⟦field:" + (_used.TryGetValue(dialog.Field.Id, out var used) ? used : dialog.Field.Text) + "⟧\n";
        foreach (var button in dialog.Buttons) written += "⟦button:" + button.Label + "⟧";
        return written + "⟧";
      }

      private string Write(List<BufferedRenderOutput.Entry> entries)
      {
        var sb = new StringBuilder();
        var regions = new Stack<bool>();
        foreach (var e in entries)
        {
          switch (e.Kind)
          {
            case BufferedRenderOutput.Kind.Text: sb.Append(e.Content); break;
            case BufferedRenderOutput.Kind.Error: sb.Append("⟦error⟧"); break;
            case BufferedRenderOutput.Kind.BeginLink: sb.Append("⟦link:"); break;
            case BufferedRenderOutput.Kind.EndLink: sb.Append('⟧'); break;
            case BufferedRenderOutput.Kind.Link: sb.Append("⟦link:").Append(e.Content).Append('⟧'); break;
            case BufferedRenderOutput.Kind.BeginInteractive:
              regions.Push(e.Region.IsLink);
              if (e.Region.IsLink) sb.Append("⟦link:");
              break;
            case BufferedRenderOutput.Kind.EndInteractive:
              if (regions.Pop()) sb.Append('⟧');
              break;
            case BufferedRenderOutput.Kind.BeginControl: Write(e.Control, sb); break;
            case BufferedRenderOutput.Kind.EndControl: sb.Append('⟧'); break;
          }
        }
        return sb.ToString();
      }

      private void Write(InputControl control, StringBuilder sb)
      {
        _used.TryGetValue(control.Id, out var used);
        string place = Number(control.MarginLeftPercent) + " " + Number(control.WidthPercent);
        switch (control.Kind)
        {
          case InputControlKind.TextField: sb.Append("⟦input ").Append(place).Append(':').Append(used ?? control.Text); break;
          case InputControlKind.TextBox: sb.Append("⟦box ").Append(place).Append(' ').Append(control.Rows).Append(':').Append(used ?? control.Text); break;
          case InputControlKind.Checkbox: sb.Append(IsChecked(control) ? "⟦check x:" : "⟦check:"); break;
          case InputControlKind.Meter:
            sb.Append("⟦meter ").Append(place).Append(' ').Append(Number(control.FillPercent)).Append(' ')
              .Append(control.Alignment.ToString().ToLowerInvariant()).Append(':');
            break;
          case InputControlKind.Dropdown:
            int chosen = used != null ? int.Parse(used, CultureInfo.InvariantCulture) : control.Selected;
            sb.Append("⟦select:");
            for (int i = 0; i < control.Options.Count; i++)
              sb.Append(i > 0 ? "|" : "").Append(control.Options[i].Length == 0 ? "-" : (i == chosen ? "*" : "") + control.Options[i].Trim());
            break;
        }
      }

      private static string Number(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);
    }
  }
}
