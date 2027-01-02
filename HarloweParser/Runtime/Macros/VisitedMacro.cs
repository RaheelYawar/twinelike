using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(visited: "Cellar")</c> and <c>(visited: where its tags contains "Forest")</c>.
  /// Whether the player has been to a passage, or to any that a lambda takes:
  /// what <c>(history:)</c> lists and the current passage, each as the datamap
  /// <c>(passage:)</c> gives. A name that no passage has is an error.
  /// </summary>
  public class VisitedMacro : IMacro
  {
    public string Name => "visited";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var wanted = args[0];
      var node = wanted.Kind == HarloweValueKind.Lambda ? wanted.AsLambda.Node : null;
      bool filters = node != null && node.ViaClause == null && node.WhenClause == null && node.MakingName == null;
      if (!filters && wanted.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (visited:) macro's 1st value is {wanted.ObjectName}, but should be a string or a \"where ...\" lambda.");
      if (context.EvaluationContext == null || context.FindPassage == null)
        return HarloweValue.OfError("(visited:) is unavailable outside a story session");

      var been = new List<HarloweValue>(context.EvaluationContext.History.AsArray) { context.EvaluationContext.Passage.AsDatamap["name"] };
      if (!filters)
      {
        if (context.FindPassage(wanted.AsString) == null)
          return HarloweValue.OfError($"There's no passage named '{wanted.AsString}' in this story.");
        for (int i = 0; i < been.Count; i++)
          if (been[i].AsString == wanted.AsString) return HarloweValue.OfBool(true);
        return HarloweValue.OfBool(false);
      }

      // Every visit is tried, as reference filters them all: one may be an error.
      bool any = false;
      for (int i = 0; i < been.Count; i++)
      {
        var passage = context.FindPassage(been[i].AsString);
        if (passage == null) continue;
        var verdict = LambdaInvoker.EvalPredicate(wanted.AsLambda, PassageMacro.Describe(passage, context), i + 1, context);
        if (verdict.IsError) return verdict;
        any |= verdict.AsBool;
      }
      return HarloweValue.OfBool(any);
    }
  }
}
