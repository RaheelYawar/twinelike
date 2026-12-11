using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Harlowe.Twee
{
  /// <summary>
  /// Serializes a <see cref="HarloweStory"/> story back to Twee 3 source text.
  /// Counterpart to <see cref="TweeReader"/>; together they support
  /// **interchangeable editing** with Twine 2 — a story round-tripped through
  /// this library produces a Twee file Twine 2 can re-open without losing
  /// metadata.
  ///
  /// <para><b>Lazy reserialization.</b> Each passage carries an
  /// <see cref="HarlowePassage.IsDirty"/> bit. Clean passages (the default)
  /// emit their <see cref="HarlowePassage.RawBody"/> verbatim — no
  /// reformatting, passage-body content preserved as it was read. (Trailing
  /// newlines on a body are normalised away by the reader so the writer can
  /// own inter-passage separation consistently — see
  /// <see cref="Twee.TweeReader"/>; the body proper is left unchanged.)
  /// Dirty passages run their AST through <see cref="MarkupPrinter"/> in
  /// canonical form. Mirrors Twine 2's approach (passage bodies are stored as
  /// opaque strings) so cross-tool diffs are scoped to actually-edited
  /// passages instead of every passage every save.
  /// </para>
  ///
  /// <para><b>StoryData round-trip.</b> Typed fields (<c>ifid</c>,
  /// <c>format</c>, <c>format-version</c>, <c>start</c>) are overlaid onto a
  /// copy of <see cref="HarloweStory.StoryDataExtras"/> before emit, so any keys
  /// the reader didn't surface as typed properties (<c>tag-colors</c>,
  /// <c>zoom</c>, future Twine fields) pass through unchanged.</para>
  ///
  /// <para><b>Header escape.</b> Body lines that start with <c>::</c> are
  /// re-escaped to <c>\::</c> on emit so they don't read as passage headers
  /// when re-parsed. The reader strips the leading backslash.</para>
  /// </summary>
  public class TweeWriter
  {
    /// <summary>
    /// Serialize <paramref name="story"/> as Twee 3 source. Emits in this
    /// order: <c>:: StoryTitle</c> (when set), <c>:: StoryData</c> (when
    /// metadata is non-empty), the story's JavaScript and stylesheet passages,
    /// then each passage in load order. Blocks are separated by a blank line.
    /// The output ends with a single trailing newline.
    ///
    /// <para>Code read from Twee goes back out as it came: the same names,
    /// tags, positions and text. Code taken from HTML or set through
    /// <see cref="HarloweStory.StoryJavaScript"/> or
    /// <see cref="HarloweStory.StoryStylesheet"/> is written as Tweego names
    /// it, <c>Story Stylesheet</c> tagged <c>stylesheet</c> and
    /// <c>Story JavaScript</c> tagged <c>script</c>. Either kind has
    /// <c> 2</c>, <c> 3</c> and so on added to its name when a passage already
    /// has that name, so the output reads back.</para>
    ///
    /// <para>Code bodies get the same <c>\::</c> escape as passages. The Twee
    /// 3 spec has no escape for a content line starting with <c>::</c>, which
    /// CSS can need (<c>::selection</c>), so the escape round-trips through
    /// <see cref="TweeReader"/> but Tweego and Extwee would keep its
    /// backslash.</para>
    /// </summary>
    public string Write(HarloweStory story)
    {
      if (story == null) return string.Empty;

      var blocks = new List<string>();

      if (!string.IsNullOrEmpty(story.StoryName))
        blocks.Add(BuildStoryTitleBlock(story.StoryName));

      string storyDataBlock = BuildStoryDataBlock(story);
      if (storyDataBlock != null) blocks.Add(storyDataBlock);

      AddCodeBlocks(story, blocks);

      foreach (var passage in story.Passages)
      {
        // StoryTitle / StoryData are reserved metadata-carrier names, already
        // emitted above from the story's typed metadata. A content passage that
        // shares one must not be serialized under that header too, or it collides
        // with the synthetic block and corrupts the round-trip: a duplicate
        // :: StoryData fails to re-parse as JSON, a duplicate :: StoryTitle
        // clobbers the title. Mirrors Tweego's passagedata output, which skips
        // StoryTitle/StoryData.
        if (IsReservedPassageName(passage.Name)) continue;
        blocks.Add(BuildPassageBlock(passage));
      }

      var sb = new StringBuilder();
      for (int i = 0; i < blocks.Count; i++)
      {
        if (i > 0) sb.Append("\n\n");
        sb.Append(blocks[i]);
      }
      if (blocks.Count > 0) sb.Append('\n');
      return sb.ToString();
    }

    // The story's code passages, after StoryData. Each keeps its name unless a
    // story passage or another code block already has it, because the reader
    // refuses a duplicate name: a host can add or rename a story passage to
    // the name a script or stylesheet passage read from Twee holds, and can't
    // see that passage to avoid it. Names read from Twee that no passage took
    // are claimed first, then the rest of them, then any the writer makes up,
    // so a renamed block can't push another out of its name.
    private static void AddCodeBlocks(HarloweStory story, List<string> blocks)
    {
      var code = story.CodePassages;
      if (code.Count == 0) return;

      var taken = new HashSet<string>(StringComparer.Ordinal);
      foreach (var passage in story.Passages) taken.Add(passage.Name);
      var names = new string[code.Count];
      for (int i = 0; i < code.Count; i++)
      {
        if (code[i].FromTwee && taken.Add(code[i].Passage.Name)) names[i] = code[i].Passage.Name;
      }
      for (int i = 0; i < code.Count; i++)
      {
        if (code[i].FromTwee && names[i] == null) names[i] = FreeName(code[i].Passage.Name, taken);
      }
      for (int i = 0; i < code.Count; i++)
      {
        if (!code[i].FromTwee && !string.IsNullOrWhiteSpace(code[i].Passage.RawBody))
          names[i] = FreeName(code[i].Passage.Name, taken);
      }

      for (int i = 0; i < code.Count; i++)
      {
        if (names[i] == null) continue;
        HarlowePassage passage = code[i].Passage;
        if (code[i].FromTwee && names[i] == passage.Name)
        {
          blocks.Add(BuildPassageBlock(passage));
          continue;
        }
        blocks.Add(BuildPassageBlock(new HarlowePassage
        {
          Name = names[i],
          Tags = passage.Tags,
          Position = passage.Position,
          RawBody = passage.RawBody
        }));
      }
    }

    // The first of name, "name 2", "name 3", … that nothing has yet, claimed.
    private static string FreeName(string name, HashSet<string> taken)
    {
      string free = name;
      for (int n = 2; taken.Contains(free); n++) free = name + " " + n.ToString(CultureInfo.InvariantCulture);
      taken.Add(free);
      return free;
    }

    private static string BuildStoryTitleBlock(string title)
    {
      // Escape the title the same way passage bodies are, so a name line that
      // begins with :: round-trips instead of being read back as a new passage
      // header. The reader already un-escapes \:: uniformly for every block,
      // the StoryTitle block included, so the write side just completes it.
      var sb = new StringBuilder(":: StoryTitle\n");
      AppendEscapedBody(sb, title);
      return sb.ToString();
    }

    /// <summary>
    /// Builds the <c>:: StoryData</c> block by overlaying typed fields onto a
    /// shallow copy of <see cref="HarloweStory.StoryDataExtras"/>. Typed fields are
    /// authoritative: assigning to a key in place preserves its original
    /// position in the dictionary, while an empty/null typed value
    /// <em>removes</em> the key from the emitted JSON — so clearing
    /// <see cref="HarloweStory.Ifid"/> or removing the start passage actually
    /// drops the stale value from output instead of letting the original
    /// stashed-extras copy survive. Returns <c>null</c> when there is
    /// genuinely nothing to emit so the writer can skip the block entirely.
    /// </summary>
    private static string BuildStoryDataBlock(HarloweStory story)
    {
      var dict = story.StoryDataExtras != null
        ? new Dictionary<string, object>(story.StoryDataExtras)
        : new Dictionary<string, object>();

      ApplyTypedField(dict, "ifid", story.Ifid);
      ApplyTypedField(dict, "format", story.Format);
      ApplyTypedField(dict, "format-version", story.FormatVersion);

      var startPassage = story.GetStartPassage();
      ApplyTypedField(dict, "start", startPassage != null ? startPassage.Name : null);

      if (dict.Count == 0) return null;

      string json = new JsonWriter().Write(dict);
      return ":: StoryData\n" + json;
    }

    /// <summary>
    /// Indexer-assign when <paramref name="value"/> is set (preserves enumeration
    /// position for keys that originally came from <see cref="HarloweStory.StoryDataExtras"/>);
    /// <see cref="Dictionary{TKey, TValue}.Remove(TKey)"/> when it's empty so a
    /// cleared typed field actually disappears from the JSON.
    /// </summary>
    private static void ApplyTypedField(Dictionary<string, object> dict, string key, string value)
    {
      if (string.IsNullOrEmpty(value)) dict.Remove(key);
      else dict[key] = value;
    }

    /// <summary>
    /// The Twee 3 special passage names this writer projects from typed metadata
    /// (<c>:: StoryTitle</c> from <see cref="HarloweStory.StoryName"/>, <c>:: StoryData</c>
    /// from the metadata fields). A content passage sharing one of these names is
    /// not serialized as a passage — the metadata block already represents it.
    /// Case-sensitive, symmetric with the header checks in <see cref="TweeReader"/>.
    /// </summary>
    private static bool IsReservedPassageName(string name)
      => name == "StoryTitle" || name == "StoryData";

    private static string BuildPassageBlock(HarlowePassage passage)
    {
      var sb = new StringBuilder();
      AppendHeader(sb, passage);
      string body = ResolveBody(passage);
      if (!string.IsNullOrEmpty(body))
      {
        sb.Append('\n');
        AppendEscapedBody(sb, body);
      }
      return sb.ToString();
    }

    /// <summary>
    /// Emits <c>:: Name</c> with optional <c>[tag1 tag2]</c> tag block (omitted
    /// when empty) and optional <c>{position-json}</c> block (preserved
    /// verbatim from the reader). Trailing whitespace inside the source name
    /// would have been trimmed by the reader, so we trust <see cref="HarlowePassage.Name"/>.
    /// </summary>
    private static void AppendHeader(StringBuilder sb, HarlowePassage passage)
    {
      sb.Append(":: ");
      AppendEscapedName(sb, passage.Name);
      if (passage.Tags != null && passage.Tags.Count > 0)
      {
        sb.Append(" [");
        for (int i = 0; i < passage.Tags.Count; i++)
        {
          if (i > 0) sb.Append(' ');
          AppendEscapedTag(sb, passage.Tags[i], passage.Name);
        }
        sb.Append(']');
      }
      if (!string.IsNullOrEmpty(passage.Position))
      {
        sb.Append(' ').Append(passage.Position);
      }
    }

    /// <summary>
    /// Append a single Twee 3 tag, escaping <c>[</c>/<c>]</c>/<c>\</c> with a
    /// leading backslash so the reader can round-trip it. Whitespace inside a
    /// tag name is not expressible in the Twee 3 grammar (tags are
    /// whitespace-separated and the spec offers no escape for whitespace
    /// inside a name); we throw rather than silently corrupt the tag block.
    /// </summary>
    private static void AppendEscapedTag(StringBuilder sb, string tag, string passageName)
    {
      if (string.IsNullOrEmpty(tag)) return;
      for (int i = 0; i < tag.Length; i++)
      {
        char c = tag[i];
        if (c == ' ' || c == '\t' || c == '\n' || c == '\r')
          throw new HarloweParseException(
            $"tag '{tag}' contains whitespace, which Twee 3 cannot represent",
            -1, -1, passageName);
        if (c == '\\' || c == '[' || c == ']') sb.Append('\\');
        sb.Append(c);
      }
    }

    /// <summary>
    /// Append a passage name, escaping <c>\</c>, <c>[</c>, <c>]</c>, <c>{</c>,
    /// <c>}</c> with a leading backslash per the Twee 3 spec so the tag- and
    /// position-block metacharacters round-trip through
    /// <see cref="TweeReader"/>'s header parser. Unlike
    /// <see cref="AppendEscapedTag"/>, whitespace is left as-is: passage names
    /// may legitimately contain spaces (<c>:: An overgrown path</c>), and the
    /// grammar separates the name from the optional <c>[tags]</c>/<c>{position}</c>
    /// blocks structurally rather than by escaping.
    /// </summary>
    private static void AppendEscapedName(StringBuilder sb, string name)
    {
      if (string.IsNullOrEmpty(name)) return;
      for (int i = 0; i < name.Length; i++)
      {
        char c = name[i];
        if (c == '\\' || c == '[' || c == ']' || c == '{' || c == '}') sb.Append('\\');
        sb.Append(c);
      }
    }

    /// <summary>
    /// Picks the body source for <paramref name="passage"/>: clean passages
    /// reuse <see cref="HarlowePassage.RawBody"/> (preserved verbatim except
    /// for the trailing-newline normalisation the reader applies, so inter-
    /// passage separation stays the writer's responsibility); dirty (or
    /// RawBody-less) passages run through <see cref="MarkupPrinter"/> in
    /// canonical form.
    ///
    /// <para>Loader-recovered passages whose entire AST is the synthetic
    /// <see cref="Ast.Body.ParseErrorNode"/> stub prefer
    /// <see cref="HarlowePassage.RawBody"/> regardless of <see cref="HarlowePassage.IsDirty"/>
    /// — the stub AST has no representable structure and re-canonicalizing
    /// would silently destroy the broken-but-recoverable original. When
    /// RawBody is missing (programmatic construction), the printer falls back
    /// to the source stashed on the ParseErrorNode itself.</para>
    ///
    /// <para>Passages with only <em>partial</em> parse-error recovery (a real
    /// AST that contains a ParseErrorNode among valid siblings) follow the
    /// normal IsDirty path so consumer-driven AST edits are emitted; the
    /// inline error node prints as its captured source (or empty, for
    /// per-node parser recoveries that have no source text).</para>
    /// </summary>
    private static string ResolveBody(HarlowePassage passage)
    {
      bool wholeStub = passage.Ast != null && Ast.Body.ParseErrorNode.IsWhollyParseError(passage.Ast);
      if (wholeStub && passage.RawBody != null) return passage.RawBody;
      if (!passage.IsDirty && passage.RawBody != null) return passage.RawBody;
      if (passage.Ast != null) return new MarkupPrinter().Print(passage.Ast);
      return passage.RawBody ?? string.Empty;
    }

    /// <summary>
    /// Walks <paramref name="body"/> a character at a time, prepending
    /// <c>\</c> to any <c>::</c> sequence that sits at the start of a line.
    /// The reader strips the leading <c>\</c> on parse, so this is a pure
    /// escape — the body content the user sees is unchanged.
    ///
    /// <para>This <c>\::</c> body-content escape is a <em>library-local</em>
    /// extension. The Twee 3 specification defines escapes only for passage
    /// headers (names/tags), not body content; reference compilers Tweego
    /// and Extwee split on <c>\n::</c> literally and cannot represent a
    /// body line that begins with <c>::</c> at all. The escape is here so
    /// programmatically constructed passages whose bodies legitimately begin
    /// a line with <c>::</c> can round-trip through this library — a
    /// capability the wider ecosystem doesn't offer.</para>
    ///
    /// <para>Known asymmetry: a programmatic body containing a literal
    /// <c>\::</c> at line start (i.e. a real backslash followed by the
    /// header sigil) round-trips lossy — the writer emits <c>\::</c>
    /// unchanged and the reader strips the backslash, dropping the
    /// authored backslash. The symmetric fix would be a counting rule
    /// (writer prefixes one extra <c>\</c> to any <c>\+::</c> run; reader
    /// strips one <c>\</c> from any <c>\+::</c> run), but the failure mode
    /// only triggers for a hand-built body shape that authors essentially
    /// never produce, so the simpler narrow rule stays.</para>
    ///
    /// <para>Line-start detection is LF-only: <c>atLineStart</c> re-arms
    /// when the just-emitted character is <c>\n</c> and only then. Bare
    /// <c>\r</c> (classic-Mac), Unicode line separators (U+2028 / U+2029),
    /// and NEL (U+0085) do not trigger escaping of a following <c>::</c>.
    /// This matches <see cref="TweeReader.SplitLines"/>, which also splits
    /// on <c>\n</c> only — the writer and reader use the same line-ending
    /// model, so the asymmetry is invisible to the ecosystem this library
    /// targets (Twee 3 tooling — Tweego and Extwee also split on LF). A
    /// downstream Twee-aware IDE plugin that recognised <c>\r</c> or
    /// U+2028 as a line break would see an unescaped <c>::</c> for a
    /// programmatic body that mixed those separators with the header
    /// sigil; same hand-built shape as the known asymmetry above, and
    /// just as rare in practice.</para>
    /// </summary>
    private static void AppendEscapedBody(StringBuilder sb, string body)
    {
      if (string.IsNullOrEmpty(body)) return;
      bool atLineStart = true;
      for (int i = 0; i < body.Length; i++)
      {
        char c = body[i];
        if (atLineStart && c == ':' && i + 1 < body.Length && body[i + 1] == ':')
        {
          sb.Append("\\::");
          i++;
          atLineStart = false;
          continue;
        }
        sb.Append(c);
        atLineStart = c == '\n';
      }
    }
  }
}
