# macOS 本地组件插件示例

最小可运行的 macOS 插件：入口是 `run.sh`，由 `/bin/sh` 执行，每 30 秒输出一次组件 JSON。

## 安装

1. 把整个目录复制到：

   `~/Library/Application Support/WinIslands/plugins/com.winislands.sample.hello-world-macos`

2. 打开 WinIslands → 设置 → 插件 → 重新扫描。
3. 展开灵动岛，底部会出现「macOS 插件 · 时间」胶囊。

也可以在设置页用「导入 ZIP」安装：先把目录打包为 zip，且 `plugin.json` 位于压缩包根目录。

## 修改后重新签名

编辑器修改 `run.sh` 后必须更新 `plugin.json` 里的 `sha256`，否则插件会显示未通过校验：

```bash
shasum -a 256 run.sh
```

## 说明

- 不要在脚本里输出日志到 stdout；日志写到 stderr。
- 需要 Python / Node 等解释器时，改用 `"entry": "status.py"` 或设置 `"interpreter": "python3"`。
