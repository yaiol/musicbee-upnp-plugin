Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Partial Public Class Plugin

    ' The debug log: one entry per line, columns separated by ";" as in a CSV file. A message holding
    ' ";" or a quote is quoted, and its own line breaks become spaces.
    Friend NotInheritable Class LogFile
        Private Const FileName As String = "UpnpLog.csv"
        Private Const Header As String = "Time;Level;Event;Request;Device;Message"
        Private Const EventColumn As Integer = 2
        Private Const MessageColumn As Integer = 5
        Private Const TailBytes As Integer = 1024 * 1024
        Private Const QueryMarker As String = "  Q: "
        Public Const ErrorLevel As String = "ERROR"
        Private Shared ReadOnly sync As New Object
        Private Shared ReadOnly writtenOnce As New HashSet(Of String)
        Private Shared ReadOnly requestNumber As New Regex("\[(\d+)\]")
        Private Shared ReadOnly lineBreaks As New Regex("[\r\n]+\s*")

        ' The address of the device whose request the current thread is answering.
        <ThreadStatic> Public Shared RequestDevice As String

        Public Shared ReadOnly Property Path As String
            Get
                Return mbApiInterface.Setting_GetPersistentStoragePath() & FileName
            End Get
        End Property

        ' A number in brackets in the event name ("GetFile[3]") goes to the Request column.
        ' "once" is for an entry that would only repeat itself: it is written again only after the log
        ' is emptied.
        Public Shared Sub Write(level As String, name As String, message As String, Optional device As String = Nothing, Optional once As Boolean = False)
            Dim match As Match = requestNumber.Match(name)
            Dim entry As String = String.Join(";", level, requestNumber.Replace(name, ""), match.Groups(1).Value, If(device, If(RequestDevice, "")), Quote(message))
            Dim line As String = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) & ";" & entry
            Debug.WriteLine(line)
            If Not Settings.LogDebugInfo Then Return
            SyncLock sync
                If once AndAlso Not writtenOnce.Add(entry) Then Return
                Using writer As New StreamWriter(Path, True, Encoding.UTF8)
                    If writer.BaseStream.Length = 0 Then writer.WriteLine(Header)
                    writer.WriteLine(line)
                End Using
            End SyncLock
        End Sub

        Public Shared Sub Clear()
            SyncLock sync
                File.WriteAllText(Path, "")
                writtenOnce.Clear()
            End SyncLock
        End Sub

        Public Shared Function IsError(columns As String()) As Boolean
            Return columns(1) = ErrorLevel
        End Function

        ' Whether an entry's event or message holds the text, whatever its case; every entry holds
        ' the empty text.
        Public Shared Function Mentions(columns As String(), text As String) As Boolean
            Return columns(EventColumn).IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0 OrElse
                columns(MessageColumn).IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0
        End Function

        ' The library query an entry holds; Nothing if it holds none. Such a message reads
        ' "[<context>] returned=<bool> count=<n>  Q: <query>".
        Public Shared Function QueryOf(columns As String()) As String
            If columns(EventColumn) <> "LazyQuery" Then Return Nothing
            Dim at As Integer = columns(MessageColumn).IndexOf(QueryMarker, StringComparison.Ordinal)
            Return If(at < 0, Nothing, columns(MessageColumn).Substring(at + QueryMarker.Length))
        End Function

        ' The query of the latest entry that holds one, from the whole log; Nothing if there is none.
        Public Shared Function LastQuery() As String
            Dim lines As String() = File.ReadAllLines(Path)
            For index As Integer = lines.Length - 1 To 0 Step -1
                Dim columns As String() = Parse(lines(index))
                Dim query As String = If(columns Is Nothing, Nothing, QueryOf(columns))
                If query IsNot Nothing Then Return query
            Next index
            Return Nothing
        End Function

        ' The columns of the latest entries that are wanted, newest first. Only the end of the file is read, so a long
        ' log costs no more than a short one.
        Public Shared Function Latest(count As Integer, wanted As Func(Of String(), Boolean)) As List(Of String())
            Dim entries As New List(Of String())
            Dim text As String
            Dim start As Long
            SyncLock sync
                If Not File.Exists(Path) Then Return entries
                Using stream As New FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                    start = Math.Max(0L, stream.Length - TailBytes)
                    stream.Position = start
                    Using reader As New StreamReader(stream, Encoding.UTF8)
                        text = reader.ReadToEnd()
                    End Using
                End Using
            End SyncLock
            Dim lines As String() = text.Split(New String() {vbCrLf}, StringSplitOptions.RemoveEmptyEntries)
            ' The first line of a part read from the middle is cut off.
            Dim first As Integer = If(start > 0, 1, 0)
            For index As Integer = lines.Length - 1 To first Step -1
                Dim columns As String() = Parse(lines(index))
                If columns Is Nothing OrElse lines(index) = Header OrElse Not wanted(columns) Then Continue For
                entries.Add(columns)
                If entries.Count = count Then Exit For
            Next index
            Return entries
        End Function

        ' An entry's columns put back as its line in the file.
        Public Shared Function Line(columns As String()) As String
            Return String.Join(";", columns, 0, MessageColumn) & ";" & Quote(columns(MessageColumn))
        End Function

        ' The columns of one line, the message as it was before quoting; Nothing for a line that is no entry.
        Private Shared Function Parse(line As String) As String()
            Dim columns As String() = line.Split(New Char() {";"c}, MessageColumn + 1)
            If columns.Length <= MessageColumn Then Return Nothing
            columns(MessageColumn) = Unquote(columns(MessageColumn))
            Return columns
        End Function

        Private Shared Function Quote(message As String) As String
            Dim text As String = lineBreaks.Replace(If(message, ""), " ")
            If text.IndexOfAny(New Char() {";"c, """"c}) = -1 Then Return text
            Return """" & text.Replace("""", """""") & """"
        End Function

        Private Shared Function Unquote(field As String) As String
            If field.Length < 2 OrElse Not field.StartsWith("""", StringComparison.Ordinal) Then Return field
            Return field.Substring(1, field.Length - 2).Replace("""""", """")
        End Function
    End Class  ' LogFile

End Class
