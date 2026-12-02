Imports System.Text

''' <summary>Turns arbitrary user input into a safe site / folder / IIS name.</summary>
Public Module SiteNameHelper

    Private ReadOnly Reserved As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "lpt1", "lpt2", "lpt3", "api", "sites", "default"
    }

    ''' <summary>Lower-case letters, digits and single dashes only, max 40 chars. Returns "" if nothing usable remains.</summary>
    Public Function Sanitize(raw As String) As String
        If String.IsNullOrWhiteSpace(raw) Then Return ""
        Dim sb As New StringBuilder()
        For Each c As Char In raw.Trim().ToLowerInvariant()
            If (c >= "a"c AndAlso c <= "z"c) OrElse (c >= "0"c AndAlso c <= "9"c) Then
                sb.Append(c)
            ElseIf c = "-"c OrElse c = "_"c OrElse c = " "c OrElse c = "."c Then
                If sb.Length > 0 AndAlso sb(sb.Length - 1) <> "-"c Then sb.Append("-"c)
            End If
        Next
        Dim s As String = sb.ToString().Trim("-"c)
        If s.Length > 40 Then s = s.Substring(0, 40).Trim("-"c)
        If s.Length = 0 Then Return ""
        If Reserved.Contains(s) Then s = "site-" & s
        Return s
    End Function

End Module
