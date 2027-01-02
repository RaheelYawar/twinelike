namespace Harlowe.Runtime
{
  /// <summary>
  /// An address the story asked to open, with <c>(open-url:)</c> or
  /// <c>(goto-url:)</c>. Opening it is up to the host. It's whatever the story
  /// wrote, relative addresses, files and other programs' addresses included, so
  /// a game that plays stories it doesn't trust should check it first.
  /// </summary>
  public sealed class UrlRequest
  {
    /// <summary>The address, as the story gave it.</summary>
    public readonly string Url;

    /// <summary>
    /// True for <c>(goto-url:)</c>, which in a browser leaves the story's page
    /// for the address. The story itself goes on, so a game that can't leave can
    /// just open it.
    /// </summary>
    public readonly bool LeavesStory;

    public UrlRequest(string url, bool leavesStory)
    {
      Url = url ?? string.Empty;
      LeavesStory = leavesStory;
    }
  }
}
