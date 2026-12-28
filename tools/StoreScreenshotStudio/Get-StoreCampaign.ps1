#Requires -Version 7.3
# Keep the gallery order, the Partner Center paths and both sets of captions in sync.
$files = '01-routes.png', '02-television.png', '03-pinned.png', '04-profiles.png', '05-setup.png', '06-themes.png'
$locales = @{}
foreach ($entry in (Get-Content -Raw -LiteralPath "$PSScriptRoot/Campaign.json" | ConvertFrom-Json)) {
    if ($entry.Locale -cnotmatch '^[a-z]{2}-[A-Z]{2}$' -or $entry.Slides.Count -ne $files.Count) {
        throw "Invalid gallery for '$($entry.Locale)'."
    }
    for ($i = 0; $i -lt $files.Count; $i++) {
        $slide = $entry.Slides[$i]
        if ([string]::IsNullOrWhiteSpace($slide.Caption) -or $slide.Caption.Length -gt 200 -or
            ($i -lt 5 -and [string]::IsNullOrWhiteSpace($slide.Title))) {
            throw "Invalid text for $($entry.Locale)/$($files[$i])."
        }
        $slide | Add-Member -NotePropertyName File -NotePropertyValue $files[$i]
    }
    $locales.Add($entry.Locale, $entry)
}
return $locales
