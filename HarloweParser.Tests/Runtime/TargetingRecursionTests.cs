using Xunit;
using static Harlowe.Tests.Runtime.NestedRenderLimitTests;

namespace Harlowe.Tests.Runtime
{
  /// <summary>
  /// The slowest of the <see cref="NestedRenderLimitTests"/>, in a class of
  /// their own because xUnit runs classes side by side.
  /// </summary>
  public class TargetingRecursionTests
  {
    // Each of these macros searches the whole page, so a self-displaying
    // passage used to run thousands of searches over a growing page.
    [Theory]
    [InlineData("a(display: \"Start\")(replace: \"a\")[b](display: \"Start\")")]
    [InlineData("|h>[a](display: \"Start\")(replace: ?h)[b](display: \"Start\")")]
    [InlineData("a(display: \"Start\")(enchant: \"a\", (text-style: \"bold\"))(display: \"Start\")")]
    [InlineData("|h>[a](display: \"Start\")(enchant: ?h, (text-style: \"bold\"))(display: \"Start\")")]
    [InlineData("a(display: \"Start\")(click: \"a\")[b](display: \"Start\")")]
    [InlineData("(link: \"a\")[b](display: \"Start\")(display: \"Start\")")]
    [InlineData("''bold'' //italic// _(display: \"Start\")_unde(replace: \"a\")[ b  c ]rline__ ld'' //italic// __u~~strik(display: \"Start\")_unde~~ ^^super^^")]
    public void SelfDisplayWithATargetingMacro_StopsQuicklyWithAnError(string body)
    {
      var result = RenderWithinDeadline(Story(("Start", body)));

      Assert.Contains("too much nested content", Errors(result));
    }
  }
}
