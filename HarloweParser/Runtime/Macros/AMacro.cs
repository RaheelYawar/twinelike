using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(a: 1, 2, 3)</c>. Constructs an array from its arguments. Empty
  /// argument list produces an empty array. Registered as <c>(a:)</c> and
  /// <c>(array:)</c>, reference's two names for it.
  /// </summary>
  public class AMacro : IMacro
  {
    private readonly string _name;

    public AMacro() : this("a") { }

    public AMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var items = new List<HarloweValue>(args.Count);
      for (int i = 0; i < args.Count; i++)
      {
        if (args[i].IsError) return args[i];
        items.Add(args[i]);
      }
      return HarloweValue.OfArray(items);
    }
  }
}
