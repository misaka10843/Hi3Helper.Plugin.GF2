#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('ReleasePublish', 'ReleasePublish-O1', 'ReleasePublish-O2', 'DebugPublish')]
    [string] $PublishProfile = 'ReleasePublish-O1',
    [string] $Version,
    [string] $OutputDirectory,
    [string] $DotnetPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$requestedVersion = $Version
. (Join-Path $PSScriptRoot 'Invoke-PluginRelease.ps1') -Action Library
if ($requestedVersion) { Assert-Version $requestedVersion }
if (!$DotnetPath) {
    $userDotnet = Join-Path $HOME '.dotnet/dotnet.exe'
    $DotnetPath = if ($IsWindows -and (Test-Path -LiteralPath $userDotnet)) { $userDotnet } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root ("artifacts/packages/" + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)) }
$output = [IO.Path]::GetFullPath($OutputDirectory)
$allowed = (Join-Path $root 'artifacts') + [IO.Path]::DirectorySeparatorChar
if (!$output.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) { throw 'Build output must be a new directory under repository artifacts/.' }
if (Test-Path -LiteralPath $output) { throw "Output directory already exists: $output" }
$indexer = Join-Path $root 'Indexer.exe'
$expectedHash = ([IO.File]::ReadAllText((Join-Path $root 'tools/Indexer.sha256')).Trim() -split '\s+')[0]
if ((Get-FileHash -LiteralPath $indexer -Algorithm SHA256).Hash -cne $expectedHash) { throw 'Indexer SHA-256 mismatch.' }
$runtime = Join-Path $output 'runtime'
$symbols = Join-Path $output 'symbols'
$bundle = Join-Path $output 'bundle/GF2'
$configuration = if ($PublishProfile -eq 'DebugPublish') { 'Debug' } else { 'Release' }
Push-Location $root
try {
    $publishArguments = @('publish', 'Hi3Helper.Plugin.GF2/Hi3Helper.Plugin.GF2.csproj', '-c', $configuration,
        '-r', 'win-x64', "-p:PublishProfile=$PublishProfile", '-o', $runtime)
    if ($requestedVersion) { $publishArguments += "-p:Version=$requestedVersion" }
    & $DotnetPath @publishArguments
    if ($LASTEXITCODE -ne 0) { throw 'Native AOT publish failed.' }
    $null = New-Item -ItemType Directory -Force -Path $symbols
    foreach ($pdb in Get-ChildItem -LiteralPath $runtime -Filter '*.pdb' -File -Recurse) {
        $relative = [IO.Path]::GetRelativePath($runtime, $pdb.FullName)
        $target = Join-Path $symbols $relative
        $null = New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent)
        Move-Item -LiteralPath $pdb.FullName -Destination $target
    }
    & $indexer $runtime
    if ($LASTEXITCODE -ne 0) { throw 'Indexer failed.' }
    Stage-Payload $runtime $bundle 'GF2'
    $manifest = Get-Content -LiteralPath (Join-Path $bundle 'manifest.json') -Raw | ConvertFrom-Json
    if ($requestedVersion) {
        $numeric = ($requestedVersion -split '[-+]')[0] + '.0'
        if ($manifest.PluginVersion -ne $numeric) { throw 'Indexed version differs from the requested plugin version.' }
    }
    if ($env:GITHUB_OUTPUT) {
        "bundle=$([IO.Path]::GetRelativePath($root, (Join-Path $output 'bundle')).Replace('\','/'))" >> $env:GITHUB_OUTPUT
        "symbols=$([IO.Path]::GetRelativePath($root, $symbols).Replace('\','/'))" >> $env:GITHUB_OUTPUT
        "runtime=$([IO.Path]::GetRelativePath($root, $runtime).Replace('\','/'))" >> $env:GITHUB_OUTPUT
    }
    Write-Host "Validated package: $bundle"
    Write-Output $bundle
} finally { Pop-Location }
