using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// What one of the string pattern macros, <c>(p:)</c>, <c>(p-either:)</c> and
  /// the rest, was given: the half of a pattern <see cref="DatatypeValue"/> that
  /// a plain datatype doesn't have. Follows the pattern constructor in the 3.3.9
  /// build's <c>macrolib/patterns</c> (<c>ts/datatypes/pattern.ts</c> in 4.0),
  /// which joins its arguments into a regular expression. Here they become a
  /// <see cref="PatternProgram"/> instead.
  /// </summary>
  internal sealed class PatternDefinition
  {
    /// <summary>
    /// The most parts and characters a pattern can have, patterns inside it
    /// included. A pattern put into another twice over doubles, so a loop could
    /// otherwise make one too large to hold.
    /// </summary>
    internal const int MaxSize = 20000;

    /// <summary>How many patterns deep a pattern can be.</summary>
    internal const int MaxDepth = 100;

    /// <summary>The macro's shortest name, like <c>p-many</c>.</summary>
    internal readonly string Macro;

    /// <summary>The values the macro was given, for the source form.</summary>
    private readonly List<HarloweValue> _arguments;

    /// <summary>The ones that are matched: all but the numbers of a <c>(p-many:)</c>.</summary>
    private readonly List<HarloweValue> _parts;

    private readonly int _min;
    private readonly int _max;
    private readonly int _size;
    private readonly int _depth;

    private PatternProgram _program;
    private PatternProgram _spreadProgram;

    private PatternDefinition(string macro, List<HarloweValue> arguments, List<HarloweValue> parts, int min, int max, int size, int depth)
    {
      Macro = macro;
      _arguments = arguments;
      _parts = parts;
      _min = min;
      _max = max;
      _size = size;
      _depth = depth;
    }

    private bool IsInsensitive => Macro == "p-ins";

    /// <summary>
    /// Makes a pattern, or returns the error and sets nothing. The checks and
    /// their order are 3.3.9's. <paramref name="typedVars"/> is false for a
    /// macro whose pattern can't hold typed variables, and
    /// <paramref name="storyVars"/> for one that takes only temporary ones.
    /// </summary>
    internal static HarloweValue Make(string macro, List<HarloweValue> arguments, bool typedVars, bool storyVars, out PatternDefinition definition)
      => Make(macro, arguments, arguments, 0, 0, typedVars, storyVars, out definition);

    internal static HarloweValue Make(string macro, List<HarloweValue> arguments, List<HarloweValue> parts, int min, int max,
        bool typedVars, bool storyVars, out PatternDefinition definition)
    {
      definition = null;
      long size = 1;
      int depth = 0;
      HashSet<string> names = null;
      for (int i = 0; i < parts.Count; i++)
      {
        var part = parts[i];
        // A typed variable's type is checked as if it stood there itself.
        while (part.Kind == HarloweValueKind.TypedVar)
        {
          var typed = part.AsTypedVar;
          if (!typedVars)
            return HarloweValue.OfError($"Optional string patterns, like ({macro}:){(macro == "p-many" ? " with a minimum of 0 matches" : string.Empty)}, can't have typed variables inside them.");
          if (!storyVars && !typed.IsTemporary) return OnlyTemporary(macro);
          if (names == null) names = new HashSet<string>(StringComparer.Ordinal);
          if (!names.Add(typed.Name))
            return HarloweValue.OfError($"There's already a typed temp variable named _{typed.Name} inside this ({macro}:) call.");
          part = typed.Datatype;
        }
        if (part.Kind == HarloweValueKind.String)
        {
          size += part.AsString.Length + 1;
          continue;
        }
        if (part.Kind != HarloweValueKind.Datatype)
          return HarloweValue.OfError($"The ({macro}:) macro must only be given strings and string-related datatypes, not {part.ObjectName}.");

        var datatype = part.AsDatatype;
        var inner = datatype.Pattern;
        if (inner == null)
        {
          size++;
          if (PatternCharacters.IsPatternDatatype(datatype.BaseName)) continue;
          switch (datatype.BaseName)
          {
            case "even": case "odd": case "int": case "num":
              return HarloweValue.OfError($"Please use string datatypes like 'digit' in ({macro}:) instead of number datatypes.");
          }
          return NotStringRelated(macro, part);
        }
        if (!typedVars || !storyVars)
        {
          var captured = inner.TypedVars();
          if (!typedVars && captured.Count > 0)
            return HarloweValue.OfError($"({macro}:) can't have typed variables inside its pattern.");
          for (int v = 0; v < captured.Count; v++)
            if (!storyVars && !captured[v].IsTemporary) return OnlyTemporary(macro);
        }
        // 3.3.9 tells a pattern by its regular expression, and (p:"") has none.
        if (inner.IsNothing) return NotStringRelated(macro, part);
        size += inner._size;
        depth = Math.Max(depth, inner._depth + 1);
      }
      if (size > MaxSize || depth > MaxDepth)
        return HarloweValue.OfError($"({macro}:) can't make a pattern this large.");
      definition = new PatternDefinition(macro, arguments, parts, min, max, (int)size, depth);
      return null;
    }

    private static HarloweValue OnlyTemporary(string macro)
      => HarloweValue.OfError($"Only typed temp variables can be used in patterns given to ({macro}:)");

    private static HarloweValue NotStringRelated(string macro, HarloweValue part)
      => HarloweValue.OfError($"The ({macro}:) macro must only be given string-related datatypes, not {part.ObjectName}.");

    /// <summary>Whether this pattern was given only empty strings, which 3.3.9 then doesn't take for a pattern.</summary>
    internal bool IsNothing
    {
      get
      {
        if (Macro != "p" && Macro != "p-ins") return false;
        for (int i = 0; i < _parts.Count; i++)
          if (_parts[i].Kind != HarloweValueKind.String || _parts[i].AsString.Length > 0) return false;
        return true;
      }
    }

    /// <summary>
    /// The typed variables in this pattern and the patterns inside it, each
    /// before those in its own type, the order of the captures. One inside a
    /// <c>(p-ins:)</c> gets a type that ignores case too, and a spread one a
    /// type that takes the whole run it captured.
    /// </summary>
    internal List<TypedVarValue> TypedVars()
    {
      var found = new List<TypedVarValue>();
      CollectTypedVars(found, false);
      return found;
    }

    private void CollectTypedVars(List<TypedVarValue> into, bool insensitive)
    {
      insensitive |= IsInsensitive;
      for (int i = 0; i < _parts.Count; i++)
      {
        var part = _parts[i];
        while (part.Kind == HarloweValueKind.TypedVar)
        {
          var typed = part.AsTypedVar;
          into.Add(new TypedVarValue(CapturedType(typed, insensitive), typed.Name, typed.IsTemporary, false));
          part = typed.Datatype;
        }
        if (part.Kind == HarloweValueKind.Datatype) part.AsDatatype.Pattern?.CollectTypedVars(into, insensitive);
      }
    }

    private static HarloweValue CapturedType(TypedVarValue typed, bool insensitive)
    {
      var type = typed.DatatypeProperty;
      if (type.Kind != HarloweValueKind.Datatype) return type;
      bool isPlainSpread = type.AsDatatype.IsSpread && type.AsDatatype.Pattern == null;
      if (!insensitive && !isPlainSpread) return type;
      var error = Make(insensitive ? "p-ins" : "p", new List<HarloweValue> { type }, true, true, out var wrapped);
      return error == null ? HarloweValue.OfDatatype(DatatypeValue.OfPattern(wrapped)) : type;
    }

    /// <summary>The source form, like <c>(p-many:1,3,digit)</c>, or null when something in it has none.</summary>
    internal string ToSource(int depth)
    {
      var sb = new StringBuilder("(").Append(Macro).Append(':');
      for (int i = 0; i < _arguments.Count; i++)
      {
        string argument = _arguments[i].ToSource(depth + 1);
        if (argument == null) return null;
        if (i > 0) sb.Append(',');
        sb.Append(argument);
      }
      return sb.Append(')').ToString();
    }

    /// <summary>The program that finds this pattern, or for a spread pattern, any number of them in a row.</summary>
    internal PatternProgram Program(bool spread)
    {
      // Two threads could each build one, and either would do.
      if (spread) return _spreadProgram ?? (_spreadProgram = new PatternProgram(PatternNode.Repeat(Node(), 0, PatternNode.Unlimited)));
      return _program ?? (_program = new PatternProgram(Node()));
    }

    /// <summary>This pattern as a tree, its captures numbered in <see cref="TypedVars"/>' order.</summary>
    internal PatternNode Node()
    {
      int captures = 0;
      return Node(false, ref captures);
    }

    private PatternNode Node(bool insensitive, ref int captures)
    {
      insensitive |= IsInsensitive;
      if (Macro == "p-not") return PatternNode.OfSet(Excluded(insensitive));

      var nodes = new List<PatternNode>(_parts.Count);
      for (int i = 0; i < _parts.Count; i++) nodes.Add(PartNode(_parts[i], insensitive, ref captures));
      switch (Macro)
      {
        case "p-either": return PatternNode.Either(nodes);
        case "p-opt": return PatternNode.Repeat(PatternNode.Sequence(nodes), 0, 1);
        case "p-many": return PatternNode.Repeat(PatternNode.Sequence(nodes), _min, _max);
        case "p-before": return PatternNode.Ahead(PatternNode.Sequence(nodes), false);
        case "p-not-before": return PatternNode.Ahead(PatternNode.Sequence(nodes), true);
        case "p-start": nodes.Insert(0, PatternNode.Start); break;
        case "p-end": nodes.Add(PatternNode.End); break;
      }
      return PatternNode.Sequence(nodes);
    }

    private static PatternNode PartNode(HarloweValue part, bool insensitive, ref int captures)
    {
      if (part.Kind == HarloweValueKind.TypedVar)
      {
        var typed = part.AsTypedVar;
        int capture = captures++;
        return PatternNode.Capture(PartNode(typed.DatatypeProperty, insensitive, ref captures), capture);
      }
      if (part.Kind == HarloweValueKind.String) return PatternNode.OfText(part.AsString, insensitive);

      var datatype = part.AsDatatype;
      PatternNode node;
      if (datatype.Pattern != null) node = datatype.Pattern.Node(insensitive, ref captures);
      // `str` takes as little as it can, and its spread form is the same.
      else if (datatype.BaseName == "str") return PatternNode.AnyText;
      else if (datatype.BaseName == "linebreak") node = PatternNode.LineBreak;
      else node = PatternNode.OfSet(new PatternCharacters(PatternCharacters.Of(datatype.BaseName, insensitive), string.Empty, false));
      return datatype.IsSpread ? PatternNode.Repeat(node, 0, PatternNode.Unlimited) : node;
    }

    /// <summary>
    /// What a <c>(p-not:)</c> leaves out. <c>linebreak</c> isn't one character
    /// class in a regular expression, and 3.3.9 puts its whole text in the
    /// brackets, so <c>(p-not: linebreak)</c> also leaves out the characters
    /// <c>( ? : | )</c>.
    /// </summary>
    private PatternCharacters Excluded(bool insensitive)
    {
      var classes = PatternClasses.None;
      var characters = new StringBuilder();
      for (int i = 0; i < _parts.Count; i++)
      {
        var part = _parts[i];
        if (part.Kind == HarloweValueKind.String)
        {
          string text = part.AsString;
          for (int c = 0; c < text.Length; c++)
          {
            if (insensitive && PatternCharacters.HasCase(text[c]))
              characters.Append(char.ToUpperInvariant(text[c])).Append(char.ToLowerInvariant(text[c]));
            else characters.Append(text[c]);
          }
        }
        else if (part.AsDatatype.BaseName == "linebreak") characters.Append("\r\n(?:|)");
        else classes |= PatternCharacters.Of(part.AsDatatype.BaseName, insensitive);
      }
      return new PatternCharacters(classes, characters.ToString(), true);
    }
  }

  /// <summary>The kinds of character a pattern can ask for.</summary>
  [Flags]
  internal enum PatternClasses
  {
    None = 0,
    Alnum = 1,
    Whitespace = 2,
    Uppercase = 4,
    Lowercase = 8,
    AnyCase = 16,
    Digit = 32,

    /// <summary>A regular expression's <c>.</c>: anything but CR, LF, U+2028 and U+2029.</summary>
    InLine = 64
  }

  /// <summary>
  /// A set of characters, matched one UTF-16 code unit at a time, as reference's
  /// regular expressions are, which have no <c>u</c> flag: an emoji is two.
  /// </summary>
  internal sealed class PatternCharacters
  {
    private readonly PatternClasses _classes;
    private readonly string _characters;
    private readonly bool _isNegative;

    internal PatternCharacters(PatternClasses classes, string characters, bool isNegative)
    {
      _classes = classes;
      _characters = characters;
      _isNegative = isNegative;
    }

    internal bool Contains(char c) => (_characters.IndexOf(c) >= 0 || IsOfClass(c)) != _isNegative;

    private bool IsOfClass(char c)
    {
      if (_classes == PatternClasses.None) return false;
      return (_classes & PatternClasses.Alnum) != 0 && CodePoints.IsRealLetter(c)
        || (_classes & PatternClasses.Whitespace) != 0 && CodePoints.IsRealWhitespace(c)
        || (_classes & PatternClasses.Uppercase) != 0 && c != char.ToLowerInvariant(c)
        || (_classes & PatternClasses.Lowercase) != 0 && c != char.ToUpperInvariant(c)
        || (_classes & PatternClasses.AnyCase) != 0 && CodePoints.IsCased(c)
        || (_classes & PatternClasses.Digit) != 0 && c >= '0' && c <= '9'
        || (_classes & PatternClasses.InLine) != 0 && c != '\n' && c != '\r' && c != (char)0x2028 && c != (char)0x2029;
    }

    /// <summary>Whether <paramref name="c"/> is an upper- or lowercase letter, which ignoring case makes both of.</summary>
    internal static bool HasCase(char c) => c != char.ToLowerInvariant(c) || c != char.ToUpperInvariant(c);

    /// <summary>Whether a plain datatype can be in a pattern.</summary>
    internal static bool IsPatternDatatype(string name) => name == "str" || name == "linebreak" || Of(name, false) != PatternClasses.None;

    internal static PatternClasses Of(string datatype, bool insensitive)
    {
      switch (datatype)
      {
        case "alnum": return PatternClasses.Alnum;
        case "whitespace": return PatternClasses.Whitespace;
        case "uppercase": return insensitive ? PatternClasses.AnyCase : PatternClasses.Uppercase;
        case "lowercase": return insensitive ? PatternClasses.AnyCase : PatternClasses.Lowercase;
        case "anycase": return PatternClasses.AnyCase;
        case "digit": return PatternClasses.Digit;
      }
      return PatternClasses.None;
    }
  }
}
