using System.Xml.Linq;

namespace RouterTray.Tests;

public sealed class SetupXamlTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void EmbeddedWizard_LoadsEachPageIntoItsOwnViewportWithSharedNavigation()
    {
        var shell = Read("Setup");
        var pages = shell.Descendants().Where(element => element.Name.LocalName == "ScrollViewer").ToArray();
        Assert.Equal(["WelcomePage", "RouterPage", "ReviewPage"], pages.Select(Name));
        Assert.All(pages.Skip(1), page => Assert.Equal("Collapsed", (string?)page.Attribute("Visibility")));
        Assert.All(pages.Skip(1), page => Assert.Equal("True", (string?)page.Attribute("IsTabStop")));
        var footer = shell.Descendants().Single(element => Name(element) == "Footer");
        Assert.DoesNotContain(footer.Ancestors(), element => pages.Contains(element));
        Assert.Equal(["Cancel", "Back", "Next"],
            footer.Elements().Where(element => element.Name.LocalName == "Button").Select(Name));

        // The island looks up controls across the shell and all three page name scopes.
        var roots = pages.Select(page => Read("Setup" + Name(page)![..^4])).Prepend(shell);
        var names = roots.SelectMany(root => root.DescendantsAndSelf()).Select(Name).OfType<string>();
        Assert.Distinct(names);
    }

    [Fact]
    public void ConnectionPage_MasksBothSecretsAndStartsWithTokenEntryDisabled()
    {
        var router = Read("SetupRouter");
        foreach (var name in new[] { "RouterPassword", "RouterToken" })
        {
            var editor = router.Descendants().Single(element => Name(element) == name);
            Assert.Equal("PasswordBox", editor.Name.LocalName);
            Assert.Equal("Hidden", (string?)editor.Attribute("PasswordRevealMode"));
            if (name == "RouterToken") Assert.Equal("False", (string?)editor.Attribute("IsEnabled"));
        }
    }

    private static string? Name(XElement element) => (string?)element.Attribute(Xaml + "Name");

    private static XElement Read(string name)
    {
        using var stream = typeof(FirstRunSetupForm).Assembly.GetManifestResourceStream($"RouterTray.{name}.xaml");
        Assert.NotNull(stream);
        return XElement.Load(stream);
    }
}
