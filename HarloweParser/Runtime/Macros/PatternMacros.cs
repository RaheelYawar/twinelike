using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// The string pattern macros, which make datatypes that match strings:
  /// <c>(p:)</c> matches its values one after another, <c>(p-either:)</c> any
  /// one of them, <c>(p-opt:)</c> them or nothing, <c>(p-many:)</c> them
  /// repeated, <c>(p-not:)</c> one character that's none of them,
  /// <c>(p-before:)</c> and <c>(p-not-before:)</c> nothing, where they do or
  /// don't come next, <c>(p-start:)</c> and <c>(p-end:)</c> them at the start or
  /// end of the string, and <c>(p-ins:)</c> them in either case. Follows the
  /// 3.3.9 build's <c>macrolib/patterns</c>; what a pattern can hold is checked
  /// in <see cref="PatternDefinition"/>.
  ///
  /// <para>Typed variables in a pattern take the text they matched in
  /// <c>(unpack:)</c> and <c>(move:)</c>, <c>(str-find:)</c> and
  /// <c>(str-replaced:)</c>'s lambda.</para>
  /// </summary>
  public class PatternMacro : IMacro
  {
    private readonly string _name;
    private readonly string _pattern;

    /// <summary>Registers as <paramref name="name"/> the macro whose shortest name is <paramref name="pattern"/>.</summary>
    public PatternMacro(string name, string pattern)
    {
      _name = name;
      _pattern = pattern;
    }

    public string Name => _name;
    public int MinArgs => 1;
    public int MaxArgs => -1;

    /// <summary>Every name of these macros, and the shortest name of the one it is.</summary>
    internal static readonly Dictionary<string, string> Names = MakeNames();

    private static Dictionary<string, string> MakeNames()
    {
      var names = new Dictionary<string, string>
      {
        { "p-optional", "p-opt" }, { "pattern-optional", "p-opt" },
        { "p-insensitive", "p-ins" }, { "pattern-insensitive", "p-ins" }
      };
      foreach (var name in new[] { "p", "p-either", "p-opt", "p-not", "p-not-before", "p-before", "p-start", "p-end", "p-many", "p-ins" })
      {
        names.Add(name, name);
        names.Add("pattern" + name.Substring(1), name);
      }
      return names;
    }

    /// <summary>The same names as <see cref="MacroNames.Normalize"/> leaves them.</summary>
    private static readonly HashSet<string> Normalized = MakeNormalized();

    private static HashSet<string> MakeNormalized()
    {
      var normalized = new HashSet<string>();
      foreach (var name in Names.Keys) normalized.Add(MacroNames.Normalize(name));
      return normalized;
    }

    /// <summary>Whether a normalized name is one of these macros'.</summary>
    internal static bool IsPatternMacro(string normalizedName) => Normalized.Contains(normalizedName);

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      bool isMany = _pattern == "p-many";
      for (int i = 0; i < args.Count; i++)
      {
        var kind = args[i].Kind;
        if (kind == HarloweValueKind.String || kind == HarloweValueKind.Datatype || kind == HarloweValueKind.TypedVar) continue;
        if (isMany && WholeNumbers.IsNonNegative(args[i])) continue;
        return ArrayMacroSupport.WrongValue(_name, i,
          isMany ? "a non-negative whole number, string, datatype or typed variable" : "a string, datatype or typed variable", args[i]);
      }

      HarloweValue error;
      PatternDefinition definition;
      if (isMany) error = MakeMany(args, out definition);
      else
      {
        error = _pattern == "p-not" ? CheckExcluded(args) : null;
        if (error != null) return error;
        bool takesTypedVars = _pattern == "p" || _pattern == "p-start" || _pattern == "p-end" || _pattern == "p-ins";
        error = PatternDefinition.Make(_pattern, args, takesTypedVars, true, out definition);
      }
      return error ?? HarloweValue.OfDatatype(DatatypeValue.OfPattern(definition));
    }

    /// <summary>
    /// The least and most matches come first. One number alone is the least, as
    /// in 3.3.9, whose article says it's an exact count. Typed variables need a
    /// least above 0 that was given.
    /// </summary>
    private static HarloweValue MakeMany(List<HarloweValue> args, out PatternDefinition definition)
    {
      definition = null;
      int numbers = 0;
      while (numbers < 2 && numbers < args.Count && args[numbers].Kind == HarloweValueKind.Number) numbers++;
      int min = numbers > 0 ? Count(args[0]) : 1;
      int max = numbers > 1 ? Count(args[1]) : PatternNode.Unlimited;
      if (max < min || numbers == args.Count)
        return HarloweValue.OfError("The (p-many:) macro needs to be given string patterns, not just min and max numbers.");
      for (int i = numbers; i < args.Count; i++)
        if (args[i].Kind == HarloweValueKind.Number)
          return HarloweValue.OfError($"This (p-many:) macro can only be given a min and max number followed by datatypes or strings, but was also given {args[i].ObjectName}.");
      return PatternDefinition.Make("p-many", args, args.GetRange(numbers, args.Count - numbers), min, max, numbers > 0 && min > 0, true, out definition);
    }

    private static int Count(HarloweValue number)
      => number.AsNumber >= PatternNode.Unlimited ? PatternNode.Unlimited : (int)number.AsNumber;

    /// <summary>
    /// <c>(p-not:)</c> takes only what matches one character. 3.3.9 looks for
    /// the first value that doesn't and asks whether it counts as true, which
    /// an empty string doesn't, so that one is let through with whatever
    /// follows it.
    /// </summary>
    private static HarloweValue CheckExcluded(List<HarloweValue> args)
    {
      for (int i = 0; i < args.Count; i++)
      {
        bool fits = true;
        if (args[i].Kind == HarloweValueKind.String)
        {
          if (args[i].AsString.Length == 0) return null;
          fits = CodePoints.Count(args[i].AsString) == 1;
        }
        else if (args[i].Kind == HarloweValueKind.Datatype)
        {
          var datatype = args[i].AsDatatype;
          fits = !datatype.IsSpread && !datatype.IsPattern && datatype.Name != "str" && datatype.Name != "empty";
        }
        if (!fits) return HarloweValue.OfError("(p-not:) should only be given single characters, or datatypes that match single characters");
      }
      return null;
    }
  }

  /// <summary>
  /// <c>(str-find: Datatype, String)</c>, also <c>(string-find:)</c>: an array of
  /// the parts of the string that match, in order and without overlap. When the
  /// pattern has typed variables, each is a datamap instead, with their names
  /// and <c>match</c> for the whole part. Follows the 3.3.9 build's
  /// <c>macrolib/patterns</c>, which stops at a match that ends where the one
  /// before did: an optional pattern that first matches nothing finds nothing.
  /// </summary>
  public class StrFindMacro : IMacro
  {
    private readonly string _name;

    public StrFindMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Datatype) return ArrayMacroSupport.WrongValue(_name, 0, "a datatype", args[0]);
      if (args[1].Kind != HarloweValueKind.String) return ArrayMacroSupport.WrongValue(_name, 1, "a string", args[1]);
      var notPattern = StringPattern.Make(_name, 0, args[0], true, out var pattern);
      if (notPattern != null) return notPattern;

      var search = pattern.Over(args[1].AsString, context);
      var variables = pattern.TypedVars;
      var found = new List<HarloweValue>();
      int end = 0;
      while (search.Find(0, end) && search.End != end)
      {
        end = search.End;
        if (found.Count >= ArrayMacroSupport.MaxLength)
          return HarloweValue.OfError($"({_name}:) can't make an array of more than {ArrayMacroSupport.MaxLength} values.");
        var match = HarloweValue.OfString(search.Match);
        if (variables.Count == 0)
        {
          found.Add(match);
          continue;
        }
        var map = new Dictionary<DataName, HarloweValue>();
        for (int i = 0; i < variables.Count; i++)
        {
          if (variables[i].Name == "match")
            return HarloweValue.OfError($"There was a typed temp variable named _match in the pattern given to ({_name}:)");
          map[variables[i].Name] = HarloweValue.OfString(search.Capture(i));
        }
        map["match"] = match;
        found.Add(HarloweValue.OfDatamap(map));
      }
      return search.Stopped(_name) ?? HarloweValue.OfArray(found);
    }
  }
}
