using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Twinelike.Cases;

namespace Twinelike.Probe
{
  /// <summary>
  /// Twinelike's side of every comparison in <c>tools/bench</c>. Each command
  /// reads cases from a file and writes what Twinelike shows, in the shape the
  /// matching real-Harlowe recorder writes, so the two compare item by item.
  /// </summary>
  internal static class Program
  {
    private const string Usage =
      "usage: Twinelike.Probe <command> ...\n" +
      "  markup <cases.json> <out.json> [lists|plain] render snippets, normalised as `record markup`, `lists` or `errors`\n" +
      "  clicks <cases.json> <out.json>               render, fire regions by index, text after each\n" +
      "  nav <cases.json> <out.json>                  go to passages in turn (\"<undo>\", \"<redo>\", \"<click N>\")\n" +
      "  live <cases.json> <out.json>                 tick 16 ms frames, with clicks and held input\n" +
      "  styles <cases.json> <out.json>               the layers around each snippet's first x\n" +
      "  link-t8n <cases.json> <out.json>             the passage transition each snippet's first link plays\n" +
      "  moves <cases.json> <out.json>                how the page leaves and the next arrives when a step or a command in it moves the story\n" +
      "  walks <cases.json> <out.json>                replay walks recorded on real Harlowe\n" +
      "  specs <specs.json> <version> <out-dir> <label>  replay the reference spec checks\n" +
      "  fuzz <feature-coverage.twee> <report.txt> <count> <seed> [cases.json ...]\n" +
      "  timecase <case.txt>                          run one fuzz case and time it\n" +
      "  stack [<shape> <stack-kb>]                   list the shapes, or run one on a small stack";

    private static int Main(string[] args)
    {
      Console.OutputEncoding = new UTF8Encoding(false);
      int code = 2;
      // Deeply nested cases recurse further than a 1 MB main-thread stack allows.
      var worker = new Thread(() => code = Run(args), 16 * 1024 * 1024);
      worker.Start();
      worker.Join();
      return code;
    }

    private static int Run(string[] args)
    {
      string command = args.Length > 0 ? args[0] : "";
      switch (command)
      {
        case "specs" when args.Length == 5:
          return Specs.Run(args[1], args[2], args[3], args[4]);
        case "fuzz" when args.Length >= 5:
          var extra = new List<string>();
          for (int i = 5; i < args.Length; i++) extra.Add(args[i]);
          return Fuzz.Run(args[1], args[2], int.Parse(args[3]), int.Parse(args[4]), extra);
        case "timecase" when args.Length == 2:
          return Fuzz.TimeCase(args[1]);
        case "stack" when args.Length == 1 || args.Length == 3:
          return args.Length == 1 ? ListShapes() : RunShape(args[1], int.Parse(args[2]));
        default:
          if ((args.Length == 3 || args.Length == 4) && Play(command, args[1], args[2], args.Length == 4 ? args[3] : null)) return 0;
          Console.Error.WriteLine(Usage);
          return 2;
      }
    }

    private static bool Play(string command, string casesFile, string outFile, string style)
    {
      string folder = Path.GetDirectoryName(Path.GetFullPath(casesFile));
      string output = CasePlayer.Play(command, File.ReadAllText(casesFile), style, file => File.ReadAllText(Path.Combine(folder, file)));
      if (output != null) Write(outFile, output);
      return output != null;
    }

    private static int ListShapes()
    {
      foreach (string name in Stack.Names) Console.WriteLine(name);
      return 0;
    }

    private static int RunShape(string shape, int stackKb)
    {
      string result = Stack.Run(shape, stackKb);
      if (result == null) Console.Error.WriteLine("no shape " + shape);
      else Console.WriteLine(result);
      return result == null ? 2 : 0;
    }

    private static void Write(string path, string text)
    {
      Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
      File.WriteAllText(path, text, new UTF8Encoding(false));
    }
  }
}
