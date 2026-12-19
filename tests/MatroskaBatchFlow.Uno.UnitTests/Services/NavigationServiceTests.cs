using MatroskaBatchFlow.Uno.Contracts.Services;
using MatroskaBatchFlow.Uno.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace MatroskaBatchFlow.Uno.UnitTests.Services;

public class NavigationServiceTests
{
    [Fact]
    public void CanGoBack_BeforeMainWindowExists_ReturnsFalse()
    {
        var service = new NavigationService(Substitute.For<IPageService>(), NullLogger<NavigationService>.Instance);

        Assert.False(service.CanGoBack);
    }
}
