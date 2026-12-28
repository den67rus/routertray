#Requires -Version 7.3
# Render the six 16:9 Store layouts from authentic, localized WinUI captures.
# Without -Apply all output stays in artifacts. No screenshots of the desktop are taken.
[CmdletBinding()]
param(
    [string] $Locale,
    [switch] $ReuseCaptures,
    [switch] $Apply
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ($Locale -and $Apply) { throw 'Apply the complete set together. Omit -Locale to refresh the listing.' }
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') { throw 'Run pwsh -STA on Windows.' }
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$assets = "$root/docs/store-assets"
$work = "$root/artifacts/store-creatives"
$campaign = & "$PSScriptRoot/Get-StoreCampaign.ps1"
if ($Locale -and !$campaign.ContainsKey($Locale)) { throw "Unknown Store locale: $Locale" }

if (!$ReuseCaptures) {
    $options = @('--capture-campaign', "$work/captures")
    if ($Locale) { $options += $Locale }
    dotnet run --project "$PSScriptRoot/StoreScreenshotStudio.csproj" -c Release -- @options
}

Add-Type -AssemblyName WindowsBase, PresentationCore, PresentationFramework

function Read-Photo([string] $path) {
    $image = [Windows.Media.Imaging.BitmapImage]::new()
    $image.BeginInit()
    $image.CacheOption = 'OnLoad'
    $image.UriSource = [uri]::new([IO.Path]::GetFullPath($path))
    $image.EndInit()
    $image.Freeze()
    return $image
}

function Add-Element($element, $x, $y) {
    [Windows.Controls.Canvas]::SetLeft($element, $x)
    [Windows.Controls.Canvas]::SetTop($element, $y)
    [void] $page.Children.Add($element)
}

function Add-Photo($image, $x, $y, $width, $radius = 0, $shadow = 0, $offset = 0, $fraction = 1) {
    $natural = $image.PixelHeight * $width / $image.PixelWidth
    $height = $natural * $fraction
    $box = [Windows.Controls.Canvas]::new()
    $box.Width = $width
    $box.Height = $height
    $box.Clip = [Windows.Media.RectangleGeometry]::new([Windows.Rect]::new(0, 0, $width, $height), $radius, $radius)
    $photo = [Windows.Controls.Image]::new()
    $photo.Source = $image
    $photo.Width = $width
    $photo.Height = $natural
    [Windows.Controls.Canvas]::SetTop($photo, -$offset * $natural)
    [void] $box.Children.Add($photo)
    if ($shadow) {
        $effect = [Windows.Media.Effects.DropShadowEffect]::new()
        $effect.Opacity = $shadow
        $effect.Color = '#020F30'
        $effect.Direction = 276
        $effect.ShadowDepth = 24
        $effect.BlurRadius = 80
        $effect.RenderingBias = 'Quality'
        # Keep the text itself out of the shadow effect.
        $back = [Windows.Controls.Border]::new()
        $back.Width = $width - 2
        $back.Height = $height - 2
        $back.CornerRadius = [Windows.CornerRadius]::new($radius)
        $back.Background = '#020F30'
        $back.Effect = $effect
        Add-Element $back ($x + 1) ($y + 1)
    }
    Add-Element $box $x $y
}

function Add-Screen($image, $centerX, $maxWidth, $maxHeight, $centerY = 540) {
    $width = [Math]::Min([double]$maxWidth, $maxHeight * $image.PixelWidth / $image.PixelHeight)
    $height = $width * $image.PixelHeight / $image.PixelWidth
    Add-Photo $image ($centerX - $width / 2) ($centerY - $height / 2) $width 23 0.32
}

# Use real glyph bounds to fit languages with longer words. Scale every line of
# a headline together. Fail instead of rendering clipped or unreadable text.
function New-Label($text, $size, $color, $weight) {
    $label = [Windows.Controls.TextBlock]::new()
    $label.Text = $text
    $label.FontFamily = 'Segoe UI Variable Display'
    $label.FontWeight = $weight
    $label.Foreground = $color
    $label.FontSize = $size
    $label.Measure($unbounded)
    return $label
}

function Add-Title($text, $width, $size, $y, $step, $colors) {
    $lines = $text.Split([char]10)
    if ($lines.Count -ne $colors.Count) { throw "Unexpected headline line count in $text." }
    $measure = New-Label $text $size White Bold
    $font = [math]::Floor($size * [math]::Min(1.0, $width / $measure.DesiredSize.Width))
    if ($font -lt 52) { throw "Shorten headline: $text" }
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $label = New-Label $lines[$i] $font $colors[$i] Bold
        Add-Element $label 107 ($y + $i * $step + ($size - $font) * 0.6)
    }
}

function Add-Caption($text, $y, $width, $size, $lines, $color) {
    $label = New-Label $text $size $color Normal
    $label.TextWrapping = 'Wrap'
    $label.LineStackingStrategy = 'BlockLineHeight'
    do {
        if ($size -lt 32) { throw "Shorten caption: $text" }
        $label.FontSize = $size
        $label.LineHeight = $size * 1.29
        $label.Measure([Windows.Size]::new($width, 999))
        $size--
    } while ($label.DesiredSize.Height -gt $lines * $label.LineHeight + 1)
    # Balance wrapped lines so that the final word does not stand alone.
    $height = $label.DesiredSize.Height
    $label.Width = $width
    for ($w = $width - 12; $w -gt $width * 0.74; $w -= 12) {
        $label.Width = $w
        $label.Measure($unbounded)
        if ($label.DesiredSize.Height -gt $height + 1) {
            $label.Width = $w + 12
            break
        }
    }
    Add-Element $label 112 $y
}

function Start-Page($theme) {
    $script:page = [Windows.Controls.Canvas]::new()
    $page.Width = 1920
    $page.Height = 1080
    $page.ClipToBounds = $true
    [Windows.Media.TextOptions]::SetTextRenderingMode($page, 'Grayscale')
    [Windows.Media.RenderOptions]::SetBitmapScalingMode($page, 'HighQuality')
    if ($theme -eq 'dark') {
        Add-Photo $dark 0 0 1920
    } else {
        Add-Photo $light 0 0 1920
        if ($theme -eq 'split') {
            Add-Photo $dark 0 0 1920
            $page.Children[1].Clip = [Windows.Media.Geometry]::Parse('M0,0 L1048,0 L872,1080 L0,1080 Z')
        } else {
            $fade = [Windows.Media.LinearGradientBrush]::new()
            $fade.EndPoint = [Windows.Point]::new(1, 0)
            $fade.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.Colors]::White, 0.5))
            $fade.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.Colors]::Transparent, 0.78))
            $page.Background = 'White'
            $veil = [Windows.Controls.Border]::new()
            $veil.Width = 1920
            $veil.Height = 1080
            $veil.Background = $fade
            Add-Element $veil 0 0
        }
    }
    Add-Photo $logo 112 82 64 13
    $color = if ($theme -eq 'light') { $ink } else { 'White' }
    Add-Element (New-Label 'RouterTray' 45 $color SemiBold) 196 81
}

function Save-Page($slide) {
    $page.Measure([Windows.Size]::new(1920, 1080))
    $page.Arrange([Windows.Rect]::new(0, 0, 1920, 1080))
    $page.UpdateLayout()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(1920, 1080, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($page)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create((Join-Path $output $slide.File))
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
}

$unbounded = [Windows.Size]::new([double]::PositiveInfinity, [double]::PositiveInfinity)
$dark = Read-Photo "$assets/source/dark.png"
$light = Read-Photo "$assets/source/light.png"
$locations = Read-Photo "$assets/source/locations.png"
$devices = Read-Photo "$assets/source/devices.png"
$logo = Read-Photo "$root/docs/images/routertray-icon.png"
$ink = '#06183B'
$brand = '#005DCC'
$sub = '#31496B'
$sky = '#71D8FF'
$frost = '#DAE9FF'

foreach ($entry in ($campaign.Values | Sort-Object Locale)) {
    if ($Locale -and $Locale -ne $entry.Locale) { continue }
    Write-Host "Rendering $($entry.Locale)"
    $inputDir = "$work/captures/$($entry.Locale)"
    $output = "$work/screenshots/$($entry.Locale)"
    [void] [IO.Directory]::CreateDirectory($output)
    $slides = $entry.Slides
    $homeMenu = Read-Photo "$inputDir/home-dark.png"
    $day = Read-Photo "$inputDir/home-light.png"

    Start-Page dark
    Add-Title $slides[0].Title 864 114 233 125 @('White', $sky, $sky)
    Add-Caption $slides[0].Caption 680 810 46 2 $frost
    Add-Screen $homeMenu 1415 790 880
    Save-Page $slides[0]

    Start-Page light
    Add-Photo $devices 57 530 913
    Add-Title $slides[1].Title 924 68 212 83 @($brand, $ink)
    Add-Caption $slides[1].Caption 410 902 42 2 $sub
    Add-Screen (Read-Photo "$inputDir/tv.png") 1459 714 865
    Save-Page $slides[1]

    Start-Page dark
    Add-Title $slides[2].Title 846 103 229 114 @('White', 'White', $sky)
    Add-Caption $slides[2].Caption 637 835 41 3 $frost
    $list = Read-Photo "$inputDir/devices.png"
    $row = Get-Content -Raw -LiteralPath "$inputDir/devices-row.json" | ConvertFrom-Json
    if ($row.Y -le 0 -or $row.Height -le 0 -or ($row.Y + $row.Height) -gt 1) { throw 'Invalid device bounds.' }
    $width = [math]::Min(760.0, 880.0 * $list.PixelWidth / $list.PixelHeight)
    $height = $list.PixelHeight * $width / $list.PixelWidth
    Add-Screen $list 1430 $width 880
    # The list is sorted by localized name. Enlarge the actual TV row at its measured position.
    $center = 540 + $height * ($row.Y + $row.Height / 2 - 0.5)
    $highlight = [Windows.Controls.Border]::new()
    $highlight.Width = $width * 1.13 + 8
    $highlight.Height = $height * $row.Height * 1.13 + 8
    $highlight.CornerRadius = [Windows.CornerRadius]::new(23)
    $highlight.Background = $sky
    Add-Element $highlight (1430 - $highlight.Width / 2) ($center - $highlight.Height / 2)
    Add-Photo $list (1430 - $highlight.Width / 2 + 4) ($center - $highlight.Height / 2 + 4) ($width * 1.13) 20 0 $row.Y $row.Height
    Save-Page $slides[2]

    Start-Page light
    Add-Photo $locations 96 547 880
    Add-Title $slides[3].Title 890 94 172 102 @($ink, $brand)
    Add-Caption $slides[3].Caption 411 880 43 2 $sub
    Add-Screen (Read-Photo "$inputDir/profiles.png") 1442 720 890
    Save-Page $slides[3]

    Start-Page dark
    Add-Title $slides[4].Title 658 101 259 109 @('White', $sky)
    Add-Caption $slides[4].Caption 553 644 41 3 $frost
    Add-Screen (Read-Photo "$inputDir/setup.png") 1327 1010 880
    Save-Page $slides[4]

    Start-Page split
    $note = New-Label $slides[5].Caption 38 $ink SemiBold
    if ($note.DesiredSize.Width -gt 740) {
        $note = New-Label $slides[5].Caption (38 * 740 / $note.DesiredSize.Width) $ink SemiBold
    }
    if ($note.FontSize -lt 29) { throw "Shorten theme caption for $($entry.Locale)" }
    Add-Element $note (1804 - $note.DesiredSize.Width) 89
    $labels = @((New-Label $entry.DarkTheme 78 White Bold), (New-Label $entry.LightTheme 78 $ink Bold))
    $longest = [math]::Max($labels[0].DesiredSize.Width, $labels[1].DesiredSize.Width)
    for ($side = 0; $side -lt 2; $side++) {
        $label = $labels[$side]
        $label.FontSize *= [math]::Min(1.0, 760.0 / $longest)
        $label.Measure($unbounded)
        Add-Element $label (490 + 940 * $side - $label.DesiredSize.Width / 2) 174
    }
    Add-Screen $homeMenu 490 631 706 648
    Add-Screen $day 1430 631 706 648
    Save-Page $slides[5]
}

if ($Apply) {
    # Copy only the six final images per language. No raw renders, logs or test data.
    foreach ($entry in $campaign.Values) {
        $target = "$assets/partner-center-upload/screenshots/$($entry.Locale)"
        [void] [IO.Directory]::CreateDirectory($target)
        foreach ($slide in $entry.Slides) {
            Copy-Item -LiteralPath "$work/screenshots/$($entry.Locale)/$($slide.File)" -Destination $target
        }
    }
    foreach ($language in 'en-US', 'ru-RU') {
        $suffix = if ($language -eq 'ru-RU') { '-ru' } else { '' }
        $source = "$work/captures/$language"
        Copy-Item -LiteralPath "$source/home-light.png" -Destination "$root/docs/images/tray-menu$suffix.png"
        Copy-Item -LiteralPath "$source/home-dark.png" -Destination "$root/docs/images/tray-menu$suffix-dark.png"
        Copy-Item -LiteralPath "$source/quick.png" -Destination "$root/docs/images/quick-policy-switcher$suffix.png"
    }
    & "$root/packaging/MicrosoftStore/Update-StoreListing.ps1" -ScreenshotsOnly
    & "$PSScriptRoot/Export-StoreCreatives.ps1"
} else {
    Write-Host "Preview: $work/screenshots"
}
