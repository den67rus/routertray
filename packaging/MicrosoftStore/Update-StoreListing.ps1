[CmdletBinding()]
param([switch] $ScreenshotsOnly)

$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$listingPath = Join-Path $repositoryRoot 'docs\store-assets\partner-center-upload\listingData.csv'
$rows = @(Import-Csv -LiteralPath $listingPath)
$columns = @($rows[0].PSObject.Properties.Name | Where-Object { $_ -ne 'en' })
$languages = @($columns | Select-Object -Skip 4)
$campaign = & (Join-Path $repositoryRoot 'tools/StoreScreenshotStudio/Get-StoreCampaign.ps1')
if (@(Compare-Object $languages @($campaign.Keys)).Count) {
    throw 'The screenshot languages must match the Store listing.'
}
$routerTerms = @{
    'en-us' = @('router', 'network profiles'); da = @('router', 'netværksprofiler')
    de = @('Router', 'Netzwerkprofile'); es = @('router', 'perfiles de red')
    fi = @('reititin', 'verkkoprofiilit'); fr = @('routeur', 'profils réseau')
    it = @('router', 'profili di rete'); pl = @('router', 'profile sieciowe')
    pt = @('router', 'perfis de rede'); ru = @('роутер', 'профили сети')
    sv = @('router', 'nätverksprofiler'); tr = @('yönlendirici', 'ağ profilleri')
    uk = @('роутер', 'профілі мережі')
}

foreach ($row in $rows) {
    foreach ($language in $languages) {
        $entry = $campaign[$language]
        if ($row.Field -match '^DesktopScreenshot(Caption)?([1-6])$') {
            $index = [int] $Matches[2] - 1
            $row.$language = if ($Matches[1]) {
                $entry.Slides[$index].Caption.Replace("`n", " ")
            } else {
                "partner-center-upload/screenshots/$($entry.Locale)/$($entry.Slides[$index].File)"
            }
            continue
        }
        if ($ScreenshotsOnly) { continue }
        $textLanguage = if ($language -eq 'en-us') { 'en-us' } else { ($language -split '-')[0] }
        $row.$language = $row.$language.Replace('\n', "`n").Trim()
        switch ($row.Field) {
            # Keep the release-specific text from listingData.csv in both exports.
            'ReleaseNotes' {
                if (-not $row.$language -or $row.$language.Length -gt 1500) {
                    throw "Expected 1 to 1500 characters of release notes for $language."
                }
            }
            'DevStudio' { $row.$language = 'den67rus' }
            'SearchTerm3' { $row.$language = $routerTerms[$textLanguage][0] }
            'SearchTerm4' { $row.$language = $routerTerms[$textLanguage][1] }
            'CopyrightTrademarkInformation' {
                $row.$language = 'Copyright (c) 2026 Denis Sevostyanov. RouterTray is an independent application. Keenetic and Netcraze product names belong to their respective owners; no affiliation or endorsement is implied.'
            }
            'AdditionalLicenseTerms' {
                $row.$language = 'RouterTray is open-source software distributed under the MIT license. License: https://github.com/den67rus/routertray/blob/main/LICENSE'
            }
        }
    }
}

if (-not $ScreenshotsOnly) {
    $description = $rows | Where-Object Field -eq 'Description'
    $description.'ru-ru' = $description.'ru-ru'.Replace('сценарий например,', 'сценарий — например,').Replace(
        'семейный профиль без постоянного', 'семейный профиль — без постоянного').Replace(
        'один раз и нужный', 'один раз — и нужный')
}

$rows | Select-Object -Property $columns |
    Export-Csv -LiteralPath $listingPath -Encoding utf8BOM

# Keep the text-only alternative without creating image-path cells.
$textRows = $rows | Where-Object { $_.'Type (Тип)' -eq 'Текст' }
$textRows | Select-Object -Property $columns |
    Export-Csv -LiteralPath (Join-Path $repositoryRoot 'docs\store-assets\listingData-no-image.csv') `
        -Encoding utf8BOM
Write-Host "Prepared $($languages.Count) Store listing languages with UTF-8 and real line breaks."
