using System.Globalization;
using MatroskaBatchFlow.Core.Models;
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
    [Fact]
    public void ShippedList_HasEveryTwoLetterLanguageThatDotNetKnows()
    {
        var options = Options.Create(new LanguageOptions { FilePath = Path.Combine("Resources", "languages.json") });
        var provider = new LanguageProvider(options, Substitute.For<ILogger<LanguageProvider>>());
        var languages = CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(culture => culture.Name.Length == 2).ToList();

        // The app doesn't report a missing language. It only shows its tracks as "Undetermined".
        var missing = languages.Where(culture => provider.Resolve(culture.Name) == MatroskaLanguageOption.Undetermined);

        Assert.NotEmpty(languages);
        Assert.Empty(missing.Select(culture => culture.EnglishName));
    }
}
