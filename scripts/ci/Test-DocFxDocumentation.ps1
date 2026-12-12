[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$RepoRoot)

$ErrorActionPreference = 'Stop'
$site = Join-Path $RepoRoot 'docfx/_site'
$domain = Get-Content -LiteralPath (Join-Path $site 'CNAME') -Raw -Encoding UTF8
if ($domain.Trim() -ne 'wpf-mcptools.evanlau1798.com') {
    throw 'Unexpected CNAME in the documentation build.'
}

foreach ($page in 'index.html', 'diagnosis.html', 'zh-tw/index.html', 'zh-tw/diagnosis.html',
    'reference/tools/index.html', 'zh-tw/reference/tools/index.html') {
    $html = Get-Content -LiteralPath (Join-Path $site $page) -Raw -Encoding UTF8
    if ($html -notmatch '<h1\b' -or $html -notmatch 'href="(\.\./|zh-tw/)[^"]+\.html"') {
        throw "Missing title or language link in $page."
    }
}
Write-Output 'Documentation domain and English and Traditional Chinese pages verified.'
