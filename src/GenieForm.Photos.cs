using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TileMosaic
{
    public sealed partial class GenieForm
    {
        // Keep a private compressed source until the last history entry releases it.
        // Only the selected photo has a decoded editor preview.
        sealed class Photo : IDisposable
        {
            readonly FileStream source;
            public Bitmap Thumbnail;
            public FrameCrop Crop;
            public int Turns;

            public Photo(string path)
            {
                Crop = new FrameCrop { Name = Path.GetFileNameWithoutExtension(path) };
                source = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
                    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
                try
                {
                    using (var input = File.OpenRead(path)) input.CopyTo(source);
                    Thumbnail = Images.Load(source, 160);
                }
                catch { Dispose(); throw; }
            }

            public Bitmap OpenFullSize() { return Decode(8192); }
            public Bitmap Preview() { return Decode(2048); }

            Bitmap Decode(int limit)
            {
                var image = Images.Load(source, limit);
                if (Turns != 0) image.RotateFlip((RotateFlipType)Turns);
                return image;
            }

            public void RotateTo(int turns)
            {
                int delta = (turns - Turns + 4) % 4;
                if (delta != 0) Thumbnail.RotateFlip((RotateFlipType)delta);
                Turns = turns;
            }

            public override string ToString() { return Crop.Name; }
            public void Dispose()
            {
                if (Thumbnail != null) Thumbnail.Dispose();
                source.Dispose();
            }
        }

        readonly Timer previewTimer = new Timer { Interval = 2000 };
        int previewIndex = -1;
        EditorButton previewButton;
        CheckBox shuffle;
        int dragIndex = -1;
        Point dragOrigin;

        void BuildPhotoActions()
        {
            previewButton = Button(sidebar, "预览", 24, 369, 100, delegate {
                if (previewTimer.Enabled) StopPreview();
                else if (photos.Count > 1)
                {
                    previewIndex = Array.IndexOf(TileRuntime.FrameOrder(photos.Count, settings.ShuffleSeed), selected);
                    previewTimer.Start();
                    previewButton.Text = UiText.Get("暂停");
                    AdvancePreview();
                }
            });
            previewButton.Enabled = false;
            previewTimer.Tick += delegate { AdvancePreview(); };
            shuffle = new CheckBox { Text = "随机轮换", Bounds = new Rectangle(133, 371, 104, 30), Enabled = false };
            shuffle.CheckedChanged += delegate {
                if (binding) return;
                SaveHistory();
                settings.ShuffleSeed = shuffle.Checked ? new Random().Next(1, int.MaxValue) : 0;
            };
            sidebar.Controls.Add(shuffle);
            list.MouseDown += delegate(object sender, MouseEventArgs e) {
                dragIndex = e.Button == MouseButtons.Left ? list.IndexFromPoint(e.Location) : -1;
                dragOrigin = e.Location;
            };
            list.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (dragIndex < 0 || e.Button != MouseButtons.Left ||
                    Math.Abs(e.Y - dragOrigin.Y) < SystemInformation.DragSize.Height) return;
                int from = dragIndex;
                dragIndex = -1;
                list.DoDragDrop(new DataObject("TileGenie.PhotoIndex", from), DragDropEffects.Move);
            };
            list.AllowDrop = true;
            DragEventHandler allowPhotoDrop = delegate(object sender, DragEventArgs e) {
                if (e.Data.GetDataPresent("TileGenie.PhotoIndex")) e.Effect = DragDropEffects.Move;
                else if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
                var point = list.PointToClient(new Point(e.X, e.Y));
                if (point.Y < 14) list.TopIndex = Math.Max(0, list.TopIndex - 1);
                if (point.Y > list.Height - 14 && list.TopIndex + 1 < photos.Count) list.TopIndex++;
            };
            list.DragEnter += allowPhotoDrop;
            list.DragOver += allowPhotoDrop;
            list.DragDrop += delegate(object sender, DragEventArgs e) {
                if (busy) return;
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
                    return;
                }
                if (!e.Data.GetDataPresent("TileGenie.PhotoIndex")) return;
                object index = e.Data.GetData("TileGenie.PhotoIndex");
                if (!(index is int)) return;
                int from = (int)index;
                int target = list.IndexFromPoint(list.PointToClient(new Point(e.X, e.Y)));
                if (from == selected) MovePhoto((target < 0 ? photos.Count - 1 : target) - from);
            };
        }

        void AdvancePreview()
        {
            if (photos.Count < 2 || busy) { StopPreview(); return; }
            var order = TileRuntime.FrameOrder(photos.Count, settings.ShuffleSeed);
            previewIndex = (previewIndex + 1) % order.Length;
            list.SelectedIndex = order[previewIndex];
        }

        void StopPreview()
        {
            previewTimer.Stop();
            previewButton.Text = UiText.Get("预览");
        }

        void SaveCrop()
        {
            if (selected < 0 || selected >= photos.Count) return;
            var frame = photos[selected].Crop;
            frame.Zoom = settings.Zoom;
            frame.PanX = settings.PanX;
            frame.PanY = settings.PanY;
        }

        void SelectPhoto(int index)
        {
            if (binding) return;
            SaveCrop();
            selected = index;
            var previous = canvas.Picture;
            canvas.Picture = null;
            if (previous != null) previous.Dispose();
            if (index >= 0 && index < photos.Count)
            {
                var frame = photos[index].Crop;
                settings.Zoom = frame.Zoom;
                settings.PanX = frame.PanX;
                settings.PanY = frame.PanY;
                try { canvas.Picture = photos[index].Preview(); }
                catch (Exception ex) { StopPreview(); SetStatus("{0}", ex.Message); }
            }
            canvas.Invalidate();
            UpdatePinAvailability();
            intervalRow.Enabled = previewButton.Enabled = shuffle.Enabled = photos.Count > 1;
            photoActions.Visible = index >= 0;
        }

        void ReloadPhotos(int index)
        {
            binding = true;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                list.Items.AddRange(photos.Cast<object>().ToArray());
                selected = -1;
                list.SelectedIndex = index;
                shuffle.Checked = settings.ShuffleSeed != 0;
            }
            finally { list.EndUpdate(); binding = false; }
            SelectPhoto(index);
        }

        void UpdatePinAvailability() { pin.Enabled = !busy && photos.Count > 0 && settings.TileCount > 0; }

        void Choose()
        {
            if (busy) return;
            using (var dialog = new OpenFileDialog { Multiselect = true,
                Filter = UiText.Get("图片") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" })
                if (dialog.ShowDialog(this) == DialogResult.OK) AddFiles(dialog.FileNames);
        }

        void AddFiles(string[] files)
        {
            if (files == null || busy) return;
            int before = photos.Count;
            var failures = new List<string>();
            foreach (string path in files)
            {
                if (photos.Count >= 20) { failures.Add(UiText.Get("最多支持 20 张图片。")); break; }
                try
                {
                    var photo = new Photo(path);
                    if (photos.Count == before) SaveHistory();
                    photos.Add(photo);
                    list.Items.Add(photo);
                }
                catch (Exception ex) { failures.Add(Path.GetFileName(path) + "  " + ex.Message); }
            }
            if (photos.Count > before) list.SelectedIndex = before;
            SetStatus("");
            if (failures.Count > 0) MessageBox.Show(this, string.Join("\r\n", failures), UiText.Get("部分图片未能打开"));
        }

        void RemovePhoto()
        {
            if (busy || selected < 0) return;
            SaveHistory();
            int index = selected;
            photos.RemoveAt(index);
            ReloadPhotos(Math.Min(index, photos.Count - 1));
        }

        void MovePhoto(int delta)
        {
            int target = selected + delta;
            if (busy || selected < 0 || delta == 0 || target < 0 || target >= photos.Count) return;
            SaveHistory();
            var photo = photos[selected];
            photos.RemoveAt(selected);
            photos.Insert(target, photo);
            ReloadPhotos(target);
        }
    }
}
