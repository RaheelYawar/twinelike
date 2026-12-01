using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(source: Any) -> String</c>: the Harlowe source that makes the value,
  /// as 3.3.9 writes it (see <see cref="DisplaySource"/>), so
  /// <c>(source: (a: 1, "b"))</c> is <c>(a:1,"b")</c>. Hook names and typed
  /// variables are refused with the other macros that take <c>Any</c>.
  /// </summary>
  public class SourceMacro : IMacro
  {
    public string Name => "source";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => DisplaySource.Of(args[0], Name, context);
  }

  /// <summary>
  /// <c>(verbatim:) -> Changer</c>, also <c>(v6m:)</c>: the hook shows its
  /// source as plain text instead of rendering it, and a command shows what it
  /// would print, as reference's <c>d.verbatim = true</c> does in
  /// <c>ts/macrolib/stylechangers.ts</c>. The text isn't printed output, so
  /// <c>(verbatim:) + (collapse:)[a   b]</c> collapses, as in 3.3.9. Inside
  /// <c>{…}</c>, where 3.3.9 throws, it collapses too.
  /// </summary>
  public class VerbatimMacro : IMacro
  {
    private readonly string _name;

    public VerbatimMacro(string name)
    {
      _name = name;
    }

    public string Name => _name;
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => HarloweValue.OfChanger(Changer.FromPatches(new VerbatimPatch()));
  }

  /// <summary>
  /// <c>(collapse:) -> Changer</c>: the hook's whitespace collapses as inside
  /// <c>{…}</c>, which reference's <c>collapse()</c> treats alike, and output
  /// printed inside keeps its own. Attached to a command, the command's printed
  /// text collapses too. Given to <c>(enchant:)</c> or <c>(change:)</c> it does
  /// nothing yet, where reference collapses the target.
  /// </summary>
  public class CollapseMacro : IMacro
  {
    public string Name => "collapse";
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => HarloweValue.OfChanger(Changer.FromPatches(new CollapsePatch()));
  }

  /// <summary>
  /// <c>(verbatim-print: Any) -> Command</c>, also <c>(v6m-print:)</c>: prints
  /// the text <c>(print:)</c> would render (see <see cref="PrintedText"/>) as it
  /// is, so <c>(v6m-print: "''a''")</c> shows the quotes. A command, so it can be
  /// stored and printed later and takes attached changers.
  /// </summary>
  public class VerbatimPrintMacro : IMacro
  {
    private readonly string _name;

    public VerbatimPrintMacro(string name)
    {
      _name = name;
    }

    public string Name => _name;
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var text = PrintedText.Of(args[0], _name, context);
      return text.IsError ? text : HarloweValue.OfLiteralText(text.AsString);
    }
  }

  /// <summary>
  /// <c>(verbatim-source: Any) -> Command</c>, also <c>(v6m-source:)</c>: prints
  /// the value's source (see <see cref="DisplaySource"/>) as it is, which
  /// <c>(print: (source: …))</c> can't, since printing renders the source as
  /// markup. Reference's <c>printBuiltinValue(toSource(val))</c>.
  /// </summary>
  public class VerbatimSourceMacro : IMacro
  {
    private readonly string _name;

    public VerbatimSourceMacro(string name)
    {
      _name = name;
    }

    public string Name => _name;
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var source = DisplaySource.Of(args[0], _name, context);
      return source.IsError ? source : HarloweValue.OfLiteralText(source.AsString);
    }
  }
}
