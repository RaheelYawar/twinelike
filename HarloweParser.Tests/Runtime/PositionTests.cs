using System.Collections.Generic;
using Harlowe.Parsing;
using Harlowe.Tokens;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Computed positions, reference's <c>compilePropertyIndex</c> in
  /// <c>ts/internaltypes/varref.ts</c>: a string reads like the literal name
  /// (<c>$a's ("last")</c>), a negative number counts from the end, and an
  /// array of positions reads, writes or moves several at once. Every
  /// expected output was measured on real Harlowe 3.3.9; the bench's
  /// positions suite holds the same cases.
  /// </summary>
  public class PositionTests
  {
    private static BufferedRenderOutput RenderRaw(string source, HarloweProfile profile = null)
    {
      profile = profile ?? HarloweProfile.V3;
      var ast = new HarloweBodyParser().Parse(new HarloweTokenizer(profile).Tokenize(source));
      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);
      var ctx = new MacroContext { Store = new HarloweVariableStore(), Invoker = registry, Profile = profile };
      registry.Context = ctx;
      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, registry, ctx).Render(ast);
      return buf;
    }

    private static List<string> Errors(BufferedRenderOutput buf)
    {
      var errors = new List<string>();
      foreach (var entry in buf.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors.Add(entry.Content);
      return errors;
    }

    [Theory]
    // An array of positions reads an array of values, never flattened; a
    // string concatenates its characters.
    [InlineData("(print: (a:5,6)'s (a:1) is 5)", "false")]
    [InlineData("(print: (a:5,6)'s (a:1) is (a:5))", "true")]
    [InlineData("(print: \"abc\"'s (a:1) is \"a\")", "true")]
    [InlineData("(print: (a:(a:1,2),(a:3,4))'s (a:1,2)'s length)", "2")]
    [InlineData("(print: (a:5,6)'s (a:) is (a:))", "true")]
    [InlineData("(print: \"abc\"'s (a:) is \"\")", "true")]
    [InlineData("(print: (a:5,6)'s (a:\"length\"))", "2")]
    [InlineData("(print: (a:5,6)'s (a:\"1st\", 2))", "5,6")]
    [InlineData("(print: (a:5,6,7)'s (a:\"1sttolast\"))", "5,6,7")]
    [InlineData("(print: (a:5,6,7)'s (a:\"1sttolast\")'s length)", "1")]
    [InlineData("(print: (a:5,6,7)'s (a:1,2) contains 6)", "true")]
    [InlineData("(print: (a:5,6,7)'s (a:2,3)'s 1st)", "6")]
    [InlineData("(set: $a to (a:5,6,7))(set: $k to (a:1,3))(print: $a's $k)", "5,7")]
    [InlineData("(set: $a to (a:5,6,7))(print: $a's (a:1,2) is (a:5,6) and $a's (a:2) is 6)", "false")]
    [InlineData("(print: (dm:\"a\",1)'s (a:\"a\") is 1)", "false")]
    [InlineData("(print: (dm:\"a\",1,\"b\",2)'s (a:\"a\",\"b\") is (a:1,2))", "true")]
    [InlineData("(print: (dm:\"a\",1)'s (a:))", "")]
    // A negative number counts from the end.
    [InlineData("(print: (a:5,6)'s (-1))", "6")]
    [InlineData("(print: \"abc\"'s (-1))", "c")]
    // A string reads exactly like the name written out: ordinals ignore
    // case, "last" doesn't.
    [InlineData("(set: $a to (a:5,6,7))(print: $a's (\"lastto1st\"))", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(print: $a's (\"random\") is in $a)", "true")]
    [InlineData("(print: (a:5,6)'s 1ST)", "5")]
    [InlineData("(print: (ds:1,2)'s (\"length\"))", "2")]
    [InlineData("(print: (\"2nd\") of \"abc\")", "b")]
    [InlineData("(print: (a:5,6)'s (\"length\") + 1)", "3")]
    [InlineData("(print: (a:5,6,7)'s (range:1,2)'s 2nd)", "6")]
    // A name giving a number joins a string's characters as text, and any
    // value with properties takes an array of names.
    [InlineData("(print: \"abc\"'s (a: \"length\"))", "3")]
    [InlineData("(print: \"abc\"'s (a: 1, \"length\"))", "a3")]
    [InlineData("(print: red's (a: \"r\", \"g\"))", "230,25")]
    [InlineData("(print: (ds: 1, 2)'s (a: \"length\", \"length\"))", "2,2")]
    [InlineData("(print: (num-type _a)'s (a: \"name\", \"datatype\"))", "a,[the num datatype]")]
    [InlineData("(print: (a: 2, 1) is (a: 2, 1))(print: its (it))", "true1,2")]
    public void Read_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // A name in brackets is a value to evaluate, as in 3.3.9, so `(it)` names
    // what `it` holds and `(last)` is an error. An error shows as !.
    [InlineData("(set: $arr to (a: 5,6,7))(print: 1 < 3)(print: $arr's (it))", "true5")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: 2 < 3)(set: $arr's (it) to 9)(print: $arr)", "true5,9,7")]
    [InlineData("(set: $arr to (a: 5,6,7))(set: $a to 2)(print: 1 < 3)(put: $a into $arr's (it))(print: $arr)", "true2,6,7")]
    [InlineData("(set: $d to (dm: 'it', 4))(print: $d's (it))", "!")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: 2 < 3)(print: (it) of $arr)", "true6")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: 2 < 3)(move: $arr's (it) into $b)(print: $b) (print: $arr)", "true6 5,7")]
    [InlineData("(set: $d to (dm: 'name', 4))(print: $d's (name))", "!")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: $arr's (last))", "!")]
    [InlineData("(set: $s to 'abc')(print: 2 < 3)(print: $s's (it))", "trueb")]
    [InlineData("(print: 2 < 3)(print: (a: 5,6,7)'s (it))", "true6")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: 2 < 3)(print: $arr's ((it)))", "true6")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: $arr's (length))", "!")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: $arr's it)", "!")]
    [InlineData("(set: $d to (dm: 'it', 4))(print: $d's it)", "4")]
    [InlineData("(set: $arr to (a: 5,6,7))(print: 2 < 3)(print: $arr's (it)'s 1st)", "true!")]
    [InlineData("(set: $arr to (a: (a: 8, 9),6,7))(print: 1 < 3)(print: $arr's (it)'s 2nd)", "true9")]
    [InlineData("(set: $arr to (a: 5,6,7))(set: $n to 3)(print: $arr's ($n))", "7")]
    public void BracketedName_IsEvaluated(string source, string expected)
    {
      var shown = new System.Text.StringBuilder();
      foreach (var entry in RenderRaw(source).Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Text) shown.Append(entry.Content);
        else if (entry.Kind == BufferedRenderOutput.Kind.Error) shown.Append('!');
      Assert.Equal(expected, shown.ToString());
    }

    [Theory]
    [InlineData("(print: (a:5,6)'s (0))", "position 0")]
    [InlineData("(print: (a:5,6)'s (a:0))", "position 0")]
    // The ordinals 0th and 0thlast have reference's noZeroth wording.
    [InlineData("(print: (a:5,6)'s 0th)", "'0th' or '0thlast'")]
    [InlineData("(print: (a:5,6)'s 0thlast)", "'0th' or '0thlast'")]
    [InlineData("(print: \"ab\"'s 0th)", "'0th' or '0thlast'")]
    [InlineData("(print: (a:5,6)'s (a:\"0thlast\"))", "'0th' or '0thlast'")]
    [InlineData("(set: $a to (a: 5, 6))(move: $a's 0th into $b)", "'0th' or '0thlast'")]
    [InlineData("(set: $a to (a: 5, 6))(move: $a's (a: \"0thlast\") into $b)", "'0th' or '0thlast'")]
    [InlineData("(set: $a to (a: 5, 6))(set: $a's (0) to 9)", "position 0")]
    [InlineData("(set: $a to (a: 5, 6))(set: $a's (a: 0) to (a: 9))", "position 0")]
    [InlineData("(set: $s to \"ab\")(set: $s's (0) to \"z\")", "position 0")]
    [InlineData("(set: $a to (a: 5, 6))(move: $a's (0) into $b)", "position 0")]
    // Deliberate (#63): 3.3.9 reads 00th as the last item.
    [InlineData("(print: (a:5,6)'s (\"00th\"))", "'0th' or '0thlast'")]
    [InlineData("(print: (a:5,6)'s (1.5))", "")]
    [InlineData("(print: (a:5,6)'s (-1.5))", "")]
    [InlineData("(print: (a:5,6)'s (a:3))", "")]
    [InlineData("(print: (a:5,6)'s (-3))", "")]
    [InlineData("(print: (dm:\"a\",1,\"b\",2)'s (a:\"a\",\"c\"))", "")]
    [InlineData("(print: (a:5,6)'s (\"Last\"))", "You can only access position strings/numbers")]
    [InlineData("(print: (a:5,6)'s (\"1\"))", "You can only access position strings/numbers")]
    [InlineData("(print: (a:5,6)'s LAST)", "")]
    [InlineData("(print: (a:5,6,7)'s (a:1,(a:2)))", "not an array")]
    [InlineData("(print: (a:5,6,7)'s (a:true))", "not the boolean value 'true'")]
    [InlineData("(set: $a to (a:5,6,7))(print: (a:1,2) of $a's length)", "")]
    public void Read_Errors(string source, string message)
    {
      var buf = RenderRaw(source);
      var errors = Errors(buf);
      Assert.Single(errors);
      Assert.Contains(message, errors[0]);
      Assert.Equal("", buf.Text);
    }

    [Theory]
    // Values zip onto positions in order: extras are ignored, a repeated
    // position takes the last, a string spreads into its characters.
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:-1) to (a:0))(print: $a)", "5,6,0")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,1) to (a:8,9))(print: $a)", "9,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to (a:8,9,10))(print: $a)", "8,9,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to \"xy\")(print: $a)", "x,y,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:\"last\",\"1st\") to (a:8,9))(print: $a)", "9,6,8")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:-1, 1) to (a:8,9))(print: $a)", "9,6,8")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:) to (a:))(print: $a)", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(put: (a:1,2) into $a's (a:2,3))(print: $a)", "5,1,2")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:\"random\") to (a:0))(print: $a contains 0)", "true")]
    // Positions may append, in any order, as long as they leave no hole.
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:4) to (a:8))(print: $a)", "5,6,7,8")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:4,5) to (a:8,9))(print: $a)", "5,6,7,8,9")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:5,4) to (a:8,9))(print: $a)", "5,6,7,9,8")]
    // A value that isn't a sequence writes nothing, silently.
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to 0)(print: $a)", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to (dm:\"x\",1))(print: $a)", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to (ds:8,9))(print: $a)", "5,6,7")]
    [InlineData("(set: $d to (dm:\"a\",1))(set: $d's (a:\"a\") to 0)(print: $d's a)", "1")]
    // `it` is the values at the positions.
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to it)(print: $a)", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to (a:8,9))(print: it)", "5,6")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to it + (a:0))(print: $a)", "5,6,7")]
    // Strings take a string exactly as long as the positions.
    [InlineData("(set: $a to \"abc\")(set: $a's (a:-1) to \"z\")(print: $a)", "abz")]
    [InlineData("(set: $a to \"abc\")(set: $a's (a:1,1) to \"xy\")(print: $a)", "ybc")]
    [InlineData("(set: $a to \"abc\")(set: $a's (a:) to \"\")(print: $a)", "abc")]
    // Datamaps can gain names.
    [InlineData("(set: $d to (dm:\"a\",1,\"b\",2))(set: $d's (a:\"a\",\"b\") to (a:8,9))(print: $d's a)(print: $d's b)", "89")]
    [InlineData("(set: $d to (dm:\"a\",1))(set: $d's (a:\"a\",\"c\") to (a:8,9))(print: $d's c)", "9")]
    // Mid-chain, the change is written back through the positions.
    [InlineData("(set: $a to (a:(a:1,2),(a:3,4)))(set: $a's 1st's (a:1,2) to (a:8,9))(print: $a)", "8,9,3,4")]
    [InlineData("(set: $a to (a:(a:1,2),(a:3,4)))(set: $a's (a:1,2)'s 1st to 0)(print: $a)", "0,3,4")]
    [InlineData("(set: $a to (a:(a:1,2),(a:3,4)))(set: $a's (\"1st\")'s 2nd to 0)(print: $a)", "1,0,3,4")]
    // Reading positions copies them.
    [InlineData("(set: $a to (a:5,6,7))(set: $b to $a's (a:1,2))(set: $b's 1st to 0)(print: $a)", "5,6,7")]
    // A computed name or negative number writes like its literal.
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (\"last\") to 0)(print: $a)", "5,6,0")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (\"1ST\") to 0)(print: $a)", "0,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (-1) to 0)(print: $a)", "5,6,0")]
    // A value that isn't an array or string goes whole into an array's one
    // position, and sets nothing at several, or at a datamap's names.
    [InlineData("(set: $a to (a: 5, 6))(set: $a's (a: 1) to 0)(print: $a)", "0,6")]
    [InlineData("(set: $a to (a: 5, 6))(set: $a's (a: \"last\") to 0)(print: $a)", "5,0")]
    [InlineData("(set: $a to (a: 5, 6))(set: $a's (a: 3) to 0)(print: $a)", "5,6,0")]
    [InlineData("(set: $a to (a: (a: 5, 6)))(set: $a's 1st's (a: 1) to 0)(print: $a)", "0,6")]
    [InlineData("(set: $a to (a: 5, 6))(put: 0 into $a's (a: 2))(print: $a)", "5,0")]
    [InlineData("(set: $a to (a: 5, 6, 7))(set: $a's (a: 1, 2) to 0)(print: $a)", "5,6,7")]
    [InlineData("(set: $d to (dm: \"a\", 1))(set: $d's (a: \"a\") to 0)(print: $d's a)", "1")]
    [InlineData("(set: $s to \"abc\")(set: $s's (a: 1, 2)'s 1st to \"z\")(print: $s)", "zbc")]
    [InlineData("(set: $d to (dm: \"a\", (a: 1), \"b\", (a: 2)))(set: $d's (a: \"a\", \"b\")'s 1st to 9)(print: $d's a)", "9")]
    [InlineData("(set: $d to (dm: \"it\", 1, \"x\", 2))(print: \"x\" is \"x\")(set: $d's (it) to 9)(print: $d's x)", "true9")]
    public void Write_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    [InlineData("(set: $a to \"abc\")(set: $a's (a:1,3) to (a:\"x\",\"y\"))(print: $a)", "non-string value", "abc")]
    [InlineData("(set: $a to \"abc\")(set: $a's (a:1,2) to (a:\"x\",\"yz\"))(print: $a)", "non-string value", "abc")]
    [InlineData("(set: $a to \"abc\")(set: $a's (a:1,3) to \"x\")(print: $a)", "is not the right length", "abc")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (\"length\") to 0)(print: $a)", "length", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:\"length\") to (a:8))(print: $a)", "length", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,\"length\") to (a:8,9))(print: $a)", "length", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,\"some\") to (a:8,9))(print: $a)", "some", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (\"2ndtolast\") to (a:1,2))(print: $a)", "", "5,6,7")]
    [InlineData("(set: $d to (dm:\"a\",1))(set: $d's (a:1) to (a:8))(print: $d's a)", "", "1")]
    // Deliberate: 3.3.9 writes JavaScript's undefined into the second
    // position, and leaves a hole for a position past the end.
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:1,2) to (a:8))(print: $a)", "because it has only 1 value", "5,6,7")]
    [InlineData("(set: $a to (a:5,6,7))(set: $a's (a:5) to (a:8))(print: $a)", "out of range", "5,6,7")]
    [InlineData("(set: $a to (a: 5, 6))(set: $a's (a: 4) to 0)(print: $a)", "out of range", "5,6")]
    // A write that changes nothing still refuses a constant and an
    // unstorable value, and 0thlast names no position.
    [InlineData("(set: const-type $a to (a: 5, 6, 7))(set: $a's (a: 1, 2) to 0)(print: $a)", "restricted to a constant value", "5,6,7")]
    [InlineData("(set: const-type $d to (dm: \"a\", 1))(set: $d's (a: \"a\") to 0)(print: $d's a)", "restricted to a constant value", "1")]
    [InlineData("(set: $a to (a: 5, 6, 7))(set: $a's (a: 1, 2) to $a's some)(print: $a)", "can't be stored", "5,6,7")]
    [InlineData("(set: $a to (a: 5, 6, 7))(set: $a's (\"0thlast\") to 9)(print: $a)", "'0th' or '0thlast'", "5,6,7")]
    [InlineData("(set: $a to (a: 5, 6, 7))(set: $a's (a: \"0thlast\") to (a: 9))(print: $a)", "'0th' or '0thlast'", "5,6,7")]
    [InlineData("(set: $a to (a: 5, 6, 7))(set: $a's 0thlast to 9)(print: $a)", "'0th' or '0thlast'", "5,6,7")]
    public void Write_Errors(string source, string message, string expected)
    {
      var buf = RenderRaw(source);
      var errors = Errors(buf);
      Assert.Single(errors);
      Assert.Contains(message, errors[0]);
      Assert.Equal(expected, buf.Text);
    }

    [Theory]
    // Moving positions deletes each distinct one, as reference's delete()
    // does, and the destination gets every value in the order asked.
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (a:3,1) into $b)(print: $a)/(print: $b)", "6/7,5")]
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (a:1,1) into $b)(print: $a)/(print: $b)", "6,7/5,5")]
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (a:-1,1) into $b)(print: $a)/(print: $b)", "6/7,5")]
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (a:) into $b)(print: $a)/(print: $b)", "5,6,7/")]
    [InlineData("(set: $a to \"abc\")(move: $a's (a:1,3) into $b)(print: $a)/(print: $b)", "b/ac")]
    [InlineData("(set: $a to \"abc\")(move: $a's (a:-1,1,-3) into $b)(print: $a)/(print: $b)", "b/caa")]
    [InlineData("(set: $d to (dm:\"a\",1,\"b\",2,\"c\",3))(move: $d's (a:\"a\",\"c\") into $b)(print: $b)/(print: (dm-names: $d))", "1,3/b")]
    [InlineData("(set: $d to (dm:\"a\",1,\"b\",2))(move: $d's (a:\"a\",\"a\") into $b)(print: $b)/(print: (dm-names: $d))", "1,1/b")]
    [InlineData("(set: $a to (a:(a:1,2),(a:3,4)))(move: $a's 1st's (a:1) into $b)(print: $a)/(print: $b)", "2,3,4/1")]
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (-1) into $b)(print: $a)/(print: $b)", "5,6/7")]
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (\"last\") into $b)(print: $a)/(print: $b)", "5,6/7")]
    // Reference sorts the positions once, then counts each from-end one
    // against what's left.
    [InlineData("(set: $a to (a: 5, 6, 7))(move: $a's (a: -1, -2) into $b)(print: $a)/(print: $b)", "6/7,6")]
    [InlineData("(set: $a to (a: 5, 6, 7))(move: $a's (a: 3, -1) into $b)(print: $a)/(print: $b)", "5/7,7")]
    [InlineData("(set: $a to (a: 5, 6, 7))(move: $a's (a: -3, 1) into $b)(print: $a)/(print: $b)", "7/5,5")]
    [InlineData("(set: $a to \"abcd\")(move: $a's (a: \"last\", \"2ndlast\") into $b)(print: $a)/(print: $b)", "ac/dc")]
    [InlineData("(set: $a to \"abcde\")(move: $a's (a: -1, -2, -3) into $b)(print: $a)/(print: $b)", "bd/edc")]
    [InlineData("(set: $a to (a: 5, 6, 7))(move: $a's (a: -1, 1) into $a's 4th)(print: $a)", "6,7")]
    [InlineData("(set: $c to red)(move: $c's (\"r\") into $x)(print: $x)", "230")]
    [InlineData("(set: $c to red)(move: $c's (a: \"r\", \"g\") into $x)(print: $x)", "230,25")]
    [InlineData("(set: $d to (ds: 1, 2))(move: $d's (a: \"length\", \"length\") into $x)(print: $x)/(print: $d's length)", "2,2/2")]
    [InlineData("(set: $c to red)(print: \"r\" is \"r\")(move: $c's (it) into $x)(print: $x)", "true230")]
    [InlineData("(set: $d to (dm: \"it\", 1, \"x\", 2))(print: \"x\" is \"x\")(move: $d's (it) into $b)(print: $b)", "true2")]
    // These only copy: a length, a range, positions mid-chain, or a
    // destructuring pattern.
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (a:\"length\") into $b)(print: $a)/(print: $b)", "5,6,7/3")]
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (a:\"2ndtolast\") into $b)(print: $a)/(print: $b)", "5,6,7/6,7")]
    [InlineData("(set: $a to (a:(a:1,2),(a:3,4)))(move: $a's (a:1,2)'s 1st into $b)(print: $a)/(print: $b)", "1,2,3,4/1,2")]
    [InlineData("(set: $a to (a:5,6,7))(move: $a's (a:1,2) into (a: _x, _y))(print: $a)/(print: _x)", "5,6,7/5")]
    public void Move_MatchesHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Fact]
    public void Move_OutOfRange_ErrorsAndMovesNothing()
    {
      var buf = RenderRaw("(set: $a to (a:5,6,7))(move: $a's (a:1,5) into $b)(print: $a)/(print: $b)");
      Assert.Single(Errors(buf));
      Assert.Equal("5,6,7/0", buf.Text);
    }

    [Fact]
    public void DeterminerAmongPositions_Errors()
    {
      // Deliberate: 3.3.9 puts the determiner object itself in the array,
      // where it prints as junk.
      var buf = RenderRaw("(set: $a to (a:5,6,7))(print: $a's (a:1,\"some\"))");
      var errors = Errors(buf);
      Assert.Single(errors);
      Assert.Contains("as one of several values", errors[0]);
    }

    // A string's positions count characters, so a character outside the
    // Basic Multilingual Plane (here U+1F600, two UTF-16 code units) is one.
    private const string Smile = "\uD83D\uDE00";

    [Theory]
    [InlineData("(print: \"a" + Smile + "b\"'s (a:2,3))", Smile + "b")]
    [InlineData("(print: \"a" + Smile + "b\"'s (-2))", Smile)]
    [InlineData("(set: $s to \"a" + Smile + "b\")(set: $s's (a:1,2) to \"xy\")(print: $s)", "xyb")]
    [InlineData("(set: $s to \"a" + Smile + "b\")(move: $s's (a:2,-1) into $b)(print: $s)/(print: $b)", "a/" + Smile + "b")]
    public void AstralCharacters_MatchHarlowe(string source, string expected)
    {
      var buf = RenderRaw(source);
      Assert.Empty(Errors(buf));
      Assert.Equal(expected, buf.Text);
    }

    [Fact]
    public void AstralReplacement_IsMeasuredInCharacters()
    {
      // Deliberate: 3.3.9 measures the value in UTF-16 code units, so it
      // refuses the first and writes undefined into the second position of
      // the second.
      var one = RenderRaw("(set: $s to \"abc\")(set: $s's 1st to \"" + Smile + "\")(print: $s)");
      Assert.Empty(Errors(one));
      Assert.Equal(Smile + "bc", one.Text);
      var two = RenderRaw("(set: $s to \"abc\")(set: $s's (a:1,2) to \"" + Smile + "\")(print: $s)");
      var errors = Errors(two);
      Assert.Single(errors);
      Assert.Contains("is not the right length", errors[0]);
      Assert.Equal("abc", two.Text);
    }

    [Fact]
    public void ManyPositions_InALongString()
    {
      // Each string step splits once, so this is linear in the positions.
      var buf = RenderRaw("(set: $s to (str-repeated: 20000, \"ab\"))(move: $s's (range: 1, 40000) into $b)(print: $b's length)/(print: $s's length)");
      Assert.Empty(Errors(buf));
      Assert.Equal("40000/0", buf.Text);
    }

    [Fact]
    public void ManyRandomPositions_InALongString()
    {
      var buf = RenderRaw("(set: $s to (str-repeated: 20000, \"ab\"))(print: ($s's (repeated: 20000, \"random\"))'s length)");
      Assert.Empty(Errors(buf));
      Assert.Equal("20000", buf.Text);
    }

    [Fact]
    public void ComputedAny_FollowsProfile()
    {
      const string source = "(set: $a to (a:5,6,7))(print: $a's (\"any\") is 5)";
      var v3 = RenderRaw(source, HarloweProfile.V3);
      Assert.Empty(Errors(v3));
      Assert.Equal("true", v3.Text);
      Assert.Single(Errors(RenderRaw(source, HarloweProfile.V4)));
    }
  }
}
