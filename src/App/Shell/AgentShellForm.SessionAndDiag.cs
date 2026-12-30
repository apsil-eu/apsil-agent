using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Apsil.Agent.App.Views;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Shell
{
    public sealed partial class AgentShellForm
    {
        private void OnCreateSessionFolderRequested(FlightLogEntry entry)
        {
            if (entry == null) return;
            string obsDir = _config.Output != null ? _config.Output.ObsVideoFolder : string.Empty;
            string alias = _config.Output != null ? _config.Output.LocalPlayerAlias : string.Empty;
            string targetRoot = ObsSessionBridge.ResolveDefaultSessionsRoot(entry);
            Task.Run(delegate
            {
                List<ObsVideoMatch> preMatches = ObsSessionBridge.FindMatchingVideos(entry, obsDir);
                long totalVideoBytes = 0;
                bool anyNeedsCopy = false;
                for (int i = 0; i < preMatches.Count; i++)
                {
                    totalVideoBytes += Math.Max(0L, preMatches[i].SizeBytes);
                    if (!ObsSessionBridge.CanHardLinkBetween(preMatches[i].FilePath, targetRoot))
                    {
                        anyNeedsCopy = true;
                    }
                }
                bool isOneDrive = !string.IsNullOrEmpty(targetRoot) &&
                                  targetRoot.IndexOf("OneDrive", StringComparison.OrdinalIgnoreCase) >= 0;
                bool needsPrompt = totalVideoBytes > 100L * 1024L * 1024L && (anyNeedsCopy || isOneDrive);

                Action<bool> runBuild = delegate(bool showBusyToast)
                {
                    if (showBusyToast) ShowOverlayToast(T("replays_session_creating_toast"));
                    Task.Run(delegate
                    {
                        SessionFolderBuildResult res = ObsSessionBridge.CreateSessionFolder(entry, obsDir, targetRoot, alias);
                        BeginSafe(delegate
                        {
                            if (res != null && res.Success)
                            {
                                string openErr;
                                ProcessLauncher.TryOpenFolder(res.FolderPath, _lang, out openErr);
                                if (res.ReusedExisting)
                                {
                                    ShowOverlayToast(T("replays_session_reused_toast"));
                                }
                                else
                                {
                                    string detail;
                                    if (!string.IsNullOrEmpty(res.VideoFileName) && res.VideoOffsetMs.HasValue)
                                    {
                                        detail = string.Format(CultureInfo.InvariantCulture, T("replays_session_created_with_vid"), res.VideoFileName, res.VideoOffsetMs.Value);
                                        if (res.HardLinkedVideoCount > 0 && res.CopiedVideoBytes == 0)
                                        {
                                            detail += " — " + T("replays_session_created_hardlink");
                                        }
                                    }
                                    else
                                    {
                                        detail = T("replays_session_created_no_vid");
                                    }
                                    string msg = string.Format(CultureInfo.InvariantCulture, T("replays_session_created_msg"), Path.GetFileName(res.FolderPath), detail);
                                    MessageBox.Show(this, msg, T("replays_session_created_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                                }
                            }
                            else
                            {
                                MessageBox.Show(this, res != null ? res.Error : "error", T("replays_session_created_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        });
                    });
                };

                if (needsPrompt)
                {
                    BeginSafe(delegate
                    {
                        string sizeText = ReplaysView.FormatBytes(totalVideoBytes, _lang);
                        string warnFmt = isOneDrive ? T("replays_session_onedrive_confirm_msg") : T("replays_session_copy_confirm_msg");
                        string warnMsg = string.Format(CultureInfo.InvariantCulture, warnFmt, sizeText, targetRoot);
                        if (MessageBox.Show(this, warnMsg, T("replays_session_copy_confirm_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                            return;
                        runBuild(anyNeedsCopy);
                    });
                }
                else
                {
                    runBuild(anyNeedsCopy && totalVideoBytes > 50L * 1024L * 1024L);
                }
            });
        }

        private void OnExportDiagnosticClick(object s, EventArgs e)
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            using (SaveFileDialog sfd = new SaveFileDialog
            {
                FileName = "apsil_diagnostic_" + stamp + ".txt",
                Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*",
                DefaultExt = "txt",
                AddExtension = true
            })
            {
                string outDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
                if (Directory.Exists(outDir)) sfd.InitialDirectory = outDir;
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string bundle = DiagnosticLogger.BuildDiagnosticBundleText(
                        _config,
                        _pipeline.CurrentSnapshot,
                        Extensions.ExtensionRegistry.GetCapabilitiesLine());
                    File.WriteAllText(sfd.FileName, bundle, new UTF8Encoding(false));
                    MessageBox.Show(this, T("diag_export_saved") + Path.GetFileName(sfd.FileName), T("diag_export_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.Error("DiagExport", "Failed to write diagnostic bundle", ex);
                    MessageBox.Show(this, SecretRedactor.SafeErrorMessage(ex), T("diag_export_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
    }
}
