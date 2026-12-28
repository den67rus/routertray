using System.Globalization;
using System.Resources;

namespace RouterTray.Tests;

public sealed class AboutTests
{
    [Fact]
    public void OpeningAndHover_EachSettleBackToIdle()
    {
        var animation = new AboutAnimation();
        animation.Start(100);
        Assert.Equal(AboutMotion.Opening, animation.At(350).Motion);
        Assert.Equal(AboutMotion.Idle, animation.At(2100).Motion);

        animation.Hover(2200);
        Assert.Equal(AboutMotion.Hover, animation.At(2500).Motion);
        Assert.Equal(AboutMotion.Idle, animation.At(3600).Motion);
    }

    [Fact]
    public void TripleClick_LaptopPlaysPong() => VerifyTripleClick(AboutMotion.Laptop, AboutMotion.Pong);

    [Fact]
    public void TripleClick_RouterPlaysCat() => VerifyTripleClick(AboutMotion.Router, AboutMotion.Cat);

    private static void VerifyTripleClick(AboutMotion device, AboutMotion expected)
    {
        var animation = new AboutAnimation();
        animation.Start(0);
        animation.Click(device, 100);
        animation.Click(device, 300);
        Assert.Equal(device, animation.At(350).Motion);
        animation.Click(device, 500);
        Assert.Equal(expected, animation.At(500).Motion);

        animation.Hover(700);
        animation.Click(device, 900);
        Assert.Equal((expected, 1f), animation.At(1500));
        Assert.Equal(AboutMotion.Idle, animation.At(6500).Motion);
        animation.Click(device, 6700);
        Assert.Equal(device, animation.At(6700).Motion);
    }

    [Fact]
    public void SwitchingDevices_StartsANewClickSequence()
    {
        var animation = new AboutAnimation();
        animation.Click(AboutMotion.Router, 100);
        animation.Click(AboutMotion.Router, 200);
        animation.Click(AboutMotion.Laptop, 300);
        Assert.Equal(AboutMotion.Laptop, animation.At(300).Motion);
        animation.Click(AboutMotion.Laptop, 400);
        animation.Click(AboutMotion.Laptop, 500);
        Assert.Equal(AboutMotion.Pong, animation.At(500).Motion);
    }

    [Fact]
    public void LongPause_DiscardsPreviousClicks()
    {
        var animation = new AboutAnimation();
        animation.Click(AboutMotion.Router, 100);
        animation.Click(AboutMotion.Router, 200);
        animation.Click(AboutMotion.Router, 1100);
        Assert.Equal(AboutMotion.Router, animation.At(1100).Motion);
        animation.Click(AboutMotion.Router, 1300);
        animation.Click(AboutMotion.Router, 1500);
        Assert.Equal(AboutMotion.Cat, animation.At(1500).Motion);
    }

    [Fact]
    public void DisplayVersion_PreservesPrereleaseAndUsesAssemblyFallback()
    {
        var fallback = new Version(1, 0, 0);
        Assert.Equal("1.2.3-preview.1", AboutForm.DisplayVersion("1.2.3-preview.1+abc123", fallback));
        Assert.Equal("1.2.3", AboutForm.DisplayVersion("1.2.3", fallback));
        Assert.Equal("1.0.0", AboutForm.DisplayVersion(" ", fallback));
        Assert.Equal("0.0.0", AboutForm.DisplayVersion(null, null));
    }

    [Theory]
    [InlineData("")]
    [MemberData(nameof(WizardLocalizationTests.LocalizedCultures), MemberType = typeof(WizardLocalizationTests))]
    public void LocalizedAbout_LabelsVersionAndProjectLink(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        var manager = new ResourceManager("RouterTray.Resources.Strings", typeof(UiText).Assembly);
        var resources = Assert.IsAssignableFrom<ResourceSet>(manager.GetResourceSet(culture, true, false));
        string Text(string key) => Assert.IsType<string>(resources.GetString(key));

        const string version = "1.2.3-preview.1";
        var formatted = string.Format(culture, Text(nameof(UiText.AboutVersionFormat)), version);
        Assert.Contains(version, formatted);
        Assert.NotEqual(version, formatted.Trim());
        const string project = "https://github.com/den67rus/routertray";
        Assert.Equal(project, Text(nameof(UiText.AboutWebsiteUrl)));
        Assert.Equal(project, new Uri(Text(nameof(UiText.AboutLicenseUrl))).GetLeftPart(UriPartial.Path));
        Assert.Contains("GitHub", Text(nameof(UiText.AboutWebsiteText)));
        Assert.Contains("MIT", Text(nameof(UiText.AboutLicenseText)));
        Assert.Contains("Keenetic", Text(nameof(UiText.AboutDescription)));
        Assert.Contains("Netcraze", Text(nameof(UiText.AboutDescription)));
    }
}
