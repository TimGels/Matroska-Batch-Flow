using MatroskaBatchFlow.Uno.Utilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatroskaBatchFlow.Uno.UnitTests.Utilities;

public sealed class AppEnvironmentHelperTests
{
    [Theory]
    [InlineData("""{"distribution":"direct","installation":"standalone"}""", "standalone")]
    [InlineData("""{"distribution":"direct","installation":"\uD800"}""", null)]
    [InlineData("""{"distribution":"\uDC00","installation":"installer"}""", null)]
    [InlineData("""{"distribution":"microsoftStore","installation":"installer"}""", null)]
    [InlineData("""{"distribution":"direct","installation":"msix"}""", null)]
    [InlineData("""{"distribution":"direct","installation":"dmg"}""", null)]
    [InlineData("""{"distribution":"direct","installation":"installer","installation":"standalone"}""", null)]
    public void ReadInstallationMethod_OnlyAcceptsValidDirectMarkers(string json, string? expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            Assert.Equal(expected, AppEnvironmentHelper.ReadInstallationMethod(path, NullLogger.Instance));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
