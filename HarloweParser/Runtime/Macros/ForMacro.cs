using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(for: each _x, items...)</c>. Body-position iteration changer:
  /// produced as a Changer carrying an <see cref="IterationSpec"/> patch.
  /// When the renderer applies this changer to an attached hook, the hook
  /// contents are rendered once per item, with the lambda's parameter bound
  /// to that item and <c>it</c> set to the last item throughout.
  ///
  /// <para>
  /// Takes a <c>where</c> lambda, of which <c>each _x</c> is the short form
  /// (reference's <c>Lambda.TypeSignature('where')</c> in
  /// <c>ts/macrolib/stylechangers.ts</c>), with a named variable:
  /// <c>(for: _x where _x &gt; 1, 1, 2, 3)</c> repeats the hook for 2 and 3.
  /// The <c>where</c> clause runs each time the changer is applied, as
  /// reference's second function filters with <c>lambda.filter</c>, so it
  /// reads variables as they are then. Accepts zero or more items; with none
  /// the hook is simply not printed (matching reference: "if no extra values
  /// are given … nothing will happen and the attached hook will not be
  /// printed at all"), which lets authors loop over a possibly-empty array
  /// without guarding.
  /// </para>
  ///
  /// <para>Registered under both <c>for</c> and <c>loop</c>.</para>
  /// </summary>
  public class ForMacro : IMacro
  {
    private readonly string _name;

    public ForMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 1;
    public int MaxArgs => -1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.Lambda)
        return HarloweValue.OfError($"({_name}:) first argument must be a lambda");

      var clauseError = LambdaArgs.CheckClauses(_name, args, 0, "where");
      if (clauseError != null) return clauseError;
      var lambda = args[0].AsLambda;
      if (lambda.Node == null || string.IsNullOrEmpty(lambda.Node.ParameterName))
        return HarloweValue.OfError($"The lambda provided to ({_name}:) must refer to a temp variable, not just 'it'.");

      var items = LambdaArgs.Items(args, startIndex: 1);

      return HarloweValue.OfChanger(Changer.FromIteration(new IterationSpec
      {
        Lambda = lambda,
        Items = items,
        ParamName = lambda.Node.ParameterName,
        ParamIsTemporary = lambda.Node.ParameterIsTemporary
      }));
    }
  }
}
