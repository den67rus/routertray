namespace RouterTray.Tests;

public sealed class AppInstallationTests
{
    [Theory]
    [InlineData(0, true)]     // ERROR_SUCCESS
    [InlineData(122, true)]   // ERROR_INSUFFICIENT_BUFFER during the size probe
    [InlineData(15700, false)] // APPMODEL_ERROR_NO_PACKAGE
    [InlineData(5, false)]    // ERROR_ACCESS_DENIED
    public void ProbeResultHasPackageIdentity_RequiresPositiveEvidence(int result, bool expected)
    {
        Assert.Equal(expected, AppInstallation.ProbeResultHasPackageIdentity(result));
    }
}
