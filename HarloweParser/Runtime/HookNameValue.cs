using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Runtime value behind <see cref="HarloweValueKind.HookName"/>: what a hook
  /// reference such as <c>?red's 1st + ?blue</c> selects. It's a
  /// <em>query</em>, run against the page every time a macro uses it (see
  /// <see cref="Rendering.HookResolver"/>), never a captured hook. The analogue
  /// of reference's <c>HookSet</c> in <c>ts/datatypes/hookset.ts</c>.
  ///
  /// <para>Two are equal when they select the same way, whatever order <c>+</c>
  /// joined them in and however their names are written, as in reference.</para>
  /// </summary>
  public class HookNameValue
  {
    /// <summary>The hook name without the leading <c>?</c>, or null when this is a <see cref="Sum"/>. Built-ins: <c>page</c>, <c>passage</c>, <c>link</c>.</summary>
    public string Name;

    /// <summary>The references <c>+</c> joined into this one, or null when it has a <see cref="Name"/>.</summary>
    public IReadOnlyList<HookNameValue> Sum;

    /// <summary>What narrows the matches, each step picking from what the one before it left. Null or empty for none.</summary>
    public IReadOnlyList<HookStep> Steps;

    internal bool HasSteps => Steps != null && Steps.Count > 0;

    /// <summary>True for <c>?page</c> itself.</summary>
    internal bool IsPage => Name != null && !HasSteps && MacroNames.SameName(Name, "page");

    /// <summary>True when <c>?page</c> is anywhere in this, whatever narrows it.</summary>
    internal bool HasPage
    {
      get
      {
        if (Sum == null) return MacroNames.SameName(Name, "page");
        for (int i = 0; i < Sum.Count; i++)
          if (Sum[i].HasPage) return true;
        return false;
      }
    }

    /// <summary>This without the parts of a sum that don't start from <c>?page</c>, or null when none does.</summary>
    internal HookNameValue InPage()
    {
      if (Sum == null) return HasPage ? this : null;
      var kept = new List<HookNameValue>(Sum.Count);
      bool same = true;
      for (int i = 0; i < Sum.Count; i++)
      {
        var part = Sum[i].InPage();
        same &= ReferenceEquals(part, Sum[i]);
        if (part != null) kept.Add(part);
      }
      return same ? this : kept.Count == 0 ? null : new HookNameValue { Sum = kept, Steps = Steps };
    }

    /// <summary>True for <c>?link</c>, and for the page's characters or links: what it matches in one hook is the same whatever else is on the page.</summary>
    internal bool IsPerPlace
      => Sum == null && (Steps == null || Steps.Count == 0
        ? MacroNames.SameName(Name, "link")
        : Steps.Count == 1 && HasPage && (IsCharacters || Steps[0].Kind == HookStepKind.Links));

    /// <summary>True when it ends in <c>'s chars</c>.</summary>
    internal bool IsCharacters => Steps != null && Steps.Count > 0 && Steps[Steps.Count - 1].Kind == HookStepKind.Chars;

    /// <summary>
    /// The most parts and steps one reference can have, and how deep its sums
    /// can nest: far more than anyone writes. A <c>(folded:)</c> can double one
    /// each time round, and every part is another search of the page.
    /// </summary>
    private const int MaxSize = 1024, MaxDepth = 32;

    internal const string TooManyPartsMessage = "this hook name has too many parts";

    /// <summary>How many parts and steps this has, each a search of the page.</summary>
    internal int Size
    {
      get
      {
        int size = Steps?.Count ?? 0;
        if (Sum == null) return size + 1;
        for (int i = 0; i < Sum.Count; i++) size += Sum[i].Size;
        return size;
      }
    }

    private int Depth
    {
      get
      {
        int depth = 0;
        for (int i = 0; Sum != null && i < Sum.Count; i++) depth = Math.Max(depth, Sum[i].Depth);
        return depth + 1;
      }
    }

    /// <summary>This value, or the error for one with too many parts.</summary>
    internal HarloweValue OrError()
      => Size > MaxSize || Depth > MaxDepth ? HarloweValue.OfError(TooManyPartsMessage) : HarloweValue.OfHookName(this);

    /// <summary>This reference narrowed by one more step: <c>?a</c> and <c>1st</c> give <c>?a's 1st</c>.</summary>
    internal HookNameValue Narrowed(HookStep step)
    {
      var steps = new List<HookStep>((Steps?.Count ?? 0) + 1);
      if (Steps != null) steps.AddRange(Steps);
      steps.Add(step);
      return new HookNameValue { Name = Name, Sum = Sum, Steps = steps };
    }

    /// <summary><c>+</c>: everything either one selects.</summary>
    internal static HookNameValue Add(HookNameValue left, HookNameValue right)
    {
      var sum = new List<HookNameValue>();
      foreach (var side in new[] { left, right })
      {
        if (side.Sum != null && !side.HasSteps) sum.AddRange(side.Sum);
        else sum.Add(side);
      }
      return new HookNameValue { Sum = sum };
    }

    /// <summary>
    /// The reference as Harlowe code. Where a sum is narrowed it's in brackets,
    /// <c>(?a + ?b)'s 1st</c>. Reference leaves them out, which narrows only
    /// <c>?b</c> when the code is read back.
    /// </summary>
    internal string ToSource()
    {
      var sb = new StringBuilder();
      if (Sum != null)
      {
        if (HasSteps) sb.Append('(');
        for (int i = 0; i < Sum.Count; i++)
        {
          if (i > 0) sb.Append(" + ");
          sb.Append(Sum[i].ToSource());
        }
        if (HasSteps) sb.Append(')');
      }
      else if (IsWritable(Name)) sb.Append('?').Append(Name);
      else sb.Append("(hooks-named:").Append(HarloweValue.OfString(Name ?? string.Empty).ToSource()).Append(')');
      if (Steps != null)
        for (int i = 0; i < Steps.Count; i++) sb.Append("'s ").Append(Steps[i].ToSource());
      return sb.ToString();
    }

    private static bool IsWritable(string name)
    {
      if (string.IsNullOrEmpty(name)) return false;
      for (int i = 0; i < name.Length; i++)
        if (!NameLetters.IsAny(name[i])) return false;
      // A written name ends at a word boundary.
      return NameLetters.IsWord(name[name.Length - 1]);
    }

    /// <summary>What two equal references share, as reference's <c>hash</c> gives it: names without case, dashes or underscores, and a sum's parts in one order.</summary>
    private string Key()
    {
      var sb = new StringBuilder();
      if (Sum != null)
      {
        var parts = new List<string>(Sum.Count);
        for (int i = 0; i < Sum.Count; i++) parts.Add(Sum[i].Key());
        parts.Sort(StringComparer.Ordinal);
        sb.Append('(');
        for (int i = 0; i < parts.Count; i++) sb.Append(parts[i]).Append('+');
        sb.Append(')');
      }
      else
      {
        string name = MacroNames.Normalize(Name);
        sb.Append(name.Length).Append('?').Append(name);
      }
      if (Steps != null)
        for (int i = 0; i < Steps.Count; i++) sb.Append("'s ").Append(Steps[i].ToSource());
      return sb.ToString();
    }

    public override bool Equals(object obj) => obj is HookNameValue other && Key() == other.Key();

    public override int GetHashCode() => Key().GetHashCode();
  }

  /// <summary>What a <see cref="HookStep"/> picks from the matches before it.</summary>
  public enum HookStepKind
  {
    /// <summary>The matches at <see cref="HookStep.Positions"/>: <c>?a's 1st</c>, <c>?a's (a: 1, 3)</c>.</summary>
    Positions,
    /// <summary>The matches between two <see cref="HookStep.Positions"/>: <c>?a's 2ndtolast</c>.</summary>
    Range,
    /// <summary>Each character in them that isn't whitespace: <c>?a's chars</c>.</summary>
    Chars,
    /// <summary>Each line of their text: <c>?a's lines</c>.</summary>
    Lines,
    /// <summary>The links among and in them: <c>?a's links</c>.</summary>
    Links,
    /// <summary>The links there to passages the player has visited: <c>?a's visited</c>.</summary>
    Visited,
  }

  /// <summary>One <c>'s</c> narrowing a hook reference. Immutable.</summary>
  public sealed class HookStep
  {
    private readonly bool _list;

    private HookStep(HookStepKind kind, IReadOnlyList<double> positions, bool list = false)
    {
      Kind = kind;
      Positions = positions;
      _list = list;
    }

    public HookStepKind Kind { get; }

    /// <summary>
    /// For <see cref="HookStepKind.Positions"/> and <see cref="HookStepKind.Range"/>,
    /// positions counted from 1, or from the end when negative, so -1 is the
    /// last. One that isn't whole matches nothing. Null for other kinds.
    /// </summary>
    public IReadOnlyList<double> Positions { get; }

    public static HookStep Chars { get; } = new HookStep(HookStepKind.Chars, null);
    public static HookStep Lines { get; } = new HookStep(HookStepKind.Lines, null);
    public static HookStep Links { get; } = new HookStep(HookStepKind.Links, null);
    public static HookStep Visited { get; } = new HookStep(HookStepKind.Visited, null);

    public static HookStep At(double position) => new HookStep(HookStepKind.Positions, new[] { position });

    /// <summary>Several positions at once. The matches stay in page order.</summary>
    public static HookStep AtEach(IReadOnlyList<double> positions)
      => new HookStep(HookStepKind.Positions, positions ?? throw new ArgumentNullException(nameof(positions)), list: true);

    public static HookStep Between(double from, double to) => new HookStep(HookStepKind.Range, new[] { Nameable(from), Nameable(to) });

    private static double Nameable(double position) => Math.Max(-int.MaxValue, Math.Min(int.MaxValue, position));

    /// <summary>The step as written after <c>'s</c>.</summary>
    internal string ToSource()
    {
      switch (Kind)
      {
        case HookStepKind.Chars: return "chars";
        case HookStepKind.Lines: return "lines";
        case HookStepKind.Links: return "links";
        case HookStepKind.Visited: return "visited";
        case HookStepKind.Range: return Ordinals.NameOf(Positions[0]) + "to" + Ordinals.NameOf(Positions[1]);
      }
      if (!_list) return Ordinals.NameOf(Positions[0]) ?? "(" + HarloweValue.FormatNumber(Positions[0]) + ")";
      var sb = new StringBuilder("(a:");
      for (int i = 0; i < Positions.Count; i++)
      {
        if (i > 0) sb.Append(',');
        sb.Append(HarloweValue.FormatNumber(Positions[i]));
      }
      return sb.Append(')').ToString();
    }

    public override bool Equals(object obj) => obj is HookStep other && ToSource() == other.ToSource();

    public override int GetHashCode() => ToSource().GetHashCode();
  }
}
