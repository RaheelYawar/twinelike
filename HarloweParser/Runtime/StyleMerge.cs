using System;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Folds the style layers of one composition into one. Reference applies the
  /// CSS of every changer in a composition to the hook's one element, in order,
  /// so a later one replaces what an earlier one set, property by property
  /// (<c>ChangeDescriptor.update</c> in <c>ts/internaltypes/changedescriptor.ts</c>).
  /// What it calls "dependent styles", the values that are functions, go on
  /// after all the others. <see cref="Changer"/> folds its patches' layers with
  /// this, and <see cref="Macros.TextStyleMacro"/> the names in one call, so a
  /// call and a chain of calls give the same layer.
  ///
  /// <para>Fields that stand for one CSS property clear each other, so a host
  /// never has to choose between two fields of a merged layer. The layers given
  /// to <see cref="Add"/> are only read: each belongs to a patch, which every
  /// changer composed from it shares.</para>
  /// </summary>
  internal sealed class StyleMerge
  {
    private static readonly Sides<double> NoPadding = new Sides<double>(0, 0, 0, 0);

    private readonly StyleSpec _into = new StyleSpec();

    // A (box:), a (float-box:), a (button:) and a centred or justified (align:)
    // all write the same few properties of the element. Each sets here what it
    // has and leaves the rest, and Result() works out the shape that makes.
    private FloatBoxSpec _floatBox;
    private bool _isBox;
    private bool _isButton;
    private double _width = 100;
    private double _maxWidth = double.PositiveInfinity;
    private double? _marginLeft;
    private bool _marginAuto;
    private int? _heightLines;

    /// <summary>
    /// <paramref name="css"/> put on an element that has <paramref name="has"/>,
    /// which a repeating <c>(live:)</c> hook can do thousands of times. So CSS
    /// it already ends with isn't added again, and turns about the same axis
    /// add up.
    /// </summary>
    internal static StyleSpec OnElement(StyleSpec has, StyleSpec css)
    {
      var merge = new StyleMerge();
      merge.Add(has);
      int turns = merge._into.Rotations.Count;
      if (css.Css != null && has.Css != null && EndsWithAll(has.Css, css.Css))
      {
        css = css.Clone();
        css.Css = null;
      }
      merge.Add(css);
      var all = merge._into.Rotations;
      if (turns > 0 && all.Count > turns && all[turns].Axis == all[turns - 1].Axis)
      {
        all[turns - 1] = new TextRotation(all[turns].Axis, (all[turns - 1].Degrees + all[turns].Degrees) % 360);
        all.RemoveAt(turns);
      }
      return merge.Result();
    }

    // Whether CSS ends with the same declarations: the end of another one,
    // such as the color:red of background-color:red, isn't them.
    private static bool EndsWithAll(string css, string end)
    {
      if (!css.EndsWith(end, StringComparison.Ordinal)) return false;
      int before = css.Length - end.Length - 1;
      while (before >= 0 && char.IsWhiteSpace(css[before])) before--;
      return before < 0 || css[before] == ';';
    }

    /// <summary>Puts <paramref name="layer"/> over the ones added before it. Null adds nothing.</summary>
    public void Add(StyleSpec layer)
    {
      if (layer == null) return;

      _into.Color = layer.Color ?? _into.Color;
      if (layer.BackgroundImage != null || layer.BackgroundGradient != null)
      {
        _into.BackgroundImage = layer.BackgroundImage;
        _into.BackgroundGradient = layer.BackgroundGradient;
      }
      _into.FontFamily = layer.FontFamily ?? _into.FontFamily;
      _into.Opacity = layer.Opacity ?? _into.Opacity;
      _into.Bold |= layer.Bold;
      _into.Italic |= layer.Italic;
      _into.Column = layer.Column ?? _into.Column;
      if (layer.ColumnCount != 0) _into.ColumnCount = layer.ColumnCount;

      // Both are text-decoration, so (text-style: "underline", "strike") only
      // strikes the text through.
      if (layer.Underline || layer.Strikethrough)
      {
        _into.Underline = layer.Underline;
        _into.Strikethrough = layer.Strikethrough;
      }

      if (layer.BackgroundColor != null)
      {
        Clear(Property.Background);
        _into.BackgroundColor = layer.BackgroundColor;
      }

      // Raising or lowering text also sets its size, so the layer's own size
      // goes on after that: it's how big the raised text is.
      if (layer.Superscript)
      {
        Clear(Property.Shift);
        _into.Superscript = true;
      }
      for (int i = 0; i < layer.Effects.Count; i++) AddEffect(layer.Effects[i]);
      _into.FontSize = layer.FontSize ?? _into.FontSize;

      _into.BorderLines = layer.BorderLines ?? _into.BorderLines;
      _into.BorderWidths = layer.BorderWidths ?? _into.BorderWidths;
      _into.BorderColors = layer.BorderColors ?? _into.BorderColors;
      _into.CornerRadius = layer.CornerRadius ?? _into.CornerRadius;
      // Reference only pads what has no padding, as a box before it does.
      if (!_isBox && _floatBox == null) _into.Padding = _into.Padding ?? layer.Padding;
      _into.TextIndent = layer.TextIndent ?? _into.TextIndent;
      _into.Rotations.AddRange(layer.Rotations);

      AddShape(layer);
      for (int i = 0; i < layer.HostStyles.Count; i++) AddHostStyle(layer.HostStyles[i]);
      if (layer.Css != null) _into.Css += layer.Css;
      _into.Hover = layer.Hover ?? _into.Hover;

      // Twinelike's own macros never put these on a layer that's merged. A
      // composition's transition is kept apart, on HookDescriptor.Transition,
      // and the passes mark whole-page layers later. A host's patch may.
      _into.Transition = layer.Transition ?? _into.Transition;
      _into.TransitionTime = layer.TransitionTime ?? _into.TransitionTime;
      _into.TransitionDelay = layer.TransitionDelay ?? _into.TransitionDelay;
      _into.TransitionSkip = layer.TransitionSkip ?? _into.TransitionSkip;
      _into.TransitionDepart = layer.TransitionDepart ?? _into.TransitionDepart;
      _into.TransitionArrive = layer.TransitionArrive ?? _into.TransitionArrive;
      if (layer.TransitionId != 0) _into.TransitionId = layer.TransitionId;
      _into.WholePage |= layer.WholePage;
      _into.PassageLink |= layer.PassageLink;
      _into.LinkAction = layer.LinkAction ?? _into.LinkAction;
    }

    /// <summary>The one layer they come to. It's the merge's own, so ask for it once, after the last <see cref="Add"/>.</summary>
    public StyleSpec Result()
    {
      TextEffect? animation = null;
      for (int i = 0; i < _into.Effects.Count; i++)
        if (PropertyOf(_into.Effects[i]) == Property.Animation) animation = _into.Effects[i];

      // These two animate the opacity itself, over whatever the element's own is.
      if (animation == TextEffect.Blink || animation == TextEffect.FadeInOut) _into.Opacity = null;

      double width = Math.Min(_width, _maxWidth);
      double? margin = _marginAuto ? (100 - width) / 2 : _marginLeft;

      if (_floatBox == null && !_isBox && !_isButton)
      {
        if (width < 100 || margin > 0) _into.AlignBlock = new AlignBlockSpec(width, margin ?? 0);
        return _into;
      }

      if (_floatBox != null)
      {
        // These animate left or top from 0, in place of the panel's own. A
        // margin still moves it, though an automatic one is 0 on a fixed element.
        bool fidget = animation == TextEffect.Fidget;
        double left = fidget || animation == TextEffect.Shudder || animation == TextEffect.Sway ? 0 : _floatBox.LeftPercent;
        double top = fidget || animation == TextEffect.Rumble || animation == TextEffect.Buoy ? 0 : _floatBox.TopPercent;
        _into.FloatBox = new FloatBoxSpec(left + (_marginLeft ?? 0), top, width, _floatBox.HeightPercent);
      }
      else if (_isBox) _into.Box = new BoxSpec(width, margin ?? 0, _heightLines);

      // A box or float box that's also a button is one element, so the button fills it.
      if (_isButton) _into.Button = _floatBox != null || _isBox ? new ButtonSpec(100, null) : new ButtonSpec(width, margin);
      return _into;
    }

    private void AddHostStyle(HostStyle style)
    {
      for (int i = _into.HostStyles.Count - 1; i >= 0; i--)
        if (_into.HostStyles[i].Name == style.Name) _into.HostStyles.RemoveAt(i);
      _into.HostStyles.Add(style);
    }

    private void AddShape(StyleSpec layer)
    {
      // Reference gives a box its padding when the element's is "0px".
      if ((layer.Box != null || layer.FloatBox != null) && layer.Padding == null && _into.Padding != null && _into.Padding.Equals(NoPadding)) _into.Padding = null;

      _into.Alignment = layer.Alignment ?? _into.Alignment;
      if (layer.AlignBlock != null)
      {
        // Centred and justified text gets max-width: 50%, and centred text a
        // margin, which is automatic when the arrow puts the block in the
        // middle. Reference tells that by the margin too ("alignPercent === 25").
        // Justified text leaves the margin it finds.
        double margin = layer.AlignBlock.MarginLeftPercent;
        _maxWidth = layer.AlignBlock.WidthPercent;
        if (layer.Alignment != TextAlignment.Justify || margin != 0) SetMargin(margin == (100 - _maxWidth) / 2 ? (double?)null : margin);
      }

      if (layer.Button != null)
      {
        _isButton = true;
        _width = layer.Button.WidthPercent;
        if (layer.Button.MarginLeftPercent != null) SetMargin(layer.Button.MarginLeftPercent);
      }

      if (layer.Box != null)
      {
        _isBox = true;
        _width = _maxWidth = layer.Box.WidthPercent;
        SetMargin(layer.Box.MarginLeftPercent);
        _heightLines = layer.Box.HeightLines ?? _heightLines;
      }

      if (layer.FloatBox != null)
      {
        _floatBox = layer.FloatBox;
        _width = _maxWidth = layer.FloatBox.WidthPercent;
      }
    }

    /// <summary>Sets the margin to the element's left. Null is an automatic one, which centres it.</summary>
    private void SetMargin(double? percent)
    {
      _marginLeft = percent;
      _marginAuto = percent == null;
    }

    private void AddEffect(TextEffect effect)
    {
      var property = PropertyOf(effect);
      // Reference's "fidget" is the one animation that's a dependent style, so
      // it goes on after the others wherever it's written.
      if (property == Property.Animation && effect != TextEffect.Fidget && _into.Effects.Contains(TextEffect.Fidget)) return;

      Clear(property);
      _into.Effects.Add(effect);
    }

    /// <summary>Unsets everything that stands for <paramref name="property"/>, for a later value to take its place.</summary>
    private void Clear(Property property)
    {
      for (int i = _into.Effects.Count - 1; i >= 0; i--)
        if (PropertyOf(_into.Effects[i]) == property) _into.Effects.RemoveAt(i);

      if (property == Property.Background) _into.BackgroundColor = null;
      else if (property == Property.Shift)
      {
        _into.Superscript = false;
        _into.FontSize = null;
      }
    }

    /// <summary>What a <see cref="TextEffect"/> sets, which only one effect at a time can: the background colour, how far the text is raised or lowered, its letter spacing, shadow, transform or animation.</summary>
    private enum Property
    {
      Background,
      Shift,
      Spacing,
      Shadow,
      Transform,
      Animation
    }

    private static Property PropertyOf(TextEffect effect)
    {
      switch (effect)
      {
        case TextEffect.Mark:
          return Property.Background;
        case TextEffect.Superscript:
        case TextEffect.Subscript:
          return Property.Shift;
        case TextEffect.Condense:
        case TextEffect.Expand:
          return Property.Spacing;
        case TextEffect.Outline:
        case TextEffect.Shadow:
        case TextEffect.Emboss:
        case TextEffect.Smear:
        case TextEffect.Blur:
        case TextEffect.Blurrier:
          return Property.Shadow;
        case TextEffect.Mirror:
        case TextEffect.UpsideDown:
          return Property.Transform;
        default:
          return Property.Animation;
      }
    }
  }
}
