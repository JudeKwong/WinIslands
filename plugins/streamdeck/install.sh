#!/usr/bin/env bash
# WinIslands Stream Deck plugin installer for macOS 11 (Big Sur) and newer.
# Copies the plugin into the per-user Stream Deck Plugins folder.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SRC="$HERE/com.judekwong.winislands.sdPlugin"
DEST="$HOME/Library/Application Support/com.elgato.StreamDeck/Plugins"

if [ ! -d "$SRC" ]; then
  echo "未找到插件目录：$SRC" >&2
  exit 1
fi

mkdir -p "$DEST"
# ditto 会覆盖同名目录，不触碰其它插件。
ditto "$SRC" "$DEST/com.judekwong.winislands.sdPlugin"
echo "已安装到：$DEST/com.judekwong.winislands.sdPlugin"
echo "请重启 Stream Deck，在动作列表中找到 WinIslands。"
