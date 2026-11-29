#!/bin/sh
# WinIslands macOS 本地组件插件示例。
# /bin/sh 直接执行，只向 stdout 输出一个 JSON 对象。
printf '{"components":[{"id":"clock","text":"macOS 插件 · %s","icon":"🧩","tooltip":"由 /bin/sh 插件脚本贡献","show_when_playing":true,"show_when_idle":true,"order":50}]}\n' "$(date '+%H:%M:%S')"
