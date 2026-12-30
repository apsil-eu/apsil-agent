using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Apsil.Agent.Common;

namespace Apsil.Agent.App
{
    /// <summary>
    /// Centralized safe launcher around <see cref="Process.Start(ProcessStartInfo)"/> enforcing
    /// strict scheme/extension/path allowlists (HTTPS URLs or local non-UNC, non-reparse docs/folders),
    /// safe Explorer ArgumentList invocation, and concise FR/EN errors without leaking full user paths.
    /// </summary>
    public static class ProcessLauncher
    {
        private static readonly HashSet<string> AllowedLocalExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".html", ".htm", ".md", ".txt", ".json", ".log", ".apreplay"
        };

        public static bool TryOpenShell(
            string target,
            string lang,
            out string errorMessage,
            Func<ProcessStartInfo, bool> starter = null)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                errorMessage = FormatError(lang, "empty", null);
                Trace.WriteLine("[ProcessLauncher] " + errorMessage);
                return false;
            }

            string trimmed = target.Trim();
            string validatedTarget;
            if (!TryValidateShellTarget(trimmed, out validatedTarget))
            {
                errorMessage = FormatError(lang, "blocked_target", SafeLogLabel(trimmed));
                Trace.WriteLine("[ProcessLauncher] Blocked shell target: " + SafeLogLabel(trimmed));
                return false;
            }

            ProcessStartInfo psi = new ProcessStartInfo(validatedTarget)
            {
                UseShellExecute = true
            };
            return TryLaunch(psi, lang, out errorMessage, starter);
        }

        public static bool TryRevealInExplorer(
            string filePath,
            string lang,
            out string errorMessage,
            Func<ProcessStartInfo, bool> starter = null)
        {
            string fullPath;
            if (!TryValidateLocalPath(filePath, out fullPath) || !File.Exists(fullPath) || IsReparsePoint(fullPath))
            {
                errorMessage = FormatError(lang, "missing_file", SafeLogLabel(filePath));
                Trace.WriteLine("[ProcessLauncher] Explorer reveal rejected: " + SafeLogLabel(filePath));
                return false;
            }

            ProcessStartInfo psi = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = false
            };
            psi.ArgumentList.Add("/select," + fullPath);
            return TryLaunch(psi, lang, out errorMessage, starter);
        }

        public static bool TryOpenFolder(
            string directoryPath,
            string lang,
            out string errorMessage,
            bool createIfMissing = true,
            Func<ProcessStartInfo, bool> starter = null)
        {
            string fullPath;
            if (!TryValidateLocalPath(directoryPath, out fullPath))
            {
                errorMessage = FormatError(lang, "blocked_target", SafeLogLabel(directoryPath));
                Trace.WriteLine("[ProcessLauncher] Folder open rejected: " + SafeLogLabel(directoryPath));
                return false;
            }

            if (IsReparsePoint(fullPath))
            {
                errorMessage = FormatError(lang, "blocked_target", SafeLogLabel(fullPath));
                Trace.WriteLine("[ProcessLauncher] Refused reparse-point folder: " + SafeLogLabel(fullPath));
                return false;
            }

            try
            {
                if (createIfMissing && !Directory.Exists(fullPath))
                {
                    Directory.CreateDirectory(fullPath);
                }
            }
            catch (Exception ex)
            {
                errorMessage = FormatError(lang, "io", SecretRedactor.SafeErrorMessage(ex));
                Trace.WriteLine("[ProcessLauncher] Folder create failed: " + SafeLogLabel(fullPath));
                return false;
            }

            return TryOpenShell(fullPath, lang, out errorMessage, starter);
        }

        public static bool TryLaunch(
            ProcessStartInfo psi,
            string lang,
            out string errorMessage,
            Func<ProcessStartInfo, bool> starter = null)
        {
            errorMessage = null;
            if (psi == null || string.IsNullOrWhiteSpace(psi.FileName))
            {
                errorMessage = FormatError(lang, "empty", null);
                Trace.WriteLine("[ProcessLauncher] " + errorMessage);
                return false;
            }

            try
            {
                if (starter != null)
                {
                    if (!starter(psi))
                    {
                        errorMessage = FormatError(lang, "launch_false", SafeLogLabel(psi.FileName));
                        Trace.WriteLine("[ProcessLauncher] Starter returned false for " + SafeLogLabel(psi.FileName));
                        return false;
                    }
                    return true;
                }

                using (Process proc = Process.Start(psi))
                {
                    return proc != null || psi.UseShellExecute;
                }
            }
            catch (Win32Exception ex)
            {
                errorMessage = FormatError(lang, "win32", SecretRedactor.SafeErrorMessage(ex));
                Trace.WriteLine("[ProcessLauncher] Win32Exception for " + SafeLogLabel(psi.FileName));
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = FormatError(lang, "generic", SecretRedactor.SafeErrorMessage(ex));
                Trace.WriteLine("[ProcessLauncher] Launch error for " + SafeLogLabel(psi.FileName));
                return false;
            }
        }

        private static bool TryValidateShellTarget(string trimmed, out string validated)
        {
            validated = null;
            if (string.IsNullOrWhiteSpace(trimmed)) return false;

            if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Uri httpsUri;
                if (Uri.TryCreate(trimmed, UriKind.Absolute, out httpsUri) &&
                    string.Equals(httpsUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(httpsUri.Host) &&
                    string.IsNullOrEmpty(httpsUri.UserInfo))
                {
                    validated = httpsUri.AbsoluteUri;
                    return true;
                }
                return false;
            }

            if (trimmed.IndexOf("://", StringComparison.Ordinal) >= 0) return false;

            string fullPath;
            if (!TryValidateLocalPath(trimmed, out fullPath)) return false;
            if (IsReparsePoint(fullPath)) return false;

            if (Directory.Exists(fullPath))
            {
                validated = fullPath;
                return true;
            }
            if (File.Exists(fullPath))
            {
                string ext = Path.GetExtension(fullPath);
                if (!string.IsNullOrEmpty(ext) && AllowedLocalExtensions.Contains(ext))
                {
                    validated = fullPath;
                    return true;
                }
            }
            return false;
        }

        private static bool TryValidateLocalPath(string rawPath, out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrWhiteSpace(rawPath)) return false;
            string t = rawPath.Trim();
            if (t.StartsWith(@"\\", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal))
                return false;
            // Reject URI schemes such as file:, ms-msdt:, javascript:, cmd:
            int colonIdx = t.IndexOf(':');
            if (colonIdx >= 0 && !(colonIdx == 1 && ((t[0] >= 'A' && t[0] <= 'Z') || (t[0] >= 'a' && t[0] <= 'z')) && t.Length > 2 && (t[2] == '\\' || t[2] == '/')))
                return false;
            if (!Path.IsPathRooted(t)) return false;
            try
            {
                fullPath = Path.GetFullPath(t);
                if (fullPath.StartsWith(@"\\", StringComparison.Ordinal)) return false;
                return true;
            }
            catch { return false; }
        }

        private static bool IsReparsePoint(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return false;
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch { return true; }
        }

        private static string SafeLogLabel(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string t = raw.Trim();
            Uri u;
            if (t.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(t, UriKind.Absolute, out u))
                return u.GetLeftPart(UriPartial.Authority);
            int schemeIdx = t.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx > 0) return t.Substring(0, schemeIdx + 3) + "...";
            try { return Path.GetFileName(t.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)); }
            catch { return "target"; }
        }

        private static string FormatError(string lang, string reason, string detail)
        {
            bool fr = string.Equals(UiStrings.NormalizeLang(lang), "fr", StringComparison.OrdinalIgnoreCase);
            string safeDetail = string.IsNullOrWhiteSpace(detail) ? string.Empty : (" (" + detail + ")");
            switch (reason)
            {
                case "empty":
                    return fr
                        ? "Impossible d'ouvrir la cible : chemin ou URL vide."
                        : "Unable to open target: empty path or URL.";
                case "blocked_target":
                    return fr
                        ? "Cible refusée pour des raisons de sécurité" + safeDetail
                        : "Target rejected for security reasons" + safeDetail;
                case "missing_file":
                    return fr
                        ? "Fichier introuvable dans l'Explorateur" + safeDetail
                        : "File not found for Explorer" + safeDetail;
                case "win32":
                    return fr
                        ? "Échec d'ouverture du programme système" + safeDetail
                        : "Failed to launch system handler" + safeDetail;
                case "io":
                    return fr
                        ? "Impossible de préparer le dossier cible" + safeDetail
                        : "Unable to prepare target folder" + safeDetail;
                case "launch_false":
                    return fr
                        ? "Le système n'a pas pu ouvrir la cible" + safeDetail
                        : "The system could not open the target" + safeDetail;
                default:
                    return fr
                        ? "Erreur lors de l'ouverture externe" + safeDetail
                        : "Error while opening external target" + safeDetail;
            }
        }
    }
}
