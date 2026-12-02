<#
.SYNOPSIS  Enables IIS on this Windows machine (one-time setup for "LocalIis" mode). Run as Administrator.
#>
$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell.'
}
$features = 'IIS-WebServerRole', 'IIS-WebServer', 'IIS-CommonHttpFeatures', 'IIS-StaticContent', 'IIS-DefaultDocument',
            'IIS-HttpErrors', 'IIS-ManagementConsole', 'IIS-ManagementScriptingTools'
foreach ($f in $features) {
    Write-Output "Enabling $f ..."
    Enable-WindowsOptionalFeature -Online -FeatureName $f -All -NoRestart | Out-Null
}
Write-Output 'IIS is ready. Set "Deployment:AllowedModes" to include "LocalIis" and start the dashboard as Administrator.'
