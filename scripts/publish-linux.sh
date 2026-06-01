#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(dirname "$SCRIPT_DIR")"
OUTPUT_DIR="$ROOT_DIR/publish/linux-x64"
CONFIGURATION="${1:-Release}"
RID="linux-x64"

echo "=========================================="
echo " TunnelSharp Linux 发布"
echo " 配置: $CONFIGURATION | RID: $RID"
echo " 输出目录: $OUTPUT_DIR"
echo "=========================================="

rm -rf "$OUTPUT_DIR"
mkdir -p "$OUTPUT_DIR"

# --- 1. CLI (Self-Contained, 需在 Linux 上做 AOT) ---
echo ""
echo "[1/3] 发布 TunnelSharp.Cli (self-contained) ..."
echo "  注意: AOT 不支持跨平台编译，已降级为 self-contained 发布。"
echo "  如需 AOT 二进制，请在 Linux 上运行:"
echo "    dotnet publish src/TunnelSharp.Cli -c Release -r linux-x64 --self-contained -o cli"

dotnet publish "$ROOT_DIR/src/TunnelSharp.Cli/TunnelSharp.Cli.csproj" \
    -c "$CONFIGURATION" \
    -r "$RID" \
    --self-contained \
    -p:PublishAot=false \
    -p:PublishSingleFile=true \
    -p:PublishTrimmed=true \
    -o "$OUTPUT_DIR/cli"

echo "  ✓ CLI 发布完成 (self-contained, trimmed, single-file)"

# --- 2. Client.UI (Blazor Server SSR) ---
echo ""
echo "[2/3] 发布 TunnelSharp.Client.UI ..."
dotnet publish "$ROOT_DIR/src/TunnelSharp.Client.UI/TunnelSharp.Client.UI.csproj" \
    -c "$CONFIGURATION" \
    -r "$RID" \
    --self-contained \
    -o "$OUTPUT_DIR/client-ui"

echo "  ✓ Client.UI 发布完成"

# --- 3. Management.UI (Blazor Server SSR + 内嵌服务端) ---
echo ""
echo "[3/3] 发布 TunnelSharp.Management.UI ..."
dotnet publish "$ROOT_DIR/src/TunnelSharp.Management.UI/TunnelSharp.Management.UI.csproj" \
    -c "$CONFIGURATION" \
    -r "$RID" \
    --self-contained \
    -o "$OUTPUT_DIR/management-ui"

echo "  ✓ Management.UI 发布完成"

# --- 汇总 ---
echo ""
echo "=========================================="
echo " 发布完成!"
echo "=========================================="
echo ""
echo "产物目录:"
du -sh "$OUTPUT_DIR"/* 2>/dev/null || true
echo ""
echo "总计:"
du -sh "$OUTPUT_DIR" 2>/dev/null || true
