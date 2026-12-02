<powershell>
# Runs once at first boot (EC2Launch). Installs IIS, downloads the site ZIP from S3 and publishes it on port 80.
$ErrorActionPreference = "Stop"
Start-Transcript -Path C:\oneclick-userdata.log

Install-WindowsFeature -Name Web-Server, Web-Scripting-Tools -IncludeManagementTools
Import-Module WebAdministration

$site  = "${site_name}"
$root  = "C:\inetpub\sites\$site"
$zip   = "C:\Windows\Temp\site.zip"

# AWS Tools for PowerShell is preinstalled on Amazon Windows AMIs; credentials come from the instance profile.
Copy-S3Object -BucketName "${bucket}" -Key "${zip_key}" -LocalFile $zip -Region "${region}"

New-Item -ItemType Directory -Path $root -Force | Out-Null
Expand-Archive -Path $zip -DestinationPath $root -Force

# Free port 80 from the default site, then publish ours.
Stop-Website -Name "Default Web Site" -ErrorAction SilentlyContinue
$pool = "oneclick-$site"
New-WebAppPool -Name $pool | Out-Null
Set-ItemProperty "IIS:\AppPools\$pool" -Name managedRuntimeVersion -Value ""
New-Website -Name $site -Port 80 -PhysicalPath $root -ApplicationPool $pool | Out-Null

Remove-Item $zip -Force
Stop-Transcript
</powershell>
