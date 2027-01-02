using System;
using System.Collections.Generic;

namespace Harlowe.Runtime
{
  internal enum PatternNodeKind { Nothing, Text, Set, AnyText, Sequence, Either, Repeat, Ahead, Start, End, Capture }

  /// <summary>A string pattern as a tree, from which <see cref="PatternProgram"/> is made.</summary>
  internal sealed class PatternNode
  {
    /// <summary>A repeat with no most.</summary>
    internal const int Unlimited = int.MaxValue;

    private static readonly List<PatternNode> NoNodes = new List<PatternNode>();

    internal readonly PatternNodeKind Kind;
    internal readonly List<PatternNode> Nodes;
    internal string Text;

    /// <summary>For text whose case is ignored, its lowercase form; <see cref="Text"/> is then the uppercase one.</summary>
    internal string Lower;
    internal PatternCharacters Set;
    internal int Min;
    internal int Max;
    internal bool IsNegative;

    private PatternNode(PatternNodeKind kind, List<PatternNode> nodes = null)
    {
      Kind = kind;
      Nodes = nodes ?? NoNodes;
    }

    internal static readonly PatternNode Start = new PatternNode(PatternNodeKind.Start);
    internal static readonly PatternNode End = new PatternNode(PatternNodeKind.End);

    /// <summary>A regular expression's <c>.*?</c>.</summary>
    internal static readonly PatternNode AnyText = new PatternNode(PatternNodeKind.AnyText)
    {
      Set = new PatternCharacters(PatternClasses.InLine, string.Empty, false)
    };

    /// <summary>Reference's <c>(?:\r|\n|\r\n)</c>, whose order means a CR alone is tried before a CRLF.</summary>
    internal static readonly PatternNode LineBreak = Either(new List<PatternNode> { OfText("\r", false), OfText("\n", false), OfText("\r\n", false) });

    internal static PatternNode OfText(string text, bool insensitive)
    {
      if (text.Length == 0) return new PatternNode(PatternNodeKind.Nothing);
      if (!insensitive) return new PatternNode(PatternNodeKind.Text) { Text = text };
      var upper = text.ToCharArray();
      var lower = text.ToCharArray();
      for (int i = 0; i < upper.Length; i++)
      {
        if (!PatternCharacters.HasCase(upper[i])) continue;
        lower[i] = char.ToLowerInvariant(upper[i]);
        upper[i] = char.ToUpperInvariant(upper[i]);
      }
      return new PatternNode(PatternNodeKind.Text) { Text = new string(upper), Lower = new string(lower) };
    }

    internal static PatternNode OfSet(PatternCharacters set) => new PatternNode(PatternNodeKind.Set) { Set = set };
    internal static PatternNode Sequence(List<PatternNode> nodes) => nodes.Count == 1 ? nodes[0] : new PatternNode(PatternNodeKind.Sequence, nodes);
    internal static PatternNode Either(List<PatternNode> nodes) => new PatternNode(PatternNodeKind.Either, nodes);

    internal static PatternNode Repeat(PatternNode node, int min, int max)
      => new PatternNode(PatternNodeKind.Repeat, new List<PatternNode> { node }) { Min = min, Max = max };

    internal static PatternNode Ahead(PatternNode node, bool isNegative)
      => new PatternNode(PatternNodeKind.Ahead, new List<PatternNode> { node }) { IsNegative = isNegative };

    internal static PatternNode Capture(PatternNode node, int index)
      => new PatternNode(PatternNodeKind.Capture, new List<PatternNode> { node }) { Min = index };
  }

  /// <summary>
  /// A string pattern as instructions for <see cref="PatternMatcher"/>, which
  /// follow ECMAScript's rules for the regular expression reference would have
  /// built: what's tried first, how a repeat stops, what a capture holds after
  /// one. .NET's own <c>Regex</c> differs on several of those, and a story's
  /// pattern could keep it busy for hours with nothing but a timeout exception
  /// to stop it.
  /// </summary>
  internal sealed class PatternProgram
  {
    internal enum Operation : byte
    {
      /// <summary>The pattern has matched.</summary>
      Done,
      Text,
      Set,

      /// <summary>As many of a set as there are, then fewer: from A to B of them.</summary>
      SetRun,

      /// <summary>As few characters within a line as will do, then more.</summary>
      AnyText,

      /// <summary>Goes on at A, and if that fails at B.</summary>
      Either,
      Jump,
      Start,
      End,

      /// <summary>Notes the position in register A.</summary>
      Mark,

      /// <summary>Matches what follows without moving, then goes on at A. B is 1 when it mustn't match.</summary>
      Ahead,

      /// <summary>Starts a repeat whose count is register A, and whose last position is the one after.</summary>
      RepeatStart,

      /// <summary>Goes round again or on, by the <see cref="Loop"/> numbered A.</summary>
      RepeatTest,

      /// <summary>Ends one round of the <see cref="Loop"/> numbered A.</summary>
      RepeatEnd
    }

    internal struct Instruction
    {
      internal Operation Operation;
      internal int A;
      internal int B;
      internal string Text;
      internal string Lower;
      internal PatternCharacters Set;
    }

    internal sealed class Loop
    {
      internal int Min;
      internal int Max;

      /// <summary>The register with the count. The next one holds where the round began.</summary>
      internal int Register;

      /// <summary>The <see cref="Operation.RepeatTest"/>, where a round ends up.</summary>
      internal int Test;

      /// <summary>Where the pattern goes on after the repeat.</summary>
      internal int Exit;

      /// <summary>The captures inside it, which each round forgets.</summary>
      internal int FirstCapture;
      internal int AfterCaptures;
    }

    internal readonly List<Instruction> Instructions = new List<Instruction>();
    internal readonly List<Loop> Loops = new List<Loop>();

    /// <summary>How many captures there are. Each has two registers, where it starts and ends, before the loops' ones.</summary>
    internal readonly int Captures;
    internal readonly int Registers;

    internal PatternProgram(PatternNode node)
    {
      Captures = CountCaptures(node);
      Registers = Captures * 2;
      int captures = 0;
      Write(node, ref captures, ref Registers);
      Add(Operation.Done);
    }

    private static int CountCaptures(PatternNode node)
    {
      int count = node.Kind == PatternNodeKind.Capture ? 1 : 0;
      for (int i = 0; i < node.Nodes.Count; i++) count += CountCaptures(node.Nodes[i]);
      return count;
    }

    private int Add(Operation operation, int a = 0, int b = 0)
    {
      Instructions.Add(new Instruction { Operation = operation, A = a, B = b });
      return Instructions.Count - 1;
    }

    private void Aim(int instruction, int a, int b)
    {
      var changed = Instructions[instruction];
      changed.A = a;
      changed.B = b;
      Instructions[instruction] = changed;
    }

    private void Write(PatternNode node, ref int captures, ref int registers)
    {
      switch (node.Kind)
      {
        case PatternNodeKind.Text:
          Instructions.Add(new Instruction { Operation = Operation.Text, Text = node.Text, Lower = node.Lower });
          return;
        case PatternNodeKind.Set:
          Instructions.Add(new Instruction { Operation = Operation.Set, Set = node.Set });
          return;
        case PatternNodeKind.AnyText:
          Instructions.Add(new Instruction { Operation = Operation.AnyText, Set = node.Set });
          return;
        case PatternNodeKind.Start: Add(Operation.Start); return;
        case PatternNodeKind.End: Add(Operation.End); return;
        case PatternNodeKind.Sequence:
          for (int i = 0; i < node.Nodes.Count; i++) Write(node.Nodes[i], ref captures, ref registers);
          return;
        case PatternNodeKind.Either:
          WriteEither(node, ref captures, ref registers);
          return;
        case PatternNodeKind.Capture:
          captures++;
          Add(Operation.Mark, node.Min * 2);
          Write(node.Nodes[0], ref captures, ref registers);
          Add(Operation.Mark, node.Min * 2 + 1);
          return;
        case PatternNodeKind.Ahead:
          int ahead = Add(Operation.Ahead);
          Write(node.Nodes[0], ref captures, ref registers);
          Add(Operation.Done);
          Aim(ahead, Instructions.Count, node.IsNegative ? 1 : 0);
          return;
        case PatternNodeKind.Repeat:
          WriteRepeat(node, ref captures, ref registers);
          return;
      }
    }

    private void WriteEither(PatternNode node, ref int captures, ref int registers)
    {
      var jumps = new List<int>(node.Nodes.Count);
      for (int i = 0; i < node.Nodes.Count; i++)
      {
        bool isLast = i == node.Nodes.Count - 1;
        int either = isLast ? -1 : Add(Operation.Either);
        Write(node.Nodes[i], ref captures, ref registers);
        if (isLast) break;
        jumps.Add(Add(Operation.Jump));
        Aim(either, either + 1, Instructions.Count);
      }
      for (int i = 0; i < jumps.Count; i++) Aim(jumps[i], Instructions.Count, 0);
    }

    private void WriteRepeat(PatternNode node, ref int captures, ref int registers)
    {
      var inner = node.Nodes[0];
      if (inner.Kind == PatternNodeKind.Set)
      {
        Instructions.Add(new Instruction { Operation = Operation.SetRun, A = node.Min, B = node.Max, Set = inner.Set });
        return;
      }
      var loop = new Loop { Min = node.Min, Max = node.Max, Register = registers, FirstCapture = captures };
      int number = Loops.Count;
      Loops.Add(loop);
      registers += 2;
      Add(Operation.RepeatStart, loop.Register);
      loop.Test = Add(Operation.RepeatTest, number);
      Write(inner, ref captures, ref registers);
      Add(Operation.RepeatEnd, number);
      loop.Exit = Instructions.Count;
      loop.AfterCaptures = captures;
    }
  }

  /// <summary>
  /// Runs a <see cref="PatternProgram"/> on one string. Choices still open are
  /// kept in a list rather than on the call stack, so no text is long enough to
  /// overflow it, and every step counts against a <see cref="ExpressionEvaluator.MatchWork"/>, so
  /// a pattern that would try every way of splitting a string stops. It then
  /// reads as no match, with the work's <c>TooDeep</c> set.
  /// </summary>
  internal sealed class PatternMatcher
  {
    /// <summary>Something to go back to: a choice left open, or a register's earlier value.</summary>
    private struct Open
    {
      internal OpenKind Kind;
      internal int A;
      internal int B;
      internal int C;
    }

    private enum OpenKind : byte
    {
      /// <summary>Go on at instruction A from position B.</summary>
      Choice,

      /// <summary>Go on at instruction A from one before position B, no further back than C.</summary>
      Shorter,

      /// <summary>Go on at instruction A from one after position B.</summary>
      Longer,

      /// <summary>Put B back in register A.</summary>
      Register
    }

    private readonly PatternProgram _program;
    private readonly string _text;
    private readonly ExpressionEvaluator.MatchWork _work;
    private readonly int[] _registers;
    private readonly List<Open> _open = new List<Open>();
    private int _origin;
    private bool _toEnd;

    internal PatternMatcher(PatternProgram program, string text, ExpressionEvaluator.MatchWork work)
    {
      _program = program;
      _text = text;
      _work = work;
      _registers = new int[program.Registers];
    }

    /// <summary>Where the last match starts.</summary>
    internal int Start { get; private set; }

    /// <summary>Where it ends.</summary>
    internal int End { get; private set; }

    /// <summary>What a capture of the last match holds, which is nothing when its part of the pattern wasn't used.</summary>
    internal string Capture(int index)
    {
      int start = _registers[index * 2];
      int end = _registers[index * 2 + 1];
      return start < 0 || end < start ? string.Empty : _text.Substring(start, end - start);
    }

    /// <summary>
    /// Finds the first match at or after <paramref name="from"/>.
    /// <paramref name="origin"/> is where the string counts as starting, for
    /// <c>(p-start:)</c>.
    /// </summary>
    internal bool Find(int origin, int from)
    {
      for (int i = from; i <= _text.Length; i++)
      {
        if (MatchAt(origin, i)) return true;
        if (_work.TooDeep) return false;
      }
      return false;
    }

    /// <summary>Whether the pattern matches from <paramref name="position"/> to the string's end.</summary>
    internal bool MatchesToEnd(int position)
    {
      _toEnd = true;
      bool matches = MatchAt(0, position);
      _toEnd = false;
      return matches;
    }

    /// <summary>Whether the pattern matches starting exactly at <paramref name="position"/>.</summary>
    internal bool MatchAt(int origin, int position)
    {
      _work.Step(_registers.Length / 16);
      _origin = origin;
      _open.Clear();
      for (int i = 0; i < _registers.Length; i++) _registers[i] = -1;
      int end = Run(0, position);
      if (end < 0) return false;
      Start = position;
      End = end;
      return true;
    }

    private void Remember(OpenKind kind, int a, int b, int c = 0)
    {
      _work.Step();
      _open.Add(new Open { Kind = kind, A = a, B = b, C = c });
    }

    private void SetRegister(int register, int value)
    {
      if (_registers[register] == value) return;
      if (_open.Count > 0) Remember(OpenKind.Register, register, _registers[register]);
      _registers[register] = value;
    }

    /// <summary>Runs from an instruction to its <c>Done</c>, returning the position there, or -1 when nothing matches.</summary>
    private int Run(int at, int position)
    {
      int floor = _open.Count;
      while (_work.Step())
      {
        var instruction = _program.Instructions[at];
        bool matched = true;
        switch (instruction.Operation)
        {
          case PatternProgram.Operation.Done:
            bool isWhole = at == _program.Instructions.Count - 1;
            matched = !_toEnd || !isWhole || position == _text.Length;
            if (matched) return position;
            break;
          case PatternProgram.Operation.Text:
            matched = MatchesText(ref instruction, position);
            position += instruction.Text.Length;
            at++;
            break;
          case PatternProgram.Operation.Set:
            matched = position < _text.Length && instruction.Set.Contains(_text[position]);
            position++;
            at++;
            break;
          case PatternProgram.Operation.SetRun:
            int length = RunLength(ref instruction, position);
            matched = length >= instruction.A;
            at++;
            if (length > instruction.A) Remember(OpenKind.Shorter, at, position + length, position + instruction.A);
            position += length;
            break;
          case PatternProgram.Operation.AnyText:
            at++;
            Remember(OpenKind.Longer, at, position);
            break;
          case PatternProgram.Operation.Either:
            Remember(OpenKind.Choice, instruction.B, position);
            at = instruction.A;
            break;
          case PatternProgram.Operation.Jump:
            at = instruction.A;
            break;
          case PatternProgram.Operation.Start:
            matched = position == _origin;
            at++;
            break;
          case PatternProgram.Operation.End:
            matched = position == _text.Length;
            at++;
            break;
          case PatternProgram.Operation.Mark:
            SetRegister(instruction.A, position);
            at++;
            break;
          case PatternProgram.Operation.Ahead:
            int open = _open.Count;
            bool found = Run(at + 1, position) >= 0;
            _open.RemoveRange(open, _open.Count - open);
            matched = found != (instruction.B == 1);
            at = instruction.A;
            break;
          case PatternProgram.Operation.RepeatStart:
            SetRegister(instruction.A, 0);
            at++;
            break;
          case PatternProgram.Operation.RepeatTest:
            at = NextRound(_program.Loops[instruction.A], at, position);
            break;
          case PatternProgram.Operation.RepeatEnd:
            // A round past the least that took nothing ends the repeat before it.
            var loop = _program.Loops[instruction.A];
            matched = position != _registers[loop.Register + 1] || _registers[loop.Register] <= loop.Min;
            at = loop.Test;
            break;
        }
        if (!matched && !GoBack(floor, ref at, ref position)) return -1;
      }
      return -1;
    }

    /// <summary>Starts another round of a repeat if it can have one, or leaves it. Returns the next instruction.</summary>
    private int NextRound(PatternProgram.Loop loop, int at, int position)
    {
      int count = _registers[loop.Register];
      if (count >= loop.Max) return loop.Exit;
      if (count >= loop.Min) Remember(OpenKind.Choice, loop.Exit, position);
      SetRegister(loop.Register, count + 1);
      SetRegister(loop.Register + 1, position);
      for (int i = loop.FirstCapture * 2; i < loop.AfterCaptures * 2; i++) SetRegister(i, -1);
      return at + 1;
    }

    /// <summary>Goes back to the last choice left open since <paramref name="floor"/>. False when there is none.</summary>
    private bool GoBack(int floor, ref int at, ref int position)
    {
      while (_open.Count > floor)
      {
        int last = _open.Count - 1;
        var open = _open[last];
        _open.RemoveAt(last);
        switch (open.Kind)
        {
          case OpenKind.Register:
            _registers[open.A] = open.B;
            continue;
          case OpenKind.Choice:
            at = open.A;
            position = open.B;
            return true;
          case OpenKind.Shorter:
            at = open.A;
            position = open.B - 1;
            if (position > open.C) Remember(OpenKind.Shorter, at, position, open.C);
            return true;
          case OpenKind.Longer:
            if (open.B >= _text.Length || !PatternNode.AnyText.Set.Contains(_text[open.B])) continue;
            at = open.A;
            position = open.B + 1;
            Remember(OpenKind.Longer, at, position);
            return true;
        }
      }
      return false;
    }

    private bool MatchesText(ref PatternProgram.Instruction instruction, int position)
    {
      string text = instruction.Text;
      if (position + text.Length > _text.Length) return false;
      _work.Step(text.Length / 16);
      if (instruction.Lower == null) return string.CompareOrdinal(_text, position, text, 0, text.Length) == 0;
      for (int i = 0; i < text.Length; i++)
      {
        char c = _text[position + i];
        if (c != text[i] && c != instruction.Lower[i]) return false;
      }
      return true;
    }

    private int RunLength(ref PatternProgram.Instruction instruction, int position)
    {
      int end = position;
      while (end < _text.Length && end - position < instruction.B && instruction.Set.Contains(_text[end])) end++;
      _work.Step(end - position);
      return end - position;
    }
  }
}
