#!/bin/bash
# BraidKit 发布脚本
# 用法: ./publish.sh [version]
# 示例: ./publish.sh 0.3.0  （发布到 Publish/0.3.0/）

set -euo pipefail

APP="BraidKit"
ROOT="$(cd "$(dirname "$0")" && pwd)"
VERSION="${1:-Latest}"
PUBLISH_DIR="$ROOT/Publish/$VERSION"
AOT_DIR="$PUBLISH_DIR/osx-arm64"
SKILL_DIR="$PUBLISH_DIR/sequence-analysis"

echo "═══ BraidKit 发布: $VERSION ═══"
echo ""

# ── Step 1: 构建 AOT 原生二进制 ──
echo ">>> 构建 CLI ($APP)..."
dotnet publish "$ROOT/BraidKit.CLI" -c Release \
    -o "$AOT_DIR/CLI" \
    --self-contained \
    -p:PublishAot=true \
    -p:StripSymbols=true \
    -p:InvariantGlobalization=true
echo "  → $AOT_DIR/CLI/$APP"

echo ">>> 构建 MCP Server..."
dotnet publish "$ROOT/BraidKit.MCP" -c Release \
    -o "$AOT_DIR/MCP" \
    --self-contained \
    -p:PublishAot=true \
    -p:StripSymbols=true \
    -p:InvariantGlobalization=true
echo "  → $AOT_DIR/MCP/$APP-MCP"

# ── Step 2: 复制 Skill 模板 ──
echo ""
echo ">>> 复制 Skill 模板..."
rm -rf "$SKILL_DIR"
cp -R "$ROOT/SkillTemplate/sequence-analysis" "$SKILL_DIR"

# 替换 __OS__ 占位符
if [[ "$(uname)" == "Darwin" ]]; then
    sed -i '' 's/__OS__/osx-arm64/g' "$SKILL_DIR/SKILL.md"
else
    sed -i 's/__OS__/linux-x64/g' "$SKILL_DIR/SKILL.md"
fi
echo "  → $SKILL_DIR/SKILL.md"

# ── Step 3: 复制许可证和说明 ──
echo ""
echo ">>> 复制文档..."
cp "$ROOT/LICENSE" "$PUBLISH_DIR/" 2>/dev/null || true
cp "$ROOT/README.md" "$PUBLISH_DIR/" 2>/dev/null || true
cp "$ROOT/AGENTS.md" "$PUBLISH_DIR/" 2>/dev/null || true

# ── Step 4: 更新 Latest 符号链接 ──
if [[ "$VERSION" != "Latest" ]]; then
    rm -rf "$ROOT/Publish/Latest"
    ln -s "$VERSION" "$ROOT/Publish/Latest"
    echo "  → Publish/Latest → $VERSION"
fi

# ── Step 5: 摘要 ──
echo ""
echo "═══ 发布完成 ═══"
echo "  版本: $VERSION"
echo "  CLI:  $AOT_DIR/CLI/$APP"
echo "  MCP:  $AOT_DIR/MCP/$APP-MCP"
echo "  Skill: $SKILL_DIR/SKILL.md"
echo "  Docs: $PUBLISH_DIR/README.md"
echo ""
echo "  总大小:"
du -sh "$AOT_DIR" 2>/dev/null || echo "  (计算中...)"
