using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using DesktopTidy.Windows;

namespace DesktopTidy.UI
{
    internal sealed class WorkspaceMenu : ContextMenuStrip
    {
        internal WorkspaceMenu()
        {
            ShowImageMargin = false; ShowCheckMargin = true;
            Padding = new Padding(4); AutoClose = true;
            Opening += delegate { ApplyTheme(this, Theme.Read()); };
            Opened += delegate { ApplyRoundedCorners(this, EventArgs.Empty); };
        }
        internal static ToolStripMenuItem CreateOpacityMenu(Func<int> current, Action<int> commit)
        {
            var menu = new ToolStripMenuItem("不透明度（25%～100%）");
            var control = new OpacityControl { Size = new Size(192, 54), AccessibleName = "工作区不透明度百分比，步进1%" };
            var editor = new ToolStripControlHost(control) { AutoSize = false, Size = new Size(192, 54) };
            menu.DropDownItems.Add(editor);
            menu.DropDownItems.Add("应用不透明度", null, delegate { commit(control.Value); });
            menu.DropDownOpening += delegate
            {
                control.SetTheme(Theme.Read());
                control.Font = menu.Font;
                control.Value = current();
            };
            return menu;
        }
        private sealed class OpacityControl : Control
        {
            private const int Min = 25, Max = 100;
            private int value = 100;
            private bool dragging;
            private int hoverZone; // 0: none, 1: minus, 2: plus, 3: track
            private Theme theme = Theme.Read();
            internal int Value
            {
                get { return value; }
                set
                {
                    int next = Math.Max(Min, Math.Min(Max, value));
                    if (this.value == next) return;
                    this.value = next;
                    AccessibleDescription = next + "%";
                    Invalidate();
                }
            }
            internal OpacityControl()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                Cursor = Cursors.Default;
            }
            internal void SetTheme(Theme next) { theme = next; BackColor = next.Surface; ForeColor = next.Text; Invalidate(); }
            private Rectangle MinusBounds { get { return new Rectangle(10, 6, 24, 22); } }
            private Rectangle PlusBounds { get { return new Rectangle(Width - 34, 6, 24, 22); } }
            private Rectangle TrackBounds { get { return new Rectangle(14, 38, Math.Max(40, Width - 28), 4); } }
            private int HitZone(Point point)
            {
                if (MinusBounds.Contains(point)) return 1;
                if (PlusBounds.Contains(point)) return 2;
                if (point.Y >= 28) return 3;
                return 0;
            }
            private void UpdateFromTrack(int x)
            {
                Rectangle track = TrackBounds;
                double ratio = Math.Max(0.0, Math.Min(1.0, (x - track.Left) / (double)track.Width));
                Value = Min + (int)Math.Round(ratio * (Max - Min));
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Focus();
                int zone = HitZone(e.Location);
                if (zone == 1) Value--;
                else if (zone == 2) Value++;
                else if (zone == 3) { dragging = true; Capture = true; UpdateFromTrack(e.X); }
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (dragging) { UpdateFromTrack(e.X); return; }
                int zone = HitZone(e.Location);
                if (zone != hoverZone) { hoverZone = zone; Cursor = zone == 0 ? Cursors.Default : Cursors.Hand; Invalidate(); }
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (dragging) { dragging = false; Capture = false; Invalidate(); }
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (!dragging && hoverZone != 0) { hoverZone = 0; Cursor = Cursors.Default; Invalidate(); }
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (e.Delta != 0) Value += e.Delta > 0 ? 1 : -1;
            }
            protected override bool IsInputKey(Keys keyData)
            { return keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up || keyData == Keys.Down || base.IsInputKey(keyData); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) { Value--; e.Handled = true; }
                else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) { Value++; e.Handled = true; }
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(theme.Surface);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                DrawStepButton(g, MinusBounds, false, hoverZone == 1);
                DrawStepButton(g, PlusBounds, true, hoverZone == 2);
                Rectangle textBounds = new Rectangle(MinusBounds.Right + 4, 6, Math.Max(1, PlusBounds.Left - MinusBounds.Right - 8), 22);
                TextRenderer.DrawText(g, value + "%", Font, textBounds, theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                Rectangle track = TrackBounds;
                SurfaceDrawing.Fill(g, track, 2, theme.Stroke);
                double ratio = (value - Min) / (double)(Max - Min);
                int thumbX = track.Left + (int)Math.Round(ratio * track.Width);
                Rectangle filled = new Rectangle(track.Left, track.Top, Math.Max(4, thumbX - track.Left), track.Height);
                SurfaceDrawing.Fill(g, filled, 2, theme.Accent);
                int diameter = dragging || hoverZone == 3 ? 14 : 12;
                Rectangle thumb = new Rectangle(thumbX - diameter / 2, track.Top + track.Height / 2 - diameter / 2, diameter, diameter);
                using (var fill = new SolidBrush(theme.Accent))
                using (var ring = new Pen(theme.Surface, 1.5F))
                { g.FillEllipse(fill, thumb); g.DrawEllipse(ring, thumb); }
            }
            private void DrawStepButton(Graphics g, Rectangle bounds, bool plus, bool active)
            {
                SurfaceDrawing.Fill(g, bounds, 6, active ? theme.AccentSoft : theme.Header);
                SurfaceDrawing.Outline(g, new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1), 6, active ? theme.AccentLine : theme.Stroke);
                int cx = bounds.X + bounds.Width / 2, cy = bounds.Y + bounds.Height / 2;
                using (var pen = new Pen(active ? theme.Accent : theme.Text, 1.5F))
                {
                    g.DrawLine(pen, cx - 4, cy, cx + 4, cy);
                    if (plus) g.DrawLine(pen, cx, cy - 4, cx, cy + 4);
                }
            }
        }
        private static void ApplyRoundedCorners(object sender, EventArgs e)
        {
            var strip = sender as ToolStrip;
            if (strip == null || strip.Width < 1 || strip.Height < 1) return;
            try
            {
                int preference = 2;
                if (NativeMethods.DwmSetWindowAttribute(strip.Handle, 33, ref preference, sizeof(int)) == 0) return;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            SurfaceDrawing.Clip(strip, 12);
        }
        private static void ApplyTheme(ToolStrip strip, Theme theme)
        {
            strip.Renderer = new WorkspaceMenuRenderer(theme);
            strip.BackColor = theme.Surface; strip.ForeColor = theme.Text;
            var dropDown = strip as ToolStripDropDown;
            if (dropDown != null) { dropDown.Opened -= ApplyRoundedCorners; dropDown.Opened += ApplyRoundedCorners; }
            foreach (ToolStripItem item in strip.Items)
            {
                item.ForeColor = item.Enabled ? theme.Text : theme.Muted;
                item.Padding = item is ToolStripSeparator ? Padding.Empty : new Padding(5, 2, 5, 2);
                item.Margin = item is ToolStripSeparator ? new Padding(6, 1, 6, 1) : new Padding(2, 0, 2, 0);
                var menu = item as ToolStripMenuItem;
                if (menu != null && menu.HasDropDownItems) ApplyTheme(menu.DropDown, theme);
            }
        }
    }
    internal sealed class WorkspaceMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly Theme theme;
        internal WorkspaceMenuRenderer(Theme theme) { this.theme = theme; RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        { e.Graphics.Clear(theme.Surface); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        { SurfaceDrawing.Outline(e.Graphics, new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1), 12, theme.Stroke); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected && e.Item.Enabled)
                SurfaceDrawing.Fill(e.Graphics, new Rectangle(5, 1, e.Item.Width - 10, e.Item.Height - 2), 8,
                    SystemInformation.HighContrast ? SystemColors.Highlight : theme.AccentSoft);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected && e.Item.Enabled && SystemInformation.HighContrast ? SystemColors.HighlightText : e.Item.Enabled ? e.Item.Selected ? theme.Accent : theme.Text : theme.Muted;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.TextColor, e.TextFormat);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        { e.ArrowColor = SystemInformation.HighContrast && e.Item.Selected ? SystemColors.HighlightText : theme.Muted; base.OnRenderArrow(e); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            using (var pen = new Pen(SystemInformation.HighContrast && e.Item.Selected ? SystemColors.HighlightText : theme.Accent, 2))
                e.Graphics.DrawLines(pen, new[] { new Point(r.Left + 3, r.Top + 8), new Point(r.Left + 6, r.Top + 11), new Point(r.Left + 12, r.Top + 4) });
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        { using (var pen = new Pen(theme.Stroke)) e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2); }
    }
    // Keep the native editor for IME, selection and accessibility; draw only its surface.
    internal sealed class WorkspaceTextField : Panel
    {
        private Theme theme = Theme.Read();
        private bool hovered, invalid;
        internal TextBox Editor { get; private set; }
        internal bool Invalid { get { return invalid; } set { invalid = value; Invalidate(); } }
        internal WorkspaceTextField(string text, int maxLength, string accessibleName)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false; Height = 46;
            Editor = new TextBox { BorderStyle = BorderStyle.None, Text = text, MaxLength = maxLength,
                AccessibleName = accessibleName, TabIndex = 0 };
            Controls.Add(Editor);
            Editor.GotFocus += delegate { Invalidate(); };
            Editor.LostFocus += delegate { Invalidate(); };
            Editor.TextChanged += delegate { Invalid = false; };
            MouseEnter += delegate { hovered = true; Invalidate(); };
            MouseLeave += delegate { hovered = false; Invalidate(); };
            Editor.MouseEnter += delegate { hovered = true; Invalidate(); };
            Editor.MouseLeave += delegate { hovered = false; Invalidate(); };
            MouseDown += delegate { Editor.Focus(); };
            SetTheme(theme);
        }
        internal void SetTheme(Theme value)
        {
            theme = value; BackColor = theme.Surface;
            Editor.BackColor = theme.HighContrast ? SystemColors.Window : theme.Background;
            Editor.ForeColor = theme.Text; Invalidate();
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Editor == null) return;
            int inset = Math.Max(12, (int)Math.Round(12 * DeviceDpi / 96F));
            Editor.SetBounds(inset, Math.Max(4, (ClientSize.Height - Editor.PreferredHeight) / 2),
                Math.Max(1, ClientSize.Width - inset * 2), Editor.PreferredHeight);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int scale = Math.Max(1, (int)Math.Round(DeviceDpi / 96F));
            Rectangle bounds = new Rectangle(scale * 2, scale * 2, Width - scale * 4 - 1, Height - scale * 4 - 1);
            Color border = invalid ? (theme.HighContrast ? theme.Text : theme.Dark ? Color.FromArgb(245, 161, 151) : Color.FromArgb(169, 57, 48))
                : ContainsFocus ? theme.Accent : hovered ? theme.StrongStroke : theme.Stroke;
            int radius = theme.HighContrast ? 1 : 10 * scale;
            if (ContainsFocus && !theme.HighContrast)
                SurfaceDrawing.Fill(e.Graphics, ClientRectangle, radius + 2 * scale, theme.AccentSoft);
            SurfaceDrawing.Fill(e.Graphics, bounds, radius, Editor.BackColor);
            SurfaceDrawing.Outline(e.Graphics, bounds, radius, border);
        }
    }
    internal sealed class WorkspaceDialog : Form
    {
        private Font headingFont;
        internal WorkspaceDialog()
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = AppBrand.Icon;
            AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
        }
        internal void AddHeading(string title, string caption)
        {
            if (headingFont == null) headingFont = new Font(Font.FontFamily, 15F, FontStyle.Bold);
            Controls.Add(new Label { Text = title, Font = headingFont, Left = 24, Top = 22, Width = ClientSize.Width - 48, Height = 34 });
            Controls.Add(new Label { Text = caption, Tag = "muted", Left = 24, Top = 62, Width = ClientSize.Width - 48, Height = 26 });
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && headingFont != null) { headingFont.Dispose(); headingFont = null; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int inset = Math.Max(1, (int)Math.Round(24 * DeviceDpi / 96F));
            int footer = ClientSize.Height - (int)Math.Round(68 * DeviceDpi / 96F);
            using (var pen = new Pen(Theme.Read().Stroke)) e.Graphics.DrawLine(pen, inset, footer, ClientSize.Width - inset, footer);
        }
        internal void ApplyTheme()
        {
            Theme theme = Theme.Read(); theme.Apply(this); BackColor = theme.Surface; ForeColor = theme.Text;
            PaintChildren(this, theme);
        }
        private static void PaintChildren(Control parent, Theme theme)
        {
            foreach (Control control in parent.Controls)
            {
                var field = control as WorkspaceTextField;
                if (field != null) { field.SetTheme(theme); continue; }
                var toggle = control as WorkspaceToggle;
                if (toggle != null) { toggle.SetTheme(theme); continue; }
                control.BackColor = theme.Surface;
                control.ForeColor = (control.Tag as string) == "muted" ? theme.Muted : theme.Text;
                var button = control as RoundedButton;
                if (button != null) button.SetTheme(theme);
                PaintChildren(control, theme);
            }
        }
        internal static bool Confirm(string title, string message, string action, Font font)
        { return Confirm(null, title, message, action, font); }
        internal static bool Confirm(IWin32Window owner, string title, string message, string action, Font font)
        {
            using (var dialog = new WorkspaceDialog { Text = title, AccessibleName = title, Font = font, ClientSize = new Size(460, 250) })
            using (var headingFont = new Font(font.FontFamily, 14F, FontStyle.Bold))
            {
                var heading = new Label { Text = title, Font = headingFont, Left = 24, Top = 22, Width = 412, Height = 36 };
                var body = new Label { Text = message, Tag = "muted", Left = 24, Top = 68, Width = 412, Height = 100 };
                var cancel = new RoundedButton { Text = "取消", Secondary = true, Left = 232, Top = 200, Width = 96, Height = 36, DialogResult = DialogResult.Cancel };
                var accept = new RoundedButton { Text = action, Left = 340, Top = 200, Width = 96, Height = 36, DialogResult = DialogResult.OK };
                dialog.Controls.AddRange(new Control[] { heading, body, cancel, accept });
                // Enter defaults to cancel; destructive changes always require an explicit choice.
                dialog.AcceptButton = cancel; dialog.CancelButton = cancel;
                dialog.Shown += delegate { cancel.Focus(); };
                dialog.ApplyTheme();
                return (owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == DialogResult.OK;
            }
        }
        internal static void Notice(IWin32Window owner, string title, string message, Font font)
        {
            using (var dialog = new WorkspaceDialog { Text = title, AccessibleName = title, Font = font, ClientSize = new Size(460, 250) })
            using (var headingFont = new Font(font.FontFamily, 14F, FontStyle.Bold))
            {
                var heading = new Label { Text = title, Font = headingFont, Left = 24, Top = 22, Width = 412, Height = 36 };
                var body = new Label { Text = message, Tag = "muted", Left = 24, Top = 68, Width = 412, Height = 100 };
                var ok = new RoundedButton { Text = "知道了", Left = 336, Top = 200, Width = 100, Height = 36, DialogResult = DialogResult.OK };
                dialog.Controls.AddRange(new Control[] { heading, body, ok });
                dialog.AcceptButton = ok; dialog.CancelButton = ok;
                dialog.ApplyTheme();
                if (owner == null) dialog.ShowDialog(); else dialog.ShowDialog(owner);
            }
        }
        internal static DialogResult Choose(IWin32Window owner, string title, string message, string yesText, string noText, string cancelText, Font font)
        {
            using (var dialog = new WorkspaceDialog { Text = title, AccessibleName = title, Font = font, ClientSize = new Size(520, 260) })
            using (var headingFont = new Font(font.FontFamily, 14F, FontStyle.Bold))
            {
                var heading = new Label { Text = title, Font = headingFont, Left = 24, Top = 22, Width = 472, Height = 36 };
                var body = new Label { Text = message, Tag = "muted", Left = 24, Top = 68, Width = 472, Height = 110 };
                int saveW = Math.Max(90, TextRenderer.MeasureText(yesText, font).Width + 28);
                int discardW = Math.Max(90, TextRenderer.MeasureText(noText, font).Width + 28);
                int cancelW = Math.Max(84, TextRenderer.MeasureText(cancelText, font).Width + 28);
                int right = dialog.ClientSize.Width - 24;
                var save = new RoundedButton { Text = yesText, Left = right - saveW, Top = 210, Width = saveW, Height = 36, DialogResult = DialogResult.Yes };
                var discard = new RoundedButton { Text = noText, Secondary = true, Left = save.Left - 10 - discardW, Top = 210, Width = discardW, Height = 36, DialogResult = DialogResult.No };
                var cancel = new RoundedButton { Text = cancelText, Secondary = true, Left = discard.Left - 10 - cancelW, Top = 210, Width = cancelW, Height = 36, DialogResult = DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[] { heading, body, cancel, discard, save });
                dialog.AcceptButton = save; dialog.CancelButton = cancel;
                dialog.ApplyTheme();
                return owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
            }
        }
    }

    internal sealed class WorkspaceToggle : Control
    {
        private bool isChecked;
        private bool hovered;
        private Theme theme = Theme.Read();
        internal bool Checked
        {
            get { return isChecked; }
            set { if (isChecked == value) return; isChecked = value; AccessibleDefaultActionDescription = value ? "已开启" : "未开启"; Invalidate(); }
        }
        internal WorkspaceToggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand; Height = 34; AccessibleRole = AccessibleRole.CheckButton;
        }
        internal void SetTheme(Theme value) { theme = value; BackColor = theme.Surface; ForeColor = theme.Text; Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Focus(); Checked = !Checked; } }
        protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Space || base.IsInputKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int trackW = 38, trackH = 22, knobSize = 14;
            Rectangle track = new Rectangle(2, (Height - trackH) / 2, trackW, trackH);
            Color fill = isChecked ? theme.Accent : theme.Header;
            Color border = isChecked ? theme.Accent : hovered || Focused ? theme.AccentLine : theme.Stroke;
            SurfaceDrawing.Fill(g, track, trackH / 2, fill);
            SurfaceDrawing.Outline(g, track, trackH / 2, border);
            int knobX = isChecked ? track.Right - knobSize - 4 : track.Left + 4;
            Rectangle knob = new Rectangle(knobX, track.Top + (trackH - knobSize) / 2, knobSize, knobSize);
            using (var brush = new SolidBrush(isChecked ? theme.AccentText : theme.Muted)) g.FillEllipse(brush, knob);
            Rectangle textBounds = new Rectangle(track.Right + 10, 0, Math.Max(1, Width - track.Right - 10), Height);
            TextRenderer.DrawText(g, Text, Font, textBounds, theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) SurfaceDrawing.Outline(g, new Rectangle(0, 1, Width - 1, Height - 2), 6, theme.AccentLine);
        }
    }
}
