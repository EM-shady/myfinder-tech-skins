using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MyFinderSkinWidget {
    // Tracks whether the locally patched host (AtkMouseBattery.exe) is still in place.
    // The official updater replaces that exe, which silently removes the fast-refresh patch;
    // this class detects that and can re-apply it through Patch-Host.ps1.
    internal enum HostPatchState {
        UpToDate,
        Missing,
        NoInstall,
        NoScript,
        Error
    }

    internal static class HostPatch {
        internal static string InstallRoot {
            get {
                try {
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    if (String.IsNullOrEmpty(baseDir)) return null;
                    var dir = new DirectoryInfo(baseDir.TrimEnd(Path.DirectorySeparatorChar));
                    // <root>\plugins\transparent-skin-widget\
                    var pluginsDir = dir.Parent;
                    if (pluginsDir == null) return null;
                    var root = pluginsDir.Parent;
                    if (root == null) return null;
                    return File.Exists(Path.Combine(root.FullName, "release.json")) ? root.FullName : null;
                } catch (Exception) {
                    return null;
                }
            }
        }

        internal static string StateRoot {
            get {
                return Path.Combine(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyFinderSkinWidget"),
                    "host-patch");
            }
        }

        internal static string ScriptPath { get { return Path.Combine(StateRoot, "Patch-Host.ps1"); } }

        // The patch tool ships next to the plugin; copy it into the state folder so the
        // host-patch directory can be wiped without losing the ability to rebuild.
        internal static void EnsureScript() {
            try {
                if (File.Exists(ScriptPath)) {
                    EnsureBom(ScriptPath);
                    return;
                }
                string bundled = Path.Combine(
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools"), "Patch-Host.ps1");
                if (!File.Exists(bundled)) return;
                Directory.CreateDirectory(StateRoot);
                File.Copy(bundled, ScriptPath, true);
                EnsureBom(ScriptPath);
            } catch (Exception) { }
        }

        // Windows PowerShell 5.1 decodes a BOM-less script with the ANSI code page, which
        // turns the Chinese literals into mojibake and breaks parsing. Always deploy with a BOM.
        static void EnsureBom(string path) {
            try {
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return;
                string text = File.ReadAllText(path, new UTF8Encoding(false));
                File.WriteAllText(path, text, new UTF8Encoding(true));
            } catch (Exception) { }
        }

        static string Sha256(string path) {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        static string ReadJsonString(string path, string key) {
            try {
                if (!File.Exists(path)) return null;
                string text = File.ReadAllText(path, Encoding.UTF8);
                var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : null;
            } catch (Exception) {
                return null;
            }
        }

        internal static HostPatchState Evaluate(out string detail) {
            detail = "";
            EnsureScript();
            string root = InstallRoot;
            if (String.IsNullOrEmpty(root)) {
                detail = "没找到 MyFinder 安装目录";
                return HostPatchState.NoInstall;
            }
            string exe = Path.Combine(Path.Combine(root, "outputs"), "AtkMouseBattery.exe");
            if (!File.Exists(exe)) {
                detail = "缺少主程序 exe";
                return HostPatchState.NoInstall;
            }
            string version = ReadJsonString(Path.Combine(root, "release.json"), "version");
            if (String.IsNullOrEmpty(version)) {
                detail = "读不到主程序版本号";
                return HostPatchState.Error;
            }
            string stateFile = Path.Combine(StateRoot, "state.json");
            string stateVersion = ReadJsonString(stateFile, "version");
            string stateSha = ReadJsonString(stateFile, "exeSha256");
            string actualSha;
            try {
                actualSha = Sha256(exe);
            } catch (Exception ex) {
                detail = "无法读取主程序: " + ex.Message;
                return HostPatchState.Error;
            }
            if (String.Equals(stateVersion, version, StringComparison.Ordinal)
                && String.Equals(stateSha, actualSha, StringComparison.OrdinalIgnoreCase)) {
                detail = "补丁就位 · " + version;
                return HostPatchState.UpToDate;
            }
            if (!File.Exists(ScriptPath)) {
                detail = "缺少补丁工具 Patch-Host.ps1";
                return HostPatchState.NoScript;
            }
            if (String.IsNullOrEmpty(stateVersion)) detail = "尚未打过补丁";
            else if (String.Equals(stateVersion, version, StringComparison.Ordinal)) detail = "补丁被官方更新覆盖";
            else detail = "主程序已升级到 " + version + "，补丁待重打";
            return HostPatchState.Missing;
        }

        internal static bool Run(bool restartHost, out string message) {
            message = "";
            string script = ScriptPath;
            if (!File.Exists(script)) {
                message = "缺少补丁工具 Patch-Host.ps1";
                return false;
            }
            string root = InstallRoot;
            string ps = Path.Combine(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32"),
                Path.Combine("WindowsPowerShell", Path.Combine("v1.0", "powershell.exe")));
            var args = new StringBuilder();
            args.Append("-NoProfile -ExecutionPolicy Bypass -File \"").Append(script).Append('"');
            if (!String.IsNullOrEmpty(root)) args.Append(" -InstallDir \"").Append(root).Append('"');
            if (restartHost) args.Append(" -Restart");
            args.Append(" -Force -Quiet");
            var psi = new ProcessStartInfo {
                FileName = ps,
                Arguments = args.ToString(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            try {
                using (var p = Process.Start(psi)) {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(180000)) {
                        try { p.Kill(); } catch (Exception) { }
                        message = "补丁处理超时";
                        return false;
                    }
                    if (p.ExitCode == 0) {
                        message = "补丁已重打";
                        return true;
                    }
                    string line = FirstNonEmpty(stderr, stdout);
                    message = line != null ? line : ("补丁工具退出码 " + p.ExitCode);
                    return false;
                }
            } catch (Exception ex) {
                message = ex.Message;
                return false;
            }
        }

        static string FirstNonEmpty(string a, string b) {
            if (!String.IsNullOrEmpty(a)) {
                foreach (string line in a.Split('\n')) {
                    string t = line.Trim();
                    if (t.Length > 0) return t;
                }
            }
            if (!String.IsNullOrEmpty(b)) {
                foreach (string line in b.Split('\n')) {
                    string t = line.Trim();
                    if (t.Length > 0) return t;
                }
            }
            return null;
        }
    }
}
