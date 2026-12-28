namespace RouterTray;

// Owned by one editor. A late result must never update a different profile or a manual edit.
internal sealed class TokenUrlLookup
{
    private CancellationTokenSource? _pending;
    public bool IsSearching => _pending is not null;

    public void Cancel()
    {
        var previous = _pending;
        _pending = null;
        previous?.Cancel();
    }

    public async Task RunAsync(
        string? preferredInterfaceId, string[] networkIds, Action<RouterHttpsResult> completed)
    {
        Cancel();
        using var lookup = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        _pending = lookup;
        RouterHttpsResult result = default;
        try
        {
            result = await RouterHttpsDiscovery.FindAsync(preferredInterfaceId, networkIds, lookup.Token);
        }
        catch (OperationCanceledException) when (lookup.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Discovery is optional. Keep manual entry available even if a network adapter disappears.
            System.Diagnostics.Debug.WriteLine($"Router HTTPS discovery failed: {ex.GetType().Name}");
        }

        if (ReferenceEquals(lookup, _pending))
        {
            _pending = null;
            completed(lookup.IsCancellationRequested ? default : result);
        }
    }
}
