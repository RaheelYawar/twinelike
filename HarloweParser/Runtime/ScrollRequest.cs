namespace Harlowe.Runtime
{
  /// <summary>
  /// Something a <c>(scroll:)</c> asked the host to scroll: to a place in the
  /// page or a box, when <see cref="Target"/> is -1, or until a part of the
  /// page shows. The host picks how fast, and a host that shows whole pages can
  /// leave these alone.
  /// </summary>
  public sealed class ScrollRequest
  {
    /// <summary>
    /// The index in <see cref="RenderResult.Entries"/> of the first entry of what
    /// to show, or -1. Harlowe scrolls the page, and every box around it, until
    /// it's at the top or nothing more is below. What's in a link's label counts as
    /// the link, when the host gets that as one entry.
    /// </summary>
    public readonly int Target;

    /// <summary>How far to scroll, from 0 for the top to 1 for the bottom. 0 when there's a <see cref="Target"/>.</summary>
    public readonly double Position;

    /// <summary>
    /// What <see cref="Position"/> is a place in: the index in
    /// <see cref="RenderResult.Entries"/> of the style layer with the
    /// <see cref="StyleSpec.Box"/> or <see cref="StyleSpec.FloatBox"/>, or -1
    /// for the page.
    /// </summary>
    public readonly int Box;

    public ScrollRequest(int target, double position, int box)
    {
      Target = target;
      Position = position;
      Box = box;
    }
  }

  /// <summary>A <c>(scroll:)</c> whose hooks are still to be found: to <see cref="To"/>, or to <see cref="Position"/> when that's null.</summary>
  internal sealed class ScrollCall
  {
    public readonly HookNameValue In, To;
    public readonly double Position;

    public ScrollCall(HookNameValue @in, double position, HookNameValue to)
    {
      In = @in;
      Position = position;
      To = to;
    }
  }
}
