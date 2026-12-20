using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TileMosaic
{
    public sealed partial class GenieForm
    {
        async Task PinNew()
        {
            if (busy || photos.Count == 0 || settings.TileCount == 0) return;
            StopPreview();
            if (!CommitWebsite()) return;
            SaveCrop();
            settings.Name = UiText.Get("拼图") + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            settings.CycleMinutes = SelectedCycleMinutes;
            settings.Frames = photos.Select(p => p.Crop).ToList();
            var snapshot = settings.Copy();
            snapshot.Id = Guid.NewGuid().ToString("N");
            try
            {
                snapshot.Validate();
                for (int i = 0; i < snapshot.TileCount; i++)
                {
                    var target = snapshot.BindingAt(snapshot.TileKeyAt(i));
                    if (target != null && target.Kind == TileBindingKind.File && !File.Exists(target.Target))
                        throw new FileNotFoundException(UiText.Get("找不到绑定的文件") + Environment.NewLine + target.Target);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, UiText.Get("检查输入"));
                return;
            }
            busy = true;
            pin.Enabled = sidebar.Enabled = workspace.Enabled = false;
            try { await PinSnapshot(snapshot); }
            finally
            {
                busy = false;
                sidebar.Enabled = workspace.Enabled = true;
                UpdatePinAvailability();
            }
        }

        async Task PinSnapshot(Project snapshot)
        {
            Exception failure = null;
            X509Certificate2 signer = null;
            Project project = null;
            bool pinned = false, hideSuccess = false;
            statusTimer.Stop();
            try
            {
                SetStatus("正在准备本机签名证书…");
                signer = await LocalSigning.GetOrCreate();
                if (!LocalSigning.IsTrusted(signer))
                {
                    var choice = MessageBox.Show(this, UiText.Format(
                        "首次固定需要信任本机生成的磁贴签名证书。Windows 会请求管理员授权，将证书加入本机的“受信任的人”。\n\n指纹：{0}\n\n是否继续？",
                        signer.Thumbprint), "TileGenie", MessageBoxButtons.OKCancel,
                        MessageBoxIcon.Information, MessageBoxDefaultButton.Button2);
                    if (choice != DialogResult.OK || !await LocalSigning.Trust(signer))
                    {
                        SetStatus("");
                        return;
                    }
                }

                SetStatus("正在裁剪图片并准备磁贴…");
                var batch = photos.ToArray();
                var progress = new Progress<int>(completed => {
                    if (busy && project == null) SetStatus("正在处理图片 {0} / {1}", completed, batch.Length);
                });
                project = await Task.Run(() => PackageBuilder.GenerateFrames(snapshot, batch.Length,
                    index => batch[index].OpenFullSize(), root, progress));
                SetStatus("正在安装图片资源…");
                string family = await ShellIntegration.Install(project, signer);
                SetStatus("正在固定磁贴…");
                var result = await Task.Run(() => StartPinning.Run(project, family, true));
                pinned = true;
                int count = result.Added + result.Present;
                if (project.Frames.Count == 1)
                {
                    hideSuccess = true;
                    if (result.FreeLayoutGroups > 1)
                        SetStatus("已固定 {0} 块磁贴，分为 {1} 组。可在开始菜单调整各组位置。", count, result.FreeLayoutGroups);
                    else
                        SetStatus(project.FreeLayout == null ? "已固定 {0} 块磁贴。到开始菜单按行列排列即可。" : "已按自由组合布局固定 {0} 块磁贴。", count);
                    return;
                }

                SetStatus("磁贴已固定，正在安排图片轮换…");
                try
                {
                    bool renews = await ShellIntegration.InitializeRotation(family);
                    hideSuccess = renews;
                    if (renews && result.FreeLayoutGroups > 1)
                        SetStatus("已固定 {0} 块磁贴（{1} 组），每 {2} 分钟轮换图片。", count, result.FreeLayoutGroups, project.CycleMinutes);
                    else
                        SetStatus(renews ? "已固定 {0} 块磁贴，每 {1} 分钟轮换图片。"
                            : "磁贴已固定，已安排未来 96 次轮换。点击磁贴可续排。", count, project.CycleMinutes);
                }
                catch (Exception ex)
                {
                    const string message = "磁贴已固定。点击任一磁贴可重试初始化图片轮换。";
                    SetStatus(message);
                    LogError(message, ex);
                }
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                if (signer != null) signer.Dispose();
                if (hideSuccess) statusTimer.Start();
            }
            if (failure == null) return;
            if (!pinned && project != null)
            {
                try { await RollbackNewProject(project); }
                catch (Exception cleanup)
                {
                    LogError("Rollback " + project.Id, cleanup);
                    failure = new InvalidOperationException(failure.Message + Environment.NewLine +
                        UiText.Get("部分资源未清理，请查看错误日志。"), failure);
                }
            }
            ReportPinFailure(failure);
        }

        async Task RollbackNewProject(Project project)
        {
            string folder = Path.Combine(Path.GetFullPath(root), project.Id);
            if (!string.Equals(folder, project.DirectoryPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected project directory.");
            string family = await ShellIntegration.Family(project);
            if (!string.IsNullOrWhiteSpace(family))
            {
                await Task.Run(() => ShellIntegration.RollbackInstall(project, family));
                if (!string.IsNullOrWhiteSpace(await ShellIntegration.Family(project)))
                    throw new IOException("Package removal failed.");
            }
            if (Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
                Directory.Delete(folder, true);
        }

        void ReportPinFailure(Exception ex)
        {
            const string text = "固定未完成。请根据提示处理后再试。";
            SetStatus(text);
            string message = UiText.Get(text) + "\r\n\r\n" + ex.Message;
            MessageBox.Show(this, message, "TileGenie", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            LogError(text, ex);
        }
        void LogError(string text, Exception ex)
        {
            try
            {
                Directory.CreateDirectory(root);
                File.AppendAllText(Path.Combine(root, "errors.log"),
                    DateTime.Now.ToString("s") + " " + text + Environment.NewLine + ex + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
