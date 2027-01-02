using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Delivers the library's full event stream to any host output. Implements
  /// every capability interface; per feature, it forwards to the wrapped output
  /// when that output implements the feature's interface and otherwise
  /// <em>lowers</em> the feature to core <see cref="IRenderOutput"/> channels.
  /// There is one adapter rather than a wrapper per feature because a wrapper
  /// exposes only the interfaces it implements itself, so stacking them would
  /// hide a host's support for the other features.
  ///
  /// <para><b>Link-label lowering.</b> From <see cref="BeginLink"/> to the
  /// matching <see cref="EndLink"/>, text is buffered as received (this adapter
  /// escapes nothing, so nothing is escaped twice) and inner links join it with
  /// their targets dropped; HTML, styles and interactive regions are
  /// suppressed; errors are held. <see cref="EndLink"/> then emits one flat
  /// <see cref="Link"/> followed by the errors in order. The text equals
  /// <see cref="Rendering.RenderLinkNode.Text"/>'s flattening, unless that's
  /// blank in a label with HTML in it, such as an image: then it's the target,
  /// so the player has something to click.</para>
  ///
  /// <para><b>Control lowering.</b> <see cref="IControlOutput"/> says what each
  /// kind becomes. A click region standing for a control has the control's id,
  /// which <see cref="StorySession.DispatchEvent"/> takes too. In a flat link
  /// label a control adds only its label's text.</para>
  ///
  /// <para>Stateful across a stream: use one instance per flush or replay.</para>
  /// </summary>
  internal sealed class OutputFeatureAdapter : ILinkLabelOutput, IControlOutput
  {
    private readonly IRenderOutput _inner;

    // How a target shown as a label's text is escaped for the wrapped output, as
    // an adapter in front of this one has done to all other text. Null when it isn't.
    private readonly System.Func<string, string> _escape;

    // The wrapped output's link-label support; null when labels are lowered here.
    private readonly ILinkLabelOutput _linkLabels;

    // The wrapped output's control support; null when controls are lowered here.
    private readonly IControlOutput _controls;

    /// <summary>What wants to know where nodes land in a flush, or null.</summary>
    internal Rendering.ScrollFinder Finder;

    // Whether each open control, innermost last, was lowered to a click region.
    private readonly Stack<bool> _controlRegions = new Stack<bool>();

    // Lowering state for the outermost open label. Depth counts nested brackets;
    // it stays 0 whenever _linkLabels is set, so every core channel forwards.
    private int _labelDepth;
    private string _labelTarget;
    private StringBuilder _labelText;
    private bool _labelHasHtml;
    private List<string> _labelErrors;

    /// <summary>Wrap <paramref name="inner"/>, forwarding each feature it implements and lowering the rest.</summary>
    public OutputFeatureAdapter(IRenderOutput inner, System.Func<string, string> escape = null)
      : this(inner, OutputFeatures.LinkLabels | OutputFeatures.Controls, escape) { }

    /// <summary>With only the features in <paramref name="forward"/> forwarded, whatever else <paramref name="inner"/> implements.</summary>
    private OutputFeatureAdapter(IRenderOutput inner, OutputFeatures forward, System.Func<string, string> escape = null)
    {
      _inner = inner;
      _escape = escape;
      _linkLabels = (forward & OutputFeatures.LinkLabels) != 0 ? inner as ILinkLabelOutput : null;
      _controls = (forward & OutputFeatures.Controls) != 0 ? inner as IControlOutput : null;
    }

    /// <summary>The link-label sink behind <paramref name="output"/>, seeing through an adapter. Null when the output would receive labels lowered.</summary>
    public static ILinkLabelOutput LinkLabelsOf(IRenderOutput output)
      => output is OutputFeatureAdapter adapter ? adapter._linkLabels : output as ILinkLabelOutput;

    /// <summary>
    /// Lowers every control in a finished, balanced stream, as an output without
    /// <see cref="IControlOutput"/> receives it. Returns
    /// <paramref name="entries"/> itself when it holds none. The place of each
    /// entry in the result goes in <paramref name="places"/>.
    /// </summary>
    public static List<BufferedRenderOutput.Entry> LowerControls(List<BufferedRenderOutput.Entry> entries, int[] places = null)
    {
      bool any = false;
      for (int i = 0; i < entries.Count && !any; i++) any = entries[i].Kind == BufferedRenderOutput.Kind.BeginControl;
      for (int i = 0; places != null && i < places.Length; i++) places[i] = i;
      if (!any) return entries;
      var lowered = new BufferedRenderOutput();
      var adapter = new OutputFeatureAdapter(lowered, OutputFeatures.None);
      for (int i = 0; i < entries.Count; i++)
      {
        if (places != null) places[i] = lowered.Entries.Count;
        if (entries[i].Kind == BufferedRenderOutput.Kind.BeginControl || entries[i].Kind == BufferedRenderOutput.Kind.EndControl)
          entries[i].ReplayTo(adapter);
        else
          lowered.Entries.Add(entries[i]);
      }
      return lowered.Entries;
    }

    /// <summary>
    /// Lower every bracket in a finished, balanced stream to a flat
    /// <see cref="BufferedRenderOutput.Kind.Link"/> entry followed by the
    /// label's errors. Each such entry keeps the label's other events, so a
    /// later replay into an <see cref="ILinkLabelOutput"/> can still emit the
    /// bracket. Returns <paramref name="entries"/> itself when it holds none. The
    /// place of each entry in the result goes in <paramref name="places"/>.
    /// </summary>
    public static List<BufferedRenderOutput.Entry> LowerEntries(List<BufferedRenderOutput.Entry> entries, int[] places = null)
    {
      List<BufferedRenderOutput.Entry> lowered = null;
      for (int i = 0; i < entries.Count; i++)
      {
        if (places != null) places[i] = lowered?.Count ?? i;
        if (entries[i].Kind == BufferedRenderOutput.Kind.BeginLink)
        {
          if (lowered == null) lowered = entries.GetRange(0, i);
          int begin = i;
          i = LowerLabel(entries, i, lowered);
          for (int inside = begin + 1; places != null && inside <= i; inside++) places[inside] = places[begin];
        }
        else if (lowered != null)
        {
          lowered.Add(entries[i]);
        }
      }
      return lowered ?? entries;
    }

    /// <summary>Lower the bracket opening at <paramref name="begin"/> into <paramref name="lowered"/>; returns the index of its closing entry.</summary>
    private static int LowerLabel(List<BufferedRenderOutput.Entry> entries, int begin, List<BufferedRenderOutput.Entry> lowered)
    {
      var capture = new BufferedRenderOutput();
      var adapter = new OutputFeatureAdapter(capture, OutputFeatures.Controls);
      var label = new List<BufferedRenderOutput.Entry>();
      int depth = 0;
      int i = begin;
      for (; ; i++)
      {
        var entry = entries[i];
        if (entry.Kind == BufferedRenderOutput.Kind.BeginLink) depth++;
        else if (entry.Kind == BufferedRenderOutput.Kind.EndLink) depth--;
        entry.ReplayTo(adapter);
        if (depth == 0) break;
        // Errors become separate entries after the link, so keeping them in
        // the label too would deliver them twice on a bracketed replay.
        if (i > begin && entry.Kind != BufferedRenderOutput.Kind.Error) label.Add(entry);
      }
      var link = capture.Entries[0];
      link.StructuredLabel = label;
      link.StructuredLabelText = link.Content;
      lowered.AddRange(capture.Entries);
      return i;
    }

    public void Text(string content)
    {
      if (_labelDepth > 0) _labelText.Append(content);
      else _inner.Text(content);
    }

    public void Html(string rawHtml)
    {
      if (_labelDepth == 0) _inner.Html(rawHtml);
      else _labelHasHtml = true;
    }

    /// <summary>
    /// A tag standing for a style or a region, from an adapter that writes those
    /// as HTML. A flat label drops it like the style, where the author's own HTML
    /// counts as something to see.
    /// </summary>
    internal void StyleTag(string tag)
    {
      if (_labelDepth == 0) _inner.Html(tag);
    }

    public void Link(string text, string target)
    {
      if (_labelDepth > 0) _labelText.Append(text);
      else _inner.Link(text, target);
    }

    public void Error(string message)
    {
      if (_labelDepth == 0)
      {
        _inner.Error(message);
        return;
      }
      if (_labelErrors == null) _labelErrors = new List<string>();
      _labelErrors.Add(message);
    }

    public void PushStyle(StyleSpec style)
    {
      if (_labelDepth == 0) _inner.PushStyle(style);
    }

    public void PopStyle()
    {
      if (_labelDepth == 0) _inner.PopStyle();
    }

    public void BeginInteractive(InteractiveRegion region)
    {
      if (_labelDepth == 0) _inner.BeginInteractive(region);
    }

    public void EndInteractive()
    {
      if (_labelDepth == 0) _inner.EndInteractive();
    }

    public void BeginLink(string target)
    {
      if (_linkLabels != null)
      {
        _linkLabels.BeginLink(target);
        return;
      }
      if (_labelDepth++ > 0) return;
      _labelTarget = target;
      _labelText = new StringBuilder();
      _labelHasHtml = false;
      _labelErrors = null;
    }

    public void EndLink()
    {
      if (_linkLabels != null)
      {
        _linkLabels.EndLink();
        return;
      }
      if (_labelDepth == 0 || --_labelDepth > 0) return;

      var text = _labelText.ToString();
      var target = _labelTarget;
      var errors = _labelErrors;
      _labelTarget = null;
      _labelText = null;
      _labelErrors = null;

      if (_labelHasHtml && string.IsNullOrWhiteSpace(text)) text = _escape == null ? target : _escape(target);
      _inner.Link(text, target);
      if (errors == null) return;
      for (int i = 0; i < errors.Count; i++) _inner.Error(errors[i]);
    }

    public void BeginControl(InputControl control)
    {
      if (control == null) throw new System.ArgumentNullException(nameof(control));
      if (_labelDepth > 0)
      {
        InLabel(control);
        return;
      }
      if (_controls != null)
      {
        _controls.BeginControl(control);
        return;
      }
      bool isRegion = control.Kind == InputControlKind.Dropdown || control.Kind == InputControlKind.Checkbox && !control.IsDisabled;
      _controlRegions.Push(isRegion);
      if (isRegion) _inner.BeginInteractive(new InteractiveRegion { Id = control.Id, Kind = InteractionKind.Click, IsLink = true });
      switch (control.Kind)
      {
        case InputControlKind.Dropdown:
          LoweredText(control.Options[control.Selected]);
          break;
        case InputControlKind.Checkbox:
          _inner.Text(control.IsChecked ? "[x] " : "[ ] ");
          break;
        case InputControlKind.Meter:
          if (!control.HasLabel) _inner.Text(Percent(control));
          break;
        default:
          _inner.Error("This game can't show a text field here yet.");
          break;
      }
    }

    private static string Percent(InputControl control) => HarloweValue.FormatNumber(System.Math.Round(control.FillPercent)) + "%";

    /// <summary>A control in a flat link label: the text it shows, if any. A label with no more than a field in it shows the passage's name.</summary>
    internal void InLabel(InputControl control)
    {
      if (_labelDepth == 0) return;
      _labelHasHtml = true;
      string text = control.Kind == InputControlKind.Dropdown ? control.Options[control.Selected]
        : control.Kind == InputControlKind.Meter && !control.HasLabel ? Percent(control) : string.Empty;
      _labelText.Append(_escape == null ? text : _escape(text));
    }

    private void LoweredText(string text) => _inner.Text(_escape == null ? text : _escape(text));

    public void EndControl()
    {
      if (_labelDepth > 0) return;
      if (_controls != null) _controls.EndControl();
      else if (_controlRegions.Count > 0 && _controlRegions.Pop()) _inner.EndInteractive();
    }
  }
}
