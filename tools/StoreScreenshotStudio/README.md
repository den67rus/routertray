# RouterTray screenshots

Run these commands from the repository root on Windows with PowerShell 7.3+ and the .NET 10 SDK. Use an interactive desktop session so WinUI can render XAML islands. The capture tool uses synthetic profiles, devices and router discovery. It does not read the desktop, connect to a router or change the user's RouterTray settings.

```powershell
# Preview one locale in artifacts/store-creatives/screenshots/ru-RU
./tools/StoreScreenshotStudio/New-StoreCreatives.ps1 -Locale ru-RU

# Capture and preview all Store languages
./tools/StoreScreenshotStudio/New-StoreCreatives.ps1

# After reviewing the previews, refresh the images and CSVs in docs/ and create the import folder
./tools/StoreScreenshotStudio/New-StoreCreatives.ps1 -ReuseCaptures -Apply

# Validate and export just the existing gallery, without building or taking new captures
./tools/StoreScreenshotStudio/Export-StoreCreatives.ps1
```

`Campaign.json` holds the localized headlines, captions and demo names. Line breaks in captions are flattened for the CSVs. The app supplies the menu and wizard strings. Reuse captures only for layout, artwork and marketing copy changes. Rebuild the captures after changing the app, language resources or demo names. The original positional backdrop command generates the legacy five-image preview. The new gallery uses the PowerShell commands above.

Both GitHub READMEs reference their localized Store images directly. The apply step also updates the standalone menus under `docs/images`. Original artwork lives in `docs/store-assets/source`.

For an **existing** listing, select the entire `artifacts/store-creatives/import/partner-center-upload` folder in Partner Center. Its CSV contains only the six desktop screenshots and their captions. Keep the folder name and relative paths intact. The archive in `artifacts/store-creatives` contains that same folder. The complete listing, including descriptions and release notes, is kept separately under `docs/store-assets`. [Microsoft's MSIX import guide](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/import-and-export-store-listings) explains partial updates and image paths. No command above uploads or publishes anything.
