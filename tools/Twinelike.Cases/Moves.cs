using System.Collections.Generic;
using System.Globalization;
using Harlowe;
using Harlowe.Runtime;

namespace Twinelike.Cases
{
  /// <summary>
  /// How the page shown leaves and the next one arrives when a step changes
  /// passage, as a host works it out: from <see cref="RenderResult.Depart"/> and
  /// <see cref="RenderResult.Arrive"/>, and from the link it followed where they're
  /// null. Passages <c>b</c> and <c>test</c> come first, as in <c>record moves</c>.
  /// </summary>
  internal static class Moves
  {
    /// <summary>Cases <c>{ source, passages?: { name: text }, step }</c>, where the step is <c>load</c>, <c>click</c>, <c>hover</c>, <c>leave</c> or <c>wait N</c>.</summary>
    public static List<string> Play(Json cases)
    {
      var output = new List<string>();
      foreach (var c in cases.Items) output.Add(After(c));
      return output;
    }

    private static string After(Json c)
    {
      string step = c["step"].Text;
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = c["source"].Text });
      foreach (var p in c["passages"].Members) story.AddPassage(new HarlowePassage { Name = p.Key, RawBody = p.Value.Text });
      story.StartNode = story.GetPassage("b").Pid;
      var session = new StorySession(story, 42) { OutputFeatures = OutputFeatures.LinkLabels };
      var shown = session.Render();

      var link = new List<StyleSpec>();
      RenderResult next;
      if (step == "load") next = session.Goto("test");
      else
      {
        shown = session.Goto("test");
        next = step switch
        {
          "click" => Click(session, shown, out link),
          "hover" => Fire(session, shown, InteractionKind.MouseOver),
          "leave" => Fire(session, shown, InteractionKind.MouseOut),
          _ => Wait(session, double.Parse(step.Substring("wait ".Length), CultureInfo.InvariantCulture)),
        };
      }
      if (next == null || next.InPlace) return "(stayed)";

      var (depart, arrive, time) = Styles.PassageTransitionOf(link ?? new List<StyleSpec>());
      return next.PassageName + ": " + Describe(next.Depart ?? new PassageTransition(depart, time)) + ", " + Describe(next.Arrive ?? new PassageTransition(arrive, time));
    }

    private static string Describe(PassageTransition t) => t.Name == "instant" ? "instant" : t.Name + " " + Styles.Number(t.Time, 0);

    /// <summary>Clicks the page's first link or click region.</summary>
    private static RenderResult Click(StorySession session, RenderResult page, out List<StyleSpec> link)
    {
      link = Styles.LayersOfFirstLink(page);
      foreach (var e in page.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.Link || e.Kind == BufferedRenderOutput.Kind.BeginLink) return session.Goto(e.Target);
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive && e.Region.Kind == InteractionKind.Click) return session.DispatchEvent(e.Region.Id);
      }
      return null;
    }

    private static RenderResult Fire(StorySession session, RenderResult page, InteractionKind kind)
    {
      foreach (var e in page.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive && e.Region.Kind == kind) return session.DispatchEvent(e.Region.Id);
      return null;
    }

    private static RenderResult Wait(StorySession session, double milliseconds)
    {
      for (double t = 0; t < milliseconds + 100; t += 16)
      {
        var page = session.Tick(16);
        if (page != null && !page.InPlace) return page;
      }
      return null;
    }
  }
}
