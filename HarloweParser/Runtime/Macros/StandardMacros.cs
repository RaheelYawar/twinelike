namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// Convenience entry point for wiring the standard macro set onto a fresh
  /// <see cref="MacroRegistry"/>. The session calls <see cref="RegisterAll"/>
  /// once at construction; tests that want the full set use the same call.
  /// Tests that want only a subset register macros directly.
  /// </summary>
  public static class StandardMacros
  {
    /// <summary>Every standard macro, made on first use, once, whichever thread asks.</summary>
    private static class All
    {
      public static readonly MacroRegistry Registry = Make();

      private static MacroRegistry Make()
      {
        var all = new MacroRegistry();
        RegisterAll(all);
        return all;
      }
    }

    /// <summary>True when <paramref name="name"/> is one of the macros <see cref="RegisterAll"/> registers, in any spelling.</summary>
    internal static bool Includes(string name) => All.Registry.Contains(name);

    /// <summary>
    /// Register every standard macro on <paramref name="registry"/>. Order
    /// does not matter; the registry is a flat name lookup. Re-registering
    /// replaces the prior implementation, so this is idempotent.
    /// </summary>
    public static void RegisterAll(MacroRegistry registry)
    {
      registry.Register(new SetMacro());
      registry.Register(new PutMacro());
      registry.Register(new MoveMacro());
      registry.Register(new UnpackMacro());
      registry.Register(new PrintMacro());
      registry.Register(new IfMacro());
      registry.Register(new ElseMacro());
      // One registration covers both spellings: "else-if" and "elseif"
      // normalize to the same key (the dash is stripped).
      registry.Register(new ElseIfMacro("else-if"));
      registry.Register(new UnlessMacro());
      registry.Register(new GotoMacro("goto", isRedirect: false));
      registry.Register(new GotoMacro("redirect", isRedirect: true));
      registry.Register(new UndoMacro());
      registry.Register(new ForgetMacro(undos: true));
      registry.Register(new ForgetMacro(undos: false));
      registry.Register(new MockVisitsMacro());
      registry.Register(new MockTurnsMacro());
      registry.Register(new SaveGameMacro());
      registry.Register(new LoadGameMacro());
      registry.Register(new SavedGamesMacro());
      registry.Register(new DisplayMacro());
      registry.Register(new RandomMacro());
      registry.Register(new EitherMacro());
      registry.Register(new SeedMacro());
      registry.Register(new AMacro());
      registry.Register(new AMacro("array"));
      registry.Register(new RangeMacro());
      registry.Register(new DmMacro());
      registry.Register(new DmMacro("datamap"));
      registry.Register(new SubarrayMacro());
      registry.Register(new ReversedMacro());
      registry.Register(new ShuffledMacro());
      registry.Register(new RotatedMacro());
      registry.Register(new RepeatedMacro());
      registry.Register(new InterlacedMacro());
      registry.Register(new PermutationsMacro());
      registry.Register(new UniqueMacro());
      registry.Register(new CountMacro());
      registry.Register(new NthMacro());
      registry.Register(new JoinedMacro());
      registry.Register(new PluralMacro());
      registry.Register(new SplitMacro("split"));
      registry.Register(new SplitMacro("splitted"));
      registry.Register(new TrimmedMacro());
      registry.Register(new StrReplacedMacro("str-replaced"));
      registry.Register(new StrReplacedMacro("string-replaced"));
      registry.Register(new StrReplacedMacro("replaced"));
      registry.Register(new StrFindMacro("str-find"));
      registry.Register(new StrFindMacro("string-find"));
      foreach (var pattern in PatternMacro.Names) registry.Register(new PatternMacro(pattern.Key, pattern.Value));
      registry.Register(new SourceMacro());
      registry.Register(new VerbatimMacro("verbatim"));
      registry.Register(new VerbatimMacro("v6m"));
      registry.Register(new VerbatimPrintMacro("verbatim-print"));
      registry.Register(new VerbatimPrintMacro("v6m-print"));
      registry.Register(new VerbatimSourceMacro("verbatim-source"));
      registry.Register(new VerbatimSourceMacro("v6m-source"));
      registry.Register(new CollapseMacro());
      registry.Register(new HookMacro());
      registry.Register(new LinkShowMacro());
      registry.Register(new CyclingLinkMacro(isSequence: false));
      registry.Register(new CyclingLinkMacro(isSequence: true));
      registry.Register(new CyclingLinkMacro(isSequence: true, name: "sequence-link"));
      registry.Register(new TextFieldMacro("input", isForced: false, isBox: false));
      registry.Register(new TextFieldMacro("force-input", isForced: true, isBox: false));
      registry.Register(new TextFieldMacro("input-box", isForced: false, isBox: true));
      registry.Register(new TextFieldMacro("force-input-box", isForced: true, isBox: true));
      registry.Register(new DropdownMacro());
      registry.Register(new CheckboxMacro());
      registry.Register(new MeterMacro());
      registry.Register(new DialogMacro("dialog"));
      registry.Register(new DialogMacro("alert"));
      registry.Register(new ConfirmMacro());
      registry.Register(new PromptMacro());
      registry.Register(new RerunMacro());
      // "data-names" also covers reference's "datanames", which normalizes the same.
      registry.Register(new DatamapListMacro("dm-names", DatamapListMacro.Part.Names));
      registry.Register(new DatamapListMacro("datamap-names", DatamapListMacro.Part.Names));
      registry.Register(new DatamapListMacro("data-names", DatamapListMacro.Part.Names));
      registry.Register(new DatamapListMacro("dm-values", DatamapListMacro.Part.Values));
      registry.Register(new DatamapListMacro("datamap-values", DatamapListMacro.Part.Values));
      registry.Register(new DatamapListMacro("data-values", DatamapListMacro.Part.Values));
      registry.Register(new DatamapListMacro("dm-entries", DatamapListMacro.Part.Entries));
      registry.Register(new DatamapListMacro("datamap-entries", DatamapListMacro.Part.Entries));
      registry.Register(new DatamapListMacro("data-entries", DatamapListMacro.Part.Entries));
      registry.Register(new DatasetMacro("ds"));
      registry.Register(new DatasetMacro("dataset"));
      registry.Register(new PassageMacro());
      registry.Register(new RestartMacro("restart"));
      registry.Register(new RestartMacro("reload"));
      registry.Register(new PassagesMacro());
      registry.Register(new MetadataMacro("storylet"));
      registry.Register(new MetadataMacro("urgency"));
      registry.Register(new MetadataMacro("exclusivity"));
      registry.Register(new MetadataMacro("metadata"));
      registry.Register(new OpenStoryletsMacro());
      registry.Register(new VisitedMacro());
      registry.Register(new CondMacro());
      registry.Register(new ModuloMacro());
      registry.Register(new TextMacro("text"));
      registry.Register(new TextMacro("str"));
      registry.Register(new TextMacro("string"));
      registry.Register(new NumMacro("num"));
      registry.Register(new NumMacro("number"));
      registry.Register(new DatatypeMacro());
      registry.Register(new DatapatternMacro());
      registry.Register(new RoundMacro());
      registry.Register(new MinMaxMacro("min", max: false));
      registry.Register(new MinMaxMacro("max", max: true));
      registry.Register(new MathMacro("floor", System.Math.Floor));
      registry.Register(new MathMacro("ceil", System.Math.Ceiling));
      registry.Register(new MathMacro("trunc", System.Math.Truncate));
      registry.Register(new MathMacro("abs", System.Math.Abs));
      registry.Register(new MathMacro("sign", MathMacro.Sign));
      registry.Register(new MathMacro("sqrt", System.Math.Sqrt, rejectNaN: true));
      registry.Register(new MathMacro("exp", System.Math.Exp));
      registry.Register(new MathMacro("log", System.Math.Log, rejectNaN: true));
      registry.Register(new MathMacro("log2", MathMacro.Log2, rejectNaN: true));
      registry.Register(new MathMacro("log10", System.Math.Log10, rejectNaN: true));
      registry.Register(new MathMacro("sin", System.Math.Sin));
      registry.Register(new MathMacro("cos", System.Math.Cos));
      registry.Register(new MathMacro("tan", System.Math.Tan));
      registry.Register(new PowMacro());
      registry.Register(new StringFnMacro("uppercase", s => s.ToUpperInvariant()));
      registry.Register(new StringFnMacro("lowercase", s => s.ToLowerInvariant()));
      registry.Register(new StringFnMacro("str-reversed", StringFnMacro.Reverse));
      registry.Register(new StringFnMacro("string-reversed", StringFnMacro.Reverse));
      registry.Register(new StringFnMacro("upperfirst", s => StringFnMacro.CaseFirst(s, toUpper: true)));
      registry.Register(new StringFnMacro("lowerfirst", s => StringFnMacro.CaseFirst(s, toUpper: false)));
      registry.Register(new SubstringMacro());
      registry.Register(new WordsMacro());
      registry.Register(new StrRepeatedMacro("str-repeated"));
      registry.Register(new StrRepeatedMacro("string-repeated"));
      registry.Register(new StrNthMacro("str-nth"));
      registry.Register(new StrNthMacro("string-nth"));
      registry.Register(new DigitFormatMacro());
      registry.Register(new HistoryMacro());
      registry.Register(new TextStyleMacro());
      registry.Register(new TextColorMacro("text-color"));
      registry.Register(new TextColorMacro("text-colour"));
      registry.Register(new TextColorMacro("color"));
      registry.Register(new TextColorMacro("colour"));
      registry.Register(new BackgroundMacro("background"));
      registry.Register(new BackgroundMacro("bg"));
      registry.Register(new RgbMacro("rgb"));
      registry.Register(new RgbMacro("rgba"));
      registry.Register(new HslMacro("hsl"));
      registry.Register(new HslMacro("hsla"));
      registry.Register(new LchMacro("lch"));
      registry.Register(new LchMacro("lcha"));
      registry.Register(new ComplementMacro());
      registry.Register(new MixMacro());
      registry.Register(new PaletteMacro());
      registry.Register(new GradientMacro());
      registry.Register(new StripesMacro());
      registry.Register(new FontMacro());
      registry.Register(new TextSizeMacro("text-size"));
      registry.Register(new TextSizeMacro("size"));
      registry.Register(new OpacityMacro());
      registry.Register(new CssMacro());
      registry.Register(new HoverStyleMacro());
      registry.Register(new EnchantInMacro());
      registry.Register(new InnerStyleMacro("link-style", new HookNameValue { Name = "link" }));
      registry.Register(new InnerStyleMacro("line-style", new HookNameValue { Name = "page" }.Narrowed(HookStep.Lines)));
      registry.Register(new InnerStyleMacro("char-style", new HookNameValue { Name = "page" }.Narrowed(HookStep.Chars)));
      registry.Register(new BorderMacro("border"));
      registry.Register(new BorderMacro("b4r"));
      foreach (string name in new[] { "border-colour", "border-color", "b4r-colour", "b4r-color" }) registry.Register(new BorderColourMacro(name));
      registry.Register(new PixelsMacro("border-size", 4, PixelsMacro.BorderWidths));
      registry.Register(new PixelsMacro("b4r-size", 4, PixelsMacro.BorderWidths));
      registry.Register(new PixelsMacro("corner-radius", 4, PixelsMacro.Corners));
      registry.Register(new PixelsMacro("text-indent", 1, PixelsMacro.Indent));
      registry.Register(new TextRotateMacro("text-rotate", RotationAxis.Z));
      registry.Register(new TextRotateMacro("text-rotate-x", RotationAxis.X));
      registry.Register(new TextRotateMacro("text-rotate-y", RotationAxis.Y));
      registry.Register(new TextRotateMacro("text-rotate-z", RotationAxis.Z));
      registry.Register(new AlignMacro());
      registry.Register(new BoxMacro());
      registry.Register(new FloatBoxMacro());
      registry.Register(new ButtonMacro());
      foreach (var prefix in new[] { "transition", "t8n" })
      {
        registry.Register(new TransitionMacro(prefix, TransitionField.Transition));
        registry.Register(new TransitionMacro(prefix + "-depart", TransitionField.Depart));
        registry.Register(new TransitionMacro(prefix + "-arrive", TransitionField.Arrive));
        registry.Register(new TransitionMacro(prefix + "-time", TransitionField.Time));
        registry.Register(new TransitionMacro(prefix + "-delay", TransitionField.Delay));
        registry.Register(new TransitionMacro(prefix + "-skip", TransitionField.Skip));
      }
      registry.Register(new FindMacro());
      registry.Register(new AllPassMacro("all-pass"));
      registry.Register(new AllPassMacro("pass"));
      registry.Register(new AlteredMacro());
      registry.Register(new DmAlteredMacro("dm-altered"));
      registry.Register(new DmAlteredMacro("datamap-altered"));
      registry.Register(new SomePassMacro());
      registry.Register(new NonePassMacro());
      registry.Register(new ForMacro("for"));
      registry.Register(new ForMacro("loop"));
      registry.Register(new FoldedMacro());
      registry.Register(new RotatedToMacro());
      registry.Register(new SortedMacro());
      registry.Register(new ReplaceMacro());
      registry.Register(new AppendMacro());
      registry.Register(new PrependMacro());
      registry.Register(new ChangeMacro());
      registry.Register(new EnchantMacro());
      registry.Register(new HooksNamedMacro());
      // Plain interaction macros (combo mode null) reveal their attached hook
      // at the macro's own position; (click-rerun:) — click only, as in
      // reference — survives dispatch and re-renders per activation; the
      // -replace/-append/-prepend combos splice into the target instead.
      registry.Register(new InteractionMacro("click", InteractionKind.Click));
      registry.Register(new InteractionMacro("click-rerun", InteractionKind.Click, null, once: false));
      registry.Register(new InteractionMacro("click-replace", InteractionKind.Click, RevisionMode.Replace));
      registry.Register(new InteractionMacro("click-append", InteractionKind.Click, RevisionMode.Append));
      registry.Register(new InteractionMacro("click-prepend", InteractionKind.Click, RevisionMode.Prepend));
      registry.Register(new InteractionMacro("mouseover", InteractionKind.MouseOver));
      registry.Register(new InteractionMacro("mouseover-replace", InteractionKind.MouseOver, RevisionMode.Replace));
      registry.Register(new InteractionMacro("mouseover-append", InteractionKind.MouseOver, RevisionMode.Append));
      registry.Register(new InteractionMacro("mouseover-prepend", InteractionKind.MouseOver, RevisionMode.Prepend));
      registry.Register(new InteractionMacro("mouseout", InteractionKind.MouseOut));
      registry.Register(new InteractionMacro("mouseout-replace", InteractionKind.MouseOut, RevisionMode.Replace));
      registry.Register(new InteractionMacro("mouseout-append", InteractionKind.MouseOut, RevisionMode.Append));
      registry.Register(new InteractionMacro("mouseout-prepend", InteractionKind.MouseOut, RevisionMode.Prepend));
      // There's no plain (doubleclick:) in 3.3.9 either: it's (click: …, (action: "doubleclick")).
      registry.Register(new InteractionMacro("doubleclick-replace", InteractionKind.DoubleClick, RevisionMode.Replace));
      registry.Register(new InteractionMacro("doubleclick-append", InteractionKind.DoubleClick, RevisionMode.Append));
      registry.Register(new InteractionMacro("doubleclick-prepend", InteractionKind.DoubleClick, RevisionMode.Prepend));
      registry.Register(new ActionMacro());
      // The -goto/-undo command variants (no attached hook): firing navigates
      // to the passage / undoes the turn instead of revealing content.
      registry.Register(new InteractionCommandMacro("click-goto", InteractionKind.Click, undo: false));
      registry.Register(new InteractionCommandMacro("click-undo", InteractionKind.Click, undo: true));
      registry.Register(new InteractionCommandMacro("mouseover-goto", InteractionKind.MouseOver, undo: false));
      registry.Register(new InteractionCommandMacro("mouseover-undo", InteractionKind.MouseOver, undo: true));
      registry.Register(new InteractionCommandMacro("mouseout-goto", InteractionKind.MouseOut, undo: false));
      registry.Register(new InteractionCommandMacro("mouseout-undo", InteractionKind.MouseOut, undo: true));
      registry.Register(new InteractionCommandMacro("doubleclick-goto", InteractionKind.DoubleClick, undo: false));
      registry.Register(new InteractionCommandMacro("doubleclick-undo", InteractionKind.DoubleClick, undo: true));
      // The (link:) family creates its own armed label in place of the hook;
      // the variants differ in what survives the click (see LinkMacro).
      registry.Register(new LinkMacro("link", RevisionMode.Replace, once: true));
      registry.Register(new LinkMacro("link-replace", RevisionMode.Replace, once: true));
      registry.Register(new LinkMacro("link-reveal", RevisionMode.Append, once: true));
      registry.Register(new LinkMacro("link-append", RevisionMode.Append, once: true));
      registry.Register(new LinkMacro("link-repeat", RevisionMode.Append, once: false));
      registry.Register(new LinkMacro("link-rerun", RevisionMode.Replace, once: false));
      registry.Register(new LinkRevealGotoMacro());
      registry.Register(new OpenUrlMacro("open-url", leavesStory: false));
      registry.Register(new OpenUrlMacro("goto-url", leavesStory: true));
      registry.Register(new PageUrlMacro());
      registry.Register(new ScrollMacro());
      registry.Register(new LinkFullscreenMacro());
      registry.Register(new CheckboxFullscreenMacro());
      registry.Register(new LinkGotoMacro());
      registry.Register(new LinkUndoMacro());
      registry.Register(new LinkStoryletMacro());
      registry.Register(new MacroMacro());
      registry.Register(new OutputDataMacro("output-data"));
      registry.Register(new OutputDataMacro("out-data"));
      registry.Register(new OutputMacro("output"));
      registry.Register(new OutputMacro("out"));
      registry.Register(new ErrorMacro());
      registry.Register(new PartialMacro());
      registry.Register(new CustomCommandMacro());
      registry.Register(new HiddenMacro());
      registry.Register(new ShowMacro());
      registry.Register(new HideMacro());
      registry.Register(new LiveMacro());
      registry.Register(new AfterMacro());
      registry.Register(new EventMacro());
      registry.Register(new MoreMacro());
      registry.Register(new StopMacro());
      registry.Register(new AnimateMacro());
      registry.Register(new ContentMacro("append-with", RevisionMode.Append));
      registry.Register(new ContentMacro("prepend-with", RevisionMode.Prepend));
      registry.Register(new ContentMacro("replace-with", RevisionMode.Replace));
      registry.Register(DateMacro.Date());
      registry.Register(DateMacro.Time());
      registry.Register(DateMacro.Weekday());
      registry.Register(DateMacro.Monthday());
      registry.Register(new TestChangerMacro("test-true", shows: true));
      registry.Register(new TestChangerMacro("test-false", shows: false));
      registry.Register(new IgnoreMacro());
      registry.Register(new AssertMacro());
      registry.Register(new AssertExistsMacro());
      registry.Register(new AfterErrorMacro());
      registry.Register(new DebugMacro());
    }
  }
}
