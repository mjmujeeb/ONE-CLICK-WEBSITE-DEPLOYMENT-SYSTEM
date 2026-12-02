Imports System.ComponentModel
Imports System.Diagnostics

''' <summary>Runs an external tool (PowerShell, Terraform, AWS CLI), streaming each output line to a callback.</summary>
Public Class ProcessRunner

    ''' <returns>The exit code, -1 if the tool could not be started, -2 on timeout.</returns>
    Public Shared Function Run(fileName As String, args As IEnumerable(Of String), workingDirectory As String,
                               log As Action(Of String), Optional timeoutSeconds As Integer = 1800) As Integer
        Dim psi As New ProcessStartInfo(fileName) With {
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .UseShellExecute = False,
            .CreateNoWindow = True
        }
        If Not String.IsNullOrEmpty(workingDirectory) Then psi.WorkingDirectory = workingDirectory
        For Each a As String In args
            psi.ArgumentList.Add(a)
        Next

        Using p As New Process() With {.StartInfo = psi}
            AddHandler p.OutputDataReceived, Sub(s As Object, e As DataReceivedEventArgs)
                                                 If e.Data IsNot Nothing Then log(e.Data)
                                             End Sub
            AddHandler p.ErrorDataReceived, Sub(s As Object, e As DataReceivedEventArgs)
                                                If e.Data IsNot Nothing Then log("[stderr] " & e.Data)
                                            End Sub
            Try
                p.Start()
            Catch ex As Win32Exception
                log($"Could not start '{fileName}': {ex.Message}")
                Return -1
            End Try

            p.BeginOutputReadLine()
            p.BeginErrorReadLine()

            If Not p.WaitForExit(timeoutSeconds * 1000) Then
                Try
                    p.Kill(True)
                Catch
                End Try
                log($"'{fileName}' timed out after {timeoutSeconds}s and was stopped.")
                Return -2
            End If
            p.WaitForExit() ' flush async output
            Return p.ExitCode
        End Using
    End Function

End Class
