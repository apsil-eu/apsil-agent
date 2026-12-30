using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Apsil.Agent.Common
{
    public sealed class AccountConfig
    {
        private string _refreshToken = string.Empty;
        private string _rawProtectedRefreshToken = string.Empty;

        public string ApiBaseUrl { get; set; }
        public string DeviceId { get; set; }
        public string DisplayName { get; set; }

        public string RefreshToken
        {
            get { return _refreshToken; }
            set
            {
                _refreshToken = value ?? string.Empty;
                if (!string.IsNullOrEmpty(_refreshToken)) _rawProtectedRefreshToken = string.Empty;
            }
        }

        public bool HasUndecryptableSecrets
        {
            get { return !string.IsNullOrEmpty(_rawProtectedRefreshToken); }
        }

        public AccountConfig()
        {
            ApiBaseUrl = DeviceFlowAuthClient.DefaultApiBaseUrl;
            DeviceId = string.Empty;
            DisplayName = string.Empty;
            _refreshToken = string.Empty;
            _rawProtectedRefreshToken = string.Empty;
        }

        public void NormalizeAndClamp()
        {
            if (string.IsNullOrWhiteSpace(ApiBaseUrl)) ApiBaseUrl = DeviceFlowAuthClient.DefaultApiBaseUrl;
            else ApiBaseUrl = ApiBaseUrl.Trim().TrimEnd('/');
            if (DeviceId == null) DeviceId = string.Empty;
            if (DisplayName == null) DisplayName = string.Empty;
            if (_refreshToken == null) _refreshToken = string.Empty;
        }

        public AccountConfig Clone()
        {
            AccountConfig c = new AccountConfig();
            c.ApiBaseUrl = ApiBaseUrl;
            c.DeviceId = DeviceId;
            c.DisplayName = DisplayName;
            c._refreshToken = _refreshToken;
            c._rawProtectedRefreshToken = _rawProtectedRefreshToken;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["ApiBaseUrl"] = ApiBaseUrl ?? DeviceFlowAuthClient.DefaultApiBaseUrl;
            d["DeviceId"] = DeviceId ?? string.Empty;
            d["DisplayName"] = DisplayName ?? string.Empty;
            if (!string.IsNullOrEmpty(_refreshToken))
            {
                d["RefreshToken"] = DpapiSecretStore.Protect(_refreshToken);
            }
            else if (!string.IsNullOrEmpty(_rawProtectedRefreshToken))
            {
                d["RefreshToken"] = _rawProtectedRefreshToken;
            }
            return d;
        }

        public static AccountConfig FromJsonObject(IDictionary<string, object> obj)
        {
            AccountConfig c = new AccountConfig();
            if (obj == null) return c;
            string sv;
            if (ConfigJsonHelper.TryGetString(obj, "ApiBaseUrl", out sv) || ConfigJsonHelper.TryGetString(obj, "api_base_url", out sv)) c.ApiBaseUrl = sv;
            if (ConfigJsonHelper.TryGetString(obj, "DeviceId", out sv) || ConfigJsonHelper.TryGetString(obj, "device_id", out sv)) c.DeviceId = sv;
            if (ConfigJsonHelper.TryGetString(obj, "DisplayName", out sv) || ConfigJsonHelper.TryGetString(obj, "display_name", out sv)) c.DisplayName = sv;
            if (ConfigJsonHelper.TryGetString(obj, "RefreshToken", out sv) || ConfigJsonHelper.TryGetString(obj, "refresh_token", out sv))
            {
                string plain;
                if (DpapiSecretStore.TryUnprotect(sv, out plain))
                {
                    c.RefreshToken = plain;
                }
                else
                {
                    c._refreshToken = string.Empty;
                    c._rawProtectedRefreshToken = sv;
                }
            }
            c.NormalizeAndClamp();
            return c;
        }
    }

    public static class ConfigStore
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        public const string DefaultModelRelativePath = "models\\ocr_mini_cnn_v4.bin";
        public const string LegacyModelRelativePath = "models\\ocr_mini_cnn_v1.bin";

        public static string ResolveConfigPath()
        {
            return ResolveConfigPath(null);
        }

        public static string ResolveConfigPath(string baseDir)
        {
            return ResolveConfigPathCore(baseDir, AppDomain.CurrentDomain.BaseDirectory, null, null);
        }

        internal static string ResolveConfigPathForTest(string baseDir, string appBaseDir, string localAppDataRoot, string documentsRoot)
        {
            return ResolveConfigPathCore(baseDir, appBaseDir, localAppDataRoot, documentsRoot);
        }

        private static string ResolveConfigPathCore(string baseDir, string appBaseDir, string localAppDataRoot, string documentsRoot)
        {
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                string explicitDevRoot = FindDevRepoRoot(baseDir, 3);
                if (explicitDevRoot != null)
                {
                    List<string> devRoots = new List<string>(1);
                    devRoots.Add(explicitDevRoot);
                    string devHit = TryFindConfigInRoots(devRoots);
                    if (devHit != null) return devHit;
                    return Path.Combine(Path.Combine(explicitDevRoot, "config"), "client.local.json");
                }
                if (AppPaths.IsPortableMode(baseDir))
                {
                    return AppPaths.GetConfigFilePath("client.local.json", baseDir, localAppDataRoot);
                }
                List<string> baseRoots = new List<string>(4);
                AddRootWithParents(baseRoots, baseDir, 3);
                string explicitHit = TryFindConfigInRoots(baseRoots);
                if (explicitHit != null) return explicitHit;
                string explicitPreferred = FindPreferredRootOrNull(baseRoots, false);
                if (explicitPreferred != null) return Path.Combine(Path.Combine(explicitPreferred, "config"), "client.local.json");
            }
            else if (!AppPaths.IsInsideDevRepo(appBaseDir))
            {
                if (AppPaths.IsPortableMode(appBaseDir))
                {
                    return AppPaths.GetConfigFilePath("client.local.json", appBaseDir, localAppDataRoot);
                }
                AppPaths.EnsureLegacyDataMigratedOnce(appBaseDir, localAppDataRoot, documentsRoot);
                return AppPaths.GetConfigFilePath("client.local.json", appBaseDir, localAppDataRoot);
            }
            List<string> roots = GetCandidateRoots(baseDir);
            string hit = TryFindConfigInRoots(roots);
            if (hit != null) return hit;
            string preferredRoot = FindPreferredRootOrNull(roots, false);
            string fallbackRoot = preferredRoot ?? (roots.Count > 0 ? roots[0] : Environment.CurrentDirectory);
            return Path.Combine(Path.Combine(fallbackRoot, "config"), "client.local.json");
        }

        private static string TryFindConfigInRoots(List<string> roots)
        {
            for (int i = 0; i < roots.Count; i++)
            {
                string localPath = Path.Combine(Path.Combine(roots[i], "config"), "client.local.json");
                if (File.Exists(localPath)) return localPath;
            }
            for (int i = 0; i < roots.Count; i++)
            {
                string examplePath = Path.Combine(Path.Combine(roots[i], "config"), "client.example.json");
                if (File.Exists(examplePath)) return examplePath;
            }
            return null;
        }

        public static string ResolveLocalSavePath(string configPath)
        {
            if (string.IsNullOrWhiteSpace(configPath)) return RedirectExampleToLocal(ResolveConfigPath(null));
            string cfgRoot = ExtractConfigRootOrNull(configPath);
            if (!string.IsNullOrEmpty(cfgRoot))
            {
                string devRoot = FindDevRepoRoot(cfgRoot, 3);
                if (devRoot != null) return Path.GetFullPath(Path.Combine(Path.Combine(devRoot, "config"), "client.local.json"));
            }
            return RedirectExampleToLocal(configPath);
        }

        public static string ResolveOutputDirectory(string outputDir, string configPath)
        {
            return ResolveOutputDirectoryCore(outputDir, configPath, AppDomain.CurrentDomain.BaseDirectory, null, null);
        }

        internal static string ResolveOutputDirectoryForTest(string outputDir, string configPath, string appBaseDir, string localAppDataRoot, string documentsRoot)
        {
            return ResolveOutputDirectoryCore(outputDir, configPath, appBaseDir, localAppDataRoot, documentsRoot);
        }

        private static string ResolveOutputDirectoryCore(string outputDir, string configPath, string appBaseDir, string localAppDataRoot, string documentsRoot)
        {
            string dir = string.IsNullOrWhiteSpace(outputDir) ? "captures" : outputDir.Trim();
            if (Path.IsPathRooted(dir)) return Path.GetFullPath(dir);
            if (!string.IsNullOrWhiteSpace(configPath) && AppPaths.IsInInstalledConfigDirectory(configPath, localAppDataRoot))
            {
                return Path.GetFullPath(Path.Combine(AppPaths.GetDataRootDirectory(null, documentsRoot), dir));
            }
            if (string.IsNullOrWhiteSpace(configPath) && !AppPaths.IsInsideDevRepo(appBaseDir) && !AppPaths.IsPortableMode(appBaseDir))
            {
                return Path.GetFullPath(Path.Combine(AppPaths.GetDataRootDirectory(appBaseDir, documentsRoot), dir));
            }
            string baseRoot = null;
            string cfgRoot = ExtractConfigRootOrNull(configPath);
            if (!string.IsNullOrEmpty(cfgRoot)) baseRoot = FindDevRepoRoot(cfgRoot, 3) ?? cfgRoot;
            if (string.IsNullOrEmpty(baseRoot))
            {
                List<string> appRoots = new List<string>(4);
                AddSmartRoots(appRoots, appBaseDir, 3);
                baseRoot = FindPreferredRootOrNull(appRoots, true);
            }
            if (string.IsNullOrEmpty(baseRoot)) baseRoot = FindPreferredRootOrNull(GetCandidateRoots(null), true);
            if (string.IsNullOrEmpty(baseRoot)) baseRoot = Environment.CurrentDirectory;
            return Path.GetFullPath(Path.Combine(baseRoot, dir));
        }

        public static string ResolveModelPath(string configPath)
        {
            List<string> roots = new List<string>(6);
            string cfgRoot = ExtractConfigRootOrNull(configPath);
            if (!string.IsNullOrEmpty(cfgRoot)) AddUniqueRoot(roots, FindDevRepoRoot(cfgRoot, 3) ?? cfgRoot);
            List<string> defaults = GetCandidateRoots(null);
            for (int i = 0; i < defaults.Count; i++) AddUniqueRoot(roots, defaults[i]);
            for (int i = 0; i < roots.Count; i++)
            {
                string candV4 = Path.Combine(roots[i], DefaultModelRelativePath);
                if (File.Exists(candV4)) return Path.GetFullPath(candV4);
                string candV1 = Path.Combine(roots[i], LegacyModelRelativePath);
                if (File.Exists(candV1)) return Path.GetFullPath(candV1);
            }
            string preferredRoot = FindPreferredRootOrNull(roots, false);
            string fallbackRoot = preferredRoot ?? (roots.Count > 0 ? roots[0] : Environment.CurrentDirectory);
            return Path.GetFullPath(Path.Combine(fallbackRoot, DefaultModelRelativePath));
        }

        public static ClientConfig LoadOrDefault(string path)
        {
            return LoadOrDefaultCore(path, AppDomain.CurrentDomain.BaseDirectory, null);
        }

        internal static ClientConfig LoadOrDefaultForTest(string path, string appBaseDir, string localAppDataRoot)
        {
            return LoadOrDefaultCore(path, appBaseDir, localAppDataRoot);
        }

        private static ClientConfig LoadOrDefaultCore(string path, string appBaseDir, string localAppDataRoot)
        {
            string effectivePath = string.IsNullOrWhiteSpace(path) ? ResolveConfigPath(null) : path;
            if (!File.Exists(effectivePath) && string.Equals(Path.GetFileName(effectivePath), "client.local.json", StringComparison.OrdinalIgnoreCase))
            {
                string dir = Path.GetDirectoryName(effectivePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    string fallback = Path.Combine(dir, "client.example.json");
                    if (File.Exists(fallback)) effectivePath = fallback;
                }
                if (!File.Exists(effectivePath) && !string.IsNullOrWhiteSpace(appBaseDir) && AppPaths.IsInInstalledConfigDirectory(effectivePath, localAppDataRoot))
                {
                    string appFallback = Path.Combine(Path.Combine(appBaseDir, "config"), "client.example.json");
                    if (File.Exists(appFallback)) effectivePath = appFallback;
                }
            }
            if (!File.Exists(effectivePath))
            {
                ClientConfig def = new ClientConfig();
                def.NormalizeAndClamp();
                return def;
            }
            try
            {
                string text = File.ReadAllText(effectivePath, Utf8NoBom);
                if (string.IsNullOrWhiteSpace(text))
                {
                    ClientConfig def = new ClientConfig();
                    def.NormalizeAndClamp();
                    return def;
                }
                IDictionary<string, object> parsed = JsonUtil.ParseObject(text);
                ClientConfig cfg = ClientConfig.FromJsonObject(parsed);
                bool isExample = string.Equals(Path.GetFileName(effectivePath), "client.example.json", StringComparison.OrdinalIgnoreCase);
                if (!isExample && (HasLegacyPlaintextSecret(parsed) || HasLegacyDefaultAlias(parsed)))
                {
                    try { Save(effectivePath, cfg); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return cfg;
            }
            catch (FormatException)
            {
                TryBackupCorruptConfig(effectivePath);
                ClientConfig def = new ClientConfig();
                def.NormalizeAndClamp();
                return def;
            }
            catch (IOException)
            {
                ClientConfig def = new ClientConfig();
                def.NormalizeAndClamp();
                return def;
            }
        }

        private static void TryBackupCorruptConfig(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            try
            {
                File.Copy(path, path + ".corrupt.bak", true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool HasLegacyDefaultAlias(IDictionary<string, object> root)
        {
            IDictionary<string, object> sub;
            if (root == null || (!ConfigJsonHelper.TryGetObject(root, "Output", out sub) && !ConfigJsonHelper.TryGetObject(root, "output", out sub))) return true;
            string sv;
            return (!ConfigJsonHelper.TryGetString(sub, "LocalPlayerAlias", out sv) && !ConfigJsonHelper.TryGetString(sub, "local_player_alias", out sv)) || OutputConfig.IsLegacyDefaultAlias(sv);
        }

        private static bool HasLegacyPlaintextSecret(IDictionary<string, object> root)
        {
            if (root == null) return false;
            IDictionary<string, object> sub;
            string sv;
            if (ConfigJsonHelper.TryGetObject(root, "Grpc", out sub))
            {
                if (ConfigJsonHelper.TryGetString(sub, "Passphrase", out sv) && IsPlaintextSecret(sv)) return true;
                if (ConfigJsonHelper.TryGetString(sub, "RefreshToken", out sv) && IsPlaintextSecret(sv)) return true;
            }
            if (ConfigJsonHelper.TryGetObject(root, "Account", out sub) || ConfigJsonHelper.TryGetObject(root, "account", out sub))
            {
                if ((ConfigJsonHelper.TryGetString(sub, "RefreshToken", out sv) || ConfigJsonHelper.TryGetString(sub, "refresh_token", out sv)) && IsPlaintextSecret(sv))
                    return true;
            }
            return false;
        }

        private static bool IsPlaintextSecret(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                   !DpapiSecretStore.IsPlaceholder(value) &&
                   !DpapiSecretStore.IsProtected(value);
        }

        public static void TryHardenUserOnlyAcl(string path, bool isDirectory)
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path)) return;
            try
            {
                SecurityIdentifier currentUser = WindowsIdentity.GetCurrent().User;
                SecurityIdentifier systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                if (currentUser == null) return;
                if (isDirectory)
                {
                    DirectoryInfo di = new DirectoryInfo(path);
                    if (!di.Exists) return;
                    DirectorySecurity sec = new DirectorySecurity();
                    sec.SetAccessRuleProtection(true, false);
                    sec.AddAccessRule(new FileSystemAccessRule(currentUser, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                    sec.AddAccessRule(new FileSystemAccessRule(systemSid, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                    FileSystemAclExtensions.SetAccessControl(di, sec);
                }
                else
                {
                    FileInfo fi = new FileInfo(path);
                    if (!fi.Exists) return;
                    FileSecurity sec = new FileSecurity();
                    sec.SetAccessRuleProtection(true, false);
                    sec.AddAccessRule(new FileSystemAccessRule(currentUser, FileSystemRights.FullControl, AccessControlType.Allow));
                    sec.AddAccessRule(new FileSystemAccessRule(systemSid, FileSystemRights.FullControl, AccessControlType.Allow));
                    FileSystemAclExtensions.SetAccessControl(fi, sec);
                }
            }
            catch { }
        }

        public static void Save(string path, ClientConfig config)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Config path must not be empty.", "path");
            string targetPath = RedirectExampleToLocal(path);
            if (config == null) config = new ClientConfig();
            config.NormalizeAndClamp();
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (!string.IsNullOrEmpty(dir)) TryHardenUserOnlyAcl(dir, true);
            string json = JsonUtil.SerializePretty(config.ToJsonObject());
            string tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, json, Utf8NoBom);
                if (File.Exists(targetPath))
                {
                    bool replaced = false;
                    for (int attempt = 0; attempt < 3 && !replaced; attempt++)
                    {
                        try { File.Replace(tempPath, targetPath, null, true); replaced = true; }
                        catch (IOException) { if (attempt < 2) Thread.Sleep(50); }
                        catch (PlatformNotSupportedException) { break; }
                    }
                    if (!replaced) File.Copy(tempPath, targetPath, true);
                }
                else File.Move(tempPath, targetPath);

                TryHardenUserOnlyAcl(targetPath, false);
                string corruptBak = targetPath + ".corrupt.bak";
                try { if (File.Exists(corruptBak)) File.Delete(corruptBak); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static string RedirectExampleToLocal(string path)
        {
            if (string.Equals(Path.GetFileName(path), "client.example.json", StringComparison.OrdinalIgnoreCase))
            {
                string dir = Path.GetDirectoryName(path);
                return string.IsNullOrEmpty(dir) ? "client.local.json" : Path.Combine(dir, "client.local.json");
            }
            return path;
        }

        private static string ExtractConfigRootOrNull(string configPath)
        {
            if (string.IsNullOrWhiteSpace(configPath)) return null;
            try
            {
                string cfgDir = Path.GetDirectoryName(Path.GetFullPath(configPath));
                if (string.IsNullOrEmpty(cfgDir)) return null;
                string trimmedCfgDir = cfgDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                DirectoryInfo parent = Directory.GetParent(trimmedCfgDir);
                if (string.Equals(Path.GetFileName(trimmedCfgDir), "config", StringComparison.OrdinalIgnoreCase) && parent != null)
                    return parent.FullName;
                return trimmedCfgDir;
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
        }

        private static List<string> GetCandidateRoots(string baseDir)
        {
            List<string> roots = new List<string>(12);
            string baseDevRoot = FindDevRepoRoot(AppDomain.CurrentDomain.BaseDirectory, 3);
            if (baseDevRoot != null) AddUniqueRoot(roots, baseDevRoot);
            AddSmartRoots(roots, baseDir, 3);
            AddSmartRoots(roots, Environment.CurrentDirectory, 3);
            AddSmartRoots(roots, AppDomain.CurrentDomain.BaseDirectory, 3);
            return roots;
        }

        private static void AddSmartRoots(List<string> roots, string startDir, int maxParentLevels)
        {
            if (string.IsNullOrWhiteSpace(startDir)) return;
            string devRoot = FindDevRepoRoot(startDir, maxParentLevels);
            if (devRoot != null) { AddUniqueRoot(roots, devRoot); return; }
            AddRootWithParents(roots, startDir, maxParentLevels);
        }

        private static string FindDevRepoRoot(string startDir, int maxParentLevels)
        {
            if (string.IsNullOrWhiteSpace(startDir) || maxParentLevels < 1) return null;
            string current = startDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            bool passedBin = string.Equals(Path.GetFileName(current), "bin", StringComparison.OrdinalIgnoreCase);
            for (int level = 0; level < maxParentLevels; level++)
            {
                try
                {
                    DirectoryInfo parent = Directory.GetParent(current);
                    if (parent == null) break;
                    current = parent.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (passedBin && IsDevRepoRoot(current)) return current;
                    if (string.Equals(Path.GetFileName(current), "bin", StringComparison.OrdinalIgnoreCase)) passedBin = true;
                }
                catch (ArgumentException) { break; }
            }
            return null;
        }

        private static bool IsDevRepoRoot(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try
            {
                if (File.Exists(Path.Combine(dir, "ApsilAgent.sln"))) return true;
                string gitPath = Path.Combine(dir, ".git");
                if (Directory.Exists(gitPath) || File.Exists(gitPath)) return true;
                if (Directory.Exists(Path.Combine(dir, "config")) && Directory.Exists(Path.Combine(dir, "models"))) return true;
            }
            catch (ArgumentException) { }
            catch (IOException) { }
            return false;
        }

        private static string FindPreferredRootOrNull(List<string> roots, bool includeCaptures)
        {
            for (int i = 0; i < roots.Count; i++) if (IsDevRepoRoot(roots[i])) return roots[i];
            for (int i = 0; i < roots.Count; i++)
            {
                string r = roots[i];
                if (Directory.Exists(Path.Combine(r, "models")) ||
                    Directory.Exists(Path.Combine(r, "config")) ||
                    Directory.Exists(Path.Combine(r, "fonts")) ||
                    (includeCaptures && Directory.Exists(Path.Combine(r, "captures"))))
                    return r;
            }
            return null;
        }

        private static void AddRootWithParents(List<string> roots, string startDir, int maxParentLevels)
        {
            if (string.IsNullOrWhiteSpace(startDir)) return;
            string current = startDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            AddUniqueRoot(roots, current);
            for (int level = 0; level < maxParentLevels; level++)
            {
                try
                {
                    DirectoryInfo parent = Directory.GetParent(current);
                    if (parent == null) break;
                    current = parent.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    AddUniqueRoot(roots, current);
                }
                catch (ArgumentException) { break; }
            }
        }

        private static void AddUniqueRoot(List<string> roots, string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return;
            string trimmed = candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            for (int i = 0; i < roots.Count; i++)
            {
                if (string.Equals(roots[i], trimmed, StringComparison.OrdinalIgnoreCase)) return;
            }
            roots.Add(trimmed);
        }
    }

    internal static class ConfigJsonHelper
    {
        public static bool TryGetValueIgnoreCase(IDictionary<string, object> obj, string key, out object value)
        {
            if (obj.TryGetValue(key, out value)) return true;
            foreach (KeyValuePair<string, object> kvp in obj)
            {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kvp.Value;
                    return true;
                }
            }
            value = null;
            return false;
        }

        public static bool TryGetObject(IDictionary<string, object> obj, string key, out IDictionary<string, object> result)
        {
            object val;
            if (TryGetValueIgnoreCase(obj, key, out val))
            {
                result = val as IDictionary<string, object>;
                if (result != null) return true;
            }
            result = null;
            return false;
        }

        public static bool TryGetString(IDictionary<string, object> obj, string key, out string result)
        {
            object val;
            if (TryGetValueIgnoreCase(obj, key, out val) && val != null)
            {
                string s = val as string;
                result = s != null ? s : Convert.ToString(val, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
            result = null;
            return false;
        }

        public static bool TryGetInt(IDictionary<string, object> obj, string key, out int result)
        {
            object val;
            long l;
            if (TryGetValueIgnoreCase(obj, key, out val) && JsonUtil.TryGetLong(val, out l) && l >= int.MinValue && l <= int.MaxValue)
            {
                result = (int)l;
                return true;
            }
            result = 0;
            return false;
        }

        public static bool TryGetDouble(IDictionary<string, object> obj, string key, out double result)
        {
            object val;
            if (TryGetValueIgnoreCase(obj, key, out val) && JsonUtil.TryGetDouble(val, out result)) return true;
            result = 0.0;
            return false;
        }

        public static bool TryGetBool(IDictionary<string, object> obj, string key, out bool result)
        {
            object val;
            if (TryGetValueIgnoreCase(obj, key, out val) && JsonUtil.TryGetBool(val, out result)) return true;
            result = false;
            return false;
        }
    }
}
