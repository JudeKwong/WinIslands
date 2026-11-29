# WinIslands Stream Deck 插件

把 WinIslands 灵动岛接到 Stream Deck：一键推卡片、一键把剪贴板发上岛、一键执行岛内动作。

| 动作 | UUID | 说明 |
|---|---|---|
| 推送到灵动岛 | `com.judekwong.winislands.push` | 推送预设的标题 / 正文 / 类型 / 时长 |
| 剪贴板发上岛 | `com.judekwong.winislands.clipboard` | 读取剪贴板文本，第一行作标题、其余作正文 |
| 岛内动作 | `com.judekwong.winislands.action` | 上一页 / 下一页 / 勿扰 / 显隐 / 歌词 / 设置 / 清空推送 |

插件只访问 `http://127.0.0.1:<端口>`，不上传任何数据。

## 安装

1. 确保 WinIslands 已启用「上岛 API」（设置 → 上岛 API），记下端口（默认 `9840`）。
2. 运行安装脚本：

Windows：

```powershell
powershell -ExecutionPolicy Bypass -File plugins\streamdeck\install.ps1
```

macOS 11 (Big Sur) 及以上：

```bash
bash plugins/streamdeck/install.sh
```

macOS 脚本使用系统自带的 `ditto` 复制到 `~/Library/Application Support/com.elgato.StreamDeck/Plugins`，剪贴板动作使用系统自带 `/usr/bin/pbpaste`，不引入额外依赖。

3. 重启 Stream Deck，在动作列表里找到 **WinIslands** 分类。
4. 拖入按键后，在右侧属性面板填写端口；如果设置过 Token（或配对过手机后从「上岛 API」页复制 Token），一并填入。
5. 点「测试连接」确认显示 `已连接 · WinIslands x.y.z`。

`install.ps1` 只做复制，不会结束或重启 Stream Deck 进程；如果 Stream Deck 正在运行，插件会在下次启动时加载。

## 目录

```
com.judekwong.winislands.sdPlugin/
├─ manifest.json          # Stream Deck 清单（3 个动作）
├─ bin/plugin.js          # 插件本体（零依赖，内置最小 WebSocket 客户端）
├─ ui/inspector.html      # 属性面板
└─ imgs/                  # 图标（由 tools/make-icons.py 生成）
```

## 开发与验证

```powershell
# 1) 直接调用 API 的自检（不需要安装 Stream Deck）
node plugins\streamdeck\com.judekwong.winislands.sdPlugin\bin\plugin.js --selftest 9840

# 2) 端到端：模拟 Stream Deck 主机，驱动注册 / keyDown / 属性面板
node plugins\streamdeck\test\mock-streamdeck.js 9840

# 3) 重新生成图标
python plugins\streamdeck\tools\make-icons.py
```

`mock-streamdeck.js` 会真的向运行中的 WinIslands 推送卡片，并断言活跃列表、动作调用和属性面板回包，最后自动清理。