using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace TileMosaic
{
    public sealed partial class GenieForm
    {
        bool bindingDraft;
        Label bindingIcon;

        void BuildBindingEditor()
        {
            bindingLabel = Label(sidebar, "全局绑定（可选）", 24, 160, 212, 23);
            bindingLabel.AutoEllipsis = true;
            var field = new FieldFrame { Bounds = new Rectangle(24, 185, 212, 34) };
            sidebar.Controls.Add(field);
            bindingIcon = Label(field, "", 5, 3, 24, 28);
            bindingIcon.TextAlign = ContentAlignment.MiddleCenter;
            bindingIcon.Font = new Font("Segoe MDL2 Assets", 11);
            bindingValue = new TextBox { Location = new Point(31, 7), Width = 172, BorderStyle = BorderStyle.None };
            field.Controls.Add(bindingValue);
            bindingValue.TextChanged += delegate {
                if (!updatingBinding && !bindingValue.ReadOnly) bindingDraft = true;
            };
            bindingValue.Validating += (sender, args) => { args.Cancel = !CommitWebsite(); };
            bindingValue.KeyDown += delegate(object sender, KeyEventArgs args) {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                if (CommitWebsite()) canvas.Focus();
            };
            foreach (Control control in new Control[] { field, bindingIcon, bindingValue })
            {
                control.AllowDrop = true;
                control.DragEnter += delegate(object sender, DragEventArgs args) {
                    var paths = args.Data.GetData(DataFormats.FileDrop) as string[];
                    args.Effect = paths != null && paths.Length == 1 && File.Exists(paths[0])
                        ? DragDropEffects.Copy : DragDropEffects.None;
                };
                control.DragDrop += delegate(object sender, DragEventArgs args) {
                    var paths = args.Data.GetData(DataFormats.FileDrop) as string[];
                    if (!busy && paths != null && paths.Length == 1) BindFile(paths[0]);
                };
            }
            websiteButton = Button(sidebar, "网址", 24, 225, 48, delegate { EditWebsiteBinding(); });
            fileButton = Button(sidebar, "选择文件…", 77, 225, 102, delegate { ChooseFileBinding(); });
            clearBindingButton = Button(sidebar, "清除", 184, 225, 52, delegate { ApplyBinding(null); });
            fileButton.CausesValidation = clearBindingButton.CausesValidation = false;
            globalBindingButton = Button(sidebar, "返回全局绑定", 24, 265, 212, delegate {
                if (CommitWebsite()) canvas.SelectTile(null);
            });
            globalBindingButton.Visible = false;
        }

        bool CommitWebsite()
        {
            if (!bindingDraft || updatingBinding) return true;
            string value = bindingValue.Text.Trim();
            Uri url;
            if (value.Length > 0 && !Project.TryWebsite(value, out url))
            {
                SetStatus("输入以 http:// 或 https:// 开头的网址。");
                return false;
            }
            var current = settings.BindingAt(canvas.SelectedTile);
            if (current != null && current.Kind == TileBindingKind.Website && current.Target == value)
                RefreshBindingEditor();
            else
                ApplyBinding(TileBinding.Website(value));
            return true;
        }

        void EditWebsiteBinding()
        {
            if (bindingValue.ReadOnly)
            {
                bindingValue.ReadOnly = false;
                bindingValue.Text = "";
                bindingDraft = true;
                bindingIcon.Text = "\uE71B";
                bindingTips.SetToolTip(bindingValue, UiText.Get("输入以 http:// 或 https:// 开头的网址。"));
            }
            bindingValue.Focus();
            bindingValue.SelectAll();
        }

        void BindFile(string value)
        {
            string path;
            if (!TileBinding.TryFilePath(value, out path) || !File.Exists(path))
            {
                SetStatus("请选择有效的文件。");
                return;
            }
            ApplyBinding(new TileBinding(TileBindingKind.File, path));
        }

        void ChooseFileBinding()
        {
            using (var dialog = new OpenFileDialog { Title = UiText.Get("选择要打开的文件"),
                Filter = UiText.Get("所有文件") + " (*.*)|*.*",
                CheckFileExists = true, RestoreDirectory = true, DereferenceLinks = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                BindFile(dialog.FileName);
            }
        }

        void ApplyBinding(TileBinding binding)
        {
            SaveHistory();
            canvas.SetBinding(binding, true);
            canvas.Invalidate();
            RefreshBindingEditor();
        }

        void RefreshBindingEditor()
        {
            if (statusKey == "输入以 http:// 或 https:// 开头的网址。") SetStatus("");
            var tile = canvas.SelectedTile;
            bindingLabel.Text = tile.HasValue
                ? settings.FreeLayout == null
                    ? UiText.Format("绑定 · 第 {0} 行第 {1} 列", tile.Value.Y + 1, tile.Value.X + 1)
                    : UiText.Format("绑定 · 第 {0} 块磁贴", tile.Value.X + 1)
                : UiText.Get("全局绑定（可选）");
            bindingDraft = false;
            if (tile.HasValue && settings.BindingOverride(tile.Value) == null && settings.DefaultBinding != null)
                bindingLabel.Text += UiText.Get(" · 继承全局");
            bindingValue.AccessibleName = bindingLabel.Text;
            var binding = settings.BindingAt(tile);
            bool isFile = binding != null && binding.Kind == TileBindingKind.File;
            bindingIcon.Text = isFile ? "\uE8A5" : "\uE71B";
            globalBindingButton.Visible = tile.HasValue;
            bindingTips.SetToolTip(websiteButton, UiText.Get("编辑网址绑定"));
            bindingTips.SetToolTip(fileButton, UiText.Get(tile.HasValue
                ? "为这块磁贴选择文件。" : "为全部磁贴选择文件，并覆盖单块绑定。"));
            bindingTips.SetToolTip(clearBindingButton, UiText.Get(tile.HasValue
                ? "清除单块绑定并沿用全局设置。" : "清除全部磁贴的绑定。"));
            bindingTips.SetToolTip(bindingValue, isFile ? binding.Target : UiText.Get("输入以 http:// 或 https:// 开头的网址。"));
            updatingBinding = true;
            try
            {
                bindingValue.ReadOnly = isFile;
                bindingValue.Text = binding == null ? "" : isFile ? Path.GetFileName(binding.Target) : binding.Target;
                bindingValue.ClearUndo();
            }
            finally { updatingBinding = false; }
        }
    }
}
