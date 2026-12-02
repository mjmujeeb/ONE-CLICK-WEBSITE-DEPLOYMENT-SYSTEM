''' <summary>Where the website is hosted.</summary>
Public Enum DeploymentMode
    ''' <summary>Extract into a folder served by the dashboard itself (no IIS/AWS needed). Good for demos and tests.</summary>
    Simulate
    ''' <summary>Configure a real IIS website on this Windows machine using PowerShell.</summary>
    LocalIis
    ''' <summary>Provision a Windows EC2 instance with Terraform and host the site on its IIS.</summary>
    Aws
End Enum

Public Class DeploymentRequest
    Public Property SiteName As String = ""
    Public Property ZipPath As String = ""
    Public Property Mode As DeploymentMode = DeploymentMode.Simulate

    ' Simulate
    Public Property SitesRoot As String = ""
    ''' <summary>Base URL of the dashboard, e.g. http://localhost:5080 (Simulate mode only).</summary>
    Public Property PublicBaseUrl As String = ""

    ' Local IIS
    Public Property ScriptsDirectory As String = ""
    Public Property IisBasePort As Integer = 8081
    Public Property IisSitesRoot As String = "C:\inetpub\oneclick-sites"

    ' AWS
    Public Property TerraformDirectory As String = ""
    Public Property TerraformWorkRoot As String = ""
    Public Property AwsRegion As String = "us-east-1"
    Public Property InstanceType As String = "t3.micro"
    Public Property S3Bucket As String = ""
    Public Property KeyPairName As String = ""
    Public Property WaitForSiteMinutes As Integer = 15
End Class

Public Class DeploymentResult
    Public Property Success As Boolean
    Public Property Url As String = ""
    Public Property Message As String = ""
    Public Property WebServer As String = "IIS"
    Public Property HostingPlatform As String = ""
End Class

Public Class ValidationResult
    Public ReadOnly Property Errors As New List(Of String)()
    Public ReadOnly Property IsValid As Boolean
        Get
            Return Errors.Count = 0
        End Get
    End Property
    Public Property FileCount As Integer
    Public Property TotalBytes As Long
    ''' <summary>"" when index.html is at the ZIP root, otherwise "folder/" when everything lives in one top-level folder.</summary>
    Public Property RootPrefix As String = ""
End Class
