#Requires -Version 7.3
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^win-(x64|x86|arm64)(-installed)?$')]
    [string] $Channel,
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][version] $AssemblyVersion,
    [string] $ReleaseNotes
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$rid = $Channel -replace '-installed$', ''
$arch = $rid.Substring(4)
$portable = $rid -eq $Channel
$publishDir = Join-Path $root "artifacts\publish\$Channel"
$releaseDir = Join-Path $root "artifacts\velopack\$Channel"
$packId = 'RouterTray.App'

dotnet publish "$root\src\RouterTray\RouterTray.csproj" -c Release -r $rid `
    --self-contained $portable.ToString().ToLowerInvariant() -o $publishDir `
    "-p:Version=$Version" "-p:InformationalVersion=$Version" `
    "-p:AssemblyVersion=$AssemblyVersion" "-p:FileVersion=$AssemblyVersion"

if (!(Test-Path -LiteralPath "$publishDir\RouterTray.pri" -PathType Leaf)) {
    throw 'Missing RouterTray.pri. WinUI cannot load the tray menu themes.'
}
foreach ($file in 'coreclr.dll', 'System.Windows.Forms.dll') {
    if ((Test-Path -LiteralPath "$publishDir\$file" -PathType Leaf) -ne $portable) {
        throw "Unexpected .NET runtime contents for $Channel ($file)."
    }
}

# Velopack embeds the channel in the package. Keep the complete runtime in
# the original feed so even older portable copies stay self-contained.
$packArgs = @(
    'vpk', 'pack', '--packId', $packId, '--packVersion', $Version,
    '--packDir', $publishDir, '--mainExe', 'RouterTray.exe',
    '--packTitle', 'RouterTray', '--packAuthors', 'Denis Sevostyanov',
    '--icon', "$root\src\RouterTray\Resources\favicon.ico",
    '--runtime', $rid, '--channel', $Channel, '--outputDir', $releaseDir,
    '--shortcuts', 'StartMenuRoot', '--aumid', $packId, '--delta', 'BestSize', '--yes'
)
if ($ReleaseNotes) { $packArgs += @('--releaseNotes', $ReleaseNotes) }
if ($portable) {
    $packArgs += '--noInst'
} else {
    $packArgs += @('--noPortable', '--framework', "net10.0-$arch-desktop")
}
dotnet @packArgs

# vpk upload reads this manifest. Only rename the public downloads, leaving
# the per-channel NuGet packages and their update hashes intact.
$manifest = Join-Path $releaseDir "assets.$Channel.json"
$assets = @(Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json)
$package = $assets | Where-Object Type -EQ 'Full'
$bundle = [IO.Compression.ZipFile]::OpenRead((Join-Path $releaseDir $package.RelativeFileName))
try {
    $reader = [IO.StreamReader]::new($bundle.GetEntry("$packId.nuspec").Open())
    try { $metadata = ([xml] $reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
    $expectedDependency = if ($portable) { '' } else { "net10-$arch-desktop" }
    if ($metadata.channel -ne $Channel -or $metadata.rid -ne $rid -or
        [string] $metadata.runtimeDependencies -ne $expectedDependency) {
        throw "Incorrect channel or .NET prerequisite in $($package.RelativeFileName)."
    }
} finally {
    $bundle.Dispose()
}

if ($portable) {
    $sevenZip = (Get-Command 7z.exe -ErrorAction SilentlyContinue).Source
    if (!$sevenZip) { $sevenZip = Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
    $zip = Join-Path $releaseDir "$packId-$rid-Portable.zip"
    $archive = "$packId-$rid-Portable.7z"
    $staging = [IO.Directory]::CreateTempSubdirectory('RouterTray-')
    try {
        # Repack the actual Velopack layout, including .portable and Update.exe.
        $payload = Join-Path $staging.FullName 'payload'
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $payload)
        foreach ($file in '.portable', 'Update.exe', 'RouterTray.exe', 'current\sq.version',
                           'current\RouterTray.pri', 'current\coreclr.dll', 'current\System.Windows.Forms.dll') {
            if (!(Test-Path -LiteralPath (Join-Path $payload $file) -PathType Leaf)) {
                throw "Portable package is missing $file."
            }
        }
        # Start with a fresh archive even when a previous local build exists.
        $compressed = Join-Path $staging.FullName $archive
        Push-Location -LiteralPath $payload
        try {
            & $sevenZip a -t7z -m0=LZMA2 -mx=9 -ms=on -sse $compressed '.\*'
        } finally {
            Pop-Location
        }
        & $sevenZip t $compressed
        Move-Item -LiteralPath $compressed -Destination "$releaseDir\$archive" -Force
    } finally {
        if ($staging.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
            $staging.Name.StartsWith('RouterTray-')) {
            Remove-Item -LiteralPath $staging.FullName -Recurse -Force
        }
    }
    ($assets | Where-Object Type -EQ 'Portable').RelativeFileName = $archive
    Remove-Item -LiteralPath $zip
} else {
    $installer = $assets | Where-Object Type -EQ 'Installer'
    $name = "$packId-$rid-Setup.exe"
    Move-Item -LiteralPath (Join-Path $releaseDir $installer.RelativeFileName) -Destination "$releaseDir\$name" -Force
    $installer.RelativeFileName = $name
}
ConvertTo-Json -InputObject $assets -Depth 10 | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
