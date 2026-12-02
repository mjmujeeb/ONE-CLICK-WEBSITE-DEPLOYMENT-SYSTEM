<#
.SYNOPSIS  End-to-end smoke test against a RUNNING dashboard (Simulate mode): register, upload ZIP, wait, fetch the live site.
.EXAMPLE   .\scripts\Smoke-Test.ps1 -BaseUrl http://localhost:5080
#>
param([string]$BaseUrl = 'http://localhost:5080')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$work = Join-Path ([IO.Path]::GetTempPath()) ("ocd_smoke_" + [guid]::NewGuid().ToString('N'))
$src = Join-Path $work 'MyPortfolio'
New-Item -ItemType Directory -Path $src -Force | Out-Null
Set-Content (Join-Path $src 'index.html') '<!doctype html><title>Smoke</title><h1>Hello from One-Click Deploy</h1><link rel="stylesheet" href="style.css">'
Set-Content (Join-Path $src 'style.css') 'h1{color:teal}'
$zip = Join-Path $work 'MyPortfolio.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($src, $zip)

$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
$user = 'smoke' + (Get-Random -Maximum 99999)
$cred = @{ username = $user; password = 'Sm0ke-Test-Pass' } | ConvertTo-Json
Invoke-RestMethod "$BaseUrl/api/auth/register" -Method Post -Body $cred -ContentType 'application/json' -WebSession $session | Out-Null
Write-Output "Registered $user"

# Upload via curl.exe (multipart) re-using the auth cookie
$cookie = ($session.Cookies.GetCookies($BaseUrl) | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join '; '
$site = 'portfolio' + (Get-Random -Maximum 99999)
$resp = curl.exe -s -H "Cookie: $cookie" -F "file=@$zip" -F "siteName=$site" -F "mode=Simulate" "$BaseUrl/api/deployments" | ConvertFrom-Json
if (-not $resp.id) { throw "Upload rejected: $($resp.error)" }
Write-Output "Deployment id $($resp.id) ($($resp.siteName))"

for ($i = 0; $i -lt 30; $i++) {
    $d = Invoke-RestMethod "$BaseUrl/api/deployments/$($resp.id)" -WebSession $session
    if ($d.status -in 'Successful', 'Failed') { break }
    Start-Sleep -Seconds 1
}
Write-Output "Status: $($d.status)  URL: $($d.websiteUrl)"
Write-Output $d.log
if ($d.status -ne 'Successful') { throw 'Deployment did not succeed' }

$page = Invoke-WebRequest $d.websiteUrl -UseBasicParsing
if ($page.Content -notmatch 'Hello from One-Click Deploy') { throw 'Live site content mismatch' }
Write-Output "CSP header on hosted site: $($page.Headers['Content-Security-Policy'])"
Write-Output 'SMOKE TEST PASSED'
Remove-Item $work -Recurse -Force
