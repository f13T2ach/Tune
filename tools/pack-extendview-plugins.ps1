param(
    [string]$Configuration = 'Debug',
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$projects = @(
    'Plugins/Tune.Plugins.JogWheel/Tune.Plugins.JogWheel.csproj',
    'Plugins/Tune.Plugins.Loudness/Tune.Plugins.Loudness.csproj',
    'Plugins/Tune.Plugins.Spectrum/Tune.Plugins.Spectrum.csproj'
)
$output = Join-Path $repo 'Tune/BundledPlugins'
$webOutput = Join-Path $repo 'Tune/SampleWebPlugins'

if (-not $NoBuild) {
    foreach ($project in $projects) {
        & dotnet build (Join-Path $repo $project) -c $Configuration --nologo -v:q
        if ($LASTEXITCODE -ne 0) {
            throw "Build failed for $project"
        }
    }
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Directory]::CreateDirectory($output) | Out-Null
[System.IO.Directory]::CreateDirectory($webOutput) | Out-Null
foreach ($project in $projects) {
    $projectDirectory = Split-Path -Parent (Join-Path $repo $project)
    $manifestPath = Join-Path $projectDirectory 'plugin.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $buildOutput = Join-Path $projectDirectory "bin/$Configuration/net10.0-windows"
    $entryAssembly = Join-Path $buildOutput $manifest.entryAssembly

    if (-not (Test-Path -LiteralPath $entryAssembly)) {
        throw "Missing plugin assembly $entryAssembly"
    }

    Get-ChildItem -LiteralPath $output -Filter "$($manifest.id)-*.tuneplugin" -File | Remove-Item -Force
    $package = Join-Path $output "$($manifest.id)-$($manifest.version).tuneplugin"
    $archive = [System.IO.Compression.ZipFile]::Open($package, [System.IO.Compression.ZipArchiveMode]::Create)

    try {
        $buildRoot = (Resolve-Path -LiteralPath $buildOutput).Path.TrimEnd('\', '/')
        $contentFiles = Get-ChildItem -LiteralPath $buildOutput -Recurse -File |
            Where-Object {
                $relative = $_.FullName.Substring($buildRoot.Length + 1).Replace('\', '/')
                $relative -ne 'plugin.json' -and
                $relative -ne $manifest.entryAssembly -and
                $_.Extension -ne '.pdb' -and
                -not $_.Name.EndsWith('.deps.json', [StringComparison]::OrdinalIgnoreCase) -and
                -not $_.Name.EndsWith('.runtimeconfig.json', [StringComparison]::OrdinalIgnoreCase) -and
                $_.Name -notin @('Tune.ExtendView.Contracts.dll', 'Tune.ExtendView.Widgets.dll')
            } |
            Sort-Object FullName

        $entryFiles = @(
            @{ File = $manifestPath; EntryName = 'plugin.json' },
            @{ File = $entryAssembly; EntryName = $manifest.entryAssembly }
        )
        foreach ($contentFile in $contentFiles) {
            $entryFiles += @{
                File = $contentFile.FullName
                EntryName = $contentFile.FullName.Substring($buildRoot.Length + 1).Replace('\', '/')
            }
        }

        foreach ($item in $entryFiles) {
            $file = $item.File
            $entryName = $item.EntryName
            $entry = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,
                $file,
                $entryName,
                [System.IO.Compression.CompressionLevel]::Optimal)
            Write-Output "$($manifest.id): $entryName ($((Get-Item -LiteralPath $file).Length) bytes)"
        }
    }
    finally {
        $archive.Dispose()
    }

    Write-Output "Packed $package"
}

foreach ($source in @(Get-ChildItem -LiteralPath (Join-Path $repo 'WebPlugins') -Directory -ErrorAction SilentlyContinue)) {
    $manifestPath = Join-Path $source.FullName 'plugin.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    Get-ChildItem -LiteralPath $webOutput -Filter "$($manifest.id)-*.zip" -File | Remove-Item -Force
    $package = Join-Path $webOutput "$($manifest.id)-$($manifest.version).zip"
    $archive = [System.IO.Compression.ZipFile]::Open($package, [System.IO.Compression.ZipArchiveMode]::Create)

    try {
        foreach ($file in Get-ChildItem -LiteralPath $source.FullName -Recurse -File | Sort-Object FullName) {
            $relative = $file.FullName.Substring($source.FullName.Length + 1).Replace('\', '/')
            $entry = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,
                $file.FullName,
                $relative,
                [System.IO.Compression.CompressionLevel]::Optimal)
            Write-Output "$($manifest.id): $relative ($($file.Length) bytes)"
        }
    }
    finally {
        $archive.Dispose()
    }

    Write-Output "Packed $package"
}
