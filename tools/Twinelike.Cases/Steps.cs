using System;
using System.Collections.Generic;
using System.Text;
using Harlowe;
using Harlowe.Runtime;

namespace Twinelike.Cases
{
  /// <summary>
  /// Cases played a step at a time: the page's text after each click, each
  /// navigation, or each stretch of time. Every command writes, per case, the
  /// list of texts <c>record</c> writes for the same case on real Harlowe, with
  /// errors as <c>⟦error⟧</c>.
  /// </summary>
  internal static class Steps
  {
    private const string NoSuchLink = "(no such link)";

    /// <summary>Cases <c>{ source, clicks: [linkIndex, …] }</c>, passage <c>test</c> alone, as <c>record clicks</c> plays them.</summary>
    public static List<List<string>> Clicks(Json cases)
    {
      var output = new List<List<string>>();
      foreach (var c in cases.Items)
      {
        var story = new HarloweStory { FormatVersion = "3.3.9" };
        story.AddPassage(new HarlowePassage { Name = "test", RawBody = c["source"].Text });
        story.StartNode = story.GetPassage("test").Pid;
        var session = new StorySession(story, 42);
        var result = session.Render();
        var log = new List<string> { Text(result) };
        foreach (var click in c["clicks"].Items)
        {
          int n = (int)click.Number;
          var links = Links(result);
          if (n >= links.Count) { log.Add(NoSuchLink); continue; }
          result = Click(session, links[n]);
          log.Add(Text(result));
        }
        output.Add(log);
      }
      return output;
    }

    /// <summary>
    /// Cases <c>{ passages: { name: [tags, text] }, go: [name, …], debug?, blocks? }</c>:
    /// render the first, then go to each in turn, where <c>&lt;undo&gt;</c> undoes,
    /// <c>&lt;redo&gt;</c> redoes and <c>&lt;click N&gt;</c> clicks the page's
    /// Nth link, counted as <see cref="Links"/> counts them. <c>debug: true</c>
    /// plays the case in debug mode, and <c>blocks: true</c> shows each page as
    /// <see cref="Markup"/>'s <c>blocks</c> style does.
    /// </summary>
    public static List<List<string>> Nav(Json cases)
    {
      var output = new List<List<string>>();
      foreach (var c in cases.Items)
      {
        var story = new HarloweStory { FormatVersion = "3.3.9" };
        foreach (var p in c["passages"].Members)
        {
          var tags = new List<string>(p.Value.Items[0].Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
          story.AddPassage(new HarlowePassage { Name = p.Key, RawBody = p.Value.Items[1].Text, Tags = tags });
        }
        var go = new List<string>();
        foreach (var g in c["go"].Items) go.Add(g.Text);
        story.StartNode = story.GetPassage(go[0]).Pid;
        var session = new StorySession(story, 42);
        session.DebugMode = c["debug"].IsTrue;
        var log = new List<string>();
        bool blocks = c["blocks"].IsTrue;
        string Show(RenderResult page) => blocks ? Markup.Normalise(page, "blocks") : Text(page);
        RenderResult shown = null;
        for (int i = 0; i < go.Count; i++)
        {
          RenderResult r;
          if (i == 0) r = session.Render();
          // With nothing to undo or redo, the page stays as it is, as
          // Engine.goBack and goForward leave it.
          else if (go[i] == "<undo>" || go[i] == "<redo>")
          {
            bool moved = go[i] == "<undo>" ? session.Undo() : session.Redo();
            if (!moved && shown != null) { log.Add(Show(shown)); continue; }
            r = session.Render();
          }
          else if (go[i].StartsWith("<click ", StringComparison.Ordinal) && go[i].EndsWith(">", StringComparison.Ordinal))
          {
            var links = Links(shown);
            int n = int.Parse(go[i].Substring(7, go[i].Length - 8), System.Globalization.CultureInfo.InvariantCulture);
            if (n >= links.Count) { log.Add(NoSuchLink); continue; }
            r = Click(session, links[n]);
          }
          else r = session.Goto(go[i]);
          shown = r;
          log.Add(Show(r));
        }
        output.Add(log);
      }
      return output;
    }

    /// <summary>
    /// Cases <c>{ source, steps: [ms, …], clicks?: { step: regionIndex }, holds?: { step: true } }</c>,
    /// ticking in 16 ms frames as the browser's fake clock runs animation frames.
    /// A click fires at the start of its step; a hold presses input for the whole step.
    /// </summary>
    public static List<List<string>> Live(Json cases)
    {
      var output = new List<List<string>>();
      foreach (var c in cases.Items)
      {
        var story = new HarloweStory { FormatVersion = "3.3.9" };
        story.AddPassage(new HarlowePassage { Name = "test", RawBody = c["source"].Text });
        story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B(print: time)" });
        story.AddPassage(new HarlowePassage { Name = "c", RawBody = "(live: 100ms)[c(stop:)]" });
        story.StartNode = story.GetPassage("test").Pid;
        var session = new StorySession(story, 42);
        var current = session.Render();
        var log = new List<string> { Text(current) };
        double now = 0, nextFrame = 16;
        var steps = c["steps"].Items;
        for (int i = 0; i < steps.Count; i++)
        {
          string step = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
          if (c["clicks"][step].Exists)
          {
            var links = Links(current);
            int n = (int)c["clicks"][step].Number;
            if (n < links.Count) current = Click(session, links[n]);
            else log.Add(NoSuchLink);
          }
          double until = now + steps[i].Number;
          bool held = c["holds"][step].IsTrue;
          while (nextFrame <= until)
          {
            var r = session.Tick(16, held);
            if (r != null) current = r;
            nextFrame += 16;
          }
          now = until;
          log.Add(Text(current));
        }
        output.Add(log);
      }
      return output;
    }

    private static string Text(RenderResult result)
    {
      var sb = new StringBuilder();
      foreach (var e in result.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.Text || e.Kind == BufferedRenderOutput.Kind.Link) sb.Append(e.Content);
        else if (e.Kind == BufferedRenderOutput.Kind.Error) sb.Append("⟦error⟧");
      }
      return sb.ToString();
    }

    /// <summary>A passage link (<see cref="Target"/>) or a click region (<see cref="Region"/>).</summary>
    internal sealed class Link
    {
      public string Target, Region;
    }

    /// <summary>
    /// What the recorder clicks by index, in page order: its
    /// <c>tw-link, .enchantment-link</c> query finds passage links and click
    /// regions, so hover regions don't count. Each match of a click region is
    /// its own element there, so each counts here too.
    /// </summary>
    internal static List<Link> Links(RenderResult result)
    {
      var links = new List<Link>();
      foreach (var e in result.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.Link) links.Add(new Link { Target = e.Target });
        else if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive && e.Region.Kind == InteractionKind.Click)
          links.Add(new Link { Region = e.Region.Id });
      }
      return links;
    }

    internal static RenderResult Click(StorySession session, Link link)
      => link.Target != null ? session.Goto(link.Target) : session.DispatchEvent(link.Region);
  }
}
