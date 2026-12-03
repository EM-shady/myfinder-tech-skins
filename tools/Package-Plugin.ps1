# MyFinder 科技感皮肤包 —— 发布打包
# 用法：
#   .\tools\Package-Plugin.ps1 -Version 0.1.1 -Repo 用户名/仓库名
#   .\tools\Package-Plugin.ps1 -Version 0.1.1 -ManifestBase https://raw.githubusercontent.com/用户名/仓库名/main/skins
# 产出：
#   dist\update.json          更新清单（客户端读这个）
#   dist\skins-v<版本>.zip    Release 归档（手动下载用）
#   update.json               仓库根的同名清单（提交进 Git 用）
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Repo,
    [string]$Branch = 'main',
    [string]$ManifestBase,
    [string]$Notes = '',
    [string]$OutDir,
    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($root)) { $root = (Get-Location).Path }
$root = [System.IO.Path]::GetFullPath($root)
if (-not $OutDir) { $OutDir = Join-Path $root 'dist' }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

if (-not $ManifestBase) {
    if (-not $Repo) { throw '需要 -Repo 用户名/仓库名 或 -ManifestBase 完整地址前缀' }
    $ManifestBase = "https://raw.githubusercontent.com/$Repo/$Branch/skins"
}
$ManifestBase = $ManifestBase.TrimEnd('/')

$skinDir = Join-Path $root 'plugin\skins'
$files = @(Get-ChildItem -LiteralPath $skinDir -Filter '*.json' -File |
    Where-Object { $_.Name -notlike 'skin.schema.json' -and $_.Name -match '^[a-z0-9][a-z0-9\-]*\.json$' } |
    Sort-Object Name)

if ($files.Count -eq 0) { throw "在 $skinDir 没有找到皮肤文件" }

$entries = @()
foreach ($f in $files) {
    $hash = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $entries += [ordered]@{
        path   = $f.Name
        url    = "$ManifestBase/$($f.Name)"
        sha256 = $hash
        bytes  = $f.Length
    }
}

$manifest = [ordered]@{
    schema      = 1
    version     = $Version
    publishedAt = (Get-Date).ToString('yyyy-MM-dd')
    notes       = if ($Notes) { $Notes } else { "皮肤包 $Version" }
    files       = $entries
    removed     = @()
}

$json = $manifest | ConvertTo-Json -Depth 6
$utf8 = New-Object System.Text.UTF8Encoding($false)

$manifestPath = Join-Path $OutDir 'update.json'
[System.IO.File]::WriteAllText($manifestPath, $json, $utf8)
[System.IO.File]::WriteAllText((Join-Path $root 'update.json'), $json, $utf8)

# 仓库根同步一份 skins\，raw 地址按 /main/skins/文件名 取
$repoSkinDir = Join-Path $root 'skins'
New-Item -ItemType Directory -Path $repoSkinDir -Force | Out-Null
foreach ($f in $files) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $repoSkinDir $f.Name) -Force }

Write-Host ("MANIFEST OK: $manifestPath  ({0} files)" -f $entries.Count)
foreach ($e in $entries) { Write-Host ("  " + $e.path.PadRight(22) + $e.sha256.Substring(0, 12) + "…  " + $e.bytes + "B") }

if (-not $NoZip) {
    $zip = Join-Path $OutDir ("skins-v{0}.zip" -f $Version)
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    $staging = Join-Path $env:TEMP ("mfdb-pack-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    try {
        Copy-Item -Path (Join-Path $skinDir '*.json') -Destination $staging -Force
        Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $staging 'update.json') -Force
        Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip -CompressionLevel Optimal
    } finally {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host ("ZIP OK: $zip  ({0}KB)" -f [math]::Round((Get-Item -LiteralPath $zip).Length / 1KB, 1))
}
