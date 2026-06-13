#!/bin/bash
# 从 BinToolkit 同步 Sequentia 到 BraidKit
# 用法: ./sync-sequentia.sh
# 在 BinToolkit 中修改 Sequentia 后运行此脚本，
# 将变更复制到 BraidKit 并提交。

set -euo pipefail

SRC="../BinToolkit/Sequentia"
DST="Sequentia"

if [ ! -d "$SRC" ]; then
    echo "错误: 未找到 $SRC"
    echo "确保 BinToolkit 和 BraidKit 在同一级目录"
    exit 1
fi

echo "正在从 $SRC 同步到 $DST ..."

# 删除旧文件并复制
rm -rf "$DST"
cp -R "$SRC" "$DST"

# 移除 .git 目录（如果有）
rm -rf "$DST/.git" 2>/dev/null || true

echo "完成。已同步 $(find "$DST" -name '*.cs' | wc -l | tr -d ' ') 个源文件。"
echo "请提交 BraidKit 中的变更。"
