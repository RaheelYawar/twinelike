using System.Collections.Generic;
using Harlowe;
using Harlowe.Runtime;
using Harlowe.Runtime.Rendering;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>What <c>?a + ?b</c>, <c>?a's chars</c> and the other hook references pick, as measured on 3.3.9.</summary>
  public class HookReferenceTests
  {
    private static StorySession Session(string body, string next = "")
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = next });
      story.StartNode = story.GetPassage("test").Pid;
      return new StorySession(story);
    }

    private static string Errors(RenderResult result)
    {
      var errors = new List<string>();
      foreach (var entry in result.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.Error) errors.Add(entry.Content);
      return string.Join("|", errors);
    }

    private static string Text(string body)
    {
      var result = Session(body).Render();
      Assert.Equal("", Errors(result));
      return result.Text;
    }

    private const string Hooks = "|a>[x1] |a>[y2] |b>[z3]";

    /// <summary>Each match gets a star at its end.</summary>
    [Theory]
    [InlineData("?a + ?b", "x1* y2* z3*")]
    [InlineData("?b + ?a + ?a", "x1* y2* z3*")]
    [InlineData("(?a + ?b)'s last", "x1 y2 z3*")]
    [InlineData("?a + ?b's 1st", "x1* y2* z3*")]
    [InlineData("?a's (2)", "x1 y2* z3")]
    [InlineData("?a's (-1)", "x1 y2* z3")]
    [InlineData("?a's (1.5)", "x1 y2 z3")]
    [InlineData("?a's (a: 2, 1, 9)", "x1* y2* z3")]
    [InlineData("?a's (a: 'chars', 1)", "x1* y2 z3")]
    [InlineData("(?a + ?b)'s 2ndto3rd", "x1 y2* z3*")]
    [InlineData("(?a + ?b)'s lastto2nd", "x1 y2* z3*")]
    [InlineData("?a's 2ndto9th", "x1 y2* z3")]
    [InlineData("last of ?a", "x1 y2* z3")]
    [InlineData("?a's chars", "x*1* y*2* z3")]
    [InlineData("?a's chars's chars", "x*1* y*2* z3")]
    [InlineData("?a's chars's lines", "x1 y2 z3")]
    [InlineData("?a's chars's 2nd + ?b", "x1* y2 z3*")]
    [InlineData("2nd of chars of ?a", "x1* y2 z3")]
    [InlineData("(hooks-named: 'A')", "x1* y2* z3")]
    public void Append_ReachesEachMatch(string reference, string text)
      => Assert.Equal(text, Text(Hooks + "(append: " + reference + ")[*]"));

    /// <summary>Each match is numbered, outermost first, by its opacity layer.</summary>
    [Theory]
    [InlineData("|a>[x\ny]", "?a's lines", "x1 \n y2")]
    [InlineData("|a>[x\n\n y]", "?a's lines", "x1 \n\n  y2")]
    [InlineData("x<br>y", "?passage's lines", "x1 \n y2")]
    [InlineData("{x\ny}", "?passage's lines", "x y1")]
    [InlineData("|a>[p//x\ny//q]", "?a's lines", "p1 x2 \n y3 q4")]
    [InlineData("|a>[p<u>x<br>y</u>q]", "?a's lines", "p1 x2 \n y3 q4")]
    [InlineData("|a>[p<u>x</u>q]", "?a's lines", "p1 x1 q1")]
    [InlineData("|a>[p<hr>q]", "?a's lines", "p1 q1")]
    [InlineData("|a>[x] |a>[y\nz]", "?a's lines", "x1 y1   \n z2")]
    [InlineData("|a>[x\ny]", "?a's lines's lines", "x1 y1 \n")]
    [InlineData("|a>[x\ny]", "?a's lines's 2nd's chars + ?a", "x\n1 y1,2")]
    [InlineData("|a>[x [[y->b]]] [[z->b]]", "?a's links", "x  y1   z")]
    public void Enchant_NumbersTheMatches(string page, string reference, string expected)
    {
      var result = Session(page + "(enchant: " + reference + ", via (opacity: pos / 10))").Render();
      Assert.Equal("", Errors(result));
      var pieces = new List<string>();
      var open = new List<string>();
      foreach (var entry in result.Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.PushStyle)
          open.Add(entry.Style.Opacity == null ? null : System.Math.Round(entry.Style.Opacity.Value * 10).ToString());
        else if (entry.Kind == BufferedRenderOutput.Kind.PopStyle) open.RemoveAt(open.Count - 1);
        else
        {
          string content = entry.Kind == BufferedRenderOutput.Kind.Html ? (entry.Content == "<br>" ? "\n" : "")
            : entry.Kind == BufferedRenderOutput.Kind.Link || entry.Kind == BufferedRenderOutput.Kind.Text ? entry.Content : "";
          if (content.Length > 0) pieces.Add(content + string.Join(",", open.FindAll(n => n != null)));
        }
      }
      Assert.Equal(expected, string.Join(" ", pieces));
    }

    [Fact]
    public void Visited_PicksLinksToPassagesInTheHistory()
    {
      var session = Session("[[b]]", "[[one->test]] [[two->b]](append: ?page's visited)[*]");
      session.Render();
      var links = session.Goto("b").Entries.FindAll(entry => entry.Kind == BufferedRenderOutput.Kind.Link);
      Assert.Equal(new[] { "one*", "two" }, new[] { links[0].Content, links[1].Content });
    }

    [Theory]
    [InlineData("?a's 0th", "You can't access the '0th' or '0thlast' position of the hook name ?a.")]
    [InlineData("?a's (0)", "You can't access elements at position 0 of the hook name ?a.")]
    [InlineData("?a's (a: 1, 0)", "You can't access elements at position 0 of the hook name ?a.")]
    [InlineData("?a's 1st's Chars", "You can only access position strings/numbers ('4th', 'last', '2ndlast', (2), etc.), slices ('1stTo2ndlast', '3rdTo5th'), 'chars', 'links', 'lines' and 'visited' of the hook name ?a's 1st, not \"Chars\".")]
    [InlineData("?a's (true)", "You can only access position strings/numbers ('4th', 'last', '2ndlast', (2), etc.), slices ('1stTo2ndlast', '3rdTo5th'), 'chars', 'links', 'lines' and 'visited' of the hook name ?a, not the boolean value 'true'.")]
    [InlineData("(hooks-named: '')", "(hooks-named:) can't be given an empty string.")]
    [InlineData("(hooks-named: 1)", "The (hooks-named:) macro's 1st value is the number 1, but should be a string.")]
    public void WhatIsntAPart_IsAnError(string reference, string error)
      => Assert.Equal(error, Errors(Session(Hooks + "(append: " + reference + ")[*]").Render()));

    [Theory]
    [InlineData("?a + ?b", "?a + ?b")]
    [InlineData("(?a + ?b)'s 1st", "(?a + ?b)'s 1st")]
    [InlineData("1st of ?a + ?b", "?a's 1st + ?b")]
    [InlineData("?a's (-2)'s chars", "?a's 2ndlast's chars")]
    [InlineData("?a's 2ndtolast", "?a's 2ndtolast")]
    [InlineData("?a's (a: 1, -2)", "?a's (a:1,-2)")]
    [InlineData("?a's (1.5)", "?a's (1.5)")]
    [InlineData("(hooks-named: 'a b')", "(hooks-named:\"a b\")")]
    [InlineData("(hooks-named: 'ab')", "?ab")]
    public void Source_ReadsBackAsTheSameReference(string reference, string source)
    {
      Assert.Equal("(click:" + source + ")", Text("(verbatim-print: (source: (click: " + reference + ")))"));
      Assert.Equal("true", Text("(print: " + reference + " is " + source + ")"));
    }

    [Theory]
    [InlineData("?a + ?b is ?b + ?a", "true")]
    [InlineData("?A_b is ?ab", "true")]
    [InlineData("?a + ?a is ?a", "false")]
    [InlineData("?a's 1st is ?a", "false")]
    [InlineData("?a's 1st is ?a's (1)", "true")]
    [InlineData("(?a + ?b)'s 1st is ?a + ?b's 1st", "false")]
    public void References_CompareByWhatTheyPick(string comparison, string result)
      => Assert.Equal(result, Text("(print: " + comparison + ")"));

    [Theory]
    [InlineData("(hide: ?a + ?page)")]
    [InlineData("(show: ?page's 1st)")]
    [InlineData("(rerun: (?page + ?a)'s lines)")]
    public void HidingAnythingOfThePage_IsAnError(string command)
      => Assert.Equal("You can't (hide:) the ?page. Sorry.", Errors(Session("|a>[x]" + command).Render()));

    [Theory]
    [InlineData("|a>[x|a>[y]](append: ?a's lines's chars)[*]", "x*y*")]
    [InlineData("|a>[x]|b>[y]|c>[z](append: (?a + ?b)'s lines + (?a + ?c)'s lines)[*]", "xz*y*")]
    [InlineData("(set: $n to 0)|a>[x]|b>[y](append: (?a + ?b)'s lines + ?b's lines)[(set: $n to it + 1)*]$n", "xy**2")]
    [InlineData("(set: $n to 0)|a>[x\n|a>[y\nz]](append: ?a's lines)[(set: $n to it + 1)]$n", "x\ny\nz3")]
    [InlineData("|a>[x] |a>[y](show: ?a's lines)(replace: ?a's 2nd)[Z]", "xy Z")]
    [InlineData("|c>[|a>[|b>[x]]\nq](append: (?b + (?c + ?a)'s lines's 2nd)'s lines)[!]", "x!\nq")]
    [InlineData("|c>[|a>[|b>[x]]<p>y]|t>[p\nq](append: (?b + (?c + ?a + ?t)'s lines's lines's 2nd)'s lines)[!]", "x!<p>yp\nq")]
    [InlineData("|a>[x<p>]|t>[p\nq](append: (?a + ?a's lines + ?t)'s lines's 1st's lines)[!]", "x<p>p!\nq")]
    public void OverlappingLines_AreWrappedInTurn(string body, string text) => Assert.Equal(text, Text(body));

    [Fact]
    public void AHookName_CanHaveOnlySoManyParts()
    {
      string Sum(int parts) => "|a>[x](append: ?a" + Repeat(" + ?a", parts - 1) + ")[y]";
      string Nested(int depth) => "|a>[x](append: " + Repeat("(", depth) + "?a" + Repeat(" + ?a)'s 1st", depth) + ")[y]";

      Assert.Equal("xy", Text(Sum(1024)));
      Assert.Contains("too many parts", Errors(Session(Sum(1025)).Render()));
      Assert.Equal("xy", Text(Nested(31)));
      Assert.Contains("too many parts", Errors(Session(Nested(32)).Render()));
    }

    private static string Repeat(string text, int count)
    {
      var all = new System.Text.StringBuilder();
      for (int i = 0; i < count; i++) all.Append(text);
      return all.ToString();
    }

    /// <summary>After the passage, a revision's content loses its own layers, but not one whose whitespace a later render needs.</summary>
    [Theory]
    [InlineData("{|a>[old]}(link: 'go')[(replace: ?a)[|b)[x\ny]]](link: 'show')[(show: ?b)]", "x\ny")]
    [InlineData("|a>[old]{(link: 'go')[(replace: ?a)[|b)[x\ny]]]}(link: 'show')[(show: ?b)]", "x\ny")]
    [InlineData("{|a>[old](link: 'go')[(replace: ?a)[|b)[x\ny]]]}(link: 'show')[(show: ?b)]", "x y")]
    public void AHookInARevision_KeepsItsWhitespace(string body, string text)
    {
      var session = Session(body);
      var page = Click(session, session.Render(), "go");
      Assert.Equal(text, Click(session, page, "show").Text);
    }

    private static RenderResult Click(StorySession session, RenderResult page, string label)
    {
      for (int i = 0; i + 1 < page.Entries.Count; i++)
        if (page.Entries[i].Kind == BufferedRenderOutput.Kind.BeginInteractive && page.Entries[i + 1].Content == label)
          return session.DispatchEvent(page.Entries[i].Region.Id);
      throw new Xunit.Sdk.XunitException("No link " + label);
    }

    [Theory]
    [InlineData("|a>[x]\n(replace: ?a)[hello(change: ?a's lines, (text-style: 'bold'))(if: false)[SECRET]]", "hello\n")]
    [InlineData("|a>[x](append: ?a)[(change: ?a's lines, (text-style: 'bold'))(if: false)[SECRET]]", "x")]
    [InlineData("|a>[hello(append: ?a)[(change: ?a's lines, (text-style: 'bold'))](if: false)[SECRET]]", "hello")]
    public void AFalseHook_StaysHiddenBesideAStyledLine(string body, string text) => Assert.Equal(text, Text(body));

    [Fact]
    public void ALineOfNothing_IsNoLine()
    {
      var session = Session("{|a>[ ]}(link: 'go')[(replace: ?a's lines)[HELLO]]");
      Assert.Equal("", Click(session, session.Render(), "go").Text);
    }

    [Fact]
    public void Append_KeepsTheLineBreaksOfAHiddenHookThatItsOwnContentMoves()
    {
      var session = Session("(set: $n to 0){|s>[s]}|a>[a]|outer>[|b>[b]](link: 'go')[(append: ?a + ?b)[(if: $n is 0)[(set: $n to 1)(append: (?s + ?outer)'s lines)[ ]](else:)[|h)[x\ny]]]](link: 'show')[(show: ?h)]");
      var page = Click(session, session.Render(), "go");
      Assert.Contains("x\ny", Click(session, page, "show").Text);
    }

    [Theory]
    [InlineData("?a + ?page", "")]
    [InlineData("?passage + ?page", "x")]
    [InlineData("?passage's links + ?page", "")]
    [InlineData("?passage's 1st + ?page", "x")]
    [InlineData("(?passage + ?page)'s 1st", "")]
    public void Show_LeavesThePassageToItsOwnName(string shown, string text)
    {
      var session = Session("x(link: 'hide')[(hide: ?passage)(dialog: [(link-show: 'go', " + shown + ")])]");
      var dialog = Click(session, session.Render(), "hide");
      dialog = Click(session, dialog, "go");
      Assert.Equal(text, Click(session, dialog, "OK").Text);
    }

    [Theory]
    [InlineData("a-")]
    [InlineData("\u00e9")]
    public void Source_BracketsANameThatNoWrittenOneEndsLike(string name)
      => Assert.Equal("(click:(hooks-named:\"" + name + "\"))", Text("(verbatim-print: (source: (click: (hooks-named: '" + name + "'))))"));

    [Fact]
    public void Hide_TakesLinesButNotCharacters()
    {
      Assert.Equal("\ny", Text("|a>[x\ny](hide: ?a's lines's 1st)"));
      Assert.Equal("xy", Text("|a>[xy](hide: ?a's chars)"));
    }

    [Theory]
    [InlineData("(live: 20ms)[(set: $n to it + 1)(replace: \"Time: \" + (str: $n - 1))[Time: (str: $n)]]", "Time: 1999")]
    [InlineData("(live: 20ms)[(set: $n to it + 1)(replace: ?clock's chars)[x]]", "xxxxx x")]
    [InlineData("{(live: 20ms)[(set: $n to it + 1)(replace: \"Time: \" + (str: $n - 1))[Time: (str: $n)]]}", "Time: 1999")]
    [InlineData("(live: 20ms)[(set: $n to it + 1)(rerun: ?clock's lines)(show: ?clock's lines)]", "Time: 0")]
    public void ReplacingTheSameTextForever_KeepsWorking(string clock, string text)
    {
      var session = Session("(set: $n to 0)|clock>[Time: 0]" + clock);
      session.Render();
      string last = null;
      for (int i = 0; i < 2000; i++) last = session.Tick(20)?.Text ?? last;
      Assert.Equal(text, last);
    }

    [Fact]
    public void Resolve_WrapsTheCharactersItReturns()
    {
      var hook = new RenderHookNode { Name = "a" };
      hook.Children.Add(new RenderTextNode { Content = "a \U0001F600" });
      var root = new RenderRoot();
      root.Children.Add(hook);
      var name = new HookNameValue { Name = "a", Steps = new[] { HookStep.Chars } };

      var found = HookResolver.Resolve(root, name);

      Assert.Equal(2, found.Count);
      Assert.Equal(new[] { found[0], found[1] }, new[] { hook.Children[0], hook.Children[2] });
      Assert.Equal("\U0001F600", ((RenderTextNode)((RenderHookNode)found[1]).Children[0]).Content);
      Assert.Equal(" ", ((RenderTextNode)hook.Children[1]).Content);
    }
  }
}
