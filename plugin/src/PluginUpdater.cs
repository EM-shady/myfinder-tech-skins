// MyFinder 科技感皮肤包 —— 检查更新 / 一键更新
// 二次开发：李银川   基于 wushuai0802/myfinder-device-battery（AGPL-3.0-only）
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MyFinderSkinWidget {

    [DataContract]
    internal sealed class UpdateFileEntry {
        [DataMember(Name = "path")] public string Path;
        [DataMember(Name = "url")] public string Url;
        [DataMember(Name = "sha256")] public string Sha256;
    }

    [DataContract]
    internal sealed class UpdateManifest {
        [DataMember(Name = "schema")] public int Schema = 1;
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "publishedAt")] public string PublishedAt;
        [DataMember(Name = "notes")] public string Notes;
        [DataMember(Name = "files")] public List<UpdateFileEntry> Files;
        [DataMember(Name = "removed")] public List<string> Removed;
    }

    internal enum UpdatePhase {
        Idle, Checking, UpToDate, Available, Downloading, Done, Failed
    }

    internal static class UpdateCore {

        internal const string CurrentVersion = "0.1.0";
        internal const string UserAgent = "MyFinderTechSkinPack-Updater/1.0";
        internal const string DefaultManifestUrl = "https://raw.githubusercontent.com/EM-shady/myfinder-tech-skins/main/update.json";

        static UpdateCore() {
            try {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            } catch { }
            try { ServicePointManager.Expect100Continue = false; } catch { }
        }

        internal static string ResolveManifestUrl(string configured) {
            string s = (configured ?? "").Trim();
            if (s.Length == 0) s = DefaultManifestUrl;
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return s;
            s = s.Trim('/');
            return "https://raw.githubusercontent.com/" + s + "/main/update.json";
        }

        internal static string HttpGetText(string url, int timeoutMs) {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Accept = "application/json,*/*";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var sr = new StreamReader(s, Encoding.UTF8)) {
                return sr.ReadToEnd();
            }
        }

        internal static byte[] HttpGetBytes(string url, int timeoutMs) {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var ms = new MemoryStream()) {
                byte[] buf = new byte[16384];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) {
                    ms.Write(buf, 0, n);
                    if (ms.Length > 8 * 1024 * 1024) throw new InvalidOperationException("下载体积异常");
                }
                return ms.ToArray();
            }
        }

        internal static UpdateManifest Fetch(string manifestUrl, out string error) {
            error = null;
            try {
                string json = HttpGetText(manifestUrl, 15000);
                if (String.IsNullOrWhiteSpace(json) || json.Length > 512 * 1024) {
                    error = "清单内容异常";
                    return null;
                }
                var ser = new DataContractJsonSerializer(typeof(UpdateManifest));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json))) {
                    var m = ser.ReadObject(ms) as UpdateManifest;
                    if (m == null || String.IsNullOrWhiteSpace(m.Version)) {
                        error = "清单缺少 version 字段";
                        return null;
                    }
                    if (m.Files == null) m.Files = new List<UpdateFileEntry>();
                    if (m.Removed == null) m.Removed = new List<string>();
                    if (m.Files.Count > 64) {
                        error = "清单文件数量超出上限";
                        return null;
                    }
                    return m;
                }
            } catch (WebException wex) {
                error = "无法连接更新源（" + DescribeWebError(wex) + "）";
                return null;
            } catch (Exception ex) {
                error = ex.Message;
                return null;
            }
        }

        static string DescribeWebError(WebException wex) {
            if (wex.Status == WebExceptionStatus.ProtocolError && wex.Response is HttpWebResponse) {
                int code = (int)((HttpWebResponse)wex.Response).StatusCode;
                if (code == 404) return "未找到 update.json（检查仓库与分支）";
                return "HTTP " + code.ToString(CultureInfo.InvariantCulture);
            }
            if (wex.Status == WebExceptionStatus.NameResolutionFailure) return "域名解析失败";
            if (wex.Status == WebExceptionStatus.Timeout) return "连接超时";
            return wex.Status.ToString();
        }

        internal static int[] ParseVersion(string v) {
            if (String.IsNullOrWhiteSpace(v)) return new int[] { 0 };
            string s = v.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int dash = s.IndexOfAny(new char[] { '-', '+' });
            if (dash > 0) s = s.Substring(0, dash);
            string[] parts = s.Split('.');
            var nums = new List<int>();
            for (int i = 0; i < parts.Length && i < 4; i++) {
                int n;
                if (!Int32.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) n = 0;
                nums.Add(n);
            }
            while (nums.Count < 3) nums.Add(0);
            return nums.ToArray();
        }

        internal static bool IsNewer(string remote, string local) {
            int[] r = ParseVersion(remote);
            int[] l = ParseVersion(local);
            int len = Math.Max(r.Length, l.Length);
            for (int i = 0; i < len; i++) {
                int a = i < r.Length ? r[i] : 0;
                int b = i < l.Length ? l[i] : 0;
                if (a != b) return a > b;
            }
            return false;
        }

        internal static string SafeSkillFileName(string candidate) {
            if (String.IsNullOrWhiteSpace(candidate)) return null;
            string name = Path.GetFileName(candidate.Trim());
            if (String.IsNullOrWhiteSpace(name)) return null;
            if (name.Length > 96) return null;
            if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return null;
            if (String.Equals(name, "skin.schema.json", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (char c in Path.GetInvalidFileNameChars()) {
                if (name.IndexOf(c) >= 0) return null;
            }
            if (name.IndexOf("..", StringComparison.Ordinal) >= 0) return null;
            return name;
        }

        internal static string Sha256Hex(byte[] bytes) {
            using (var sha = new SHA256Managed()) {
                byte[] h = sha.ComputeHash(bytes);
                var sb = new StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        // 返回成功写入的文件数；失败时 error 说明原因
        internal static int Apply(UpdateManifest m, string targetDir, Action<int, int, string> progress, out string error) {
            error = null;
            if (m == null) { error = "清单为空"; return 0; }
            if (String.IsNullOrWhiteSpace(targetDir)) { error = "目标目录无效"; return 0; }
            Directory.CreateDirectory(targetDir);

            int total = m.Files.Count;
            int ok = 0;
            for (int i = 0; i < total; i++) {
                UpdateFileEntry f = m.Files[i];
                string name = SafeSkillFileName(f == null ? null : f.Path);
                if (name == null) { error = "清单包含非法文件名"; return ok; }
                if (progress != null) progress(i, total, name);
                try {
                    byte[] bytes = HttpGetBytes(f.Url, 20000);
                    if (!String.IsNullOrWhiteSpace(f.Sha256)) {
                        string actual = Sha256Hex(bytes);
                        if (!String.Equals(actual, f.Sha256.Trim(), StringComparison.OrdinalIgnoreCase)) {
                            error = name + " 校验失败（文件可能被篡改或未更新）";
                            return ok;
                        }
                    }
                    string dest = Path.Combine(targetDir, name);
                    string tmp = dest + ".new";
                    File.WriteAllBytes(tmp, bytes);
                    File.Copy(tmp, dest, true);
                    try { File.Delete(tmp); } catch { }
                    ok++;
                } catch (Exception ex) {
                    error = name + " 下载失败：" + ex.Message;
                    return ok;
                }
            }

            for (int i = 0; i < m.Removed.Count; i++) {
                string name = SafeSkillFileName(m.Removed[i]);
                if (name == null) continue;
                try {
                    string p = Path.Combine(targetDir, name);
                    if (File.Exists(p)) File.Delete(p);
                } catch { }
            }
            if (progress != null) progress(total, total, "");
            return ok;
        }
    }

    // ---------------- 更新窗口 ----------------

    internal sealed class UpdateForm : Form {

        const int PadX = 26;
        const int FormW = 438;
        const int FormH = 312;

        readonly string manifestUrl;
        readonly string targetDir;
        readonly Action onApplied;
        readonly NotifyIcon tray;

        UpdatePhase phase = UpdatePhase.Idle;
        UpdateManifest manifest;
        string statusLine = "正在连接更新源…";
        string detailLine = "";
        string errorLine = "";
        int progressDone;
        int progressTotal;
        bool hoverPrimary;
        bool hoverClose;

        Rectangle rcPrimary;
        Rectangle rcClose;

        UpdateForm(string manifestUrl, string targetDir, Action onApplied, NotifyIcon tray) {
            this.manifestUrl = manifestUrl;
            this.targetDir = targetDir;
            this.onApplied = onApplied;
            this.tray = tray;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(FormW, FormH);
            DoubleBuffered = true;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(11, 13, 16);
            try { Font = new Font("Microsoft YaHei UI", 9f); } catch { }
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            rcPrimary = new Rectangle(PadX, FormH - 76, 186, 42);
            rcClose = new Rectangle(FormW - 44, 14, 26, 26);
            ApplyRoundRegion();
        }

        void ApplyRoundRegion() {
            using (var p = RoundRect(new Rectangle(0, 0, Width, Height), 13)) {
                Region = new Region(p);
            }
        }

        static GraphicsPath RoundRect(Rectangle r, int radius) {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void ShowUpdate(IWin32Window owner, string manifestUrl, string targetDir, Action onApplied, NotifyIcon tray) {
            var f = new UpdateForm(UpdateCore.ResolveManifestUrl(manifestUrl), targetDir, onApplied, tray);
            if (owner != null) f.Show(owner); else f.Show();
            f.BeginCheck();
        }

        // 调试/截图用：独立打开更新窗口
        internal static int ShowStandalone(string manifestUrl, string targetDir) {
            Application.EnableVisualStyles();
            var f = new UpdateForm(UpdateCore.ResolveManifestUrl(manifestUrl), targetDir, null, null);
            f.BeginCheck();
            Application.Run(f);
            return 0;
        }

        internal static void CheckSilently(string manifestUrl, NotifyIcon tray, Action<UpdateManifest> onNewVersion) {
            string url = UpdateCore.ResolveManifestUrl(manifestUrl);
            var t = new Thread(delegate () {
                string err;
                UpdateManifest m = UpdateCore.Fetch(url, out err);
                if (m == null) return;
                if (!UpdateCore.IsNewer(m.Version, UpdateCore.CurrentVersion)) return;
                if (tray != null) {
                    try {
                        tray.ShowBalloonTip(6000, "皮肤包有新版 " + m.Version,
                            "当前 " + UpdateCore.CurrentVersion + "。右键小组件 →「检查皮肤包更新」可一键升级。",
                            ToolTipIcon.Info);
                    } catch { }
                }
                if (onNewVersion != null) onNewVersion(m);
            });
            t.IsBackground = true;
            t.Start();
        }

        void BeginCheck() {
            phase = UpdatePhase.Checking;
            statusLine = "正在连接更新源…";
            errorLine = "";
            detailLine = "";
            if (manifestUrl.IndexOf("OWNER/REPO", StringComparison.Ordinal) >= 0) {
                phase = UpdatePhase.Failed;
                statusLine = "更新源尚未配置";
                errorLine = "发布后可用：把 update.json 与 8 套皮肤推到 GitHub 仓库，再在 settings.json 填 UpdateManifestUrl。";
                Invalidate();
                return;
            }
            Invalidate();
            var t = new Thread(delegate () {
                string err;
                UpdateManifest m = UpdateCore.Fetch(manifestUrl, out err);
                try {
                    BeginInvoke((Action)delegate {
                        if (m == null) {
                            phase = UpdatePhase.Failed;
                            errorLine = err ?? "未知错误";
                            statusLine = "检查更新失败";
                        } else {
                            manifest = m;
                            if (UpdateCore.IsNewer(m.Version, UpdateCore.CurrentVersion)) {
                                phase = UpdatePhase.Available;
                                statusLine = "发现新版本";
                                detailLine = m.Notes ?? "";
                            } else {
                                phase = UpdatePhase.UpToDate;
                                statusLine = "已是最新版本";
                                detailLine = m.Notes ?? "";
                            }
                        }
                        Invalidate();
                    });
                } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void BeginApply() {
            if (manifest == null) return;
            phase = UpdatePhase.Downloading;
            progressDone = 0;
            progressTotal = Math.Max(1, manifest.Files.Count);
            statusLine = "正在下载皮肤…";
            errorLine = "";
            Invalidate();

            var m = manifest;
            var t = new Thread(delegate () {
                string err;
                int ok = UpdateCore.Apply(m, targetDir, delegate (int i, int total, string name) {
                    try {
                        BeginInvoke((Action)delegate {
                            progressDone = i;
                            progressTotal = Math.Max(1, total);
                            if (!String.IsNullOrEmpty(name)) statusLine = "正在下载 " + name;
                            Invalidate();
                        });
                    } catch { }
                }, out err);

                try {
                    BeginInvoke((Action)delegate {
                        if (String.IsNullOrEmpty(err) || ok > 0) {
                            if (String.IsNullOrEmpty(err)) {
                                phase = UpdatePhase.Done;
                                statusLine = "已更新到 " + m.Version;
                                progressDone = progressTotal;
                                try { if (onApplied != null) onApplied(); } catch { }
                                if (tray != null) {
                                    try { tray.ShowBalloonTip(4000, "皮肤包已更新", "当前版本 " + m.Version, ToolTipIcon.Info); } catch { }
                                }
                            } else {
                                phase = UpdatePhase.Failed;
                                statusLine = "更新中断";
                                errorLine = err;
                            }
                        } else {
                            phase = UpdatePhase.Failed;
                            statusLine = "更新失败";
                            errorLine = err;
                        }
                        Invalidate();
                    });
                } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, Width, Height),
                Color.FromArgb(19, 23, 29), Color.FromArgb(9, 11, 14), 90f)) {
                g.FillRectangle(bg, new Rectangle(0, 0, Width, Height));
            }
            using (var pen = new Pen(Color.FromArgb(56, 34, 211, 238), 1f)) {
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
            // 顶部强调条
            Color accent = phase == UpdatePhase.Failed ? Color.FromArgb(239, 68, 68)
                : phase == UpdatePhase.Done ? Color.FromArgb(52, 211, 153)
                : Color.FromArgb(34, 211, 238);
            using (var ab = new LinearGradientBrush(new Rectangle(PadX, 0, 150, 2),
                accent, Color.FromArgb(0, accent), 0f)) {
                g.FillRectangle(ab, new Rectangle(PadX, 0, 150, 2));
            }

            using (var f1 = new Font("Consolas", 8.5f, FontStyle.Bold))
            using (var b1 = new SolidBrush(accent)) {
                g.DrawString("UPDATE CHANNEL", f1, b1, PadX, 20);
            }
            using (var f2 = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold))
            using (var b2 = new SolidBrush(Color.FromArgb(238, 242, 246))) {
                g.DrawString("皮肤包更新", f2, b2, PadX - 1, 34);
            }

            // 关闭按钮
            using (var cp = new Pen(hoverClose ? Color.FromArgb(226, 232, 240) : Color.FromArgb(120, 138, 152), 1.4f)) {
                int cx = rcClose.X + 8, cy = rcClose.Y + 8;
                g.DrawLine(cp, cx, cy, cx + 10, cy + 10);
                g.DrawLine(cp, cx + 10, cy, cx, cy + 10);
            }

            using (var line = new Pen(Color.FromArgb(34, 40, 48), 1f)) {
                g.DrawLine(line, PadX, 74, Width - PadX, 74);
            }

            // 版本对比
            DrawKv(g, "当前版本", "v" + UpdateCore.CurrentVersion, PadX, 86);
            DrawKv(g, "最新版本", manifest != null ? "v" + manifest.Version : "—", PadX + 170, 86);

            using (var fs = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold))
            using (var bs = new SolidBrush(phase == UpdatePhase.Failed ? Color.FromArgb(248, 113, 113) : Color.FromArgb(203, 213, 225))) {
                g.DrawString(statusLine, fs, bs, PadX, 140);
            }

            string note = String.IsNullOrEmpty(errorLine) ? detailLine : errorLine;
            if (!String.IsNullOrEmpty(note)) {
                using (var fn = new Font("Microsoft YaHei UI", 8.5f))
                using (var bn = new SolidBrush(Color.FromArgb(130, 140, 152)))
                using (var fmt = new StringFormat()) {
                    fmt.Trimming = StringTrimming.EllipsisCharacter;
                    fmt.FormatFlags = StringFormatFlags.LineLimit;
                    g.DrawString(note, fn, bn, new RectangleF(PadX, 164, Width - PadX * 2, 46), fmt);
                }
            }

            // 进度条
            int barY = 220;
            using (var track = new SolidBrush(Color.FromArgb(30, 37, 45))) {
                g.FillRectangle(track, PadX, barY, Width - PadX * 2, 3);
            }
            float ratio = phase == UpdatePhase.Done ? 1f
                : progressTotal > 0 ? (float)progressDone / progressTotal : 0f;
            if (phase == UpdatePhase.Checking) ratio = 0.18f;
            int fillW = (int)((Width - PadX * 2) * Math.Max(0f, Math.Min(1f, ratio)));
            if (fillW > 0) {
                using (var fb = new LinearGradientBrush(new Rectangle(PadX, barY, Math.Max(2, fillW), 3), accent, Color.FromArgb(160, accent), 0f)) {
                    g.FillRectangle(fb, PadX, barY, fillW, 3);
                }
            }

            // 主按钮
            bool primaryEnabled = phase == UpdatePhase.Available;
            using (var pth = RoundRect(rcPrimary, 8)) {
                if (primaryEnabled) {
                    Color c1 = hoverPrimary ? Color.FromArgb(103, 232, 249) : Color.FromArgb(34, 211, 238);
                    using (var br = new LinearGradientBrush(rcPrimary, c1, Color.FromArgb(14, 165, 233), 90f)) {
                        g.FillPath(br, pth);
                    }
                } else {
                    using (var br = new SolidBrush(Color.FromArgb(28, 34, 42))) {
                        g.FillPath(br, pth);
                    }
                    using (var pen = new Pen(Color.FromArgb(48, 56, 66), 1f)) {
                        g.DrawPath(pen, pth);
                    }
                }
            }
            string btnText = phase == UpdatePhase.Available ? "立即更新"
                : phase == UpdatePhase.Downloading ? "更新中…"
                : phase == UpdatePhase.Done ? "已是最新" : "等待检查";
            using (var fb = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold))
            using (var bb = new SolidBrush(primaryEnabled ? Color.FromArgb(8, 12, 16) : Color.FromArgb(110, 120, 132)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                g.DrawString(btnText, fb, bb, rcPrimary, sf);
            }

            // 次按钮：关闭
            var rcLater = new Rectangle(rcPrimary.Right + 12, rcPrimary.Y, 96, 42);
            using (var p2 = RoundRect(rcLater, 8))
            using (var pen = new Pen(Color.FromArgb(52, 60, 70), 1f)) {
                g.DrawPath(pen, p2);
            }
            using (var fb2 = new Font("Microsoft YaHei UI", 9.5f))
            using (var bb2 = new SolidBrush(Color.FromArgb(150, 160, 172)))
            using (var sf2 = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                g.DrawString("关闭", fb2, bb2, rcLater, sf2);
            }

            using (var fh = new Font("Consolas", 7.5f))
            using (var bh = new SolidBrush(Color.FromArgb(78, 86, 96))) {
                g.DrawString("李银川 / AGPL-3.0", fh, bh, Width - 112, rcPrimary.Y + 15);
            }
        }

        void DrawKv(Graphics g, string label, string value, int x, int y) {
            using (var fl = new Font("Microsoft YaHei UI", 8f))
            using (var bl = new SolidBrush(Color.FromArgb(110, 120, 132))) {
                g.DrawString(label, fl, bl, x, y);
            }
            using (var fv = new Font("Consolas", 13f, FontStyle.Bold))
            using (var bv = new SolidBrush(Color.FromArgb(226, 232, 240))) {
                g.DrawString(value, fv, bv, x - 1, y + 15);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            if (e.Button == MouseButtons.Left && !rcClose.Contains(e.Location)) {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            bool h1 = rcPrimary.Contains(e.Location) && phase == UpdatePhase.Available;
            bool h2 = rcClose.Contains(e.Location);
            if (h1 != hoverPrimary || h2 != hoverClose) {
                hoverPrimary = h1; hoverClose = h2;
                Cursor = (h1 || h2) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e) {
            if (e.Button == MouseButtons.Left) {
                if (rcClose.Contains(e.Location)) { Close(); return; }
                if (rcPrimary.Contains(e.Location) && phase == UpdatePhase.Available) { BeginApply(); return; }
                var rcLater = new Rectangle(rcPrimary.Right + 12, rcPrimary.Y, 96, 42);
                if (rcLater.Contains(e.Location)) { Close(); return; }
            }
            base.OnMouseClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e) {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }
}
