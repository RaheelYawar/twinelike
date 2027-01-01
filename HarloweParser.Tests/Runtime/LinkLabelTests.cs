using System.Collections.Generic;
using System.Text;
using Harlowe.Parsing;
using Harlowe.Runtime;
using Harlowe.Tokens;
using Harlowe.Twee;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// A link's label and target are markup. What each case shows was recorded on
  /// the Harlowe 3.3.9 build, as the bench's <c>labels</c> suite does for more.
  /// </summary>
  public class LinkLabelTests
  {
    private static HarloweStory Story(string body, params (string name, string body)[] others)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      story.AddPassage(new HarlowePassage { Name = "test", RawBody = body });
      story.AddPassage(new HarlowePassage { Name = "b", RawBody = "B" });
      foreach (var (name, source) in others) story.AddPassage(new HarlowePassage { Name = name, RawBody = source });
      story.StartNode = story.GetPassage("test").Pid;
      return story;
    }

    private static StorySession Session(string body, params (string name, string body)[] others)
      => new StorySession(Story(body, others)) { OutputFeatures = OutputFeatures.LinkLabels };

    /// <summary>The page on one line: <c>[label>target]</c> for a passage link, <c>{label}</c> for a region, <c>b(…)</c> and <c>i(…)</c> for styles, <c>!message!</c> for an error.</summary>
    private static string Shown(RenderResult result)
    {
      var sb = new StringBuilder();
      var targets = new Stack<string>();
      foreach (var e in result.Entries)
      {
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Text:
          case BufferedRenderOutput.Kind.Html: sb.Append(e.Content); break;
          case BufferedRenderOutput.Kind.Link: sb.Append('[').Append(e.Content).Append('>').Append(e.Target).Append(']'); break;
          case BufferedRenderOutput.Kind.BeginLink: sb.Append('['); targets.Push(e.Target); break;
          case BufferedRenderOutput.Kind.EndLink: sb.Append('>').Append(targets.Pop()).Append(']'); break;
          case BufferedRenderOutput.Kind.BeginInteractive: sb.Append('{'); break;
          case BufferedRenderOutput.Kind.EndInteractive: sb.Append('}'); break;
          case BufferedRenderOutput.Kind.PushStyle: sb.Append(e.Style.Bold == true ? "b(" : e.Style.Italic == true ? "i(" : "s("); break;
          case BufferedRenderOutput.Kind.PopStyle: sb.Append(')'); break;
          case BufferedRenderOutput.Kind.Error: sb.Append('!').Append(e.Content).Append('!'); break;
        }
      }
      return sb.ToString();
    }

    private static string Render(string body, params (string name, string body)[] others) => Shown(Session(body, others).Render());

    private static string FirstRegion(RenderResult result)
    {
      foreach (var e in result.Entries)
        if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) return e.Region.Id;
      return null;
    }

    // ----- labels -----

    [Theory]
    [InlineData("[[<span class=\"k\">go</span>->b]]", "[<span class=\"k\">go</span>>b]")]
    [InlineData("[[''go'' //now//->b]]", "[b(go) i(now)>b]")]
    [InlineData("(set: $name to \"Bob\")[[ask $name->b]]", "[ask Bob>b]")]
    [InlineData("(set: $name to \"''Bob''\")[[ask $name->b]]", "[ask b(Bob)>b]")]
    [InlineData("(set: $name to \"Bob\")(link: \"ask $name\")[x]", "{ask Bob}")]
    [InlineData("(set: $name to \"Bob\")(link-goto: \"ask $name\", \"b\")", "[ask Bob>b]")]
    [InlineData("[[<img src=\"door.png\">->b]]", "[<img src=\"door.png\">>b]")]
    [InlineData("[[(print: 2+3)->b]]", "[5>b]")]
    [InlineData("[[(set: $q to 3)go->b]]$q", "[go>b]3")]
    [InlineData("[[`''go''`->b]]", "[''go''>b]")]
    [InlineData("[[{a   b}   c->b]]", "[a b   c>b]")]
    [InlineData("{[[a   ''b''->b]]}", "[a   b(b)>b]")]
    [InlineData("{(link: \"a   ''b''\")[x]}", "{a b(b)}")]
    [InlineData("{(link: \"(print: 'a   b')   c\")[x]}", "{a   b c}")]
    [InlineData("[[b<-''go'']]", "[b(go)>b]")]
    [InlineData("[[''a->b]]", "[''a>b]")]
    [InlineData("(link-repeat: \"''go'' (print: 2+2)\")[x]", "{b(go) 4}")]
    [InlineData("(link-show: \"''go''\", ?k)|k)[x]", "{b(go)}")]
    [InlineData("(link: \"[[go->b]]\")[x]", "{[go>b]}")]
    [InlineData("(print: \"[[''go''->b]]\")", "[b(go)>b]")]
    public void ALabel_IsMarkup(string body, string shown) => Assert.Equal(shown, Render(body));

    [Theory]
    [InlineData("[[* item->b]]", "[* item>b]")]
    [InlineData("(link: \"* item\")[x]", "{* item}")]
    [InlineData("[[a\n* item->b]]", "[a\n<ul><li>item</li></ul>>b]")]
    [InlineData("[[0. item->b]]", "[0. item>b]")]
    [InlineData("[[a\n0. item->b]]", "[a\n<ol><li>item</li></ol>>b]")]
    [InlineData("(link: \"a\n0. item\")[x]", "{a\n<ol><li>item</li></ol>}")]
    public void ALabel_StartsMidLine_SoNoListStartsThere(string body, string shown) => Assert.Equal(shown, Render(body));

    [Fact]
    public void ALabel_HasAScopeAndAConditionOfItsOwn()
    {
      Assert.Equal("{T }U", Render("(set: _q to \"T\")(link: \"_q (set: _q to 'U')\")[x]_q"));
      Assert.Contains("There's nothing before this to do (else:) with.", Render("(if: false)[a](link: \"(else:)[c]\")[x]"));
      Assert.Equal("{c}", Render("(link: \"(if: false)[a](else:)[c]\")[x]"));
    }

    [Fact]
    public void AnErrorInALabel_LeavesAPassageLinkWorking_AndStopsALinkToAHook()
    {
      string shown = Render("[[a (print: 1/0) c->b]]");
      Assert.StartsWith("[a !", shown);
      Assert.EndsWith("! c>b]", shown);
      var session = Session("(link: \"(nope:)\")[x]");
      var before = session.Render();
      Assert.Equal("{!unknown macro 'nope'!}", Shown(before));
      Assert.Equal("{!unknown macro 'nope'!}", Shown(session.DispatchEvent(FirstRegion(before))));
    }

    [Fact]
    public void ARevealedLabel_KeepsItsFormatting()
    {
      var session = Session("(link-reveal: \"''go''\")[ on]");
      Assert.Equal("b(go) on", Shown(session.DispatchEvent(FirstRegion(session.Render()))));
    }

    [Theory]
    [InlineData("[[''go'' on->b]](replace: \"go\")[R]", "[b(R) on>b]")]
    [InlineData("(link: \"|h>[x] on\")[z](replace: ?h)[y]", "{y on}")]
    [InlineData("(enchant: ?link, (text-style: \"italic\"))[[''go''->b]]", "i([b(go)>b])")]
    public void Macros_ReachIntoALabel(string body, string shown) => Assert.Equal(shown, Render(body));

    [Fact]
    public void ANavigationInALabel_Runs()
    {
      var session = Session("[[(goto: \"b\")->test]]");
      Assert.Equal("B", Shown(session.Render()));
    }

    [Fact]
    public void ALabelThatMakesItsOwnLink_StopsAtTheNestingLimit()
    {
      string shown = Render("(set: $a to \"(link: $a)[x]\")$a");
      Assert.Contains("trapped me in an infinite loop", shown);
    }

    // ----- a host that takes only flat links -----

    [Theory]
    [InlineData("(set: $name to \"Bob\")[[''ask'' $name->b]]", "[ask Bob>b]")]
    [InlineData("[[a (print: 1/0)->b]]", "[a >b]")]
    // An image link still needs something to click.
    [InlineData("[[<img src=\"door.png\">->b]]", "[b>b]")]
    [InlineData("[[ <img src=\"door.png\"> ->b]]", "[b>b]")]
    public void AFlatHost_GetsTheLabelsText(string body, string shown)
    {
      var result = new StorySession(Story(body)).Render();
      Assert.StartsWith(shown, Shown(result));
    }

    [Fact]
    public void AnEmptiedLabel_StaysEmptyForAFlatHost()
      => Assert.Equal("[>b]", Shown(new StorySession(Story("[[go->b]](replace: ?link)[]")).Render()));

    /// <summary>A host given HTML, but only flat links: what it's given as text is escaped like any other, and a style isn't something to see.</summary>
    [Theory]
    [InlineData("[[<img src=\"door.png\">->Cake & Tea]]", "[Cake &amp; Tea>Cake & Tea]")]
    [InlineData("[[''  ''->b]]", "[  >b]")]
    [InlineData("[[''go''->b]]", "[go>b]")]
    public void AFlatHtmlHost_GetsTheSameLabelEscaped(string body, string shown)
    {
      var flat = new BufferedRenderOutput();
      Session(body, ("Cake & Tea", "")).Render().ReplayTo(new HtmlRenderOutput(new PlainOutput(flat)));
      var link = Assert.Single(flat.Entries);
      Assert.Equal(shown, $"[{link.Content}>{link.Target}]");
    }

    /// <summary>A host with the eight core members alone.</summary>
    private sealed class PlainOutput : IRenderOutput
    {
      private readonly IRenderOutput _into;
      public PlainOutput(IRenderOutput into) => _into = into;
      public void Text(string content) => _into.Text(content);
      public void Html(string rawHtml) => _into.Html(rawHtml);
      public void Link(string text, string target) => _into.Link(text, target);
      public void Error(string message) => _into.Error(message);
      public void PushStyle(StyleSpec style) => _into.PushStyle(style);
      public void PopStyle() => _into.PopStyle();
      public void BeginInteractive(InteractiveRegion region) => _into.BeginInteractive(region);
      public void EndInteractive() => _into.EndInteractive();
    }

    [Fact]
    public void ALabelRevealedInACollapsedHook_Collapses()
    {
      var session = Session("{(link: \"k\")[(link: \"a   ''b''\")[x]]}");
      Assert.Equal("{a b(b)}", Shown(session.DispatchEvent(FirstRegion(session.Render()))));
    }

    // ----- targets -----

    [Theory]
    [InlineData("[[go->''b'']]")]
    [InlineData("[[go-><i>b</i>]]")]
    [InlineData("[[go->`b`]]")]
    [InlineData("[[go->{ b }]]")]
    [InlineData("[[go->(str: \"b\")]]")]
    [InlineData("[[go->(either: \"b\", \"b\")]]")]
    [InlineData("[[go->(a: \"b\")]]")]
    [InlineData("[[go->(set: $q to 1)b]]")]
    [InlineData("(set: $c to \"''b''\")[[go->$c]]")]
    [InlineData("(set: $c to (a: \"b\"))[[go->$c]]")]
    [InlineData("(set: $m to (macro: [(output-data: \"b\")]))[[go->($m:)]]")]
    [InlineData("(link-goto: \"go\", \"(str: 'b')\")")]
    [InlineData("[[go->b\n]]")]
    [InlineData("[[go->0. b]]")]
    [InlineData("(set: $p to (partial: \"str-repeated\", 1))[[go->($p: \"b\")]]")]
    public void ATarget_IsTheTextItsMarkupShows(string body) => Assert.EndsWith("[go>b]", Render(body));

    [Theory]
    [InlineData("[[go->(print: \"b\")]]", "command")]
    [InlineData("[[(print: \"b\")]]", "command")]
    [InlineData("(set: $c to (print: \"b\"))[[go->$c]]", "command")]
    [InlineData("(set: $c to (link-goto: \"b\"))[[go->$c]]", "command")]
    [InlineData("(set: $m to (macro: [(output:)[b]]))[[go->($m:)]]", "command")]
    [InlineData("(set: $c to (text-style: \"bold\"))[[go->$c]]", "changer")]
    [InlineData("[[(if: true)[yes]->b]]", "changer")]
    [InlineData("(set: $p to (partial: \"goto\", \"b\"))[[go->($p:)]]", "command")]
    [InlineData("(set: $p to (partial: \"print\", \"b\"))[[go->($p:)]]", "command")]
    public void ACommandOrChanger_CantBeInATarget(string body, string what)
      => Assert.Equal($"!I can't work out what a link's passage name should evaluate to, because it contains a {what}.!", Render(body));

    [Fact]
    public void ATempVariableSetInATarget_StaysSet()
    {
      Assert.Equal("[go>b] b", Render("[[go->(set: _t to \"b\")_t]] _t"));
      Assert.Equal("[go>b] b", Render("(set: _t to \"a\")[[go->(set: _t to \"b\")_t]] _t"));
      Assert.Equal("[b>b] !_t is not set!", Render("[[(set: _t to \"b\")_t->b]] _t"));
    }

    [Fact]
    public void Time_CantBeInATarget()
    {
      Assert.Equal("!'time' can't be used in a link's passage name.!", Render("[[go->(str: time)]]"));
      Assert.Equal("[0>b]", Render("[[(str: time)->b]]"));
    }

    [Fact]
    public void AnErrorInATarget_TakesTheLinksPlace()
    {
      Assert.Equal("!unknown macro 'nope'!", Render("[[go->(nope: 1)]]"));
      // The state that says a name is being read doesn't outlive it.
      Assert.Equal("!unknown macro 'nope'!b", Render("[[go->(nope: 1)]](print: \"b\")"));
    }

    [Fact]
    public void AnExactPassageName_IsUsedAsWritten()
    {
      Assert.Equal("[**Balcony**>**Balcony**]", Render("[[**Balcony**]]", ("**Balcony**", "x")));
      Assert.Equal("[Part [1] x>Part [1] x]", Render("[[Part [1] x]]", ("Part [1] x", "x")));
      Assert.Equal("[a&lt;i&gt;>a&lt;i&gt;]", Render("[[a&lt;i&gt;]]", ("a&lt;i&gt;", "x")));
      // With a label of its own, the target is markup again.
      Assert.Contains("'Balcony' because it doesn't exist", Render("[[go->**Balcony**]]", ("**Balcony**", "x")));
      Assert.Equal("[b(b)>b]", Render("[[''b'']]"));
    }

    [Fact]
    public void CheckingALongPassageName_CountsAgainstTheRenderBudget()
    {
      string name = "''" + new string('a', 50000) + "''";
      string shown = Render("(set: $n to (passages:)'s 1st's name)(for: each _i, ...(range: 1, 1000))[(link-goto: $n)]", (name, ""));
      Assert.Contains("Printing stopped", shown);
    }

    [Fact]
    public void ABrokenLink_ShowsItsLabelRendered()
      => Assert.Equal("b(go) on!I can't link to the passage 'nope' because it doesn't exist.!", Render("[[''go'' on->nope]]"));

    [Theory]
    [InlineData("[[->b]]")]
    [InlineData("[[|b]]")]
    [InlineData("[[b<-]]")]
    [InlineData("[[<-b]]")]
    [InlineData("(if: false)[[->b]]")]
    [InlineData("(text-style: \"bold\")[[->b]]")]
    [InlineData("(t8n: \"dissolve\")[[->b]]")]
    public void AnEmptyLabel_IsAnError(string body)
      => Assert.Equal("!Links can't have empty strings for their displayed text.!", Render(body));

    [Theory]
    [InlineData("[[b->]]")]
    [InlineData("[[b|]]")]
    [InlineData("(link-goto: \"b\", \"\")")]
    public void AnEmptyTarget_IsTheLabel(string body) => Assert.Equal("[b>b]", Render(body));

    // ----- which [[ ]] make a link -----

    [Theory]
    // A lone ] leaves only the simple form, whose arrows are part of the name.
    [InlineData("[[a]b]]", "[a]b>a]b]")]
    [InlineData("[[a]b->c]]", "[a]b->c>a]b->c]")]
    [InlineData("[[a] c] and [[b]] z", "[a] c] and [[b>a] c] and [[b] z")]
    // A | as well leaves none.
    [InlineData("[[a] c] and [[x|b]] z", "a c and [x>b] z")]
    [InlineData("[[]]", "")]
    [InlineData("|h>[[a] c] d [[b]]", "a c d [b>b]")]
    public void ALoneBracket_LeavesOnlyTheSimpleForm(string body, string shown)
      => Assert.Equal(shown, Render(body, ("a]b", ""), ("a]b->c", ""), ("a] c] and [[b", "")));

    [Theory]
    [InlineData("[[->b]]")]
    [InlineData("[[a]b->c]]")]
    [InlineData("[[Part [1] x]]")]
    [InlineData("[[''go''->(str: \"b\")]]")]
    public void TheseLinks_PrintBackAsWritten(string source)
      => Assert.Equal(source, new MarkupPrinter().Print(new HarloweBodyParser().Parse(new HarloweTokenizer().Tokenize(source), source)));

    // ----- what can be checked without playing -----

    [Theory]
    [InlineData("[[go->''b'']]", 0)]
    [InlineData("[[go->''c'']]", 1)]
    [InlineData("[[''b'']]", 0)]
    [InlineData("[[go->b&amp;c]]", 1)]
    [InlineData("[[go->|h>[b]]]", 1)]
    [InlineData("[[go->$next]]", 0)]
    [InlineData("[[go->to $next]]", 0)]
    [InlineData("[[go->(either: \"c\", \"d\")]]", 0)]
    [InlineData("(link-goto: \"go\", \"''b''\")", 0)]
    [InlineData("(link-goto: \"''c''\")", 1)]
    [InlineData("(goto: \"''b''\")", 1)]
    [InlineData("[[**Balcony**]]", 0)]
    [InlineData("(link-goto: \"**Balcony**\")", 0)]
    [InlineData("[[go->**Balcony**]]", 1)]
    [InlineData("(link-goto: \"b\", \"\")", 0)]
    [InlineData("(link-goto: \"c\", \"\")", 1)]
    [InlineData("(link-goto: $next, \"\")", 0)]
    public void GetBrokenLinks_ReadsTargetsAsMarkup(string body, int broken)
      => Assert.Equal(broken, Story(body, ("**Balcony**", "")).GetBrokenLinks().Count);

    [Theory]
    [InlineData("[[go->0. b]]")]
    [InlineData("[[go->{ b }]]")]
    [InlineData("[[go->{missing}]]")]
    [InlineData("[[go->`b\n`]]")]
    [InlineData("[[go->(note) &copy]]")]
    [InlineData("[[go->(note) &copy;]]")]
    [InlineData("(link-goto: \"go\", \"|h)[x]b\")")]
    [InlineData("(link-goto: \"go\", \"|h)[x]missing\")")]
    [InlineData("(link-goto: \"go\", \"|h)[$x]missing\")")]
    [InlineData("(link-goto: \"go\", \"|h)[(print: 1)]b\")")]
    [InlineData("(link-goto: \"go\", \"[&copy]\")")]
    public void GetBrokenLinks_AgreesWithPlaying(string body)
    {
      var story = Story(body, ("(note) &copy", ""), ("&copy", ""));
      var result = new StorySession(story).Render();
      bool broken = result.Entries.Exists(e => e.Kind == BufferedRenderOutput.Kind.Error);
      Assert.Equal(broken ? 1 : 0, story.GetBrokenLinks().Count);
    }
  }
}
