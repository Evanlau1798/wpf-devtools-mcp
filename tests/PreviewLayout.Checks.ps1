#requires -Version 7.4
# Run on the current Release build. Each invocation owns only two fresh, ignored test slots.
[CmdletBinding(SupportsShouldProcess)]
param([switch]$LocalHttp, [switch]$Wpf8, [switch]$Wpf48)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Directory]::GetParent($PSScriptRoot).FullName
$command = Join-Path $repo 'scripts/ci/Invoke-PreviewLayout.ps1'
$id = 'test-' + [Guid]::NewGuid().ToString('N').Substring(0, 16)
$preview = Join-Path $repo 'tmp/preview'
$slot = Join-Path $preview "slot-$id"

function Assert-Refusal([scriptblock]$Action, [string]$Reason) {
    try { $null = & $Action }
    catch {
        if ($_.Exception.Message.Contains($Reason, [StringComparison]::Ordinal)) { return }
        throw
    }
    throw "Unexpected success. Expected: $Reason"
}

if (!$PSCmdlet.ShouldProcess($slot, 'Test creation, verification, isolation and rollback')) { return }
if (Test-Path -LiteralPath $slot) { throw 'Unexpected existing test slot.' }
if ($Wpf8 -and !(Get-Command $command).Parameters.ContainsKey('Wpf8')) { throw 'Cannot stage the isolated WPF 8 SDK.' }
if ($Wpf48 -and !(Get-Command $command).Parameters.ContainsKey('Wpf48')) { throw 'Cannot stage the CLR4 WPF SDK.' }
$help = Get-Help $command -Examples
if (!$help.Examples -or @($help.Examples.Example).Count -lt 2) { throw 'Missing examples for staging and verification.' }
$dry = @(& $command -Name $id -Stage -LocalHttp:$LocalHttp -Wpf8:$Wpf8 -Wpf48:$Wpf48 -WhatIf)
if ($dry.Count -or (Test-Path -LiteralPath $slot)) { throw 'WhatIf created a slot or returned a success object.' }
Assert-Refusal { & $command -Name '../bad' -Stage } 'Invalid slot'
Assert-Refusal { & $command -Name $id -Stage -LocalHttp:(!$LocalHttp) } 'LocalHttp'
if (Test-Path -LiteralPath $slot) { throw 'Invalid input created a slot.' }

$first = @(& $command -Name $id -Stage -LocalHttp:$LocalHttp -Wpf8:$Wpf8 -Wpf48:$Wpf48)
if ($first.Count -ne 1 -or $first[0].Directory -cne $slot -or !$first[0].Server.EndsWith('.exe') -or
    ![IO.File]::Exists($first[0].Server) -or ![IO.File]::Exists($first[0].WpfSdk) -or ![IO.File]::Exists($first[0].WinUiSdk) -or
    $first[0].LocalHttp -ne [bool]$LocalHttp) { throw 'Unexpected stage result.' }
if ($Wpf8 -and ![IO.File]::Exists($first[0].Wpf8Sdk)) { throw 'Missing WPF 8 SDK.' }
if ($Wpf48 -and ![IO.File]::Exists($first[0].Wpf48Sdk)) { throw 'Missing CLR4 WPF SDK.' }
$expected = (Get-FileHash -LiteralPath "$slot/manifest.sha256").Hash
if ($first[0].ManifestHash -cne $expected) { throw 'Manifest hash did not round-trip.' }
Assert-Refusal { & $command -Name $id -Stage -LocalHttp:$LocalHttp -Wpf8:$Wpf8 -Wpf48:$Wpf48 } 'already exists'
Assert-Refusal { & $command -Name $id -VerifyHash ('0' * 64) } 'Manifest mismatch'
$second = & $command -Name "$id-next" -Stage -LocalHttp:$LocalHttp -Wpf8:$Wpf8 -Wpf48:$Wpf48
if ($second.Directory -eq $slot -or $second.ManifestHash -cne $expected) { throw 'Identical bits should produce identical manifests.' }

# Add one known marker to our own disposable second slot. Never edit the source build.
$marker = Join-Path $second.Directory 'server/unexpected.txt'
$file = [IO.File]::Open($marker, 'CreateNew', 'Write', 'None')
$file.Dispose()
Assert-Refusal { & $command -Name "$id-next" -VerifyHash $expected } 'Unexpected entries'
$extra = Get-Item -LiteralPath $marker -Force
if ($extra.Length -or $extra.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected marker.' }
Remove-Item -LiteralPath $extra.FullName
$null = & $command -Name "$id-next" -VerifyHash $expected

# A same-name file with changed bytes and a missing file must fail independently.
$sdk = if ($Wpf48) { 'Wpf48Sdk' } elseif ($Wpf8) { 'Wpf8Sdk' } else { 'WinUiSdk' }
$copy = Get-Item -LiteralPath $second.$sdk -Force
if ($copy.Directory.Parent.FullName -cne $second.Directory -or $copy.Attributes -band [IO.FileAttributes]::ReparsePoint -or
    (Get-FileHash -LiteralPath $copy.FullName).Hash -cne (Get-FileHash -LiteralPath $first[0].$sdk).Hash) {
    throw 'Unexpected second slot SDK.'
}
$saved = Join-Path $preview "$id-original.bin"
[IO.File]::Move($copy.FullName, $saved)
Assert-Refusal { & $command -Name "$id-next" -VerifyHash $expected } $(if ($Wpf8 -or $Wpf48) { 'Payload mismatch' } else { 'Unexpected entries' })
$empty = [IO.File]::Open($copy.FullName, 'CreateNew', 'Write', 'None')
$empty.Dispose()
Assert-Refusal { & $command -Name "$id-next" -VerifyHash $expected } 'Payload mismatch'
$placeholder = Get-Item -LiteralPath $copy.FullName -Force
if ($placeholder.Length -or $placeholder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected replacement.' }
Remove-Item -LiteralPath $placeholder.FullName
[IO.File]::Move($saved, $copy.FullName)
$other = & $command -Name "$id-next" -VerifyHash $expected
$stable = & $command -Name $id -VerifyHash $expected
if ($stable.Server -cne $first[0].Server -or $other.Server -ceq $stable.Server) { throw 'Wrong rollback path.' }
# Remove only the two complete, reverified snapshots from this invocation.
foreach ($name in $id, "$id-next") {
    $path = Join-Path $preview "slot-$name"
    $fresh = & $command -Name $name -VerifyHash $expected
    if ($fresh.Directory -cne $path -or (Get-Item -LiteralPath $path -Force).FullName -cne $path) {
        throw 'Unexpected slot path at cleanup.'
    }
    [IO.Directory]::Delete($path, $true)
    if (Test-Path -LiteralPath $path) { throw 'Test slot was not removed.' }
}
[pscustomobject]@{ Name = $id; Next = "$id-next"; ManifestHash = $expected; LocalHttp = [bool]$LocalHttp }
