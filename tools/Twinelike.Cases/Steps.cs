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
          result = Click(session, links[n], result);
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
    /// Nth link, counted as <see cref="Links"/> counts them. <c>&lt;double N&gt;</c>,
    /// <c>&lt;hover N&gt;</c> and <c>&lt;leave N&gt;</c> double-click the Nth link or
    /// region of any kind, or move the pointer onto it, or on and off. <c>debug: true</c>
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
            r = Click(session, links[n], shown);
          }
          else if (go[i].StartsWith("<", StringComparison.Ordinal) && go[i].IndexOf(' ') > 0)
          {
            int space = go[i].IndexOf(' ');
            int n = int.Parse(go[i].Substring(space + 1, go[i].Length - space - 2), System.Globalization.CultureInfo.InvariantCulture);
            r = Act(session, shown, go[i].Substring(1, space - 1), n, out bool found);
            if (!found) { log.Add(NoSuchLink); continue; }
          }
          else r = session.Goto(go[i]);
          shown = r;
          log.Add(Show(r));
        }
        output.Add(log);
      }
      return output;
    }

    // A double click is two clicks as well, and leaving comes after entering.
    // A passage link takes a click whatever its (action:) adds.
    private static RenderResult Act(StorySession session, RenderResult page, string verb, int at, out bool found)
    {
      var layers = new List<StyleSpec>();
      var seen = new List<string>();
      found = false;
      foreach (var e in page.Entries)
      {
        if (e.Kind == BufferedRenderOutput.Kind.PushStyle) layers.Add(e.Style);
        else if (e.Kind == BufferedRenderOutput.Kind.PopStyle) layers.RemoveAt(layers.Count - 1);
        bool link = e.Kind == BufferedRenderOutput.Kind.Link || e.Kind == BufferedRenderOutput.Kind.BeginLink;
        if (!link && (e.Kind != BufferedRenderOutput.Kind.BeginInteractive || seen.Contains(e.Region.Id + e.Region.Kind))) continue;
        if (!link) seen.Add(e.Region.Id + e.Region.Kind);
        if (at-- > 0) continue;
        found = true;
        InteractionKind? action = null;
        foreach (var layer in layers) action = layer.LinkAction ?? action;
        bool Takes(InteractionKind kind) => action == kind || (link ? kind == InteractionKind.Click : e.Region.Kind == kind);
        bool acts = verb == "double" ? Takes(InteractionKind.Click) || Takes(InteractionKind.DoubleClick)
          : Takes(InteractionKind.MouseOver) || (verb == "leave" && Takes(InteractionKind.MouseOut));
        if (!acts) return page;
        return link ? session.Goto(e.Target) : session.DispatchEvent(e.Region.Id);
      }
      return page;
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
            if (n < links.Count) current = Click(session, links[n], current);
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

      /// <summary>The click area around a link, which a click on the link reaches too. Null for none.</summary>
      public string Around;

      /// <summary>False for a link whose <c>(action:)</c> has put something else in the place of a click.</summary>
      public bool TakesClicks = true;
    }

    /// <summary>
    /// What the recorder clicks by index, in page order: its
    /// <c>tw-link, .enchantment-link</c> query finds passage links and click
    /// regions, so hover regions don't count, and links do whatever their <c>(action:)</c>. Each match of a click region is
    /// its own element there, so each counts here too.
    /// </summary>
    internal static List<Link> Links(RenderResult result)
    {
      var links = new List<Link>();
      var open = new List<InteractiveRegion>();
      foreach (var e in result.Entries)
      {
        // A click reaches the outermost (click:) area around it, as well as a link's own label.
        string around = open.Find(region => region.Kind == InteractionKind.Click && !region.IsLink)?.Id;
        if (e.Kind == BufferedRenderOutput.Kind.EndInteractive) open.RemoveAt(open.Count - 1);
        else if (e.Kind == BufferedRenderOutput.Kind.Link) links.Add(new Link { Target = e.Target });
        else if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive)
        {
          open.Add(e.Region);
          if (e.Region.IsLink) links.Add(new Link { Region = e.Region.Id, TakesClicks = e.Region.Kind == InteractionKind.Click, Around = around });
          else if (e.Region.Kind == InteractionKind.Click) links.Add(new Link { Region = around ?? e.Region.Id });
        }
      }
      return links;
    }

    internal static RenderResult Click(StorySession session, Link link, RenderResult page)
    {
      if (link.Target != null) return session.Goto(link.Target);
      if (link.TakesClicks) page = session.DispatchEvent(link.Region);
      return link.Around != null ? session.DispatchEvent(link.Around) : page;
    }
  }
}
