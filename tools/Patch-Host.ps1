[CmdletBinding()]
param(
    [string]$InstallDir = '',
    [switch]$Force,
    [switch]$Restart,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'
$StateRoot = Join-Path $env:LOCALAPPDATA 'MyFinderSkinWidget\host-patch'
New-Item -ItemType Directory -Path $StateRoot -Force | Out-Null
$LogPath = Join-Path $StateRoot 'patch.log'
if ((Test-Path -LiteralPath $LogPath) -and (Get-Item -LiteralPath $LogPath).Length -gt 524288) {
    Remove-Item -LiteralPath $LogPath -Force -ErrorAction SilentlyContinue
}
function Say([string]$m) {
    $line = ('[{0}] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $m)
    Add-Content -LiteralPath $LogPath -Value $line -Encoding UTF8
    if (-not $Quiet) { Write-Output $line }
}
function Find-InstallDir {
    $roots = @(
        (Join-Path $env:USERPROFILE 'Apps'),
        (Join-Path $env:LOCALAPPDATA 'Programs'),
        'C:\Apps'
    )
    foreach ($r in $roots) {
        if (-not (Test-Path -LiteralPath $r)) { continue }
        foreach ($d in (Get-ChildItem -LiteralPath $r -Directory -ErrorAction SilentlyContinue)) {
            $rj = Join-Path $d.FullName 'release.json'
            if (-not (Test-Path -LiteralPath $rj)) { continue }
            try {
                $meta = Get-Content -LiteralPath $rj -Raw | ConvertFrom-Json
                if ($meta.appId -eq 'myfinder-device-battery' -and
                    (Test-Path -LiteralPath (Join-Path $d.FullName 'outputs\AtkMouseBattery.exe'))) {
                    return $d.FullName
                }
            } catch { }
        }
    }
    return $null
}
function Normalize([string]$t) {
    if ($null -eq $t) { return '' }
    return $t.Replace("`r`n", "`n").Replace("`r", "`n")
}
# Pure .NET helpers: this machine's child PowerShell sessions lose Get-FileHash /
# Expand-Archive / Invoke-WebRequest from PSModulePath, so avoid all three.
function Get-Sha256([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::OpenRead($path)
    try { $bytes = $sha.ComputeHash($fs) } finally { $fs.Dispose(); $sha.Dispose() }
    return ([BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant()
}
function Expand-Zip([string]$zipPath, [string]$dest) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop
    [IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $dest)
}
function Download-File([string]$url, [string]$dest) {
    $wc = New-Object Net.WebClient
    $wc.Headers.Add('User-Agent', 'Mozilla/5.0')
    try { $wc.DownloadFile($url, $dest) } finally { $wc.Dispose() }
}
function Apply-Patch([string]$path, [string]$old, [string]$new, [string]$label) {
    $raw = [IO.File]::ReadAllText($path, (New-Object Text.UTF8Encoding($false)))
    $text = Normalize $raw
    $o = Normalize $old
    $n = Normalize $new
    if ($text.Contains($n)) { Say ("  {0}: 已打过，跳过" -f $label); return }
    if (-not $text.Contains($o)) { throw ("{0}: 未找到锚点，官方代码可能已改动" -f $label) }
    $text = $text.Replace($o, $n)
    $out = $text.Replace("`n", "`r`n")
    [IO.File]::WriteAllText($path, $out, (New-Object Text.UTF8Encoding($false)))
    Say ("  {0}: 已应用" -f $label)
}

# ---------- 1. 定位安装 ----------
$install = $InstallDir
if (-not $install -or -not (Test-Path -LiteralPath $install)) { $install = Find-InstallDir }
if (-not $install) { Say '找不到 MyFinder 安装目录，补丁中止'; exit 1 }
$exe = Join-Path $install 'outputs\AtkMouseBattery.exe'
if (-not (Test-Path -LiteralPath $exe)) { Say ('缺少主程序: ' + $exe); exit 1 }
$release = Get-Content -LiteralPath (Join-Path $install 'release.json') -Raw | ConvertFrom-Json
$ver = [string]$release.version
Say ('安装目录: ' + $install)
Say ('官方版本: ' + $ver)

$statePath = Join-Path $StateRoot 'state.json'
$state = $null
if (Test-Path -LiteralPath $statePath) {
    try { $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json } catch { }
}
$exeSha = Get-Sha256 $exe
if (-not $Force -and $state -and ([string]$state.version -eq $ver) -and ([string]$state.exeSha256 -eq $exeSha)) {
    Say '补丁已就位，无需处理'
    exit 0
}

# ---------- 2. 准备源码 ----------
$src = Join-Path $StateRoot ('src-' + $ver)
$srcReady = $false
if (Test-Path -LiteralPath (Join-Path $src 'release.json')) {
    try {
        $sr = Get-Content -LiteralPath (Join-Path $src 'release.json') -Raw | ConvertFrom-Json
        if ([string]$sr.version -eq $ver) { $srcReady = $true }
    } catch { }
}
if (-not $srcReady) {
    Say ('获取 ' + $ver + ' 官方源码…')
    if (Test-Path -LiteralPath $src) { Remove-Item -LiteralPath $src -Recurse -Force -ErrorAction SilentlyContinue }
    $zip = Join-Path $StateRoot ('src-' + $ver + '.zip')
    $urls = @(
        ('https://codeload.github.com/wushuai0802/myfinder-device-battery/zip/refs/tags/v' + $ver),
        ('https://codeload.github.com/wushuai0802/myfinder-device-battery/zip/refs/tags/' + $ver)
    )
    $ok = $false
    foreach ($u in $urls) {
        try {
            Say ('  下载 ' + $u)
            Download-File $u $zip
            if ((Test-Path -LiteralPath $zip) -and (Get-Item -LiteralPath $zip).Length -gt 100000) { $ok = $true; break }
        } catch { Say ('  下载失败: ' + $_.Exception.Message) }
    }
    if (-not $ok) { Say '拿不到该版本源码，补丁中止（请手动下载源码放到 host-patch 目录）'; exit 3 }
    $tmp = Join-Path $StateRoot ('x-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    try { Expand-Zip $zip $tmp } catch { Say ('解压失败: ' + $_.Exception.Message); exit 3 }
    $inner = Get-ChildItem -LiteralPath $tmp -Directory | Select-Object -First 1
    if (-not $inner) { Say '源码包结构异常'; exit 3 }
    Move-Item -LiteralPath $inner.FullName -Destination $src
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue
    Say '  源码就绪'
}

# ---------- 3. 打补丁 ----------
$apiServer = Join-Path $src 'scripts\LocalApiServer.cs'
$trayApp = Join-Path $src 'scripts\TrayApp.cs'
foreach ($f in @($apiServer, $trayApp)) {
    if (-not (Test-Path -LiteralPath $f)) { Say ('源码缺文件: ' + $f); exit 3 }
}
Say '应用补丁…'

Apply-Patch $apiServer `
'    // - Strict read-only method whitelist: getSnapshot, listDevices, ping' `
'    // - Strict method whitelist: getSnapshot, listDevices, ping, requestRefresh
    //   requestRefresh only schedules a loopback battery poll; it never writes to devices.' `
'接口白名单注释'

Apply-Patch $apiServer `
'        volatile bool running;
        volatile bool disposed;

        internal LocalApiServer(string sessionFilePath) {' `
'        volatile bool running;
        volatile bool disposed;

        // Set by LocalApiController; invoked on a socket thread, so the handler must
        // marshal to the UI thread itself and rate-limit repeated calls.
        internal Action<string> RefreshRequested;

        internal LocalApiServer(string sessionFilePath) {' `
'服务端刷新回调字段'

Apply-Patch $apiServer `
'        internal bool IsRunning { get { return running && !disposed; } }
        internal int Port { get { return listeningPort; } }
        internal string SessionFilePath { get { return sessionFilePath; } }' `
'        internal bool IsRunning { get { return running && !disposed; } }
        internal int Port { get { return listeningPort; } }
        internal string SessionFilePath { get { return sessionFilePath; } }
        // Number of live SSE consumers (e.g. the skin widget).
        internal int SubscriberCount { get { lock (stateGate) return sseClients.Count; } }' `
'订阅者计数'

Apply-Patch $apiServer `
'            if (method == "ping") {
                return "{\"jsonrpc\":\"2.0\",\"id\":" + idRaw + ",\"result\":{\"ok\":true,\"schema\":1,\"appVersion\":\"" + EscapeJson(AppRuntime.Version) + "\"}}";
            }
            return JsonRpcError(idRaw, -32601, "Method not found");' `
'            if (method == "ping") {
                return "{\"jsonrpc\":\"2.0\",\"id\":" + idRaw + ",\"result\":{\"ok\":true,\"schema\":1,\"appVersion\":\"" + EscapeJson(AppRuntime.Version) + "\"}}";
            }
            if (method == "requestRefresh") {
                var callback = RefreshRequested;
                if (callback == null) return JsonRpcError(idRaw, -32000, "Refresh unavailable");
                string targetDeviceId = null;
                object paramsObj;
                if (obj.TryGetValue("params", out paramsObj)) {
                    var p = paramsObj as Dictionary<string, object>;
                    object deviceObj;
                    if (p != null && p.TryGetValue("deviceId", out deviceObj)) targetDeviceId = deviceObj as string;
                }
                try {
                    callback(targetDeviceId);
                    return "{\"jsonrpc\":\"2.0\",\"id\":" + idRaw + ",\"result\":{\"accepted\":true}}";
                } catch (Exception) {
                    return JsonRpcError(idRaw, -32603, "Refresh failed");
                }
            }
            return JsonRpcError(idRaw, -32601, "Method not found");' `
'requestRefresh 方法'

Apply-Patch $apiServer `
'        internal bool IsRunning { get { return !disposed && server != null && server.IsRunning; } }' `
'        internal bool IsRunning { get { return !disposed && server != null && server.IsRunning; } }
        internal bool HasSubscriber { get { return IsRunning && server.SubscriberCount > 0; } }' `
'控制器订阅属性'

Apply-Patch $apiServer `
'                var next = new LocalApiServer(sessionFilePath);
                string snap, devs;' `
'                var next = new LocalApiServer(sessionFilePath);
                next.RefreshRequested = delegate(string deviceId) { owner.RequestExternalRefresh(deviceId); };
                string snap, devs;' `
'绑定刷新委托'

Apply-Patch $trayApp `
'        readonly System.Windows.Forms.Timer refresh=new System.Windows.Forms.Timer();' `
'        readonly System.Windows.Forms.Timer refresh=new System.Windows.Forms.Timer();
        System.Windows.Forms.Timer fastRefresh;' `
'快轮询定时器字段'

Apply-Patch $trayApp `
'            refresh.Interval=DeviceSettings.Current.BackgroundSeconds*1000;refresh.Tick+=delegate {if(!panelOpen){RequestRead(true,false);RequestHeadsetRead(false);RequestAudioRead(false);RequestWirelessRead(false);}};refresh.Start();' `
'            refresh.Interval=DeviceSettings.Current.BackgroundSeconds*1000;refresh.Tick+=delegate {if(!panelOpen){RequestRead(true,false);RequestHeadsetRead(false);RequestAudioRead(false);RequestWirelessRead(false);}};refresh.Start();
            EnsureFastRefresh();' `
'启动快轮询'

Apply-Patch $trayApp `
'        public void RefreshWireless(string deviceId=null){manualRefresh=true;RequestWirelessRead(true,deviceId);UpdateIcon();}' `
'        public void RefreshWireless(string deviceId=null){manualRefresh=true;RequestWirelessRead(true,deviceId);UpdateIcon();}
        // While a skin widget keeps an SSE stream open, poll wireless devices every 10s instead
        // of every BackgroundSeconds. Costs nothing when nobody is subscribed.
        void EnsureFastRefresh(){
            if(fastRefresh!=null||disposed)return;
            fastRefresh=new System.Windows.Forms.Timer{Interval=10000};
            fastRefresh.Tick+=delegate{if(!disposed&&!panelOpen&&localApi!=null&&localApi.HasSubscriber)RequestWirelessRead(false);};
            fastRefresh.Start();
        }
        // Called from the local-API socket thread when an external consumer (skin widget)
        // asks for fresh readings. Hop to the UI thread and allow at most one forced poll per 2s.
        int lastExternalRefreshTick;
        internal void RequestExternalRefresh(string deviceId){
            if(disposed)return;
            int now=Environment.TickCount;
            int prev=System.Threading.Interlocked.Exchange(ref lastExternalRefreshTick,now);
            if(unchecked(now-prev)<2000)return;
            try{
                if(dispatch.IsHandleCreated&&dispatch.InvokeRequired)dispatch.BeginInvoke((MethodInvoker)delegate{if(!disposed)RefreshWireless(deviceId);});
                else RefreshWireless(deviceId);
            }catch(InvalidOperationException){}
        }' `
'刷新入口方法'

Apply-Patch $trayApp `
'            double minWirelessInterval=panelOpen?7.5:Math.Max(15.0,DeviceSettings.Current.BackgroundSeconds-5.0);' `
'            double minWirelessInterval=panelOpen?7.5:localApi!=null&&localApi.HasSubscriber?10.0:Math.Max(15.0,DeviceSettings.Current.BackgroundSeconds-5.0);' `
'无线限流分支'

Apply-Patch $trayApp `
'            if(localApi!=null)localApi.Dispose();' `
'            if(fastRefresh!=null){fastRefresh.Stop();fastRefresh.Dispose();fastRefresh=null;}
            if(localApi!=null)localApi.Dispose();' `
'退出清理'

# ---------- 4. 编译 ----------
Say '编译主程序…'
$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { Say '找不到 csc.exe'; exit 4 }
$build = Join-Path $StateRoot ('build-' + $ver)
New-Item -ItemType Directory -Path $build -Force | Out-Null
$asmVersion = [string]$release.assemblyVersion
if ([string]::IsNullOrWhiteSpace($asmVersion)) { $asmVersion = ($ver.Split('-')[0] + '.0') }
$asmPath = Join-Path $build 'AssemblyInfo.generated.cs'
$asmText = @"
using System.Reflection;
[assembly: AssemblyTitle("MyFinder Device Battery")]
[assembly: AssemblyProduct("MyFinder Device Battery")]
[assembly: AssemblyDescription("Local mouse, headset and keyboard battery cards for Windows")]
[assembly: AssemblyVersion("$asmVersion")]
[assembly: AssemblyFileVersion("$asmVersion")]
[assembly: AssemblyInformationalVersion("$ver")]
"@
[IO.File]::WriteAllText($asmPath, $asmText, (New-Object Text.UTF8Encoding($false)))

$uiSources = @(Get-ChildItem -LiteralPath (Join-Path $src 'scripts') -Filter '*.cs' -File |
    Where-Object { $_.Name -notin @('Probe.cs', 'Tests.cs', 'AssemblyInfo.cs') } |
    Sort-Object Name | ForEach-Object { $_.FullName })
$icon = Join-Path $src 'assets\app-icon.ico'
$manifest = Join-Path $src 'scripts\app.manifest'
$schema = Join-Path $src 'engine\device_pack_schema.json'
foreach ($need in @($icon, $manifest, $schema)) {
    if (-not (Test-Path -LiteralPath $need)) { Say ('编译依赖缺失: ' + $need); exit 4 }
}
$outExe = Join-Path $build 'AtkMouseBattery.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /debug:pdbonly /codepage:65001 `
    ("/win32icon:" + $icon) ("/win32manifest:" + $manifest) `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:Accessibility.dll `
    /reference:System.Runtime.Serialization.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
    ("/resource:" + $schema + ',DevicePackSchema') `
    ("/out:" + $outExe) $uiSources $asmPath | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $outExe)) { Say '编译失败'; exit 4 }
$builtSize = (Get-Item -LiteralPath $outExe).Length
Say ('  编译完成: ' + $builtSize + ' 字节')

# ---------- 5. 部署 ----------
$running = Get-Process -Name AtkMouseBattery -ErrorAction SilentlyContinue
if ($running) {
    if (-not $Restart) {
        Say '主程序正在运行，无法替换。加 -Restart 或手动关闭后重试'
        exit 2
    }
    Say '停止主程序…'
    $running | Stop-Process -Force
    Start-Sleep -Seconds 2
}
Copy-Item -LiteralPath $exe -Destination ($exe + '.pre-patch') -Force
Copy-Item -LiteralPath $outExe -Destination $exe -Force
$newSha = Get-Sha256 $exe
$stateObj = [ordered]@{
    version = $ver
    exeSha256 = $newSha
    patchedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    source = $src
    patchedExe = $outExe
}
[IO.File]::WriteAllText($statePath, ($stateObj | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))
Say ('补丁已部署: ' + $exe)

if ($Restart) {
    $bat = Join-Path $install '启动.bat'
    if (Test-Path -LiteralPath $bat) {
        Say '重新启动主程序…'
        Start-Process -FilePath $bat -WorkingDirectory $install -WindowStyle Hidden
    }
}
Say '完成'
exit 0
