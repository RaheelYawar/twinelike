using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(open-url: "…")</c> and <c>(goto-url: "…")</c>: ask the host to open an
  /// address, which it finds in <see cref="RenderResult.Urls"/>. The passage goes
  /// on, as it does in a browser (<c>open-url</c> and <c>goto-url</c> in
  /// <c>ts/macrolib/commands.ts</c>).
  /// </summary>
  public class OpenUrlMacro : IMacro, ICommandCheck
  {
    private readonly bool _leavesStory;

    public OpenUrlMacro(string name, bool leavesStory)
    {
      Name = name;
      _leavesStory = leavesStory;
    }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => args[0].IsError ? args[0]
        : args[0].Kind != HarloweValueKind.String ? HarloweValue.OfError($"({Name}:) requires a String, got {args[0].Kind}")
        : null;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      context.RequestUrl?.Invoke(new UrlRequest(args[0].AsString, _leavesStory));
      return null;
    }
  }

  /// <summary>
  /// <c>(page-url:)</c>: the address of the page the story is on, which here is
  /// whatever the host set as <see cref="StorySession.PageUrl"/>.
  /// </summary>
  public class PageUrlMacro : IMacro
  {
    public string Name => "page-url";
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => HarloweValue.OfString(context.PageUrl?.Invoke() ?? string.Empty);
  }
}
