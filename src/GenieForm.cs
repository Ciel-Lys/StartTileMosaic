using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TileMosaic
{
    public sealed partial class GenieForm : Form
    {
        sealed class CanvasViewport : Panel
        {
            const int MouseWheelMessage = 0x020A;
            const int ControlKey = 0x0008;
            public GenieCanvas Canvas;

            protected override void WndProc(ref Message message)
            {
                long wheel = message.WParam.ToInt64();
                if (message.Msg == MouseWheelMessage && (wheel & ControlKey) != 0)
                {
                    // Consume the original wheel message before AutoScroll handles it.
                    int delta = unchecked((short)(wheel >> 16));
                    if (delta != 0 && Canvas != null && Canvas.Picture != null && Canvas.Settings.TileCount > 0)
                        Canvas.ZoomBy(delta > 0 ? .1f : -.1f, Canvas.PointToClient(MousePosition));
                    message.Result = IntPtr.Zero;
                    return;
                }
                base.WndProc(ref message);
            }
        }

        readonly string root;
        Project settings = new Project { Rows = 2, Columns = 2, ColumnWidths = new[] { 310, 150 } };
        readonly List<Photo> photos = new List<Photo>();
        GenieCanvas canvas;
        Panel workspace, sidebar, photoActions;
        ListBox list;
        TextBox bindingValue;
        ComboBox interval;
        Label status;
        ContextMenuStrip menu;
        readonly List<Action> languageBindings = new List<Action>();
        readonly ToolTip bindingTips = new ToolTip();
        readonly Icon applicationIcon;
        Label bindingLabel;
        EditorButton websiteButton, fileButton, clearBindingButton, globalBindingButton;
        bool updatingBinding;
        Panel intervalRow;
        NumericUpDown customMinutes;
        static readonly KeyValuePair<int, string>[] rotationIntervals = {
            new KeyValuePair<int, string>(5, "5 分钟"),
            new KeyValuePair<int, string>(10, "10 分钟"),
            new KeyValuePair<int, string>(15, "15 分钟"),
            new KeyValuePair<int, string>(30, "30 分钟"),
            new KeyValuePair<int, string>(60, "1 小时"),
            new KeyValuePair<int, string>(180, "3 小时"),
            new KeyValuePair<int, string>(360, "6 小时"),
            new KeyValuePair<int, string>(720, "12 小时"),
            new KeyValuePair<int, string>(1440, "24 小时")
        };
        string statusKey = "";
        object[] statusArgs = new object[0];
        Button pin;
        bool busy, binding;
        int selected = -1;

        public GenieForm(string library,string initial)
        {
            root = library;
            Text = "TileGenie";
            using (var resource = typeof(GenieForm).Assembly.GetManifestResourceStream("TileMosaic.TileGenie.ico"))
            {
                if (resource != null)
                {
                    applicationIcon = new Icon(resource);
                    Icon = applicationIcon;
                }
            }
            Font = new Font("Segoe UI", 10);
            BackColor = EditorTheme.Surface;
            ForeColor = EditorTheme.Ink;
            ClientSize = new Size(980, 660);
            MinimumSize = new Size(640, 490);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            Build();
            BindEditorControls(this);
            ApplyLanguage();
            SetupWindow();
            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e) {
                if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object sender, DragEventArgs e) {
                if (!busy) AddFiles(e.Data.GetData(DataFormats.FileDrop) as string[]);
            };
            if (!string.IsNullOrEmpty(initial)) Shown += delegate { AddFiles(new[] { initial }); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (!busy) return;
                e.Cancel = true;
                SetStatus("正在固定磁贴，请等待完成后再关闭。");
            };
        }

        Label Label(Control parent, string text, int x, int y, int width, int height)
        {
            var label = new Label { Text = text, Bounds = new Rectangle(x, y, width, height),
                ForeColor = EditorTheme.Muted };
            parent.Controls.Add(label);
            return label;
        }

        EditorButton Button(Control parent, string text, int x, int y, int width, EventHandler handler)
        {
            var button = new EditorButton { Text = text, Bounds = new Rectangle(x, y, width, 36),
                Cursor = Cursors.Hand };
            button.Click += handler;
            parent.Controls.Add(button);
            return button;
        }
        void Build()
        {
            var header = new Panel { Width = ClientSize.Width, Dock = DockStyle.Top, Height = 76 };
            header.Paint += delegate(object sender, PaintEventArgs e) {
                using (var pen = new Pen(EditorTheme.Line))
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            Controls.Add(header);
            var menuButton = Button(header, "", 24, 20, 38, delegate(object sender, EventArgs e) {
                var button = (Button)sender;
                menu.Show(button, new Point(0, button.Height));
            });
            menuButton.AccessibleName = "菜单";
            menuButton.MenuIcon = true;
            var title = Label(header, "TileGenie", 76, 10, 320, 54);
            title.Font = new Font("Segoe UI Semibold", 27);
            title.ForeColor = EditorTheme.Ink;
            title.TextAlign = ContentAlignment.MiddleLeft;
            zoomLabel = Label(header, "", header.Width - 120, 22, 95, 30);
            zoomLabel.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            zoomLabel.TextAlign = ContentAlignment.MiddleRight;
            status = new Label { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(24, 0, 24, 0),
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = EditorTheme.Ink, BackColor = EditorTheme.Selection,
                Visible = false };
            status.TextChanged += delegate { status.Visible = status.Text.Length > 0; };
            Controls.Add(status);
            var body = new Panel { Dock = DockStyle.Fill };
            Controls.Add(body);
            body.BringToFront();
            sidebar = new Panel { Dock = DockStyle.Left, Width = 260, AutoScroll = true, BackColor = EditorTheme.Surface };
            body.Controls.Add(sidebar);
            Button(sidebar, "添加图片…", 24, 22, 212, delegate { Choose(); });
            var pinButton = Button(sidebar, "固定磁贴", 24, 66, 212, async delegate { await PinNew(); });
            pinButton.Primary = true;
            pin = pinButton;
            pin.Enabled = false;
            Button(sidebar, "帮助", 24, 110, 212, delegate {
                MessageBox.Show(this, UiText.Get("拖动图片调整裁剪，Ctrl + 滚轮围绕鼠标缩放，双击复位。Ctrl + 0 切换适应窗口。")
                    + Environment.NewLine + UiText.Get("行列布局中，列按钮位于画布上方，行按钮位于左侧。点击「大磁贴」可切换整个画布。")
                    + Environment.NewLine + UiText.Get("自由组合中，长按后拖动，蓝色可放置，红色表示冲突。Esc 取消，右键单击删除。选中后可改尺寸。")
                    + Environment.NewLine + UiText.Get("拖动缩略图调整顺序。预览每两秒切换，不改变实际轮换间隔。Ctrl + Z 撤销，Ctrl + Y 重做。")
                    + Environment.NewLine + UiText.Get("输入网址后按回车确认，或将文件拖入绑定框。全局更改会覆盖单块绑定，清除单块绑定则沿用全局。"), UiText.Get("操作帮助"));
            });
            BuildBindingEditor();
            Label(sidebar, "图片轮换", 24, 310, 204, 22);
            BuildIntervalRow();
            var photoPanel = new Panel { Left = 24, Top = 414, Width = 212, Height = 150,
                BackColor = EditorTheme.Line, Padding = new Padding(1) };
            sidebar.Controls.Add(photoPanel);
            Action sizePhotos = delegate {
                int y = photoPanel.Top - sidebar.AutoScrollPosition.Y;
                int margin = photoPanel.Left - sidebar.AutoScrollPosition.X;
                photoPanel.Height = Math.Max(margin * 5, sidebar.Height - y - margin);
            };
            sidebar.SizeChanged += delegate { sizePhotos(); };
            list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 52, BackColor = EditorTheme.EmptyTile, ForeColor = EditorTheme.Ink,
                AccessibleName = "轮换图片列表" };
            photoPanel.Controls.Add(list);
            list.DrawItem += DrawPhoto;
            list.SelectedIndexChanged += delegate { SelectPhoto(list.SelectedIndex); };
            photoActions = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = EditorTheme.Surface, Visible = false };
            photoPanel.Controls.Add(photoActions);
            list.BringToFront();
            Button(photoActions, "移除", 5, 5, 88, delegate { RemovePhoto(); });
            Button(photoActions, "↑", 98, 5, 46, delegate { MovePhoto(-1); }).AccessibleName = "上移图片";
            Button(photoActions, "↓", 149, 5, 46, delegate { MovePhoto(1); }).AccessibleName = "下移图片";
            BuildPhotoActions();
            canvas = new GenieCanvas { Settings = settings, Font = Font };
            workspace = new CanvasViewport { Canvas = canvas, Dock = DockStyle.Fill, AutoScroll = true, BackColor = EditorTheme.Workspace };
            body.Controls.Add(workspace);
            workspace.BringToFront();
            workspace.Controls.Add(canvas);
            workspace.MouseClick += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left && CommitWebsite()) canvas.SelectTile(null);
            };
            canvas.BeforeEdit += SaveHistory;
            canvas.CommitDraft = CommitWebsite;
            canvas.ResetRequested += ResetCrop;
            canvas.Zoomed += ShowZoom;
            canvas.Changed += SaveCrop;
            list.MouseDown += delegate { StopPreview(); };
            canvas.MouseDown += delegate { StopPreview(); };
            canvas.SelectionChanged += RefreshBindingEditor;
            canvas.LayoutChanged += UpdatePinAvailability;
            canvas.RefreshLayout();
            Shown += delegate {
                list.ItemHeight = (int)Math.Round(52 * DeviceDpi / 96f);
                sizePhotos();
                canvas.RefreshLayout();
            };
            BuildMenu();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!busy && canvas != null)
            {
                if (keyData == Keys.Escape)
                {
                    if (canvas.CancelGesture()) return true;
                    if (bindingDraft) { RefreshBindingEditor(); SetStatus(""); return true; }
                    if (previewTimer.Enabled) { StopPreview(); return true; }
                    if (canvas.SelectedTile.HasValue) { canvas.SelectTile(null); return true; }
                }
                if ((keyData == (Keys.Control | Keys.Z) || keyData == (Keys.Control | Keys.Y))
                    && !customMinutes.ContainsFocus && !bindingDraft)
                {
                    RestoreEdit(keyData == (Keys.Control | Keys.Y));
                    return true;
                }
                if (keyData == (Keys.Control | Keys.D0))
                {
                    ToggleFit();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void BuildIntervalRow()
        {
            intervalRow = new FieldFrame { Bounds = new Rectangle(24, 332, 212, 34), Enabled = false };
            interval = new ComboBox { Dock = DockStyle.Top, FlatStyle = FlatStyle.Flat,
                ForeColor = EditorTheme.Ink, BackColor = EditorTheme.EmptyTile,
                DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "图片轮换间隔",
                DrawMode = DrawMode.OwnerDrawFixed };
            interval.DrawItem += delegate(object sender, DrawItemEventArgs e) {
                if (e.Index < 0 || e.Index >= interval.Items.Count) return;
                bool highlight = (e.State & (DrawItemState.Selected | DrawItemState.ComboBoxEdit)) == DrawItemState.Selected;
                using (var brush = new SolidBrush(highlight ? EditorTheme.Selection : EditorTheme.EmptyTile))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                TextRenderer.DrawText(e.Graphics, interval.Items[e.Index].ToString(), interval.Font,
                    e.Bounds, interval.Enabled ? EditorTheme.Ink : EditorTheme.Muted,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
            };
            // The right panel reserves space only while the custom option is selected.
            var custom = new Panel { Dock = DockStyle.Right, Width = 100, Visible = false };
            customMinutes = new NumericUpDown {
                Bounds = new Rectangle(6, 2, 58, 24), BorderStyle = BorderStyle.None,
                Minimum = Project.MinimumCycleMinutes, Maximum = Project.MaximumCycleMinutes,
                Value = settings.CycleMinutes, AccessibleName = "自定义轮换间隔（分钟）",
                ForeColor = EditorTheme.Ink, BackColor = EditorTheme.EmptyTile
            };
            custom.Controls.Add(customMinutes);
            Label(custom, "分钟", 65, 3, 35, 24);
            intervalRow.Controls.Add(interval);
            intervalRow.Controls.Add(custom);
            interval.BringToFront();
            intervalRow.SizeChanged += delegate { interval.DropDownWidth = intervalRow.ClientSize.Width; };
            interval.DropDownWidth = intervalRow.ClientSize.Width;

            interval.Items.AddRange(rotationIntervals.Select(option => UiText.Get(option.Value)).ToArray());
            interval.Items.Add(UiText.Get("自定义"));
            interval.SelectedIndexChanged += delegate { custom.Visible = interval.SelectedIndex == rotationIntervals.Length; };
            interval.SelectedIndex = Array.FindIndex(rotationIntervals, option => option.Key == settings.CycleMinutes);
            sidebar.Controls.Add(intervalRow);
        }

        int SelectedCycleMinutes
        {
            get { return interval.SelectedIndex == rotationIntervals.Length
                ? (int)Math.Round(customMinutes.Value, MidpointRounding.AwayFromZero)
                : rotationIntervals[interval.SelectedIndex].Key; }
        }

        void DrawPhoto(object sender, DrawItemEventArgs e)
        {
            bool selectedRow = (e.State & DrawItemState.Selected) != 0;
            var background = selectedRow ? EditorTheme.Selection : EditorTheme.EmptyTile;
            using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Index < 0 || e.Index >= photos.Count) return;
            var photo = photos[e.Index];
            int inset = Math.Max(4, e.Bounds.Height / 7);
            int h = e.Bounds.Height - inset * 2;
            int w = h * 3 / 2;
            var imageBounds = new Rectangle(e.Bounds.X + inset, e.Bounds.Y + inset, w, h);
            var thumb = photo.Thumbnail;
            float ratio = Math.Min((float)w / thumb.Width, (float)h / thumb.Height);
            var size = new Size(Math.Max(1, (int)(thumb.Width * ratio)), Math.Max(1, (int)(thumb.Height * ratio)));
            e.Graphics.DrawImage(thumb, new Rectangle(imageBounds.X + (w - size.Width) / 2,
                imageBounds.Y + (h - size.Height) / 2, size.Width, size.Height));
            var textBounds = Rectangle.FromLTRB(imageBounds.Right + inset, e.Bounds.Top, e.Bounds.Right - inset, e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, photo.Crop.Name, Font, textBounds, EditorTheme.Ink,
                TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if ((e.State & DrawItemState.Focus) != 0)
                ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, EditorTheme.Accent, background);
        }

        void BuildMenu()
        {
            menu = new ContextMenuStrip { Font = Font };
            var undoItem = menu.Items.Add("撤销", null, delegate { RestoreEdit(false); });
            var redoItem = menu.Items.Add("重做", null, delegate { RestoreEdit(true); });
            ((ToolStripMenuItem)undoItem).ShortcutKeyDisplayString = "Ctrl+Z";
            ((ToolStripMenuItem)redoItem).ShortcutKeyDisplayString = "Ctrl+Y";
            var fitItem = (ToolStripMenuItem)menu.Items.Add("适应窗口", null, delegate { ToggleFit(); });
            fitItem.ShortcutKeyDisplayString = "Ctrl+0";
            menu.Items.Add("画布选项…", null, delegate { ShowOptions(); });
            menu.Items.Add(new ToolStripSeparator());
            var zoomIn = menu.Items.Add("放大图片", null, delegate { canvas.ZoomBy(.1f); });
            var zoomOut = menu.Items.Add("缩小图片", null, delegate { canvas.ZoomBy(-.1f); });
            var reset = menu.Items.Add("复位裁剪", null, delegate { ResetCrop(); });
            var rotate = menu.Items.Add("顺时针旋转", null, delegate {
                SaveHistory();
                photos[selected].RotateTo((photos[selected].Turns + 1) % 4);
                SelectPhoto(selected);
                ResetCropValues();
                list.Invalidate();
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("关于 TileGenie", null, delegate {
                MessageBox.Show(this, "TileGenie   " + Application.ProductVersion + Environment.NewLine +
                    "StartTileMosaic  ·  MIT" + Environment.NewLine + "github.com/Ciel-Lys/StartTileMosaic",
                    UiText.Get("关于 TileGenie"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            menu.Items.Add("GitHub 项目", null, delegate {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "https://github.com/Ciel-Lys/StartTileMosaic") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception ex) { SetStatus("{0}", ex.Message); }
            });
            foreach (ToolStripItem item in menu.Items)
            {
                var label = item.Text;
                if (!(item is ToolStripSeparator))
                    languageBindings.Add(delegate { item.Text = UiText.Get(label); });
            }
            menu.Items.Add(new ToolStripSeparator());
            var language = new ToolStripMenuItem("语言 / Language");
            var chinese = language.DropDownItems.Add("简体中文", null, delegate { SelectLanguage(false); }) as ToolStripMenuItem;
            var english = language.DropDownItems.Add("English", null, delegate { SelectLanguage(true); }) as ToolStripMenuItem;
            menu.Items.Add(language);
            languageBindings.Add(delegate { chinese.Checked = !UiText.English; english.Checked = UiText.English; });
            menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                e.Cancel = busy;
                undoItem.Enabled = undo.Count > 0;
                redoItem.Enabled = redo.Count > 0;
                fitItem.Checked = canvas.Fit;
                rotate.Enabled = reset.Enabled = zoomIn.Enabled = zoomOut.Enabled = selected >= 0;
            };
        }

        void BindEditorControls(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                if (control == canvas) continue;
                string label = control.Text;
                if (control != status && (control is Button || control is Label || control is CheckBox))
                    languageBindings.Add(delegate { control.Text = UiText.Get(label); });
                string accessible = control.AccessibleName;
                if (!string.IsNullOrEmpty(accessible))
                    languageBindings.Add(delegate { control.AccessibleName = UiText.Get(accessible); });
                BindEditorControls(control);
            }
        }

        void ApplyLanguage()
        {
            StopPreview();
            foreach (var update in languageBindings) update();
            int index = interval.SelectedIndex;
            interval.BeginUpdate();
            try
            {
                for (int i = 0; i < rotationIntervals.Length; i++)
                    interval.Items[i] = UiText.Get(rotationIntervals[i].Value);
                interval.Items[rotationIntervals.Length] = UiText.Get("自定义");
                interval.SelectedIndex = index;
            }
            finally { interval.EndUpdate(); }
            canvas.RefreshLayout();
            RefreshBindingEditor();
            status.Text = UiText.Format(statusKey, statusArgs);
        }

        void SelectLanguage(bool english)
        {
            if (UiText.English == english) return;
            try { UiText.Select(english); }
            catch (IOException ex) { MessageBox.Show(this, ex.Message, UiText.Get("无法保存语言偏好。")); }
            catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, UiText.Get("无法保存语言偏好。")); }
            ApplyLanguage();
        }

        void SetStatus(string key, params object[] args)
        {
            statusTimer.Stop();
            statusKey = key;
            statusArgs = args;
            status.Text = UiText.Format(key, args);
        }

        void ResetCrop()
        {
            if (selected < 0) return;
            SaveHistory();
            ResetCropValues();
        }

        void ResetCropValues()
        {
            settings.Zoom = 1;
            settings.PanX = settings.PanY = .5f;
            SaveCrop();
            canvas.Invalidate();
        }

        void ShowOptions()
        {
            using (var dialog = new Form { Text = UiText.Get("画布选项"), Font = Font, ClientSize = new Size(280, 182),
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false })
            {
                var numbers = new CheckBox { Text = UiText.Get("预览行列编号"), Checked = canvas.Numbers, Bounds = new Rectangle(18, 14, 210, 26) };
                var names = new CheckBox { Text = UiText.Get("在磁贴上显示标题"), Checked = settings.ShowNames, Bounds = new Rectangle(18, 45, 235, 26) };
                var label = new Label { Text = UiText.Get("间距补偿"), Bounds = new Rectangle(18, 87, 100, 28) };
                var gap = new NumericUpDown { Minimum = 0, Maximum = 24, Value = settings.Gap, Bounds = new Rectangle(130, 82, 76, 28) };
                var ok = new EditorButton { Primary = true, Text = UiText.Get("确定"), DialogResult = DialogResult.OK, Bounds = new Rectangle(174, 133, 86, 32) };
                dialog.Controls.AddRange(new Control[] { numbers, names, label, gap, ok });
                EditorTheme.Apply(dialog);
                dialog.AcceptButton = ok;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                SaveHistory();
                canvas.Numbers = numbers.Checked;
                settings.ShowNames = names.Checked;
                settings.Gap = (int)gap.Value;
                canvas.RefreshLayout();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Microsoft.Win32.SystemEvents.UserPreferenceChanged -= PreferenceChanged;
                bindingTips.Dispose();
                if (menu != null) menu.Dispose();
                previewTimer.Dispose();
                statusTimer.Dispose();
                zoomTimer.Dispose();
                if (canvas.Picture != null) canvas.Picture.Dispose();
                foreach (var photo in ReferencedPhotos()) photo.Dispose();
            }
            base.Dispose(disposing);
            if (disposing && applicationIcon != null) applicationIcon.Dispose();
        }
    }
}
