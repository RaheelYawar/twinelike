namespace Harlowe.Runtime.Saving
{
  /// <summary>
  /// An <see cref="ISaveStorage"/> that can say why a call failed. It's optional, as
  /// <see cref="ILinkLabelOutput"/> is for <see cref="IRenderOutput"/>:
  /// <see cref="ISaveStorage"/> stays frozen at its four members, and a backend that
  /// can tell a damaged or unreadable save from a missing one implements this too.
  ///
  /// <para><see cref="StorySession"/> reads <see cref="LastError"/> straight after a
  /// failed <see cref="ISaveStorage.TryRead"/> or <see cref="ISaveStorage.TryWrite"/>.
  /// A read that fails with a reason is reported as a save that can't be read, in
  /// <see cref="StorySession.LastLoadError"/> and in <c>(load-game:)</c>'s error,
  /// rather than as an empty slot. A write's reason is added to
  /// <see cref="StorySession.LastSaveError"/>.</para>
  /// </summary>
  public interface IReportingSaveStorage : ISaveStorage
  {
    /// <summary>
    /// Why the most recent <see cref="ISaveStorage.TryRead"/>,
    /// <see cref="ISaveStorage.TryWrite"/> or <see cref="ISaveStorage.TryDelete"/>
    /// failed, or null when it succeeded or simply found nothing stored under the
    /// key. Each of those calls sets it afresh.
    /// </summary>
    string LastError { get; }
  }
}
