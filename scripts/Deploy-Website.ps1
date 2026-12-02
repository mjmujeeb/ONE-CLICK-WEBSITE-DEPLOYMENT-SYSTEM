<#
.SYNOPSIS
  Deploys a static website (already extracted to -SourceDir) to a local IIS site.

.DESCRIPTION
  Called by the VB.NET DeploymentManager. Idempotent:
    * creates the IIS app pool + website on first deploy (finds a free port from -BasePort)
    * copies files into a new numbered release folder (r_1, r_2, ...)
    * repoints IIS to the new release, health-checks it, and rolls back to the
      previous release if the check fails
    * prunes old releases
  Prints "SITE_URL=http://localhost:<port>/" on success.

  The versioned-release-folder + switch-physical-path approach follows the pattern of
  wallymathieu/iis-deploy (MIT). See THIRD_PARTY_NOTICES.md.

  Requires: Windows, IIS + management scripting tools (scripts\Setup-Iis.ps1), run as Administrator.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,39}$')][string]$SiteName,
    [Parameter(Mandatory)][string]$SourceDir,
    [int]$BasePort = 8081,
    [string]$SitesRoot = 'C:\inetpub\oneclick-sites',
    [int]$Keep = 3
)

$ErrorActionPreference = 'Stop'
function Log([string]$m) { Write-Output "[iis] $m" }

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Administrator rights are required to configure IIS. Start the dashboard from an elevated shell.'
}
try { Import-Module WebAdministration -ErrorAction Stop }
catch { throw 'IIS PowerShell module not found. Run scripts\Setup-Iis.ps1 first.' }

if (-not (Test-Path -LiteralPath $SourceDir -PathType Container)) { throw "Source folder not found: $SourceDir" }
if (-not (Get-ChildItem -LiteralPath $SourceDir -Recurse -File | Select-Object -First 1)) { throw 'Source folder has no files.' }

# --- release folder ---------------------------------------------------------
$siteRoot = Join-Path $SitesRoot $SiteName
New-Item -ItemType Directory -Path $siteRoot -Force | Out-Null
$numbers = @(Get-ChildItem -LiteralPath $siteRoot -Directory -Filter 'r_*' |
    Where-Object { $_.Name -match '^r_\d+$' } | ForEach-Object { [int]($_.Name -replace '^r_', '') })
$next = if ($numbers.Count) { ($numbers | Measure-Object -Maximum).Maximum + 1 } else { 1 }
$release = Join-Path $siteRoot "r_$next"
New-Item -ItemType Directory -Path $release -Force | Out-Null
Copy-Item -Path (Join-Path $SourceDir '*') -Destination $release -Recurse -Force
Log "Copied files to $release"

# --- app pool ---------------------------------------------------------------
$pool = "oneclick-$SiteName"
if (-not (Test-Path "IIS:\AppPools\$pool")) {
    New-WebAppPool -Name $pool | Out-Null
    Set-ItemProperty "IIS:\AppPools\$pool" -Name managedRuntimeVersion -Value ''   # static content: no .NET CLR
    Log "Created app pool $pool"
}

# --- website ----------------------------------------------------------------
$site = Get-Website -Name $SiteName -ErrorAction SilentlyContinue
$previous = $null
if ($site) {
    $previous = $site.physicalPath
    $port = [int](($site.bindings.Collection | Select-Object -First 1).bindingInformation.Split(':')[1])
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $release
    Log "Updated existing site '$SiteName' (port $port)"
} else {
    $used = @()
    $used += Get-Website | ForEach-Object { $_.bindings.Collection } |
        ForEach-Object { [int]($_.bindingInformation.Split(':')[1]) }
    $used += Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | ForEach-Object { [int]$_.LocalPort }
    $port = $BasePort
    while ($used -contains $port) { $port++ }
    New-Website -Name $SiteName -Port $port -PhysicalPath $release -ApplicationPool $pool | Out-Null
    Log "Created IIS site '$SiteName' on port $port"
}
if ((Get-WebAppPoolState -Name $pool).Value -ne 'Started') { Start-WebAppPool -Name $pool }
if ((Get-Website -Name $SiteName).State -ne 'Started') { Start-Website -Name $SiteName }

# --- health check + rollback ---------------------------------------------------
$url = "http://localhost:$port/"
$ok = $false
for ($i = 1; $i -le 5 -and -not $ok; $i++) {
    try {
        $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 10
        if ($r.StatusCode -eq 200) { $ok = $true }
    } catch {
        Log "Health check $i/5 failed: $($_.Exception.Message)"
        Start-Sleep -Seconds 2
    }
}
if (-not $ok) {
    if ($previous) {
        Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $previous
        Log "Rolled back to $previous"
    } else {
        Remove-Website -Name $SiteName
        Log 'Removed the new site because it did not respond.'
    }
    throw "Health check failed for $url"
}
Log "Health check OK ($url)"

# --- prune old releases ------------------------------------------------------
Get-ChildItem -LiteralPath $siteRoot -Directory -Filter 'r_*' |
    Where-Object { $_.Name -match '^r_\d+$' } |
    Sort-Object { [int]($_.Name -replace '^r_', '') } -Descending |
    Select-Object -Skip $Keep |
    ForEach-Object { Log "Removing old release $($_.Name)"; Remove-Item -LiteralPath $_.FullName -Recurse -Force }

Write-Output "SITE_URL=$url"
