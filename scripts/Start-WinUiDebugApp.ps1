#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$WinApp,
    [ValidateSet('Debug', 'Debug-Unpackaged')][string]$Configuration = 'Debug'
)

# Run only a trusted, already built, unpackaged development project. Keep this
# launch job alive for discovery. Stopping it revokes discovery and leaves the app open.
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Use Windows x64.'
}
$projectFile = Get-Item -LiteralPath $Project
$cli = Get-Item -LiteralPath $WinApp
$server = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'WpfDevTools.Mcp.Server.exe')
if ($projectFile.Extension -ne '.csproj' -or $cli.Name -ne 'winapp.exe' -or
    $projectFile.FullName.StartsWith('\\') -or $cli.FullName.StartsWith('\\') -or $server.FullName.StartsWith('\\')) {
    throw 'Use a trusted local .csproj, WinApp and server.'
}
$files = @{
    'winapp.exe' = '2F39DE49B8AE37017D1C7B168883834F7A7EB607FACC8C1DE62AB114454892E7'
    'WinApp.DevTools.Native.dll' = '7F948369250A44627D688E3DD183657D769651DFA2D7E9A16A9B42A03FF39476'
    'WinApp.DevTools.Managed.dll' = '198E00E7F5107A250435DEE21FE7057FA9CAA223E2B9387969886E7BAE56AB67'
}
foreach ($name in $files.Keys) {
    if ((Get-FileHash -LiteralPath (Join-Path $cli.DirectoryName $name)).Hash -ne $files[$name]) {
        throw 'Expected the official WinApp CLI 0.8.0 x64 package.'
    }
}

$info = [Diagnostics.ProcessStartInfo]::new($cli.FullName)
$info.WorkingDirectory = $projectFile.DirectoryName
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.Environment['WINAPP_CLI_TELEMETRY_OPTOUT'] = '1'
$info.Environment['DOTNET_CLI_TELEMETRY_OPTOUT'] = '1'
$info.Environment['WINAPP_DEVTOOLS_MUTATION'] = 'deny'
foreach ($arg in @('run', $projectFile.FullName, '--arch', 'x64', '-c', $Configuration,
    '--no-build', '--no-restore', '--devtools', 'headless', '--detach', '--json')) {
    $info.ArgumentList.Add($arg)
}

$started = [DateTime]::UtcNow.ToFileTimeUtc()
$launch = [Diagnostics.Process]::Start($info)
try {
    $errors = $launch.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
    $data = [byte[]]::new(16385)
    $read = $launch.StandardOutput.BaseStream.ReadAtLeastAsync([Memory[byte]]$data, $data.Length, $false).AsTask()
    if (!$launch.WaitForExit(60000)) { $launch.Kill(); throw 'WinApp launch timed out.' }
    if ($launch.ExitCode -ne 0 -or !$read.Wait(3000) -or $read.Result -ge $data.Length) {
        throw 'WinApp launch failed. Check the trusted project and Debug build.'
    }
    $reply = [Text.Encoding]::UTF8.GetString($data, 0, $read.Result) | ConvertFrom-Json
    if ($reply.devTools.mode -cne 'headless' -or $reply.devTools.overlayShown -ne $false -or
        $reply.devTools.nodeCount -le 0 -or $reply.ProcessId -le 0) { throw 'No live headless session.' }
    $app = Get-Process -Id $reply.ProcessId
} finally { $launch.Dispose() }

try {
    if ($app.StartTime.ToFileTimeUtc() -lt $started -or !$app.Path -or !$app.MainWindowHandle -or
        $app.Path.StartsWith('\\') -or $app.SessionId -ne (Get-Process -Id $PID).SessionId) {
        throw 'Expected a newly launched local application window.'
    }
    $record = [ordered]@{
        Id = $app.Id
        Started = $app.StartTime.ToFileTimeUtc()
        Executable = $app.Path
        Window = $app.MainWindowHandle.ToInt64()
        Cli = $cli.FullName
    }
    $path = Join-Path $PSScriptRoot ("winui-" + [guid]::NewGuid().ToString('N') + ".lease")
    $lease = [IO.FileStream]::new($path, 'CreateNew', 'Write', 'Read, Delete', 4096, [IO.FileOptions]::DeleteOnClose)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes(($record | ConvertTo-Json -Compress))
        $lease.Write($bytes, 0, $bytes.Length)
        $lease.Flush()
        Write-Output 'WinUI debug window ready.'
        while (!$app.WaitForExit(500)) { if (![IO.File]::Exists($path)) { break } }
    } finally { $lease.Dispose() }
} finally { $app.Dispose() }
