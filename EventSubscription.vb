Imports System.Net
Imports System.Threading

Partial Public Class Plugin
    ' A UPnP event subscription on one of a renderer's services, renewed until it is closed.
    ' The plugin reads the player's state by polling and ignores the events themselves, but some
    ' renderers (Lyrion Music Server, and so Daphile) only keep that state current while a control
    ' point is subscribed: without it they report "Transitioning" for as long as they play.
    Friend Class EventSubscription
        Private Const requestedSeconds As Integer = 300
        Private Const retrySeconds As Integer = 60
        Private Const requestTimeoutMs As Integer = 5000
        Private ReadOnly eventUrl As Uri
        Private ReadOnly callbackUrl As String
        Private ReadOnly syncRoot As New Object
        Private ReadOnly renewTimer As Timer
        Private sid As String
        Private failureLogged As Boolean
        Private closed As Boolean

        Public Sub New(eventUrl As Uri, callbackUrl As String)
            Me.eventUrl = eventUrl
            Me.callbackUrl = callbackUrl
            renewTimer = New Timer(AddressOf Renew, Nothing, Timeout.Infinite, Timeout.Infinite)
            Renew(Nothing)
        End Sub

        ' Ends the subscription without making the caller wait for a renderer that may be gone.
        Public Sub Close()
            ThreadPool.QueueUserWorkItem(AddressOf Unsubscribe)
        End Sub

        Private Sub Renew(state As Object)
            SyncLock syncRoot
                If closed Then Return
                Dim nextSeconds As Integer = retrySeconds
                Try
                    Dim request As HttpWebRequest = CreateRequest("SUBSCRIBE")
                    If sid Is Nothing Then
                        request.Headers.Add("CALLBACK", "<" & callbackUrl & ">")
                        request.Headers.Add("NT", "upnp:event")
                    Else
                        request.Headers.Add("SID", sid)
                    End If
                    request.Headers.Add("TIMEOUT", "Second-" & requestedSeconds)
                    Using response As WebResponse = request.GetResponse()
                        If sid Is Nothing Then
                            sid = response.Headers("SID")
                            LogInformation("EventSubscription", "subscribed to " & eventUrl.ToString())
                        End If
                        ' Renew half-way through the time the renderer granted.
                        Dim granted As Integer = requestedSeconds
                        Dim header As String = response.Headers("TIMEOUT")
                        If header Is Nothing OrElse Not Integer.TryParse(header.Substring(header.IndexOf("-"c) + 1), granted) Then
                            granted = requestedSeconds
                        End If
                        nextSeconds = Math.Max(granted \ 2, 15)
                    End Using
                    failureLogged = False
                Catch ex As Exception
                    If Not failureLogged Then
                        failureLogged = True
                        LogInformation("EventSubscription", "failed for " & eventUrl.ToString() & ": " & ex.Message)
                    End If
                    ' A refused renewal means the renderer forgot the subscription (it restarted):
                    ' ask for a new one straight away.
                    If sid IsNot Nothing Then
                        sid = Nothing
                        nextSeconds = 1
                    End If
                End Try
                renewTimer.Change(nextSeconds * 1000, Timeout.Infinite)
            End SyncLock
        End Sub

        Private Sub Unsubscribe(state As Object)
            SyncLock syncRoot
                closed = True
                renewTimer.Dispose()
                If sid Is Nothing Then Return
                Try
                    Dim request As HttpWebRequest = CreateRequest("UNSUBSCRIBE")
                    request.Headers.Add("SID", sid)
                    Using response As WebResponse = request.GetResponse()
                    End Using
                Catch ex As Exception
                    LogInformation("EventSubscription", "unsubscribe failed for " & eventUrl.ToString() & ": " & ex.Message)
                End Try
                sid = Nothing
            End SyncLock
        End Sub

        Private Function CreateRequest(method As String) As HttpWebRequest
            Dim request As HttpWebRequest = DirectCast(WebRequest.Create(eventUrl), HttpWebRequest)
            request.Method = method
            request.UserAgent = "MusicBee UPnP Plugin"
            request.KeepAlive = False
            request.Proxy = Nothing
            request.Timeout = requestTimeoutMs
            Return request
        End Function
    End Class  ' EventSubscription
End Class
