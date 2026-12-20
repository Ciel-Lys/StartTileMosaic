using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TileMosaic
{
    internal static class EditorTheme
    {
        internal static bool Dark { get; private set; }
        static EditorTheme() { LoadPalette(); }
        public static Color Surface { get; private set; }
        public static Color Workspace { get; private set; }
        public static Color EmptyTile { get; private set; }
        public static Color Line { get; private set; }
        public static Color Ink { get; private set; }
        public static Color Muted { get; private set; }
        public static Color Accent { get; private set; }
        public static Color AccentHover { get; private set; }
        public static Color Selection { get; private set; }
        public static Color SelectionOutline { get; private set; }

        internal static void LoadPalette()
        {
            try
            {
                object light = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                Dark = object.Equals(light, 0);
            }
            catch (System.Security.SecurityException) { Dark = false; }
            catch (UnauthorizedAccessException) { Dark = false; }
            SetPalette(Dark);
        }

        internal static void SetPalette(bool dark)
        {
            Dark = dark;
            Surface = Dark ? Color.FromArgb(30, 35, 46) : Color.White;
            Workspace = Dark ? Color.FromArgb(20, 24, 34) : Color.FromArgb(233, 239, 249);
            EmptyTile = Dark ? Color.FromArgb(39, 46, 60) : Color.FromArgb(242, 246, 252);
            Line = Dark ? Color.FromArgb(68, 81, 103) : Color.FromArgb(205, 215, 231);
            Ink = Dark ? Color.FromArgb(234, 240, 253) : Color.FromArgb(23, 38, 64);
            Muted = Dark ? Color.FromArgb(180, 195, 218) : Color.FromArgb(78, 95, 120);
            Accent = Dark ? Color.FromArgb(48, 90, 192) : Color.FromArgb(40, 85, 201);
            AccentHover = Dark ? Color.FromArgb(61, 107, 217) : Color.FromArgb(29, 66, 166);
            Selection = Dark ? Color.FromArgb(48, 67, 103) : Color.FromArgb(222, 232, 255);
            SelectionOutline = Dark ? Color.FromArgb(125, 174, 255) : Color.FromArgb(91, 125, 221);
        }

        internal static void Apply(Control control)
        {
            var text = control is TextBoxBase || control is NumericUpDown || control is ComboBox || control is ListBox;
            control.ForeColor = control is Label ? Muted : Ink;
            if (control is GenieCanvas) control.BackColor = Workspace;
            else if (text || control is FieldFrame) control.BackColor = EmptyTile;
            else if (!(control is Label)) control.BackColor = Surface;
            if (control is GenieCanvas) return;
            foreach (Control child in control.Controls) Apply(child);
        }

        public static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class FieldFrame : Panel
    {
        bool hovered;
        public FieldFrame()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = EditorTheme.EmptyTile;
            Padding = new Padding(6, 4, 6, 4);
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            e.Control.Enter += delegate { Invalidate(); };
            e.Control.Leave += delegate { Invalidate(); };
            e.Control.MouseEnter += delegate { hovered = true; Invalidate(); };
            e.Control.MouseLeave += delegate { hovered = false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 6 || Height < 6) return;
            e.Graphics.Clear(EditorTheme.Surface);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = EditorTheme.RoundedRectangle(new RectangleF(1, 1, Width - 3, Height - 3),
                Math.Min(8 * e.Graphics.DpiX / 96, Height / 2 - 2)))
            using (var fill = new SolidBrush(BackColor))
            using (var outline = new Pen(ContainsFocus || hovered ? EditorTheme.SelectionOutline : EditorTheme.Line,
                ContainsFocus ? 2 : 1))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(outline, path);
            }
        }
    }

    internal sealed class EditorButton : Button
    {
        public bool Primary { get; set; }
        public bool MenuIcon { get; set; }
        bool hovered, pressed;

        public EditorButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); pressed = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent == null ? EditorTheme.Surface : Parent.BackColor);
            if (Width < 5 || Height < 5) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float unit = g.DpiX / 96f;
            Color fill = EditorTheme.Surface, ink = EditorTheme.Ink, outline = EditorTheme.Line;
            if (!Enabled)
            {
                fill = EditorTheme.EmptyTile;
                ink = EditorTheme.Muted;
            }
            else if (Primary)
            {
                fill = hovered || pressed ? EditorTheme.AccentHover : EditorTheme.Accent;
                ink = Color.White;
                outline = fill;
            }
            else if (pressed) fill = EditorTheme.Selection;
            else if (hovered) fill = EditorTheme.EmptyTile;

            var bounds = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var path = EditorTheme.RoundedRectangle(bounds, 8 * unit))
            using (var brush = new SolidBrush(fill))
            using (var border = new Pen(Focused ? EditorTheme.Accent : outline, Focused ? 2 : 1))
            {
                g.FillPath(brush, path);
                g.DrawPath(border, path);
            }

            if (MenuIcon)
            {
                using (var pen = new Pen(ink, 1.6f * unit) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    for (int line = -1; line <= 1; line++)
                        g.DrawLine(pen, Width / 2f - 7 * unit, Height / 2f + line * 5 * unit,
                            Width / 2f + 7 * unit, Height / 2f + line * 5 * unit);
            }
            else
            {
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }
    }
}
