using Harlowe.Runtime;
using Xunit;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// Direct tests for <see cref="StyleSpec"/>: equality, hashing, and the
  /// <see cref="StyleSpec.IsEmpty"/> shortcut. The spec is a plain semantic
  /// container — no rendering behaviour lives on it.
  /// </summary>
  public class StyleSpecTests
  {
    [Fact]
    public void Default_IsEmpty()
    {
      Assert.True(new StyleSpec().IsEmpty);
    }

    [Fact]
    public void AnyFlagSet_NotEmpty()
    {
      Assert.False(new StyleSpec { Bold = true }.IsEmpty);
      Assert.False(new StyleSpec { Italic = true }.IsEmpty);
      Assert.False(new StyleSpec { Underline = true }.IsEmpty);
      Assert.False(new StyleSpec { Strikethrough = true }.IsEmpty);
    }

    [Fact]
    public void AnyValueSet_NotEmpty()
    {
      Assert.False(new StyleSpec { Color = "red" }.IsEmpty);
      Assert.False(new StyleSpec { BackgroundColor = "blue" }.IsEmpty);
      Assert.False(new StyleSpec { BackgroundImage = "sky.png" }.IsEmpty);
      Assert.False(new StyleSpec { FontFamily = "serif" }.IsEmpty);
      Assert.False(new StyleSpec { FontSize = "120%" }.IsEmpty);
      Assert.False(new StyleSpec { Opacity = 0.5 }.IsEmpty);
      Assert.False(new StyleSpec { Alignment = TextAlignment.Center }.IsEmpty);
    }

    [Fact]
    public void EffectsSet_NotEmpty()
    {
      var s = new StyleSpec();
      s.Effects.Add(TextEffect.Blur);
      Assert.False(s.IsEmpty);
    }

    [Fact]
    public void Equals_SameEffects_IsEqual()
    {
      var a = new StyleSpec();
      a.Effects.Add(TextEffect.Mark);
      a.Effects.Add(TextEffect.Shudder);
      var b = new StyleSpec();
      b.Effects.Add(TextEffect.Mark);
      b.Effects.Add(TextEffect.Shudder);
      Assert.Equal(a, b);
      Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Equals_DifferentEffectOrder_NotEqual()
    {
      // Order is preserved and matters — two specs with the same effects in
      // different order are NOT equal. Composition order would alter render.
      var a = new StyleSpec();
      a.Effects.Add(TextEffect.Mark);
      a.Effects.Add(TextEffect.Shudder);
      var b = new StyleSpec();
      b.Effects.Add(TextEffect.Shudder);
      b.Effects.Add(TextEffect.Mark);
      Assert.NotEqual(a, b);
    }

    [Fact]
    public void Equals_DifferentOpacity_NotEqual()
    {
      Assert.NotEqual(
        new StyleSpec { Opacity = 0.5 },
        new StyleSpec { Opacity = 0.8 });
    }

    [Fact]
    public void Equals_DifferentAlignment_NotEqual()
    {
      Assert.NotEqual(
        new StyleSpec { Alignment = TextAlignment.Center },
        new StyleSpec { Alignment = TextAlignment.Right });
    }

    [Fact]
    public void Equals_SameFlags_IsEqual()
    {
      Assert.Equal(
        new StyleSpec { Bold = true, Italic = true },
        new StyleSpec { Bold = true, Italic = true });
    }

    [Fact]
    public void Equals_DifferentFlags_NotEqual()
    {
      Assert.NotEqual(
        new StyleSpec { Bold = true },
        new StyleSpec { Italic = true });
    }

    [Fact]
    public void Equals_SameValues_IsEqual()
    {
      Assert.Equal(
        new StyleSpec { Color = "red", FontSize = "120%" },
        new StyleSpec { Color = "red", FontSize = "120%" });
    }

    [Fact]
    public void Equals_DifferentValues_NotEqual()
    {
      Assert.NotEqual(
        new StyleSpec { Color = "red" },
        new StyleSpec { Color = "blue" });
    }

    [Fact]
    public void Equals_NullVsUnset_AreSame()
    {
      // Color = null is the same as unset.
      Assert.Equal(
        new StyleSpec(),
        new StyleSpec { Color = null });
    }

    [Fact]
    public void Equals_NotEqualToNonStyleSpec()
    {
      Assert.False(new StyleSpec().Equals("not a spec"));
      Assert.False(new StyleSpec().Equals(null));
    }

    [Fact]
    public void GetHashCode_StableForEqualSpecs()
    {
      var a = new StyleSpec { Bold = true, Color = "red" };
      var b = new StyleSpec { Bold = true, Color = "red" };
      Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Effects_FreshSpec_IsNonNullEmpty()
    {
      // Class-level invariant: Effects is always non-null. The field is
      // readonly + initialized, so this holds by construction.
      var s = new StyleSpec();
      Assert.NotNull(s.Effects);
      Assert.Empty(s.Effects);
    }

    [Fact]
    public void Clone_EmptyEffects_ProducesIndependentNonNullEmpty()
    {
      // Regression: a previous Clone explicitly propagated null Effects, which
      // could only happen via reassignment but violated the class invariant
      // either way. With Effects readonly, both source and clone always have
      // a non-null list — and the two are independent.
      var original = new StyleSpec();
      var clone = original.Clone();
      Assert.NotNull(clone.Effects);
      Assert.Empty(clone.Effects);
      clone.Effects.Add(TextEffect.Mark);
      Assert.Empty(original.Effects);
    }

    [Fact]
    public void Clone_NonEmptyEffects_CopiesContentsIndependently()
    {
      var original = new StyleSpec();
      original.Effects.Add(TextEffect.Mark);
      original.Effects.Add(TextEffect.Shudder);
      var clone = original.Clone();
      Assert.Equal(2, clone.Effects.Count);
      Assert.Equal(TextEffect.Mark, clone.Effects[0]);
      Assert.Equal(TextEffect.Shudder, clone.Effects[1]);
      clone.Effects.Add(TextEffect.Blur);
      Assert.Equal(2, original.Effects.Count);
    }

    /// <summary>
    /// Every public field must take part in <see cref="StyleSpec.IsEmpty"/>,
    /// <see cref="StyleSpec.Equals"/>, <see cref="StyleSpec.GetHashCode"/> and
    /// <see cref="StyleSpec.Clone"/>, except that the marks,
    /// <see cref="StyleSpec.WholePage"/> and <see cref="StyleSpec.PassageLink"/>,
    /// style nothing by themselves, so a layer with only one is empty. Setting
    /// one field at a time catches a new field left out of any of them.
    /// </summary>
    [Fact]
    public void EveryField_TakesPartInIsEmptyEqualsHashAndClone()
    {
      var blank = new StyleSpec();
      var fields = typeof(StyleSpec).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
      Assert.NotEmpty(fields);
      foreach (var field in fields)
      {
        var spec = new StyleSpec();
        SetSample(spec, field);

        if (field.Name == nameof(StyleSpec.WholePage) || field.Name == nameof(StyleSpec.PassageLink))
          Assert.True(spec.IsEmpty, field.Name + " alone styles nothing");
        else Assert.False(spec.IsEmpty, field.Name + " is left out of IsEmpty");
        Assert.False(spec.Equals(blank), field.Name + " is left out of Equals");
        Assert.NotEqual(blank.GetHashCode(), spec.GetHashCode());
        var clone = spec.Clone();
        Assert.True(clone.Equals(spec), field.Name + " is left out of Clone");
        Assert.Equal(spec.GetHashCode(), clone.GetHashCode());
      }
    }

    /// <summary>
    /// Sets one field of <paramref name="spec"/> to a value that isn't its
    /// default. A field of a type this doesn't know fails the test until it
    /// learns a value for that type.
    /// </summary>
    internal static void SetSample(StyleSpec spec, System.Reflection.FieldInfo field)
    {
      var type = field.FieldType;
      if (field.Name == nameof(StyleSpec.Effects)) spec.Effects.Add(TextEffect.Blur);
      else if (field.Name == nameof(StyleSpec.HostStyles)) spec.HostStyles.Add(new HostStyle("wave", new[] { HarloweValue.OfNumber(3) }));
      else if (field.Name == nameof(StyleSpec.Rotations)) spec.Rotations.Add(new TextRotation(RotationAxis.X, 30));
      else if (type == typeof(Sides<BorderLine>)) field.SetValue(spec, new Sides<BorderLine>(BorderLine.Solid, BorderLine.None, BorderLine.Dotted, BorderLine.Double));
      else if (type == typeof(Sides<double>)) field.SetValue(spec, new Sides<double>(1, 2, 3, 4));
      else if (type == typeof(Sides<string>)) field.SetValue(spec, new Sides<string>("red", "blue", "red", "x"));
      else if (type == typeof(StyleSpec)) field.SetValue(spec, new StyleSpec { Bold = true });
      else if (type == typeof(CornerRadii)) field.SetValue(spec, new CornerRadii(1, 2, 3, 4));
      else if (type == typeof(bool)) field.SetValue(spec, true);
      else if (type == typeof(string)) field.SetValue(spec, "x");
      else if (type == typeof(double?)) field.SetValue(spec, 0.5);
      else if (type == typeof(int?) || type == typeof(int)) field.SetValue(spec, 7);
      else if (type == typeof(long)) field.SetValue(spec, 7L);
      else if (type == typeof(InteractionKind?)) field.SetValue(spec, InteractionKind.DoubleClick);
      else if (type == typeof(TextAlignment?)) field.SetValue(spec, TextAlignment.Center);
      else if (type == typeof(BoxSpec)) field.SetValue(spec, new BoxSpec(50, 25, 3));
      else if (type == typeof(FloatBoxSpec)) field.SetValue(spec, new FloatBoxSpec(10, 20, 30, 40));
      else if (type == typeof(ButtonSpec)) field.SetValue(spec, new ButtonSpec(60, 20));
      else if (type == typeof(AlignBlockSpec)) field.SetValue(spec, new AlignBlockSpec(50, 17));
      else if (type == typeof(GradientSpec)) field.SetValue(spec, GradientSpec.FromCss("linear-gradient(red, blue)"));
      else if (type == typeof(ColumnSpec)) field.SetValue(spec, new ColumnSpec(50, 1, 2));
      else Assert.Fail($"StyleSpec.{field.Name} has a type ({type.Name}) SetSample doesn't set yet.");
    }

    [Fact]
    public void Box_SetsAValueLayer()
    {
      var spec = new StyleSpec { Box = new BoxSpec(50, 25, null) };
      Assert.False(spec.IsEmpty);
      Assert.Equal(spec, new StyleSpec { Box = new BoxSpec(50, 25, null) });
      Assert.NotEqual(spec, new StyleSpec { Box = new BoxSpec(50, 25, 1) });
    }
  }
}
