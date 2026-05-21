<#
.SYNOPSIS
    启动一个 Python HTTP 测试服务器，监听 3000 端口
.DESCRIPTION
    用于本地测试 TunnelSharp 的端口转发功能。
    默认在 127.0.0.1:3000 启动一个简单的 HTTP 服务器。
.PARAMETER Port
    监听端口，默认 3000
.PARAMETER BindAddr
    绑定地址，默认 127.0.0.1
#>
param(
    [int]$Port = 3000,
    [string]$BindAddr = "127.0.0.1"
)

$ErrorActionPreference = "Stop"

# 检查 Python 是否可用
$python = $null
foreach ($cmd in @("python", "python3", "py")) {
    try {
        $version = & $cmd --version 2>&1
        if ($LASTEXITCODE -eq 0) {
            $python = $cmd
            Write-Host "Found: $cmd ($version)" -ForegroundColor Green
            break
        }
    } catch {
        continue
    }
}

if (-not $python) {
    Write-Error "Python not found. Please install Python 3."
    exit 1
}

Write-Host "Starting HTTP server on http://${BindAddr}:${Port}" -ForegroundColor Cyan
Write-Host "Press Ctrl+C to stop" -ForegroundColor Yellow
Write-Host ""

& $python -m http.server $Port --bind $BindAddr
