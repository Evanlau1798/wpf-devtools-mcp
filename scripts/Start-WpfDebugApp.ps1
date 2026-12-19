#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory, Position = 0)][string]$ApplicationPath)

$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Use Windows x64.'
}
if ($env:DOTNET_STARTUP_HOOKS -or $env:WPFDEVTOOLS_DEBUG_APP) {
    throw 'An existing launch customization is present. Use the SDK in this development build instead.'
}

$app = Get-Item -LiteralPath $ApplicationPath
$inspector = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'WpfDevTools.Inspector.dll')
$server = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'WpfDevTools.Mcp.Server.exe')
if ($app.Extension -ne '.exe' -or $app.FullName -eq $server.FullName -or
    $app.FullName.StartsWith('\\') -or $inspector.FullName.StartsWith('\\') -or $inspector.FullName.Contains(';')) {
    throw 'Select a local WPF app executable and a local preview build.'
}
$settings = [IO.Path]::ChangeExtension($app.FullName, '.runtimeconfig.json')
$requirement = 'Use a .NET 10 WPF build with its matching .runtimeconfig.json next to the executable.'
try {
    $runtime = (Get-Content -Raw -LiteralPath $settings | ConvertFrom-Json).runtimeOptions
} catch {
    # Path and parser errors can include local paths and application settings.
    throw $requirement
}
if ($runtime.tfm -ne 'net10.0' -or $runtime.frameworks.name -notcontains 'Microsoft.WindowsDesktop.App') {
    throw "$requirement This launcher requires a framework-dependent build."
}

# Only the explicit child gets the bundled developer component. No machine, user
# or shell environment changes. The app keeps its own working directory.
$info = [Diagnostics.ProcessStartInfo]::new($app.FullName)
$info.UseShellExecute = $false
$info.WorkingDirectory = $app.DirectoryName
$info.Environment['WPFDEVTOOLS_DEBUG_APP'] = $app.FullName
$info.Environment['DOTNET_STARTUP_HOOKS'] = $inspector.FullName
$process = [Diagnostics.Process]::Start($info)
try { $process.Id } finally { $process.Dispose() }
