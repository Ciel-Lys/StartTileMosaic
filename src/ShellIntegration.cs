using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.AppService;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace TileMosaic
{
    public static class ShellIntegration
    {
        public static Task<bool> InitializeRotation(string family) { return InitializeRotation(family, false); }

        internal static async Task<bool> InitializeRotation(string family, bool renewOnly)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
            {
                // On Windows 10 a second request may reach a service that is still
                // shutting down. Reconnect only on transport failure, within one deadline.
                for (int attempt = 0; ; attempt++)
                {
                    bool? result = await RequestRotation(family, renewOnly, timeout.Token);
                    if (result.HasValue) return result.Value;
                    if (attempt == 2)
                        throw new InvalidOperationException("Rotation service: " + AppServiceResponseStatus.Failure);
                    await Task.Delay(attempt == 0 ? 500 : 1500, timeout.Token);
                }
            }
        }

        static async Task<bool?> RequestRotation(string family, bool renewOnly, CancellationToken token)
        {
            using (var connection = new AppServiceConnection())
            {
                connection.PackageFamilyName = family;
                connection.AppServiceName = TileRuntime.RotationServiceName;
                var status = await WaitForOperation(connection.OpenAsync(), token);
                if (status != AppServiceConnectionStatus.Success)
                    throw new InvalidOperationException("Rotation service: " + status);
                var request = new ValueSet();
                if (renewOnly) request.Add("renewOnly", true);
                var response = await WaitForOperation(connection.SendMessageAsync(request), token);
                if (response.Status == AppServiceResponseStatus.Failure) return null;
                if (response.Status != AppServiceResponseStatus.Success)
                    throw new InvalidOperationException("Rotation service: " + response.Status);
                var message = response.Message;
                object state, error;
                if (message.TryGetValue("state", out state))
                {
                    if (Equals(state, "ready")) return true;
                    if (Equals(state, "scheduled")) return false;
                }
                throw new InvalidOperationException(message.TryGetValue("error", out error)
                    ? Convert.ToString(error) : "Invalid rotation service response.");
            }
        }
        static async Task<T> WaitForOperation<T>(IAsyncOperation<T> operation, CancellationToken timeout)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (timeout.Register(delegate { completion.TrySetCanceled(); }))
            {
                operation.Completed = delegate(IAsyncOperation<T> finished, AsyncStatus status) {
                    if (status == AsyncStatus.Canceled) { completion.TrySetCanceled(); return; }
                    try { completion.TrySetResult(finished.GetResults()); }
                    catch (Exception ex) { completion.TrySetException(ex); }
                };
                return await completion.Task;
            }
        }
        static string Quote(string s) { return "'" + s.Replace("'", "''") + "'"; }
        internal static string PowerShellPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"); }
        }
        public static async Task<string> PowerShell(string script)
        {
            string wrapped = "$ErrorActionPreference='Stop'; [Console]::OutputEncoding=New-Object System.Text.UTF8Encoding; try { " + script + " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
            var info = new ProcessStartInfo(PowerShellPath, "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped))) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            using (var process = new Process { StartInfo = info })
            {
                process.Start(); Task<string> output = process.StandardOutput.ReadToEndAsync(), error = process.StandardError.ReadToEndAsync();
                await Task.Run(() => process.WaitForExit());
                string result = await output, errors = await error;
                if (process.ExitCode != 0) throw new InvalidOperationException(errors.Trim().Length > 0 ? errors.Trim() : result.Trim());
                return result.Trim();
            }
        }
        public static async Task<string> Install(Project p, X509Certificate2 signer)
        {
            p.Validate();
            if (!LocalSigning.IsTrusted(signer))
                throw new InvalidOperationException(UiText.Get("无法信任本机签名证书。请检查管理员权限。"));
            string manifest = PackageBuilder.PrepareRegistration(p);
            string signedPackage = Path.Combine(p.DirectoryPath, Guid.NewGuid().ToString("N") + ".msix");
            try
            {
                await Task.Run(delegate {
                    MsixPackage.Pack(manifest, signedPackage);
                    MsixPackage.Sign(signedPackage, signer);
                });
                return await PowerShell("Add-AppxPackage -Path " + Quote(signedPackage) +
                    " -ErrorAction Stop; $p=Get-AppxPackage -Name " + Quote(p.PackageName) +
                    "; if (!$p) { throw " + Quote(UiText.Get("安装后的包不存在。")) + " }; $p.PackageFamilyName");
            }
            finally
            {
                try { File.Delete(signedPackage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        public static Task<string> Family(Project p)
        { p.Validate(); return PowerShell("(Get-AppxPackage -Name " + Quote(p.PackageName) + ").PackageFamilyName"); }
        public static async Task<string> Uninstall(Project p)
        {
            p.Validate();
            // All generated packages use the same manifest publisher (CN=TileMosaic.Local).
            // Its publisher ID is stable even if Windows already removed the package.
            StartPinning.RemovePins(p, p.PackageName + "_xybhvjrwh6328");
            return await RemovePackage(p);
        }

        internal static Task<string> RollbackInstall(Project p, string family)
        {
            p.Validate();
            try { StartPinning.RemovePins(p, family); }
            catch (Exception error) { Trace.WriteLine(error); }
            return RemovePackage(p);
        }

        static Task<string> RemovePackage(Project p)
        {
            return PowerShell("Get-AppxPackage -Name " + Quote(p.PackageName) + " | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName -ErrorAction Stop }");
        }
    }
}
