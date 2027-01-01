using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(enchant-in: target, changer-or-lambda)[hook]</c>: an
  /// <c>(enchant:)</c> that only reaches the matches inside the hook it's
  /// attached to, and keeps reaching those added to it later.
  /// </summary>
  public class EnchantInMacro : IMacro, ITakesHookNames
  {
    public string Name => "enchant-in";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => EnchantmentMacroSupport.Validate(args, "(enchant-in:)", out var enchantment)
         ?? HarloweValue.OfChanger(Changer.FromPatches(new InnerEnchantmentPatch { Enchantment = enchantment }));
  }

  /// <summary>
  /// <c>(link-style:)</c>, <c>(line-style:)</c> and <c>(char-style:)</c>, which
  /// take a changer or a <c>via</c> lambda: an <c>(enchant-in:)</c> for
  /// <c>?link</c>, <c>?page's lines</c> and <c>?page's chars</c>, as in
  /// <c>ts/macrolib/enchantments.ts</c>.
  /// </summary>
  public class InnerStyleMacro : IMacro
  {
    private readonly HookNameValue _target;

    public InnerStyleMacro(string name, HookNameValue target)
    {
      Name = name;
      _target = target;
    }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => EnchantmentMacroSupport.ValidateStyler(args[0], $"({Name}:)", out var changer, out var lambda, which: "")
         ?? HarloweValue.OfChanger(Changer.FromPatches(new InnerEnchantmentPatch
            { Enchantment = new Enchantment { Target = _target, Changer = changer, Lambda = lambda } }));
  }
}
