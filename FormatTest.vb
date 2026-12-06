Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading

Partial Public Class Plugin

    ' One output format the format test sends to a player.
    Friend NotInheritable Class FormatCase
        Public Name As String
        Public Codec As FileCodec
        Public SampleRate As Integer
        Public BitDepth As Integer
        Public Mime As String
        Public Extension As String
        Public Lossless As Boolean
    End Class

    Friend Enum FormatOutcome
        ' It played, which says nothing yet about what came after it.
        Played
        NoEncoder
        EncodeFailed
        Refused
        NotFetched
        NotStarted
        Unreachable
    End Enum

    Friend NotInheritable Class FormatResult
        Public Format As FormatCase
        Public Outcome As FormatOutcome
        ' A status code, or why it could not be reached.
        Public Detail As String = ""
        ' How long the player took to start, and how long it played before it stopped or asked for the next track.
        Public DelayMs As Integer
        Public PlayedMs As Integer
        ' The player took a next track, and then asked this PC for it.
        Public NextQueued As Boolean
        Public NextFetched As Boolean

        Public ReadOnly Property MovesOn As Boolean
            Get
                Return Outcome = FormatOutcome.Played AndAlso NextFetched
            End Get
        End Property
    End Class

    ' The formats a test sends, and the tone each one is made of.
    Friend NotInheritable Class FormatTest
        Private Const Seconds As Integer = 3
        Private Const Frequency As Double = 440
        Private Const Level As Double = 0.1

        Public Shared Function Cases() As List(Of FormatCase)
            Return New List(Of FormatCase) From {
                Make("FLAC 48 kHz / 24-bit", FileCodec.Flac, 48000, 24, "audio/flac", "flac", True),
                Make("PCM 48 kHz / 24-bit (WAV)", FileCodec.Wave, 48000, 24, "audio/wav", "wav", True),
                Make("PCM 48 kHz / 16-bit (WAV)", FileCodec.Wave, 48000, 16, "audio/wav", "wav", True),
                Make("PCM 44.1 kHz / 16-bit (WAV)", FileCodec.Wave, 44100, 16, "audio/wav", "wav", True),
                Make("AAC", FileCodec.Aac, 48000, 16, "audio/aac", "aac", False),
                Make("Ogg Vorbis", FileCodec.Ogg, 48000, 16, "audio/ogg", "ogg", False),
                Make("MP3", FileCodec.Mp3, 48000, 16, "audio/mpeg", "mp3", False)}
        End Function

        Private Shared Function Make(name As String, codec As FileCodec, rate As Integer, bits As Integer, mime As String, extension As String, lossless As Boolean) As FormatCase
            Return New FormatCase With {.Name = name, .Codec = codec, .SampleRate = rate, .BitDepth = bits, .Mime = mime, .Extension = extension, .Lossless = lossless}
        End Function

        ' The bytes a player is sent for a format: the tone itself for WAV, the tone put through the
        ' encoder MusicBee names for the others. Nothing when there is none to run; failure says why.
        Public Shared Function Build(format As FormatCase, ByRef failure As String) As Byte()
            Dim wave As Byte() = BuildWave(format.SampleRate, format.BitDepth)
            If format.Codec = FileCodec.Wave Then Return wave
            Return EncoderCheck.EncodeBytes(format.Codec, wave, failure)
        End Function

        ' PCM with its RIFF header, faded in and out so it does not click.
        Private Shared Function BuildWave(rate As Integer, bits As Integer) As Byte()
            Const channels As Integer = 2
            Dim bytesPerSample As Integer = bits \ 8
            Dim bytesPerFrame As Integer = channels * bytesPerSample
            Dim frames As Integer = Seconds * rate
            Dim fade As Integer = rate \ 20
            Dim peak As Double = If(bits = 24, 8388607.0, 32767.0)
            Using stream As New MemoryStream(), writer As New BinaryWriter(stream)
                writer.Write(Encoding.ASCII.GetBytes("RIFF"))
                writer.Write(36 + frames * bytesPerFrame)
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "))
                writer.Write(16)
                writer.Write(1S)
                writer.Write(CShort(channels))
                writer.Write(rate)
                writer.Write(rate * bytesPerFrame)
                writer.Write(CShort(bytesPerFrame))
                writer.Write(CShort(bits))
                writer.Write(Encoding.ASCII.GetBytes("data"))
                writer.Write(frames * bytesPerFrame)
                For frame As Integer = 0 To frames - 1
                    Dim gain As Double = Level * Math.Min(1.0, Math.Min(frame, frames - 1 - frame) / fade)
                    Dim sample As Integer = CInt(Math.Sin(2 * Math.PI * Frequency * frame / rate) * gain * peak)
                    For channel As Integer = 1 To channels
                        If bits = 24 Then
                            writer.Write(CByte(sample And &HFF))
                            writer.Write(CByte((sample >> 8) And &HFF))
                            writer.Write(CByte((sample >> 16) And &HFF))
                        Else
                            writer.Write(CShort(sample))
                        End If
                    Next channel
                Next frame
                writer.Flush()
                Return stream.ToArray()
            End Using
        End Function
    End Class  ' FormatTest

    Partial Friend Class MediaRendererDevice
        ' How long a format has to start, and then to ask for the next track.
        Private Const formatStartSeconds As Integer = 8
        Private Const formatNextSeconds As Integer = 10

        ' Sends the player each format's tone followed by a second one queued as the next track, and
        ' reports each result as it is known. mayInterrupt is asked first when the player is busy.
        ' Takes about a minute: not for the UI thread. The outcome says whether the run happened.
        Public Function TestFormats(cases As List(Of FormatCase), mayInterrupt As Func(Of Boolean), cancelled As Func(Of Boolean), report As Action(Of FormatResult)) As DeviceTestResult
            If isActive AndAlso mbApiInterface.Player_GetPlayState() <> Plugin.PlayState.Stopped Then Return TestEnded(DeviceTestOutcome.InUseByMusicBee)
            Try
                Dim state As String = TransportState()
                If state = "PLAYING" OrElse state = "PAUSED_PLAYBACK" OrElse state = "TRANSITIONING" Then
                    If Not mayInterrupt() Then Return TestEnded(DeviceTestOutcome.Cancelled)
                End If
                StopTestTransport()
            Catch ex As Exception
                LogError(ex, "FormatTest", FriendlyName)
                Return TestEnded(DeviceTestOutcome.Unreachable, ex.Message)
            End Try
            For Each format As FormatCase In cases
                If cancelled() Then Return TestEnded(DeviceTestOutcome.Cancelled)
                Dim result As FormatResult = RunFormat(format)
                LogInformation("FormatTest", FriendlyName & ": " & format.Name & " " & result.Outcome.ToString() & " " & result.Detail &
                               " delay=" & result.DelayMs & " played=" & result.PlayedMs & " nextQueued=" & result.NextQueued & " nextFetched=" & result.NextFetched)
                report(result)
            Next format
            StopTestTransport()
            Return TestEnded(DeviceTestOutcome.Playing)
        End Function

        Private Sub StopTestTransport()
            PostSoapRequest(avTransportControlUrl, "Stop", AvTransport, New String() {"InstanceID"}, New String() {"0"}, True, True)
        End Sub

        Private Function RunFormat(format As FormatCase) As FormatResult
            Dim result As New FormatResult With {.Format = format}
            Try
                Dim failure As String = Nothing
                Dim bytes As Byte() = Nothing
                Try
                    bytes = FormatTest.Build(format, failure)
                Catch ex As Exception
                    LogError(ex, "FormatTest.Build", format.Name)
                    failure = ex.Message
                End Try
                If bytes Is Nothing Then
                    result.Outcome = If(failure Is Nothing, FormatOutcome.NoEncoder, FormatOutcome.EncodeFailed)
                    result.Detail = If(failure, "")
                    Return result
                End If
                Dim url As String = TestTone.Add(bytes, format.Mime, format.Extension)
                Dim nextUrl As String = TestTone.Add(bytes, format.Mime, format.Extension)
                Dim status As String = PostSoapRequest(avTransportControlUrl, "SetAVTransportURI", AvTransport, New String() {"InstanceID", "CurrentURI", "CurrentURIMetaData"}, New String() {"0", url, TestTone.Metadata(url, format.Mime, bytes.Length)}, True)
                If status <> "200" Then
                    result.Outcome = FormatOutcome.Refused
                    result.Detail = status
                    Return result
                End If
                ' A player that does not take a next track is not an error: it just does not move on.
                status = PostSoapRequest(avTransportControlUrl, "SetNextAVTransportURI", AvTransport, New String() {"InstanceID", "NextURI", "NextURIMetaData"}, New String() {"0", nextUrl, TestTone.Metadata(nextUrl, format.Mime, bytes.Length)}, True, True)
                result.NextQueued = (status = "200")
                Dim clock As Stopwatch = Stopwatch.StartNew()
                status = PostSoapRequest(avTransportControlUrl, "Play", AvTransport, New String() {"InstanceID", "Speed"}, New String() {"0", "1"}, True)
                If status <> "200" Then
                    result.Outcome = FormatOutcome.Refused
                    result.Detail = status
                    Return result
                End If
                Dim startedAt As Long = -1
                Do
                    Thread.Sleep(250)
                    Dim playerState As String = TransportState()
                    Dim elapsed As Long = clock.ElapsedMilliseconds
                    If startedAt < 0 AndAlso TestTone.WasFetched(url) AndAlso playerState = "PLAYING" Then startedAt = elapsed
                    If result.NextQueued AndAlso TestTone.WasFetched(nextUrl) Then
                        result.NextFetched = True
                        result.PlayedMs = CInt(elapsed - Math.Max(startedAt, 0))
                        Exit Do
                    End If
                    If startedAt >= 0 AndAlso playerState <> "PLAYING" AndAlso playerState <> "TRANSITIONING" Then
                        ' It stopped by itself, so the tone played to its end.
                        result.PlayedMs = CInt(elapsed - startedAt)
                        Exit Do
                    End If
                    If startedAt < 0 AndAlso elapsed > formatStartSeconds * 1000 Then Exit Do
                    If elapsed > (formatStartSeconds + formatNextSeconds) * 1000 Then
                        result.PlayedMs = CInt(elapsed - Math.Max(startedAt, 0))
                        Exit Do
                    End If
                Loop
                If startedAt >= 0 Then
                    result.Outcome = FormatOutcome.Played
                    result.DelayMs = CInt(startedAt)
                Else
                    result.Outcome = If(TestTone.WasFetched(url), FormatOutcome.NotStarted, FormatOutcome.NotFetched)
                End If
                StopTestTransport()
                Thread.Sleep(500)
            Catch ex As Exception
                LogError(ex, "FormatTest", FriendlyName & " " & format.Name)
                result.Outcome = FormatOutcome.Unreachable
                result.Detail = ex.Message
            End Try
            Return result
        End Function
    End Class  ' MediaRendererDevice

End Class
