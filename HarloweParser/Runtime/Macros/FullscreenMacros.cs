using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(link-fullscreen: String, String, [String]) -> Command</c>: a link that
  /// asks the host to fill the screen, or to go back to a window, which it finds
  /// in <see cref="RenderResult.TogglesFullscreen"/>. It shows the first string
  /// in a window and the second when the game fills the screen, rendered again at
  /// each change, and the third without a link when the host allows neither
  /// (<c>link-fullscreen</c> in <c>ts/macrolib/links.ts</c>).
  /// </summary>
  public class LinkFullscreenMacro : IMacro, IControlMacro
  {
    public string Name => "link-fullscreen";
    public int MinArgs => 2;
    public int MaxArgs => 3;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
    {
      for (int i = 0; i < args.Count; i++)
      {
        var error = InputControls.CheckType(Name, args, i, args[i].Kind == HarloweValueKind.String, "a string");
        if (error != null) return error;
      }
      return args[0].AsString.Length == 0 || args[1].AsString.Length == 0
        ? HarloweValue.OfError(LinkMacroSupport.EmptyTextMessage) : null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => InputControls.Run(this, args, context);

    IInputControl IControlMacro.Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error)
    {
      error = null;
      return new Link(args[0].AsString, args[1].AsString, args.Count > 2 ? args[2].AsString : string.Empty, attached);
    }

    private sealed class Link : IInputControl, IFollowsFullscreen
    {
      private readonly string _inWindow, _inFullscreen, _unavailable;
      private readonly bool _isVerbatim;
      private readonly List<StyleSpec> _styles;
      private MacroContext _context;
      private Interaction _click;
      private RenderHookNode _anchor;

      public Link(string inWindow, string inFullscreen, string unavailable, Changer attached)
      {
        _inWindow = inWindow;
        _inFullscreen = inFullscreen;
        _unavailable = unavailable;
        _styles = attached?.TransitionLayers();
        _isVerbatim = attached != null && attached.IsVerbatim;
      }

      private Link(Link like)
      {
        _inWindow = like._inWindow;
        _inFullscreen = like._inFullscreen;
        _unavailable = like._unavailable;
        _isVerbatim = like._isVerbatim;
        _styles = like._styles;
      }

      public bool DefersTransition => true;

      public RenderNode Place => _anchor;

      public void Show(MacroContext context)
      {
        // Reference adds another link for each pass of a (for:) attached to it.
        if (_click != null)
        {
          new Link(this).Show(context);
          return;
        }
        _context = context;
        if (!(context.Output is RenderTreeBuilder builder))
        {
          Write(context.Output);
          return;
        }

        _click = new Interaction
        {
          Order = context.NextWrapOrder(),
          LabelTarget = true,
          Kind = InteractionKind.Click,
          TogglesFullscreen = true,
          RegionId = context.AllocateRegionId(),
          Styles = _styles,
          TempScopes = context.Store?.CaptureScopeChain(),
        };
        if (context.IsPage(builder))
        {
          context.Interactions.Add(_click);
          context.FollowFullscreen(this);
        }

        _anchor = builder.BeginAnchor(_click.RegionId);
        Write(builder);
        builder.EndAnchor();
      }

      private void Write(IRenderOutput output)
      {
        var state = _context.Fullscreen?.Invoke() ?? FullscreenState.Unavailable;
        if (state == FullscreenState.Unavailable)
        {
          if (_unavailable.Length > 0) BodyRenderer.PrintLabel(_unavailable, output, _context, _isVerbatim);
          return;
        }
        string text = state == FullscreenState.Fullscreen ? _inFullscreen : _inWindow;
        if (output is RenderTreeBuilder builder) BodyRenderer.PlantLink(builder, _click.RegionId, text, _context, _isVerbatim);
        else BodyRenderer.PrintLabel(text, output, _context, _isVerbatim);
      }

      public void FullscreenChanged()
      {
        _context.RenderAside(_click.TempScopes, () => Changer.RenderInPlace(
          new List<Changer.RevisionTarget> { new Changer.RevisionTarget(_anchor, RevisionMode.Replace, _styles) },
          null, Write, _context.LiveRoot, _context));
        BodyRenderer.CollapseLabel(_anchor, _context);
      }
    }
  }

  /// <summary>
  /// <c>(checkbox-fullscreen: String) -> Command</c>: a checkbox that's ticked
  /// while the game fills the screen. Ticking or unticking it asks the host for
  /// the change, and it can't be used when the host allows none
  /// (<c>checkbox-fullscreen</c> in <c>ts/macrolib/commands.ts</c>).
  /// </summary>
  public class CheckboxFullscreenMacro : IMacro, IControlMacro
  {
    public string Name => "checkbox-fullscreen";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => InputControls.CheckType(Name, args, 0, args[0].Kind == HarloweValueKind.String, "a string");

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => InputControls.Run(this, args, context);

    IInputControl IControlMacro.Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error)
    {
      error = null;
      return new Checkbox(attached, args[0].AsString);
    }

    private sealed class Checkbox : PageControl, IFollowsFullscreen
    {
      public Checkbox(Changer attached, string label) : base(null, label, attached) { }

      private FullscreenState Window => Context.Fullscreen?.Invoke() ?? FullscreenState.Unavailable;

      protected override InputControl State => InputControl.Checkbox(Id, Window == FullscreenState.Fullscreen, Window == FullscreenState.Unavailable);

      protected override void Shown() => Context.FollowFullscreen(this);

      /// <summary>It changes when the window does, so it doesn't show this yet.</summary>
      public override bool SetChecked(bool isChecked)
      {
        if (Window != FullscreenState.Unavailable && isChecked != (Window == FullscreenState.Fullscreen)) Context.ToggleFullscreen?.Invoke();
        return false;
      }

      public override void Activate() => SetChecked(Window != FullscreenState.Fullscreen);

      public void FullscreenChanged() => Update();
    }
  }
}
