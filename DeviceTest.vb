Imports System.Text
Imports System.Threading
Imports System.Xml

Partial Public Class Plugin

    ' How far a test of a player got.
    Friend Enum DeviceTestOutcome
        InUseByMusicBee
        Cancelled
        Unreachable
        ToneRefused
        PlayRefused
        NotFetched
        NotStarted
        Playing
    End Enum

    Friend Structure DeviceTestResult
        Public Outcome As DeviceTestOutcome
        ' The status code of a refusal, or why the player could not be reached.
        Public Detail As String
    End Structure

    ' The short tone a test sends to a player, served from this PC like a track.
    Friend NotInheritable Class TestTone
        Public Const Route As String = "/TestTone/*"
        Private Const Seconds As Integer = 4
        Private Const SampleRate As Integer = 44100
        Private Const Frequency As Double = 440
        ' A tenth of full scale: audible, and harmless on a loud system.
        Private Const Level As Double = 0.1
        Private Shared ReadOnly fetched As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private Shared ReadOnly wave As Byte() = BuildWave()
        ' Tones a format test made, by address: each carries its own type.
        Private Shared ReadOnly made As New Dictionary(Of String, KeyValuePair(Of Byte(), String))(StringComparer.OrdinalIgnoreCase)

        ' An address of its own for each test, so a fetch can be told from an earlier one.
        Public Shared Function NewUrl() As String
            Return PrimaryHostUrl & "/TestTone/" & Guid.NewGuid().ToString("N") & ".wav"
        End Function

        ' Serves these bytes, as this type, at an address of its own.
        Public Shared Function Add(bytes As Byte(), mime As String, extension As String) As String
            Dim name As String = "/TestTone/" & Guid.NewGuid().ToString("N") & "." & extension
            SyncLock fetched
                made(name) = New KeyValuePair(Of Byte(), String)(bytes, mime)
            End SyncLock
            Return PrimaryHostUrl & name
        End Function

        Public Shared Function WasFetched(url As String) As Boolean
            SyncLock fetched
                Return fetched.Contains(New Uri(url).AbsolutePath)
            End SyncLock
        End Function

        Public Shared Sub Serve(request As HttpRequest)
            Dim response As HttpResponse = request.Response
            Dim body As Byte() = wave
            Dim mime As String = "audio/wav"
            SyncLock fetched
                Dim item As KeyValuePair(Of Byte(), String) = Nothing
                If made.TryGetValue(request.Url, item) Then
                    body = item.Key
                    mime = item.Value
                End If
            End SyncLock
            response.AddHeader(HttpHeader.ContentLength, body.Length.ToString())
            response.AddHeader(HttpHeader.ContentType, mime)
            response.SendHeaders()
            If request.Method <> "GET" Then Return
            SyncLock fetched
                fetched.Add(request.Url)
            End SyncLock
            response.Stream.Write(body, 0, body.Length)
        End Sub

        Public Shared Function Metadata(url As String, Optional mime As String = "audio/wav", Optional size As Integer = -1) As String
            Dim text As New StringBuilder()
            Using writer As XmlWriter = XmlWriter.Create(text, New XmlWriterSettings With {.OmitXmlDeclaration = True})
                writer.WriteStartElement("DIDL-Lite", "urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/")
                writer.WriteStartElement("item")
                writer.WriteAttributeString("id", "testtone")
                writer.WriteAttributeString("parentID", "0")
                writer.WriteAttributeString("restricted", "1")
                writer.WriteElementString("dc", "title", "http://purl.org/dc/elements/1.1/", "Test tone")
                writer.WriteElementString("upnp", "class", "urn:schemas-upnp-org:metadata-1-0/upnp/", "object.item.audioItem.musicTrack")
                writer.WriteStartElement("res")
                writer.WriteAttributeString("protocolInfo", "http-get:*:" & mime & ":*")
                writer.WriteAttributeString("size", If(size < 0, wave.Length, size).ToString())
                writer.WriteString(url)
                writer.WriteEndElement()
                writer.WriteEndElement()
                writer.WriteEndElement()
            End Using
            Return text.ToString()
        End Function

        ' 16 bit stereo PCM with its RIFF header, faded in and out so it does not click.
        Private Shared Function BuildWave() As Byte()
            Const channels As Integer = 2
            Const bytesPerFrame As Integer = channels * 2
            Dim frames As Integer = Seconds * SampleRate
            Dim fade As Integer = SampleRate \ 20
            Using stream As New IO.MemoryStream(), writer As New IO.BinaryWriter(stream)
                writer.Write(Encoding.ASCII.GetBytes("RIFF"))
                writer.Write(36 + frames * bytesPerFrame)
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "))
                writer.Write(16)
                writer.Write(1S)
                writer.Write(CShort(channels))
                writer.Write(SampleRate)
                writer.Write(SampleRate * bytesPerFrame)
                writer.Write(CShort(bytesPerFrame))
                writer.Write(16S)
                writer.Write(Encoding.ASCII.GetBytes("data"))
                writer.Write(frames * bytesPerFrame)
                For frame As Integer = 0 To frames - 1
                    Dim gain As Double = Level * Math.Min(1.0, Math.Min(frame, frames - 1 - frame) / fade)
                    Dim sample As Short = CShort(Math.Sin(2 * Math.PI * Frequency * frame / SampleRate) * gain * Short.MaxValue)
                    writer.Write(sample)
                    writer.Write(sample)
                Next frame
                writer.Flush()
                Return stream.ToArray()
            End Using
        End Function
    End Class  ' TestTone

    Partial Friend Class MediaRendererDevice
        Private Const AvTransport As String = "urn:schemas-upnp-org:service:AVTransport:1"
        Private Const testWaitSeconds As Integer = 8

        ' Sends the test tone and follows it. mayInterrupt is asked first when the player is busy with
        ' something else. Takes some seconds: not for the UI thread.
        Public Function Test(mayInterrupt As Func(Of Boolean)) As DeviceTestResult
            Dim result As DeviceTestResult = RunTest(mayInterrupt)
            LogInformation("DeviceTest", FriendlyName & ": " & result.Outcome.ToString() & " " & result.Detail)
            Return result
        End Function

        Private Function RunTest(mayInterrupt As Func(Of Boolean)) As DeviceTestResult
            ' MusicBee follows what the player it plays to does: a test there would move its queue.
            If isActive AndAlso mbApiInterface.Player_GetPlayState() <> Plugin.PlayState.Stopped Then Return TestEnded(DeviceTestOutcome.InUseByMusicBee)
            Try
                Dim state As String = TransportState()
                If state = "PLAYING" OrElse state = "PAUSED_PLAYBACK" OrElse state = "TRANSITIONING" Then
                    If Not mayInterrupt() Then Return TestEnded(DeviceTestOutcome.Cancelled)
                    PostSoapRequest(avTransportControlUrl, "Stop", AvTransport, New String() {"InstanceID"}, New String() {"0"}, True)
                End If
                Dim url As String = TestTone.NewUrl()
                Dim status As String = PostSoapRequest(avTransportControlUrl, "SetAVTransportURI", AvTransport, New String() {"InstanceID", "CurrentURI", "CurrentURIMetaData"}, New String() {"0", url, TestTone.Metadata(url)}, True)
                If status <> "200" Then Return TestEnded(DeviceTestOutcome.ToneRefused, status)
                status = PostSoapRequest(avTransportControlUrl, "Play", AvTransport, New String() {"InstanceID", "Speed"}, New String() {"0", "1"}, True)
                If status <> "200" Then Return TestEnded(DeviceTestOutcome.PlayRefused, status)
                Dim deadline As DateTime = DateTime.UtcNow.AddSeconds(testWaitSeconds)
                Do
                    Thread.Sleep(500)
                    If TestTone.WasFetched(url) AndAlso TransportState() = "PLAYING" Then Return TestEnded(DeviceTestOutcome.Playing)
                Loop While DateTime.UtcNow < deadline
                Return TestEnded(If(TestTone.WasFetched(url), DeviceTestOutcome.NotStarted, DeviceTestOutcome.NotFetched))
            Catch ex As Exception
                LogError(ex, "DeviceTest", FriendlyName)
                Return TestEnded(DeviceTestOutcome.Unreachable, ex.Message)
            End Try
        End Function

        Private Shared Function TestEnded(outcome As DeviceTestOutcome, Optional detail As String = "") As DeviceTestResult
            Return New DeviceTestResult With {.Outcome = outcome, .Detail = detail}
        End Function

        ' What the player says it is doing, "" when it does not say. Unlike the status timer's reading,
        ' this one leaves the state MusicBee is kept in step with untouched.
        Private Function TransportState() As String
            Dim document As New XmlDocument()
            Try
                document.LoadXml(PostSoapRequest(avTransportControlUrl, "GetTransportInfo", AvTransport, New String() {"InstanceID"}, New String() {"0"}))
            Catch ex As XmlException
                Return ""
            End Try
            Dim node As XmlNode = document.SelectSingleNode("//*[local-name()='CurrentTransportState']")
            Return If(node Is Nothing, "", node.InnerText.Trim().ToUpperInvariant())
        End Function
    End Class  ' MediaRendererDevice

End Class
