namespace RouterTray.StoreScreenshotStudio;

// The WinUI controls read their own strings from the app resources. These are
// the localized names a user would give their profiles, policies and devices.
internal sealed record CampaignLocale(
    string Locale, string Culture, string Home, string Office, string Cottage,
    string Direct, string HomeVpn, string WorkVpn,
    string Television, string Laptop, string Tablet, string Phone);
