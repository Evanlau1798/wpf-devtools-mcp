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
if ($runtime.tfm -ceq 'net8.0') {
    $useWpf8 = 'Use a complete self-contained .NET 8.0.34 x64 WPF Debug build with its matching .runtimeconfig.json.'
    $components = @($runtime.includedFrameworks)
    if ($components.Count -ne 2 -or $components.name -cnotcontains 'Microsoft.WindowsDesktop.App' -or
        $components.name -cnotcontains 'Microsoft.NETCore.App' -or @($components.version -cne '8.0.34').Count -or
        $runtime.frameworks -or $runtime.framework) {
        throw $useWpf8
    }
    foreach ($file in 'coreclr.dll','System.Private.CoreLib.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll') {
        if (![IO.File]::Exists((Join-Path $app.DirectoryName $file))) { throw $useWpf8 }
    }
    $stream = $pe = $null
    try {
        $stream = [IO.File]::OpenRead($app.FullName)
        $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
        if ($pe.PEHeaders.CoffHeader.Machine -ne [Reflection.PortableExecutable.Machine]::Amd64) { throw $useWpf8 }
    } catch { throw $useWpf8 }
    finally {
        if ($pe) { $pe.Dispose() }
        if ($stream) { $stream.Dispose() }
    }
    $sdk = Join-Path (Split-Path -Parent $PSScriptRoot) 'sdk/WpfDevTools.Wpf8.dll'
    if (!(Test-Path -LiteralPath $sdk -PathType Leaf)) { throw 'Use the private build staged with -Wpf8.' }
    $inspector = Get-Item -LiteralPath $sdk
}
elseif ($runtime.tfm -ne 'net10.0' -or $runtime.frameworks.name -notcontains 'Microsoft.WindowsDesktop.App') {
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
try {
    # A PID is available before WPF's Loaded event. Observe only this child's
    # registration without opening its single-client pipe or claiming a session.
    $limit = [Diagnostics.Stopwatch]::StartNew()
    $pattern = "WpfDevTools.Inspector.v1.$($process.Id).*"
    while (!$process.HasExited -and $limit.ElapsedMilliseconds -lt 5000) {
        try {
            if ([IO.Directory]::GetFiles('\\.\pipe\', $pattern).Length -gt 0) { break }
        } catch [IO.IOException], [UnauthorizedAccessException] {
            # Discovery is optional. Preserve the PID even if the namespace is unavailable.
            break
        }
        if ($process.WaitForExit(50)) { break }
    }
    $process.Id
} finally { $process.Dispose() }
