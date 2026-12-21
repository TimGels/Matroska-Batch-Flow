using MatroskaBatchFlow.Uno.Utilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatroskaBatchFlow.Uno.UnitTests.Utilities;

public sealed class AppEnvironmentHelperTests
{
    [Theory]
    [InlineData("1.2.3-beta.1+build", "1.2.3-beta.1+build")]
    [InlineData("1.2.3.4", "2.0.0")]
    [InlineData(null, "2.0.0")]
    public void GetSemanticApplicationVersion_PrefersInformationalSemVer(string? informationalVersion, string expected)
    {
        var version = AppEnvironmentHelper.GetSemanticApplicationVersion(informationalVersion, new Version(2, 0, 0, 0));

        Assert.Equal(expected, version.ToFullString());
    }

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
