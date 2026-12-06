Imports System
Imports System.Collections.Generic
Imports System.Net

Partial Public Class Plugin
    ' What is playing on the device MusicBee plays to, as the Devices list shows it. The stream starts
    ' with the state: ▶ playing, ‖ paused, … starting, ■ stopped.
    Friend NotInheritable Class PlaybackStatus
        Public Stream As String = ""
        Public NextTrack As String = ""
    End Class

    ' The format each recent audio request was answered with, by who asked and for what.
    Friend NotInheritable Class ServedFormats
        Private Const limit As Integer = 32
        Private Shared ReadOnly served As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Private Shared ReadOnly oldestFirst As New Queue(Of String)

        ' convertedTo is "" for a file sent as it is.
        Public Shared Sub Record(request As HttpRequest, convertedTo As String)
            Dim endPoint As IPEndPoint = Nothing
            Try
                endPoint = TryCast(request.Socket.Client.RemoteEndPoint, IPEndPoint)
            Catch ex As Exception
                LogError(ex, "ServedFormats")
            End Try
            If endPoint Is Nothing Then Return
            Dim key As String = KeyOf(endPoint.Address.ToString(), request.Url)
            SyncLock served
                If Not served.ContainsKey(key) Then
                    oldestFirst.Enqueue(key)
                    If oldestFirst.Count > limit Then served.Remove(oldestFirst.Dequeue())
                End If
                served(key) = convertedTo
            End SyncLock
        End Sub

        Public Shared Function TryGet(hostAddress As String, streamUrl As String, ByRef convertedTo As String) As Boolean
            SyncLock served
                Return served.TryGetValue(KeyOf(hostAddress, streamUrl), convertedTo)
            End SyncLock
        End Function

        Private Shared Function KeyOf(address As String, url As String) As String
            Return address & "|" & url.Substring(url.LastIndexOf("/"c) + 1)
        End Function
    End Class
End Class
