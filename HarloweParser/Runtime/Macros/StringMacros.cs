using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime.Macros
{
  /// <summary>Helpers the string macros share.</summary>
  internal static class StringMacroSupport
  {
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
  /// What <c>(split:)</c>, <c>(trimmed:)</c>, <c>(str-replaced:)</c> and
  /// <c>(str-find:)</c> look for: a string, matched exactly in UTF-16 code units,
  /// or a datatype, as in a string pattern. Reference makes a pattern named after
  /// the macro out of either.
  /// </summary>
  internal sealed class StringPattern
  {
    private readonly string _literal;
    private readonly DatatypeValue _datatype;

    /// <summary>The typed variables in the pattern.</summary>
    internal readonly List<TypedVarValue> TypedVars;

    private StringPattern(string literal, DatatypeValue datatype, List<TypedVarValue> typedVars)
    {
      _literal = literal;
      _datatype = datatype;
      TypedVars = typedVars;
    }

    /// <summary>
    /// The pattern an argument makes, or the error. Only some macros take typed
    /// variables in it, and then only temporary ones.
    /// </summary>
    internal static HarloweValue Make(string macro, int index, HarloweValue argument, bool takesTypedVars, out StringPattern pattern)
    {
      pattern = null;
      if (argument.Kind == HarloweValueKind.String)
      {
        pattern = new StringPattern(argument.AsString, null, new List<TypedVarValue>());
        return null;
      }
      if (argument.Kind != HarloweValueKind.Datatype)
        return ArrayMacroSupport.WrongValue(macro, index, "a string or datatype", argument);
      var error = PatternDefinition.Make(macro, new List<HarloweValue> { argument }, takesTypedVars, false, out var definition);
      if (error == null) pattern = new StringPattern(null, DatatypeValue.OfPattern(definition), definition.TypedVars());
      return error;
    }

    /// <summary>True for an empty string, which these macros treat as no pattern at all.</summary>
    internal bool IsEmpty => _literal != null && _literal.Length == 0;

    /// <summary>A search for the pattern in <paramref name="text"/>.</summary>
    internal StringSearch Over(string text, MacroContext context) => new StringSearch(_literal, _datatype, text, context);

    /// <summary>
    /// <paramref name="text"/> without repeats of the pattern at either end,
    /// the leading ones first, reference's global replace of
    /// <c>^(p)*|(p)*$</c>. Null, with the error, when that takes too long.
    /// </summary>
    internal string Trim(string macro, string text, MacroContext context, out HarloweValue error)
    {
      error = null;
      int start = 0;
      int end = text.Length;
      if (_literal != null)
      {
        int length = _literal.Length;
        if (length == 0) return text;
        while (start + length <= text.Length && string.CompareOrdinal(text, start, _literal, 0, length) == 0)
          start += length;
        while (end - length >= start && string.CompareOrdinal(text, end - length, _literal, 0, length) == 0)
          end -= length;
        return text.Substring(start, end - start);
      }
      var characters = _datatype.Pattern.Node();
      if (characters.Kind == PatternNodeKind.Set)
      {
        while (start < end && characters.Set.Contains(text[start])) start++;
        while (end > start && characters.Set.Contains(text[end - 1])) end--;
        return text.Substring(start, end - start);
      }
      var search = new StringSearch(null, _datatype.AsSpread(), text, context);
      start = search.LengthAt(0);
      // After an empty match, a global replace moves on by one character.
      for (end = start > 0 ? start : 1; end < text.Length && !search.ReachesEnd(end); end++) { }
      error = search.Stopped(macro);
      return error != null ? null : text.Substring(start, Math.Max(start, Math.Min(end, text.Length)) - start);
    }
  }

  /// <summary>One search of a string for a <see cref="StringPattern"/>, and the match it last found.</summary>
  internal sealed class StringSearch
  {
    private readonly string _literal;
    private readonly string _text;
    private readonly MacroContext _context;
    private readonly ExpressionEvaluator.MatchWork _work;
    private readonly PatternMatcher _matcher;

    internal StringSearch(string literal, DatatypeValue datatype, string text, MacroContext context)
    {
      _literal = literal;
      _text = text;
      _context = context;
      if (datatype == null) return;
      _work = new ExpressionEvaluator.MatchWork(context);
      _matcher = datatype.Matcher(text, _work);
    }

    /// <summary>Where the last match starts.</summary>
    internal int Start { get; private set; }

    /// <summary>Where it ends.</summary>
    internal int End { get; private set; }

    /// <summary>The text it matched.</summary>
    internal string Match => _text.Substring(Start, End - Start);

    /// <summary>What a typed variable of the pattern took.</summary>
    internal string Capture(int index) => _matcher.Capture(index);

    /// <summary>
    /// Finds the first match at or after <paramref name="from"/>, where the
    /// string counts as starting at <paramref name="origin"/>.
    /// </summary>
    internal bool Find(int origin, int from)
    {
      if (_matcher == null)
      {
        Start = _text.IndexOf(_literal, from, StringComparison.Ordinal);
        End = Start + _literal.Length;
        return Start >= 0;
      }
      if (!_matcher.Find(origin, from)) return false;
      Start = _matcher.Start;
      End = _matcher.End;
      return true;
    }

    /// <summary>How much matches exactly at <paramref name="position"/>.</summary>
    internal int LengthAt(int position) => _matcher.MatchAt(0, position) ? _matcher.End - position : 0;

    /// <summary>Whether everything from <paramref name="position"/> on matches, or the search has taken too long.</summary>
    internal bool ReachesEnd(int position) => _matcher.MatchesToEnd(position) || _work.TooDeep;

    /// <summary>Spends the search's work from the render's budget. Returns the error when it took too long, or null.</summary>
    internal HarloweValue Stopped(string macro)
    {
      if (_work == null) return null;
      _work.Charge(_context);
      return _work.TooDeep ? HarloweValue.OfError($"({macro}:) took too long to match that pattern.") : null;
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
  /// no empty last piece but a leading one leaves an empty first. An empty match
  /// at the start of what's left ends the array there, without the rest. The scan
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
      var notPattern = StringPattern.Make(_name, 0, args[0], false, out var separator);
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
      var search = separator.Over(text, context);
      // Each piece is cut off before the next search, so a (p-start:) is at the
      // start of what's left.
      while (position < text.Length && search.Find(position, position))
      {
        if (search.End == position)
        {
          position = text.Length;
          break;
        }
        if (pieces.Count >= ArrayMacroSupport.MaxLength) return TooManyPieces();
        pieces.Add(HarloweValue.OfString(text.Substring(position, search.Start - position)));
        position = search.End;
      }
      var stopped = search.Stopped(_name);
      if (stopped != null) return stopped;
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
  /// <c>macrolib/patterns</c>, except where that throws a JavaScript error,
  /// calling <c>trim()</c> on a datatype: given only a datatype, 4.0 reports that
  /// only a trimming pattern was given, and with <c>whitespace</c> as the
  /// pattern it trims the string as if there were none. Those fixes apply here
  /// under both profiles. The scan is spent from the render's work budget.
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
        return HarloweValue.OfString(StringMacroSupport.JavaScriptTrim(args[0].AsString));
      }

      if (args[1].Kind != HarloweValueKind.String) return ArrayMacroSupport.WrongValue(Name, 1, "a string", args[1]);
      bool isWhitespace = args[0].Kind == HarloweValueKind.Datatype && args[0].AsDatatype.BaseName == "whitespace";
      StringPattern pattern = null;
      var notPattern = isWhitespace ? null : StringPattern.Make(Name, 0, args[0], false, out pattern);
      if (notPattern != null) return notPattern;
      string text = args[1].AsString;
      var spent = ArrayMacroSupport.OverBudget(Name, context, Math.Max(1, text.Length));
      if (spent != null) return spent;
      if (isWhitespace) return HarloweValue.OfString(StringMacroSupport.JavaScriptTrim(text));
      if (pattern.IsEmpty) return args[1];
      string trimmed = pattern.Trim(Name, text, context, out var error);
      return error ?? HarloweValue.OfString(trimmed);
    }
  }

  /// <summary>
  /// <c>(str-replaced: [Number], String, String or Lambda, String)</c>, also
  /// <c>(string-replaced:)</c> and <c>(replaced:)</c>: the last string with
  /// matches of the search replaced, left to right and without overlap, up to
  /// the count when one's given first. The replacement is the string as given,
  /// with no <c>$&amp;</c>-style substitutions, or a <c>via</c> lambda's result
  /// for each match, the match as its value and <c>pos</c> counting from 1,
  /// which must be a string. Typed temp variables in the search hold what they
  /// matched while the lambda runs. An empty search leaves the string as it is,
  /// and a match that ends where the one before did ends the search.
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
  /// is kept. The scan, and each replacement appended, are spent from the
  /// render's work budget.</para>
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
      var notPattern = StringPattern.Make(_name, first == HarloweValueKind.Number ? 1 : 0, search, true, out var pattern);
      if (notPattern != null) return notPattern;

      string source = text.AsString;
      if (pattern.IsEmpty) return text;
      var spent = ArrayMacroSupport.OverBudget(_name, context, Math.Max(1, source.Length));
      if (spent != null) return spent;

      var result = new StringBuilder(source.Length);
      int position = 0;
      int pos = 1;
      var matches = pattern.Over(source, context);
      while (count > 0 && source.Length > 0 && matches.Find(0, position) && matches.End != position)
      {
        string found = matches.Match;
        string with;
        if (replacement.Kind == HarloweValueKind.Lambda)
        {
          // Each run of the lambda costs what a (for:) pass does.
          var running = ArrayMacroSupport.OverBudget(_name, context, MacroContext.LoopIterationCost);
          if (running != null) return running;
          var produced = Replacement(replacement.AsLambda, found, pos, pattern, matches, context);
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
        result.Append(source, position, matches.Start - position).Append(with);
        position = matches.End;
        pos++;
        count--;
      }
      var stopped = matches.Stopped(_name);
      if (stopped != null) return stopped;
      result.Append(source, position, source.Length - position);
      return HarloweValue.OfString(result.ToString());
    }

    /// <summary>Runs the lambda on a match, with the search's typed variables set for it.</summary>
    private static HarloweValue Replacement(LambdaValue lambda, string found, int pos, StringPattern pattern, StringSearch matches, MacroContext context)
    {
      var variables = pattern.TypedVars;
      var bindings = new List<IDisposable>(variables.Count);
      for (int i = 0; i < variables.Count; i++)
        bindings.Add(context.Store.PushBinding(variables[i].Name, true, HarloweValue.OfString(matches.Capture(i))));
      var produced = LambdaInvoker.EvalTransform(lambda, HarloweValue.OfString(found), pos, context);
      for (int i = bindings.Count - 1; i >= 0; i--) bindings[i].Dispose();
      return produced;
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
