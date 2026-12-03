# 本地更新源（仅用于测试检查更新链路，不随发布分发）
# 用法： .\tools\LocalUpdateServer.ps1 -Port 8899
param([int]$Port = 8899)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$skinDir = Join-Path $root 'plugin\skins'

$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add("http://127.0.0.1:$Port/")
$listener.Start()
Write-Host "LISTEN http://127.0.0.1:$Port/  root=$skinDir"

while ($listener.IsListening) {
    $ctx = $listener.GetContext()
    $rel = [Uri]::UnescapeDataString($ctx.Request.Url.AbsolutePath).TrimStart('/')
    $status = 404
    $body = [byte[]]@()
    if ($rel -eq 'update.json') {
        $p = Join-Path $root 'update.json'
        if (Test-Path -LiteralPath $p) { $body = [IO.File]::ReadAllBytes($p); $status = 200 }
    }
    elseif ($rel -like 'skins/*.json') {
        $name = Split-Path -Leaf $rel
        $p = Join-Path $skinDir $name
        if ((Test-Path -LiteralPath $p) -and $name -notlike '*..*') {
            $body = [IO.File]::ReadAllBytes($p); $status = 200
        }
    }
    $ctx.Response.StatusCode = $status
    $ctx.Response.ContentType = 'application/json; charset=utf-8'
    $ctx.Response.ContentLength64 = $body.Length
    if ($body.Length -gt 0) { $ctx.Response.OutputStream.Write($body, 0, $body.Length) }
    $ctx.Response.OutputStream.Close()
    Write-Host ("  {0} {1} -> {2} ({3}B)" -f $ctx.Request.HttpMethod, $rel, $status, $body.Length)
}
