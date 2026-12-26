#requires -Version 7.4
# Run against an isolated server directory with just the unmodified WinApp
# unpackaged counter sample enabled. The test never launches or closes the app.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ServerPath,
    [ValidateSet('0.8.0', '0.9.0')][string]$ExpectedWinAppVersion = '0.8.0'
)
$ErrorActionPreference = 'Stop'

$server = Get-Item -LiteralPath $ServerPath
$leases = @(Get-ChildItem -LiteralPath $server.DirectoryName -Filter 'winui-*.lease')
if ($leases.Count -ne 1) { throw 'Enable just the official sample in this test installation.' }
$stream = [IO.FileStream]::new($leases[0].FullName, 'Open', 'Read', 'ReadWrite, Delete')
try {
    $lease = ([IO.StreamReader]::new($stream)).ReadToEnd() | ConvertFrom-Json
} finally { $stream.Dispose() }
$app = Get-Process -Id $lease.Id
if ($app.Path -ne $lease.Executable -or $app.StartTime.ToFileTimeUtc() -ne $lease.Started -or
    $app.MainWindowHandle -ne $lease.Window -or $app.ProcessName -ne 'winui-unpackaged-app') {
    throw 'Unexpected sample process.'
}

$info = [Diagnostics.ProcessStartInfo]::new($server.FullName)
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardInput = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
$child = [Diagnostics.Process]::Start($info)
$errors = $child.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
$script:nextRequest = 0
function Invoke-SampleRequest([string]$Method, [hashtable]$Payload, [switch]$Notify) {
    $message = @{ jsonrpc = '2.0'; method = $Method; params = $Payload }
    if (!$Notify) { $message.id = ++$script:nextRequest }
    $child.StandardInput.WriteLine(($message | ConvertTo-Json -Depth 9 -Compress))
    if ($Notify) { return }
    $deadline = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(25))
    try {
        do {
            $line = $child.StandardOutput.ReadLineAsync($deadline.Token).AsTask().GetAwaiter().GetResult()
            if ($null -eq $line) { throw 'Server stopped.' }
            $reply = $line | ConvertFrom-Json
        } until ($reply.id -eq $message.id)
        if (!$reply.result -or $reply.error) { throw "Protocol failure in $Method." }
        return $reply.result
    } finally { $deadline.Dispose() }
}

function Invoke-SampleTool([string]$Name, [hashtable]$Arguments, [string]$ExpectedError = '') {
    $response = Invoke-SampleRequest 'tools/call' @{ name = $Name; arguments = $Arguments }
    $body = $response.structuredContent
    $failed = $ExpectedError -ne ''
    if ($response.isError -isnot [bool] -or $body.success -isnot [bool] -or
        $response.isError -ne $failed -or $body.success -eq $failed -or
        ($failed -and $body.code -cne $ExpectedError)) { throw "Unexpected result for $Name. Expected error [$ExpectedError], received [$($body.code)]." }
    return $body
}

try {
    $null = Invoke-SampleRequest 'initialize' @{
        protocolVersion = '2025-11-25'; capabilities = @{}
        clientInfo = @{ name = 'sample-test'; version = '1' }
    }
    Invoke-SampleRequest 'notifications/initialized' @{} -Notify
    $unknown = if ($app.Id -eq 1) { 2 } else { 1 }
    $null = Invoke-SampleTool 'connect' @{ framework = 'winui'; processId = $unknown } 'TargetNotEnabled'
    $null = Invoke-SampleTool 'connect' @{
        framework = 'winui'; processId = $app.Id; windowHandle = $lease.Window + 1
    } 'TargetNotEnabled'
    $listing = Invoke-SampleTool 'get_processes' @{ framework = 'winui'; processId = $app.Id }
    if ($listing.truncated -or $listing.windows.Count -ne 1 -or
        $listing.windows[0].processId -ne $app.Id -or $listing.windows[0].windowHandle -ne $lease.Window -or
        $listing.windows[0].executableName -cne 'winui-unpackaged-app.exe') { throw 'Unexpected WinUI inventory.' }
    $connection = Invoke-SampleTool 'connect' @{
        framework = 'winui'; processId = $app.Id; windowHandle = $lease.Window
    }
    if ($connection.mode -cne 'winui-headless') { throw 'Wrong framework.' }
    $official = @($connection.providers | Where-Object { $_.source -ceq 'winapp' })
    if ($official.Count -ne 1 -or $official[0].version -cne $ExpectedWinAppVersion) {
        throw 'Wrong WinApp CLI version.'
    }
    $target = $connection.targetId
    if (!$target) { throw 'Missing target ID.' }
    $select = @{ targetId = $target; name = 'CounterText'; automationId = 'CounterDisplay' }
    $element = (Invoke-SampleTool 'select_winui_field' $select).elementId
    $probe = Invoke-SampleTool 'ping' @{ targetId = $target }
    if ($probe.probe -cne 'winui-surface' -or $probe.targetId -cne $target -or
        $probe.windowHandle -ne $lease.Window -or $probe.processId -ne $app.Id -or
        $probe.processStartMs -le 0 -or $probe.cliElapsedMs -lt $probe.processStartMs -or
        $probe.surfaceElapsedMs -lt $probe.cliElapsedMs -or $probe.elapsedMs -lt $probe.surfaceElapsedMs -or
        $null -ne $probe.dispatcherElapsedMs -or $null -ne $probe.dispatcherRecheckMs) {
        throw 'Unexpected WinUI surface probe.'
    }
    $request = @{ targetId = $target; elementId = $element; field = 'text' }
    foreach ($field in 'regionVisibility', 'parentVisibility', 'visibility', 'text',
        'regionVisibilitySource', 'parentVisibilitySource', 'visibilitySource') {
        $request.field = $field
        $result = Invoke-SampleTool 'read_winui_field' $request
        $expected = if ($field -eq 'text') { 'Count: 0' } elseif ($field.EndsWith('Source')) { 'Default' } else { 'Visible' }
        if (!$element -or $result.elementId -cne $element -or $result.targetId -cne $target -or
            $result.field -cne $field -or $result.value -cne $expected -or
            @($result.psobject.Properties).Count -ne 5) { throw "Incorrect projection for $field." }
    }
    $null = Invoke-SampleTool 'select_winui_field' $select
    $null = Invoke-SampleTool 'read_winui_field' $request 'StaleElement'
    $null = Invoke-SampleTool 'disconnect' @{ targetId = $target }
    $null = Invoke-SampleTool 'read_winui_field' $request 'StaleTarget'
} finally {
    $child.StandardInput.Close()
    if (!$child.WaitForExit(5000)) { $child.Kill(); throw 'Server did not exit.' }
    if ($child.ExitCode -ne 0 -or !$errors.Wait(2000)) { throw 'Server failed.' }
    $child.Dispose()
}
'WinUI sample, field projection and stale IDs verified.'
