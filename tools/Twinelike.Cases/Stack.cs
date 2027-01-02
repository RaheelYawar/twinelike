using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Harlowe;
using Harlowe.Runtime;

namespace Twinelike.Cases
{
  /// <summary>
  /// Deep recursion of every kind the runtime bounds, to run on a thread with a
  /// small stack. A stack overflow kills the process rather than throwing, so
  /// run each shape in a process of its own where you can, and tell by its end.
  /// </summary>
  public static class Stack
  {
    // Initialised in this order: BuildShapes fills Order.
    private static readonly List<string> Order = new List<string>();
    private static readonly Dictionary<string, string> Shapes = BuildShapes();

    private static Dictionary<string, string> BuildShapes()
    {
      var s = new Dictionary<string, string>();
      void Add(string name, string body) { s[name] = body; Order.Add(name); }

      Add("plain", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](output-data: 1 + ($r: _n - 1))]))($r: 100000)");
      Add("hook", "(set: $r to (macro: num-type _n, [(if: _n > 0)[(output-data: 1 + ($r: _n - 1))](output-data: 0)]))($r: 100000)");
      Add("hooks3", "(set: $r to (macro: num-type _n, [(if: _n > 0)[(if: true)[(if: true)[(output-data: 1 + ($r: _n - 1))]]](output-data: 0)]))($r: 100000)");
      Add("command", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output:)[x]](output:)[($r: _n - 1)]]))($r: 100000)");
      Add("nested-args", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](output-data: (max: 0, (min: 100000, (max: 1, 1 + (1 + (1 + ($r: _n - 1))))))) ]))($r: 100000)");
      Add("for", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](for: each _i, 1)[(output-data: 1 + ($r: _n - 1))]]))($r: 100000)");
      Add("lambda", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](output-data: (altered: via ($r: _n - 1), 1)'s 1st)]))($r: 100000)");
      Add("display", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](display: 'again')(output-data: 1)]))(set: $n to 100000)($r: 100000)");
      Add("printed", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](print: \"(print: ($r: \" + (str: _n - 1) + \"))\")(output-data: 1)]))($r: 100000)");
      Add("partial", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](set: _p to (partial: $r, _n - 1))(output-data: 1 + (_p:))]))($r: 100000)");
      Add("attached", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output:)[x]](output:)[(text-style: 'bold')($r: _n - 1)]]))($r: 100000)");
      Add("plus-chain", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: (text-style: 'bold'))](output-data: (text-style: 'italic'))]))(set: $s to (macro: num-type _n, [(if: _n <= 0)[(output:)[x]](output:)[(text-style: 'bold')+($r: _n)($s: _n - 1)]]))($s: 100000)");
      Add("plus-custom", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output:)[x]](output:)[(text-style: 'bold')+($r: _n - 1)[y]]]))($r: 100000)");
      Add("print-arg", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output:)[x]](output:)[(text-style: 'bold')(print: ($r: _n - 1))]]))($r: 100000)");
      Add("stored", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output:)[x]](set: _c to (print: ($r: _n - 1)))(output:)[(if: true)_c]]))($r: 100000)");
      Add("stored-display", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](set: _d to (display: 'again'))(if: true)_d(output-data: 1)]))($r: 100000)");
      Add("link-loop", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output:)[[[b]]]](output:)[(for: each _i, 1)($r: _n - 1)]]))($r: 100000)");
      Add("macro-nest", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](output-data: "
        + Nest("(max: 0, ", ")", 40, "($r: _n - 1)") + ")]))($r: 100000)");
      Add("paren-nest", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](output-data: "
        + Nest("1 + (", ")", 60, "($r: _n - 1)") + ")]))($r: 100000)");
      Add("hook-nest", "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)]"
        + Nest("(if: true)[", "]", 40, "(output-data: 1 + ($r: _n - 1))") + "]))($r: 100000)");
      Add("lambda-self", "(set: $f to _x via (altered: $f, _x))(print: (altered: $f, 1))");
      Add("lambda-replace", "(set: $f to _x via (str-replaced: \"a\", $f, _x))(print: (str-replaced: \"a\", $f, \"a\"))");
      Add("lambda-pattern", "(set: $f to _x via (str-replaced: (p: alnum-type _q), $f, _x))(print: (str-replaced: (p: alnum), $f, \"a\"))");
      Add("pattern-nest", "(set: $p to (p: alnum-type _a))(set: $q to (p: \"a\"))(for: each _i, ...(range: 1, 98))[(set: $p to (p: $p, str))(set: $q to (p-before: $q))]"
        + "(set: $r to (macro: num-type _n, [(if: _n <= 0)[(output-data: 0)](unpack: \"ab\" into (p: $p))(output-data: (cond: \"a\" matches (p-not-before: $q, \"a\"), 1, 1 + ($r: _n - 1)))]))($r: 100000)(print: (source: $p))");
      Add("lambda-where", "(set: $p to _x where (find: $p, _x)'s length > 0)(print: (find: $p, 1))");
      Add("lambda-fold", "(set: $f to _x making _t via (folded: $f, _x, _t))(print: (folded: $f, 1, 2))");
      Add("show-self", "(set: $x to \"|a)[$x(show: ?a)]\")$x(show: ?a)");
      Add("refs-lines", Nest("|a>[x\n", "]", 120, "x") + "(enchant: ?a's lines, (bg: red))(append: ?a's lines's chars)[y]");
      Add("refs-lines-self", "(set: $x to \"|a>[y\n(append: ?a's lines's last)[$x]]\")$x");
      Add("refs-chars-self", "(set: $x to \"|a>[y(replace: (?a + ?b)'s chars)[$x]]\")$x");
      Add("refs-lines-deep", "|a>[x]" + Repeat("(change: ?a, (text-rotate: 1))", 300) + "(set: $x to \"|b>[y\n(append: ?page's lines's last)[$x]]\")$x");
      Add("scoped-nest", Nest("(char-style: (bg: red))+(line-style: (bg: red))[", "]", 60, "x"));
      Add("scoped-self", "(set: $x to \"(enchant-in: ?a's chars, (bg: red))|a>[y$x]\")$x");
      Add("scoped-live", "(set: $r to (macro: num-type _n, [(if: _n > 0)[(char-style: via (text-size: pos))(print: ($r: _n - 1))](output-data: 1)]))($r: 100000)");
      Add("refs-sum", "(set: $x to \"|a>[y(append: " + Nest("(", " + ?a)'s 1st", 31, "?a") + ")[$x]]\")$x");
      Add("show-self2", "(set: $x to \"|a)[$x$x(show: ?a)]\")$x(show: ?a)");
      Add("show-macro", "(set: $r to (macro: num-type _n, [|a)[(if: _n > 0)[(output-data: 1 + ($r: _n - 1))]](show: ?a)(output-data: 1)]))($r: 100000)");
      Add("show-nest", Nest("|a)[(show: ?a)", "]", 120, "x") + "(show: ?a)");
      Add("show-hidden-nest", Nest("(hidden:)|a>[(show: ?a)", "]", 120, "x") + "(show: ?a)");
      Add("show-display", "(set: $n to 0)|a)[(display: 'again2')](show: ?a)");
      Add("rev-macro", "|a>[x](set: $r to (macro: num-type _n, [(if: _n > 0)[(replace: ?a)[($r: _n - 1)]](output-data: 1)]))($r: 100000)");
      Add("rev-many", Repeat("|a>[x]", 200) + "(replace: ?a)[(append: ?a)[(append: ?a)[(append: ?a)[q]]]]");
      Add("rev-nest", "|a>[x]|a>[y]" + Nest("(append: ?a)[", "]", 120, "q"));
      Add("rev-display", "|a>[x](replace: ?a)[(display: 'again3')]");
      Add("bind-chain", "(set: $a to (a: 1))(print: bind $a" + Repeat("'s 1st", 20000) + ")");
      Add("bind-ring", "(set: $a to \"1(set: $v to $b)\", $b to \"2(set: $v to $a)\")(cycling-link: 2bind $v, $a, $b)");
      Add("meter-self", "(set: $v to 1)(meter: bind $v, 9, \"X\", \"" + Nest("[", "]", 60, "(set: $v to it + 1)(set: $v to it + 1)$v") + "\")");
      Add("meter-ring", "(set: $v to 1, $w to 1)(meter: bind $v, 9, \"X\", \"(set: $w to it + 1)\")(meter: bind $w, 9, \"X\", \"(set: $v to it + 1)\")");
      Add("meter-nest", "(set: $v to 1, $m to \"(meter: bind $v, 9, 'X', $m)\")$m");
      Add("block-nest", "{" + Nest("[\n==>\n=|=\n# [", "]]", 120, "x") + "}");
      Add("brace-macro", "(set: $r to (macro: num-type _n, [" + Nest("{", "}", 100, "(if: _n > 0)[(output-data: 1 + ($r: _n - 1))]") + "(output-data: 1)]))($r: 100000)");
      Add("block-macro", "(set: $r to (macro: num-type _n, [\n==>\n=|=\n# (print: ($r: _n - 1))\n(output-data: 1)]))($r: 100000)");

      Add("unclosed-macro", "(set: $r to (macro: num-type _n, [" + Repeat("(if: true)[=", 40) + "(output-data: ($r: _n - 1))]))($r: 100000)");
      Add("headers-hooks", "x");
      Add("headers-braces", "x");
      Add("headers-blocks", "x");
      Add("block-print", "(set: $s to \"==>\n=|=\n# $s\")$s");
      Add("dialog-nest", Nest("(alert: [", "])", 120, "x"));
      Add("print-nest", Nest("(print: [", "])", 120, "x"));
      Add("error-self", "(set: $x to \"(after-error:)[$x](nope: 1)\")$x");
      Add("error-nest", Nest("(after-error:)[(nope: 1)", "]", 120, "x") + "(nope: 1)");
      Add("error-macro", "(set: $r to (macro: num-type _n, [(if: _n > 0)[(after-error:)[(print: ($r: _n - 1))](nope: 1)](output-data: 1)]))($r: 100000)");
      Add("with-self", "(set: $x to \"(append-with: $x)[y]\")$x");
      Add("with-print", "(set: $x to \"(append-with: '$x')(print: 1)\")$x");
      Add("assert-self", "(set: $x to \"(assert-exists: ?z)$x\")$x");
      Add("dialog-self", "(set: $d to \"(alert: $d)\")$d");
      Add("dialog-macro", "(set: $r to (macro: num-type _n, [(if: _n > 0)[(alert: [(print: ($r: _n - 1))])](output-data: 1)]))($r: 100000)");
      Add("dialog-value", "(set: $r to (macro: num-type _n, [(output-data: (prompt: [(print: ($r: _n - 1))], \"p\"))]))($r: 100000)");
      const string Grow = "(set: $d to 0)(for: each _i, ...(range: 1, 150000))[(set: $d to {0})]";
      foreach (var (name, wrap) in new[] { ("array", "(a: $d)"), ("ds", "(ds: $d)"), ("dm", "(dm: \"k\", $d)") })
      {
        string grown = Grow.Replace("{0}", wrap);
        Add("deep-" + name + "-print", grown + "(print: $d)");
        Add("deep-" + name + "-var", grown + "$d");
        Add("deep-" + name + "-is", grown + "(print: $d is $d)");
        Add("deep-" + name + "-match", grown + "(print: $d matches $d)");
        Add("deep-" + name + "-contains", grown + "(print: (ds: $d) contains $d)");
        Add("deep-" + name + "-spread", grown + "(print: (a: ...(ds: $d, 1))'s length)");
        Add("deep-" + name + "-add", grown + "(print: ((ds: $d) + (ds: $d))'s length)");
        Add("deep-" + name + "-str", grown + "(print: (a: $d) is (a: $d))(set: $e to $d)(print: 1)");
      }

      // Flat source the parser turns into a deep tree: an operator chain is as
      // deep as it's long, and each changer wraps what it styles.
      Add("chain-plus", "(print: 1" + Repeat(" + 1", 100000) + ")");
      Add("chain-mixed", "(print: 1" + Repeat(" + 1 * 1", 20000) + ")");
      Add("chain-possessive", "(set: $a to (a: 1))(print: $a" + Repeat("'s 1st", 20000) + ")");
      Add("chain-type", "(print: num" + Repeat("-type num", 20000) + "-type _a)");
      Add("chain-set-lambda", "(set: $x to 1" + Repeat(" + 1", 20000) + ")(print: (altered: via it" + Repeat(" + it", 20000) + ", 1))");
      const string Doubled = "(set: $c to (text-style: 'bold'))";
      Add("changer-doubled", Doubled + Repeat("(set: $c to $c + $c)", 30) + "$c[x]");
      Add("changer-grown", Doubled + "(for: each _i, ...(range: 1, 5000))[(set: $c to $c + (text-style: 'italic'))]$c[x]");
      Add("changer-inline", Repeat("(text-style: 'bold')+", 10000) + "(text-style: 'bold')[x]");
      Add("changer-1024-nested", Doubled + Repeat("(set: $c to $c + $c)", 10) + Nest("$c[", "]", 60, "x"));
      Add("changer-1024-enchant", Doubled + Repeat("(set: $c to $c + $c)", 10) + Nest("|a>[", "]", 60, "x") + "(enchant: ?a, $c)");
      return s;
    }

    private static string Nest(string open, string close, int n, string inner)
    {
      var sb = new StringBuilder();
      for (int i = 0; i < n; i++) sb.Append(open);
      sb.Append(inner);
      for (int i = 0; i < n; i++) sb.Append(close);
      return sb.ToString();
    }

    private static string Repeat(string s, int n)
    {
      var sb = new StringBuilder();
      for (int i = 0; i < n; i++) sb.Append(s);
      return sb.ToString();
    }

    /// <summary>The shapes' names, in order.</summary>
    public static IReadOnlyList<string> Names => Order;

    /// <summary>Renders one shape on a <paramref name="stackKb"/> KB stack and gives <c>ok</c> and its error count, or null for no such shape.</summary>
    public static string Run(string shape, int stackKb)
    {
      if (!Shapes.TryGetValue(shape, out var body)) return null;
      string result = null;
      var thread = new Thread(() =>
      {
        var story = new HarloweStory { FormatVersion = "3.3.9" };
        story.AddPassage(new HarlowePassage { Name = "Start", RawBody = body });
        story.AddPassage(new HarlowePassage { Name = "again", RawBody = "($r: 100000)" });
        story.AddPassage(new HarlowePassage { Name = "again2", RawBody = "|a)[(display: 'again2')](show: ?a)" });
        story.AddPassage(new HarlowePassage { Name = "again3", RawBody = "|a>[y](replace: ?a)[(display: 'again3')]" });
        if (shape.StartsWith("headers-"))
        {
          string header = shape == "headers-hooks" ? "(if: true)[=" : shape == "headers-braces" ? Repeat("{=", 100) : "==>\n=|=\n* " + Repeat("[=", 100);
          for (int i = 0; i < 400; i++)
            story.AddPassage(new HarlowePassage { Name = "h" + i, RawBody = header, Tags = new List<string> { "header" } });
        }
        story.StartNode = story.GetPassage("Start").Pid;
        var session = new StorySession(story) { OutputFeatures = OutputFeatures.Dialogs };
        var r = session.Render();
        for (int i = 0; i < 20 && r.Dialog != null; i++) r = session.DispatchEvent(r.Dialog.Buttons[0].Id);
        int errors = 0;
        string first = "";
        foreach (var e in r.Entries)
          if (e.Kind == BufferedRenderOutput.Kind.Error) { if (errors++ == 0) first = e.Content; }
        if (first.Length > 110) first = first.Substring(0, 110);
        result = $"ok, {errors} error(s): {first}";
      }, stackKb * 1024);
      thread.Start();
      thread.Join();
      return result;
    }
  }
}
