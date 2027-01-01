using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// The text fields, dropdowns, checkboxes and meters a story puts on the page.
  /// The bench compares what they do with real Harlowe 3.3.9; these cover what
  /// a host sees and calls.
  /// </summary>
  public class InputControlTests
  {
    private static StorySession At(OutputFeatures features, params string[] bodies)
    {
      var story = new HarloweStory { FormatVersion = "3.3.9" };
      for (int i = 0; i < bodies.Length; i++)
        story.AddPassage(new HarlowePassage { Name = ((char)('a' + i)).ToString(), RawBody = bodies[i] });
      story.StartNode = story.GetPassage("a").Pid;
      return new StorySession(story, 1) { OutputFeatures = features };
    }

    private static StorySession WithControls(params string[] bodies) => At(OutputFeatures.Controls, bodies);

    private static List<InputControl> Controls(RenderResult page)
    {
      var controls = new List<InputControl>();
      foreach (var e in page.Entries) if (e.Kind == BufferedRenderOutput.Kind.BeginControl) controls.Add(e.Control);
      return controls;
    }

    private static InputControl Only(RenderResult page) => Assert.Single(Controls(page));

    private static List<string> Regions(RenderResult page)
    {
      var regions = new List<string>();
      foreach (var e in page.Entries) if (e.Kind == BufferedRenderOutput.Kind.BeginInteractive) regions.Add(e.Region.Id);
      return regions;
    }

    /// <summary>The page's text, with an error in braces and a click region in square brackets.</summary>
    private static string Text(RenderResult page) => Text(page.Entries);

    private static string Text(List<BufferedRenderOutput.Entry> entries)
    {
      var text = new StringBuilder();
      foreach (var e in entries)
        switch (e.Kind)
        {
          case BufferedRenderOutput.Kind.Text: text.Append(e.Content); break;
          case BufferedRenderOutput.Kind.Link: text.Append('<').Append(e.Content).Append('>'); break;
          case BufferedRenderOutput.Kind.Error: text.Append('{').Append(e.Content).Append('}'); break;
          case BufferedRenderOutput.Kind.BeginInteractive: text.Append('['); break;
          case BufferedRenderOutput.Kind.EndInteractive: text.Append(']'); break;
          case BufferedRenderOutput.Kind.BeginControl: text.Append('('); break;
          case BufferedRenderOutput.Kind.EndControl: text.Append(')'); break;
        }
      return text.ToString();
    }

    private static string Value(StorySession session, string name) => session.TryGetVariable(name, out var value) ? value.ToHarloweString() : null;

    // ---------- what a host is given ----------

    [Fact]
    public void ATextField_HasItsTextAndPlace()
    {
      var field = Only(WithControls("(input: bind $v, \"=XX=\", \"a //b//\")").Render());
      Assert.Equal(InputControlKind.TextField, field.Kind);
      Assert.Equal("a //b//", field.Text);
      Assert.Equal(25, field.MarginLeftPercent);
      Assert.Equal(50, field.WidthPercent);
      Assert.Equal(1, field.Rows);
      Assert.Null(field.ForcedText);
      Assert.Null(field.Options);
      Assert.Equal(-1, field.Selected);
    }

    [Fact]
    public void ATextBox_HasItsRows()
    {
      Assert.Equal(3, Only(WithControls("(input-box: \"X\")").Render()).Rows);
      var box = Only(WithControls("(input-box: \"X\", 5, \"a\nb\")").Render());
      Assert.Equal(InputControlKind.TextBox, box.Kind);
      Assert.Equal(5, box.Rows);
      Assert.Equal("a\nb", box.Text);
    }

    [Fact]
    public void AHeightWithNoSizingLine_IsKept_WithTheText()
    {
      var box = Only(WithControls("(input-box: bind $v, 5, \"a\")").Render());
      Assert.Equal(5, box.Rows);
      Assert.Equal("a", box.Text);
      Assert.Equal(100, box.WidthPercent);
    }

    [Fact]
    public void ADropdown_HasItsOptions_WithAnEmptyOneForASeparator()
    {
      var menu = Only(WithControls("(dropdown: bind $v, \"//a//  b\", \"\", \"  \", \"<i>c</i>\")").Render());
      Assert.Equal(new[] { "a b", "", " ", "<i>c</i>" }, menu.Options);
      Assert.Equal(0, menu.Selected);
      Assert.False(menu.Options is string[]);
    }

    [Fact]
    public void AMeter_SaysHowItsBarIsDrawn()
    {
      var session = WithControls("(set: $v to 3)(meter: bind $v, 12, \"=X=\", \"HP ''$v''\", red)");
      var page = session.Render();
      var meter = Only(page);
      Assert.Equal(25, meter.FillPercent);
      Assert.Equal(TextAlignment.Center, meter.Alignment);
      Assert.NotNull(meter.Color);
      Assert.Equal("(HP 3)", Text(page));
      Assert.Null(Only(WithControls("(meter: bind $v, 12, \"X\")").Render()).Color);
    }

    // ---------- what the player does ----------

    [Fact]
    public void TypingInAFieldByItself_LeavesNothingToDraw()
    {
      var session = WithControls("(input: bind $v, \"\")");
      string id = Only(session.Render()).Id;
      Assert.Null(session.EnterText(id, "h"));
      Assert.Null(session.EnterText(id, "hi"));
      Assert.Equal("hi", Value(session, "v"));
      Assert.Equal("hi", Only(session.DispatchEvent(null)).Text);
    }

    [Fact]
    public void WhatFollowsTheVariable_IsDrawn()
    {
      var session = WithControls("(input: bind $v, \"\")(input: 2bind $v)(cycling-link: 2bind $v, \"a\", \"hi\")");
      var controls = Controls(session.Render());
      Assert.Null(session.EnterText(controls[0].Id, "a"));
      var page = session.EnterText(controls[0].Id, "hi");
      Assert.Equal("hi", Controls(page)[0].Text);
      Assert.Equal("hi", Controls(page)[1].Text);
      Assert.EndsWith("[hi]", Text(page));
      Assert.Equal(controls[0].Id, Controls(page)[0].Id);
      Assert.True(page.InPlace);
    }

    [Fact]
    public void AForcedField_TypesItsOwnText()
    {
      var session = WithControls("(force-input: bind $v, \"help\")");
      var field = Only(session.Render());
      Assert.Equal("", field.Text);
      Assert.Equal("help", field.ForcedText);
      Assert.Equal("h", Only(session.EnterText(field.Id, "x")).Text);
      Assert.Equal("h", Value(session, "v"));
      Assert.Null(session.EnterText(field.Id, "he"));
      Assert.Equal("help", Only(session.EnterText(field.Id, "no! not that")).Text);
    }

    [Fact]
    public void AFieldOfOneLine_DropsLineBreaks_AndABoxKeepsThem()
    {
      var session = WithControls("(input: bind $v)(input-box: bind $w, \"\")");
      var controls = Controls(session.Render());
      Assert.Equal("ab", Controls(session.EnterText(controls[0].Id, "a\r\nb"))[0].Text);
      session.EnterText(controls[1].Id, "a\r\nb\rc");
      Assert.Equal("ab", Value(session, "v"));
      Assert.Equal("a\nb\nc", Value(session, "w"));
    }

    [Fact]
    public void ASeparator_CantBeChosen()
    {
      var session = WithControls("(dropdown: bind $v, \"a\", \"\", \"b\")");
      string id = Only(session.Render()).Id;
      Assert.Equal(0, Only(session.ChooseOption(id, 1)).Selected);
      Assert.Equal(0, Only(session.ChooseOption(id, 9)).Selected);
      Assert.Equal(0, Only(session.ChooseOption(id, -1)).Selected);
      Assert.Equal("a", Value(session, "v"));
      Assert.Null(session.ChooseOption(id, 2));
      Assert.Equal("b", Value(session, "v"));
    }

    [Fact]
    public void AValueTheVariableCantHold_PutsAnErrorInTheControlsPlace()
    {
      Assert.Contains("{", Text(WithControls("(set: num-type $v to 1)(input: bind $v)").Render()));

      var session = WithControls("(input: bind $v, \"a\")(checkbox: bind $w, \"q\")(link: \"go\")[(set: num-type $v to 1, num-type $w to 1)]");
      var page = session.Render();
      var controls = Controls(page);
      session.DispatchEvent(Regions(page)[0]);
      page = session.EnterText(controls[0].Id, "b");
      Assert.Single(Controls(page));
      Assert.StartsWith("{", Text(page));
      page = session.SetChecked(controls[1].Id, true);
      Assert.Empty(Controls(page));
      Assert.EndsWith("}q", Text(page));
      // Neither can be used again.
      Assert.Equal(Text(page), Text(session.SetChecked(controls[1].Id, true)));
    }

    [Fact]
    public void AnUnknownControl_ChangesNothing_AndReturnsThePage()
    {
      var session = WithControls("(input: bind $v, \"as it was\")|h>[(checkbox: bind $w, \"q\")](link-repeat: \"x\")[(hide: ?h)]", "b");
      var page = session.Render();
      var controls = Controls(page);
      Assert.Equal(Text(page), Text(session.EnterText("nope", "z")));
      Assert.Equal(Text(page), Text(session.EnterText(null, "z")));
      // The wrong kind of control.
      Assert.Equal(Text(page), Text(session.SetChecked(controls[0].Id, true)));
      Assert.Equal(Text(page), Text(session.EnterText(controls[1].Id, "z")));
      Assert.Throws<ArgumentNullException>(() => session.EnterText(controls[0].Id, null));

      session.DispatchEvent(Regions(page)[0]);
      Assert.Single(Controls(session.SetChecked(controls[1].Id, true)));
      Assert.Equal("false", Value(session, "w"));

      session.Goto("b");
      Assert.Equal("b", Text(session.EnterText(controls[0].Id, "z")));
      Assert.Equal("as it was", Value(session, "v"));
    }

    [Fact]
    public void BeforeAnyRender_ThereIsNothingToUse()
    {
      var page = WithControls("(input:)").EnterText("r-1", "z");
      Assert.Empty(page.Entries);
    }

    [Fact]
    public void AMetersLabel_CanChangePassage()
    {
      var session = WithControls("(dropdown: bind $d, \"a\", \"b\")(meter: bind $v, 9, \"X\", \"(if: $v > 5)[(goto: 'b')]x\")(link: \"set\")[(set: $v to 7)]", "there");
      var page = session.DispatchEvent(Regions(session.Render())[0]);
      Assert.Equal("there", Text(page));
      Assert.Equal("b", page.PassageName);
    }

    [Fact]
    public void AMeter_FollowsALiveHook()
    {
      var session = WithControls("(set: $v to 1)(meter: bind $v, 4, \"X\", \"$v\")(live: 10ms)[(set: $v to it + 1)]");
      session.Render();
      session.Tick(1);
      var page = session.Tick(10);
      Assert.Equal(50, Only(page).FillPercent);
      Assert.Equal("(2)", Text(page));
    }

    [Fact]
    public void ALinkInACheckboxsLabel_TicksItToo()
    {
      var session = WithControls("(checkbox: bind $v, \"(link-repeat: 'a')[b]\")(link-repeat: \"c\")[d]");
      var regions = Regions(session.Render());
      var page = session.DispatchEvent(regions[1]);
      Assert.False(Only(page).IsChecked);
      page = session.DispatchEvent(regions[0]);
      Assert.True(Only(page).IsChecked);
      Assert.Equal("([a]b)[c]d", Text(page));
      Assert.Equal("true", Value(session, "v"));
      Assert.False(Only(session.DispatchEvent(regions[0])).IsChecked);
    }

    [Fact]
    public void AClickOnWordsBothInsideAndOutsideALabel_DoesntTickIt()
    {
      var session = WithControls("(checkbox: bind $v, \"Gore\") Gore(click: \"Gore\")[x]");
      var page = session.DispatchEvent(Regions(session.Render())[0]);
      Assert.False(Only(page).IsChecked);
    }

    [Fact]
    public void Undo_BringsBackThePageAsItWasFirstShown()
    {
      var session = WithControls("(input: 2bind $v, \"first\")", "$v");
      string id = Only(session.Render()).Id;
      session.EnterText(id, "typed");
      Assert.Equal("typed", Text(session.Goto("b")));
      Assert.True(session.Undo());
      var page = session.Render();
      Assert.Equal("first", Only(page).Text);
      Assert.NotEqual(id, Only(page).Id);
    }

    [Fact]
    public void AnExceptionFromTheGame_TakesTheTurnBack()
    {
      var session = WithControls("(input: bind $v, \"\")(cycling-link: 2bind $v, \"a\", \"(boom:)\")");
      var macros = new HostMacros();
      macros.AddCommand("boom", "", call => throw new InvalidOperationException("boom"));
      session.HostMacros = macros;
      string id = Only(session.Render()).Id;
      session.EnterText(id, "a");
      Assert.Throws<InvalidOperationException>(() => session.EnterText(id, "(boom:)"));
      Assert.Equal("()[a]", Text(session.Render()));
      Assert.Equal("a", Value(session, "v"));
    }

    // ---------- hosts that don't know controls ----------

    [Theory]
    [InlineData("a(checkbox: bind $v, \"''Gore''\")b", "a[[ ] Gore]b")]
    [InlineData("(set: $v to true)(checkbox: 2bind $v, \"Gore\")", "[[x] Gore]")]
    [InlineData("(dropdown: bind $v, \"//a//\", \"b\")", "[a]")]
    [InlineData("(set: $v to 2)(meter: bind $v, 3, \"X\", \"HP $v\")", "HP 2")]
    [InlineData("(set: $v to 2)(meter: bind $v, 3, \"X\")", "67%")]
    [InlineData("(input: bind $v, \"abc\")$v", "{This game can't show a text field here yet.}abc")]
    [InlineData("[[(checkbox: bind $v, \"q\")->b]]", "<q>")]
    public void AHostWithoutControls_GetsTheNearestThing(string source, string expected)
    {
      var page = At(OutputFeatures.None, source, "there").Render();
      Assert.Equal(expected, Text(page));

      var plain = new PlainOutput();
      page.ReplayTo(plain);
      Assert.Equal(expected, Text(plain.Inner.Entries));
      WithReplay(WithControls(source, "there").Render(), expected);
    }

    private static void WithReplay(RenderResult page, string expected)
    {
      var plain = new PlainOutput();
      page.ReplayTo(plain);
      Assert.Equal(expected, Text(plain.Inner.Entries));
    }

    [Fact]
    public void AClick_TicksACheckbox_AndMovesADropdownOn()
    {
      var session = At(OutputFeatures.None, "(checkbox: bind $v, \"q\")(dropdown: bind $w, \"ab\", \"\", \"b\")");
      var page = session.Render();
      var regions = Regions(page);
      Assert.Equal("[[ ] q][ab]", Text(page));
      Assert.Equal("[[x] q][ab]", Text(session.DispatchEvent(regions[0])));
      Assert.Equal("[[x] q][b]", Text(session.DispatchEvent(regions[1])));
      Assert.Equal("[[ ] q][b]", Text(session.DispatchEvent(regions[0])));
      Assert.Equal("[[ ] q][ab]", Text(session.DispatchEvent(regions[1])));
      Assert.Equal("ab", Value(session, "w"));
    }

    [Fact]
    public void ReplayTo_GivesAnOutputThatTakesControlsTheRealThing()
    {
      var page = At(OutputFeatures.None, "a(checkbox: bind $v, \"q\")[[x (dropdown: bind $w, \"o\", \"p\")->b]]", "there").Render();
      Assert.Equal("a[[ ] q]<x o>", Text(page));
      var full = new BufferedRenderOutput();
      page.ReplayTo(full);
      Assert.Equal(2, full.Entries.FindAll(e => e.Kind == BufferedRenderOutput.Kind.BeginControl).Count);
      Assert.Equal("a(q)x ()", Text(full.Entries));
    }

    [Fact]
    public void AControlEntryAlone_CantGoToAPlainOutput()
    {
      var entry = WithControls("(input:)").Render().Entries.Find(e => e.Control != null);
      Assert.Throws<NotSupportedException>(() => entry.ReplayTo(new PlainOutput()));
    }

    private sealed class PlainOutput : IRenderOutput
    {
      public readonly BufferedRenderOutput Inner = new BufferedRenderOutput();
      private IRenderOutput To => Inner;
      public void Text(string content) => To.Text(content);
      public void Html(string rawHtml) => To.Html(rawHtml);
      public void Link(string text, string target) => To.Link(text, target);
      public void Error(string message) => To.Error(message);
      public void PushStyle(StyleSpec style) => To.PushStyle(style);
      public void PopStyle() => To.PopStyle();
      public void BeginInteractive(InteractiveRegion region) => To.BeginInteractive(region);
      public void EndInteractive() => To.EndInteractive();
    }

    [Theory]
    [InlineData("(input: \"=X=\", 'a\"<b')", "<input type=\"text\" data-control-id=\"ID\" value=\"a&quot;&lt;b\" style=\"display:block;box-sizing:border-box;margin-left:33.33333333333333%;width:33.33333333333333%;\">")]
    [InlineData("(input-box: \"X\", 2, \"a<b\")", "<textarea data-control-id=\"ID\" rows=\"2\" style=\"display:block;box-sizing:border-box;margin-left:0%;width:100%;\">\na&lt;b</textarea>")]
    [InlineData("(dropdown: bind $v, \"a\", \"\", \"b<\")", "<select data-control-id=\"ID\"><option selected>a</option><option disabled>\u2500\u2500\u2500</option><option>b&lt;</option></select>")]
    [InlineData("(checkbox: bind $v, \"''q''\")", "<label><input type=\"checkbox\" data-control-id=\"ID\"><b>q</b></label>")]
    [InlineData("(set: $v to 1)(meter: bind $v, 4, \"=X\", \"q\", red)", "<span data-control-id=\"ID\" style=\"display:block;box-sizing:border-box;margin-left:50%;width:50%;height:1.5em;text-align:right;background:linear-gradient(rgba(230, 25, 25, 1),rgba(230, 25, 25, 1)) right/25% 100% no-repeat;\">q</span>")]
    public void HtmlOutput_WritesFormElements(string source, string expected)
    {
      var page = At(OutputFeatures.None, source).Render();
      var inner = new PlainOutput();
      page.ReplayTo(new HtmlRenderOutput(inner));
      var html = new StringBuilder();
      foreach (var e in inner.Inner.Entries) html.Append(e.Content);
      var full = new BufferedRenderOutput();
      page.ReplayTo(full);
      Assert.Equal(expected.Replace("ID", full.Entries.Find(e => e.Control != null).Control.Id), html.ToString());
    }

    // ---------- errors ----------

    [Theory]
    [InlineData("(input: 5)", "1st value is the number 5, but should be a bound variable (like bind $this) or a string")]
    [InlineData("(input: \"a\", bind $v)", "2nd value")]
    [InlineData("(input: \"ab\", \"b\")", "incorrect combination")]
    [InlineData("(input: \"X\", \"a\", \"b\")", "incorrect combination")]
    [InlineData("(force-input: bind $v, \"X\")", "requires a string of text to forcibly input")]
    [InlineData("(input-box: \"X\", 1.5)", "2nd value")]
    [InlineData("(input-box: \"X\", 0)", "2nd value")]
    [InlineData("(dropdown: \"a\", \"b\")", "1st value")]
    [InlineData("(dropdown: bind $v, \"a\")", "two or more")]
    [InlineData("(dropdown: bind $v, \"a\", \"\")", "can't be empty")]
    [InlineData("(dropdown: bind $v, \"a\", 2)", "3rd value")]
    [InlineData("(checkbox: \"a\", \"b\")", "1st value")]
    [InlineData("(checkbox: bind $v, 1)", "2nd value")]
    [InlineData("(meter: 2bind $v, 5, \"X\")", "shouldn't be given two-way bound variables")]
    [InlineData("(meter: bind $v, 0, \"X\")", "a positive number")]
    [InlineData("(meter: bind $v, 5, \"XX\")", "a sizing line")]
    [InlineData("(meter: bind $v, 5, \"X\", \" \")", "can't be empty")]
    [InlineData("(meter: bind $v, 5, \"X\", red, \"a\")", "label goes before")]
    [InlineData("(meter: bind $v, 5, \"X\", \"a\", \"b\")", "5th value")]
    [InlineData("(set: $v to \"a\")(meter: bind $v, 5, \"X\")", "can only be bound to a variable holding a number")]
    [InlineData("(print: (str: (input:)))", "")]
    public void AWrongCall_SaysWhatIsWrong(string source, string message)
    {
      var page = WithControls(source).Render();
      Assert.Empty(Controls(page));
      Assert.Contains("{", Text(page));
      Assert.Contains(message, Text(page));
    }

    // ---------- limits ----------

    [Fact]
    public void LabelsThatSetTheirOwnVariable_StopWithAnError()
    {
      var clock = Stopwatch.StartNew();
      foreach (var label in new[] { "(set: $v to it + 1)$v", "(set: $v to it + 1)(set: $v to it + 1)$v", "(set: $v to it + 1)(print: '(set: $v to it + 1)')[(set: $v to it + 1)]" })
      {
        var page = WithControls("(set: $v to 1)(meter: bind $v, 9, \"X\", \"" + label + "\")(link: \"go\")[(set: $v to 2)]z").Render();
        Assert.Contains("{", Text(page));
        Assert.EndsWith("z", Text(page));
      }
      // Two that set each other.
      var both = WithControls("(set: $v to 1)(set: $w to 1)(meter: bind $v, 9, \"X\", \"(set: $w to it + 1)a\")(meter: bind $w, 9, \"X\", \"(set: $v to it + 1)b\")z").Render();
      Assert.EndsWith("z", Text(both));
      Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());
    }

    [Fact]
    public void ControlsALiveHookReplaced_DontPileUp()
    {
      var session = WithControls("(set: $v to 1)(live: 1ms)[(meter: bind $v, 9, \"X\", \"$v\")](link-repeat: \"go\")[(set: $v to it + 1)]");
      var page = session.Render();
      for (int i = 0; i < 3000; i++) page = session.Tick(1) ?? page;
      string id = Only(page).Id;
      page = session.DispatchEvent(Regions(page)[0]);
      Assert.Equal("(2)[go]", Text(page));
      Assert.Equal(id, Only(page).Id);
    }

    [Fact]
    public void LinksALiveHookReplaced_DontUseUpThePagesSearches()
    {
      var words = new StringBuilder();
      for (int i = 0; i < 4000; i++) words.Append("word ");
      var session = WithControls(words + "(live: 1ms)[(link: \"a\")[b]]");
      var page = session.Render();
      for (int i = 0; i < 8000; i++) page = session.Tick(1) ?? page;
      Assert.EndsWith("[a]", Text(page));
      Assert.EndsWith(" b", Text(session.DispatchEvent(Regions(page)[0])));
    }

    [Fact]
    public void AHiddenControl_StaysUsableAfterManyOthersCameAndWent()
    {
      var session = WithControls("|h>[(input: bind $v, \"a\")](link-repeat: \"hide\")[(hide: ?h)](link-repeat: \"show\")[(show: ?h)](live: 1ms)[(checkbox: bind $c, \"q\")]");
      var page = session.Render();
      string id = Controls(page)[0].Id;
      var links = Regions(page);
      session.EnterText(id, "typed");
      session.DispatchEvent(links[0]);
      for (int i = 0; i < 500; i++) session.Tick(1);
      page = session.DispatchEvent(links[1]);
      Assert.Equal("typed", Controls(page)[0].Text);
      Assert.Equal(id, Controls(page)[0].Id);
      Assert.Null(session.EnterText(id, "more"));
      Assert.Equal("more", Value(session, "v"));
    }

    [Fact]
    public void AHoverInACheckboxLabel_DoesntTickIt()
    {
      var session = WithControls("(checkbox: bind $v, \"|m>[Hover]\")(mouseover: ?m)[Tip]");
      var page = session.DispatchEvent(Regions(session.Render())[0]);
      Assert.Contains("Tip", page.Text);
      session.TryGetVariable("v", out var value);
      Assert.False(value.AsBool);
    }

    [Theory]
    [InlineData("(for: each _i, ...(range: 1, 20000))[(checkbox: bind $v, \"q\")](link-repeat: \"go\")[done]")]
    [InlineData("(set: $opts to (repeated: 20000, \"x\"))(dropdown: 2bind $v, ...$opts)(for: each _i, ...(range: 1, 20000))[(set: $v to \"no\")](link-repeat: \"go\")[done]")]
    public void ManyControlsOrOptions_DontSlowAClickDown(string source)
    {
      var session = At(OutputFeatures.None, source);
      var timer = System.Diagnostics.Stopwatch.StartNew();
      var page = session.Render();
      string link = null;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) link = entry.Region.Id;
      Assert.Contains("done", session.DispatchEvent(link).Text);
      Assert.True(timer.Elapsed.TotalSeconds < 10, timer.Elapsed.ToString());
    }

    [Theory]
    [InlineData("(input: 2bind $v, \"a\")")]
    [InlineData("(cycling-link: 2bind $v, \"a\", \"b\")")]
    public void AControlShownWhileItsHookWasHidden_WorksOnceItsBack(string control)
    {
      var session = WithControls("|btn>[open]|box>[(click-rerun: ?btn)" + control + "](link-repeat: \"hide\")[(hide: ?box)](link-repeat: \"show\")[(show: ?box)]"
        + "(link-repeat: \"churn\")[(replace: ?j)[(for: each _i, ...(range: 1, 70))[(checkbox: bind $c, \"q\")]]]|j>[]");
      session.Render();
      foreach (string label in new[] { "hide", "open", "churn", "show", "open" }) Click(session, label);
      if (control.StartsWith("(input"))
      {
        string id = null;
        foreach (var entry in session.DispatchEvent("none").Entries)
          if (entry.Kind == BufferedRenderOutput.Kind.BeginControl && entry.Control.Kind == InputControlKind.TextField) id = entry.Control.Id;
        Assert.Null(session.EnterText(id, "hello"));
        session.TryGetVariable("v", out var value);
        Assert.Equal("hello", value.AsString);
      }
      else
      {
        Assert.Contains("b", Click(session, "a").Text);
      }
    }

    private static RenderResult Click(StorySession session, string label)
    {
      string region = null;
      foreach (var entry in session.DispatchEvent("none").Entries)
      {
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) region = entry.Region.Id;
        else if (entry.Kind == BufferedRenderOutput.Kind.Text && entry.Content == label) return session.DispatchEvent(region);
      }
      throw new System.InvalidOperationException("no link " + label);
    }

    [Theory]
    [InlineData("(dropdown: bind $w, \"Red\", \"Blue\")", "Red")]
    [InlineData("(meter: bind $two, 4, \"X\")", "50%")]
    [InlineData("(input: \"hi\")", "b")]
    [InlineData("(checkbox: bind $w, \"Yes\")", "Yes")]
    public void AControlInAFlatLinkLabel_StillShowsSomethingToClick(string control, string label)
    {
      var session = At(OutputFeatures.None, "(set: $two to 2)[[" + control + "->b]]", "there");
      var page = session.Render();
      Assert.Equal("<" + label + ">", Text(page));
      var plain = new PlainOutput();
      page.ReplayTo(new HtmlRenderOutput(plain));
      Assert.Contains("<" + label + ">", Text(plain.Inner.Entries));
    }

    [Fact]
    public void AControlThatIsARegion_ActsAlone()
    {
      foreach (var entry in At(OutputFeatures.None, "(checkbox: bind $v, \"q\")").Render().Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginInteractive) Assert.True(entry.Region.IsLink);
    }

    [Theory]
    [InlineData("(force-input: \"a\nb\")", "ab")]
    [InlineData("(force-input-box: \"a\r\nb\")", "a\nb")]
    public void ALineBreakInAForcedText_DoesntStopThePlayer(string source, string whole)
    {
      var session = WithControls(source);
      var control = Only(session.Render());
      for (int typed = 1; typed <= whole.Length; typed++)
        control = Only(session.EnterText(control.Id, control.Text + "z"));
      Assert.Equal(whole, control.Text);
    }

    [Fact]
    public void AnotherHooksTempVariable_DoesntMoveAMeter()
    {
      var session = WithControls("(set: $n to 0)[(set: _x to 1)(meter: bind _x, 10, \"X\", \"(set: $n to it + 1)HP:_x ($n)\")][(set: _x to \"\")(input: bind _x, \"\")]");
      var page = session.Render();
      Assert.Contains("HP:1 (1)", page.Text);
      string field = null;
      foreach (var entry in page.Entries)
        if (entry.Kind == BufferedRenderOutput.Kind.BeginControl && entry.Control.Kind == InputControlKind.TextField) field = entry.Control.Id;
      Assert.Null(session.EnterText(field, "a"));
    }

    [Fact]
    public void AStoredControl_FollowsTheVariableItWasBoundTo()
    {
      var session = WithControls("(set: _x to \"a\")(set: $c to (dropdown: 2bind _x, \"a\", \"b\"))[(for: each _x, \"b\")[$c]](link: \"go\")[(set: _x to \"b\")]");
      var page = session.Render();
      Assert.Equal(0, Only(page).Selected);
      Assert.Equal(1, Only(session.DispatchEvent(Regions(page)[0])).Selected);
    }

    [Fact]
    public void ADropdownInALinkLabel_KeepsItsOptionWhenTheVariableHoldsNone()
    {
      var page = At(OutputFeatures.None, "[[(dropdown: 2bind $v, \"a\", \"b\")->b]](set: $v to \"outside\")", "there").Render();
      Assert.Equal("<a>", Text(page));
    }

    [Fact]
    public void ChoosingInATwoWayDropdown_ReturnsNullWhenNothingElseChanged()
    {
      var session = WithControls("(dropdown: 2bind $v, \"a\", \"b\", \"a\")");
      var control = Only(session.Render());
      Assert.Null(session.ChooseOption(control.Id, 1));
      // The third is the same text as the first, which the variable then names.
      Assert.Equal(0, Only(session.ChooseOption(control.Id, 2)).Selected);
    }

    [Fact]
    public void AControlLeftOpenInAHandBuiltList_IsClosed()
    {
      var session = WithControls("(checkbox: bind $v, \"q\")");
      var page = session.Render();
      page.Entries.RemoveAll(entry => entry.Kind == BufferedRenderOutput.Kind.EndControl);
      var flat = new BufferedRenderOutput();
      page.ReplayTo(new HtmlRenderOutput(flat));
      Assert.EndsWith("</label>", string.Concat(flat.Entries.ConvertAll(entry => entry.Content)));
      Assert.Throws<System.ArgumentNullException>(() => new HtmlRenderOutput(flat).BeginControl(null));
    }
  }
}
