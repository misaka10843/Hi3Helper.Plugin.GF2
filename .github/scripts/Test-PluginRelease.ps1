#requires -Version 7.0
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Invoke-PluginRelease.ps1" -Action Library
$sandbox = Join-Path ([IO.Path]::GetTempPath()) ('GF2ReleaseTests-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $sandbox
$checks = 0
function Assert([bool] $Condition, [string] $Message) { $script:checks++; if (!$Condition) { throw $Message } }
function Assert-Throws([scriptblock] $Operation) {
    $failed = $false
    try { & $Operation } catch { $failed = $true }
    Assert $failed 'Expected a validation failure.'
}
function Commit-File([string] $Path, [string] $Subject) {
    [IO.File]::WriteAllText((Join-Path $PWD $Path), [Guid]::NewGuid().ToString('N'))
    $null = Invoke-Git @('add', '--', $Path)
    $null = Invoke-Git @('commit', '-m', $Subject)
}
function New-Fixture([string] $Path) {
    $null = New-Item -ItemType Directory -Force -Path $Path
    $dll = Join-Path $Path 'GF2.dll'
    [IO.File]::WriteAllText($dll, 'synthetic runtime; never executed')
    $manifest = @{
        MainLibraryName = 'GF2.dll'; PluginVersion = '1.2.3.0'; PluginStandardVersion = '0.1.6.0'; ManifestDate = '2026-12-14T12:00:00Z'
        Assets = @(@{ FilePath = 'GF2.dll'; Size = (Get-Item -LiteralPath $dll).Length
            FileHash = [Convert]::ToBase64String([Convert]::FromHexString((Get-FileHash -LiteralPath $dll -Algorithm MD5).Hash)) })
    }
    [IO.File]::WriteAllText((Join-Path $Path 'manifest.json'), ($manifest | ConvertTo-Json -Depth 5))
    $zip = [IO.Compression.ZipFile]::Open((Join-Path $Path 'GF2_1.2.3.0_API-0.1.6.0_20261214.zip'), [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in @('GF2.dll', 'manifest.json')) {
            $entry = $zip.CreateEntry("$name.br", [IO.Compression.CompressionLevel]::NoCompression)
            $stream = $entry.Open()
            $brotli = [IO.Compression.BrotliStream]::new($stream, [IO.Compression.CompressionLevel]::Fastest)
            try { $bytes = [IO.File]::ReadAllBytes((Join-Path $Path $name)); $brotli.Write($bytes) }
            finally { $brotli.Dispose(); $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
}
Push-Location $sandbox
try {
    foreach ($value in @('0.1.0', '1.2.3-pre.1', '2.0.0+build.9')) { Assert-Version $value; $checks++ }
    foreach ($value in @('1.2', '01.2.3', '1.2.3-01', '1.2.3;echo bad', '../1.2.3')) { Assert-Throws { Assert-Version $value } }
    $Selection = 'all'; $GF2Version = '1.2.3'; $plan = New-Plan
    Assert (@($plan | ConvertFrom-Json).Count -eq 1) 'GF2 must produce a single-plugin plan.'
    Assert ((Read-Plan $plan).short -eq 'GF2') 'Invalid plugin id.'
    Assert-Throws { Read-Plan '[]' }
    Assert-Throws { Read-Plan '[{"short":"../x","name":"x","version":"1.0.0"}]' }
    Assert-Throws { Read-Plan '[{"short":"GF2","name":"Hi3Helper.Plugin.GF2","version":"1.0.0"},{"short":"GF2","name":"Hi3Helper.Plugin.GF2","version":"1.0.0"}]' }
    $GF2Version = ''; Assert-Throws { New-Plan }; $GF2Version = '1.2.3'
    $null = Invoke-Git @('init', '-b', 'main')
    $null = Invoke-Git @('config', 'user.name', 'Release Test')
    $null = Invoke-Git @('config', 'user.email', 'release-test@example.invalid')
    $null = Invoke-Git @('config', 'commit.gpgSign', 'false')
    $null = Invoke-Git @('config', 'tag.gpgSign', 'false')
    Commit-File 'first.txt' 'feat (plugin): first release'
    Assert ((New-Notes 'GF2' '1.0.0' 'HEAD') -match 'first release') 'First release history is missing.'
    $null = Invoke-Git @('tag', '-a', 'GF2@v1.0.0', '-m', 'First release')
    Commit-File 'next.txt' 'fix(download): resume files'
    $null = Invoke-Git @('tag', 'GF2@v1.1.0-pre.1')
    Commit-File 'other.txt' 'feat (news): official news'
    Commit-File 'version.txt' 'feat (release): bump plugin versions [skip ci]'
    $notes = New-Notes 'GF2' '1.2.3' 'HEAD'
    Assert ($notes -match 'resume files' -and $notes -match 'official news') 'Conventional commit variants were lost.'
    Assert ($notes -notmatch 'first release|bump plugin versions') 'Previous release or automatic bump leaked into notes.'
    $null = Invoke-Git @('tag', 'GF2@v1.2.3')
    Assert-StableTags $plan 'HEAD' '.'; $checks++
    Commit-File 'last.txt' 'fix: later commit'
    Assert-Throws { Assert-StableTags $plan 'HEAD' '.' }
    Assert-Throws { New-Notes 'GF2' '1.2.3' 'HEAD' }
    $source = Join-Path $sandbox 'publish'
    New-Fixture $source
    $payload = Join-Path $sandbox 'artifacts/release-GF2/GF2'
    Stage-Payload $source $payload 'GF2'; $checks++
    Assert-Throws { Stage-Payload $source $payload 'GF2' }
    [IO.File]::AppendAllText((Join-Path $payload 'GF2.dll'), 'corruption')
    Assert-Throws { Assert-Payload $payload 'GF2' }
    Copy-Item -LiteralPath (Join-Path $source 'GF2.dll') -Destination $payload -Force
    $sameLength = [IO.File]::ReadAllBytes((Join-Path $payload 'GF2.dll')); $sameLength[0] = $sameLength[0] -bxor 1
    [IO.File]::WriteAllBytes((Join-Path $payload 'GF2.dll'), $sameLength)
    Assert-Throws { Assert-Payload $payload 'GF2' }
    Copy-Item -LiteralPath (Join-Path $source 'GF2.dll') -Destination $payload -Force
    $zipPath = (Get-ChildItem -LiteralPath (Join-Path $payload 'build') -Filter '*.zip' -File)[0].FullName
    $archive = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Update)
    try {
        $archive.GetEntry('GF2.dll.br').Delete()
        $entry = $archive.CreateEntry('GF2.dll.br'); $stream = $entry.Open()
        try { $stream.Write([Text.Encoding]::UTF8.GetBytes('corrupt Brotli')) } finally { $stream.Dispose() }
    } finally { $archive.Dispose() }
    Assert-Throws { Assert-Payload $payload 'GF2' }
    Copy-Item -LiteralPath (Join-Path $source ([IO.Path]::GetFileName($zipPath))) -Destination $zipPath -Force
    [IO.File]::WriteAllText((Join-Path $payload 'extra.pdb'), 'symbols')
    Assert-Throws { Assert-Payload $payload 'GF2' }
    [IO.File]::Delete((Join-Path $payload 'extra.pdb'))
    [IO.File]::WriteAllText((Join-Path $payload 'extra.dll'), 'unindexed')
    Assert-Throws { Assert-Payload $payload 'GF2' }
    [IO.File]::Delete((Join-Path $payload 'extra.dll'))
    $target = Join-Path $sandbox 'target'
    $null = New-Item -ItemType Directory -Force -Path (Join-Path $target 'GF2/build')
    [IO.File]::WriteAllText((Join-Path $target 'GF2/build/obsolete.zip'), 'old')
    [IO.File]::WriteAllText((Join-Path $target 'GF2/README.md'), 'preserve')
    Collect-Payloads (Join-Path $sandbox 'artifacts') $target $plan
    Assert (!(Test-Path -LiteralPath (Join-Path $target 'GF2/build/obsolete.zip'))) 'Obsolete package was retained.'
    Assert ([IO.File]::ReadAllText((Join-Path $target 'GF2/README.md')) -eq 'preserve') 'Unrelated release-repo file was changed.'
    [IO.File]::Delete((Join-Path $payload 'manifest.json'))
    Assert-Throws { Collect-Payloads (Join-Path $sandbox 'artifacts') $target $plan }
    Assert (Test-Path -LiteralPath (Join-Path $target 'GF2/manifest.json')) 'Validation failure changed destination.'
    $null = New-Item -ItemType Directory -Path 'Hi3Helper.Plugin.GF2'
    [IO.File]::WriteAllText((Join-Path $PWD 'Hi3Helper.Plugin.GF2/Hi3Helper.Plugin.GF2.csproj'), '<Project><Version>0.1.0</Version></Project>')
    Bump-Versions $plan
    Assert ([IO.File]::ReadAllText((Join-Path $PWD 'Hi3Helper.Plugin.GF2/Hi3Helper.Plugin.GF2.csproj')).Contains('<Version>1.2.3</Version>')) 'Version writeback failed.'
    Write-Host "PASS: $checks release-tooling checks."
} finally {
    Pop-Location
    $resolved = [IO.Path]::GetFullPath($sandbox)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (!$resolved.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid test cleanup path.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
