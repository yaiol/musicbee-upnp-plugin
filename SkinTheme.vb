Imports System
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Reflection
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

Partial Public Class Plugin
    ' Paints a window in the colours of MusicBee's current skin. A skin gives a few colours only
    ' (a panel, its labels, an input control); the other surfaces are mixed from those.
    ' Standard Windows controls ignore much of this, so tabs and list headers are drawn here.
    Friend NotInheritable Class SkinTheme
        Public ReadOnly Back As Color
        Public ReadOnly Fore As Color
        Public ReadOnly InputBack As Color
        Public ReadOnly InputFore As Color
        Public ReadOnly Border As Color
        ' Buttons, headers and the tabs that are not selected.
        Public ReadOnly Raised As Color
        Public ReadOnly Link As Color
        ' The skin's highlight, for check marks.
        Public ReadOnly Accent As Color
        Public ReadOnly IsDark As Boolean

        Public Sub New(back As Color, fore As Color, inputBack As Color, inputFore As Color, border As Color, accent As Color)
            Me.Back = Opaque(back)
            Me.Fore = Readable(Opaque(fore), Me.Back)
            Me.InputBack = Opaque(inputBack)
            Me.InputFore = Readable(Opaque(inputFore), Me.InputBack)
            IsDark = Brightness(Me.Back) < 128
            ' A skin's border can equal its background, which would leave the controls without an edge.
            Me.Border = If(Math.Abs(Brightness(Opaque(border)) - Brightness(Me.Back)) < 24, Mix(Me.Back, Me.Fore, 0.3), Opaque(border))
            Raised = Mix(Me.Back, Me.Fore, 0.1)
            Link = If(IsDark, Color.FromArgb(110, 180, 255), SystemColors.HotTrack)
            Me.Accent = If(accent.IsEmpty, Me.Fore, Opaque(accent))
        End Sub

        ' Nothing when MusicBee cannot be asked; the window then keeps the Windows look.
        Public Shared Function FromMusicBee() As SkinTheme
            Try
                Dim theme As New SkinTheme(SkinColour(SkinElement.SkinInputPanel, ElementComponent.ComponentBackground),
                                           SkinColour(SkinElement.SkinInputPanelLabel, ElementComponent.ComponentForeground),
                                           SkinColour(SkinElement.SkinInputControl, ElementComponent.ComponentBackground),
                                           SkinColour(SkinElement.SkinInputControl, ElementComponent.ComponentForeground),
                                           SkinColour(SkinElement.SkinInputControl, ElementComponent.ComponentBorder),
                                           FindAccent())
                LogInformation("Skin", "back=" & theme.Back.Name & ",fore=" & theme.Fore.Name & ",input=" & theme.InputBack.Name & "/" & theme.InputFore.Name & ",border=" & theme.Border.Name & ",accent=" & theme.Accent.Name)
                Return theme
            Catch ex As Exception
                LogError(ex, "SkinTheme")
                Return Nothing
            End Try
        End Function

        Private Shared Function SkinColour(element As SkinElement, component As ElementComponent) As Color
            Return Color.FromArgb(mbApiInterface.Setting_GetSkinElementColour(element, ElementState.ElementStateDefault, component))
        End Function

        ' MusicBee names no highlight colour, so it is taken to be the most vivid one among those
        ' the skin answers with. Each is logged with where it was found, to check that choice.
        Private Shared Function FindAccent() As Color
            Dim best As Color = Color.Empty
            Dim bestVividness As Integer = 79   ' anything duller is a grey, not a highlight
            Dim seen As New List(Of Integer)
            Dim found As New List(Of String)
            For Each element As Integer In New Integer() {-1, 0, 7, 10, 14}
                For state As Integer = 0 To 10
                    For Each component As Integer In New Integer() {0, 1, 3}
                        Dim value As Integer
                        Try
                            value = mbApiInterface.Setting_GetSkinElementColour(DirectCast(element, SkinElement), DirectCast(state, ElementState), DirectCast(component, ElementComponent))
                        Catch
                            Continue For
                        End Try
                        If seen.Contains(value) Then Continue For
                        seen.Add(value)
                        Dim colour As Color = Color.FromArgb(value)
                        found.Add(colour.Name & "@" & element & "/" & state & "/" & component)
                        Dim vividness As Integer = Math.Max(colour.R, Math.Max(colour.G, colour.B)) - Math.Min(colour.R, Math.Min(colour.G, colour.B))
                        If vividness > bestVividness Then
                            best = colour
                            bestVividness = vividness
                        End If
                    Next component
                Next state
            Next element
            LogInformation("Skin:Colours", String.Join(" ", found))
            Return best
        End Function

        Private Shared Function Opaque(colour As Color) As Color
            Return Color.FromArgb(255, colour)
        End Function

        Private Shared Function Brightness(colour As Color) As Integer
            Return (colour.R * 299 + colour.G * 587 + colour.B * 114) \ 1000
        End Function

        ' Black or white in place of a text colour too close to its background to be read.
        Private Shared Function Readable(text As Color, background As Color) As Color
            If Math.Abs(Brightness(text) - Brightness(background)) >= 80 Then Return text
            Return If(Brightness(background) < 128, Color.WhiteSmoke, Color.Black)
        End Function

        Private Shared Function Mix(a As Color, b As Color, share As Double) As Color
            Return Color.FromArgb(CInt(a.R + (CInt(b.R) - a.R) * share), CInt(a.G + (CInt(b.G) - a.G) * share), CInt(a.B + (CInt(b.B) - a.B) * share))
        End Function

        ' Called once, after the window's controls, texts and images are in place.
        Public Sub Apply(form As Form)
            form.BackColor = Back
            form.ForeColor = Fore
            If IsDark Then WhenCreated(form, Sub(handle) DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, 1, 4))
            For Each child As Control In form.Controls
                Paint(child)
            Next child
        End Sub

        Private Sub Paint(control As Control)
            If TypeOf control Is TabControl Then
                PaintTabs(DirectCast(control, TabControl))
            ElseIf TypeOf control Is TabPage Then
                DirectCast(control, TabPage).UseVisualStyleBackColor = False
                control.BackColor = Back
                control.ForeColor = Fore
            ElseIf TypeOf control Is CheckBox AndAlso DirectCast(control, CheckBox).Appearance = Appearance.Button Then
                ' A toggle that looks like a button.
                PaintButton(DirectCast(control, CheckBox))
                DirectCast(control, CheckBox).FlatAppearance.CheckedBackColor = Mix(Back, Accent, 0.45)
            ElseIf TypeOf control Is CheckBox Then
                AddHandler control.Paint, AddressOf CheckBoxPaint
            ElseIf TypeOf control Is RadioButton Then
                AddHandler control.Paint, AddressOf RadioPaint
            ElseIf TypeOf control Is Button Then
                PaintButton(DirectCast(control, Button))
            ElseIf TypeOf control Is ComboBox Then
                PaintCombo(DirectCast(control, ComboBox))
            ElseIf TypeOf control Is TextBox Then
                DirectCast(control, TextBox).BorderStyle = BorderStyle.FixedSingle
                PaintInput(control)
                DarkScrollBars(control)
            ElseIf TypeOf control Is NumericUpDown Then
                DirectCast(control, NumericUpDown).BorderStyle = BorderStyle.FixedSingle
                PaintInput(control)
                ' The first child is the pair of arrows.
                AddHandler control.Controls(0).Paint, AddressOf SpinPaint
            ElseIf TypeOf control Is ListView Then
                DirectCast(control, ListView).BorderStyle = BorderStyle.FixedSingle
                PaintInput(control)
                PaintHeaders(DirectCast(control, ListView))
                DarkScrollBars(control)
            ElseIf TypeOf control Is ListBox Then
                DirectCast(control, ListBox).BorderStyle = BorderStyle.FixedSingle
                PaintInput(control)
                PaintListRows(DirectCast(control, ListBox))
                DarkScrollBars(control)
            ElseIf TypeOf control Is TreeView Then
                DirectCast(control, TreeView).BorderStyle = BorderStyle.FixedSingle
                DirectCast(control, TreeView).LineColor = Border
                PaintInput(control)
                PaintTreeSelection(DirectCast(control, TreeView))
                DarkScrollBars(control)
            ElseIf TypeOf control Is Label AndAlso Not TypeOf control Is LinkLabel Then
                AddHandler control.Paint, AddressOf DisabledLabelPaint
            ElseIf TypeOf control Is LinkLabel Then
                Dim label As LinkLabel = DirectCast(control, LinkLabel)
                label.LinkColor = Link
                label.ActiveLinkColor = Link
                label.VisitedLinkColor = Link
            End If
            ' A numeric box is made of controls of its own, which follow it.
            If TypeOf control Is NumericUpDown Then Return
            For Each child As Control In control.Controls
                Paint(child)
            Next child
        End Sub

        ' Windows draws the arrows of a number box in its own colours, so ours go over them.
        Private Sub SpinPaint(sender As Object, e As PaintEventArgs)
            Dim arrows As Control = DirectCast(sender, Control)
            Dim width As Integer = arrows.Width
            Dim half As Integer = arrows.Height \ 2
            Using fill As New SolidBrush(Raised), edge As New Pen(Border), mark As New SolidBrush(If(arrows.Enabled, Fore, Dimmed))
                e.Graphics.FillRectangle(fill, arrows.ClientRectangle)
                e.Graphics.DrawLine(edge, 0, 0, 0, arrows.Height)
                e.Graphics.DrawLine(edge, 0, half, width, half)
                Dim side As Integer = Math.Max(3, width \ 5)
                Dim centre As Integer = width \ 2
                Dim top As Integer = half \ 2
                Dim bottom As Integer = half + (arrows.Height - half) \ 2
                e.Graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                e.Graphics.FillPolygon(mark, New Point() {New Point(centre - side, top + side \ 2), New Point(centre + side, top + side \ 2), New Point(centre, top - side \ 2 - 1)})
                e.Graphics.FillPolygon(mark, New Point() {New Point(centre - side, bottom - side \ 2), New Point(centre + side, bottom - side \ 2), New Point(centre, bottom + side \ 2 + 1)})
            End Using
        End Sub

        Private Sub PaintInput(control As Control)
            control.BackColor = InputBack
            control.ForeColor = InputFore
        End Sub

        ' What is shown but cannot be used.
        Private ReadOnly Property Dimmed As Color
            Get
                Return Mix(Back, Fore, 0.45)
            End Get
        End Property

        ' Windows draws a disabled label as dark embossed text, which a dark background swallows.
        Private Sub DisabledLabelPaint(sender As Object, e As PaintEventArgs)
            Dim label As Label = DirectCast(sender, Label)
            If label.Enabled Then Return
            e.Graphics.Clear(label.Parent.BackColor)
            TextRenderer.DrawText(e.Graphics, label.Text, label.Font, label.ClientRectangle, Dimmed, TextFormatFlags.WordBreak)
        End Sub

        ' A check box or a radio button is drawn whole, in both states: Windows places its own mark
        ' and text elsewhere than ours, and wraps a text differently, so a box that is greyed out
        ' or enabled again would jump.
        Private Function MarkBounds(control As Control, side As Integer) As Rectangle
            Return New Rectangle(0, (control.Height - side) \ 2, side, side)
        End Function

        Private Sub DrawMarkText(control As Control, side As Integer, graphics As Graphics)
            Dim area As New Rectangle(side + 1, 0, control.Width - side - 1, control.Height)
            Dim colour As Color = If(control.Enabled, control.ForeColor, Dimmed)
            Dim layout As TextFormatFlags = TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine
            TextRenderer.DrawText(graphics, control.Text, control.Font, area, colour, layout)
            If control.Focused AndAlso (QueryUiState(control.Handle, WM_QUERYUISTATE, IntPtr.Zero, IntPtr.Zero).ToInt64() And UISF_HIDEFOCUS) = 0 Then
                Dim size As Size = TextRenderer.MeasureText(graphics, control.Text, control.Font, area.Size, layout)
                ControlPaint.DrawFocusRectangle(graphics, New Rectangle(area.X, (control.Height - size.Height) \ 2, Math.Min(size.Width, area.Width), size.Height), colour, Back)
            End If
        End Sub

        Private Const WM_QUERYUISTATE As Integer = &H129
        Private Const UISF_HIDEFOCUS As Long = 1

        <System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint:="SendMessageW")>
        Private Shared Function QueryUiState(handle As IntPtr, message As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
        End Function

        Private Sub CheckBoxPaint(sender As Object, e As PaintEventArgs)
            Dim box As CheckBox = DirectCast(sender, CheckBox)
            Dim side As Integer = CheckBoxRenderer.GetGlyphSize(e.Graphics, VisualStyles.CheckBoxState.UncheckedNormal).Width
            e.Graphics.Clear(Back)
            DrawCheck(e.Graphics, MarkBounds(box, side), box.CheckState, box.Enabled)
            DrawMarkText(box, side, e.Graphics)
        End Sub

        Public Sub DrawCheck(graphics As Graphics, bounds As Rectangle, state As CheckState, enabled As Boolean)
            Using behind As New SolidBrush(Back), face As New SolidBrush(If(enabled, InputBack, Back)), edge As New Pen(Mix(Back, Fore, If(enabled, 0.45, 0.25)))
                graphics.FillRectangle(behind, bounds)
                graphics.FillRectangle(face, bounds)
                graphics.DrawRectangle(edge, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1)
            End Using
            Dim mark As Color = If(enabled, Accent, Dimmed)
            If state = CheckState.Indeterminate Then
                Using fill As New SolidBrush(mark)
                    graphics.FillRectangle(fill, Rectangle.Inflate(bounds, -bounds.Width \ 4, -bounds.Height \ 4))
                End Using
            ElseIf state = CheckState.Checked Then
                Dim previous As Drawing2D.SmoothingMode = graphics.SmoothingMode
                graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                Using tick As New Pen(mark, Math.Max(1.6F, bounds.Width / 7.0F))
                    graphics.DrawLines(tick, New PointF() {New PointF(bounds.X + bounds.Width * 0.2F, bounds.Y + bounds.Height * 0.52F),
                                                           New PointF(bounds.X + bounds.Width * 0.42F, bounds.Y + bounds.Height * 0.72F),
                                                           New PointF(bounds.X + bounds.Width * 0.8F, bounds.Y + bounds.Height * 0.28F)})
                End Using
                graphics.SmoothingMode = previous
            End If
        End Sub

        Private Sub RadioPaint(sender As Object, e As PaintEventArgs)
            Dim radio As RadioButton = DirectCast(sender, RadioButton)
            Dim side As Integer = RadioButtonRenderer.GetGlyphSize(e.Graphics, VisualStyles.RadioButtonState.UncheckedNormal).Width
            Dim bounds As Rectangle = MarkBounds(radio, side)
            e.Graphics.Clear(Back)
            DrawMarkText(radio, side, e.Graphics)
            e.Graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            Using face As New SolidBrush(If(radio.Enabled, InputBack, Back)), edge As New Pen(Mix(Back, Fore, If(radio.Enabled, 0.45, 0.25)))
                e.Graphics.FillEllipse(face, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1)
                e.Graphics.DrawEllipse(edge, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1)
            End Using
            If radio.Checked Then
                Using fill As New SolidBrush(If(radio.Enabled, Accent, Dimmed))
                    e.Graphics.FillEllipse(fill, bounds.X + bounds.Width / 4.0F, bounds.Y + bounds.Height / 4.0F, bounds.Width / 2.0F - 1, bounds.Height / 2.0F - 1)
                End Using
            End If
        End Sub

        Private Sub PaintCombo(combo As ComboBox)
            combo.FlatStyle = FlatStyle.Flat
            PaintInput(combo)
            Dim painter As New OverPainter(Sub(graphics) DrawCombo(combo, graphics), combo)
            WhenCreated(combo, Sub(handle)
                                   painter.Attach(handle)
                                   ShowTextBox(combo)
                               End Sub)
            AddHandler combo.EnabledChanged, Sub(sender, e) ShowTextBox(combo)
            For Each redraw As Action(Of EventHandler) In New Action(Of EventHandler)() {
                    Sub(handler) AddHandler combo.EnabledChanged, handler,
                    Sub(handler) AddHandler combo.SelectedIndexChanged, handler,
                    Sub(handler) AddHandler combo.TextChanged, handler,
                    Sub(handler) AddHandler combo.GotFocus, handler,
                    Sub(handler) AddHandler combo.LostFocus, handler}
                redraw(Sub(sender, e) combo.Invalidate())
            Next redraw
        End Sub

        ' The whole box is ours: Windows keeps its face white, and pale when disabled, whatever
        ' colours it is given.
        Private Sub DrawCombo(combo As ComboBox, graphics As Graphics)
            Dim bounds As New Rectangle(Point.Empty, combo.Size)
            Dim face As Color = If(combo.Enabled, InputBack, Back)
            Dim text As Color = If(combo.Enabled, InputFore, Dimmed)
            Dim arrowWidth As Integer = SystemInformation.VerticalScrollBarWidth + 2
            ' An editable box shows its text in a text box of its own while enabled.
            Dim ownText As Boolean = (combo.DropDownStyle = ComboBoxStyle.DropDownList OrElse Not combo.Enabled)
            If Not ownText Then LeaveOutTextBox(combo, graphics)
            Using fill As New SolidBrush(face)
                graphics.FillRectangle(fill, bounds)
                If ownText Then
                    TextRenderer.DrawText(graphics, combo.Text, combo.Font, New Rectangle(3, 0, bounds.Width - arrowWidth - 3, bounds.Height), text,
                                          TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
                End If
            End Using
            Dim centre As New Point(bounds.Width - arrowWidth \ 2 - 1, bounds.Height \ 2)
            Using chevron As New Pen(text, 1.4F)
                graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                graphics.DrawLines(chevron, New Point() {New Point(centre.X - 4, centre.Y - 2), New Point(centre.X, centre.Y + 2), New Point(centre.X + 4, centre.Y - 2)})
                graphics.SmoothingMode = Drawing2D.SmoothingMode.None
            End Using
            Using edge As New Pen(If(combo.Focused, Link, Border))
                graphics.DrawRectangle(edge, 0, 0, bounds.Width - 1, bounds.Height - 1)
            End Using
        End Sub

        Private Shared Sub LeaveOutTextBox(combo As ComboBox, graphics As Graphics)
            Dim child As IntPtr = GetWindow(combo.Handle, GW_CHILD)
            Dim edges As NativeRect
            If child <> IntPtr.Zero AndAlso GetWindowRect(child, edges) Then
                graphics.ExcludeClip(combo.RectangleToClient(Rectangle.FromLTRB(edges.Left, edges.Top, edges.Right, edges.Bottom)))
            End If
        End Sub

        ' The text box of an editable list paints itself white once disabled, over ours: it is hidden
        ' for that time, and the text is drawn with the rest.
        Private Shared Sub ShowTextBox(combo As ComboBox)
            If combo.DropDownStyle <> ComboBoxStyle.DropDown OrElse Not combo.IsHandleCreated Then Return
            Dim child As IntPtr = GetWindow(combo.Handle, GW_CHILD)
            If child <> IntPtr.Zero Then ShowWindow(child, If(combo.Enabled, SW_SHOWNA, SW_HIDE))
            combo.Invalidate()
        End Sub

        Private Const SW_HIDE As Integer = 0
        Private Const SW_SHOWNA As Integer = 8

        <DllImport("user32.dll")>
        Private Shared Function ShowWindow(window As IntPtr, command As Integer) As Boolean
        End Function

        Private Const GW_CHILD As Integer = 5

        <StructLayout(LayoutKind.Sequential)>
        Private Structure NativeRect
            Public Left As Integer
            Public Top As Integer
            Public Right As Integer
            Public Bottom As Integer
        End Structure

        <DllImport("user32.dll")>
        Private Shared Function GetWindow(window As IntPtr, relation As Integer) As IntPtr
        End Function

        <DllImport("user32.dll")>
        Private Shared Function GetWindowRect(window As IntPtr, ByRef edges As NativeRect) As Boolean
        End Function

        ' Draws on a control after Windows has, both on screen and into a picture of the window.
        ' Given the control it replaces, it paints the screen alone: Windows painting first and
        ' being painted over shows as flicker, each time the mouse passes.
        Private NotInheritable Class OverPainter
            Inherits NativeWindow

            Private Const WM_PAINT As Integer = &HF
            Private Const WM_ERASEBKGND As Integer = &H14
            Private Const WM_PRINT As Integer = &H317
            Private ReadOnly draw As Action(Of Graphics)
            Private ReadOnly replaced As Control

            Public Sub New(draw As Action(Of Graphics), Optional replaced As Control = Nothing)
                Me.draw = draw
                Me.replaced = replaced
            End Sub

            ' Drawn off screen first; what the drawing leaves out stays as it is on screen.
            Private Sub PaintInstead()
                Using picture As New Bitmap(Math.Max(1, replaced.Width), Math.Max(1, replaced.Height))
                    Using graphics As Graphics = Graphics.FromImage(picture)
                        draw(graphics)
                    End Using
                    Using screen As Graphics = Graphics.FromHwnd(Handle)
                        screen.DrawImageUnscaled(picture, 0, 0)
                    End Using
                End Using
            End Sub

            <DllImport("user32.dll")>
            Private Shared Function ValidateRect(window As IntPtr, area As IntPtr) As Boolean
            End Function

            Public Sub Attach(window As IntPtr)
                If Handle <> IntPtr.Zero Then ReleaseHandle()
                AssignHandle(window)
            End Sub

            Protected Overrides Sub WndProc(ByRef m As Message)
                If replaced IsNot Nothing AndAlso m.Msg = WM_ERASEBKGND Then
                    m.Result = New IntPtr(1)
                    Return
                ElseIf replaced IsNot Nothing AndAlso m.Msg = WM_PAINT Then
                    PaintInstead()
                    ValidateRect(Handle, IntPtr.Zero)
                    Return
                End If
                MyBase.WndProc(m)
                If m.Msg = WM_PAINT Then
                    Using graphics As Graphics = Graphics.FromHwnd(Handle)
                        draw(graphics)
                    End Using
                ElseIf m.Msg = WM_PRINT AndAlso m.WParam <> IntPtr.Zero Then
                    Using graphics As Graphics = Graphics.FromHdc(m.WParam)
                        draw(graphics)
                    End Using
                End If
            End Sub
        End Class

        ' A menu is no child of the window, so it is not reached from it.
        Public Sub ApplyMenu(menu As ContextMenuStrip)
            menu.RenderMode = ToolStripRenderMode.System
            menu.ShowImageMargin = False
            menu.BackColor = Raised
            menu.ForeColor = Fore
        End Sub

        ' What is written on the highlight colour.
        Public ReadOnly Property AccentText As Color
            Get
                Return If(Accent.R * 0.299 + Accent.G * 0.587 + Accent.B * 0.114 > 190, Color.Black, Color.White)
            End Get
        End Property

        ' Windows marks a selected row in its own blue whatever the skin, so rows are ours. The
        ' template list draws its own, with the same colours.
        Private Sub PaintListRows(list As ListBox)
            If list.DrawMode <> DrawMode.Normal Then Return
            list.DrawMode = DrawMode.OwnerDrawFixed
            list.ItemHeight = TextRenderer.MeasureText("Ag", list.Font).Height
            AddHandler list.FontChanged, Sub(sender, e) list.ItemHeight = TextRenderer.MeasureText("Ag", list.Font).Height
            AddHandler list.DrawItem,
                Sub(sender, e)
                    Dim selected As Boolean = (e.State And DrawItemState.Selected) <> 0
                    Using fill As New SolidBrush(If(selected, Accent, list.BackColor))
                        e.Graphics.FillRectangle(fill, e.Bounds)
                    End Using
                    If e.Index < 0 OrElse e.Index >= list.Items.Count Then Return
                    Dim colour As Color = If(Not list.Enabled, Dimmed, If(selected, AccentText, list.ForeColor))
                    TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items(e.Index)), list.Font, e.Bounds, colour,
                                          TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
                End Sub
        End Sub

        Private Sub PaintTreeSelection(tree As TreeView)
            If tree.DrawMode <> TreeViewDrawMode.Normal Then Return
            tree.DrawMode = TreeViewDrawMode.OwnerDrawText
            tree.HideSelection = False
            AddHandler tree.DrawNode,
                Sub(sender, e)
                    If e.Node Is Nothing OrElse Not e.Node.IsSelected OrElse e.Bounds.Height = 0 Then
                        e.DrawDefault = True
                        Return
                    End If
                    Dim font As Font = If(e.Node.NodeFont, tree.Font)
                    Dim area As New Rectangle(e.Bounds.Left, e.Bounds.Top, TextRenderer.MeasureText(e.Node.Text, font).Width + 2, e.Bounds.Height)
                    Using fill As New SolidBrush(Accent)
                        e.Graphics.FillRectangle(fill, Rectangle.Union(area, e.Bounds))
                    End Using
                    TextRenderer.DrawText(e.Graphics, e.Node.Text, font, area, AccentText, TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
                End Sub
        End Sub

        Private Sub PaintButton(button As ButtonBase)
            button.FlatStyle = FlatStyle.Flat
            button.UseVisualStyleBackColor = False
            button.BackColor = Raised
            button.ForeColor = Fore
            button.FlatAppearance.BorderColor = Border
            If button.Image IsNot Nothing Then button.Image = Icon(button.Image)
            AddHandler button.Paint, AddressOf DisabledIconPaint
        End Sub

        ' Windows greys a disabled icon from its colours, which leaves a light one looking usable.
        Private Sub DisabledIconPaint(sender As Object, e As PaintEventArgs)
            Dim button As ButtonBase = DirectCast(sender, ButtonBase)
            If button.Enabled OrElse button.Image Is Nothing Then Return
            Dim size As Size = button.Image.Size
            Dim area As New Rectangle((button.Width - size.Width) \ 2, (button.Height - size.Height) \ 2, size.Width, size.Height)
            Using behind As New SolidBrush(button.BackColor), faded As Image = Tinted(button.Image, Dimmed)
                e.Graphics.FillRectangle(behind, Rectangle.Inflate(area, 2, 2))
                e.Graphics.DrawImage(faded, area)
            End Using
        End Sub

        ' The icons are drawn dark, in one colour.
        Public Function Icon(image As Image) As Image
            Return If(IsDark, Tinted(image, Fore), image)
        End Function

        Private Shared Function Tinted(image As Image, colour As Color) As Image
            Dim result As New Bitmap(image)
            For x As Integer = 0 To result.Width - 1
                For y As Integer = 0 To result.Height - 1
                    result.SetPixel(x, y, Color.FromArgb(result.GetPixel(x, y).A, colour))
                Next y
            Next x
            Return result
        End Function

        ' Windows draws the strip behind the tabs and the page border in its own colours whatever
        ' the control is told, so the whole control is painted here.
        Private Sub PaintTabs(tabs As TabControl)
            Dim setStyle As MethodInfo = GetType(Control).GetMethod("SetStyle", BindingFlags.Instance Or BindingFlags.NonPublic)
            setStyle.Invoke(tabs, New Object() {ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True})
            AddHandler tabs.Paint, AddressOf TabsPaint
            AddHandler tabs.SelectedIndexChanged, Sub(sender, e) tabs.Invalidate()
            ' Tabs are added and removed as the roles are ticked.
            AddHandler tabs.ControlAdded, Sub(sender, e) tabs.Invalidate()
            AddHandler tabs.ControlRemoved, Sub(sender, e) tabs.Invalidate()
        End Sub

        Private Sub TabsPaint(sender As Object, e As PaintEventArgs)
            Dim tabs As TabControl = DirectCast(sender, TabControl)
            e.Graphics.Clear(If(tabs.Parent Is Nothing, Back, tabs.Parent.BackColor))
            If tabs.TabCount = 0 Then Return
            Dim page As Rectangle = tabs.DisplayRectangle
            page.Inflate(3, 3)
            Using fill As New SolidBrush(Back), edge As New Pen(Border)
                e.Graphics.FillRectangle(fill, page)
                e.Graphics.DrawRectangle(edge, page.X, page.Y, page.Width - 1, page.Height - 1)
                For index As Integer = 0 To tabs.TabCount - 1
                    Dim bounds As Rectangle = tabs.GetTabRect(index)
                    Dim selected As Boolean = (index = tabs.SelectedIndex)
                    Using tabFill As New SolidBrush(If(selected, Back, Raised))
                        e.Graphics.FillRectangle(tabFill, bounds)
                    End Using
                    e.Graphics.DrawRectangle(edge, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1)
                    If selected Then e.Graphics.FillRectangle(fill, bounds.X + 1, bounds.Bottom - 2, bounds.Width - 2, 4)
                    TextRenderer.DrawText(e.Graphics, tabs.TabPages(index).Text, tabs.Font, bounds, Fore,
                                          TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
                Next index
            End Using
        End Sub

        Private Sub PaintHeaders(list As ListView)
            If list.View <> System.Windows.Forms.View.Details OrElse list.HeaderStyle = ColumnHeaderStyle.None Then Return
            list.OwnerDraw = True
            AddHandler list.DrawColumnHeader, AddressOf HeaderDraw
            ' The rows are ours too: left to Windows, the one under the mouse gets black text. Under
            ' the mouse only the row is asked for, otherwise the row and then each cell, so both draw.
            AddHandler list.DrawItem,
                Sub(sender, e)
                    For column As Integer = 0 To list.Columns.Count - 1
                        DrawCell(list, e.Item, column, e.Graphics)
                    Next column
                End Sub
            AddHandler list.DrawSubItem, Sub(sender, e) DrawCell(list, e.Item, e.ColumnIndex, e.Graphics)
            GetType(Control).GetProperty("DoubleBuffered", BindingFlags.Instance Or BindingFlags.NonPublic).SetValue(list, True, Nothing)
            Dim tail As New OverPainter(Sub(graphics) DrawHeaderTail(list, graphics))
            WhenCreated(list, Sub(handle) tail.Attach(SendMessage(handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero)))
        End Sub

        Private Sub DrawCell(list As ListView, item As ListViewItem, column As Integer, graphics As Graphics)
            Dim row As Rectangle = item.Bounds
            Dim left As Integer = row.Left
            For before As Integer = 0 To column - 1
                left += list.Columns(before).Width
            Next before
            Dim area As New Rectangle(left, row.Top, list.Columns(column).Width, row.Height)
            Dim cell As ListViewItem.ListViewSubItem = If(column < item.SubItems.Count, item.SubItems(column), Nothing)
            Dim wholeRow As Boolean = (item.UseItemStyleForSubItems OrElse cell Is Nothing)
            Dim colour As Color = If(wholeRow, item.ForeColor, cell.ForeColor)
            If colour = SystemColors.GrayText Then colour = Dimmed
            If item.Selected Then colour = AccentText
            Using fill As New SolidBrush(If(item.Selected, Accent, list.BackColor)), edge As New Pen(Mix(list.BackColor, Border, 0.5))
                graphics.FillRectangle(fill, area)
                graphics.DrawLine(edge, area.Right - 1, area.Top, area.Right - 1, area.Bottom - 1)
            End Using
            If cell Is Nothing Then Return
            Dim align As TextFormatFlags = TextFormatFlags.Left
            If list.Columns(column).TextAlign = HorizontalAlignment.Right Then align = TextFormatFlags.Right
            If list.Columns(column).TextAlign = HorizontalAlignment.Center Then align = TextFormatFlags.HorizontalCenter
            TextRenderer.DrawText(graphics, cell.Text, If(wholeRow, item.Font, cell.Font), Rectangle.Inflate(area, -4, 0), colour,
                                  align Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End Sub

        Private Sub DrawHeaderTail(list As ListView, graphics As Graphics)
            Dim used As Integer = 0
            For Each column As ColumnHeader In list.Columns
                used += column.Width
            Next column
            Dim area As RectangleF = graphics.VisibleClipBounds
            If area.Right <= used Then Return
            Using fill As New SolidBrush(Raised)
                graphics.FillRectangle(fill, used, area.Top, area.Right - used, area.Height)
            End Using
        End Sub

        Private Const LVM_GETHEADER As Integer = &H101F

        <DllImport("user32.dll")>
        Private Shared Function SendMessage(handle As IntPtr, message As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
        End Function

        Private Sub HeaderDraw(sender As Object, e As DrawListViewColumnHeaderEventArgs)
            Dim list As ListView = DirectCast(sender, ListView)
            Dim bounds As Rectangle = e.Bounds
            Using fill As New SolidBrush(Raised), edge As New Pen(Border)
                e.Graphics.FillRectangle(fill, bounds)
                e.Graphics.DrawLine(edge, bounds.Right - 1, bounds.Top + 3, bounds.Right - 1, bounds.Bottom - 4)
            End Using
            Dim text As Rectangle = Rectangle.Inflate(bounds, -6, 0)
            TextRenderer.DrawText(e.Graphics, e.Header.Text, list.Font, text, Fore,
                                  TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End Sub

        Private Sub DarkScrollBars(control As Control)
            If IsDark Then WhenCreated(control, Sub(handle) SetWindowTheme(handle, "DarkMode_Explorer", Nothing))
        End Sub

        Private Shared Sub WhenCreated(control As Control, action As Action(Of IntPtr))
            If control.IsHandleCreated Then action(control.Handle)
            AddHandler control.HandleCreated, Sub(sender, e) action(control.Handle)
        End Sub

        ' Both are ignored by a Windows too old to have a dark look.
        Private Const DwmUseImmersiveDarkMode As Integer = 20

        <DllImport("dwmapi.dll")>
        Private Shared Function DwmSetWindowAttribute(handle As IntPtr, attribute As Integer, ByRef value As Integer, size As Integer) As Integer
        End Function

        <DllImport("uxtheme.dll", CharSet:=CharSet.Unicode)>
        Private Shared Function SetWindowTheme(handle As IntPtr, appName As String, idList As String) As Integer
        End Function
    End Class
End Class
