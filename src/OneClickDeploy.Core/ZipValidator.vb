Imports System.IO
Imports System.IO.Compression

''' <summary>Validates an uploaded static-website ZIP and extracts it safely (blocks zip-slip, scripts and executables).</summary>
Public Class ZipValidator

    ' Static websites only: no server-side code, executables or config files.
    Public Shared ReadOnly AllowedExtensions As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        ".html", ".htm", ".css", ".js", ".mjs", ".json", ".txt", ".md", ".xml", ".svg", ".map", ".webmanifest",
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".ico", ".bmp",
        ".woff", ".woff2", ".ttf", ".otf", ".eot",
        ".mp3", ".mp4", ".webm", ".ogg", ".pdf"
    }

    Public Property MaxZipBytes As Long = 50L * 1024L * 1024L
    Public Property MaxUncompressedBytes As Long = 200L * 1024L * 1024L
    Public Property MaxFiles As Integer = 5000

    Private Const MaxReportedErrors As Integer = 10

    Public Function Validate(zipPath As String) As ValidationResult
        Dim result As New ValidationResult()

        If String.IsNullOrWhiteSpace(zipPath) OrElse Not File.Exists(zipPath) Then
            result.Errors.Add("ZIP file not found.")
            Return result
        End If

        Dim info As New FileInfo(zipPath)
        If info.Length = 0 Then
            result.Errors.Add("ZIP file is empty.")
            Return result
        End If
        If info.Length > MaxZipBytes Then
            result.Errors.Add($"ZIP is larger than the {MaxZipBytes \ (1024L * 1024L)} MB limit.")
            Return result
        End If

        Try
            Using archive As ZipArchive = ZipFile.OpenRead(zipPath)
                Dim files As New List(Of String)()
                Dim total As Long = 0

                For Each entry As ZipArchiveEntry In archive.Entries
                    Dim name As String = Normalize(entry.FullName)
                    If name.EndsWith("/") OrElse IsIgnored(name) Then Continue For

                    If Not IsSafePath(name) Then
                        AddError(result, $"Unsafe path in ZIP: {name}")
                        Continue For
                    End If

                    Dim ext As String = Path.GetExtension(name)
                    If Not AllowedExtensions.Contains(ext) Then
                        AddError(result, $"File type not allowed for a static site: {name}")
                        Continue For
                    End If

                    total += entry.Length
                    files.Add(name)
                Next

                If files.Count = 0 Then
                    AddError(result, "ZIP contains no website files.")
                    Return result
                End If
                If files.Count > MaxFiles Then AddError(result, $"ZIP contains more than {MaxFiles} files.")
                If total > MaxUncompressedBytes Then AddError(result, "Extracted size exceeds the limit (possible ZIP bomb).")

                Dim prefix As String = ""
                If Not files.Any(Function(f) f.Equals("index.html", StringComparison.OrdinalIgnoreCase)) Then
                    Dim tops As List(Of String) = files.Select(Function(f) f.Split("/"c)(0)).
                        Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                    If tops.Count = 1 AndAlso files.Any(Function(f) f.Equals(tops(0) & "/index.html", StringComparison.OrdinalIgnoreCase)) Then
                        prefix = tops(0) & "/"
                    Else
                        AddError(result, "index.html was not found at the root of the ZIP (or inside a single top-level folder).")
                    End If
                End If

                result.FileCount = files.Count
                result.TotalBytes = total
                result.RootPrefix = prefix
            End Using
        Catch ex As InvalidDataException
            result.Errors.Add("The file is not a valid ZIP archive.")
        End Try

        Return result
    End Function

    ''' <summary>Extracts the validated ZIP into <paramref name="destination"/>, dropping the root folder prefix. Returns files written.</summary>
    Public Function Extract(zipPath As String, destination As String, rootPrefix As String) As Integer
        Dim destFull As String = Path.GetFullPath(destination)
        Directory.CreateDirectory(destFull)
        Dim baseWithSep As String = destFull.TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
        Dim count As Integer = 0

        Using archive As ZipArchive = ZipFile.OpenRead(zipPath)
            For Each entry As ZipArchiveEntry In archive.Entries
                Dim name As String = Normalize(entry.FullName)
                If name.EndsWith("/") OrElse IsIgnored(name) Then Continue For
                If rootPrefix.Length > 0 AndAlso Not name.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) Then Continue For

                Dim rel As String = name.Substring(rootPrefix.Length)
                If Not IsSafePath(rel) Then Throw New InvalidDataException("Unsafe path in ZIP: " & name)
                If Not AllowedExtensions.Contains(Path.GetExtension(rel)) Then Continue For

                Dim target As String = Path.GetFullPath(Path.Combine(destFull, rel.Replace("/"c, Path.DirectorySeparatorChar)))
                If Not target.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase) Then
                    Throw New InvalidDataException("Path escapes destination: " & name)
                End If

                Directory.CreateDirectory(Path.GetDirectoryName(target))
                entry.ExtractToFile(target, True)
                count += 1
            Next
        End Using
        Return count
    End Function

    Private Shared Sub AddError(result As ValidationResult, message As String)
        If result.Errors.Count < MaxReportedErrors Then result.Errors.Add(message)
    End Sub

    Private Shared Function Normalize(fullName As String) As String
        Return fullName.Replace("\"c, "/"c)
    End Function

    Private Shared Function IsIgnored(name As String) As Boolean
        Dim leaf As String = name.Substring(name.LastIndexOf("/"c) + 1)
        Return name.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) _
            OrElse leaf.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase) _
            OrElse leaf.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Function IsSafePath(name As String) As Boolean
        If String.IsNullOrWhiteSpace(name) OrElse name.StartsWith("/") OrElse name.Contains(":") Then Return False
        For Each segment As String In name.Split("/"c)
            If segment = ".." OrElse segment = "." OrElse segment.Length = 0 Then Return False
        Next
        Return True
    End Function

End Class
