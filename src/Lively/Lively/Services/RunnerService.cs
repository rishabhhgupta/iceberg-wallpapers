using Lively.Common.Helpers;
using Lively.Common.Helpers.Pinvoke;
using Lively.Common.Services;
using Lively.Core.Display;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using UAC = UACHelper.UACHelper;

namespace Lively.Services
{
    public class RunnerService : IRunnerService
    {
        private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
        private Process processUI;
        private bool disposedValue;
        private readonly IDisplayManager displayManager;
        private bool _isFirstRun = true;
        private NativeMethods.RECT prevWindowRect = new() { Left = 50, Top = 50, Right = 925, Bottom = 925 };
        private readonly string fileName, workingDirectory;

        public RunnerService(IDisplayManager displayManager)
        {
            this.displayManager = displayManager;

            if (UAC.IsElevated)
            {
                //Ref: https://github.com/rocksdanister/lively/issues/1060
                Logger.Warn("Process is running elevated, UI may not function properly.");
            }

            var packagedPath = Path.Combine(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\")), "Iceberg.UI.exe");
            var unpackagedPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins", "UI", "Iceberg.UI.exe");
            var localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Iceberg.UI.exe");

            if (PackageUtil.IsRunningAsPackaged || File.Exists(packagedPath))
            {
                fileName = packagedPath;
                workingDirectory = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\"));
            }
            else if (File.Exists(unpackagedPath))
            {
                fileName = unpackagedPath;
                workingDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins", "UI");
            }
            else if (File.Exists(localPath))
            {
                fileName = localPath;
                workingDirectory = AppDomain.CurrentDomain.BaseDirectory;
            }
            else
            {
                fileName = unpackagedPath;
                workingDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins", "UI");
            }
        }

        public void ShowUI()
        {
            ShowUI(null, "WM SHOW");
        }

        /// <summary>
        /// Starts the UI without taking the screen, so wallpaper rotation keeps
        /// running after a log-in without a window popping up.
        /// </summary>
        public void ShowUIMinimized()
        {
            if (processUI != null) return;

            ShowUI("--icebergMinimized true", null);
        }

        public void ShowAppUpdatePage()
        {
            ShowUI("--appUpdate true", "LM SHOWAPPUPDATEPAGE");
        }

        private void WriteUiCommand(string cmd)
        {
            var proc = processUI;
            if (proc is null || string.IsNullOrEmpty(cmd))
                return;

            try
            {
                if (!proc.HasExited)
                {
                    proc.StandardInput.WriteLine(cmd);
                }
            }
            catch (Exception e)
            {
                Logger.Warn($"WriteUiCommand('{cmd}') failed: {e.Message}");
            }
        }

        public void RotateWallpaperNow()
        {
            if (processUI == null || processUI.HasExited)
            {
                ShowUIMinimized();
            }
            WriteUiCommand("LM ROTATENOW");
        }

        public void ShowCustomisWallpaperePanel()
        {
            // We want a simpler impl here since this has only one specific use.
            if (processUI is null || processUI.HasExited)
            {
                try
                {
                    var proc = new Process
                    {
                        StartInfo = new ProcessStartInfo
                        {
                            FileName = fileName,
                            UseShellExecute = false,
                            Arguments = "--trayWidget true",
                            WorkingDirectory = workingDirectory,
                        },
                    };
                    proc.Start();
                }
                catch (Exception e)
                {
                    Logger.Error(e);
                }
            }
            else
            {
                WriteUiCommand("LM SHOWCUSTOMISEPANEL");
            }
        }

        public void RestartUI(string startArgs = null)
        {
            if (processUI != null)
            {
                try
                {
                    processUI.Exited -= Proc_UI_Exited;
                    processUI.OutputDataReceived -= Proc_OutputDataReceived;
                    NativeMethods.GetWindowRect(processUI.MainWindowHandle, out prevWindowRect);
                    if (!processUI.Responding || !processUI.CloseMainWindow() || !processUI.WaitForExit(500))
                    {
                        processUI.Kill();
                    }
                    processUI.Dispose();
                }
                catch (Exception e)
                {
                    Logger.Error(e);
                }
                finally
                {
                    processUI = null;
                }
            }
            ShowUI(startArgs, null);
        }

        public void CloseUI()
        {
            if (processUI == null)
                return;

            try
            {
                NativeMethods.GetWindowRect(processUI.MainWindowHandle, out prevWindowRect);
                if (!processUI.Responding || !processUI.CloseMainWindow() || !processUI.WaitForExit(3500))
                {
                    processUI.Kill();
                }
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
        }

        public void SaveRectUI()
        {
            if (processUI == null)
                return;

            NativeMethods.GetWindowRect(processUI.MainWindowHandle, out prevWindowRect);
        }

        public void SetBusyUI(bool isBusy) => WriteUiCommand(isBusy ? "LM SHOWBUSY" : "LM HIDEBUSY");

        public IntPtr HwndUI => processUI?.MainWindowHandle ?? IntPtr.Zero;

        public bool IsVisibleUI =>
            processUI != null && NativeMethods.IsWindowVisible(processUI.MainWindowHandle);

        private void ShowUI(string startArgs, string wmArgs)
        {
            if (processUI != null && !processUI.HasExited)
            {
                WriteUiCommand(wmArgs);
            }
            else
            {
                try
                {
                    processUI = new Process
                    {
                        StartInfo = new ProcessStartInfo
                        {
                            FileName = fileName,
                            RedirectStandardInput = true,
                            RedirectStandardOutput = false,
                            RedirectStandardError = false,
                            UseShellExecute = false,
                            Arguments = startArgs ?? string.Empty,
                            WorkingDirectory = workingDirectory,
                        },
                        EnableRaisingEvents = true
                    };
                    processUI.Exited += Proc_UI_Exited;
                    processUI.OutputDataReceived += Proc_OutputDataReceived;
                    processUI.Start();
                    //winui writing debug information into output stream :/
                    //processUI.BeginOutputReadLine();
                    //processUI.BeginErrorReadLine();
                }
                catch (Exception e)
                {
                    Logger.Error(e);
                    processUI = null;
                    _ = MessageBox.Show($"{Properties.Resources.LivelyExceptionGeneral}\nEXCEPTION:\n{e.Message}",
                        Properties.Resources.TextError,
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }

                if (!_isFirstRun)
                {
                    try
                    {
                        SetWindowRect(processUI, prevWindowRect);
                    }
                    catch (Exception ie)
                    {
                        Logger.Error($"Failed to restore windowrect: {ie.Message}");
                    }
                }
                _isFirstRun = false;
            }
        }

        private void Proc_OutputDataReceived(object sender, DataReceivedEventArgs e)
        {
            //When the redirected stream is closed, a null line is sent to the event handler.
            if (!string.IsNullOrEmpty(e.Data))
            {
                //Ref: https://github.com/cyanfish/grpc-dotnet-namedpipes/issues/8
                Logger.Info($"UI: {e.Data}");
            }
        }

        private void Proc_UI_Exited(object sender, EventArgs e)
        {
            processUI.Exited -= Proc_UI_Exited;
            processUI.OutputDataReceived -= Proc_OutputDataReceived;
            processUI.Dispose();
            processUI = null;
        }

        #region helpers

        private void SetWindowRect(Process proc, NativeMethods.RECT rect)
        {
            if (proc == null)
                throw new ArgumentNullException(nameof(proc));

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!proc.HasExited && DateTime.UtcNow < deadline)
            {
                try
                {
                    proc.WaitForInputIdle(250);
                    proc.Refresh();
                    if (proc.MainWindowHandle != IntPtr.Zero)
                        break;
                }
                catch
                {
                    break;
                }
            }

            if (proc.HasExited || proc.MainWindowHandle == IntPtr.Zero)
                return;

            NativeMethods.SetWindowPos(proc.MainWindowHandle,
                0,
                rect.Left,
                rect.Top,
                (rect.Right - rect.Left),
                (rect.Bottom - rect.Top),
                (int)NativeMethods.SetWindowPosFlags.SWP_SHOWWINDOW);

            //Display disconnected fallback.
            if (!IsOnScreen(proc.MainWindowHandle))
            {
                NativeMethods.SetWindowPos(proc.MainWindowHandle,
                         0,
                         displayManager.PrimaryDisplayMonitor.Bounds.Left + 50,
                         displayManager.PrimaryDisplayMonitor.Bounds.Top + 50,
                         0,
                         0,
                         (int)NativeMethods.SetWindowPosFlags.SWP_NOSIZE);
            }
        }

        /// <summary>
        /// Checks if Window is fully outside screen region.
        /// </summary>
        private bool IsOnScreen(IntPtr hwnd)
        {
            if (NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT winRect) != 0)
            {
                var rect = new Rectangle(
                    winRect.Left,
                    winRect.Top,
                    (winRect.Right - winRect.Left),
                    (winRect.Bottom - winRect.Top));
                return displayManager.DisplayMonitors.Any(s => s.WorkingArea.IntersectsWith(rect));
            }
            return false;
        }

        #endregion //helpers

        #region dispose

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    try
                    {
                        processUI?.Kill();
                    }
                    catch { }
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~RunnerService()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        #endregion //dispose
    }
}
