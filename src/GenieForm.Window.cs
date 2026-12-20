using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace TileMosaic
{
    public sealed partial class GenieForm
    {
        readonly Timer zoomTimer = new Timer { Interval = 1400 };
        readonly Timer statusTimer = new Timer { Interval = 5500 };
        Label zoomLabel;
        bool refitting;

        static string WindowFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TileMosaic", "window.txt"); }
        }

        void SetupWindow()
        {
            zoomTimer.Tick += delegate { zoomTimer.Stop(); zoomLabel.Text = ""; };
            statusTimer.Tick += delegate { SetStatus(""); };
            ApplyPalette();
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += PreferenceChanged;
            RestoreWindow();
            FormClosed += delegate { RememberWindow(); };
            workspace.SizeChanged += delegate {
                if (!canvas.Fit || refitting || WindowState == FormWindowState.Minimized) return;
                refitting = true;
                try { canvas.RefreshLayout(); }
                finally { refitting = false; }
            };
        }

        void ToggleFit()
        {
            canvas.CancelGesture();
            canvas.Fit = !canvas.Fit;
            workspace.AutoScrollPosition = Point.Empty;
            canvas.RefreshLayout();
        }

        void ShowZoom()
        {
            zoomTimer.Stop();
            zoomLabel.Text = settings.Zoom.ToString("P0");
            zoomTimer.Start();
        }

        void PreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs args)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(delegate {
                if (IsDisposed || Disposing) return;
                bool dark = EditorTheme.Dark;
                EditorTheme.LoadPalette();
                if (dark != EditorTheme.Dark) ApplyPalette();
            }));
        }

        void ApplyPalette()
        {
            EditorTheme.Apply(this);
            workspace.BackColor = EditorTheme.Workspace;
            list.Parent.BackColor = EditorTheme.Line;
            interval.Parent.BackColor = EditorTheme.EmptyTile;
            customMinutes.Parent.BackColor = EditorTheme.EmptyTile;
            status.BackColor = EditorTheme.Selection;
            status.ForeColor = EditorTheme.Ink;
            foreach (Control item in zoomLabel.Parent.Controls)
                if (item.Text == "TileGenie") item.ForeColor = EditorTheme.Ink;
            menu.Renderer = new ToolStripProfessionalRenderer(new MenuPalette());
            foreach (ToolStripItem item in menu.Items)
            {
                item.ForeColor = EditorTheme.Ink;
                var nested = item as ToolStripMenuItem;
                if (nested == null || !nested.HasDropDownItems) continue;
                nested.DropDown.Renderer = menu.Renderer;
                foreach (ToolStripItem entry in nested.DropDownItems) entry.ForeColor = EditorTheme.Ink;
            }
            canvas.RefreshLayout();
            Invalidate(true);
        }

        internal sealed class MenuPalette : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return EditorTheme.Surface; } }
            public override Color MenuItemSelected { get { return EditorTheme.Selection; } }
            public override Color MenuItemBorder { get { return EditorTheme.Line; } }
            public override Color ImageMarginGradientBegin { get { return EditorTheme.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return EditorTheme.Surface; } }
            public override Color ImageMarginGradientEnd { get { return EditorTheme.Surface; } }
        }

        void RestoreWindow()
        {
            try
            {
                if (!File.Exists(WindowFile)) return;
                var data = File.ReadAllLines(WindowFile);
                if (data.Length != 6) return;
                int x, y, width, height;
                if (!int.TryParse(data[0], out x) || !int.TryParse(data[1], out y) ||
                    !int.TryParse(data[2], out width) || !int.TryParse(data[3], out height)) return;
                if (data[4] == "free") canvas.SetFreeMode(true);
                if (width < MinimumSize.Width || height < MinimumSize.Height) return;
                var area = Screen.FromPoint(new Point(x, y)).WorkingArea;
                width = Math.Min(area.Width, width);
                height = Math.Min(area.Height, height);
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(Math.Max(area.Left, Math.Min(x, area.Right - width)),
                    Math.Max(area.Top, Math.Min(y, area.Bottom - height)), width, height);
                if (data[5] == "max") WindowState = FormWindowState.Maximized;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void RememberWindow()
        {
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(WindowFile));
                File.WriteAllLines(WindowFile, new[] { bounds.X.ToString(), bounds.Y.ToString(),
                    bounds.Width.ToString(), bounds.Height.ToString(), settings.FreeLayout == null ? "grid" : "free",
                    WindowState == FormWindowState.Maximized ? "max" : "normal" });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
