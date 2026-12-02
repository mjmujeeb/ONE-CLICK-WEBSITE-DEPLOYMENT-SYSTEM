Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http

''' <summary>
''' Orchestrates a deployment: validate ZIP -> extract -> (Simulate | Local IIS via PowerShell | AWS via Terraform).
''' All progress is reported through the <c>log</c> callback so the dashboard can show deployment logs.
''' </summary>
Public Class DeploymentManager

    Private ReadOnly _validator As New ZipValidator()

    Public Function Deploy(req As DeploymentRequest, log As Action(Of String)) As DeploymentResult
        Dim result As New DeploymentResult()
        Try
            log("Step 1/4: validating ZIP...")
            Dim v As ValidationResult = _validator.Validate(req.ZipPath)
            If Not v.IsValid Then
                For Each e As String In v.Errors
                    log("VALIDATION ERROR: " & e)
                Next
                result.Message = "Validation failed: " & v.Errors(0)
                Return result
            End If
            log($"Validation passed: {v.FileCount} files, {v.TotalBytes:N0} bytes.")

            Select Case req.Mode
                Case DeploymentMode.Simulate
                    DeploySimulate(req, v, log, result)
                Case DeploymentMode.LocalIis
                    DeployLocalIis(req, v, log, result)
                Case DeploymentMode.Aws
                    DeployAws(req, v, log, result)
                Case Else
                    Throw New InvalidOperationException("Unknown deployment mode.")
            End Select
        Catch ex As Exception
            log("ERROR: " & ex.Message)
            result.Success = False
            result.Message = ex.Message
        End Try
        Return result
    End Function

    ' ---------------------------------------------------------------- Simulate

    Private Sub DeploySimulate(req As DeploymentRequest, v As ValidationResult, log As Action(Of String), result As DeploymentResult)
        If String.IsNullOrWhiteSpace(req.SitesRoot) Then Throw New InvalidOperationException("SitesRoot is not configured.")
        Dim dest As String = Path.Combine(req.SitesRoot, req.SiteName)

        log("Step 2/4: extracting files (Simulate mode, no IIS).")
        If Directory.Exists(dest) Then Directory.Delete(dest, True)
        Dim n As Integer = _validator.Extract(req.ZipPath, dest, v.RootPrefix)
        log($"Step 3/4: published {n} files to {dest}")

        result.Success = True
        result.Url = req.PublicBaseUrl.TrimEnd("/"c) & "/sites/" & req.SiteName & "/"
        result.Message = "Deployed (simulated hosting)."
        result.WebServer = "Kestrel (simulation)"
        result.HostingPlatform = "Local"
        log("Step 4/4: live at " & result.Url)
    End Sub

    ' ---------------------------------------------------------------- Local IIS

    Private Sub DeployLocalIis(req As DeploymentRequest, v As ValidationResult, log As Action(Of String), result As DeploymentResult)
        Dim script As String = Path.Combine(req.ScriptsDirectory, "Deploy-Website.ps1")
        If Not File.Exists(script) Then Throw New FileNotFoundException("PowerShell script not found: " & script)

        Dim staging As String = Path.Combine(Path.GetTempPath(), "ocd_" & Guid.NewGuid().ToString("N"))
        Try
            log("Step 2/4: extracting to staging folder.")
            _validator.Extract(req.ZipPath, staging, v.RootPrefix)

            log("Step 3/4: running Deploy-Website.ps1 (configures IIS, copies release, health-checks).")
            Dim url As String = ""
            Dim code As Integer = ProcessRunner.Run("powershell.exe",
                {"-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
                 "-SiteName", req.SiteName, "-SourceDir", staging,
                 "-BasePort", req.IisBasePort.ToString(), "-SitesRoot", req.IisSitesRoot},
                Nothing,
                Sub(line As String)
                    log(line)
                    If line.StartsWith("SITE_URL=", StringComparison.Ordinal) Then url = line.Substring(9).Trim()
                End Sub, 300)

            If code <> 0 OrElse url.Length = 0 Then
                Throw New InvalidOperationException($"IIS deployment script failed (exit code {code}). The app must run as Administrator on a machine with IIS enabled (see scripts\Setup-Iis.ps1).")
            End If
            result.Success = True
            result.Url = url
            result.Message = "Deployed to local IIS."
            result.WebServer = "IIS"
            result.HostingPlatform = "Local Windows IIS"
            log("Step 4/4: live at " & url)
        Finally
            TryDeleteDirectory(staging)
        End Try
    End Sub

    ' ---------------------------------------------------------------- AWS

    Private Sub DeployAws(req As DeploymentRequest, v As ValidationResult, log As Action(Of String), result As DeploymentResult)
        If String.IsNullOrWhiteSpace(req.S3Bucket) Then Throw New InvalidOperationException("Deployment:S3Bucket must be configured for AWS mode.")
        If Not Directory.Exists(req.TerraformDirectory) Then Throw New DirectoryNotFoundException("Terraform directory not found: " & req.TerraformDirectory)

        Dim staging As String = Path.Combine(Path.GetTempPath(), "ocd_" & Guid.NewGuid().ToString("N"))
        Dim normZip As String = Path.Combine(Path.GetTempPath(), "ocd_" & Guid.NewGuid().ToString("N") & ".zip")
        Try
            log("Step 2/4: normalising package (safe extract + re-zip with index.html at root).")
            _validator.Extract(req.ZipPath, staging, v.RootPrefix)
            ZipFile.CreateFromDirectory(staging, normZip, CompressionLevel.Optimal, False)

            Dim key As String = "uploads/" & req.SiteName & ".zip"
            log($"Uploading to s3://{req.S3Bucket}/{key}")
            RunOrThrow("aws", {"s3", "cp", normZip, $"s3://{req.S3Bucket}/{key}", "--region", req.AwsRegion}, Nothing, log, 600, "AWS CLI upload failed. Is the AWS CLI installed and configured (aws configure)?")

            ' One Terraform working copy (and state file) per site.
            Dim work As String = Path.Combine(req.TerraformWorkRoot, req.SiteName)
            CopyDirectory(req.TerraformDirectory, work)

            log("Step 3/4: provisioning infrastructure with Terraform.")
            RunOrThrow("terraform", {"init", "-input=false", "-no-color"}, work, log, 900, "terraform init failed. Is Terraform installed?")
            RunOrThrow("terraform", {"apply", "-auto-approve", "-input=false", "-no-color",
                "-var", "site_name=" & req.SiteName,
                "-var", "s3_bucket=" & req.S3Bucket,
                "-var", "zip_key=" & key,
                "-var", "aws_region=" & req.AwsRegion,
                "-var", "instance_type=" & req.InstanceType,
                "-var", "key_name=" & req.KeyPairName}, work, log, 1800, "terraform apply failed.")

            Dim output As New List(Of String)()
            RunOrThrow("terraform", {"output", "-raw", "website_url"}, work, Sub(l As String) output.Add(l), 120, "terraform output failed.")
            Dim url As String = output.FirstOrDefault(Function(l) l.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            If url Is Nothing Then Throw New InvalidOperationException("Terraform did not return website_url.")
            url = url.Trim()

            log($"Step 4/4: waiting for IIS on the new server to serve the site (up to {req.WaitForSiteMinutes} min)...")
            If WaitForHttp(url, req.WaitForSiteMinutes, log) Then
                log("Site is responding.")
            Else
                log("WARNING: site did not respond in time; the server may still be installing IIS. Check again shortly.")
            End If

            result.Success = True
            result.Url = url
            result.Message = "Deployed to AWS EC2."
            result.WebServer = "IIS"
            result.HostingPlatform = "AWS EC2"
        Finally
            TryDeleteDirectory(staging)
            Try
                If File.Exists(normZip) Then File.Delete(normZip)
            Catch
            End Try
        End Try
    End Sub

    ''' <summary>Removes a deployed site (Simulate: delete folder; AWS: terraform destroy). Local IIS sites must be removed in IIS Manager.</summary>
    Public Function Remove(req As DeploymentRequest, log As Action(Of String)) As Boolean
        Try
            Select Case req.Mode
                Case DeploymentMode.Simulate
                    Dim dest As String = Path.Combine(req.SitesRoot, req.SiteName)
                    TryDeleteDirectory(dest)
                    log("Removed " & dest)
                    Return True
                Case DeploymentMode.Aws
                    Dim work As String = Path.Combine(req.TerraformWorkRoot, req.SiteName)
                    If Not Directory.Exists(work) Then Return True
                    RunOrThrow("terraform", {"destroy", "-auto-approve", "-input=false", "-no-color",
                        "-var", "site_name=" & req.SiteName,
                        "-var", "s3_bucket=" & req.S3Bucket,
                        "-var", "zip_key=uploads/" & req.SiteName & ".zip",
                        "-var", "aws_region=" & req.AwsRegion,
                        "-var", "instance_type=" & req.InstanceType,
                        "-var", "key_name=" & req.KeyPairName}, work, log, 1800, "terraform destroy failed.")
                    TryDeleteDirectory(work)
                    Return True
                Case Else
                    log("Local IIS sites are not removed automatically; delete the site in IIS Manager.")
                    Return False
            End Select
        Catch ex As Exception
            log("ERROR: " & ex.Message)
            Return False
        End Try
    End Function

    ' ---------------------------------------------------------------- helpers

    Private Shared Sub RunOrThrow(exe As String, args As IEnumerable(Of String), workDir As String,
                                  log As Action(Of String), timeoutSeconds As Integer, failureMessage As String)
        Dim code As Integer = ProcessRunner.Run(exe, args, workDir, log, timeoutSeconds)
        If code <> 0 Then Throw New InvalidOperationException($"{failureMessage} (exit code {code})")
    End Sub

    Private Shared Function WaitForHttp(url As String, minutes As Integer, log As Action(Of String)) As Boolean
        Dim deadline As DateTime = DateTime.UtcNow.AddMinutes(minutes)
        Using client As New HttpClient() With {.Timeout = TimeSpan.FromSeconds(10)}
            Do While DateTime.UtcNow < deadline
                Try
                    Dim resp As HttpResponseMessage = client.GetAsync(url).GetAwaiter().GetResult()
                    If resp.IsSuccessStatusCode Then Return True
                Catch
                    ' not up yet
                End Try
                log("...not ready yet, retrying in 20s")
                Threading.Thread.Sleep(20000)
            Loop
        End Using
        Return False
    End Function

    Private Shared Sub CopyDirectory(source As String, destination As String)
        Directory.CreateDirectory(destination)
        For Each f As String In Directory.GetFiles(source)
            Dim name As String = Path.GetFileName(f)
            If name.EndsWith(".tfstate", StringComparison.OrdinalIgnoreCase) OrElse name.EndsWith(".tfstate.backup", StringComparison.OrdinalIgnoreCase) Then Continue For
            File.Copy(f, Path.Combine(destination, name), True)
        Next
        For Each d As String In Directory.GetDirectories(source)
            If Path.GetFileName(d).Equals(".terraform", StringComparison.OrdinalIgnoreCase) Then Continue For
            CopyDirectory(d, Path.Combine(destination, Path.GetFileName(d)))
        Next
    End Sub

    Private Shared Sub TryDeleteDirectory(path As String)
        Try
            If Directory.Exists(path) Then Directory.Delete(path, True)
        Catch
        End Try
    End Sub

End Class
