<#
.SYNOPSIS
Stage or verify a private Windows x64 development build. No system installation.
.DESCRIPTION
Takes a snapshot of the existing Release output in tmp/preview/slot-<name>
without running it or changing host configuration. Verification requires a
previously retained manifest digest, never a digest read from an untrusted copy.
A digest checks file contents, not build provenance or a publisher signature.
.PARAMETER Name
Unique local name: one to 32 lowercase letters, digits or internal hyphens.
.PARAMETER Stage
Create a new slot. Existing slots are never updated in place.
.PARAMETER LocalHttp
Require the opt-in HTTP Release build instead of the standard build.
.PARAMETER Wpf8
Include the separately built, isolated .NET 8 WPF SDK in the private slot.
.PARAMETER Wpf48
Include the separately built .NET Framework 4.8 WPF SDK in the private slot.
.PARAMETER VerifyHash
Verify an existing slot against the SHA-256 captured at staging time.
.INPUTS
None.
.OUTPUTS
A single object with the server, SDK paths, manifest hash and runtime profile.
.EXAMPLE
$build = ./scripts/ci/Invoke-PreviewLayout.ps1 -Stage -Name first
.EXAMPLE
./scripts/ci/Invoke-PreviewLayout.ps1 -Name first -VerifyHash $build.ManifestHash
#>
#requires -Version 7.4
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName='Create')]
param(
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory, ParameterSetName='Create')][switch]$Stage,
    [Parameter(ParameterSetName='Create')][switch]$LocalHttp,
    [Parameter(ParameterSetName='Create')][switch]$Wpf8,
    [Parameter(ParameterSetName='Create')][switch]$Wpf48,
    [Parameter(Mandatory, ParameterSetName='Verify')]
    [ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$VerifyHash
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Use Windows x64 and PowerShell 7.4 or later.'
}
if ($Name -cnotmatch '\A[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?\z') { throw 'Invalid slot name.' }
$repo = [IO.Directory]::GetParent($PSScriptRoot).Parent.FullName
$parent = Join-Path $repo 'tmp/preview'
$target = Join-Path $parent "slot-$Name"
$manifest = 'manifest.sha256'
$utf8 = [Text.UTF8Encoding]::new($false)

function Assert-Path([string]$Path, [bool]$Folder = $true) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -ne $Folder -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Invalid path: $Path"
    }
}

function Assert-Directory([string]$Path, [string[]]$Entries) {
    Assert-Path $Path
    $names = @(Get-ChildItem -LiteralPath $Path -Force -Name)
    if ($names.Count -ne $Entries.Count -or (Compare-Object $names $Entries -CaseSensitive)) {
        throw "Unexpected entries in $Path"
    }
}

function Get-ServerFiles([bool]$Http) {
    'Microsoft.Diagnostics.NETCore.Client.dll'
    'Microsoft.Extensions.AI.Abstractions.dll'
    if (!$Http) {
        'Microsoft.Extensions.DependencyInjection.Abstractions.dll'
        'Microsoft.Extensions.Logging.Abstractions.dll'
    }
    'ModelContextProtocol.Core.dll'
    'Select-WpfDebugProject.ps1'
    'Start-WinUiDebugApp.ps1'
    'Start-WpfDebugApp.ps1'
    'WpfDevTools.Inspector.dll'
    'WpfDevTools.Inspector.pdb'
    'WpfDevTools.Mcp.Server.deps.json'
    'WpfDevTools.Mcp.Server.dll'
    'WpfDevTools.Mcp.Server.exe'
    'WpfDevTools.Mcp.Server.pdb'
    'WpfDevTools.Mcp.Server.runtimeconfig.json'
}

function Get-RuntimeProfile([string]$Server) {
    $file = Join-Path $Server 'WpfDevTools.Mcp.Server.runtimeconfig.json'
    Assert-Path $file $false
    $runtime = (Get-Content -LiteralPath $file -Encoding utf8 -Raw | ConvertFrom-Json).runtimeOptions
    $names = @($runtime.frameworks.name)
    $http = $names -ccontains 'Microsoft.AspNetCore.App'
    $expected = @('Microsoft.NETCore.App','Microsoft.WindowsDesktop.App')
    if ($http) { $expected += 'Microsoft.AspNetCore.App' }
    if ($runtime.tfm -cne 'net10.0' -or (Compare-Object $expected $names -CaseSensitive) -or
        ($runtime.frameworks | Where-Object { $_.version -notlike '10.*' })) {
        throw 'Expected a framework-dependent .NET 10 Release build.'
    }
    return $http
}

function Get-Payload([string]$Server, [string]$Sdk, [bool]$Http, [string]$Wpf8Directory, [string]$Wpf48Directory) {
    $files = @(Get-ServerFiles $Http)
    Assert-Directory $Server $files
    $items = [ordered]@{}
    foreach ($file in $files) { $items["server/$file"] = Join-Path $Server $file }
    $items['sdk/WpfDevTools.WinUI.dll'] = Join-Path $Sdk 'WpfDevTools.WinUI.dll'
    if ($Wpf8Directory) { $items['sdk/WpfDevTools.Wpf8.dll'] = Join-Path $Wpf8Directory 'WpfDevTools.Wpf8.dll' }
    if ($Wpf48Directory) { $items['sdk/WpfDevTools.Wpf48.dll'] = Join-Path $Wpf48Directory 'WpfDevTools.Wpf48.dll' }
    foreach ($file in $items.Values) { Assert-Path $file $false }
    return $items
}

function Get-PayloadBytes($Items) {
    $lines = foreach ($file in $Items.Keys) {
        $hash = (Get-FileHash -LiteralPath $Items[$file] -Algorithm SHA256).Hash
        "$hash  $file"
    }
    return ,$utf8.GetBytes(($lines -join [char]10) + [char]10)
}

function Confirm-Slot([string]$Path, [string]$Expected) {
    Assert-Directory $Path @('server','sdk',$manifest)
    Assert-Path "$Path/sdk"
    $sdks = @('WpfDevTools.WinUI.dll')
    $wpf8Directory = if ([IO.File]::Exists("$Path/sdk/WpfDevTools.Wpf8.dll")) {
        $sdks += 'WpfDevTools.Wpf8.dll'
        "$Path/sdk"
    }
    $wpf48Directory = if ([IO.File]::Exists("$Path/sdk/WpfDevTools.Wpf48.dll")) {
        $sdks += 'WpfDevTools.Wpf48.dll'
        "$Path/sdk"
    }
    Assert-Directory "$Path/sdk" $sdks
    Assert-Path "$Path/server"
    $record = Join-Path $Path $manifest
    Assert-Path $record $false
    if ((Get-FileHash -LiteralPath $record -Algorithm SHA256).Hash -ne $Expected) { throw 'Manifest mismatch.' }
    # Choose between the two fixed layouts before interpreting any config in the copy.
    $http = @(Get-ChildItem -LiteralPath "$Path/server" -Force).Count -eq @(Get-ServerFiles $true).Count
    $files = Get-Payload "$Path/server" "$Path/sdk" $http $wpf8Directory $wpf48Directory
    $actual = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData((Get-PayloadBytes $files)))
    if ($actual -ne $Expected) { throw 'Payload mismatch.' }
    if ((Get-RuntimeProfile "$Path/server") -ne $http) { throw 'Runtime profile mismatch.' }
    return $http
}

Assert-Path $repo
if ($PSCmdlet.ParameterSetName -eq 'Verify') {
    Assert-Path "$repo/tmp"
    Assert-Path $parent
    $httpProfile = Confirm-Slot $target $VerifyHash
    $digest = $VerifyHash.ToUpperInvariant()
}
else {
    if (!$Stage) { throw 'Supply -Stage to create a new slot.' }
    if (!$PSCmdlet.ShouldProcess($target, 'Create a private development snapshot')) { return }
    foreach ($folder in "$repo/tmp", $parent) {
        if (!(Test-Path -LiteralPath $folder)) { $null = [IO.Directory]::CreateDirectory($folder) }
        Assert-Path $folder
    }
    if (Test-Path -LiteralPath $target) { throw 'That slot already exists. Choose a new name.' }
    Assert-Path "$repo/src"
    Assert-Path "$repo/scripts"
    $outputs = @{}
    $components = @('Mcp.Server','Inspector','WinUI')
    if ($Wpf8) { $components += 'Wpf8' }
    if ($Wpf48) { $components += 'Wpf48' }
    foreach ($component in $components) {
        $base = Join-Path $repo "src/WpfDevTools.$component"
        $tfm = switch ($component) {
            'WinUI' { 'net10.0-windows10.0.26100.0' }
            'Wpf8' { 'net8.0-windows' }
            'Wpf48' { 'net48' }
            default { 'net10.0-windows' }
        }
        foreach ($dir in $base, "$base/bin", "$base/bin/Release", "$base/bin/Release/$tfm") { Assert-Path $dir }
        $outputs[$component] = "$base/bin/Release/$tfm"
    }
    $server = $outputs['Mcp.Server']
    $httpProfile = Get-RuntimeProfile $server
    if ($httpProfile -ne [bool]$LocalHttp) { throw 'LocalHttp does not match the Release build.' }
    $payload = Get-Payload $server $outputs.WinUI $httpProfile $outputs['Wpf8'] $outputs['Wpf48']
    foreach ($file in $payload.Keys) {
        $leaf = [IO.Path]::GetFileName($file)
        if ($leaf.EndsWith('.ps1')) { $other = Join-Path $repo "scripts/$leaf" }
        elseif ($leaf.StartsWith('WpfDevTools.Inspector.')) { $other = Join-Path $outputs.Inspector $leaf }
        else { continue }
        Assert-Path $other $false
        if ((Get-FileHash -LiteralPath $other).Hash -ne (Get-FileHash -LiteralPath $payload[$file]).Hash) {
            throw "Rebuild before staging: $leaf differs from its source."
        }
    }
    $bytes = Get-PayloadBytes $payload
    $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    $scratch = Join-Path $parent ('pending-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $scratch
    Assert-Path $scratch
    foreach ($dir in 'server','sdk') {
        $null = New-Item -ItemType Directory -Path (Join-Path $scratch $dir)
        Assert-Path "$scratch/$dir"
    }
    foreach ($file in $payload.Keys) { [IO.File]::Copy($payload[$file], (Join-Path $scratch $file), $false) }
    $stream = [IO.File]::Open((Join-Path $scratch $manifest), 'CreateNew', 'Write', 'None')
    try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    $null = Confirm-Slot $scratch $digest
    [IO.Directory]::Move($scratch, $target)
}

[pscustomobject]@{
    Name = $Name
    Directory = $target
    ManifestHash = $digest
    LocalHttp = $httpProfile
    Server = Join-Path $target 'server/WpfDevTools.Mcp.Server.exe'
    WpfSdk = Join-Path $target 'server/WpfDevTools.Inspector.dll'
    Wpf48Sdk = if ([IO.File]::Exists("$target/sdk/WpfDevTools.Wpf48.dll")) { Join-Path $target 'sdk/WpfDevTools.Wpf48.dll' }
    Wpf8Sdk = if ([IO.File]::Exists("$target/sdk/WpfDevTools.Wpf8.dll")) { Join-Path $target 'sdk/WpfDevTools.Wpf8.dll' }
    WinUiSdk = Join-Path $target 'sdk/WpfDevTools.WinUI.dll'
}
