#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)][string]$ApplicationPath,
    [int]$ServerProcessId
)
$ErrorActionPreference = 'Stop'
$server = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'WpfDevTools.Mcp.Server.exe')
$app = Get-Item -LiteralPath $ApplicationPath
if (!$ServerProcessId) {
    $hosts = @(Get-Process -Name $server.BaseName -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $server.FullName })
    if ($hosts.Count -ne 1) {
        throw 'Select a single active MCP host from this installation. Do not guess between sessions.'
    }
    $ServerProcessId = $hosts[0].Id
}
# Run this as a job owned by the development host. Stopping the job revokes the selection.
& $server.FullName --select-wpf-project $app.FullName $ServerProcessId $PID
if ($LASTEXITCODE -ne 0) { throw 'The running WPF project could not be selected.' }
