using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WindowsMender
{
    public partial class MainWindow : Window
    {
        private bool _busy;
        private string _readyStatus = "Status: Ready.";
        private Button[] _actionButtons = Array.Empty<Button>();

        public MainWindow()
        {
            InitializeComponent();
            _actionButtons = new[] { BtnCheckServices, BtnShowFailures, BtnCheckReboot, BtnClearCaches, BtnForceDetection, BtnStoreRepair };
            CheckAdminStatus();
        }

        private void CheckAdminStatus()
        {
            if (!IsAdministrator())
            {
                Log("[!] WARNING: Not running as Administrator. DISM and Service repairs require elevation.\n");
                _readyStatus = "Status: Running standard user mode.";
                TxtStatus.Text = _readyStatus;
                BtnElevate.Visibility = Visibility.Visible;
            }
            else
            {
                Log("[+] Administrative privileges confirmed.\n");
                _readyStatus = "Status: Ready (Administrator mode active).";
                TxtStatus.Text = _readyStatus;
                BtnElevate.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnElevate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var exePath = Process.GetCurrentProcess().MainModule?.FileName;
                if (exePath != null)
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        UseShellExecute = true,
                        Verb = "runas"
                    };
                    Process.Start(psi)?.Dispose();
                    Application.Current.Shutdown();
                }
            }
            catch (Exception ex)
            {
                Log($"[!] Failed to restart as administrator: {ex.Message}");
            }
        }

        // Safe to call from any thread.
        private void Log(string message)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(() => Log(message));
                return;
            }
            TxtOutput.AppendText(message + "\n");
            TxtOutput.ScrollToEnd();
        }

        private void SetButtonsEnabled(bool enabled)
        {
            foreach (var button in _actionButtons) button.IsEnabled = enabled;
        }

        private async Task RunExclusiveAsync(Func<Task> action)
        {
            if (_busy) return;
            _busy = true;
            SetButtonsEnabled(false);
            TxtStatus.Text = "Status: Working...";
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Log($"[!] Unexpected error: {ex.Message}");
            }
            finally
            {
                _busy = false;
                SetButtonsEnabled(true);
                TxtStatus.Text = _readyStatus;
            }
        }

        private bool RequireAdmin()
        {
            if (IsAdministrator()) return true;
            Log("[!] Administrator rights are required. Click 'Restart as Administrator' first.");
            return false;
        }

        private async void BtnCheckServices_Click(object sender, RoutedEventArgs e)
        {
            await RunExclusiveAsync(async () =>
            {
                Log("\n--- Checking Windows Update Services ---");
                string[] services = { "wuauserv", "bits", "cryptsvc", "msiserver" };
                var lines = await Task.Run(() =>
                {
                    var result = new List<string>();
                    foreach (string svcName in services)
                    {
                        try
                        {
                            using ServiceController sc = new ServiceController(svcName);
                            result.Add($"{svcName} : {sc.Status} ({sc.StartType})");
                        }
                        catch (Exception ex)
                        {
                            result.Add($"{svcName} : Error ({ex.Message})");
                        }
                    }
                    if (IsWindowsUpdateBlocked(out string why))
                    {
                        result.Add($"[!] Windows Update looks blocked: {why}.");
                        result.Add("[!] A tool like Windows Update Blocker (WUB) may be on.");
                    }
                    return result;
                });
                foreach (string line in lines) Log(line);
            });
        }

        private async void BtnShowFailures_Click(object sender, RoutedEventArgs e)
        {
            await RunExclusiveAsync(async () =>
            {
                Log("\n--- Recent Update Failures ---");
                var lines = await Task.Run(() =>
                {
                    var result = new List<string>();
                    try
                    {
                        using EventLog log = new EventLog("System");
                        int count = 0;
                        for (int i = log.Entries.Count - 1; i >= 0 && count < 5; i--)
                        {
                            EventLogEntry entry = log.Entries[i];
                            if (entry.Source == "Microsoft-Windows-WindowsUpdateClient")
                            {
                                result.Add($"{entry.TimeWritten}: ID {entry.InstanceId} - {entry.Message}");
                                count++;
                            }
                        }
                        if (count == 0) result.Add("No recent Windows Update events found.");
                    }
                    catch (Exception ex)
                    {
                        result.Add($"Error reading event logs: {ex.Message}");
                    }
                    return result;
                });
                foreach (string line in lines) Log(line);
            });
        }

        private void BtnCheckReboot_Click(object sender, RoutedEventArgs e)
        {
            Log("\n--- Pending Reboot Check ---");
            bool pendingCBS, pendingWU;
            using (RegistryKey? cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
                pendingCBS = cbs != null;
            using (RegistryKey? wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                pendingWU = wu != null;

            if (pendingCBS || pendingWU)
                Log("[!] A pending reboot is detected on this system.");
            else
                Log("[+] No pending reboot detected.");
        }

        private async void BtnClearCaches_Click(object sender, RoutedEventArgs e)
        {
            await RunExclusiveAsync(async () =>
            {
                Log("\n--- Clearing SoftwareDistribution & Catroot2 ---");
                if (!RequireAdmin()) return;

                List<string> stuck = await ToggleServicesAsync(false);
                if (stuck.Count > 0)
                {
                    Log($"[!] Could not stop: {string.Join(", ", stuck)}. Close other update tools and try again.");
                    await ToggleServicesAsync(true);
                    return;
                }

                string sysRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
                string sdPath = Path.Combine(sysRoot, "SoftwareDistribution");
                string catPath = Path.Combine(sysRoot, "System32", "Catroot2");

                try
                {
                    await Task.Run(() =>
                    {
                        ClearFolder(sdPath);
                        ClearFolder(catPath);
                    });
                }
                finally
                {
                    await ToggleServicesAsync(true);
                }

                Log("Cache clear finished. Restart your PC before you scan for updates again.");
            });
        }

        private void ClearFolder(string path)
        {
            string bak = path + ".bak";
            string name = Path.GetFileName(path);
            try
            {
                if (!Directory.Exists(path))
                {
                    Log($"[-] {name} not found, skipped.");
                    return;
                }
                if (Directory.Exists(bak)) Directory.Delete(bak, true);
                else if (File.Exists(bak)) File.Delete(bak);
                Directory.Move(path, bak);
                Log($"[+] Cleared {name} (renamed to {name}.bak).");
            }
            catch (Exception ex)
            {
                Log($"[!] Could not clear {name}: {ex.Message}");
            }
        }

        private async void BtnForceDetection_Click(object sender, RoutedEventArgs e)
        {
            await RunExclusiveAsync(async () =>
            {
                Log("\n--- Forcing Update Detection ---");
                if (IsWindowsUpdateBlocked(out string why))
                {
                    Log($"[!] Windows Update looks blocked: {why}.");
                    Log("[!] A tool like Windows Update Blocker (WUB) may be on. Turn updates back on, then try again.");
                    return;
                }
                if (!RequireAdmin()) return;

                try
                {
                    bool started = await Task.Run(() =>
                    {
                        Type? comType = Type.GetTypeFromProgID("Microsoft.Update.AutoUpdate");
                        if (comType == null) return false;
                        object instance = Activator.CreateInstance(comType)!;
                        try
                        {
                            ((dynamic)instance).DetectNow();
                        }
                        finally
                        {
                            Marshal.FinalReleaseComObject(instance);
                        }
                        return true;
                    });
                    if (started)
                    {
                        Log("[+] Scan started through the Windows Update Agent. A scan takes a few minutes. Check Windows Update settings for the result.");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Log($"[!] Windows Update Agent could not start a scan: {ex.Message}");
                }

                try
                {
                    string usoPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "UsoClient.exe");
                    using (Process? proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = usoPath,
                        Arguments = "StartScan",
                        WorkingDirectory = Path.GetDirectoryName(usoPath)!,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }))
                    {
                        if (proc != null) await proc.WaitForExitAsync();
                    }
                    Log("[+] UsoClient scan command sent.");
                }
                catch (Exception ex)
                {
                    Log($"[!] Could not start a scan: {ex.Message}");
                }
            });
        }

        private async void BtnStoreRepair_Click(object sender, RoutedEventArgs e)
        {
            await RunExclusiveAsync(async () =>
            {
                Log("\n--- Running DISM Component Store Repair ---");
                Log("[!] Note: This may take several minutes depending on system health, corruption level, and storage drive speed.");

                if (!RequireAdmin()) return;

                try
                {
                    Log("[1/3] Stopping update services...");
                    await ToggleServicesAsync(false);

                    Log("[2/3] Executing DISM /Online /Cleanup-Image /RestoreHealth...");
                    await ExecuteProcessAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth");
                }
                catch (Exception ex)
                {
                    Log($"[!] Process execution error: {ex.Message}");
                }
                finally
                {
                    Log("[3/3] Restarting update services...");
                    await ToggleServicesAsync(true);
                    Log("Repair sequence completed. Please reboot your PC.");
                }
            });
        }

        private Task<List<string>> ToggleServicesAsync(bool start) => Task.Run(() =>
        {
            var failed = new List<string>();
            string[] services = { "wuauserv", "bits", "cryptsvc" };
            foreach (string name in services)
            {
                try
                {
                    using ServiceController sc = new ServiceController(name);
                    if (start)
                    {
                        if (sc.StartType == ServiceStartMode.Disabled)
                        {
                            Log($"[!] {name} is disabled, so it was not started.");
                            continue;
                        }
                        if (sc.Status != ServiceControllerStatus.Running)
                        {
                            sc.Start();
                            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                        }
                    }
                    else if (sc.Status != ServiceControllerStatus.Stopped)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                    }
                }
                catch (Exception ex)
                {
                    Log($"[!] {name}: {ex.Message}");
                    failed.Add(name);
                }
            }
            return failed;
        });

        private static int? GetServiceStartValue(string name)
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
            return key?.GetValue("Start") as int?;
        }

        // Checks only items that stop a manual scan. "bits" or NoAutoUpdate do not block a scan.
        private static bool IsWindowsUpdateBlocked(out string reason)
        {
            var reasons = new List<string>();
            if (GetServiceStartValue("wuauserv") == 4)
                reasons.Add("the wuauserv service is disabled");
            using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate"))
            {
                if (key?.GetValue("DisableWindowsUpdateAccess") is int disable && disable != 0)
                    reasons.Add("policy DisableWindowsUpdateAccess is set");
                else if (key?.GetValue("WUServer") is string server && (server.Contains("127.0.0.1") || server.Contains("localhost")))
                    reasons.Add("updates are sent to a local server");
            }
            reason = string.Join("; ", reasons);
            return reasons.Count > 0;
        }

        private bool IsAdministrator()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private async Task ExecuteProcessAsync(string fileName, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (Process proc = new Process { StartInfo = psi })
            {
                proc.OutputDataReceived += (s, ev) =>
                {
                    if (ev.Data != null)
                        Log(ev.Data);
                };
                proc.ErrorDataReceived += (s, ev) =>
                {
                    if (ev.Data != null)
                        Log(ev.Data);
                };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                await proc.WaitForExitAsync();
                proc.WaitForExit(); // Flush remaining async output.
            }
        }
    }
}
