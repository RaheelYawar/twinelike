namespace Harlowe.Runtime
{
  /// <summary>
  /// Semantic text alignment, set by <c>(align:)</c> via its arrow-syntax
  /// argument. Engine integrations translate to whatever their text renderer
  /// accepts — CSS <c>text-align</c>, TMP <c>&lt;align&gt;</c>, BBCode
  /// <c>[center]</c>, etc.
  ///
  /// <para>Where a centred or justified block sits, as in the off-centre
  /// <c>=&gt;&lt;==</c> and <c>==&gt;&lt;=</c>, is on
  /// <see cref="StyleSpec.AlignBlock"/>, not here.</para>
  /// </summary>
  public enum TextAlignment
  {
    Left,
    Center,
    Right,
    Justify
  }
}
