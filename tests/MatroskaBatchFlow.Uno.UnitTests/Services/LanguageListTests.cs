using MatroskaBatchFlow.Core.Models.AppSettings;
using MatroskaBatchFlow.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace MatroskaBatchFlow.Uno.UnitTests.Services;

/// <summary>
/// Checks the language list that ships with the app.
/// </summary>
public class LanguageListTests
{
    [Theory]
    [InlineData("sk", "Slovak")]
    [InlineData("sl", "Slovenian")]
    [InlineData("et", "Estonian")]
    [InlineData("lv", "Latvian")]
    [InlineData("lt", "Lithuanian")]
    [InlineData("nb", "Norwegian Bokmål")]
    [InlineData("fil", "Filipino")]
    public void Resolve_KnowsLanguageFromShippedList(string code, string expectedName)
    {
        var options = Options.Create(new LanguageOptions { FilePath = Path.Combine("Resources", "languages.json") });
        var provider = new LanguageProvider(options, Substitute.For<ILogger<LanguageProvider>>());

        Assert.Equal(expectedName, provider.Resolve(code).Name);
    }
}
