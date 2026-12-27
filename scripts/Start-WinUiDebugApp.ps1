#requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Launch')]
param(
    [Parameter(Mandatory, ParameterSetName='Launch')][string]$Project,
    [Parameter(Mandatory)][string]$WinApp,
    [Parameter(ParameterSetName='Launch')]
    [ValidateSet('Debug', 'Debug-Unpackaged')][string]$Configuration = 'Debug',
    [Parameter(Mandatory, ParameterSetName='Existing')][ValidateRange('Positive')][int]$ProcessId,
    [Parameter(Mandatory, ParameterSetName='Existing')][ValidateRange('Positive')][long]$WindowHandle,
    [Parameter(ParameterSetName='Existing')][ValidateRange('Positive')][int]$ServerProcessId
)

# Stopping this job removes the MCP selection. WinApp remains in the app until it exits.
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Use Windows x64.'
}
$existing = $PSCmdlet.ParameterSetName -eq 'Existing'
if (!$existing) {
    $projectFile = Get-Item -LiteralPath $Project
    if ($projectFile.Extension -ne '.csproj' -or $projectFile.FullName.StartsWith('\\')) {
        throw 'Use a trusted local .csproj.'
    }
}
$cli = Get-Item -LiteralPath $WinApp
$server = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'WpfDevTools.Mcp.Server.exe')
if ($cli.Name -ne 'winapp.exe' -or $cli.FullName.StartsWith('\\') -or $server.FullName.StartsWith('\\')) {
    throw 'Use a trusted local WinApp and server.'
}
$files = switch ((Get-FileHash -LiteralPath $cli.FullName -Algorithm SHA256).Hash) {
    '2F39DE49B8AE37017D1C7B168883834F7A7EB607FACC8C1DE62AB114454892E7' {
        @{
            'WinApp.DevTools.Native.dll' = '7F948369250A44627D688E3DD183657D769651DFA2D7E9A16A9B42A03FF39476'
            'WinApp.DevTools.Managed.dll' = '198E00E7F5107A250435DEE21FE7057FA9CAA223E2B9387969886E7BAE56AB67'
        }
    }
    '634C2A09F694EAE49FAB27AD9ADEAFBAE6E5D2B9C37B4912A5DE76E5FCFC943C' {
        @{
            'WinApp.DevTools.Native.dll' = '4DC9BADC1D433DB8A2A036625D098AFC2F4E86B214B1A64BCE64E5C0E169462B'
            'WinApp.DevTools.Managed.dll' = '13CD9F094BC4FF6B485FFD984FEE2E76B8B35BC07FAEC1A256A5252E925F536A'
        }
    }
    default { throw 'Expected the official WinApp CLI 0.8.0 or 0.9.0 x64 package.' }
}
foreach ($name in $files.Keys) {
    if ((Get-FileHash -LiteralPath (Join-Path $cli.DirectoryName $name) -Algorithm SHA256).Hash -ne $files[$name]) {
        throw 'Keep winapp.exe and both DevTools DLLs from the same official x64 package.'
    }
}

$info = [Diagnostics.ProcessStartInfo]::new($cli.FullName)
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.Environment['WINAPP_CLI_TELEMETRY_OPTOUT'] = '1'
$info.Environment['DOTNET_CLI_TELEMETRY_OPTOUT'] = '1'
$info.Environment['WINAPP_DEVTOOLS_MUTATION'] = 'deny'

function Invoke-ToolJson([string[]]$Arguments, [switch]$CheckWindow) {
    $info.FileName = if ($CheckWindow) { $server.FullName } else { $cli.FullName }
    $info.ArgumentList.Clear()
    foreach ($arg in $Arguments) { $info.ArgumentList.Add($arg) }

    $launch = [Diagnostics.Process]::Start($info)
    try {
        $errors = $launch.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
        $data = [byte[]]::new(16385)
        $read = $launch.StandardOutput.BaseStream.ReadAtLeastAsync([Memory[byte]]$data, $data.Length, $false).AsTask()
        if (!$launch.WaitForExit(60000)) { $launch.Kill(); throw 'WinApp timed out.' }
        if ($launch.ExitCode -ne 0 -or !$read.Wait(3000) -or $read.Result -ge $data.Length) {
            throw 'WinApp failed. Check the Debug project or select a window with WinApp already enabled.'
        }
        return [Text.Encoding]::UTF8.GetString($data, 0, $read.Result) | ConvertFrom-Json
    } finally { $launch.Dispose() }
}

function Assert-SelectedWindow {
    $selected = Invoke-ToolJson @('--check-winui-window', "$ProcessId", "$WindowHandle") -CheckWindow
    if ($selected -isnot [bool] -or !$selected) {
        throw 'Select the only WinUI desktop window. Close any other WinUI windows, including hidden ones.'
    }
}

$owner = $app = $null
try {
    if ($existing) {
        $hosts = @(Get-Process -Name $server.BaseName -ErrorAction SilentlyContinue | Where-Object {
            (!$ServerProcessId -or $_.Id -eq $ServerProcessId) -and $_.Path -eq $server.FullName
        })
        if ($hosts.Count -ne 1) { throw 'Select a single active MCP server from this installation.' }
        $owner = $hosts[0]
        $app = Get-Process -Id $ProcessId
        $null = $owner.SafeHandle
        $null = $app.SafeHandle
    } else {
        $info.WorkingDirectory = $projectFile.DirectoryName
        $started = [DateTime]::UtcNow.ToFileTimeUtc()
        $reply = Invoke-ToolJson @('run', $projectFile.FullName, '--arch', 'x64', '-c', $Configuration,
            '--no-build', '--no-restore', '--devtools', 'headless', '--detach', '--json')
        if ($reply.devTools.mode -cne 'headless' -or $reply.devTools.overlayShown -ne $false -or
            $reply.devTools.nodeCount -le 0 -or $reply.ProcessId -le 0) { throw 'No live headless session.' }
        $ProcessId = $reply.ProcessId
        $app = Get-Process -Id $ProcessId
        $null = $app.SafeHandle
        if ($app.StartTime.ToFileTimeUtc() -lt $started) { throw 'Expected a newly launched application.' }
    }

    if ($app.HasExited -or !$app.Path -or $app.Path.StartsWith('\\') -or
        $app.SessionId -ne (Get-Process -Id $PID).SessionId) { throw 'Expected a local application window.' }
    $info.WorkingDirectory = $cli.DirectoryName
    # WinApp 0.8/0.9 resolve every visual's host title when Surface.list is window-scoped.
    # Verify a single desktop host first, then require exactly one matching surface below.
    if ($existing) { Assert-SelectedWindow }
    $reply = Invoke-ToolJson @('devtools', 'call', 'Surface.list', '-a', "$ProcessId", '--json')
    if ($existing) { Assert-SelectedWindow }
    $surface = $reply.result.surfaces
    if ($app.HasExited -or ($existing -and $owner.HasExited) -or
        $reply.ok -isnot [bool] -or !$reply.ok -or $reply.processId -ne $ProcessId -or
        $reply.method -cne 'Surface.list' -or $surface -isnot [array] -or $surface.Count -ne 1 -or
        $surface[0].hostVisible -isnot [bool] -or !$surface[0].hostVisible -or
        $surface[0].window -isnot [string] -or $surface[0].window -cnotmatch '^[1-9][0-9]{0,18}$' -or
        $surface[0].rootHandle -isnot [string] -or $surface[0].rootHandle -cnotmatch '^[1-9][0-9]{0,19}$' -or
        ($existing -and $surface[0].window -cne "$WindowHandle")) {
        throw 'Select a single visible window with WinApp enabled.'
    }
    $WindowHandle = [long]$surface[0].window
    $null = [ulong]$surface[0].rootHandle
    $prefix = if ($existing) { 'existing-winui-' } else { 'winui-' }
    $record = [ordered]@{
        Id = $app.Id
        Started = $app.StartTime.ToFileTimeUtc()
        Executable = $app.Path
        Window = $WindowHandle
        Cli = $cli.FullName
    }
    if ($existing) {
        $record.Existing = @{
            ServerId = $owner.Id
            ServerStarted = $owner.StartTime.ToFileTimeUtc()
            Root = [string]$surface[0].rootHandle
            Expires = [Environment]::TickCount64 + 1800000
        }
    } else {
        $record.SurfaceRoot = $surface[0].rootHandle
    }
    $path = Join-Path $PSScriptRoot ($prefix + [guid]::NewGuid().ToString('N') + ".lease")
    $lease = [IO.FileStream]::new($path, 'CreateNew', 'Write', 'Read, Delete', 4096, [IO.FileOptions]::DeleteOnClose)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes(($record | ConvertTo-Json -Compress))
        $lease.Write($bytes, 0, $bytes.Length)
        $lease.Flush()
        if ($existing) {
            Write-Output 'Selected for read-only MCP diagnostics. Stopping this job leaves WinApp enabled.'
        } else {
            Write-Output 'WinUI debug window ready.'
        }
        while (!$app.WaitForExit(500) -and [IO.File]::Exists($path)) {
            if ($existing -and ($owner.HasExited -or [Environment]::TickCount64 -ge $record.Existing.Expires)) { break }
        }
    } finally { $lease.Dispose() }
} finally {
    if ($app) { $app.Dispose() }
    if ($owner) { $owner.Dispose() }
}
