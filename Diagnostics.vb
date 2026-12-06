Imports System.IO
Imports System.IO.Compression
Imports System.Text

Partial Public Class Plugin

    ' A device the plugin knows of: a player found on the network, or a client that used the library.
    Friend Structure KnownDevice
        Public Name As String
        Public IsPlayer As Boolean
        Public Address As String
        Public UserAgent As String
    End Structure

    ' One file to hand to whoever looks into a problem: a summary, then the log and the settings whole.
    ' Nothing is picked out of them: what matters in a fault is seldom what was expected to.
    Friend NotInheritable Class Diagnostics
        ' Nothing while a player is still being read.
        Public Shared Function KnownDevices() As List(Of KnownDevice)
            Dim renderers As List(Of MediaRendererDevice) = Nothing
            Dim playingTo As MediaRendererDevice = Nothing
            If Not ControlPointManager.TryGetRenderers(renderers, playingTo) Then Return Nothing
            Dim devices As List(Of KnownDevice) = renderers.Select(
                Function(device) New KnownDevice With {.Name = If(device.FriendlyName, ""), .IsPlayer = True, .Address = device.HostAddress, .UserAgent = device.ProfileUserAgent}).ToList()
            devices.AddRange(ClientHistory.List().Select(
                Function(client) New KnownDevice With {.Name = client.ShortName(), .Address = client.Address, .UserAgent = client.UserAgent}))
            Return devices
        End Function

        Public Shared Sub Save(zipPath As String)
            Dim folder As String = mbApiInterface.Setting_GetPersistentStoragePath()
            Using file As New FileStream(zipPath, FileMode.Create), zip As New ZipArchive(file, ZipArchiveMode.Create)
                Using writer As New StreamWriter(zip.CreateEntry("diagnostics.txt", CompressionLevel.Optimal).Open(), Encoding.UTF8)
                    writer.Write(Summary())
                End Using
                For Each name As String In New String() {Path.GetFileName(LogFile.Path), "UPnPSettings.ini", "UPnPView.ini", "UPnPClients.ini", "UPnPCrashTrace.txt"}
                    If Not IO.File.Exists(folder & name) Then Continue For
                    ' Shared for writing: the log goes on being written.
                    Using source As New FileStream(folder & name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite),
                          target As Stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open()
                        source.CopyTo(target)
                    End Using
                Next name
            End Using
        End Sub

        ' In English whatever MusicBee's language: it is read by whoever helps.
        Private Shared Function Summary() As String
            Dim text As New StringBuilder()
            text.AppendLine(UpdateCheck.ProductName() & " diagnostics, " & DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            text.AppendLine()
            text.AppendLine("Plugin    " & UpdateCheck.CurrentVersion())
            text.AppendLine("MusicBee  " & System.Diagnostics.Process.GetCurrentProcess().MainModule.FileVersionInfo.FileVersion)
            ' From the registry: Environment.OSVersion answers 6.2 to a program that has not declared a newer Windows.
            text.AppendLine("Windows   build " & Convert.ToString(Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild", "unknown")))
            text.AppendLine()
            text.AppendLine("Log debug information: " & If(Settings.LogDebugInfo, "on", "OFF - the log holds nothing from while it was off"))
            text.AppendLine("Play to a device: " & YesNo(Settings.EnablePlayToDevice))
            text.AppendLine("Serve the library: " & YesNo(Settings.EnableContentAccess))
            text.AppendLine("Renderer for other apps: " & YesNo(Settings.EnableMediaRenderer))
            text.AppendLine("Address: " & PrimaryHostUrl & " (configured port " & Settings.ServerPort & ")")
            text.AppendLine()
            text.AppendLine("Devices (type, name, address, profile, matched text)")
            Dim devices As List(Of KnownDevice) = KnownDevices()
            If devices Is Nothing Then
                text.AppendLine("  not listed: a player was being read")
            Else
                For Each device As KnownDevice In devices
                    text.AppendLine("  " & String.Join(" | ", If(device.IsPlayer, "player", "client"), device.Name, device.Address, Settings.MatchProfile(device.UserAgent).ProfileName, device.UserAgent))
                Next device
                If devices.Count = 0 Then text.AppendLine("  none")
            End If
            Return text.ToString()
        End Function

        Private Shared Function YesNo(value As Boolean) As String
            Return If(value, "yes", "no")
        End Function
    End Class  ' Diagnostics

End Class
