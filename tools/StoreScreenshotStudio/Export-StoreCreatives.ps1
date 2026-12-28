#Requires -Version 7.3
# Build an image-only update for an existing Store listing. Never import
# descriptions, release notes or other metadata from an old local export.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$assets = "$root/docs/store-assets"
$work = "$root/artifacts/store-creatives"
$folder = "$work/import/partner-center-upload"
$campaign = & "$PSScriptRoot/Get-StoreCampaign.ps1"
$listing = Import-Csv -LiteralPath "$assets/partner-center-upload/listingData.csv"
$captions = Import-Csv -LiteralPath "$assets/listingData-no-image.csv"
$languages = @($listing[0].PSObject.Properties.Name | Select-Object -Skip 4)
if (@(Compare-Object $languages @($campaign.Keys)).Count) { throw 'Unexpected Store languages.' }

$rows = @($listing | Where-Object Field -Match '^DesktopScreenshot(Caption)?[1-6]$')
if ($rows.Count -ne 12) { throw 'Expected six image rows and six caption rows.' }
$images = [Collections.Generic.HashSet[string]]::new()
foreach ($language in $languages) {
    $entry = $campaign[$language]
    $number = 0
    foreach ($slide in $entry.Slides) {
        $number++
        $path = ($rows | Where-Object Field -EQ "DesktopScreenshot$number").$language
        $caption = $slide.Caption.Replace("`n", ' ')
        $field = "DesktopScreenshotCaption$number"
        if ($path -cne "partner-center-upload/screenshots/$($entry.Locale)/$($slide.File)" -or
            ($rows | Where-Object Field -EQ $field).$language -cne $caption -or
            ($captions | Where-Object Field -EQ $field).$language -cne $caption) {
            throw "Listing mismatch in $language, slide $number. Rebuild with New-StoreCreatives.ps1 -Apply."
        }
        $image = [Drawing.Image]::FromFile("$assets/$path")
        try {
            if ($image.Width -ne 1920 -or $image.Height -ne 1080 -or
                $image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid) {
                throw "Expected a 1920 × 1080 PNG at $path."
            }
        } finally { $image.Dispose() }
        if (!$images.Add((Get-FileHash -LiteralPath "$assets/$path").Hash)) { throw "Duplicate image: $path" }
        $target = "$work/import/$path"
        [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        Copy-Item -LiteralPath "$assets/$path" -Destination $target
    }
}
$rows | Export-Csv -LiteralPath "$folder/listingData.csv" -Encoding utf8BOM
if (@(Get-ChildItem -LiteralPath $folder -File -Recurse -Force).Count -ne $images.Count + 1) {
    throw "Unexpected files in $folder. Use a clean export directory."
}
$archive = "$work/RouterTray-Store-Creatives.zip"
Compress-Archive -LiteralPath $folder -DestinationPath $archive -CompressionLevel NoCompression -Force
Write-Host "Validated $($images.Count) screenshots and captions in $($languages.Count) languages."
Write-Host "Import folder: $folder"
Write-Host "Archive: $archive"
