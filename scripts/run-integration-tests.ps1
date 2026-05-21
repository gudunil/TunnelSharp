#!/usr/bin/env pwsh
#Requires -Version 7.0

<#
.SYNOPSIS
    运行 TunnelSharp 集成测试套件

.DESCRIPTION
    此脚本按顺序运行所有集成测试，生成测试报告，
    并在测试失败时返回非零退出代码。

.PARAMETER Configuration
    构建配置 (Debug 或 Release)，默认为 Debug

.PARAMETER NoBuild
    跳过构建步骤

.PARAMETER Verbose
    显示详细输出

.PARAMETER Filter
    测试过滤器 (例如: "FullyQualifiedName~TcpProxy")

.PARAMETER Parallel
    并行运行测试

.EXAMPLE
    ./scripts/run-integration-tests.ps1

.EXAMPLE
    ./scripts/run-integration-tests.ps1 -Configuration Release -Verbose

.EXAMPLE
    ./scripts/run-integration-tests.ps1 -Filter "FullyQualifiedName~MemoryLeak"
#>

param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [switch]$NoBuild,

    [switch]$Verbose,

    [string]$Filter,

    [switch]$Parallel
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$ProjectRoot = Split-Path -Parent $PSScriptRoot
$TestProject = Join-Path $ProjectRoot "tests/TunnelSharp.Server.Tests/TunnelSharp.Server.Tests.csproj"
$TestResultsDir = Join-Path $ProjectRoot "TestResults"
$ReportFile = Join-Path $TestResultsDir "integration-tests-report.xml"

function Write-Header {
    param([string]$Message)
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host " $Message" -ForegroundColor Cyan
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host ""
}

function Write-Step {
    param([string]$Message)
    Write-Host "[INFO] $Message" -ForegroundColor Green
}

function Write-Warning {
    param([string]$Message)
    Write-Host "[WARN] $Message" -ForegroundColor Yellow
}

function Write-Error {
    param([string]$Message)
    Write-Host "[ERROR] $Message" -ForegroundColor Red
}

function Test-Command {
    param([string]$Command)
    $result = Get-Command $Command -ErrorAction SilentlyContinue
    return $null -ne $result
}

function Invoke-Build {
    Write-Header "构建测试项目"

    $buildArgs = @(
        "build",
        $TestProject,
        "-c", $Configuration,
        "--no-incremental"
    )

    if ($Verbose) {
        $buildArgs += "-v:detailed"
    }

    Write-Step "运行: dotnet $($buildArgs -join ' ')"
    & dotnet $buildArgs

    if ($LASTEXITCODE -ne 0) {
        Write-Error "构建失败"
        exit 1
    }

    Write-Step "构建成功"
}

function Invoke-IntegrationTests {
    Write-Header "运行集成测试"

    if (-not (Test-Path $TestResultsDir)) {
        New-Item -ItemType Directory -Path $TestResultsDir -Force | Out-Null
    }

    $testArgs = @(
        "test",
        $TestProject,
        "-c", $Configuration,
        "--no-build",
        "--logger", "trx;LogFileName=integration-tests-report.trx",
        "--logger", "console;verbosity=detailed",
        "--results-directory", $TestResultsDir
    )

    if ($Filter) {
        $testArgs += "--filter"
        $testArgs += $Filter
    }
    else {
        $testArgs += "--filter"
        $testArgs += "Category=Integration"
    }

    if (-not $Parallel) {
        $testArgs += "--logger"
        $testArgs += "html;LogFileName=integration-tests-report.html"
    }

    if ($Verbose) {
        $testArgs += "-v:detailed"
    }

    Write-Step "运行: dotnet $($testArgs -join ' ')"
    & dotnet $testArgs

    return $LASTEXITCODE
}

function Invoke-MemoryLeakTests {
    Write-Header "运行内存泄漏检测测试"

    $memoryTestArgs = @(
        "test",
        $TestProject,
        "-c", $Configuration,
        "--no-build",
        "--filter", "Category=Memory",
        "--logger", "trx;LogFileName=memory-tests-report.trx",
        "--results-directory", $TestResultsDir
    )

    if ($Verbose) {
        $memoryTestArgs += "-v:detailed"
    }

    Write-Step "运行: dotnet $($memoryTestArgs -join ' ')"
    & dotnet $memoryTestArgs

    return $LASTEXITCODE
}

function Invoke-PerformanceTests {
    Write-Header "运行性能测试"

    $perfTestArgs = @(
        "test",
        $TestProject,
        "-c", $Configuration,
        "--no-build",
        "--filter", "Category=Performance",
        "--logger", "trx;LogFileName=performance-tests-report.trx",
        "--results-directory", $TestResultsDir
    )

    if ($Verbose) {
        $perfTestArgs += "-v:detailed"
    }

    Write-Step "运行: dotnet $($perfTestArgs -join ' ')"
    & dotnet $perfTestArgs

    return $LASTEXITCODE
}

function Show-Summary {
    param(
        [int]$IntegrationResult,
        [int]$MemoryResult,
        [int]$PerformanceResult
    )

    Write-Header "测试摘要"

    $totalTests = 0
    $passedTests = 0
    $failedTests = 0

    $trxFiles = Get-ChildItem -Path $TestResultsDir -Filter "*.trx" -Recurse

    foreach ($trxFile in $trxFiles) {
        [xml]$trx = Get-Content $trxFile
        $counters = $trx.TestRun.ResultSummary.Counters
        $totalTests += [int]$counters.total
        $passedTests += [int]$counters.passed
        $failedTests += [int]$counters.failed
    }

    Write-Host "总测试数: $totalTests" -ForegroundColor Cyan
    Write-Host "通过: $passedTests" -ForegroundColor Green
    Write-Host "失败: $failedTests" -ForegroundColor $(if ($failedTests -gt 0) { "Red" } else { "Green" })

    Write-Host ""
    Write-Host "集成测试: " -NoNewline
    if ($IntegrationResult -eq 0) {
        Write-Host "通过" -ForegroundColor Green
    }
    else {
        Write-Host "失败" -ForegroundColor Red
    }

    Write-Host "内存测试: " -NoNewline
    if ($MemoryResult -eq 0) {
        Write-Host "通过" -ForegroundColor Green
    }
    else {
        Write-Host "失败" -ForegroundColor Red
    }

    Write-Host "性能测试: " -NoNewline
    if ($PerformanceResult -eq 0) {
        Write-Host "通过" -ForegroundColor Green
    }
    else {
        Write-Host "失败" -ForegroundColor Red
    }

    Write-Host ""
    Write-Host "测试报告位置: $TestResultsDir" -ForegroundColor Cyan

    if ($failedTests -gt 0) {
        Write-Host ""
        Write-Warning "有 $failedTests 个测试失败，请检查测试报告"
        exit 1
    }
}

# 主程序入口
Write-Header "TunnelSharp 集成测试套件"
Write-Host "配置: $Configuration"
Write-Host "项目根目录: $ProjectRoot"
Write-Host "测试项目: $TestProject"

# 检查 dotnet 命令
if (-not (Test-Command "dotnet")) {
    Write-Error "未找到 dotnet 命令，请安装 .NET SDK"
    exit 1
}

# 显示 .NET 版本
$dotnetVersion = & dotnet --version
Write-Host ".NET SDK 版本: $dotnetVersion"

# 构建
if (-not $NoBuild) {
    Invoke-Build
}
else {
    Write-Warning "跳过构建步骤"
}

# 运行测试
$integrationResult = Invoke-IntegrationTests
$memoryResult = Invoke-MemoryLeakTests
$performanceResult = Invoke-PerformanceTests

# 显示摘要
Show-Summary -IntegrationResult $integrationResult -MemoryResult $memoryResult -PerformanceResult $performanceResult
