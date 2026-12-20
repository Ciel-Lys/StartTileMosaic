using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TileMosaic
{
    public sealed class GenieCanvas : Control
    {
        public Project Settings;
        public Bitmap Picture;
        public bool Numbers;
        public event Action Changed;
        internal event Action BeforeEdit;
        internal event Action ResetRequested;
        internal event Action Zoomed;
        internal Func<bool> CommitDraft;
        Point? rightTile, hoveredTile;
        Point rightOrigin;
        bool validDrop;
        float dpi = 1;
        internal bool Fit;
        EditorButton resizeButton;

        void Record()
        {
            if (BeforeEdit != null) BeforeEdit();
        }

        internal FreeTileLayout CopyInactiveLayout()
        {
            return Settings.FreeLayout == null && rememberedFreeLayout != null ? rememberedFreeLayout.Copy() : null;
        }

        internal void Restore(Project project, FreeTileLayout inactive, Point? selection, bool numbers)
        {
            Settings = project;
            rememberedFreeLayout = project.FreeLayout ?? inactive;
            Numbers = numbers;
            SelectedTile = selection;
            RefreshLayout();
        }

        internal bool CancelGesture()
        {
            if (!pressed && !rightTile.HasValue) return false;
            if (dragging && movingTile < 0)
            {
                Settings.PanX = startPan.X;
                Settings.PanY = startPan.Y;
                if (Changed != null) Changed();
            }
            EndPointer();
            Capture = false;
            Invalidate();
            return true;
        }

        PointF startPan;
        Point ViewOffset { get { return new Point((int)Math.Round(LeftMargin * (dpi - scale)), (int)Math.Round(TopMargin * (dpi - scale))); } }
        PointF ToCanvas(Point location)
        {
            var offset = ViewOffset;
            return new PointF((location.X - offset.X) / scale, (location.Y - offset.Y) / scale);
        }
        public event Action SelectionChanged;
        public event Action LayoutChanged;
        public Point? SelectedTile { get; private set; }
        readonly ToolTip tips = new ToolTip();
        readonly ContextMenuStrip addTileMenu = new ContextMenuStrip();
        readonly Timer tileHold = new Timer { Interval = 350 };
        readonly Timer dragScroll = new Timer { Interval = 35 };
        Point pressLocation, previous;
        bool pressed, canDrag, dragging;
        FreeTileLayout rememberedFreeLayout;
        int pendingTile = -1, movingTile = -1;
        Point? dropCell;
        float scale = 1;
        const int LeftMargin = 60, TopMargin = 108, ToolStep = 46;
        const int ModeButtonY = 10, LayoutActionX = 276, ToolbarWidth = 376;

        public GenieCanvas()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.StandardDoubleClick, true);
            BackColor = EditorTheme.Workspace;
            ForeColor = EditorTheme.Ink;
            TabStop = true;
            AccessibleName = UiText.Get("磁贴画布");
            tileHold.Tick += ArmTileMove;
            dragScroll.Tick += ScrollWhileDragging;
        }

        sealed class EdgeButton : Button
        {
            public bool WideIcon, SquareIcon;

            public EdgeButton()
            {
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                UseVisualStyleBackColor = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque |
                    ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                // A button can be painted repeatedly into a buffer last used by another control.
                g.Clear(BackColor);
                var state = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float unit = Math.Min(ClientSize.Width, ClientSize.Height) / 38f;
                g.ScaleTransform(unit, unit);
                bool highlighted = Enabled && (Focused || ClientRectangle.Contains(PointToClient(MousePosition)));
                var ink = Enabled ? EditorTheme.Accent : EditorTheme.Muted;
                var fill = highlighted ? EditorTheme.Selection : EditorTheme.Surface;
                using (var brush = new SolidBrush(fill))
                    g.FillEllipse(brush, 2, 2, 34, 34);
                using (var outline = new Pen(highlighted ? EditorTheme.Accent : EditorTheme.Line, 1.3f))
                    g.DrawEllipse(outline, 2, 2, 34, 34);
                using (var pen = new Pen(ink, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (WideIcon || SquareIcon)
                    {
                        int w = WideIcon ? 20 : 12;
                        g.DrawRectangle(pen, (38 - w) / 2f, 13, w, 12);
                    }
                    else
                    {
                        g.DrawLine(pen, 10, 19, 27, 19);
                        if (Text == "+") g.DrawLine(pen, 19, 10, 19, 27);
                    }
                }
                g.Restore(state);
            }
        }

        void Edge(string symbol, string description, int x, int y, bool enabled, Action action)
        {
            var button = new EdgeButton {
                Text = symbol, AccessibleName = description, Cursor = Cursors.Hand,
                WideIcon = symbol == "wide", SquareIcon = symbol == "square",
                Enabled = enabled, BackColor = BackColor,
                Bounds = ScaledBounds(x, y, 38, 38)
            };
            tips.SetToolTip(button, description);
            button.Click += delegate { Record(); action(); RefreshLayout(); };
            Controls.Add(button);
        }

        Rectangle ScaledBounds(int x, int y, int width, int height)
        {
            return Rectangle.Round(new RectangleF(x * dpi, y * dpi, width * dpi, height * dpi));
        }

        EditorButton ToolbarButton(string name, string label, int x, int width, bool active, int y = ModeButtonY)
        {
            var button = new EditorButton { Name = name, Text = UiText.Get(label), Primary = active,
                Cursor = Cursors.Hand, Bounds = ScaledBounds(x, y, width, 34) };
            Controls.Add(button);
            return button;
        }

        void SetWidths(List<int> widths)
        {
            Settings.ColumnWidths = widths.ToArray();
            Settings.Columns = widths.Count;
        }

        public void SelectTile(Point? tile)
        {
            if (SelectedTile == tile) return;
            SelectedTile = tile;
            if (resizeButton != null) resizeButton.Enabled = tile.HasValue;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged();
        }

        internal void SetBinding(TileBinding binding, bool overwriteAll)
        {
            hoveredTile = null;
            tips.SetToolTip(this, null);
            Settings.SetBinding(SelectedTile, binding, overwriteAll);
            if (overwriteAll && !SelectedTile.HasValue && Settings.FreeLayout == null && rememberedFreeLayout != null)
                rememberedFreeLayout.ClearBindings();
        }

        void ShiftBindings(bool row, int index)
        {
            Settings.ShiftBindingsAfterRemoval(row, index);
            if (SelectedTile.HasValue)
                SelectTile(Project.TileAfterRemoval(SelectedTile.Value, row, index));
        }

        Rectangle TileBounds(Point tile)
        {
            var bounds = Settings.BoundsAt(tile);
            bounds.Offset(LeftMargin, TopMargin);
            return bounds;
        }

        Point? HitTile(Point location)
        {
            var point = Point.Truncate(ToCanvas(location));
            for (int i = 0; i < Settings.TileCount; i++)
            {
                var tile = Settings.TileKeyAt(i);
                if (TileBounds(tile).Contains(point)) return tile;
            }
            return null;
        }

        internal void SetFreeMode(bool enabled)
        {
            if (enabled == (Settings.FreeLayout != null)) return;
            EndPointer();
            Capture = false;
            if (!enabled)
            {
                rememberedFreeLayout = Settings.FreeLayout;
                Settings.FreeLayout = null;
            }
            else
            {
                if (rememberedFreeLayout == null) rememberedFreeLayout = new FreeTileLayout();
                Settings.FreeLayout = rememberedFreeLayout;
            }
            SelectTile(null);
            RefreshLayout();
            var workspace = Parent as ScrollableControl;
            if (workspace != null) workspace.AutoScrollPosition = Point.Empty;
        }

        void ShowAddTileMenu(Control anchor, bool resize)
        {
            foreach (ToolStripItem old in addTileMenu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
            addTileMenu.Items.Add(UiText.Get("中（150 × 150）"), null, delegate { ChangeFreeTile(resize, TileShape.Medium); });
            addTileMenu.Items.Add(UiText.Get("宽（310 × 150）"), null, delegate { ChangeFreeTile(resize, TileShape.Wide); });
            addTileMenu.Items.Add(UiText.Get("大（310 × 310）"), null, delegate { ChangeFreeTile(resize, TileShape.Large); });
            addTileMenu.Renderer = new ToolStripProfessionalRenderer(new GenieForm.MenuPalette());
            foreach (ToolStripItem item in addTileMenu.Items) item.ForeColor = EditorTheme.Ink;
            addTileMenu.Show(anchor, new Point(0, anchor.Height));
        }

        void ChangeFreeTile(bool resize, TileShape shape)
        {
            if (!resize) { AddFreeTile(shape); return; }
            var layout = Settings.FreeLayout;
            if (!SelectedTile.HasValue || layout == null) return;
            int index = SelectedTile.Value.X;
            if (layout[index].Shape == shape) return;
            if (!layout.Copy().TryResize(index, shape))
            {
                tips.Show(UiText.Get("空间不足，请先移开相邻磁贴。"), this, PointToClient(MousePosition), 2600);
                return;
            }
            Record();
            layout.TryResize(index, shape);
            RefreshLayout();
        }

        void AddFreeTile(TileShape shape)
        {
            var layout = Settings.FreeLayout;
            if (layout == null || layout.Count >= FreeTileLayout.MaxTiles) return;
            Record();
            layout.Add(shape);
            SelectTile(new Point(layout.Count - 1, 0));
            RefreshLayout();
        }

        Size FrameSize()
        {
            if (Settings.TileCount == 0) return new Size(310, 150);
            var size = new Size(Settings.Width, Settings.Height);
            if (dropCell.HasValue && validDrop)
            {
                var bounds = DropBounds();
                size.Width = Math.Max(size.Width, bounds.Right - LeftMargin);
                size.Height = Math.Max(size.Height, bounds.Bottom - TopMargin);
            }
            return size;
        }

        void UpdateCanvasSize()
        {
            var frame = FrameSize();
            int width = Math.Max(LeftMargin + frame.Width + 12, ToolbarWidth);
            int height = TopMargin + frame.Height + 12;
            if (dragging && movingTile >= 0)
            {
                int pitch = 150 + Settings.Gap;
                int maxWidth = LeftMargin + Settings.FreeLayout.Columns * pitch - Settings.Gap + 12;
                int maxHeight = TopMargin + FreeTileLayout.MaxRows * pitch - Settings.Gap + 12;
                width = Math.Max(width, Math.Min(width + pitch, maxWidth));
                height = Math.Min(height + pitch, maxHeight);
            }
            var size = new Size(Math.Max((int)Math.Ceiling(ToolbarWidth * dpi), ViewOffset.X + (int)Math.Ceiling(width * scale)),
                ViewOffset.Y + (int)Math.Ceiling(height * scale));
            // A very sparse layout can span thousands of pixels beyond the viewport.
            DoubleBuffered = (long)size.Width * size.Height <= 8000000;
            if (dragging && movingTile >= 0)
                size = new Size(Math.Max(Width, size.Width), Math.Max(Height, size.Height));
            if (Size != size) Size = size;
        }

        public void RefreshLayout()
        {
            AccessibleName = UiText.Get("磁贴画布");
            using (var g = CreateGraphics()) dpi = g.DpiX / 96f;
            scale = dpi;
            if (Fit && Parent != null && Settings.TileCount > 0)
            {
                var viewport = Parent.ClientSize;
                scale = Math.Max(.005f, Math.Min(dpi, Math.Min(
                    (viewport.Width - (LeftMargin + 22) * dpi) / Settings.Width,
                    (viewport.Height - (TopMargin + 22) * dpi) / Settings.Height)));
            }
            hoveredTile = null;
            tips.SetToolTip(this, null);
            resizeButton = null;
            SuspendLayout();
            var focused = Controls.Cast<Control>().FirstOrDefault(button => button.Focused);
            string focus = focused == null ? null : focused.Name;
            foreach (Control old in Controls.Cast<Control>().ToArray()) old.Dispose();
            var layout = Settings.FreeLayout;
            UpdateCanvasSize();
            ToolbarButton("grid", "行列布局", LeftMargin, 94, layout == null).Click += delegate { SetFreeMode(false); };
            ToolbarButton("free", "自由组合", LeftMargin + 100, 100, layout != null).Click += delegate { SetFreeMode(true); };
            if (layout == null)
            {
                var size = ToolbarButton("large", "大磁贴", LayoutActionX, 92, Settings.LargeTiles);
                tips.SetToolTip(size, UiText.Get(Settings.LargeTiles ? "退出大磁贴模式" : "将画布切换为大磁贴（310 × 310）"));
                size.Click += delegate { Record(); Settings.LargeTiles = !Settings.LargeTiles; RefreshLayout(); };
                if (scale == dpi) RegularToolbar();
                else ToolbarButton("actual", "恢复原始大小", LeftMargin, 160, false, 57).Click += delegate {
                    Fit = false;
                    RefreshLayout();
                };
            }
            else
            {
                var add = ToolbarButton("add", "添加磁贴 ▾", LayoutActionX, 92, false);
                add.Enabled = layout.Count < FreeTileLayout.MaxTiles;
                add.Click += delegate { ShowAddTileMenu(add, false); };
                resizeButton = ToolbarButton("resize", "改尺寸 ▾", LayoutActionX, 92, false, 57);
                resizeButton.Enabled = SelectedTile.HasValue;
                resizeButton.Click += delegate { ShowAddTileMenu(resizeButton, true); };
                Controls.Add(new Label { Text = UiText.Get("长按拖动 · 右键删除"),
                    AutoEllipsis = true, ForeColor = EditorTheme.Muted, TextAlign = ContentAlignment.MiddleLeft,
                    Bounds = ScaledBounds(LeftMargin, 57, LayoutActionX - LeftMargin - 4, 34) });
            }
            ResumeLayout();
            if (!string.IsNullOrEmpty(focus))
            {
                var replacement = Controls[focus];
                if (replacement != null) replacement.Focus();
            }
            Invalidate();
            if (LayoutChanged != null) LayoutChanged();
        }

        void RegularToolbar()
        {
            var widths = Enumerable.Range(0, Settings.Columns).Select(column => Settings.IsWide(column) ? 310 : 150).ToList();
            Edge("+", UiText.Get("添加一列"), 12, 57, widths.Count < 6,
                delegate { widths.Add(310); SetWidths(widths); });
            for (int col = 0; col < Settings.Columns; col++)
            {
                int groupWidth = Settings.LargeTiles ? 38 : ToolStep + 38;
                int index = col, x = LeftMargin + Settings.LeftAt(col) + (Settings.WidthAt(col) - groupWidth) / 2;
                Edge("-", UiText.Format("删除第 {0} 列", col + 1), x, 57, widths.Count > 1,
                    delegate { widths.RemoveAt(index); SetWidths(widths); ShiftBindings(false, index); });
                if (!Settings.LargeTiles)
                {
                    bool wide = Settings.IsWide(col);
                    Edge(wide ? "square" : "wide", UiText.Format(wide ? "将第 {0} 列切换为方形" : "将第 {0} 列切换为宽磁贴", col + 1),
                        x + ToolStep, 57, true, delegate { widths[index] = wide ? 150 : 310; SetWidths(widths); });
                }
            }
            for (int row = 0; row < Settings.Rows; row++)
            {
                int index = row;
                int y = TopMargin + row * (Settings.TileHeight + Settings.Gap)
                    + (Settings.TileHeight - 150) / 2 + (row == 0 ? 32 : 56);
                if (row == 0)
                {
                    Edge("+", UiText.Get("添加一行"), 12, y, Settings.Rows < 8, delegate { Settings.Rows++; });
                    y += 48;
                }
                Edge("-", UiText.Format("删除第 {0} 行", row + 1), 12, y, Settings.Rows > 1,
                    delegate { Settings.Rows--; ShiftBindings(true, index); });
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Settings == null) return;
            var g = e.Graphics;
            Images.Quality(g);
            g.TranslateTransform(ViewOffset.X, ViewOffset.Y);
            g.ScaleTransform(scale, scale);
            var visible = g.VisibleClipBounds;
            if (Parent is ScrollableControl)
            {
                var topLeft = ToCanvas(new Point(-Left, -Top));
                var viewport = new RectangleF(topLeft.X, topLeft.Y,
                    Parent.ClientSize.Width / scale, Parent.ClientSize.Height / scale);
                visible.Intersect(viewport);
            }
            var frameSize = FrameSize();
            var frame = new Rectangle(LeftMargin - 7, TopMargin - 7, frameSize.Width + 14, frameSize.Height + 14);
            using (var shadow = new SolidBrush(Color.FromArgb(18, EditorTheme.Ink)))
                g.FillRectangle(shadow, frame.X, frame.Y + 3, frame.Width, frame.Height);
            using (var backing = new SolidBrush(EditorTheme.Surface)) g.FillRectangle(backing, frame);
            using (var border = new Pen(EditorTheme.Line)) g.DrawRectangle(border, frame);
            if (Settings.TileCount == 0)
            {
                using (var text = new SolidBrush(EditorTheme.Muted))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(UiText.Get("选择「添加磁贴」开始"), Font, text, frame, format);
                return;
            }
            using (var empty = new SolidBrush(EditorTheme.EmptyTile))
            using (var line = new Pen(EditorTheme.Line))
            for (int i = 0; i < Settings.TileCount; i++)
            {
                var tile = Settings.TileKeyAt(i);
                var rect = TileBounds(tile);
                if (!visible.IntersectsWith(rect)) continue;
                if (Picture != null)
                    g.DrawImage(Picture, rect, Images.TileCrop(Picture.Size, Settings, tile), GraphicsUnit.Pixel);
                else
                {
                    g.FillRectangle(empty, rect);
                    if (Settings.Gap > 0 || Settings.FreeLayout != null)
                        g.DrawRectangle(line, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
                }
                var target = Settings.BindingOverride(tile);
                if (target != null)
                {
                    int y = rect.Bottom - (Settings.ShowNames ? 54 : 30);
                    using (var background = new SolidBrush(Color.FromArgb(215, 20, 35, 64)))
                    using (var symbol = new Font("Segoe MDL2 Assets", 15, GraphicsUnit.Pixel))
                    {
                        g.FillEllipse(background, rect.Right - 30, y, 26, 26);
                        g.DrawString(target.Kind == TileBindingKind.File ? "\uE8A5" : "\uE71B",
                            symbol, Brushes.White, rect.Right - 27, y + 5);
                    }
                }
                if (Numbers)
                {
                    using (var brush = new SolidBrush(Color.FromArgb(150, 15, 27, 40)))
                        g.FillRectangle(brush, rect.X + 5, rect.Y + 5, 58, 24);
                    string number = Settings.FreeLayout == null
                        ? (tile.Y + 1).ToString("D2") + "–" + (tile.X + 1).ToString("D2") : (i + 1).ToString("D2");
                    g.DrawString(number, Font, Brushes.White, rect.X + 9, rect.Y + 8);
                }
                if (Settings.ShowNames && Picture != null)
                    using (var brush = new SolidBrush(Color.FromArgb(135, 15, 27, 40)))
                    {
                        g.FillRectangle(brush, rect.X, rect.Bottom - 24, rect.Width, 24);
                        g.DrawString(Project.TileDisplayName, Font, Brushes.White, rect.X + 5, rect.Bottom - 22);
                    }
            }
            if (SelectedTile.HasValue && visible.IntersectsWith(TileBounds(SelectedTile.Value)))
            {
                RectangleF bounds = TileBounds(SelectedTile.Value);
                bounds.Inflate(-3, -3);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var outline = EditorTheme.RoundedRectangle(bounds, 7))
                using (var halo = new Pen(Color.FromArgb(205, Color.White), 3.5f))
                using (var stroke = new Pen(EditorTheme.SelectionOutline, 1.75f))
                {
                    g.DrawPath(halo, outline);
                    g.DrawPath(stroke, outline);
                }
            }
            if (movingTile >= 0)
            {
                var key = new Point(movingTile, 0);
                var bounds = dropCell.HasValue ? DropBounds() : TileBounds(key);
                var color = !dropCell.HasValue || validDrop ? EditorTheme.Accent : Color.FromArgb(218, 58, 73);
                if (Picture != null && dragging)
                {
                    var crop = Images.TileCrop(Picture.Size, Settings, key);
                    using (var alpha = new System.Drawing.Imaging.ImageAttributes())
                    {
                        alpha.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = .68f });
                        g.DrawImage(Picture, bounds, crop.X, crop.Y, crop.Width, crop.Height, GraphicsUnit.Pixel, alpha);
                    }
                }
                using (var pen = new Pen(color, 3 / scale) { DashStyle = DashStyle.Dash })
                using (var fill = new SolidBrush(Color.FromArgb(60, color)))
                {
                    g.FillRectangle(fill, bounds);
                    g.DrawRectangle(pen, bounds);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                EndPointer();
                tileHold.Dispose();
                dragScroll.Dispose();
                addTileMenu.Dispose();
                tips.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Settings == null || pressed || (CommitDraft != null && !CommitDraft())) return;
            if (e.Button == MouseButtons.Right && Settings.FreeLayout != null)
            {
                rightOrigin = e.Location;
                rightTile = HitTile(e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks > 1 && Picture != null && HitTile(e.Location).HasValue)
            {
                if (ResetRequested != null) ResetRequested();
                return;
            }
            startPan = new PointF(Settings.PanX, Settings.PanY);
            Focus();
            pressLocation = previous = e.Location;
            pressed = true;
            canDrag = Picture != null && Settings.TileCount > 0
                && new Rectangle(LeftMargin, TopMargin, Settings.Width, Settings.Height)
                .Contains(Point.Truncate(ToCanvas(e.Location)));
            Capture = true;
            if (Settings.FreeLayout != null)
            {
                var tile = HitTile(e.Location);
                if (tile.HasValue)
                {
                    pendingTile = tile.Value.X;
                    tileHold.Start();
                }
            }
        }

        void ArmTileMove(object sender, EventArgs e)
        {
            tileHold.Stop();
            if (!pressed || !Capture || pendingTile < 0) return;
            movingTile = pendingTile;
            pendingTile = -1;
            Cursor = Cursors.SizeAll;
            SelectTile(new Point(movingTile, 0));
            Invalidate();
        }

        bool OutsideDragThreshold(Point location)
        {
            var size = SystemInformation.DragSize;
            return Math.Abs(location.X - pressLocation.X) * 2 >= size.Width ||
                Math.Abs(location.Y - pressLocation.Y) * 2 >= size.Height;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right && !pressed && rightTile.HasValue && Settings.FreeLayout != null)
            {
                var tile = HitTile(e.Location);
                bool sameTile = tile == rightTile;
                rightTile = null;
                if (sameTile && Math.Abs(e.X - rightOrigin.X) <= SystemInformation.DragSize.Width &&
                    Math.Abs(e.Y - rightOrigin.Y) <= SystemInformation.DragSize.Height)
                {
                    Record();
                    int index = tile.Value.X;
                    Settings.FreeLayout.Remove(index);
                    if (SelectedTile.HasValue && SelectedTile.Value.X >= index)
                        SelectTile(SelectedTile.Value.X == index ? (Point?)null : new Point(SelectedTile.Value.X - 1, 0));
                    RefreshLayout();
                }
                return;
            }
            if (e.Button != MouseButtons.Left || !pressed) return;
            bool moved = movingTile >= 0 && dragging && UpdateDropCell(e.Location)
                && Settings.FreeLayout[movingTile].Position != dropCell.Value;
            if (moved)
            {
                Record();
                Settings.FreeLayout.TryMove(movingTile, dropCell.Value);
            }
            if (movingTile < 0 && dragging && (Settings.PanX != startPan.X || Settings.PanY != startPan.Y))
            {
                // Commit a single undo point on release. Esc must leave the redo stack intact.
                var end = new PointF(Settings.PanX, Settings.PanY);
                Settings.PanX = startPan.X;
                Settings.PanY = startPan.Y;
                Record();
                Settings.PanX = end.X;
                Settings.PanY = end.Y;
                if (Changed != null) Changed();
            }
            if (movingTile < 0 && !dragging && !OutsideDragThreshold(e.Location))
            {
                var tile = HitTile(e.Location);
                if (tile == HitTile(pressLocation))
                    SelectTile(tile == SelectedTile ? null : tile);
            }
            EndPointer();
            Capture = false;
            if (moved) RefreshLayout();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && (pressed || rightTile.HasValue)) CancelGesture();
        }

        void EndPointer()
        {
            rightTile = null;
            pressed = canDrag = dragging = false;
            tileHold.Stop();
            pendingTile = -1;
            if (movingTile >= 0)
            {
                dragScroll.Stop();
                movingTile = -1;
                dropCell = null;
                if (!Disposing) UpdateCanvasSize();
                Invalidate();
            }
            Cursor = Cursors.Default;
        }

        bool UpdateDropCell(Point location)
        {
            var layout = Settings.FreeLayout;
            int pitch = 150 + Settings.Gap;
            var origin = layout[movingTile].Position;
            var target = new Point(origin.X + (int)Math.Round((location.X - pressLocation.X) / scale / pitch),
                origin.Y + (int)Math.Round((location.Y - pressLocation.Y) / scale / pitch));
            validDrop = layout.CanMove(movingTile, target);
            dropCell = target;
            return validDrop;
        }

        Rectangle DropBounds()
        {
            int pitch = 150 + Settings.Gap;
            var tile = Settings.FreeLayout[movingTile];
            var bounds = TileBounds(new Point(movingTile, 0));
            bounds.Offset((dropCell.Value.X - tile.Position.X) * pitch, (dropCell.Value.Y - tile.Position.Y) * pitch);
            return bounds;
        }

        void PreviewDrop(Point location)
        {
            Cursor = UpdateDropCell(location) ? Cursors.SizeAll : Cursors.No;
            UpdateCanvasSize();
            Invalidate();
        }

        void ScrollWhileDragging(object sender, EventArgs e)
        {
            var workspace = Parent as ScrollableControl;
            if (workspace == null || !Capture) return;
            var cursor = workspace.PointToClient(MousePosition);
            if (!workspace.ClientRectangle.Contains(cursor)) return;
            int edge = (int)Math.Ceiling(26 * scale);
            int step = (int)Math.Ceiling(15 * scale);
            var current = workspace.AutoScrollPosition;
            int dx = cursor.X < edge ? -step : cursor.X >= workspace.ClientSize.Width - edge ? step : 0;
            int dy = cursor.Y < edge ? -step : cursor.Y >= workspace.ClientSize.Height - edge ? step : 0;
            if (dx == 0 && dy == 0) return;
            workspace.AutoScrollPosition = new Point(Math.Max(0, -current.X + dx), Math.Max(0, -current.Y + dy));
            if (workspace.AutoScrollPosition != current) PreviewDrop(PointToClient(MousePosition));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!pressed && Settings != null)
            {
                var tile = HitTile(e.Location);
                if (hoveredTile != tile)
                {
                    hoveredTile = tile;
                    var target = tile.HasValue ? Settings.BindingAt(tile) : null;
                    tips.SetToolTip(this, target == null ? null : target.Target);
                }
            }
            if (!pressed || (e.Button & MouseButtons.Left) == 0 || (!dragging && !OutsideDragThreshold(e.Location))) return;
            if (movingTile >= 0)
            {
                dragging = true;
                PreviewDrop(e.Location);
                if (!dragScroll.Enabled) dragScroll.Start();
                return;
            }
            if (pendingTile >= 0)
            {
                tileHold.Stop();
                pendingTile = -1;
            }
            if (!canDrag || Picture == null) return;
            if (!dragging)
            {
                dragging = true;
                Cursor = Cursors.SizeAll;
            }
            var crop = Images.Crop(Picture.Size, Settings);
            float dx = Picture.Width - crop.Width, dy = Picture.Height - crop.Height;
            if (dx > .01) Settings.PanX = Math.Max(0, Math.Min(1, Settings.PanX - (e.X - previous.X) * crop.Width / scale / Settings.Width / dx));
            if (dy > .01) Settings.PanY = Math.Max(0, Math.Min(1, Settings.PanY - (e.Y - previous.Y) * crop.Height / scale / Settings.Height / dy));
            previous = e.Location;
            Invalidate();
        }
        public void ZoomBy(float value) { ZoomBy(value, null); }

        internal void ZoomBy(float value, Point? cursor)
        {
            if (pressed || Picture == null || Settings.TileCount == 0) return;
            float zoom = Math.Max(1, Math.Min(4, Settings.Zoom + value));
            if (zoom == Settings.Zoom) return;
            Record();
            var old = Images.Crop(Picture.Size, Settings);
            Settings.Zoom = zoom;
            if (cursor.HasValue)
            {
                var location = ToCanvas(cursor.Value);
                var crop = Images.Crop(Picture.Size, Settings);
                Settings.PanX = ZoomPan(location.X - LeftMargin, Settings.Width, old.X, old.Width, crop.Width, Picture.Width);
                Settings.PanY = ZoomPan(location.Y - TopMargin, Settings.Height, old.Y, old.Height, crop.Height, Picture.Height);
            }
            Invalidate();
            if (Changed != null) Changed();
            if (Zoomed != null) Zoomed();
        }

        static float ZoomPan(float coordinate, int extent, float start, float oldSize, float size, int pixels)
        {
            if (pixels <= size) return .5f;
            float ratio = Math.Max(0, Math.Min(1, coordinate / extent));
            return Math.Max(0, Math.Min(1, (start + ratio * (oldSize - size)) / (pixels - size)));
        }

        protected override bool IsInputKey(Keys keyData){return keyData==Keys.Add||keyData==Keys.Subtract||keyData==Keys.Oemplus||keyData==Keys.OemMinus||base.IsInputKey(keyData);}
        protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.KeyCode==Keys.Add||e.KeyCode==Keys.Oemplus)ZoomBy(.1f);if(e.KeyCode==Keys.Subtract||e.KeyCode==Keys.OemMinus)ZoomBy(-.1f);}
    }
}
