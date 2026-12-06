Imports System
Imports System.Collections.Generic
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

Partial Public Class Plugin

    ' Takes chosen Ctrl shortcuts for one control while it has the focus, ahead of the host:
    ' MusicBee acts on Ctrl+C itself, and a control of ours is never told of the key. A keyboard
    ' hook on this thread, being the latest one set, is asked first.
    Friend NotInheritable Class CtrlKeys
        Private Const WH_KEYBOARD As Integer = 2
        Private Const HC_ACTION As Integer = 0
        Private Const KeyReleased As Long = &H80000000L

        Private Delegate Function HookProc(code As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr

        Private ReadOnly target As Control
        Private ReadOnly actions As Dictionary(Of Keys, Action)
        ' Held here so that it lives as long as Windows may call it.
        Private ReadOnly callback As HookProc
        Private hook As IntPtr

        Public Sub New(target As Control, actions As Dictionary(Of Keys, Action))
            Me.target = target
            Me.actions = actions
            callback = AddressOf Filter
            AddHandler target.GotFocus, Sub(sender, e) Take()
            AddHandler target.LostFocus, Sub(sender, e) Release()
            AddHandler target.HandleDestroyed, Sub(sender, e) Release()
        End Sub

        Private Sub Take()
            If hook = IntPtr.Zero Then hook = SetWindowsHookEx(WH_KEYBOARD, callback, IntPtr.Zero, GetCurrentThreadId())
        End Sub

        Private Sub Release()
            If hook = IntPtr.Zero Then Return
            UnhookWindowsHookEx(hook)
            hook = IntPtr.Zero
        End Sub

        Private Function Filter(code As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
            Dim action As Action = Nothing
            If code >= HC_ACTION AndAlso Control.ModifierKeys = Keys.Control AndAlso actions.TryGetValue(CType(wParam.ToInt32(), Keys), action) Then
                ' MusicBee may only look at the key without taking it (code is then not HC_ACTION),
                ' and a key swallowed there never comes again: act on that call too.
                ' Run after the hook has returned, not inside it.
                If (lParam.ToInt64() And KeyReleased) = 0 Then target.BeginInvoke(action)
                Return New IntPtr(1)
            End If
            Return CallNextHookEx(hook, code, wParam, lParam)
        End Function

        <DllImport("user32.dll")>
        Private Shared Function SetWindowsHookEx(kind As Integer, procedure As HookProc, [module] As IntPtr, thread As UInteger) As IntPtr
        End Function

        <DllImport("user32.dll")>
        Private Shared Function UnhookWindowsHookEx(handle As IntPtr) As Boolean
        End Function

        <DllImport("user32.dll")>
        Private Shared Function CallNextHookEx(handle As IntPtr, code As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
        End Function

        <DllImport("kernel32.dll")>
        Private Shared Function GetCurrentThreadId() As UInteger
        End Function
    End Class  ' CtrlKeys

End Class
