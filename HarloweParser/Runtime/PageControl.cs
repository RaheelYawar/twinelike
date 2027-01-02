using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A control a macro put on the page, for as long as the page lasts: what
  /// <see cref="InputControl"/> shows a host, what the player does to it, and
  /// the variable it's bound to.
  /// </summary>
  internal abstract class PageControl : IInputControl, IFollowsVariable
  {
    /// <summary>The bound variable. Null for a text field without one.</summary>
    protected readonly VarBindValue Bind;

    /// <summary>The label's markup, or null.</summary>
    private readonly string _label;
    private readonly bool _isVerbatim;

    protected MacroContext Context { get; private set; }
    protected string Id { get; private set; }

    private RenderControlNode _node;
    private RenderHookNode _labelHook;
    private object _tempScopes;

    protected PageControl(VarBindValue bind, string label, Changer attached)
    {
      Bind = bind;
      _label = label;
      _isVerbatim = attached != null && attached.IsVerbatim;
    }

    public bool DefersTransition => false;

    /// <summary>The control as it is now.</summary>
    protected abstract InputControl State { get; }

    /// <summary>Whether it keeps up with its variable.</summary>
    protected virtual bool Follows => Bind != null && Bind.IsTwoWay;

    /// <summary>Anything that renders once, when the control is first shown.</summary>
    protected virtual void Prepare() { }

    /// <summary>It's on the page, where it wasn't before.</summary>
    protected virtual void Shown() { }

    /// <summary>Whether <paramref name="value"/>, now in the variable, is one it can show and doesn't.</summary>
    protected virtual bool IsNew(HarloweValue value) => false;

    /// <summary>Shows a value that <see cref="IsNew"/>.</summary>
    protected virtual void Take(HarloweValue value) => Update();

    /// <summary>The player entered <paramref name="text"/>. False when the control doesn't now show just that, as with the two below.</summary>
    public virtual bool EnterText(string text) => false;

    /// <summary>The player ticked or unticked it.</summary>
    public virtual bool SetChecked(bool isChecked) => false;

    /// <summary>The player chose an option.</summary>
    public virtual bool Choose(int index) => false;

    /// <summary>The player clicked the region that stands for it on a host without controls, or a link in its label.</summary>
    public virtual void Activate() { }

    /// <summary>False once an error has taken its place.</summary>
    public bool IsUsable => _node?.Control != null;

    public bool IsCheckbox => _node?.Control?.Kind == InputControlKind.Checkbox;

    public RenderNode Place => _node;

    public void Show(MacroContext context)
    {
      Context = context;
      if (_node != null)
      {
        _node.Control = null;
        _node.Children.Clear();
      }
      else
      {
        Id = context.AllocateRegionId();
        Prepare();
        // One of its options has opened a dialog, so it isn't finished.
        if (context.Dialog != null) return;
      }
      if (!(context.Output is RenderTreeBuilder builder))
      {
        var sink = new OutputFeatureAdapter(context.Output);
        sink.BeginControl(State);
        if (_label != null) BodyRenderer.PrintLabel(_label, context.Output, context, _isVerbatim);
        sink.EndControl();
        return;
      }

      // One that was off the page for a while may have been forgotten.
      if (context.IsPage(builder) && !context.Controls.ContainsKey(Id))
      {
        context.Controls[Id] = this;
        if (Follows) context.Follow(Bind, this);
        Shown();
      }
      _tempScopes = context.Store?.CaptureScopeChain();
      _node = builder.OpenControl(State);
      if (_label != null)
      {
        _labelHook = builder.BeginAnchor(null);
        BodyRenderer.PrintLabel(_label, builder, context, _isVerbatim);
        builder.EndAnchor();
      }
      builder.EndControl();
    }

    /// <summary>After the control changed: what the page holds for it changes too.</summary>
    protected void Update()
    {
      if (_node?.Control != null) _node.Control = State;
    }

    /// <summary>Sets the variable to what the player did. An error takes the control's place, leaving its label, as in reference.</summary>
    protected void Store(HarloweValue value)
    {
      Update();
      if (Bind == null) return;
      var error = InputControls.Set(Bind, value, Context);
      if (error == null) return;
      _node.Control = null;
      _node.Children.Insert(0, new RenderErrorNode { Message = error.ErrorMessage });
      Context.PageChanged = true;
    }

    /// <summary>Shows the label as it is now.</summary>
    protected void RenderLabelAgain()
    {
      if (_labelHook == null) return;
      Context.RenderAside(_tempScopes, () => Changer.RenderInPlace(
        new List<Changer.RevisionTarget> { new Changer.RevisionTarget(_labelHook, RevisionMode.Replace) },
        null, output => BodyRenderer.PrintLabel(_label, output, Context, _isVerbatim), Context.LiveRoot, Context));
      BodyRenderer.CollapseLabel(_labelHook, Context);
    }

    public void VariableWritten()
    {
      if (_node?.Control == null) return;
      var value = InputControls.Get(Bind, Context);
      if (!IsNew(value) || !Context.IsOnPage(_node)) return;
      Context.PageChanged = true;
      Take(value);
    }
  }
}
