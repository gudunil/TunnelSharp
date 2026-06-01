#!/usr/bin/env bash
set -euo pipefail

# 在 Linux 服务器上运行此脚本，为 CLI 生成 AOT 原生二进制
# 前置条件: .NET 10 SDK 已安装

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(dirname "$SCRIPT_DIR")"
OUTPUT_DIR="$ROOT_DIR/publish/linux-x64-aot"
CONFIGURATION="${1:-Release}"
RID="linux-x64"

echo "=========================================="
echo " TunnelSharp CLI AOT 编译"
echo " 配置: $CONFIGURATION | RID: $RID"
echo "=========================================="

rm -rf "$OUTPUT_DIR"
mkdir -p "$OUTPUT_DIR"

dotnet publish "$ROOT_DIR/src/TunnelSharp.Cli/TunnelSharp.Cli.csproj" \
    -c "$CONFIGURATION" \
    -r "$RID" \
    --self-contained \
    -o "$OUTPUT_DIR"

echo ""
echo "✓ AOT 编译完成"
du -sh "$OUTPUT_DIR"
