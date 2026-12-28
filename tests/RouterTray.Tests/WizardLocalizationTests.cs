using System.Collections;
using System.Globalization;
using System.Resources;

namespace RouterTray.Tests;

public sealed class WizardLocalizationTests
{
    private static readonly string[] SupportedLocalizedCultures =
    [
        "da",
        "de",
        "es",
        "fi",
        "fr",
        "it",
        "pl",
        "pt",
        "ru",
        "sv",
        "tr",
        "uk"
    ];

    [Theory]
    [InlineData("")]
    [MemberData(nameof(LocalizedCultures))]
    public void ApplicationResources_AreCompleteAndFormatEveryArgument(string cultureName)
    {
        var manager = new ResourceManager("RouterTray.Resources.Strings", typeof(UiText).Assembly);
        var neutral = Assert.IsAssignableFrom<ResourceSet>(manager.GetResourceSet(
            CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false));
        var culture = CultureInfo.GetCultureInfo(cultureName);
        var resources = Assert.IsAssignableFrom<ResourceSet>(manager.GetResourceSet(
            culture, createIfNotExists: true, tryParents: false));

        // Missing neutral keys silently appear as identifiers in UiText.Get.
        if (cultureName.Length == 0)
        {
            foreach (var property in typeof(UiText).GetProperties())
                Assert.False(string.IsNullOrWhiteSpace(neutral.GetString(property.Name)), property.Name);
        }

        foreach (DictionaryEntry entry in neutral)
        {
            var key = (string)entry.Key;
            var value = resources.GetString(key);
            Assert.False(string.IsNullOrWhiteSpace(value), $"Missing '{key}' for '{cultureName}'.");
            if (!key.EndsWith("Format", StringComparison.Ordinal)) continue;

            // Render each placeholder using the number of arguments the application actually passes.
            // This catches unmatched braces, escaped placeholders and dropped or out-of-range indices.
            var formatter = typeof(UiText).GetMethod(key[..^"Format".Length]);
            Assert.NotNull(formatter);
            var arguments = formatter.GetParameters().Select(p => $"<arg{p.Position}>").ToArray();
            var formatted = string.Format(culture, value, arguments);
            foreach (var argument in arguments)
                Assert.True(formatted.Contains(argument), $"'{key}' for '{cultureName}' lost {argument}.");
        }
    }

    [Theory]
    [InlineData("")]
    [MemberData(nameof(LocalizedCultures))]
    public void WizardGuidance_IdentifiesTheCorrectSignInMethodAndRouterService(string cultureName)
    {
        var manager = new ResourceManager("RouterTray.Resources.Strings", typeof(UiText).Assembly);
        var resources = Assert.IsAssignableFrom<ResourceSet>(manager.GetResourceSet(
            CultureInfo.GetCultureInfo(cultureName), createIfNotExists: true, tryParents: false));
        string Text(string key) => Assert.IsType<string>(resources.GetString(key));

        Assert.Contains(Text(nameof(UiText.SetupWelcomeWork)), Text(nameof(UiText.SetupWelcomePreviewDescription)));
        var tokenHint = Text(nameof(UiText.SetupTokenChoiceHint));
        Assert.Contains("HTTPS", tokenHint);
        Assert.Contains("5.2", tokenHint);
        Assert.Contains("HTTPS", Text(nameof(UiText.SetupHttpsManualHint)));
        Assert.NotEqual(Text(nameof(UiText.SetupCreateToken)), Text(nameof(UiText.SetupCreateUser)));
        var recheck = Text(nameof(UiText.SetupRecheckDevice));
        Assert.Contains(recheck, Text(nameof(UiText.SetupTemporaryMacReconnect)));
        Assert.Contains(recheck, Text(nameof(UiText.SetupTemporaryMacWired)));

        // Unidentified routers and regions using a different service must not get a hardcoded brand.
        foreach (var key in new[] { "TokenHttpsNotFoundFormat", "TokenHttpsNotFoundMessage",
                     nameof(UiText.TokenHttpsRequiredMessage), nameof(UiText.TokenHttpsConfigure) })
        {
            Assert.DoesNotContain("KeenDNS", Text(key), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CrazeDNS", Text(key), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(1, "Найдена 1 политика")]
    [InlineData(3, "Найдено 3 политики")]
    [InlineData(5, "Найдено 5 политик")]
    [InlineData(11, "Найдено 11 политик")]
    [InlineData(14, "Найдено 14 политик")]
    [InlineData(21, "Найдена 21 политика")]
    [InlineData(22, "Найдено 22 политики")]
    public void ReviewPolicies_UsesRussianPluralForms(int count, string expected)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
            Assert.Equal($"Компьютер зарегистрирован. {expected} доступа.", UiText.SetupReviewPolicies(count));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    public static TheoryData<string> LocalizedCultures()
    {
        var data = new TheoryData<string>();
        foreach (var culture in SupportedLocalizedCultures)
        {
            data.Add(culture);
        }

        return data;
    }
}
