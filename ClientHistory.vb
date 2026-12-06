Imports System.IO
Imports System.Xml.Serialization

Partial Public Class Plugin

    ' One device that browsed or played the library, as far as its requests identify it.
    Public Class SeenClient
        Public Address As String = ""
        Public UserAgent As String = ""
        Public LastSeen As DateTime

        ' A client has no name of its own; the product that leads its user-agent is the nearest thing.
        Public Function ShortName() As String
            Dim name As String = UserAgent.Split("|"c, "/"c, "("c)(0).Trim()
            Return If(name.Length > 0, name, Address)
        End Function
    End Class

    ' The devices that used our server, kept across restarts in a file of its own, one entry per
    ' address and user-agent.
    Friend NotInheritable Class ClientHistory
        Private Const FileName As String = "UPnPClients.ini"
        Private Const MaxEntries As Integer = 50
        ' A browsing device sends many requests; a new time alone is not worth a write each.
        Private Shared ReadOnly saveInterval As TimeSpan = TimeSpan.FromMinutes(1)
        Private Shared ReadOnly sync As New Object
        Private Shared entries As List(Of SeenClient)
        Private Shared savedAt As DateTime
        Private Shared unsaved As Boolean

        Public Shared Sub Record(request As HttpRequest)
            Try
                Dim address As String = request.RemoteAddress
                If address.Length = 0 Then Return
                Dim userAgent As String = Settings.UserAgentOf(request.Headers)
                SyncLock sync
                    Load()
                    Dim entry As SeenClient = entries.FirstOrDefault(Function(a) a.Address = address AndAlso a.UserAgent = userAgent)
                    Dim isNew As Boolean = (entry Is Nothing)
                    If isNew Then
                        entry = New SeenClient With {.Address = address, .UserAgent = userAgent}
                    Else
                        entries.Remove(entry)
                    End If
                    entry.LastSeen = DateTime.Now
                    ' Latest first, so the oldest is the one that drops off the end.
                    entries.Insert(0, entry)
                    If entries.Count > MaxEntries Then entries.RemoveRange(MaxEntries, entries.Count - MaxEntries)
                    unsaved = True
                    If isNew OrElse DateTime.UtcNow - savedAt >= saveInterval Then Save()
                End SyncLock
            Catch ex As Exception
                ' The history is a convenience: it must never fail the request it is noting.
                LogError(ex, "ClientHistory.Record")
            End Try
        End Sub

        Public Shared Function List() As List(Of SeenClient)
            SyncLock sync
                Load()
                Return New List(Of SeenClient)(entries)
            End SyncLock
        End Function

        Public Shared Sub Clear()
            SyncLock sync
                Load()
                entries.Clear()
                Save()
            End SyncLock
        End Sub

        Public Shared Sub Flush()
            SyncLock sync
                If unsaved Then Save()
            End SyncLock
        End Sub

        Private Shared Sub Load()
            If entries IsNot Nothing Then Return
            entries = New List(Of SeenClient)
            Try
                Dim path As String = mbApiInterface.Setting_GetPersistentStoragePath() & FileName
                If Not File.Exists(path) Then Return
                Using stream As New FileStream(path, FileMode.Open, FileAccess.Read)
                    entries = DirectCast(New XmlSerializer(GetType(List(Of SeenClient))).Deserialize(stream), List(Of SeenClient))
                End Using
            Catch ex As Exception
                LogError(ex, "ClientHistory.Load")
            End Try
        End Sub

        Private Shared Sub Save()
            Try
                Using stream As New FileStream(mbApiInterface.Setting_GetPersistentStoragePath() & FileName, FileMode.Create, FileAccess.Write)
                    Dim serializer As New XmlSerializer(GetType(List(Of SeenClient)))
                    serializer.Serialize(stream, entries)
                End Using
                unsaved = False
            Catch ex As Exception
                LogError(ex, "ClientHistory.Save")
            End Try
            ' Also after a failure, so a file that cannot be written is not retried on every request.
            savedAt = DateTime.UtcNow
        End Sub
    End Class  ' ClientHistory

End Class
