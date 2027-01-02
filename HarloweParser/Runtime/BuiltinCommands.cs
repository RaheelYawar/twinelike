using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>How a built-in macro treats a changer written just before it, as measured on 3.3.9.</summary>
  internal enum CommandRole
  {
    /// <summary>Not a command: it has a value, which can't take a changer.</summary>
    None,

    /// <summary>The changer applies to what the command prints.</summary>
    Takes,

    /// <summary>The changer applies to an input control, which is made and sets its variable even when the changer hides it. See <see cref="IControlMacro"/>.</summary>
    Controls,

    /// <summary>The changer's styles apply to the message of the dialog the command opens, and the rest of it to the command.</summary>
    Opens,

    /// <summary>The changer applies to the hooks the command reveals.</summary>
    Reveals,

    /// <summary>A command that changes passage, or <c>(animate:)</c> and two that show nothing. It takes the changer's transitions and ignores the rest, even an <c>(if: false)</c>.</summary>
    Moves,

    /// <summary>A command that can't have changers attached.</summary>
    Refuses,

    /// <summary>An assignment or <c>(assert:)</c>, which runs when it's evaluated and can't be stored or take a changer.</summary>
    Operation,
  }

  /// <summary>
  /// The built-in macros reference defines with <c>addCommand</c>. In an
  /// expression they make a <see cref="CommandValue"/> instead of running, so
  /// <c>(set: $c to (go-to: "x"))</c> stores the navigation for later.
  /// </summary>
  internal static class BuiltinCommands
  {
    private sealed class Entry
    {
      public string Name;
      public CommandRole Role;
    }

    private static readonly Dictionary<string, Entry> Table = BuildTable();

    private static Dictionary<string, Entry> BuildTable()
    {
      var table = new Dictionary<string, Entry>();
      Add(table, CommandRole.Takes, "print", "display", "link-undo", "verbatim-print", "verbatim-source", "link-show", "undo", "link-storylet");
      Alias(table, "v6m-print", "verbatim-print");
      Alias(table, "v6m-source", "verbatim-source");
      Add(table, CommandRole.Controls, "cycling-link", "seq-link", "input", "force-input", "input-box", "force-input-box",
        "dropdown", "checkbox", "meter", "link-fullscreen", "checkbox-fullscreen");
      Alias(table, "sequence-link", "seq-link");
      Add(table, CommandRole.Opens, "dialog");
      Alias(table, "alert", "dialog");
      Add(table, CommandRole.Reveals, "show", "rerun");
      Add(table, CommandRole.Moves, "go-to", "redirect", "click-goto", "click-undo",
        "mouseover-goto", "mouseover-undo", "mouseout-goto", "mouseout-undo", "doubleclick-goto", "doubleclick-undo",
        "animate", "assert-exists", "ignore");
      Add(table, CommandRole.Refuses, "load-game", "change", "enchant", "hide", "stop", "seed", "forget-undos", "forget-visits", "mock-visits", "mock-turns", "restart",
        "open-url", "goto-url", "debug", "scroll");
      Alias(table, "reload", "restart");
      Add(table, CommandRole.Operation, "set", "put", "move", "unpack", "assert");
      return table;
    }

    private static void Add(Dictionary<string, Entry> table, CommandRole role, params string[] names)
    {
      for (int i = 0; i < names.Length; i++)
        table[MacroNames.Normalize(names[i])] = new Entry { Name = names[i], Role = role };
    }

    /// <summary>Another name for a command, which reference prints under the main one: <c>addCommand</c>'s <c>firstName</c>.</summary>
    private static void Alias(Dictionary<string, Entry> table, string alias, string name)
      => table[MacroNames.Normalize(alias)] = table[MacroNames.Normalize(name)];

    internal static CommandRole RoleOf(string macroName)
      => Table.TryGetValue(MacroNames.Normalize(macroName), out var entry) ? entry.Role : CommandRole.None;

    /// <summary>True for a command, which an assignment such as <c>(set:)</c> isn't.</summary>
    internal static bool IsCommand(string macroName)
    {
      var role = RoleOf(macroName);
      return role != CommandRole.None && role != CommandRole.Operation;
    }

    /// <summary>The spelling reference's messages use, whichever one the author wrote.</summary>
    internal static string CanonicalName(string macroName)
      => Table.TryGetValue(MacroNames.Normalize(macroName), out var entry) ? entry.Name : macroName;
  }

  /// <summary>
  /// A macro that takes hook names. Reference treats a hook name as unstorable,
  /// so its <c>Any</c> signature refuses one everywhere else.
  /// </summary>
  internal interface ITakesHookNames
  {
  }

  /// <summary>
  /// A built-in command's own checks, which reference runs when the command is
  /// made. A command that's hidden by a changer or only stored still reports them.
  /// </summary>
  internal interface ICommandCheck
  {
    /// <summary>The error, or null when the call is valid. The argument count and argument errors have already been checked.</summary>
    HarloweValue Check(List<HarloweValue> args, MacroContext context);
  }
}
