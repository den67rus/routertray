namespace RouterTray.Tests;

public sealed class AppUpdateServiceTests : IDisposable
{
    private readonly string _logPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public void Dispose() => File.Delete(_logPath);

#if !MICROSOFT_STORE
    [Fact]
    public void IncludesPrereleases_UsesConfiguredChannel()
    {
        Assert.False(AppUpdateService.IncludesPrereleases(ApplicationUpdateChannel.Stable));
        Assert.True(AppUpdateService.IncludesPrereleases(ApplicationUpdateChannel.Preview));
    }

    [Fact]
    public void IncludesPrereleases_RejectsUnsupportedChannel()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AppUpdateService.IncludesPrereleases((ApplicationUpdateChannel)999));
    }

    [Fact]
    public void AutomaticChecks_RestartOnceOnChannelChangeAndStopWhenDisabled()
    {
        var runs = new List<CancellationToken>();
        using var logger = new FileLogger(_logPath);
        using var service = new AppUpdateService(
            logger, _ => { }, enabled: true, ApplicationUpdateChannel.Stable,
            async token =>
            {
                runs.Add(token);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
            });

        service.Start();
        service.Start();
        service.SetConfiguration(true, ApplicationUpdateChannel.Stable);
        var stable = Assert.Single(runs);
        Assert.False(stable.IsCancellationRequested);

        service.SetConfiguration(true, ApplicationUpdateChannel.Preview);
        Assert.True(stable.IsCancellationRequested);
        var preview = Assert.Single(runs.Skip(1));
        Assert.False(preview.IsCancellationRequested);

        service.SetConfiguration(false, ApplicationUpdateChannel.Preview);
        service.SetConfiguration(false, ApplicationUpdateChannel.Stable);
        Assert.True(preview.IsCancellationRequested);
        Assert.Equal(2, runs.Count);

        service.SetConfiguration(true, ApplicationUpdateChannel.Stable);
        var resumed = Assert.Single(runs.Skip(2));
        Assert.False(resumed.IsCancellationRequested);
        service.Dispose();
        Assert.True(resumed.IsCancellationRequested);
    }
#endif

    [Fact]
    public async Task PackageManaged_NeverChecksGitHubEvenAfterChangingSettings()
    {
#if MICROSOFT_STORE
        // Even an unregistered Store layout must enforce package-managed updates.
        Assert.True(AppInstallation.UsesPackageManagedUpdates);
        const bool packageManaged = false;
#else
        const bool packageManaged = true;
#endif
        var started = false;
        using var logger = new FileLogger(_logPath);
        using var service = new AppUpdateService(
            logger, _ => throw new InvalidOperationException("Unexpected update"),
            enabled: true, ApplicationUpdateChannel.Stable,
            _ =>
            {
                started = true;
                return Task.CompletedTask;
            },
            packageManaged);

        service.Start();
        service.SetConfiguration(false, ApplicationUpdateChannel.Stable);
        service.SetConfiguration(true, ApplicationUpdateChannel.Preview);
        var result = await service.CheckNowAsync(ApplicationUpdateChannel.Preview, CancellationToken.None);

        Assert.Equal(ApplicationUpdateCheckResult.ManagedByPackage, result);
        Assert.False(started);
    }
}
