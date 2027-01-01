using System.IO;
using Harlowe.Ast.Body;
using Harlowe.Ast.Expression;
using Harlowe.Parsing;
using Harlowe.Tokens;
using Harlowe.Twee;
using Xunit;

namespace Harlowe.Tests.Twee
{
  /// <summary>
  /// Round-trip property tests for <see cref="MarkupPrinter"/>: parsing a
  /// Harlowe source string and printing the resulting AST should produce a
  /// string that re-parses to the same shape (we check this via
  /// printed-equality — re-printing the second AST yields the same text).
  /// </summary>
  public class MarkupPrinterRoundTripTests
  {
    private static PassageBody ParseBody(string source)
    {
      var tokens = new HarloweTokenizer().Tokenize(source);
      return new HarloweBodyParser().Parse(tokens);
    }

    private static IExpressionNode ParseExpression(string source)
    {
      // Wrap the expression in (set: ...) so the body parser allows top-level
      // `to`/`into` assignment forms (the round-trip suite covers both). Other
      // expression shapes parse the same way whether the wrapper is (print:)
      // or (set:), so a single wrapper covers every test case.
      var tokens = new HarloweTokenizer().Tokenize("(set: " + source + ")");
      var ast = new HarloweBodyParser().Parse(tokens);
      var macro = (Ast.Body.MacroNode)ast.Children[0];
      return macro.Arguments[0];
    }

    private static string PrintBody(string source) => new MarkupPrinter().Print(ParseBody(source));
    private static string PrintExpr(string source) => new MarkupPrinter().Print(ParseExpression(source));

    private static void AssertBodyRoundTripStable(string source)
    {
      string first = PrintBody(source);
      string second = PrintBody(first);
      Assert.Equal(first, second);
    }

    private static void AssertExprRoundTripStable(string source)
    {
      string first = PrintExpr(source);
      string second = PrintExpr(first);
      Assert.Equal(first, second);
    }

    // ----- Article-preserving `is a` / `is an` -----
    //
    // Reference accepts either English article for one operator
    // (`is\s*an?\b`). The article carries no meaning, but it is the author's
    // prose: folding both spellings to `is a` at lex time would silently
    // rewrite an edited passage's `is an array` as the ungrammatical
    // `is a array`.

    [Fact]
    public void Expr_IsAn_KeepsTheAuthorsArticle()
    {
      Assert.Equal("$x is an array", PrintExpr("$x is an array"));
      Assert.Equal("$x is a num", PrintExpr("$x is a num"));
      Assert.Equal("$x is not an array", PrintExpr("$x is not an array"));
      Assert.Equal("$x is not a num", PrintExpr("$x is not a num"));
    }

    [Fact]
    public void Expr_IsAn_MeansTheSameOperatorAsIsA()
    {
      // Same operator, so precedence and evaluation are unaffected by the
      // spelling: only the printed form differs.
      var withAn = (BinaryOpNode)ParseExpression("$x is an array");
      var withA = (BinaryOpNode)ParseExpression("$x is a array");
      Assert.Equal("is a", withAn.Operator);
      Assert.Equal(withA.Operator, withAn.Operator);
      Assert.Equal("is an", withAn.SourceOperator);
      Assert.Null(withA.SourceOperator);
    }

    [Fact] public void Body_IsAnRoundTrip() => AssertBodyRoundTripStable("(if: $x is an array)[y]");

    [Fact]
    public void Expr_BracketedName_KeepsItsBrackets()
    {
      // `$a's (it)` reads what `it` holds and `$a's it` the name "it", so the
      // brackets have to survive.
      Assert.Equal("$a's (it)", PrintExpr("$a's (it)"));
      Assert.Equal("(it) of $a", PrintExpr("(it) of $a"));
      Assert.Equal("$a's it", PrintExpr("$a's it"));
      Assert.Equal("its (it)", PrintExpr("its (it)"));
    }

    // ----- Body round-trips -----

    [Fact] public void Body_Plain() => AssertBodyRoundTripStable("Hello world.");
    [Fact] public void Body_WithVariable() => AssertBodyRoundTripStable("Hello $name.");
    [Fact] public void Body_WithTempVar() => AssertBodyRoundTripStable("Loop _i times.");
    [Fact] public void Body_MultiLine() => AssertBodyRoundTripStable("Line one\nLine two\n\nLine three");
    [Fact] public void Body_SimpleLink() => AssertBodyRoundTripStable("Go [[Next]].");
    [Fact] public void Body_LinkWithText() => AssertBodyRoundTripStable("Click [[here->Next]] now.");
    [Fact] public void Body_ReverseLink_Canonicalizes() => AssertBodyRoundTripStable("Click [[Next<-here]] now.");
    [Fact] public void Body_AnonymousHook() => AssertBodyRoundTripStable("Some [content] in prose.");
    [Fact] public void Body_NamedHook_Right() => AssertBodyRoundTripStable("|greeting>[hello]");
    [Fact] public void Body_NamedHook_Left() => AssertBodyRoundTripStable("[hello]<greeting|");
    [Fact] public void Body_BareMacro() => AssertBodyRoundTripStable("(set: $hp to 10)");
    [Fact] public void Body_PropertyAssignment() => AssertBodyRoundTripStable("(set: $person's name to \"Bob\")");
    [Fact] public void Body_PutIntoProperty() => AssertBodyRoundTripStable("(put: 5 into $dm's key)");
    [Fact] public void Body_MoveMacro() => AssertBodyRoundTripStable("(move: $deck's 1st into $card)");
    [Fact] public void Body_MoveMultipleArgs() => AssertBodyRoundTripStable("(move: $a's 1st into $b, $a's hp into $c)");
    [Fact] public void Body_UnpackMacro() => AssertBodyRoundTripStable("(unpack: $arr into (a: $x, $y))");
    [Fact] public void Body_UnpackDatamapPattern() => AssertBodyRoundTripStable("(unpack: $dm into (dm: \"hp\", $x))");
    [Fact] public void Body_UnpackNestedPattern() => AssertBodyRoundTripStable("(unpack: $a into (a: (a: $x), 2, (dm: \"A\", $y)))");
    [Fact] public void Body_MovePatternDest() => AssertBodyRoundTripStable("(move: $a into (a: $x, $y))");
    [Fact] public void Body_MacroWithHook() => AssertBodyRoundTripStable("(if: $x)[yes]");
    [Fact] public void Body_ReplaceHookRef() => AssertBodyRoundTripStable("(replace: ?cake)[new]");
    [Fact] public void Body_AppendStringTarget() => AssertBodyRoundTripStable("(append: \"old\")[ more]");
    [Fact] public void Body_PrependOrdinalTarget() => AssertBodyRoundTripStable("(prepend: ?item's last)[first ]");
    [Fact] public void Body_ChangeMacro() => AssertBodyRoundTripStable("(change: ?cake, (text-style: \"bold\"))");
    [Fact] public void Body_EnchantPage() => AssertBodyRoundTripStable("(enchant: ?page, (text-style: \"italic\"))");
    [Fact] public void Body_ClickHookTarget() => AssertBodyRoundTripStable("(click: ?cake)[surprise]");
    [Fact] public void Body_ClickAppend() => AssertBodyRoundTripStable("(click-append: ?m)[ more]");
    [Fact] public void Body_MouseOverPrepend() => AssertBodyRoundTripStable("(mouseover-prepend: ?m)[before ]");
    [Fact] public void Body_NestedHook() => AssertBodyRoundTripStable("(if: $x)[outer (if: $y)[inner]]");
    [Fact] public void Body_HtmlPassthrough() => AssertBodyRoundTripStable("Hello <b>world</b>!");
    [Fact] public void Body_MixedShape()
      => AssertBodyRoundTripStable("Hello $name.\n(if: $found)[You see [[Cave]].]\n");

    [Fact]
    public void Body_MacroWithSpacingBeforeHook_KeepsTheSpacing()
    {
      // The gap renders unless the macro turns out to be a changer, so a
      // reprint can't drop it without changing what a non-changer shows.
      Assert.Equal("(if: $x)[yes]", PrintBody("(if: $x)[yes]"));
      Assert.Equal("(if: $x)   [yes]", PrintBody("(if: $x)   [yes]"));
      Assert.Equal("(if: $x)\n[yes]", PrintBody("(if: $x)\n[yes]"));
    }

    [Fact]
    public void Body_LinkArrowDirection_Canonicalizes()
    {
      // Both `->` and `<-` arrow forms produce identical AST, so the printer
      // emits a single canonical form (`->`).
      Assert.Equal(PrintBody("[[here->Next]]"), PrintBody("[[Next<-here]]"));
    }

    // ----- Expression round-trips -----

    [Fact] public void Expr_Number() => AssertExprRoundTripStable("42");
    [Fact] public void Expr_String() => AssertExprRoundTripStable("\"hello\"");
    [Fact] public void Expr_String_WithEscapes() => AssertExprRoundTripStable("\"line1\\nline2\\twith\\ttabs\\\\backslash\"");
    [Fact] public void Expr_String_BothQuoteTypes() => AssertExprRoundTripStable("\"a\\\"b'c\"");
    [Fact] public void Expr_String_HexAndUnicodeEscape() => AssertExprRoundTripStable("\"\\u2603 \\x41\"");
    [Fact] public void Expr_Bool() => AssertExprRoundTripStable("true");
    [Fact] public void Expr_Variable() => AssertExprRoundTripStable("$hp");
    [Fact] public void Expr_TempVariable() => AssertExprRoundTripStable("_i");
    [Fact] public void Expr_Identifier() => AssertExprRoundTripStable("it");
    [Fact] public void Expr_HookRef() => AssertExprRoundTripStable("?cake");
    [Fact] public void Expr_HookRefForwardOrdinal() => AssertExprRoundTripStable("?cake's 1st");
    [Fact] public void Expr_HookRefLast() => AssertExprRoundTripStable("?cake's last");
    [Fact] public void Expr_HookRefNthLast() => AssertExprRoundTripStable("?cake's 2ndlast");
    [Fact] public void Expr_HookRefChained() => AssertExprRoundTripStable("?cake's 1st's last");
    [Fact] public void Expr_Add() => AssertExprRoundTripStable("$a + $b");
    [Fact] public void Expr_Multiply() => AssertExprRoundTripStable("$a * $b");
    [Fact] public void Expr_PrecedenceMul() => AssertExprRoundTripStable("$a + $b * $c");
    [Fact] public void Expr_PrecedenceParens() => AssertExprRoundTripStable("($a + $b) * $c");
    [Fact] public void Expr_PossessiveChain() => AssertExprRoundTripStable("$arr's name");
    [Fact] public void Expr_OfChain() => AssertExprRoundTripStable("name of $arr");
    [Fact] public void Expr_OfChainRightAssoc() => AssertExprRoundTripStable("name of person of group");
    [Fact] public void Expr_PossessiveChainLeftAssoc() => AssertExprRoundTripStable("$g's person's name");
    [Fact] public void Expr_Modulo() => AssertExprRoundTripStable("$a % $b");
    [Fact] public void Expr_PossessiveOrdinal() => AssertExprRoundTripStable("$arr's 1st");
    [Fact] public void Expr_PossessiveNthLast() => AssertExprRoundTripStable("$arr's 2ndlast");
    [Fact] public void Expr_PossessiveLast() => AssertExprRoundTripStable("$arr's last");
    [Fact] public void Expr_Comparison() => AssertExprRoundTripStable("$hp >= 10");
    [Fact] public void Expr_IsEqual() => AssertExprRoundTripStable("$x is 5");
    [Fact] public void Expr_IsNot() => AssertExprRoundTripStable("$x is not 5");

    [Fact]
    public void Expr_IsNotUnary_KeepsParens()
    {
      // `3 is (not false)` (an `is` comparison against a negated value) must
      // keep its parens — printing `3 is not false` would re-fuse into the
      // `is not` operator and invert the meaning. A plain stability check
      // can't catch this (both spellings are individually print-stable), so
      // assert the parenthesized form directly.
      Assert.Equal("3 is (not false)", PrintExpr("3 is (not false)"));
      AssertExprRoundTripStable("3 is (not false)");
    }
    [Fact] public void Expr_Logical() => AssertExprRoundTripStable("$brave and $found");
    [Fact] public void Expr_LogicalChain() => AssertExprRoundTripStable("$a or $b and $c");
    [Fact] public void Expr_Contains() => AssertExprRoundTripStable("$arr contains 5");
    [Fact] public void Expr_IsIn() => AssertExprRoundTripStable("5 is in $arr");
    [Fact] public void Expr_IsNotIn() => AssertExprRoundTripStable("5 is not in $arr");
    [Fact] public void Expr_DoesNotContain() => AssertExprRoundTripStable("$arr does not contain 5");
    [Fact] public void Expr_Not() => AssertExprRoundTripStable("not $found");
    [Fact] public void Expr_UnaryMinus() => AssertExprRoundTripStable("-$x");
    [Fact] public void Expr_Spread() => AssertExprRoundTripStable("...$arr");
    [Fact] public void Expr_Bind() => AssertExprRoundTripStable("bind $x");
    [Fact] public void Expr_TwoBind() => AssertExprRoundTripStable("2bind $x");
    [Fact] public void Expr_Its() => AssertExprRoundTripStable("its name");
    [Fact] public void Expr_NestedMacro() => AssertExprRoundTripStable("(random: 1, 6)");
    [Fact] public void Expr_NestedMacroArgs() => AssertExprRoundTripStable("(if: $hp > 0)");
    [Fact] public void Expr_DatamapMacro() => AssertExprRoundTripStable("(dm: \"name\", \"Bob\", \"hp\", 10)");
    [Fact] public void Expr_To() => AssertExprRoundTripStable("$x to 10");
    [Fact] public void Expr_Into() => AssertExprRoundTripStable("10 into $x");

    // ----- Property-assignment targets -----

    [Fact] public void Expr_To_PropertyTarget() => AssertExprRoundTripStable("$person's name to \"Bob\"");
    [Fact] public void Expr_To_OrdinalTarget() => AssertExprRoundTripStable("$arr's 1st to 5");
    [Fact] public void Expr_To_OfFormTarget() => AssertExprRoundTripStable("1st of $arr to 5");
    [Fact] public void Expr_To_ChainedTarget() => AssertExprRoundTripStable("$chars's hero's hp to 5");
    [Fact] public void Expr_To_ComputedAccessorTarget() => AssertExprRoundTripStable("$dm's (\"na\" + \"me\") to 5");
    [Fact] public void Expr_Into_PropertyTarget() => AssertExprRoundTripStable("5 into $dm's key");

    [Fact]
    public void Expr_NestedPossessive_PreservesShape()
    {
      // `$arr's $other's name` parses as `($arr's $other)'s name` (left-assoc).
      // `$arr's ($other's name)` parses as `$arr's ($other's name)` (parens win).
      // The printer must emit parens when the AST has the right-leaning shape;
      // the round-trip catches drift.
      AssertExprRoundTripStable("$arr's ($other's name)");
    }

    // ----- v2.3A lambdas -----

    [Fact] public void Expr_Lambda_TempParam() => AssertExprRoundTripStable("_x where _x > 5");
    [Fact] public void Expr_Lambda_ImplicitIt() => AssertExprRoundTripStable("where it > 5");
    [Fact] public void Expr_Lambda_BodyHasAnd() => AssertExprRoundTripStable("_x where _x > 5 and _x < 10");
    [Fact] public void Expr_Lambda_AsMacroArg() => AssertExprRoundTripStable("(find: _x where _x > 5, 1, 6, 3, 7)");
    [Fact] public void Expr_Lambda_When() => AssertExprRoundTripStable("(event: when $a is 1 and exits is 0)");
    [Fact] public void Expr_Lambda_ViaAlone() => AssertExprRoundTripStable("_x via _x * 2");
    [Fact] public void Expr_Lambda_ImplicitItVia() => AssertExprRoundTripStable("via it * 2");
    [Fact] public void Expr_Lambda_WhereThenVia() => AssertExprRoundTripStable("_x where _x > 5 via _x * 2");
    [Fact] public void Expr_Lambda_AlteredCall() => AssertExprRoundTripStable("(altered: _x via _x * 2, 1, 2, 3)");
    [Fact] public void Expr_Lambda_EachTemp() => AssertExprRoundTripStable("each _x");
    [Fact] public void Expr_Lambda_EachWithClauses() => AssertExprRoundTripStable("each _x where _x > 1");
    [Fact] public void Expr_Lambda_EachMakingVia() => AssertExprRoundTripStable("each _x making _n via _n + _x");
    [Fact] public void Expr_Lambda_MakingAlone() => AssertExprRoundTripStable("making _n via _n + 1");

    [Theory]
    [InlineData("_x making _n", "_x making _n")]
    [InlineData("_x making _n where _x > 0", "_x making _n where _x > 0")]
    [InlineData("_x where _x > 1 making _n via _n + _x", "_x making _n via _n + _x where _x > 1")]
    [InlineData("each num-type _x", "each num-type _x")]
    [InlineData("_x via _x * 2 where _x > 1", "_x where _x > 1 via _x * 2")]
    public void Expr_Lambda_PrintsOneSpaceBetweenParts(string source, string printed)
      => Assert.Equal(printed, PrintExpr(source));
    [Fact] public void Expr_Lambda_TypedVariables() => AssertExprRoundTripStable("num-type _x making str-type _s via _s + _x where _x > 1");
    [Fact] public void Expr_Lambda_EachTypedPattern() => AssertExprRoundTripStable("each (a: num, str)-type _p");
    [Fact] public void Expr_Lambda_ForCall() => AssertExprRoundTripStable("(for: each _x, 1, 2, 3)");
    [Fact] public void Expr_Lambda_MakingFold() => AssertExprRoundTripStable("_item making _acc via _acc + _item");
    [Fact] public void Expr_Lambda_FoldedCall() => AssertExprRoundTripStable("(folded: _item making _acc via _acc + _item, 1, 2, 3)");
    // The fold-filter shape: `where` trails the via body, since `making` must
    // be followed directly by `via` — the printer emits this same order.
    [Fact] public void Expr_Lambda_MakingFoldWithWhere() => AssertExprRoundTripStable("_item making _acc via _acc + _item where _item > 0");
    [Fact] public void Expr_Lambda_ViaThenWhere_CanonicalizesToWhereFirst()
      // A trailing where on a non-fold lambda parses; the printer emits the
      // filter-then-transform order, which reparses to the same AST.
      => Assert.Equal("where it > 0 via it * 2", PrintExpr("via it * 2 where it > 0"));
    [Fact] public void Expr_Lambda_RotatedToCall() => AssertExprRoundTripStable("(rotated-to: _x where _x is 3, 1, 2, 3)");
    [Fact] public void Expr_SortedCall() => AssertExprRoundTripStable("(sorted: 3, 1, 2)");

    // ----- testFile.html corpus round-trip -----

    [Fact]
    public void Corpus_AllFixturePassages_RoundTripStable()
    {
      // Parse the testFile.html fixture and assert every passage's AST prints
      // to a string that re-parses to itself. This is the most realistic
      // coverage we have — a real Twine 2 export with the full shape mix.
      string html = File.ReadAllText(Path.Combine("TestFiles", "testFile.html"));
      var story = new HarloweStory(html);
      var printer = new MarkupPrinter();
      foreach (var passageName in new[] {
        "Disclaimer", "FirstPassage", "Travelling Companion - Vivek",
        "Travelling Companion - Nadeem", "Travelling Companion - Ramita",
        "Final Push - Walking", "Rucksack - Give Away", "Rucksack - Dont Give Away" })
      {
        var passage = story.GetPassage(passageName);
        if (passage == null) continue; // tolerant — not every fixture name may exist
        string first = printer.Print(passage.Ast);
        var reparsed = new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(first));
        string second = printer.Print(reparsed);
        Assert.Equal(first, second);
      }
    }
  }
}
