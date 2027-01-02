using System.Collections.Generic;
using Harlowe.Ast.Body;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(append-with:)</c>, <c>(prepend-with:)</c> and <c>(replace-with:)</c>:
  /// add a string's or code hook's markup to the hook they're attached to, or
  /// put it in the hook's place. It runs with the hook's contents, in order, so
  /// it shares their temp variables (<c>ts/macrolib/enchantments.ts</c>).
  /// </summary>
  public class ContentMacro : IMacro
  {
    private readonly RevisionMode _mode;

    public ContentMacro(string name, RevisionMode mode)
    {
      Name = name;
      _mode = mode;
    }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var content = args[0];
      if (content.Kind == HarloweValueKind.CodeHook)
        return Given(content.AsCodeHook.InnerSource, content.AsCodeHook.ChildrenFor(context.Profile));
      if (content.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"({Name}:) requires a String or CodeHook, got {content.Kind}");
      return Given(content.AsString, new CodeHookValue("[" + content.AsString + "]", null).ChildrenFor(context.Profile));
    }

    private HarloweValue Given(string source, List<IBodyNode> children)
      => HarloweValue.OfChanger(Changer.FromPatches(new ContentPatch { Mode = _mode, Source = source, Children = children }));
  }
}
