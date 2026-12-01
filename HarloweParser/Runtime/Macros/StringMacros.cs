using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// What <c>(split:)</c>, <c>(trimmed:)</c> and <c>(str-replaced:)</c> match.
  /// Reference builds a pattern from a string or a datatype (the pattern
  /// constructor in the 3.3.9 build's <c>macrolib/patterns</c>, and reference's
  /// <c>ts/macrolib/patterns.ts</c>): a string becomes a literal with every
  /// regular-expression character escaped, so the match is exact and
  /// case-sensitive, which is what ordinal comparison does here. A datatype
  /// becomes a character class, which needs the Pattern value type this
  /// library doesn't have yet, so it's an in-prose error for now.
  /// </summary>
  internal static class StringPatterns
  {
    /// <summary>
    /// The pattern a pattern argument makes. Returns null and sets
    /// <paramref name="pattern"/>, or returns the error: for a datatype, that it
    /// isn't supported yet, and for anything else, the type error.
    /// </summary>
    internal static HarloweValue Make(string macro, int index, HarloweValue argument, out StringPattern pattern)
    {
      pattern = null;
      if (argument.Kind == HarloweValueKind.String)
      {
        pattern = new StringPattern(argument.AsString);
        return null;
      }
      if (argument.Kind == HarloweValueKind.Datatype)
        return HarloweValue.OfError($"({macro}:) can't use datatype patterns yet; give it a string.");
      return ArrayMacroSupport.WrongValue(macro, index, "a string or datatype", argument);
    }

    /// <summary>
    /// The whitespace JavaScript's <c>String.prototype.trim</c> removes, spelled
    /// out rather than read from .NET's Unicode tables, which some runtimes date
    /// from before U+180E stopped being a space: tab, vertical tab, form feed,
    /// U+FEFF, the line terminators LF, CR, U+2028 and U+2029, and the space
    /// separators U+0020, U+00A0, U+1680, U+2000 to U+200A, U+202F, U+205F and
    /// U+3000. Unlike .NET's <c>char.IsWhiteSpace</c>, it includes U+FEFF and
    /// leaves U+0085.
    /// </summary>
    internal static bool IsJavaScriptWhitespace(char c)
    {
      switch (c)
      {
        case '\t': case '\v': case '\f': case (char)0xFEFF:
        case '\n': case '\r': case (char)0x2028: case (char)0x2029:
        case ' ': case (char)0x00A0: case (char)0x1680:
        case (char)0x202F: case (char)0x205F: case (char)0x3000:
          return true;
      }
      return c >= (char)0x2000 && c <= (char)0x200A;
    }

    /// <summary>JavaScript's <c>trim()</c>.</summary>
    internal static string JavaScriptTrim(string text)
    {
      int start = 0;
      int end = text.Length;
      while (start < end && IsJavaScriptWhitespace(text[start])) start++;
      while (end > start && IsJavaScriptWhitespace(text[end - 1])) end--;
      return text.Substring(start, end - start);
    }
  }

  /// <summary>
  /// A pattern for <c>(split:)</c>, <c>(trimmed:)</c> and <c>(str-replaced:)</c>,
  /// holding the operations they perform, so the Pattern type can join it
  /// without changing them. For now it's a string, matched exactly in UTF-16
  /// code units, as reference's escaped regular expression is.
  /// </summary>
  internal sealed class StringPattern
  {
    private readonly string _literal;

    internal StringPattern(string literal) { _literal = literal; }

    /// <summary>True when the pattern matches nothing, which these macros treat as no pattern at all.</summary>
    internal bool IsEmpty => _literal.Length == 0;

    /// <summary>The first match in <paramref name="text"/> at or after <paramref name="start"/>, or -1, with its length.</summary>
    internal int Find(string text, int start, out int length)
    {
      length = _literal.Length;
      return text.IndexOf(_literal, start, StringComparison.Ordinal);
    }

    /// <summary>
    /// <paramref name="text"/> without repeats of the pattern at either end,
    /// the leading ones first, reference's global replace of
    /// <c>^(p)*|(p)*$</c>.
    /// </summary>
    internal string Trim(string text)
    {
      int length = _literal.Length;
      if (length == 0) return text;
      int start = 0;
      while (start + length <= text.Length && string.CompareOrdinal(text, start, _literal, 0, length) == 0)
        start += length;
      int end = text.Length;
      while (end - length >= start && string.CompareOrdinal(text, end - length, _literal, 0, length) == 0)
        end -= length;
      return text.Substring(start, end - start);
    }
  }

  /// <summary>
  /// <c>(joined: ...String)</c>: the first string placed between the rest, so
  /// <c>(joined: ", ", "a", "b")</c> is <c>"a, b"</c> and the joiner alone gives
  /// <c>""</c>. Typed <c>[rest(String)]</c> in the 3.3.9 build's
  /// <c>macrolib/values</c>, so it needs at least the joiner. The result's
  /// length, which a long joiner can multiply, is spent from the render's work
  /// budget before it's built.
  /// </summary>
  public class JoinedMacro : IMacro
  {
    public string Name => "joined";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      double length = Math.Max(0, args.Count - 2) * (double)(args[0].Kind == HarloweValueKind.String ? args[0].AsString.Length : 0);
      for (int i = 0; i < args.Count; i++)
      {
        if (args[i].Kind != HarloweValueKind.String) return ArrayMacroSupport.WrongValue(Name, i, "a string", args[i]);
        if (i > 0) length += args[i].AsString.Length;
      }
      var spent = ArrayMacroSupport.OverBudget(Name, context, Math.Max(args.Count, length));
      if (spent != null) return spent;

      var sb = new StringBuilder((int)length);
      for (int i = 1; i < args.Count; i++)
      {
        if (i > 1) sb.Append(args[0].AsString);
        sb.Append(args[i].AsString);
      }
      return HarloweValue.OfString(sb.ToString());
    }
  }

  /// <summary>
  /// <c>(plural: Number, String, [String])</c>: the number, a space, then the
  /// noun when the number's absolute value is 1, else the plural word, else the
  /// noun plus <c>s</c>, so <c>(plural: 2, "apple")</c> is <c>"2 apples"</c>.
  /// Typed <c>[parseInt, String, optional(String)]</c> in the 3.3.9 build's
  /// <c>macrolib/values</c>; an empty noun or plural word is an error. The
  /// number prints as JavaScript prints it.
  /// </summary>
  public class PluralMacro : IMacro
  {
    public string Name => "plural";
    public int MinArgs => 2;
    public int MaxArgs => 3;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (!WholeNumbers.IsWhole(args[0])) return ArrayMacroSupport.WrongValue(Name, 0, "a whole number", args[0]);
      for (int i = 1; i < args.Count; i++)
        if (args[i].Kind != HarloweValueKind.String) return ArrayMacroSupport.WrongValue(Name, i, "a string", args[i]);

      string noun = args[1].AsString;
      string plural = args.Count > 2 ? args[2].AsString : null;
      if (noun.Length == 0 || plural == "")
        return HarloweValue.OfError("The (plural:) macro can't be given empty strings.");
      double number = args[0].AsNumber;
      string word = Math.Abs(number) != 1 ? (plural ?? noun + "s") : noun;
      return HarloweValue.OfString(HarloweValue.FormatNumber(number) + " " + word);
    }
  }

  /// <summary>
  /// <c>(split: String, String)</c>, also <c>(splitted:)</c>: the second string
  /// in the pieces between the first. Follows the 3.3.9 build's
  /// <c>macrolib/patterns</c>, in its order: the types, then the pattern, then
  /// an empty string gives <c>(a: "")</c>, an empty separator splits it into
  /// characters by code point, and otherwise the pieces are what's before each
  /// match and, if anything is left, the rest, so a trailing separator leaves
  /// no empty last piece but a leading one leaves an empty first. A datatype
  /// separator isn't supported yet (see <see cref="StringPatterns"/>). The scan
  /// is spent from the render's work budget, and like the array macros it stops
  /// at <see cref="ArrayMacroSupport.MaxLength"/> pieces.
  /// </summary>
  public class SplitMacro : IMacro
  {
    private readonly string _name;

    public SplitMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.String && args[0].Kind != HarloweValueKind.Datatype)
        return ArrayMacroSupport.WrongValue(_name, 0, "a string or datatype", args[0]);
      if (args[1].Kind != HarloweValueKind.String) return ArrayMacroSupport.WrongValue(_name, 1, "a string", args[1]);
      var notPattern = StringPatterns.Make(_name, 0, args[0], out var separator);
      if (notPattern != null) return notPattern;

      string text = args[1].AsString;
      var spent = ArrayMacroSupport.OverBudget(_name, context, Math.Max(1, text.Length));
      if (spent != null) return spent;

      var pieces = new List<HarloweValue>();
      if (text.Length == 0)
      {
        pieces.Add(HarloweValue.OfString(string.Empty));
        return HarloweValue.OfArray(pieces);
      }
      if (separator.IsEmpty)
      {
        if (CodePoints.Count(text) > ArrayMacroSupport.MaxLength) return TooManyPieces();
        foreach (var character in CodePoints.Split(text)) pieces.Add(HarloweValue.OfString(character));
        return HarloweValue.OfArray(pieces);
      }
      int position = 0;
      while (position < text.Length)
      {
        int match = separator.Find(text, position, out int length);
        if (match < 0) break;
        if (pieces.Count >= ArrayMacroSupport.MaxLength) return TooManyPieces();
        pieces.Add(HarloweValue.OfString(text.Substring(position, match - position)));
        position = match + length;
      }
      if (position < text.Length)
      {
        if (pieces.Count >= ArrayMacroSupport.MaxLength) return TooManyPieces();
        pieces.Add(HarloweValue.OfString(text.Substring(position)));
      }
      return HarloweValue.OfArray(pieces);
    }

    private HarloweValue TooManyPieces()
      => HarloweValue.OfError($"({_name}:) can't make an array of more than {ArrayMacroSupport.MaxLength} values.");
  }

  /// <summary>
  /// <c>(trimmed: [String], String)</c>: with only a string, that string
  /// without the whitespace at either end, as JavaScript's <c>trim()</c>
  /// counts it; with a pattern first, the string without the repeats of the
  /// pattern at either end, the leading ones taken first. An empty pattern
  /// leaves the string as it is. Follows the 3.3.9 build's
  /// <c>macrolib/patterns</c>. A datatype pattern isn't supported yet (see
  /// <see cref="StringPatterns"/>). Given only a datatype, 3.3.9 throws a
  /// JavaScript error, calling <c>trim()</c> on the datatype; 4.0 reports that
  /// only a trimming pattern was given, and that fix applies here under both
  /// profiles. The scan is spent from the render's work budget.
  /// </summary>
  public class TrimmedMacro : IMacro
  {
    public string Name => "trimmed";
    public int MinArgs => 1;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.String && args[0].Kind != HarloweValueKind.Datatype)
        return ArrayMacroSupport.WrongValue(Name, 0, "a string or datatype", args[0]);
      if (args.Count == 1)
      {
        if (args[0].Kind == HarloweValueKind.Datatype)
          return HarloweValue.OfError($"Only a trimming pattern, {args[0].ToSource()}, was given to (trimmed:).");
        var spentAlone = ArrayMacroSupport.OverBudget(Name, context, Math.Max(1, args[0].AsString.Length));
        if (spentAlone != null) return spentAlone;
        return HarloweValue.OfString(StringPatterns.JavaScriptTrim(args[0].AsString));
      }

      if (args[1].Kind != HarloweValueKind.String) return ArrayMacroSupport.WrongValue(Name, 1, "a string", args[1]);
      var notPattern = StringPatterns.Make(Name, 0, args[0], out var pattern);
      if (notPattern != null) return notPattern;
      string text = args[1].AsString;
      var spent = ArrayMacroSupport.OverBudget(Name, context, Math.Max(1, text.Length));
      if (spent != null) return spent;
      return pattern.IsEmpty ? args[1] : HarloweValue.OfString(pattern.Trim(text));
    }
  }

  /// <summary>
  /// <c>(str-replaced: [Number], String, String or Lambda, String)</c>, also
  /// <c>(string-replaced:)</c> and <c>(replaced:)</c>: the last string with
  /// matches of the search replaced, left to right and without overlap, up to
  /// the count when one's given first. The replacement is the string as given,
  /// with no <c>$&amp;</c>-style substitutions, or a <c>via</c> lambda's result
  /// for each match, the match as its value and <c>pos</c> counting from 1,
  /// which must be a string. An empty search leaves the string as it is.
  ///
  /// <para>Follows the 3.3.9 build's <c>macrolib/patterns</c>, in its order.
  /// The type signature is checked per position first: a non-negative whole
  /// number, string or datatype (measured on 3.3.9, which refuses -1 and 1.5
  /// and replaces once for <c>1e-7</c>), then a datatype, string or <c>via</c>
  /// lambda, then a string or <c>via</c> lambda, then an optional string. Then
  /// the arguments shift when there's no count, with four values then too many
  /// and a count with three too few. Then a datatype replacement, and a lambda
  /// as the search or the last string, are errors. 4.0-unstable inverts which
  /// of those two lambda messages it gives, a regression, so 3.3.9's wording
  /// is kept. A datatype search isn't supported yet (see
  /// <see cref="StringPatterns"/>). The scan, and each replacement appended,
  /// are spent from the render's work budget.</para>
  /// </summary>
  public class StrReplacedMacro : IMacro
  {
    private readonly string _name;

    public StrReplacedMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 3;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var first = args[0].Kind;
      bool countOk = first == HarloweValueKind.Number && WholeNumbers.IsNonNegative(args[0]);
      if (!countOk && first != HarloweValueKind.String && first != HarloweValueKind.Datatype)
        return ArrayMacroSupport.WrongValue(_name, 0, "a non-negative whole number, string or datatype", args[0]);
      if (args[1].Kind != HarloweValueKind.Datatype && args[1].Kind != HarloweValueKind.String && !IsVia(args[1]))
        return ArrayMacroSupport.WrongValue(_name, 1, "a datatype, string or 'via' lambda", args[1]);
      if (args[2].Kind != HarloweValueKind.String && !IsVia(args[2]))
        return ArrayMacroSupport.WrongValue(_name, 2, "a string or 'via' lambda", args[2]);
      if (args.Count > 3 && args[3].Kind != HarloweValueKind.String)
        return ArrayMacroSupport.WrongValue(_name, 3, "a string", args[3]);

      double count;
      HarloweValue search, replacement, text;
      if (first != HarloweValueKind.Number)
      {
        if (args.Count > 3) return HarloweValue.OfError($"1 too many values were given to ({_name}:).");
        count = double.PositiveInfinity;
        search = args[0];
        replacement = args[1];
        text = args[2];
      }
      else
      {
        if (args.Count < 4) return HarloweValue.OfError($"The ({_name}:) macro needs 1 more value.");
        count = args[0].AsNumber;
        search = args[1];
        replacement = args[2];
        text = args[3];
      }

      if (replacement.Kind == HarloweValueKind.Datatype)
        return HarloweValue.OfError($"The replacement value for ({_name}:) must be a string or lambda, not {replacement.ObjectName}.");
      if (text.Kind == HarloweValueKind.Lambda || search.Kind == HarloweValueKind.Lambda)
        return HarloweValue.OfError($"The {(text.Kind == HarloweValueKind.Lambda ? "final string" : "search pattern")} given to ({_name}:) can't be a lambda.");
      var notPattern = StringPatterns.Make(_name, first == HarloweValueKind.Number ? 1 : 0, search, out var pattern);
      if (notPattern != null) return notPattern;

      string source = text.AsString;
      if (pattern.IsEmpty) return text;
      var spent = ArrayMacroSupport.OverBudget(_name, context, Math.Max(1, source.Length));
      if (spent != null) return spent;

      var result = new StringBuilder(source.Length);
      int position = 0;
      int pos = 1;
      while (count > 0)
      {
        int match = pattern.Find(source, position, out int length);
        if (match < 0) break;
        string found = source.Substring(match, length);
        string with;
        if (replacement.Kind == HarloweValueKind.Lambda)
        {
          // Each run of the lambda costs what a (for:) pass does.
          var running = ArrayMacroSupport.OverBudget(_name, context, MacroContext.LoopIterationCost);
          if (running != null) return running;
          var produced = LambdaInvoker.EvalTransform(replacement.AsLambda, HarloweValue.OfString(found), pos, context);
          if (produced.IsError) return produced;
          if (produced.Kind != HarloweValueKind.String)
            return HarloweValue.OfError($"({_name}:)'s lambda must produce a string, but it produced {produced.ObjectName} when given \"{found}\".");
          with = produced.AsString;
        }
        else
        {
          with = replacement.AsString;
        }
        var appended = ArrayMacroSupport.OverBudget(_name, context, Math.Max(1, with.Length));
        if (appended != null) return appended;
        result.Append(source, position, match - position).Append(with);
        position = match + length;
        pos++;
        count--;
      }
      result.Append(source, position, source.Length - position);
      return HarloweValue.OfString(result.ToString());
    }

    /// <summary>Reference's <c>TypeSignature("via")</c>: a lambda with a <c>via</c> clause and nothing else.</summary>
    private static bool IsVia(HarloweValue value)
    {
      if (value.Kind != HarloweValueKind.Lambda) return false;
      var node = value.AsLambda.Node;
      return node != null && node.ViaClause != null && node.WhereClause == null && node.WhenClause == null
        && node.MakingName == null && !node.IsEach;
    }
  }
}
