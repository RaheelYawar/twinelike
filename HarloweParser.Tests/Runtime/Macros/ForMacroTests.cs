using System;
using Harlowe.Ast.Expression;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Runtime.Macros;
using Harlowe.Tokens;
using Xunit;

namespace Harlowe.Tests.Runtime.Macros
{
  /// <summary>
  /// End-to-end coverage for the <c>(for:)</c> body-iteration changer.
  /// Drives the full body parser → renderer pipeline so the assertions cover
  /// the descriptor-patch refactor as well as the macro itself.
  /// </summary>
  public class ForMacroTests
  {
    private class Harness
    {
      public BufferedRenderOutput Buf;
      public MacroContext Ctx;
      public HarloweVariableStore Store;
    }

    private static Harness Render(string source, Action<MacroContext> configure = null)
    {
      var tokenizer = new HarloweTokenizer();
      var bodyParser = new HarloweBodyParser();
      var ast = bodyParser.Parse(tokenizer.Tokenize(source));

      var registry = new MacroRegistry();
      StandardMacros.RegisterAll(registry);

      var store = new HarloweVariableStore();
      var ctx = new MacroContext { Store = store, Invoker = registry };
      registry.Context = ctx;
      configure?.Invoke(ctx);

      var buf = new BufferedRenderOutput();
      new BodyRenderer(buf, registry, ctx).Render(ast);

      return new Harness { Buf = buf, Ctx = ctx, Store = store };
    }

    // --- Happy path ---

    [Fact]
    public void For_IteratesHookOncePerItem()
    {
      var h = Render("(for: each _x, 1, 2, 3)[_x ]");
      Assert.Equal("1 2 3 ", h.Buf.Text);
    }

    [Fact]
    public void For_ItIsTheLastItemInsideTheHook()
    {
      // Reference runs the lambda over every item before the hook renders, so
      // `it` is the last item in every pass, as in 3.3.9.
      var h = Render("(for: each _x, 1, 2, 3)[(print: it) ]");
      Assert.Equal("3 3 3 ", h.Buf.Text);
    }

    [Fact]
    public void For_AStoryVariable_IsAnError()
    {
      // A lambda's variable is a temp variable, as reference's Lambda.create
      // requires; 3.3.9 shows the error and then the hook once.
      var h = Render("(for: each $item, \"a\", \"b\")[x]");
      Assert.Equal("x", h.Buf.Text);
      Assert.Single(CollectErrors(h.Buf));
    }

    [Fact]
    public void For_SpreadArray_IteratesItsItems()
    {
      var h = Render("(for: each _x, ...(a: 10, 20, 30))[_x;]");
      Assert.Equal("10;20;30;", h.Buf.Text);
    }

    [Fact]
    public void For_ArrayWithoutSpread_IsOneItem()
    {
      // Reference has no auto-unpack: the array itself is the single value.
      var h = Render("(for: each _x, (a: 10, 20))[_x;]");
      Assert.Equal("10,20;", h.Buf.Text);
    }

    [Fact]
    public void For_SpreadOfOneNestedArray_KeepsTheInnerArrayWhole()
    {
      var h = Render("(for: each _row, ...(a: (a: 1, 2)))[_row;]");
      Assert.Equal("1,2;", h.Buf.Text);
    }

    [Fact]
    public void For_EmptyItems_RendersNothing()
    {
      var h = Render("before(for: each _x, ...(a:))[loop ]after");
      Assert.Equal("beforeafter", h.Buf.Text);
    }

    [Fact]
    public void For_ZeroItemArgs_RendersNothing()
    {
      // No items at all after the lambda (the arity reference allows via
      // zeroOrMore). The hook is simply not printed — no arg-count error.
      var h = Render("before(for: each _x)[loop ]after");
      Assert.Equal("beforeafter", h.Buf.Text);
    }

    [Fact]
    public void Loop_Alias_IteratesLikeFor()
    {
      var h = Render("(loop: each _x, 1, 2, 3)[_x ]");
      Assert.Equal("1 2 3 ", h.Buf.Text);
    }

    [Fact]
    public void Loop_Alias_ZeroItems_RendersNothing()
    {
      var h = Render("before(loop: each _x)[x ]after");
      Assert.Equal("beforeafter", h.Buf.Text);
    }

    // --- Scope hygiene ---

    [Fact]
    public void For_RestoresSurroundingBinding()
    {
      var h = Render("(set: _x to 99)(for: each _x, 1, 2)[_x ]_x");
      // After the loop, _x must be the surrounding 99 again, not the last item.
      Assert.Equal("1 2 99", h.Buf.Text);
    }

    [Fact]
    public void For_LeavesItAtTheLastItem()
    {
      // `it` is never restored, as in 3.3.9.
      var h = Render("(set: $anchor to 42)(for: each _x, 1, 2)[_x ](print: it)");
      Assert.Equal("1 2 2", h.Buf.Text);
    }

    // --- Error / arity ---

    [Fact]
    public void For_AWhereLambda_RepeatsForTheItemsItAccepts()
    {
      // Reference's (for:) takes a `where` lambda; its article's second
      // example filters with one. Measured on 3.3.9.
      Assert.Equal("2;3;", Render("(for: _x where _x > 1, 1, 2, 3)[_x;]").Buf.Text);
      Assert.Equal("23", Render("(for: each _x where _x > 1, 1, 2, 3)[_x]").Buf.Text);
      Assert.Equal("", Render("(for: _x where _x > 5, 1, 2)[_x]").Buf.Text);
    }

    [Fact]
    public void For_TheWhereClause_RunsWhenTheChangerIsApplied()
    {
      var h = Render("(set: $n to 0)(set: $f to (for: _x where _x > $n, 1, 2, 3))(set: $n to 1)$f[_x](set: $n to 2)$f[_x]");
      Assert.Equal("233", h.Buf.Text);
    }

    [Fact]
    public void For_AnErrorInTheWhereClause_ShowsAndRendersTheHookOnce()
    {
      var h = Render("(for: _x where 1, 2)[x]");
      Assert.Equal("x", h.Buf.Text);
      Assert.Contains("must evaluate to true or false, not the number 1", string.Join(" ", CollectErrors(h.Buf)));
    }

    [Fact]
    public void For_AViaLambdaOrOneWithoutAVariable_Errors()
    {
      Assert.Contains("should have a 'where' clause, not a 'via' clause",
        string.Join(" ", CollectErrors(Render("(for: _x via _x + 1, 1)[_x]").Buf)));
      Assert.Contains("must refer to a temp variable, not just 'it'",
        string.Join(" ", CollectErrors(Render("(for: where it > 1, 1, 2)[x]").Buf)));
    }

    [Fact]
    public void For_ATypedVariable_ChecksEachItem()
    {
      Assert.Equal("12", Render("(for: each num-type _x, 1, 2)[_x]").Buf.Text);
      Assert.Contains("I can't set _x to the number 1 because it's been restricted to str-type data.",
        string.Join(" ", CollectErrors(Render("(for: each str-type _x, 1, 2)[_x]").Buf)));
    }

    [Fact]
    public void For_NonLambdaFirstArg_Errors()
    {
      var h = Render("(for: 5, 1, 2)[content]");
      Assert.Contains("lambda", string.Join(" ", CollectErrors(h.Buf)));
    }

    [Fact]
    public void For_WithoutAttachedHook_RendersNothing()
    {
      // A changer without a hook is a no-op (the value is discarded). The
      // engine shouldn't crash, just emit nothing.
      var h = Render("before(for: each _x, 1, 2, 3)after");
      Assert.Equal("beforeafter", h.Buf.Text);
    }

    // --- Composition with style changers ---

    [Fact]
    public void For_ComposedWithStyleChanger_AppliesStylesPerIteration()
    {
      // Canonical chain form: no wrapping parens. Body parser folds
      // `(m1)+(m2)[hook]` into a ChangerChainNode.
      var h = Render("(text-style: \"bold\")+(for: each _x, 1, 2)[_x]");
      // 2 iterations × (PushStyle + Text + PopStyle) = 2 of each event.
      int pushes = 0, pops = 0, texts = 0;
      foreach (var e in h.Buf.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) pushes++;
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) pops++;
        else if (e.Kind == BufferedRenderOutput.Kind.Text) texts++;
      }
      Assert.Equal(2, pushes);
      Assert.Equal(2, pops);
      Assert.Equal(2, texts);
    }

    [Fact]
    public void For_ReverseOrderComposition_StillStylesPerIteration()
    {
      // Iteration-then-style: should still wrap each per-item render with
      // the style. Patch order doesn't change observable behavior because
      // Apply always runs RunStyles inside the iteration body when iteration
      // is set.
      var h = Render("(for: each _x, 1, 2)+(text-style: \"italic\")[_x]");
      int pushes = 0, pops = 0, texts = 0;
      foreach (var e in h.Buf.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) pushes++;
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) pops++;
        else if (e.Kind == BufferedRenderOutput.Kind.Text) texts++;
      }
      Assert.Equal(2, pushes);
      Assert.Equal(2, pops);
      Assert.Equal(2, texts);
    }

    [Fact]
    public void For_ChainedTwoIterations_LaterWinsSilently()
    {
      // Known v2.3D limitation: chaining two (for:)s silently overwrites the
      // first via IterationPatch.Apply. The first lambda + items are
      // dropped. Documenting the actual behavior so a regression surfaces if
      // we add an in-prose error later (likely once revision macros land).
      var h = Render("(for: each _x, 99, 99)+(for: each _y, 1, 2)[_y]");
      Assert.Equal("12", h.Buf.Text);
    }

    [Fact]
    public void For_ApplyWithoutContext_EmitsErrorRatherThanCrashing()
    {
      // Defensive: a unit-test caller that constructs a Changer.FromIteration
      // and calls Apply without a MacroContext should get an in-prose error,
      // not a NullReferenceException.
      var lambda = new LambdaValue
      {
        Node = new LambdaNode
        {
          ParameterName = "x",
          ParameterIsTemporary = true,
          IsEach = true,
        },
      };
      var changer = Changer.FromIteration(new IterationSpec
      {
        Lambda = lambda,
        Items = new System.Collections.Generic.List<HarloweValue> { HarloweValue.OfNumber(1) },
        ParamName = "x",
        ParamIsTemporary = true,
      });

      var buf = new BufferedRenderOutput();
      changer.Apply(buf, o => o.Text("X"), ctx: null);

      // No iterations happened — instead an error entry was emitted.
      var errors = CollectErrors(buf);
      Assert.NotEmpty(errors);
    }

    private static System.Collections.Generic.List<string> CollectErrors(BufferedRenderOutput buf)
    {
      var errs = new System.Collections.Generic.List<string>();
      foreach (var e in buf.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.Error) errs.Add(e.Content);
      return errs;
    }
  }
}
