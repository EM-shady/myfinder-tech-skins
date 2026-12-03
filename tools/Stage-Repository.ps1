# 把工程整理成可直接拖进 GitHub 网页上传的干净目录
# 用法： .\tools\Stage-Repository.ps1
param([string]$Target)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($root)) { $root = (Get-Location).Path }
$root = [System.IO.Path]::GetFullPath($root)
if ([string]::IsNullOrWhiteSpace($Target)) { $Target = Join-Path $root 'repo-staging' }

if (Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Recurse -Force }
New-Item -ItemType Directory -Path $Target -Force | Out-Null

function Copy-ItemSafe([string]$src, [string]$dstDir) {
    if (-not (Test-Path -LiteralPath $src)) { return }
    New-Item -ItemType Directory -Path $dstDir -Force | Out-Null
    Copy-Item -LiteralPath $src -Destination $dstDir -Recurse -Force
}

# 根文件
foreach ($f in @('update.json', 'README.md', 'LICENSE', 'NOTICE', 'THIRD_PARTY_NOTICES.md', '.gitignore')) {
    Copy-ItemSafe (Join-Path $root $f) $Target
}

# 发布用皮肤（raw 地址指向这个目录）
$repoSkinDst = Join-Path $Target 'skins'
New-Item -ItemType Directory -Path $repoSkinDst -Force | Out-Null
Copy-Item -Path (Join-Path $root 'skins\*.json') -Destination $repoSkinDst -Force

# 插件源码与构建
$pluginDst = Join-Path $Target 'plugin'
Copy-ItemSafe (Join-Path $root 'plugin\build.ps1') $pluginDst
Copy-ItemSafe (Join-Path $root 'plugin\src') $pluginDst
Copy-ItemSafe (Join-Path $root 'plugin\tests') $pluginDst
Copy-ItemSafe (Join-Path $root 'plugin\skins') $pluginDst
Copy-ItemSafe (Join-Path $root 'plugin\vendored-skins') $pluginDst

# 工具
Copy-ItemSafe (Join-Path $root 'tools') $Target

$files = @(Get-ChildItem -LiteralPath $Target -Recurse -File)
$size = ($files | Measure-Object -Property Length -Sum).Sum
Write-Host ("STAGING OK: $Target")
Write-Host ("  {0} 个文件，{1} KB" -f $files.Count, [math]::Round($size / 1KB, 1))
$files | Group-Object { $_.DirectoryName.Replace($Target, '').TrimStart('\') } |
    Sort-Object Name |
    ForEach-Object { Write-Host ("  {0,-24} {1}" -f ($(if ($_.Name) { $_.Name } else { '(根)' }) + '\'), $_.Count) }
