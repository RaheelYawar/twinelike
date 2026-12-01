using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// Shared pieces of the array macros: argument messages and limits. Each
  /// macro follows the Harlowe 3.3.9 build's <c>macrolib/datastructures</c> or
  /// <c>macrolib/values</c>, cited on its class with reference's
  /// <c>ts/macrolib</c> source.
  /// </summary>
  internal static class ArrayMacroSupport
  {
    /// <summary>
    /// The most items <c>(repeated:)</c>, <c>(interlaced:)</c> and
    /// <c>(permutations:)</c> make, the limit <c>(range:)</c> has. Reference has
    /// none and lets the page hang.
    /// </summary>
    internal const int MaxLength = RangeMacro.MaxLength;

    internal static string Ordinal(int index) => (index + 1) + MacroRegistry.OrdinalSuffix(index + 1);

    internal static HarloweValue WrongValue(string macro, int index, string wanted, HarloweValue value)
      => HarloweValue.OfError($"The ({macro}:) macro's {Ordinal(index)} value should be {wanted}, not {value.ObjectName}.");

    /// <summary>
    /// Reference's <c>clone</c>, which the macros that copy values into a new
    /// array apply to each. Collections here are copy-on-write, so sharing
    /// them is safe, but a custom macro takes the name of the variable it's
    /// first stored in, so each slot gets its own. Only a custom macro placed
    /// directly is copied: measured on 3.3.9, one inside an array that
    /// <c>(repeated:)</c> places twice stays one macro.
    /// </summary>
    internal static HarloweValue Cloned(HarloweValue value)
      => value.Kind == HarloweValueKind.CustomMacro ? HarloweValue.OfCustomMacro(value.AsCustomMacro.Copy()) : value;

    /// <summary>Copies <paramref name="args"/> from <paramref name="first"/> on, cloned.</summary>
    internal static List<HarloweValue> From(List<HarloweValue> args, int first)
    {
      var items = new List<HarloweValue>(Math.Max(0, args.Count - first));
      for (int i = first; i < args.Count; i++) items.Add(Cloned(args[i]));
      return items;
    }

    /// <summary>
    /// JavaScript's <c>Array.prototype.slice</c> index: truncated toward zero
    /// first, with NaN as 0, then a negative one counts from the end, and both
    /// are clamped to the array.
    /// </summary>
    internal static int SliceIndex(double index, int length)
    {
      if (double.IsNaN(index)) return 0;
      index = Math.Truncate(index);
      if (index < 0) return (int)Math.Max(length + index, 0);
      return (int)Math.Min(index, length);
    }

    /// <summary>
    /// Charges the render's work budget, as <c>(range:)</c> does, returning the
    /// macro's error when it's spent. The cost is compared with what's left
    /// before it's cast, so no cost is too big to refuse.
    /// </summary>
    internal static HarloweValue OverBudget(string macro, MacroContext context, double cost)
    {
      if (cost <= 0) return null;
      if (cost <= context.RemainingRenderBudget && context.TrySpendOnSplice((long)cost)) return null;
      return HarloweValue.OfError($"({macro}:) stopped: " + MacroContext.OverBudgetMessage);
    }
  }

  /// <summary>
  /// <c>(subarray: Array, Number, Number)</c>: the items between two inclusive
  /// 1-based positions, by reference's <c>subset</c> (see <see cref="Subset"/>),
  /// which <c>(substring:)</c> shares. Typed <c>[Array, parseInt, parseInt]</c>,
  /// so a position must be a whole number.
  /// </summary>
  public class SubarrayMacro : IMacro
  {
    public string Name => "subarray";
    public int MinArgs => 3;
    public int MaxArgs => 3;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Array) return ArrayMacroSupport.WrongValue(Name, 0, "an array", args[0]);
      for (int i = 1; i < 3; i++)
        if (!WholeNumbers.IsWhole(args[i])) return ArrayMacroSupport.WrongValue(Name, i, "a whole number", args[i]);

      var items = args[0].AsArray;
      string error = Subset.TrySlice(args[1].AsNumber, args[2].AsNumber, items.Count, "subarray", out int start, out int end);
      if (error != null) return HarloweValue.OfError(error);
      var result = new List<HarloweValue>(Math.Max(0, end - start));
      for (int i = start; i < end; i++) result.Add(ArrayMacroSupport.Cloned(items[i]));
      return HarloweValue.OfArray(result);
    }
  }

  /// <summary><c>(reversed: ...Any)</c>: its values in reverse order. Typed <c>zeroOrMore(Any)</c>.</summary>
  public class ReversedMacro : IMacro
  {
    public string Name => "reversed";
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var result = new List<HarloweValue>(args.Count);
      for (int i = args.Count - 1; i >= 0; i--) result.Add(ArrayMacroSupport.Cloned(args[i]));
      return HarloweValue.OfArray(result);
    }
  }

  /// <summary>
  /// <c>(shuffled: ...Any)</c>: its values in a random order, by 3.3.9's
  /// <c>State.shuffled</c>, an inside-out Fisher–Yates that draws once per
  /// value, the first included: value <c>n</c> (from 0) draws
  /// <c>r = random() × (n + 1)</c>, truncated, and is appended when
  /// <c>r = n</c>, or else takes position <c>r</c>, whose value moves to the
  /// end. Drawing from the session's generator, which matches Harlowe's draw
  /// for draw, a seeded story shuffles as Harlowe does, and undo and saves
  /// reproduce it.
  /// </summary>
  public class ShuffledMacro : IMacro
  {
    public string Name => "shuffled";
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var rng = context.Rng ?? new MulberryRng();
      var result = new List<HarloweValue>(args.Count);
      for (int n = 0; n < args.Count; n++)
      {
        int r = (int)(rng.NextDouble() * (n + 1));
        var value = ArrayMacroSupport.Cloned(args[n]);
        if (r == n)
        {
          result.Add(value);
        }
        else
        {
          result.Add(result[r]);
          result[r] = value;
        }
      }
      return HarloweValue.OfArray(result);
    }
  }

  /// <summary>
  /// <c>(rotated: Number, ...Any)</c>: its values shifted round by the number,
  /// so <c>(rotated: 1, 1, 2, 3)</c> is <c>(a: 3, 1, 2)</c> and -1 shifts the
  /// other way. Typed <c>[parseInt, zeroOrMore(Any)]</c>. 0 is an error. The
  /// shift is reference's <c>abs(n) % length × sign(n)</c>, applied with
  /// JavaScript's <c>slice</c>, so with no values, or an infinite number, the
  /// values come back as they were.
  /// </summary>
  public class RotatedMacro : IMacro
  {
    public string Name => "rotated";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (!WholeNumbers.IsWhole(args[0])) return ArrayMacroSupport.WrongValue(Name, 0, "a whole number", args[0]);
      double number = args[0].AsNumber;
      if (number == 0) return HarloweValue.OfError("I can't rotate these values by 0 positions.");

      var values = ArrayMacroSupport.From(args, 1);
      int length = values.Count;
      // JavaScript's % gives NaN for no values or an infinite number, which slices as 0.
      double shift = Math.Abs(number) % length * (number > 0 ? 1 : -1);
      int split = ArrayMacroSupport.SliceIndex(-shift, length);
      var result = new List<HarloweValue>(length);
      for (int i = split; i < length; i++) result.Add(values[i]);
      for (int i = 0; i < split; i++) result.Add(values[i]);
      return HarloweValue.OfArray(result);
    }
  }

  /// <summary>
  /// <c>(repeated: Number, ...Any)</c>: its values, that many times over.
  /// Typed <c>[nonNegativeInteger, rest(Any)]</c>, so it needs at least one
  /// value, and 0 times gives an empty array. The count is reference's
  /// <c>while (number-- &gt; 0)</c>, so a count the type lets through without
  /// being whole, <c>1e-7</c>, repeats once. More than
  /// <see cref="ArrayMacroSupport.MaxLength"/> items is an error, where
  /// reference would hang on an infinite count, and the items are spent from
  /// the render's work budget, as <c>(range:)</c>'s are.
  /// </summary>
  public class RepeatedMacro : IMacro
  {
    public string Name => "repeated";
    public int MinArgs => 2;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (!WholeNumbers.IsNonNegative(args[0])) return ArrayMacroSupport.WrongValue(Name, 0, "a non-negative whole number", args[0]);
      double times = Math.Ceiling(args[0].AsNumber);
      int count = args.Count - 1;
      double total = times * count;
      if (total > ArrayMacroSupport.MaxLength)
        return HarloweValue.OfError($"(repeated:) can't make an array of more than {ArrayMacroSupport.MaxLength} values.");
      var spent = ArrayMacroSupport.OverBudget(Name, context, total);
      if (spent != null) return spent;

      var result = new List<HarloweValue>((int)total);
      for (int t = 0; t < (int)times; t++)
        for (int i = 1; i < args.Count; i++)
          result.Add(ArrayMacroSupport.Cloned(args[i]));
      return HarloweValue.OfArray(result);
    }
  }

  /// <summary>
  /// <c>(interlaced: Array, ...Array)</c>: each array's first value, then each
  /// one's second, and so on up to the shortest array's length. Typed
  /// <c>[Array, rest(Array)]</c>, so it needs two arrays. Like
  /// <c>(repeated:)</c>, it stops at <see cref="ArrayMacroSupport.MaxLength"/>
  /// items, since many long arrays spread into it would make billions.
  /// </summary>
  public class InterlacedMacro : IMacro
  {
    public string Name => "interlaced";
    public int MinArgs => 2;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      int shortest = int.MaxValue;
      for (int i = 0; i < args.Count; i++)
      {
        if (args[i].Kind != HarloweValueKind.Array) return ArrayMacroSupport.WrongValue(Name, i, "an array", args[i]);
        shortest = Math.Min(shortest, args[i].AsArray.Count);
      }
      double total = (double)shortest * args.Count;
      if (total > ArrayMacroSupport.MaxLength)
        return HarloweValue.OfError($"(interlaced:) can't make an array of more than {ArrayMacroSupport.MaxLength} values.");
      var spent = ArrayMacroSupport.OverBudget(Name, context, total);
      if (spent != null) return spent;

      var result = new List<HarloweValue>((int)total);
      for (int i = 0; i < shortest; i++)
        for (int j = 0; j < args.Count; j++)
          result.Add(ArrayMacroSupport.Cloned(args[j].AsArray[i]));
      return HarloweValue.OfArray(result);
    }
  }

  /// <summary>
  /// <c>(permutations: ...Any)</c>: an array of every ordering of its values,
  /// each an array, in the order of reference's <c>permutations</c> helper, an
  /// iterative Heap's algorithm starting from the values as given. No values
  /// give an empty array. Typed <c>zeroOrMore(Any)</c>. Nine values would make
  /// 362,880 arrays, past <see cref="ArrayMacroSupport.MaxLength"/>, so that's
  /// an error, checked before anything is built.
  /// </summary>
  public class PermutationsMacro : IMacro
  {
    public string Name => "permutations";
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      int n = args.Count;
      if (n == 0) return HarloweValue.OfArray(new List<HarloweValue>());
      double total = 1;
      for (int k = 2; k <= n && total <= ArrayMacroSupport.MaxLength; k++) total *= k;
      if (total > ArrayMacroSupport.MaxLength)
        return HarloweValue.OfError($"(permutations:) can't make more than {ArrayMacroSupport.MaxLength} permutations.");
      var spent = ArrayMacroSupport.OverBudget(Name, context, total * n);
      if (spent != null) return spent;

      // Reference's helper copies the values without cloning them.
      var values = new List<HarloweValue>(args);
      var result = new List<HarloweValue>((int)total) { HarloweValue.OfArray(new List<HarloweValue>(values)) };
      var counters = new int[n];
      int c = 1;
      while (c < n)
      {
        if (counters[c] < c)
        {
          // Reference's c % 2 && s[c]: an odd position swaps with its counter, an even one with 0.
          int other = c % 2 == 1 ? counters[c] : 0;
          var swap = values[c];
          values[c] = values[other];
          values[other] = swap;
          counters[c]++;
          c = 1;
          result.Add(HarloweValue.OfArray(new List<HarloweValue>(values)));
        }
        else
        {
          counters[c] = 0;
          c++;
        }
      }
      return HarloweValue.OfArray(result);
    }
  }

  /// <summary>
  /// <c>(unique: ...Any)</c>: its values, each kept only where it first
  /// appears under Harlowe's <c>is</c>, reference's
  /// <c>findIndex(… is …) === index</c> filter. So a NaN, which isn't itself,
  /// is dropped, as there, and so is an array or datamap holding one. Typed
  /// <c>zeroOrMore(Any)</c>. It's the deduplication <c>(ds:)</c> uses, which
  /// looks values up by their content, so long lists stay fast.
  /// </summary>
  public class UniqueMacro : IMacro
  {
    public string Name => "unique";
    public int MinArgs => 0;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => HarloweValue.OfArray(Datasets.Unique(args));
  }

  /// <summary>
  /// <c>(count: Array or String, ...Any)</c>: how many times the values occur.
  /// Typed <c>[Any, rest(Any)]</c>, so it needs at least one value; with
  /// several it adds up each one's count, and the first error wins. In an array
  /// it counts the items that <c>is</c> the value. Each pass over the array or
  /// string is spent from the render's work budget. In a string it counts a
  /// string value's occurrences that don't overlap, JavaScript's
  /// <c>split(value).length - 1</c>, and 0 for the empty string. A datamap or
  /// dataset, or anything else, is an error, as is a non-string value in a
  /// string, whose message keeps 3.3.9's double space.
  /// </summary>
  public class CountMacro : IMacro
  {
    public string Name => "count";
    public int MinArgs => 2;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var collection = args[0];
      double total = 0;
      for (int i = 1; i < args.Count; i++)
      {
        var value = args[i];
        switch (collection.Kind)
        {
          case HarloweValueKind.Datamap:
          case HarloweValueKind.Dataset:
            return HarloweValue.OfError("(count:) shouldn't be given a datamap or dataset. You should use the 'contains' operator instead.");
          case HarloweValueKind.String:
            if (value.Kind != HarloweValueKind.String)
              return HarloweValue.OfError($"{collection.ObjectName} can't contain  {value.ObjectName} because it isn't also a string.");
            var scanned = ArrayMacroSupport.OverBudget(Name, context, Math.Max(1, collection.AsString.Length));
            if (scanned != null) return scanned;
            total += Occurrences(collection.AsString, value.AsString);
            break;
          case HarloweValueKind.Array:
            var items = collection.AsArray;
            var spent = ArrayMacroSupport.OverBudget(Name, context, items.Count);
            if (spent != null) return spent;
            for (int j = 0; j < items.Count; j++)
              if (items[j].Equals(value)) total++;
            break;
          default:
            return HarloweValue.OfError($"{collection.ObjectName} can't contain values, let alone {value.ObjectName}.");
        }
      }
      return HarloweValue.OfNumber(total);
    }

    /// <summary>JavaScript's <c>text.split(value).length - 1</c>: occurrences that don't overlap, in UTF-16 code units, with 0 for an empty value.</summary>
    private static int Occurrences(string text, string value)
    {
      if (value.Length == 0) return 0;
      int count = 0;
      int at = text.IndexOf(value, StringComparison.Ordinal);
      while (at >= 0)
      {
        count++;
        at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal);
      }
      return count;
    }
  }

  /// <summary>
  /// <c>(nth: Number, ...Any)</c>: the value at that 1-based position, cycling
  /// past the end, so <c>(nth: 4, "a", "b", "c")</c> is <c>"a"</c>. 3.3.9
  /// types it <c>[parseInt, rest(Any)]</c> and errors on a position of 0 or
  /// below, so a position its type lets through without being whole,
  /// <c>1e-7</c>, picks no value there. 4.0 types the position
  /// <c>positiveInteger</c>, which refuses it, and that fix applies here
  /// under both profiles: any position below 1 errors, in 3.3.9's words. An
  /// infinite position also picks no value, which 3.3.9 shows as <c>0</c>, as
  /// it does an unset variable, so it's 0 here.
  /// </summary>
  public class NthMacro : IMacro
  {
    public string Name => "nth";
    public int MinArgs => 2;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (!WholeNumbers.IsWhole(args[0])) return ArrayMacroSupport.WrongValue(Name, 0, "a whole number", args[0]);
      double position = args[0].AsNumber;
      if (position < 1)
        return HarloweValue.OfError($"(nth:)'s first value should be a positive whole number, not {HarloweValue.FormatNumber(position)}");
      double index = (position - 1) % (args.Count - 1);
      if (double.IsNaN(index)) return HarloweValue.OfNumber(0);
      return args[1 + (int)index];
    }
  }
}
