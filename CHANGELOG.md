## WinIslands 3.4.1（正式版）
### 更新内容

- 🧲 新增底部 Dock：固定应用 / 最近使用（最多 3 个）/ 运行中应用 + 应用、下载与回收站入口；悬停 `cos⁴` 波峰放大、启动弹跳、运行提示点、未读徽标
- 🖱️ Dock 交互：点击启动 / 激活 / 再次点击最小化，Shift+点击或中键新窗口，Alt+点击全部最小化；拖拽排序、拖出取消固定
- 🪟 Dock 右键窗口列表：恢复窗口、新建窗口、关闭当前窗口 / 退出应用（`SC_CLOSE`，不强杀）、显示 / 最小化全部；板面菜单可开关自动隐藏、最近应用、下载、回收站、徽标与隐藏任务栏
- 🚀 应用库窗口（搜索开始菜单应用、启动、固定）、下载文件夹入口、回收站清空
- 📐 常驻 Dock 时用底部 AppBar 预留工作区；全屏 / 演示模式自动隐藏；可选隐藏 Windows 任务栏（退出 / 关闭时恢复）
- 🧭 顶部菜单栏：当前应用名 + 原生菜单镜像（无原生菜单时回退通用菜单）、WinIslands 菜单的系统动作（锁屏 / 睡眠 / 重启 / 关机 / 设置等）、电量 / 网络 / 日期 / 时间
- 🕳️ 菜单栏中央为灵动岛预留实时缺口：实时跟随卡片真实宽高（收起变窄、展开变宽、隐藏后自动合拢），底板与液态玻璃在缺口处断开；`TopAppBarOverlap` 抵消顶部工作区收缩——灵动岛仍贴屏幕顶端
- 🪞 缺口形状按灵动岛**当前圆角半径**外扩 4 DIP 紧密贴合：顶部平直段切到菜单栏顶边、两侧顺着岛体圆肩收窄，不再是比岛大的方框（展开时圆角也随形变同步）
- 🫧 顶部菜单栏改为**全透明**（默认）：不画底板、描边与玻璃，只保留菜单文字与状态项；空白区域点击穿透。设置 → 菜单栏设置新增「全透明（不显示底板与玻璃）」，取消勾选可恢复半透明 / 纯色底板与液态玻璃
- 🖥️ 启用 Dock 后默认**常驻显示**（`DockAutoHide=false`），不再默认自动隐藏；旧配置升级时一次性迁移为显示（设置版本 11，之后手动开启自动隐藏会被尊重）
- ⚡ 菜单栏弹出与悬停切换提速：不再挂 `CompositionTarget.Rendering` 每帧回调，改用轻量计时器（缺口 33ms、悬停 20ms）并比较缓存的按钮屏幕矩形（去掉每帧 `InputHitTest`）；网络面板的 Wi‑Fi `netsh` 查询移到后台线程，不再阻塞界面
- 🖱️ 菜单栏右侧状态项全部可点击：后台应用、电池、网络、搜索、控制中心（Wi-Fi / 蓝牙 / 夜间模式 / 静音 / 音量）、日期与时钟日历面板
- 🍃 Dock 使用真实液态玻璃图层；菜单栏默认全透明，关闭「全透明」后启用液态玻璃（Menu 级材质、桌面捕获排除、关闭 / 低性能画像回退底板）
- ↔️ 悬停切换：某个顶层菜单 / 状态面板打开时，鼠标移到菜单栏上的另一个菜单或状态按钮会自动关闭当前并切换过去
- 🧲 Dock 设置新增「同步 Windows 任务栏固定顺序」：只读取真正固定到任务栏的项（不含仅因运行出现的窗口），按任务栏顺序重排 / 加入 Dock 固定项，无法解析的 Store 等应用会提示跳过
- 🔇 灵动岛收起态不再显示播放 / 下一首媒体按钮；展开态只保留主播放按钮，去掉左侧重复的暂停键
- 🗂️ 设置左侧导航分四组：灵动岛设置 / Dock 设置 / 菜单栏设置 / 插件管理
- 🖥️ Dock 默认尺寸对齐：图标 38、放大 1.55×、范围 141、间距 9
- 🚪 Dock 与顶部菜单栏**默认关闭**（可在 设置 → Dock 设置 / 菜单栏设置 中开启）；旧配置升级时一次性迁移为关闭（设置版本 12）
- 📏 Dock 启用且「保证应用窗口不被 Dock 覆盖」开启（默认）时，只为 Dock 胶囊**实际占用的高度**预留底部工作区（不再计入底边距与放大空间），释放其余空间；取消该开关后完全不预留（窗口可延伸到 Dock 后面）
- 🏷️ 鼠标悬停在 Dock 图标上时，在图标上方显示应用名称气泡（macOS Dock 风格），移开立即隐藏

### 校验

- `dotnet build` Debug 0 错误，`dotnet publish` Release 单文件（win-x64）构建成功
- Windows 测试 1184/1184 通过（含 21 个 Dock / 菜单栏测试）
- macOS `net7.0` 构建成功，Core 测试 356/356 通过

## WinIslands 3.4.1 (Stable)
### What's New

- 🧲 New bottom Dock: pinned apps / recent apps (up to 3) / running apps + Apps, Downloads and Recycle Bin entries; cosine-to-the-fourth hover magnification, launch bounce, running dot and unread badge
- 🖱️ Dock interactions: click to launch / activate / minimize, Shift+click or middle-click for a new window, Alt+click to minimize all; drag to reorder and drag out to unpin
- 🪟 Dock context window list: restore window, new window, close current window / quit app (`SC_CLOSE`, never force-killed), show / minimize all; plate menu toggles auto-hide, recents, downloads, recycle bin, badges and taskbar hiding
- 🚀 App library window (search Start Menu apps, launch, pin), Downloads folder entry and Recycle Bin emptying
- 📐 Bottom AppBar reserves the work area while the Dock is always visible; hides in fullscreen / presentation mode; optional Windows taskbar hiding (restored on exit / close)
- 🧭 Top menu bar: active app name + native menu mirroring (with a generic fallback menu), WinIslands system actions (lock / sleep / restart / shutdown / settings, …), battery / network / date / time
- 🕳️ A live notch is cut into the menu bar for the Dynamic Island: it follows the card's real width/height in real time (narrow when collapsed, wide when expanded, closes when hidden), breaking both the bar and its glass; `TopAppBarOverlap` cancels the top work-area shrink so the island stays pinned to the top of the screen
- 🪞 The notch now follows the island's **live corner radius** with a 4 DIP outer margin: its flat top is extended to the menu bar's top edge and both shoulders curve along the island's rounded corners instead of a boxy rectangle
- 🫧 The top menu bar is now **fully transparent** by default: no plate, border or glass, just the menu labels and status items; empty areas are click-through. A new "Fully transparent (no plate or glass)" switch in Menu Bar settings turns it off and restores the translucent / solid plate and liquid glass
- 🖥️ When enabled, the Dock is now **shown by default** (`DockAutoHide=false`) instead of auto-hiding; older configs are migrated once to the shown state (settings version 11, later manual auto-hide choices are respected)
- ⚡ Faster menu bar popups and hover switching: removed the per-frame `CompositionTarget.Rendering` callback in favor of lightweight timers (33 ms notch, 20 ms hover) and cached button screen rectangles (no per-frame `InputHitTest`); Wi‑Fi `netsh` queries for the Network panel now run on a background thread instead of blocking the UI
- 🖱️ All right-hand menu bar status items are clickable: background apps, battery, network, search, Control Center (Wi-Fi / Bluetooth / night mode / mute / volume), date and clock calendar panels
- 🍃 The Dock uses a real liquid glass layer; the menu bar is fully transparent by default and gets liquid glass when "Fully transparent" is turned off (Menu-grade material, desktop capture excluded, falls back to the plate when disabled or on reduced-effect profiles)
- ↔️ Hover switching: while a top-level menu or status panel is open, hovering another menu / status button on the bar closes the current one and opens the other
- 🧲 Dock settings now has "Sync Windows taskbar pin order": reads only apps actually pinned to the taskbar (not windows shown just because they are open), reorders / adds Dock pins in taskbar order, and reports pinned entries it cannot resolve
- 🔇 The collapsed island no longer shows Play / Next media buttons; the expanded island keeps only the main play/pause button (the duplicate pause button on the left is removed)
- 🗂️ Settings navigation now has four groups: Island Settings / Dock Settings / Menu Bar Settings / Plugins
- 🖥️ Dock defaults aligned: icon 38, magnification 1.55×, range 141, spacing 9
- 🚪 The Dock and the top menu bar are now **off by default** (enable them in Dock settings / Menu Bar settings); older configs are migrated once to off (settings version 12)
- 📏 When the Dock is enabled and "Keep app windows above the Dock" is on (default), only the **actual height of the Dock capsule** is reserved at the bottom (padding and magnification overflow no longer count), freeing the rest; turning the switch off reserves nothing (windows may extend behind the Dock)
- 🏷️ Hovering a Dock icon now shows its app name in a bubble above the icon (macOS Dock style), hidden as soon as the pointer leaves

### Verification

- `dotnet build`: Debug 0 errors, `dotnet publish` Release single-file (win-x64) built successfully
- Windows tests: 1184/1184 pass (including 21 Dock / menu bar tests)
- macOS `net7.0` build succeeded, Core tests 356/356 pass

## WinIslands 3.4.0（正式版）
### 更新内容

- 🌀 重做灵动岛展开 / 收起动效：宽、高、圆角与内容过渡由同一套阻尼弹簧驱动，中途反向也能按当前速度平滑接续
- 💧 内容交接按形变进度分批完成：胶囊内容先原位淡出，展开内容随后浮现，并带一段自然的过渡模糊
- 📐 收起更克制：宽 / 高回弹设了上限，圆角独立成弹簧，收尾精确回到最终尺寸
- 🪟 修复带推送 / 媒体时展开收尾把宿主窗口回退到最小高度、导致底部内容被裁切的问题

### 校验

- `dotnet build` Debug / Release 0 错误
- Windows 测试 1163/1163 通过（含新增 12 个动效测试）
- 展开→收起圆角逐帧诊断通过；5 轮展开 / 收起 + 快速打断 + 减少动态效果回归通过

## WinIslands 3.4.0 (Stable)
### What's New

- 🌀 Reworked the Dynamic Island expand / collapse motion: width, height, corner radius and content transitions now share one damped-spring system, and a mid-flight reversal continues smoothly from the current velocity
- 💧 Content now hands over in stages by morph progress: compact content fades in place first, expanded content follows with a brief, natural transition blur
- 📐 Calmer collapse: width / height overshoot is bounded, the corner radius has its own spring, and the card lands exactly on its final size
- 🪟 Fixed the host window shrinking back to its minimum height when an expanded card with a notification or media content settled, which clipped the bottom of the card

### Verification

- `dotnet build`: Debug / Release, 0 errors
- Windows tests: 1163/1163 pass (including 12 new motion tests)
- Collapse corner-radius frame diagnostics pass; 5 expand / collapse cycles, rapid interruption and Reduce Motion checks pass

## WinIslands 3.3.0（正式版）
### 更新内容

- 🎨 删除「主题预设」下拉：不再让用户面对 20 套参数，外观只保留模式选择
- 📦 包含 3.2.9 的全部内容：插件组件/页面声明、页面独立设置窗口、切页滑动动画、紧凑歌词配色、歌词并入媒体
- 🏷️ 主题选项只留下真正需要的文字：「跟随系统」「浅色模式」「深色模式」

## WinIslands 3.3.0 (Stable)
### What's New

- 🎨 Removed the theme-preset dropdown (20 parameterised presets)
- 🏷️ The theme dropdown now lists only System / Light mode / Dark mode
## WinIslands 3.2.9（正式版）
### 更新内容

- 🧩 插件体系扩展：manifest 支持 `components` / `pages` 声明，插件自己决定在灵动岛与展开页里有什么
- 🎛️ 「组件」页可直接开关插件组件、调整位置；「页面管理」可开关插件页面、排序并打开该插件的设置
- 🪟 每个页面卡片都有独立设置窗口（音乐、天气），与插件设置窗口同一套圆角与主题样式
- 🔌 插件设置改成声明式表单：分组、说明、文本框 / 多行 / 数字 / 开关 / 下拉；11 个官方插件全部带可用选项
- 🌀 展开态切页重写：滚轮、左右按钮、方向键统一为 340ms 指数缓出的横向滑动，不再跳位或改尺寸
- 🌗 紧凑态歌词按胶囊底色自动取色，浅色主题下不再出现黑字黑底；展开高度 190 → 215，底部组件不再被裁
- 📑 设置页「歌词」并入「媒体」，外观下拉全部改为可读文字，定时深色主题改用时间输入框
- 🧊 修复插件设置窗口四角白边、页面管理「设置…」点击无效、市场窗口崩溃

### 校验

- `dotnet build` / `dotnet publish` 0 错误
- Windows 测试 1151/1151 通过；插件市场守护测试 3/3 通过（11 个官方插件已重打包、索引哈希刷新）

## WinIslands 3.2.9 (Stable)
### What's New

- 🧩 Manifest `components` / `pages` declarations: plugins decide what they contribute to the island and its expanded pages
- 🎛️ Plugin components can be toggled and reordered in Components; plugin pages in Page Management with settings
- 🪟 Every page card has its own settings dialog (music, weather) with the same rounded, themed chrome
- 🔌 Declarative plugin settings (groups, hints, text / textarea / number / switch / select); all 11 official plugins ship real options
- 🌀 Page switching rewritten: wheel, arrows and arrow keys share one 340 ms exponential-ease horizontal slide
- 🌗 Compact lyrics pick contrast-aware colours; expanded height 190 → 215 so bottom components are not clipped
- 📑 Lyrics settings merged into Media, readable dropdown labels, scheduled dark mode uses time inputs
- 🧊 Fixed the plugin dialog's white corners, the dead page-management Settings button and the market window crash

### Verification

- Build and publish: 0 errors
- 1151/1151 Windows tests pass; the 3 marketplace guard tests pass with all 11 official plugins repacked
## WinIslands 3.2.8（正式版 / Stable）
### 更新内容

- 🧊 设置窗口、右键菜单的液态玻璃材质更新，失焦暂停渲染
- 🧩 插件设置界面：插件在 \plugin.json\ 里声明 \settings\，宿主渲染分组表单；11 个官方插件全部带设置
- 🎛️ 插件声明 \components\ / \pages\：组件页可开关与调位置，页面管理与展开页出现插件页面并可打开设置
- 🪟 页面管理每页独立设置窗口（音乐、天气），天气卡片带设置入口
- 🎞️ 展开态切页统一为横向滑动（滚轮 / 箭头 / 方向键），340ms 指数缓出非线性动画，不再跳动或改尺寸
- 🌗 紧凑态歌词按胶囊底色自动取色，浅色主题下不再黑字黑底；「歌词」设置并入「媒体」
- 🕒 定时深色主题的开始/结束改为小时输入框；外观下拉全部改为可读文字
- 🧹 修复页面管理设置无效、插件设置窗口白边、官方插件脚本中文乱码与哈希失配

### 校验

- \dotnet build src/WinIslands/WinIslands.csproj -c Release\ 0 错误
- Windows 测试 1151/1151 通过；插件市场守护测试 3/3 通过；11 个官方插件已重打包并刷新索引哈希
## WinIslands 3.2.8-beta11（测试版 / Beta）
### 更新内容

- 🎞️ 展开态左右切换按钮与方向键改为和滚轮同一套横向滑动动画（新旧页同画布平移 + 轻微淡入）
- 📈 滑动改用非线性缓动：340ms、ExponentialEase(Exponent 3.2) 先快后慢，比线性更顺
- 🌗 紧凑态歌词按胶囊底色自动取色：深底浅字、浅底深字；自定义颜色对比不足 4.5:1 时自动回退，不再出现黑字黑底

### 校验

- dotnet build src/WinIslands/WinIslands.csproj 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta11 (Beta)
### What's New

- 🎞️ The page arrows and arrow keys now use the same horizontal slide as the mouse wheel
- 📈 The slide uses a non-linear 340 ms exponential ease-out (Exponent 3.2)
- 🌗 Compact lyrics pick their colour from the capsule background (light text on dark, dark text on light) and fall back automatically when a custom colour is below 4.5:1

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass
## WinIslands 3.2.8-beta10（测试版 / Beta）
### 更新内容

- 🌗 修复紧凑态歌词看不清：胶囊永远是深色，歌词改为固定浅色（普通 70% 白、高亮纯白），浅色主题下不再变成黑字；自定义歌词颜色仍优先
- 📑 设置页「歌词」并入「媒体」：左侧导航少一项，媒体页底部新增「歌词」分区，原有全部歌词设置都在
- 🧭 导航项、页签与页标题三处数量重新对齐（12 项）

### 校验

- dotnet build src/WinIslands/WinIslands.csproj 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta10 (Beta)
### What's New

- 🌗 Fixed compact lyric legibility: the capsule is always dark, so lyrics now use fixed light colours (70% white for the base line, pure white for the highlight) instead of following the theme text colour; custom lyric colours still win
- 📑 The Lyrics settings tab is merged into Media: one less sidebar entry, with a Lyrics section at the bottom of the Media page
- 🧭 Sidebar items, tabs and page titles realigned (12 each)

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass
## WinIslands 3.2.8-beta9（测试版 / Beta）
### 更新内容

- 🌀 展开态滚轮切页改为横向滑动（320ms、CubicEase）：新旧页同画布平移 + 轻微淡入，不再整页闪一下
- 📐 展开参考高度 190 → 215，内容多的页面不再把底部组件裁掉
- 🏷️ 外观下拉全部改成可读文字：主题跟随系统/浅色/深色、位置居中/靠右、显示器、20 套主题预设、动画风格、波形风格都有中文（英文界面显示英文）
- 🕒 定时深色主题的开始/结束时间从滑块改成输入框（0–23 时，带「时」单位和提示）

### 校验

- dotnet build src/WinIslands/WinIslands.csproj 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta9 (Beta)
### What's New

- 🌀 Wheel page switching now slides horizontally (320 ms, CubicEase) with both pages moving on the same canvas plus a gentle fade
- 📐 Expanded reference height 190 → 215 so taller pages no longer clip the bottom components
- 🏷️ Appearance dropdowns show readable labels (system/light/dark, position, monitor, 20 presets, animation and wave styles) with Chinese and English variants
- 🕒 Scheduled dark-mode start/end hours are now text inputs (0–23 with a "时" suffix and hint) instead of sliders

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass
## WinIslands 3.2.8-beta8（测试版 / Beta）
### 更新内容

- 🪟 页面管理的「设置…」改为每页独立设置窗口：音乐、天气各自一个对话框（和插件设置窗口同一套样式），不再跳到「通用」页
- 🎨 天气设置窗口：城市列表、空气质量、逐小时、日出日落四项直接可改；音乐设置窗口：系统音量控制开关
- 🧊 修复插件设置窗口白边：分层窗口 + 24 圆角裁剪 + 主题底色，四角不再露出白色矩形
- 🧩 内置页面与插件页面依旧共用同一张页面管理列表，插件页的「设置…」仍打开该插件的设置

### 校验

- dotnet build src/WinIslands/WinIslands.csproj 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta8 (Beta)
### What's New

- 🪟 Page management "Settings…" now opens a dedicated dialog per page (music, weather), styled like the plugin settings dialog, instead of jumping to the General tab
- 🎨 Weather dialog: cities, air quality, hourly forecast and sunrise/sunset; music dialog: system volume control
- 🧊 Fixed the white edge around the plugin settings dialog: layered window, 24-radius clip and a themed surface
- 🧩 Built-in and plugin pages still share one page-management list; plugin pages keep opening their own settings

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass
## WinIslands 3.2.8-beta7（测试版 / Beta）
### 更新内容

- 🖱️ 重写展开态的滚轮切页：先切页并完成布局，再对整块页面做 80ms 淡出 + 140ms 淡入；不再移动窗口、不改卡片尺寸、不跑旧的横向过渡
- 🧊 去掉切页 0.6 秒后的窗口重测：这正是整岛跳位、尺寸突变、卡片晚一拍的根因
- ♿ 关闭系统动画（ClientAreaAnimation=False）时直接瞬时切页

### 校验

- dotnet build src/WinIslands/WinIslands.csproj 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta7 (Beta)
### What's New

- 🖱️ Rewritten wheel page switching in the expanded island: switch, finish layout, then an 80 ms fade-out and 140 ms fade-in; no window movement, no card resize, no legacy horizontal transition
- 🧊 Removed the 0.6 s post-switch window re-measure that caused the island to jump, resize and render cards late
- ♿ With system animations disabled, switching is instant

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass
## WinIslands 3.2.8-beta6（测试版 / Beta）
### 更新内容

- 🧩 组件列表不再有任何插件分区标题：插件组件与内置组件就是同一张连续列表
- 📑 页面管理同理：插件页面与音乐、天气在同一张列表里，不再有「插件页面」小标题
- 🖱️ 修复页面管理「设置…」点击无效：先切到控件所在页签并展开折叠面板，再滚动聚焦；音乐与天气都已验证路径

### 校验

- dotnet build src/WinIslands/WinIslands.csproj 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta6 (Beta)
### What's New

- 🧩 No more plugin section heading in the components list: plugin components are part of the same continuous list
- 📑 Same for page management: plugin pages sit next to music and weather without a separate heading
- 🖱️ Fixed page-management "Settings…" doing nothing: the owning tab is selected and collapsed expanders are opened before scrolling and focusing

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass
## WinIslands 3.2.8-beta5（测试版 / Beta）
### 更新内容

- 🧩 插件组件不再单独成区：并入「组件」同一张列表，行内可直接开关与上下移动
- 📑 插件页面同样并入「页面管理」列表，天气等内置卡片也在同一张列表里
- 🖱️ 修复页面管理「设置…」点了没反应：按控件名在窗口/逻辑树/逐个页签里查找后再跳转与聚焦
- 🪟 修复插件设置窗口外侧白边：改成与设置窗口一致的分层窗口（AllowsTransparency），圆角与毛玻璃贴合

### 校验

- dotnet build src/WinIslands/WinIslands.csproj 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta5 (Beta)
### What's New

- 🧩 Plugin components now live in the same list as built-in components instead of a separate block, with inline toggle and move up/down
- 📑 Plugin pages are merged into the page management list together with built-in cards such as weather
- 🖱️ Fixed page management "Settings…" doing nothing: the control is resolved through the window namescope, logical tree and per-tab realization before scrolling and focusing
- 🪟 Fixed the white edge around the plugin settings dialog by making it a layered window like the settings window

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass
# WinIslands 更新日志

本页保留最近一个版本的完整说明；历史版本按次要版本归档，见文末索引。

## WinIslands 3.2.8-beta4（测试版 / Beta）
### 更新内容

- 🧩 manifest 新增 `components` / `pages` 声明：插件自己决定在灵动岛上有什么、在展开页里有没有页面
- 🎛️ 「组件 → 插件组件」：开关 + 上移/下移，用户在设置里的选择优先于插件声明的默认值
- 📑 「页面管理 → 插件页面」：开关 + 上移/下移 + `设置…`；打开的页面会出现在展开态分页里，显示标题、组件与设置入口
- 🌤️ 「页面管理」加入天气卡片，右侧开关左边有 `设置…`，点击直接跳到天气设置并聚焦
- 📦 官方插件补声明与选项：11 个插件声明组件，系统状态 / AI 用量 / 电池声明页面；电池、网速、每日一言、系统信息、年度进度、Hello World 补上真实选项与设置

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误
- Windows 测试 1151/1151 通过；插件市场守护测试 3/3 通过（全部官方插件已重打包、索引哈希刷新）

## WinIslands 3.2.8-beta4 (Beta)
### What's New

- 🧩 Manifest `components` / `pages` declarations: a plugin now decides what it contributes to the island and whether it has an expanded page
- 🎛️ Components → Plugin components: toggle plus move up/down; the user's choice overrides the plugin's declared default
- 📑 Page management → Plugin pages: toggle, reorder and Settings; enabled pages appear in the expanded island with title, components and a settings entry
- 🌤️ Weather is now a card row in page management with Settings next to its switch, jumping straight to the weather options
- 📦 Official plugins declare surfaces and options: 11 declare components, system stats / AI usage / battery declare pages, and six plugins gained real options

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass; the 3 marketplace guard tests pass (all official plugins repacked and hashes refreshed)

## WinIslands 3.2.8-beta3（测试版 / Beta）
### 更新内容

- ⚙️ 插件设置界面：插件在 `plugin.json` 的 `settings` 里声明分组与字段（text / textarea / number / bool / select），宿主用原生控件渲染；旧版扁平 `config_schema` 仍然兼容
- 🧾 设置窗口重写：分组标题与说明、数字范围/步长提示、下拉框、多行输入，深浅主题都跟随设置窗口
- 🧩 「插件」页每个插件新增「设置…」按钮，直接打开该插件的设置（不再是管理窗口里的二级入口）
- 📦 官方插件补设置：倒计时、目录占用、多时区时钟、系统状态、AI Agent 用量都已带设置界面并重新上架

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误
- Windows 测试 1151/1151 通过；插件市场守护测试 3/3 通过（包与索引哈希已同步更新）

## WinIslands 3.2.8-beta3 (Beta)
### What's New

- ⚙️ Plugin settings UI: plugins declare groups and fields in `settings` (text / textarea / number / bool / select) and the host renders them with native controls; the legacy flat `config_schema` still works
- 🧾 Reworked settings dialog: group titles and descriptions, numeric range/step hints, select boxes and multiline inputs, following the settings window theme
- 🧩 Every plugin in the Plugins page now has a "Settings…" button that opens its own dialog
- 📦 Official plugins updated: countdown, folder size, world clock, system stats and AI Agent usage now ship settings and were re-published to the market

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass; the 3 marketplace guard tests pass (package and index hashes refreshed)

## WinIslands 3.2.8-beta2（测试版 / Beta）
### 更新内容

- 🐞 修复打开插件市场就崩溃：市场列表模板里的 `Run.Text` 默认双向绑定到只读属性，改成 `Mode=OneWay`
- 🧩 设置左侧导航只保留一个「插件」页：插件管理与插件市场合并进这一页，用「已安装 / 插件市场」分段切换，不再另开窗口
- 🛍️ 市场页重写：搜索过滤、加载/失败状态、评分与下载数、安装/更新按钮都放在页内；安装后立即刷新已安装列表
- ⚡ 设置窗口提速：液态玻璃在窗口失焦时暂停抓屏（画面停在最后一帧），静止帧率从 10fps 降到 5fps

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta2 (Beta)
### What's New

- 🐞 Fixed the crash when opening the plugin market: the market template bound `Run.Text` two-way to a read-only property; it is now `Mode=OneWay`
- 🧩 One "Plugins" page in settings: the manager and the market now live in the same page with an Installed / Market switch instead of separate windows
- 🛍️ Market page rewritten: search filter, loading and error states, rating and download counts, install/update buttons inline, and the installed list refreshes right after install
- ⚡ Faster settings window: liquid glass pauses while the window is inactive (keeping the last frame) and the idle rate drops from 10 to 5 fps

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass

## WinIslands 3.2.8-beta1（测试版 / Beta）
### 更新内容

- 🧩 设置左侧导航新增「插件管理」「插件市场」两个入口：点开即用，不用再进插件页找按钮；命令项会自动退回上一页
- 🛍️ 官方插件市场开始供包：索引与 11 个官方插件放在本仓库 `plugins/` 下，客户端从 raw 地址读取，不新开仓库
- 🤖 新增「AI Agent 用量」插件：汇总 DSH / Codex / Claude 今天的 token 与调用次数，可选显示 DeepSeek 余额（官方接口或 DSH 账本快照）
- 🧪 插件市场新增 3 个守护测试：索引条目、安装包、SHA-256 与 manifest 的 id/version 必须互相对得上

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误
- Windows 测试 1151/1151 通过

## WinIslands 3.2.8-beta1 (Beta)
### What's New

- 🧩 The settings sidebar gains "Plugin manager" and "Plugin market" entries; they open their windows directly and the highlight returns to the previous page
- 🛍️ The official marketplace now ships content: the index and 11 official plugins live in this repo under `plugins/`, served from the raw URL — no separate repository
- 🤖 New "AI Agent usage" plugin: today's tokens and calls for DSH / Codex / Claude, plus an optional DeepSeek balance (official API or the DSH ledger snapshot)
- 🧪 Three new guard tests keep the index, packages, SHA-256 hashes and manifest id/version in sync

### Verification

- Build: 0 errors
- 1151/1151 Windows tests pass

## WinIslands 3.2.7（正式版 / Stable）
### 更新内容

- 🪟 设置窗口接入液态玻璃：整窗背景换成折射桌面的一层玻璃，跟随同一套外观模式（关闭 / 通透 / 磨砂）
- 🧱 设置窗口材质单独压一档：透明度 ≤ 0.30、模糊 ≥ 0.85，再叠 25% 主题色，长段正文与 12px 次要文字都保持可读
- 🧯 分层窗口没有 DWM 圆角与阴影，内容层按 23 圆角自裁；拿不到排除权限或抓屏失败时整窗回到实色底板
- ♻️ 每次打开设置窗口都会新建玻璃图层，关闭时释放 GDI 缓冲，反复开关不再累积句柄
- 🖱️ 右键菜单的「液态玻璃」改成三项平铺（关闭 / 通透 / 磨砂）；原先的二级菜单因模板缺少 Popup 一直打不开

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误（2 个原有 WFO0003 提示）
- Windows 测试 1148/1148 通过（新增设置窗口材质与空闲帧率夹取用例）

## WinIslands 3.2.7 (Stable)
### What's New

- 🪟 Liquid glass on the settings window: the whole window now refracts the desktop behind it and follows the same appearance mode (off / clear / frosted)
- 🧱 A dedicated settings material: opacity ≤ 0.30, blur ≥ 0.85 plus a 25% theme veil, so long paragraphs and 12 px secondary text stay readable
- 🧯 Layered windows lose the DWM corner radius and shadow, so the content layer clips itself to 23; the window returns to its solid surface when capture is unavailable
- ♻️ Each settings window creates its own glass layer and releases the GDI buffers on close, so repeated opens no longer accumulate handles
- 🖱️ The context menu now lists the three glass modes flat (off / clear / frosted); the old submenu could never open because the template had no Popup

### Verification

- Build: 0 errors (2 pre-existing WFO0003 hints)
- 1148/1148 Windows tests pass (new cases for the settings material and idle frame interval clamps)

## WinIslands 3.2.6（正式版 / Stable）
### 更新内容

- 🧊 右键菜单接入液态玻璃：灵动岛与托盘的右键菜单和卡片共用同一套外观模式（关闭 / 通透 / 磨砂），打开时折射背后的桌面，关闭时立刻还原
- 🪟 菜单材质单独调校：透明度 ≤ 0.62、模糊 ≥ 0.70、染色跟随主题，再叠一层 30% 主题底色，任意壁纸下菜单文字都够对比度
- 🧯 完整回退：Win10 2004 以下、远程会话、抓屏失败时菜单自动回到原来的不透明外观，日志里写明原因
- 🎛️ 自定义参数同样作用于菜单，但会被夹到可读范围；灵动岛卡片不受影响
- 🌫️ 沿用 beta 通道：默认（通透）质感模糊 0.10，自定义参数旁保留「恢复默认参数」按钮

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误（2 个原有 WFO0003 提示）
- Windows 测试 1145/1145 通过（新增 12 个菜单玻璃用例：模板接线、材质夹取、控制器守卫、真实 Popup 冒烟）
- 真实 Popup 冒烟：菜单窗口成功排除出屏幕捕获，玻璃图层正常启用；关闭后窗口重新回到捕获

## WinIslands 3.2.6 (Stable)
### What's New

- 🧊 Liquid glass on context menus: the island and tray menus share the same appearance mode as the card (off / clear / frosted), refracting the desktop behind them and restoring the window the moment they close
- 🪟 Menu-specific material: opacity ≤ 0.62, blur ≥ 0.70, theme-tinted, plus a 30% theme veil so menu text stays readable over any wallpaper
- 🧯 Full fallback: below Windows 10 2004, in remote sessions, or on capture failure the menu returns to its opaque look, with the reason logged
- 🎛️ Custom parameters apply to the menu as well, clamped to a readable range; the island card is unaffected
- 🌫️ Carried over from the beta channel: default (clear) blur 0.10 and the "restore defaults" button

### Verification

- Build: 0 errors (2 pre-existing WFO0003 hints)
- 1145/1145 Windows tests pass (12 new menu-glass cases: template wiring, material clamping, controller guards, real popup smoke)
- Real popup smoke: the menu window is excluded from screen capture and the glass layer activates; the window returns to capture on close

## WinIslands 3.2.6-beta4（测试版 / Beta）
### 更新内容

- 🔄 自定义参数旁新增「恢复默认参数」按钮：把六项滑块重置为当前所选质感（通透 / 磨砂）的预设值
- 🌫️ 默认（通透）质感的模糊从 0.50 下调到 **0.10**：背景更清晰，折射与色散看得更直接

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误（2 个原有 WFO0003 提示）
- Windows 测试 1133/1133 通过
- 发布包冒烟：单文件自包含产物启动正常，设置窗口渲染无 XAML/绑定报错

## WinIslands 3.2.6-beta4 (Beta)
### What's New

- 🔄 Added a "restore defaults" button next to the custom parameters; it resets the six sliders to the selected preset (clear / frosted)
- 🌫️ Default (clear) blur lowered from 0.50 to **0.10**: the backdrop stays sharper, so refraction and dispersion read more directly

### Verification

- Build: 0 errors (2 pre-existing WFO0003 hints); 1133/1133 Windows tests pass
- Published single-file build starts cleanly; the settings window renders without XAML or binding errors

## WinIslands 3.2.6-beta3（测试版 / Beta）
### 更新内容

- ⚙️ 液态玻璃的外观模式改为三选一（关闭 / 通透 / 磨砂），不再有「自定义」这一档；右键菜单同步
- 🎛️ 新增「自定义参数」：设置 → 外观 → 液态玻璃里勾选后，用滑块调透明度 / 模糊 / 折射 / 边沿 / 色散 / 高光，数值覆盖所选质感的预设；不勾时完全跟随预设
- 💧 默认（通透）质感更通透：透明度 0.95 → **0.97**，背景更透、染色更淡
- 🗂️ `settings.json` 新增 `LiquidGlassUseCustomParameters`；旧配置里的 `LiquidGlassMode: Custom` 自动回落到通透

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj` 0 错误、0 警告
- Windows 测试 1133/1133 通过
- 隔离实例冒烟（`--settings`，模式 `Frosted` + 自定义参数开启）：设置窗口正常渲染，日志无液态玻璃/XAML/绑定报错
- 发布包冒烟：单文件自包含产物启动正常，版本资源为 `3.2.6.0 / 3.2.6-beta3`

## WinIslands 3.2.6-beta3 (Beta)
### What's New

- ⚙️ The liquid-glass material is now a three-way choice (off / clear / frosted); the separate "custom" mode is gone, and the island's right-click menu matches
- 🎛️ New "custom parameters": tick it under Settings → Appearance → Liquid Glass and tune transparency / blur / refraction / edge / dispersion / highlight with sliders; the values override the selected preset, unticked means pure preset
- 💧 The default (clear) material is more transparent: 0.95 → **0.97**
- 🗂️ `settings.json` gains `LiquidGlassUseCustomParameters`; a legacy `LiquidGlassMode: Custom` falls back to clear

### Verification

- Build: 0 errors, 0 warnings; 1133/1133 Windows tests pass
- Isolated-instance smoke with `Frosted` mode and custom parameters enabled: settings window renders, no liquid-glass/XAML/binding errors
- Published single-file build starts cleanly; version resources are `3.2.6.0 / 3.2.6-beta3`

## WinIslands 3.2.6-beta2（测试版 / Beta）
### 更新内容

- 🫧 灵动岛卡片新增**液态玻璃**背景：实时抓取卡片背后的桌面做折射，边沿带色散、高光与柔光，材质与逐像素数学移植自 [Atrium Desktop](https://github.com/wynter-yaxley/atrium-desktop)（MIT）
- ⚙️ 设置 → 外观页新增「液态玻璃」四选一：**关闭（原有效果）/ 通透 / 磨砂 / 自定义**，保存后灵动岛立即生效
- 🖱️ 右键灵动岛的「液态玻璃」子菜单提供同样的四项，勾选状态与设置页实时一致
- 🎛️ 逐项参数在 `settings.json` 的 `LiquidGlass*` 字段（折射 30、边沿 24、色散 0.30、高光 0.80…），预设为 `Custom` 时按数值生效
- 🛟 抓屏失败、窗口无法排除出屏幕捕获、或合成异常时自动回退为原来的黑胶囊，不出现半透明残影
- 🌐 官网同步换上液态玻璃：导航条、下载卡片、胶囊标签与按钮使用半透明染色 + 背景模糊提饱和 + 上缘高光/下缘反光；不支持 `backdrop-filter`、要求减少透明度或高对比度模式时自动退回实色（早期版本叠过 `backdrop-filter: url(#svgfilter)` 做位移，在部分 Chromium/GPU 组合上会导致整层不显示且吞掉点击，已移除，改成与 Safari/Firefox 一致的模糊+高光方案）
- 📄 说明见 `docs/LIQUID_GLASS.md`，第三方声明已登记在 `THIRD_PARTY.md`

### 校验

- `dotnet build src/WinIslands/WinIslands.csproj`（.NET 10.0.404）0 错误
- Windows 测试 1133/1133 通过（新增 29 个液态玻璃用例 + 7 个四选一绑定用例）
- 真实 WPF 窗口冒烟：图层持续出帧、`HasFailed = false`，稳态 CPU 约 6%（420×96 @20fps）
- `WDA_EXCLUDEFROMCAPTURE` 实测：抓到的窗口区域是窗口背后的桌面，不是窗口本身
- 隔离实例冒烟（`--settings` + 独立数据目录，模式 `Frosted`）：设置窗口正常打开并渲染（790×720），日志无液态玻璃/XAML 报错
- 官网冒烟（无头 Chrome + CDP）：导航/卡片/标签的 `backdrop-filter` 生效且背景为半透明；关掉 glass.css 后截图字节数变化（160874 → 167586），说明材质确实参与渲染；浅色/深色、privacy/agreement 两页均无控制台错误

## WinIslands 3.2.6-beta2 (Beta)
### What's New

- 🫧 The island card can now use a **liquid glass** backdrop: it captures the desktop right behind the card and refracts it, with dispersion, a rim highlight and an inner glow. Material and per-pixel maths ported from [Atrium Desktop](https://github.com/wynter-yaxley/atrium-desktop) (MIT)
- ⚙️ Settings → Appearance now has a four-way "液态玻璃" choice: **off (previous look) / clear / frosted / custom**; saving applies it immediately
- 🖱️ The island's right-click "液态玻璃" submenu offers the same four options, and its check state stays in sync with the settings page
- 🎛️ Per-field values live in the `LiquidGlass*` fields of `settings.json` (refraction 30, edge 24, dispersion 0.30, highlight 0.80…); they apply when the preset is `Custom`
- 🛟 Falls back to the original opaque capsule when capture fails, when the window cannot be excluded from screen capture, or when the compositor errors
- 🌐 The website uses the same material: the nav bar, download cards, chips and buttons get translucent tint + blurred, saturated backdrop + a lit top rim and a dim bottom rim. Falls back to solid surfaces without `backdrop-filter`, under reduced transparency, or in high-contrast modes. (An earlier build layered `backdrop-filter: url(#svgfilter)` for edge displacement; on some Chromium/GPU combinations that blanked the whole layer and swallowed clicks, so it was removed in favour of the same blur + rim approach Safari/Firefox get.)
- 📄 See `docs/LIQUID_GLASS.md`; attribution recorded in `THIRD_PARTY.md`

### Verification

- `dotnet build src/WinIslands/WinIslands.csproj` (.NET 10.0.404): 0 errors
- 1133/1133 Windows tests pass (29 liquid glass cases + 7 four-way binding cases)
- Real WPF window smoke run: continuous frames, `HasFailed = false`, steady-state CPU ≈ 6% (420×96 @20fps)
- `WDA_EXCLUDEFROMCAPTURE` measured: the captured window area shows the desktop behind it, not the window
- Isolated-instance smoke (`--settings`, separate data dir, mode `Frosted`): settings window opened and rendered (790×720), no liquid-glass or XAML errors in the log
- Website smoke (headless Chrome over CDP): `backdrop-filter` active and backgrounds translucent on nav/card/chip; disabling glass.css changes the screenshot size (160874 → 167586), so the material really renders; light/dark plus privacy/agreement pages show no console errors

## WinIslands 3.2.5（正式版 / Stable）
### 更新内容

- 🧊 设置窗口去掉液态玻璃与亚克力模糊，改为不透明纯色底板：深色 `#1C1C1E`、浅色 `#F2F2F7`，切换主题时即时同步
- 🪟 保留 24 DIP 圆角、1 px 内描边与拖动/缩放行为；其余工具窗口的毛玻璃外观保持不变
- 🧩 设置「插件」页移除「创建示例插件」按钮，保留插件市场、插件目录、开发指南与重新扫描入口

### 校验

- Release 编译 0 错误
- Windows 测试 1097/1097 通过
- 独立实例冒烟：设置窗口为纯色不透明，插件页不再显示「创建示例插件」按钮

## WinIslands 3.2.5 (Stable)
### What's New

- 🧊 The settings window no longer uses liquid glass or acrylic blur; it is now an opaque solid surface (`#1C1C1E` in dark mode, `#F2F2F7` in light mode) that follows theme switches immediately
- 🪟 The 24 DIP corner radius, 1 px inner stroke, dragging and resizing stay unchanged; other tool windows keep their frosted backdrop
- 🧩 The settings Plugins page no longer shows the "Create sample plugin" button; plugin market, folder, development guide and rescan entries remain

### Verification

- Release build completed with 0 errors
- 1097/1097 Windows tests passed
- Isolated smoke run: solid opaque settings window, no sample-plugin button on the Plugins page

## WinIslands 3.2.4（正式版 / Stable）
### 更新内容

- 🎨 Windows、macOS 与手机遥控页统一采用 Apple HIG 的语义色与层级：浅色分组底、白色或深灰卡片、系统蓝强调色
- 🪟 设置、引导、歌词、插件市场、主题市场、日志与媒体源检查窗口按同一套规则重做，去掉装饰性渐变和多余描边
- 📱 手机遥控页补齐 44 px 触控区、可见的表单标签、键盘焦点样式与“减少动态效果”支持
- 🏷️ 官网、favicon、Windows、macOS 与手机页统一为“白点 + 四根波形条”的品牌标记
- 🌗 浅色与深色主题分别检查对比度；`#007AFF` 只作为新安装的默认强调色，已有皮肤、强调色、主题和功能开关保持不变

### 校验

- Release 编译 0 错误
- Windows 测试 1097/1097 通过
- XAML/AXAML、网站脚本、站内链接与 `git diff --check` 通过

## WinIslands 3.2.4 (Stable)
### What's New

- 🎨 Windows, macOS and the phone remote now share one Apple HIG visual system: grouped light backgrounds, white or dark grey cards and the system blue accent
- 🪟 Settings, onboarding, lyrics, plugin market, theme market, log viewer and media source check windows were rebuilt on the same rules, without decorative gradients or extra outlines
- 📱 The phone remote now has 44 px touch targets, visible form labels, keyboard focus styles and reduced-motion support
- 🏷️ The website, favicon, Windows, macOS and phone pages use the same "white dot + four waveform bars" mark
- 🌗 Light and dark themes were checked for contrast; `#007AFF` is only the default accent for new installs, and existing skins, accent colours, themes and feature switches are left untouched

### Verification

- Release build completed with 0 errors
- 1097/1097 Windows tests passed
- XAML/AXAML parsing, website scripts, site links and `git diff --check` passed
## WinIslands 3.2.3（正式版 / Stable）
### 更新内容

- 🪟 工具窗口重新设计为系统原生毛玻璃：模糊交给 Windows 合成器（Windows 11 亚克力 / Windows 10 模糊-behind），移除屏幕采集、折射着色器与壁纸纹理，界面更通透、资源占用更低
- 🚀 去掉液态玻璃后，窗口打开、拖动、滚动的合成开销明显下降，动画继续按 120 FPS 目标调度
- 🖼️ 首次打开设置、插件等工具窗口不再闪出 Windows 默认壁纸：窗口显示前先铺不透明中性保护色，确认模糊生效后才切换，任何情况下都不回退到系统壁纸
- 🎨 保留 24 DIP 圆角、顶部柔光与 1px 内描边；浅色与深色主题分别使用对应的主题底色
- 🧊 灵动岛保持纯黑外观，不受工具窗口材质变化影响
- ⚡ 硬件加速（WPF Tier 1/2/3）下展开、收起、通知、页面切换与歌词滚动仍以 120 FPS 为目标；软件渲染、低功耗模式保持 60 FPS，电池省电与远程桌面为 30 FPS

### 校验

- Release 编译 0 错误
- 排除本机端口占用的 IslandLanAuthTests 后，Windows 1088/1088 测试通过
- 独立实例冒烟：设置窗口亚克力生效，首帧不含壁纸纹理

## WinIslands 3.2.3 (Stable)
### What's New

- 🪟 Tool windows are redesigned around native system blur: the blur is handed to the Windows compositor (Windows 11 acrylic / Windows 10 blur-behind), and screen capture, refraction shaders and wallpaper textures are removed, so the UI looks cleaner and uses fewer resources
- 🚀 With the layered glass removed, opening, dragging and scrolling windows costs far less compositing work, while animations keep their 120 FPS target
- 🖼️ Settings, plugin and other tool windows no longer flash the Windows desktop wallpaper on first open: an opaque neutral guard colour is painted before the window appears and only swapped once blur is confirmed, with no fallback to the system wallpaper in any case
- 🎨 A 24 DIP corner radius, a soft top highlight and a 1 px inner stroke are kept; light and dark themes use their own base colours
- 🧊 The island itself stays pure black and is unaffected by the tool-window material change
- ⚡ With hardware acceleration (WPF Tier 1/2/3), expand, collapse, notifications, page switching and lyric scrolling still target 120 FPS; software rendering and low-power mode stay at 60 FPS, battery saver and Remote Desktop at 30 FPS

### Verification

- Release build completed with 0 errors
- 1088/1088 Windows tests passed after excluding IslandLanAuthTests, which need the local port
- Isolated smoke test: acrylic active on the settings window, first frame contains no wallpaper texture


## WinIslands 3.2.3 Beta 13（测试版 / Beta）
### 更新内容

- 🎨 玻璃观感回到用户认可的 Beta 9 版本：恢复该版本的折射强度、边缘唇线、体内磨砂与高光层次，工具窗口重新通透、有厚度
- 🪟 修复首次打开设置 / 插件等工具窗口时闪出 Windows 默认壁纸：窗口显示前先铺不透明中性保护底色，首帧同步抓取真实桌面，抓屏不可用时也不会回退系统壁纸
- ⚡ 动画目标帧率提升至 120 FPS：硬件加速（WPF Tier 1/2/3）下展开、收起、通知、页面切换与涟漪统一按 120 FPS 调度；软件渲染保持 60 FPS
- 🎵 歌词滚动与逐词卡拉 OK 改为渲染帧驱动，跟随显示器刷新率（上限 120 FPS），滚动和高亮扫过更顺滑，低功耗模式仍限制 60 FPS
- 🚀 玻璃合成间隔收紧到 8.33 ms，配合首帧预热与纹理预算，减少掉帧和卡顿
- 🔋 安装后默认关闭低功耗限制，旧配置升级时自动解除，避免高刷屏被限制在低帧率

### 校验

- Release 编译 0 错误
- 排除本机端口占用的 IslandLanAuthTests 后，Windows 1088/1088 测试通过
- 离线玻璃渲染对比 Beta 9：平均像素差 0.450，差异大于 4 的像素仅 0.78%，观感一致
- 首帧自检：同步抓屏成功时首帧即含真实桌面；抓屏不可用时使用中性底色，无壁纸闪出

## WinIslands 3.2.3 Beta 12（测试版 / Beta）
### 更新内容

- 💧 重新设计液态玻璃：按圆角法线模型重写像素着色器，边缘沿圆角方向弯曲背景，肩部折射更自然
- 🔍 玻璃体改为全分辨率盒式磨砂，只保留大致色块与明暗层次，不再出现像素块或稀疏采样重影
- 🌈 色散只出现在真正发生折射的边缘肩部，中心保持干净
- ✨ 重做抛光唇线与方向高光，暗部加入厚度阴影，玻璃更有体积感
- ⚡ 磨砂改用滑动窗口，半径增大不再增加 CPU 成本；GPU 仍为 ps_3_0 硬件路径，保持 WPF Tier 2
- 🧹 移除旧的重度 CPU 模糊与多重高光叠加，降低每帧合成压力

### 校验

- Release 编译 0 错误
- 排除本机端口占用的 IslandLanAuthTests 后，Windows 1087/1087 测试通过
- 离线 GPU 探针（OpenGL 3.3 硬件）验证：圆角边缘折射、体内磨砂、无窗外光晕

## WinIslands 3.2.3 Beta 11（测试版 / Beta）
### 更新内容

- 🌟 修复工具窗口外圈的光晕：关闭 DWM 自带的 1px 边框与 8 DIP 圆角弧线，只保留 24 DIP 自定义圆角，消除双重轮廓造成的白圈
- ✨ 调低玻璃边缘肩部高光与边缘溢色，窗口边缘不再泛出彩色亮边
- ⚡ 像素着色器精简为 5 次纹理采样（原约 9 次），删除溢色、色散与多重高光叠加，GPU 单帧开销明显下降
- 🚀 抓屏刷新间隔放宽至约 9Hz，模糊由 3 轮减为 2 轮，实时纹理预算由 160 万像素降至 70 万像素，背景跟随更省资源
- 🧠 修复玻璃层重复绘制与重复着色器常量上传，同一帧只绘制一次带色玻璃，减少 WPF 合成压力
- 🖥 保持硬件加速：WPF Tier 2、ps_3_0 着色器直通 GPU，窗口仍为非分层硬件合成路径

### 校验

- Release 编译 0 错误
- 排除本机端口占用的 IslandLanAuthTests 后，Windows 1086/1086 测试通过
- 离线玻璃渲染自检：GPU 着色器可用，外圈无白边或彩色光晕

## WinIslands 3.2.3 Beta 10（测试版 / Beta）
### 更新内容

- 🪟 窗口圆角整体加强到 24 DIP，并修正原生窗口区域计算，设置、插件、主题市场等工具窗口的圆角更明显、更稳定
- 🌫 加强毛玻璃背景模糊：只保留大致色块与明暗层次，背景细节不再清晰可辨，文字对比度同步调整
- ⚡ 工具窗口改为普通非分层窗口并显式使用硬件渲染模式，减少整窗逐帧上传，拖动与滚动更流畅
- 🖼 修复打开设置窗口时闪出 Windows 默认壁纸的问题：首帧采集未就绪时改用系统亚克力与中性底色，不再回退系统壁纸

### 校验

- Release 编译 0 错误
- 排除本机端口占用的 IslandLanAuthTests 后，Windows 1086/1086 测试通过
- 离线玻璃渲染自检：模糊后仅保留色块与明暗，圆角清晰

## WinIslands 3.2.3 Beta 9（测试版 / Beta）
### 更新内容

- 🗑 移除 Ctrl+Space 快速启动器/搜索框，不再注册该全局热键
- 🧹 删除启动器相关的计算、单位换算、窗口切换与剪贴板入口，以及设置页残留选项
- 🍎 macOS 端同步删除对应窗口、托盘入口与设置项，保持两端功能一致
- 📄 更新 README 与功能对照文档，不再宣传已删除的启动器功能

### 校验

- Windows / macOS Debug 编译均为 0 错误
- 排除本机端口占用的 `IslandLanAuthTests` 后，Windows 1086/1086、macOS 347/347 测试通过

## WinIslands 3.2.3 Beta 6（测试版 / Beta）
### 更新内容

- ⚡ 液态玻璃改为 GPU 着色器渲染：模糊、圆角折射、边缘色散、着色与边光合并为一次像素着色器处理，不再用 CPU 逐像素运算
- 🚀 工具窗口拖动、缩放以及背景变化时，玻璃跟随更及时，采样刷新由约 10Hz 提升至约 18Hz
- 🧠 CPU 端只保留桌面画面的轻量裁剪与拷贝；显卡不可用或系统处于软件渲染时自动回退到原有 CPU 管线
- 🎛 玻璃观感保持不变：中心通透、边缘聚拢窗外景物，边光、色散与圆角参数沿用上一版
- ⚫ 灵动岛收起态、展开态、歌词悬浮窗与全屏封面保持纯黑样式

### 校验

- Debug / Release 编译均为 0 错误
- 着色器源码单独放在 `UI/Shaders/LiquidGlass.fx`，由 `build/compile-shader.ps1` 生成 `LiquidGlass.ps`（ps_3_0，3032 字节），已核对一致

## WinIslands 3.2.3 Beta 6 (Beta)
### What's New

- ⚡ Liquid glass now renders through a GPU pixel shader: blur, rounded refraction, edge dispersion, tinting and the lit rim are combined into a single shader pass instead of per-pixel CPU loops
- 🚀 Glass follows window drags, resizes and backdrop changes far more smoothly; sampling refresh moves from about 10 Hz to about 18 Hz
- 🧠 The CPU only performs a light desktop crop and copy; machines without a usable GPU or running in software rendering automatically fall back to the previous CPU pipeline
- 🎛 The look is unchanged: a clear centre, the scene gathered at the rim, with the same edge light, dispersion and corner parameters
- ⚫ The island (compact and expanded), lyrics overlay and full-screen cover keep their pure-black styling

### Checks

- Debug / Release builds finish with 0 errors
- Shader source now lives in `UI/Shaders/LiquidGlass.fx` and is compiled to `LiquidGlass.ps` by `build/compile-shader.ps1` (ps_3_0, 3032 bytes); both were verified in sync

## WinIslands 3.2.3 Beta 5（测试版 / Beta）
### 更新内容

- 🧊 工具窗口玻璃重新设计：恢复对桌面与壁纸的实时采样，玻璃不再是一层平灰色底
- 🔭 圆角位置按距离场弯曲背景，窗外景物在边缘处被聚拢进来，形成真实的厚玻璃弯折
- 💡 去掉外层阴影留白，窗口轮廓与系统圆角对齐，四个角不再出现方形缝隙
- 🪟 统一所有弹窗与工具窗口的玻璃圆角为 10px，标题栏与内容区合成同一张玻璃
- ⚡ 提高实时采样刷新频率并放大采样尺寸，拖动窗口时玻璃跟随更及时
- 🧩 Windows 10 没有原生圆角时，用窗口区域裁剪同样保持圆角外形
- ⚫ 灵动岛收起态、展开态、歌词悬浮窗与全屏封面继续保持纯黑样式

### 校验

- Debug / Release 编译均为 0 错误

## WinIslands 3.2.3 Beta 5 (Beta)
### What's New

- 🧊 Redesigned glass for tool windows: live desktop/wallpaper sampling is restored, so the surface is no longer a flat grey sheet
- 🔭 The rounded shoulder bends the backdrop by distance field, pulling the scene outside the window into the rim for a real thick-glass bend
- 💡 Removed the outer shadow margin so the window silhouette matches the system rounded corners without square gaps
- 🪟 Unified the glass corner radius to 10px across popups and tool windows, with title bar and content reading as one sheet
- ⚡ Faster live sampling refresh and a larger sample area, so the glass follows window drags without lag
- 🧩 On Windows 10, a window region clip reproduces the rounded silhouette
- ⚫ The island (compact and expanded), lyrics overlay and full-screen cover keep their pure-black styling

### Checks

- Debug / Release builds finish with 0 errors
## WinIslands 3.2.3 Beta 4（测试版 / Beta）
### 更新内容

- 🧊 设置页、插件页等窗口的玻璃材质重做：按真实厚玻璃的光学模型实现，中心保持清晰通透，只有边缘参与弯折
- 🔭 边缘折射改为向轮廓外取样，圆角斜面会把窗外的壁纸聚拢进玻璃边缘，形成连续弯折，而不是模糊色块
- 💡 重新标定边光：只保留受光侧一条细亮边与背光侧的微弱反光，去掉覆盖整面的白色高光，不再发蓝、发灰
- 🪟 降低主体着色与饱和度，并加入轻微可读性压暗：壁纸的纹理与颜色能直接透出来，长段文字仍然清楚
- 🧩 统一各弹窗、工具窗口的玻璃圆角与强度，标题栏和内容区连成同一张玻璃
- ⚡ 修正折射采样边距：中间纹理从约 2740×2740 降到约 990×990，设置窗口打开和拖动不再长时间卡顿
- ⚫ 灵动岛收起态、展开态与歌词悬浮窗保持原有纯黑样式，不参与玻璃效果

### 校验

- Debug / Release 编译均为 0 错误
- 真实系统壁纸 + 彩色条纹测试：中心通透，边缘能看到条纹弯折与轻微色散，圆角轮廓完整
- 使用独立测试实例实测设置窗口的打开与截图，未影响正在运行的正式版

## WinIslands 3.2.3 Beta 4 (Beta)
### What's New

- 🧊 Retuned the glass on the settings, plugin and tool windows with a real thick-glass optical model: the centre stays clear and only the rim bends the backdrop
- 🔭 The rim now samples outward past the outline, so the rounded shoulder gathers the wallpaper from beyond the window into a continuous bend instead of a soft colour block
- 💡 Recalibrated the edge light: a single fine lit rim on the source side plus a faint counter-catch on the shaded side, with the full-surface white wash removed
- 🪟 Lower body tint and saturation with a light readability shade: the wallpaper texture and colour show straight through while long text stays legible
- 🧩 Unified corner radius and strength across popups and tool windows so the title bar and content read as one sheet of glass
- ⚡ Fixed the refraction sampling margin: the intermediate texture drops from about 2740×2740 to about 990×990, so the settings window no longer stalls while opening or being dragged
- ⚫ The island in both compact and expanded states and the lyrics overlay keep their original pure-black styling

### Checks

- Debug / Release builds finish with 0 errors
- Tested against the real wallpaper and a colour-stripe pattern: clear centre, visible stripe bending and slight dispersion at the rim, intact rounded outline
- Opened and captured the settings window in an isolated test instance without touching the running stable build

## WinIslands 3.2.3 Beta 3（测试版 / Beta）
### 更新内容

- 🧊 液态玻璃材质按真实厚玻璃镜片重建：面板中心保持通透，只在圆角斜面区域产生折射，壁纸的图案、颜色与明暗可以直接透出
- 🔍 背景模糊由 10px 降到 4px，玻璃内部使用统一焦点，不再出现“中心糊、边缘锐”的割裂感
- 🔭 边缘沿圆角法线向外取样，把玻璃外侧的壁纸聚拢进斜面，形成可见的厚玻璃透镜感，并带少量红蓝分色的棱镜边缘
- 💡 圆角高光按左上方向光重新计算：朝向光源的边缘更亮，背光侧保留柔和反光，配合 1px 内描边形成清晰的玻璃轮廓
- 🎨 大幅减淡玻璃上方的黑色渐变遮罩、顶部白纱与斜向光带，避免盖住折射；深色与浅色主题的可读性改由材质内部按亮度逐像素处理
- 🪞 修复玻璃纹理的写入坐标错位：此前折射结果没有写进圆角裁切区域，导致面板发黑、只剩一条错位条纹
- 🪟 修复动画期间的纹理复用：尺寸相近但位置不同的窗口不会再互相借用壁纸切片，只有尺寸与位置都接近时才复用缓存
- ♿ 关闭 Windows「透明效果」或开启高对比度时，玻璃自动降级为不透明主题面板，并实时响应设置变化
- ⚫ 灵动岛紧凑态与展开态保持纯黑外观，歌词悬浮窗与全屏封面保持原有深色样式

### 校验

- Debug / Release 编译 0 错误；单元测试 1121/1124 通过，3 个失败为既有 HttpListener 环境限制用例
- 使用真实系统壁纸与合成网格壁纸离线渲染：中心纹理清晰，边缘线条向外弯折聚拢，圆角高光集中在左上方

## WinIslands 3.2.3 Beta 3 (Beta)
### What's New

- 🧊 The liquid-glass material is rebuilt as a thick glass lens: the pane stays clear through the middle and only the rounded bevel refracts, so the wallpaper's pattern, colour and brightness show straight through
- 🔍 Backdrop blur drops from 10px to 4px, and the whole pane keeps one focus instead of a soft centre with a sharpened rim
- 🔭 The rim samples outwards along the rounded normal, gathering the wallpaper beyond the edge into the bevel for a visible thick-glass lens with a faint red/blue prism fringe
- 💡 Rounded rim lighting is recomputed from an upper-left light: edges facing the light are brighter, the far side keeps a soft catch, and a 1px inner stroke completes the outline
- 🎨 The dark legibility scrim, top sheen and diagonal sweep are much lighter so they no longer cover the refraction; readability is handled per pixel inside the material for dark and light themes
- 🪞 Fixed a texture write offset: the refraction used to miss the rounded crop, leaving most of the pane dark with a single misplaced streak
- 🪟 Fixed texture reuse during animation: nearby windows of similar size no longer borrow each other's wallpaper slice; a cached frame is only reused when size and position both match closely
- ♿ Turning Windows transparency effects off or enabling high contrast still swaps the material for an opaque theme panel, live
- ⚫ The compact and expanded island stay solid black; the lyric overlay and full-screen cover keep their dark styling

### Verification

- Debug / Release builds completed with 0 errors; 1121/1124 tests pass, with the 3 failures being pre-existing cases limited by the local HttpListener environment
- Rendered offline over the real system wallpaper and a synthetic grid: the middle stays sharp, edge lines bend outwards into the rim, and the corner highlight sits in the upper left

## WinIslands 3.2.2（正式版 / Stable）
### 更新内容

- 🗂️ 设置结构重排：取消独立的“事件”页，原有选项按用途归入更合适的页面，左侧导航更短、更直观
- 🌙 新增“勿扰”页：手动勿扰、定时勿扰、当前状态、一键切换、起止时间与白名单集中在一页，打开即可完整看到
- 🔔 通知页扩展：蓝牙与设备连接、来电与消息检测、断网与磁盘提醒、日历与 RSS 订阅、邮件提醒统一收进“通知”页的可折叠分组
- 🔊 音量临时提示并入“通用”页，与低电量、充电、键盘提示等瞬时提示集中在一起
- 🎵 “Cider”并入“歌词”页：启用开关、端口与 API Token 集中在歌词来源下方，不再单独占用一个导航页
- 🖼️ “媒体信息展示”并入“媒体”页：展示开关、展开页分区、卡片样式与说明文字跟媒体来源放在一起
- 🧭 “关于”移到设置导航最后，导航项由 15 项精简为 13 项，顺序与右侧页面完全一致
- 🔍 修复设置搜索框：输入框为空且获得焦点时不再显示“搜索设置…”占位文字，光标不再与提示文字重叠
- 🔎 搜索别名同步更新：在媒体页可搜到“媒体信息展示/封面/进度条/控制按钮”，在歌词页可搜到“Cider/Token/端口/API”
- 🌐 新增页面与分组名称已同步简中、英文、繁中、日文、韩文，所有开关、绑定与后端行为保持不变

### 校验

- Release 编译 0 错误；Windows 1121/1124 通过（3 项局域网鉴权用例因测试宿主不支持 HttpListener 无法运行）；本地化用例 9/9 通过；设置窗口冒烟测试通过（13 个页签与 13 个导航项一一对应、Cider 控件位于歌词页、媒体信息控件位于媒体页、关于为最后一项、逐页切换无异常）

## WinIslands 3.2.2 (Stable)
### What's New

- 🗂️ Settings reorganized: the standalone Events page is gone and its options now live on the pages they belong to, so the left navigation is shorter and clearer
- 🌙 New Do Not Disturb page: manual DND, scheduled DND, live status, one-click toggle, start/end hours and the allowlist are all on one screen
- 🔔 Notifications page expanded: Bluetooth and device connections, call/message detection, network and disk alerts, calendar/RSS subscriptions and mail alerts are grouped as collapsible cards
- 🔊 Volume overlay settings moved to General, next to the low-battery, charging and keyboard overlays
- 🎵 Cider settings now live on the Lyrics page: enable switch, port and API token sit right under the lyric source options instead of taking a whole navigation entry
- 🖼️ Media info display now lives on the Media page: the display switch, expanded-page sections, card style and notes sit next to the media source settings
- 🧭 About moved to the very end of settings navigation; navigation shrinks from 15 entries to 13 and matches the page order exactly
- 🔍 Settings search fixed: the 'Search settings...' watermark no longer shows while the empty box has focus, so the caret and hint text no longer overlap
- 🔎 Search aliases updated: the Media page matches media info/artwork/progress/controls, the Lyrics page matches Cider/token/port/API
- 🌐 New page and group names are localized in Simplified Chinese, English, Traditional Chinese, Japanese and Korean; every switch, binding and backend feature is unchanged

### Verification

- Release build completed with 0 errors; 1121/1124 Windows tests passed (3 LAN-auth cases cannot run because the test host does not support HttpListener); localization tests passed 9/9; settings-window smoke test passed (13 tabs match 13 nav entries, Cider controls on the Lyrics page, media-info controls on the Media page, About last, every page switches without exceptions)

## WinIslands 3.2.1（正式版 / Stable）
### 更新内容

- 🛠️ Windows 稳定性：新增崩溃历史、安全模式与延迟重启助手；界面连续无响应会触发恢复重启，更新器也能正确识别新版 `-for-Windows` 安装包
- 🍎 macOS 稳定性：新增界面卡死 watchdog 与插件进程树资源守卫，超过 512 MB 或持续占满单核 50% 会立即结束插件进程
- 📥 macOS 更新：应用内可选择对应芯片的 DMG，下载完成后校验文件大小与 SHA-256，再交给系统安装
- ♿ 可访问性与本地化：常用控件补齐屏幕阅读器名称和帮助文本，支持减少动态效果；macOS 设置页可在中文与 English 之间即时切换
- 🧰 质量保障：新增像素级视觉回归测试与 macOS 11 验收清单；发布前通过 Windows 1096/1096、macOS Core 386/386 测试，合并覆盖率 35.69% 行 / 27.35% 分支
- 📦 分发与官网：新增 winget 与 Homebrew 清单；官网自动识别当前平台与架构并推荐下载，更新日志支持搜索和中英文切换
- 🧹 维护工具：新增本地构建产物清理脚本，支持预演模式，只清理构建缓存与旧发布包，不触碰源码和当前正式版资产
- 🔔 设备连接通知：重写蓝牙与外接设备监控，改用 Windows 原生枚举（SetupAPI / bthprops），修复部分系统上蓝牙连接不提示的问题；新增任意 USB 外设、U 盘、移动硬盘的连接与移除提示，并可在设置中单独开关
- ⚡ 通知体验：蓝牙连接卡片不再等待电量读取（最多等 800 ms，读不到就只显示设备名），避免通知看起来没弹出来

### 校验

- Release 编译 0 错误；Windows 1121/1124 通过（3 项局域网鉴权用例因当前测试宿主不支持 HttpListener 无法运行，应用内实际监听已由运行日志确认正常），macOS Core 386/386 全部通过；合并覆盖率 35.69% 行 / 27.35% 分支。macOS 11 真机项目按仓库验收清单执行，不在无真机环境虚报通过。

## WinIslands 3.2.1 (Stable)
### What's New

- 🛠️ Windows stability: added crash history, safe mode and a delayed restart helper. Repeated UI unresponsiveness now triggers recovery restart, and the updater recognizes the current `-for-Windows` installer asset
- 🍎 macOS stability: added a UI hang watchdog and a plugin process-tree resource guard that stops a plugin immediately after it exceeds 512 MB or sustains 50% of one CPU core
- 📥 macOS updates: the app can select the DMG for the current chip, verify file size and SHA-256 after download, and then hand it to the system installer
- ♿ Accessibility and localization: common controls now expose screen-reader names and help text, reduced motion is supported, and the macOS Settings window switches instantly between Chinese and English
- 🧰 Quality: added pixel-level visual regression tests and a macOS 11 QA checklist. Release validation passed 1096/1096 Windows tests and 386/386 macOS Core tests, with 35.69% line / 27.35% branch combined coverage
- 📦 Distribution and website: added winget and Homebrew manifests. The website detects the current platform and architecture, while release notes support search plus Chinese/English switching
- 🧹 Maintenance: added a local build-artifact cleanup script with dry-run support that only removes build caches and old release bundles, never source files or current release assets
- 🔔 Device notifications: rewrote the Bluetooth and external-device monitors on top of native Windows enumeration (SetupAPI / bthprops), fixing missing Bluetooth alerts on affected systems. New connect/remove toasts cover any USB peripheral, USB drive or portable SSD, each with its own on/off switch in Settings
- ⚡ Notification timing: the Bluetooth card no longer waits for a battery read (at most 800 ms; falls back to the device name), so it never looks like the toast failed

### Verification

- Release builds completed with 0 errors; 1121/1124 Windows tests passed (3 LAN-auth cases cannot run because the test host does not support HttpListener; real in-app listening is confirmed by the runtime log), and 386/386 macOS Core tests passed; combined coverage is 35.69% lines / 27.35% branches. macOS 11 physical-device checks follow the repository QA checklist and are not claimed as passed from a non-macOS host.

---
## WinIslands 3.2.0（正式版 / Stable）
### 更新内容

- 🔋 **macOS 电池自动低功耗**：`pmset -g batt` 每 30 秒在后台检测电池供电，自动把播放进度轮询降到 500 ms、时钟降到 3 s，设置内可关闭；子进程不在 UI 线程、兼容 macOS 11
- 🧰 **macOS 插件失败退避**：插件启动按 100 ms 错峰（最多 2 秒）；连续失败按 2x / 4x / 8x 退避，8 次后自动暂停并提示，成功一次自动恢复
- 🎛️ **Stream Deck 支持 macOS 11**：清单新增 macOS 11+，剪贴板动作改用系统自带的 `pbpaste`，并提供 `install.sh`
- 🛡️ **macOS 11 全量守护**：新增仓库级扫描测试，`macos/src` 中任何文件引入 macOS 12+ 专属 API 都会让 CI 失败
- ⚡ **省电只暂停定时插件**：修复设置了 `interval_seconds` 的插件在 Battery Saver 下连启动那一次也被跳过的问题；现在启动运行始终保留，只有定时触发在省电期间推迟，且由 `ShouldDeferPluginRun` 统一判定并补了单元测试
- 🧊 **移除毛玻璃与液态玻璃**：设置、首次引导、媒体源检查、右键菜单、托盘菜单和手机 Web App 全部恢复普通实色背景，移除背景采样、模糊、折射与半透明玻璃层；按钮、文字和描边在高 DPI 下保持清晰完整
- 💾 **设置与主题包异步落盘**：设置窗口防抖保存改用 `SettingsService.SaveAsync`，主题包导入导出新增 `ReadFileAsync` / `WriteFileAsync`；落盘串行化并统一锁顺序，避免 UI 线程同步文件 IO 与并发写坏配置
- 📈 **本机性能实测通过**：win-x64 自包含发布版 44.7 MiB，冷启动 9.7 s / 热启动 4.7 s，工作集 263 MiB、私有内存 150 MiB，`check-performance-budget.ps1` 全部 PASS；2 分钟快速压测无内存或句柄增长
- 🎤 **macOS 逐字歌词编辑器**：托盘与设置页可直接打开可视化编辑器，支持导入 LRC / TTML / 纯文本、逐行与逐字打轴、中英文拆字、实时预览、媒体跳转，并导出增强 LRC / TTML；保存后当前歌曲歌词立即重载，全部 API 均兼容 macOS 11
- 🔔 **macOS 通知历史**：设置页新增通知历史面板，按推送 Id 去重（心跳只更新原记录），最多保留 50 条，支持全部已读与清空；纯托管实现，不落盘以保护隐私
- 🖼️ **macOS 封面按显示尺寸解码**：专辑封面改用 `Bitmap.DecodeToWidth`（256px，覆盖 2× Retina），避免把 3000×3000 原图整张读入内存，单张封面内存占用从数十 MB 降到几百 KB
- 🧹 **日志总量 50 MB 上限**：在 5 MB 分片轮转与 30 天清理之外，新增日志目录总量兜底，按最旧优先删除，长期运行不再撑满磁盘
- 🧰 **插件资源治理**：插件沙箱内存上限收紧到 512 MB，新增 CPU 单核 50% 硬上限（Job Object CPU Rate Control）；多个开机插件按 100ms 错峰启动（最多 2 秒），避免首帧抖动
- 🧪 **macOS 冷启动 / 内存基准**：新增 `--startup-benchmark=<路径>` 诊断模式与 `macos/tools/bench_startup.py`，默认 12 秒 / 350 MiB 门禁，兼容 macOS 11；正常启动零开销
- 🔋 **电池 / 省电模式自动降级**：检测到电池供电或系统 Battery Saver 时，动画上限降到 30 FPS、隐藏状态轮询从 5 秒放慢到 10 秒、系统状态与快捷开关采样隔秒执行并减少非必要视觉效果刷新；接回电源后自动恢复。电源状态缓存 10 秒，不会每秒读取系统状态
- 📥 **下载检测缓存**：下载进行中检测对下载目录的扫描结果缓存 2 秒，目录文件很多时不再每秒同步 stat 整个目录，降低 UI 线程阻塞概率
- 🧵 **UI 线程零磁盘 IO**：歌词编辑器的 LRC / TTML 导入导出、设置导入导出、通知规则导入导出全部改为异步读写，选完文件后的读写不再阻塞界面
- ⚡ **省电模式暂停定时插件**：系统 Battery Saver 开启时跳过定时插件进程（启动时的一次运行保留），接回电源后自动恢复；仅电池供电但未开省电时不受影响
- 🧪 **macOS 启动基准接入 CI**：macOS 按芯片打包后分别运行 `bench_startup.py` 并上传报告，同时修正脚本对真实可执行文件名 `WinIslands` 的解析

- 🔐 **发布签名与公证校验**：配置 Windows 代码签名与 Apple 公证凭据后，Windows 自动验证证书链、签名状态与 RFC 3161 时间戳，macOS 要求公证状态为 `Accepted` 并通过 Gatekeeper；签名与公证报告仅作为构建审计产物保留，不随 Release 发布
- 🧪 **长驻稳定性与冷启动**：新增 `--soak-minutes` 压测模式，持续采样工作集、私有内存、托管堆、线程、句柄与 CPU 并生成 JSON 报告；插件、上岛 API、日历与 RSS/邮件改为首帧后延迟启动，缩短冷启动关键路径
- 🎨 **主题包导入/导出**：外观页可将当前颜色、字体、圆角与布局导出为 JSON，也可导入他人分享的主题包；导入采用严格字段白名单、64 KB 上限、版本与数值范围校验，不接收代码、账号、令牌、URL 或文件路径。
- 🍎 **macOS 11 兼容**：macOS 版统一基于 .NET 7 与 Avalonia 11 构建，应用包 `LSMinimumSystemVersion` 为 11.0，打包前逐个校验全部 Mach-O 的最低系统版本。正式下载按芯片提供 `WinIslands-3.2.0-for-MacOS-Apple-Silicon.dmg` 与 `WinIslands-3.2.0-for-MacOS-Intel.dmg`，每个 DMG 只包含对应芯片的一个 App，二者均支持 macOS 11 Big Sur 及以上
- ✅ **覆盖率门禁**：Windows CI 在测试后采集 Cobertura 覆盖率并强制校验行覆盖率不低于 30%、分支覆盖率不低于 21%；报告缺失、解析失败或低于阈值都会使流水线失败，报告同时作为构建产物上传
- 🍃 **macOS 后台降频**：岛窗口全部隐藏或最小化时，媒体轮询自动从 1s/2.5s 降到 5s/10s，重新显示立即补刷一次；播放进度计时器改为仅在播放时运行，空闲时不再每 200ms 唤醒 UI
- 🖼️ **封面缓存上限**：新增专辑封面磁盘缓存 LRU 淘汰（设置页可设 0–4096 MB，默认 256 MB，0 = 不限制），命中时刷新访问时间，超限后优先清理最久未使用的封面
- 🔔 **macOS 系统通知**：上岛推送可同时发送 macOS 系统通知（走系统自带 `osascript`，兼容 macOS 11+，无额外原生依赖）；同一推送 Id 心跳/进度回写不会重复弹窗，勿扰期间不发
- 🧪 **MQTT 测试稳定化**：修复 MQTT 集成测试的时序竞态（假 broker 不再在后台线程断言），完整 Windows 套件连跑 3 次 959/959 全绿
- 🎵 **媒体轮询策略**：抽出可测试的 `MediaPollingPolicy`，统一处理隐藏、最小化、锁屏、全屏与低电量下的轮询降频，并补齐单元测试
- 🛍️ **插件市场增强**：市场索引支持评分、下载量与 ECDSA 发布者签名校验，安装前展示发布者与信任状态
- 🌦️ **macOS 天气对齐**：展开态新增未来 7 小时逐小时预报、AQI / PM2.5、日出日落与多城市轮播；空气质量或天文接口失败不会影响当前天气，展开高度自适应避免裁切，设置页可逐项关闭详情
- 📚 **功能矩阵与官网发布同步**：新增 Windows / macOS 功能矩阵；官网 Releases 数据与 RSS 可由 GitHub Releases 自动同步

### What's New

- 🧊 **Removed frosted and liquid glass**: Settings, onboarding, the media-source check, context menus, the tray menu and the mobile web app now use plain solid surfaces again. Background sampling, blur, refraction and translucent glass layers are gone, so buttons, text and borders stay crisp at every DPI scale
- 🔋 **macOS battery auto low-power**: `pmset -g batt` is polled on a background thread every 30 s; on battery the progress timer drops to 500 ms and the clock to 3 s, with a Settings toggle. No UI-thread subprocess and no macOS 12+ API
- 🧰 **macOS plugin failure backoff**: startup plugins are staggered by 100 ms (2 s budget); repeated failures back off 2x / 4x / 8x and auto-pause after 8 consecutive failures, resuming after one success
- 🎛️ **Stream Deck on macOS 11**: the manifest now declares macOS 11+, clipboard actions use the system `pbpaste`, and an `install.sh` ships alongside the Windows installer
- 🛡️ **Repo-wide macOS 11 guard**: a new scan test fails CI if any file under `macos/src` introduces a macOS 12+ only API
- 🎤 **macOS per-word lyrics editor**: open the visual editor from the tray or Settings, import LRC / TTML / plain text, time lines and individual words, split CJK / Latin syllables, preview live, seek the player, and export enhanced LRC / TTML. Saving reloads the current song's lyrics immediately, and every API used is available on macOS 11
- 🔔 **macOS notification history**: a new Settings panel records pushes deduplicated by id (heartbeats update the original entry), keeps the latest 50, and supports mark-all-read / clear. Managed-only and never written to disk, so privacy is preserved
- 🖼️ **macOS artwork decoded at display size**: artwork now uses `Bitmap.DecodeToWidth` (256px, enough for 2× Retina) instead of loading a full 3000×3000 bitmap, cutting per-cover memory from tens of MB to a few hundred KB
- 🧹 **50 MB log budget**: alongside 5 MB rotation and 30-day retention, the log directory now has a total-size cap that deletes the oldest files first, so long-running installs cannot fill the disk
- 🧰 **Plugin resource governance**: the plugin sandbox memory cap is tightened to 512 MB and a 50%-of-one-core CPU hard cap (Job Object CPU Rate Control) is applied; startup plugins are staggered by 100 ms (2 s budget) to keep the first frame smooth
- 🧪 **macOS cold-start / memory benchmark**: added a `--startup-benchmark=<path>` diagnostic mode and `macos/tools/bench_startup.py` with 12 s / 350 MiB default budgets, macOS 11 compatible and zero cost in normal launches
- 🔋 **Automatic battery / Battery Saver degradation**: on battery or with Windows Battery Saver enabled, animations cap at 30 FPS, hidden-state polling slows from 5 s to 10 s, system-status and quick-toggle sampling runs every other second, and non-essential visual effects are reduced; everything restores when AC power returns. Power state is cached for 10 s instead of being read every second
- 📥 **Download-detector caching**: the download-folder scan is cached for 2 s, so large Downloads folders no longer block the UI thread with a synchronous stat sweep every second
- 🧵 **Zero disk I/O on the UI thread**: lyrics-editor LRC/TTML import/export, settings import/export and notification-rule import/export now use async reads and writes, so picking a file no longer blocks the interface
- ⚡ **Scheduled plugins pause in Battery Saver**: timed plugin runs are skipped while Windows Battery Saver is on (the startup run is kept) and resume automatically on AC power; plain battery use without Battery Saver is unaffected
- 🧪 **macOS startup benchmark in CI**: the macOS 11 bundle now runs `bench_startup.py` after packaging and uploads the report; the script now resolves the real `WinIslands` executable name

- 🔐 **Release signing and notarization**: when Windows code-signing and Apple notarization credentials are configured, Windows verifies the certificate chain, signature status and RFC 3161 timestamp, macOS requires an `Accepted` notarization and passes Gatekeeper, and signature/notarization reports remain build-audit artifacts and are not published with the release
- 🧪 **Soak testing and cold start**: added a `--soak-minutes` stability mode that samples working set, private memory, managed heap, threads, handles and CPU into a JSON report; plugins, the island API, calendar and RSS/mail now start after the first frame to shorten the cold-start critical path
- 🎨 **Theme pack import/export**: the Appearance page can export colours, typography, corner radius and layout as JSON or import a shared theme pack. Imports use a strict field allow-list, 64 KB cap, schema and range validation, and never accept code, accounts, tokens, URLs or file paths.
- 🍎 **macOS 11 support**: the macOS release now uses .NET 7 + Avalonia 11 throughout, with `LSMinimumSystemVersion` 11.0 and a per-binary Mach-O minimum-version check before packaging. Downloads are split into `WinIslands-3.2.0-for-MacOS-Apple-Silicon.dmg` and `WinIslands-3.2.0-for-MacOS-Intel.dmg`; each DMG contains only the matching app, and both support macOS 11 Big Sur and later
- ✅ **Coverage gate**: Windows CI now collects Cobertura coverage and enforces at least 30% line and 21% branch coverage; missing or unparsable reports and threshold misses fail the pipeline, and the report is uploaded as a build artifact
- 🍃 **macOS background throttling**: when every island window is hidden or minimised media polling drops from 1s/2.5s to 5s/10s and refreshes immediately on show; the playback progress timer now only runs while playing instead of waking the UI every 200ms when idle
- 🖼️ **Artwork cache limit**: LRU eviction for the on-disk artwork cache (configurable 0–4096 MB in Settings, default 256 MB, 0 = unlimited); cache hits refresh the access time and the least-recently-used covers are pruned first
- 🔔 **macOS system notifications**: island pushes can also raise a macOS notification through the built-in `osascript` (macOS 11+ compatible, no extra native dependency); heartbeats/progress updates for the same push id never repeat the banner, and notifications are suppressed during Do Not Disturb
- 🧪 **Stable MQTT tests**: fixed the race in the MQTT integration test (the fake broker no longer asserts on a background thread); the full Windows suite now passes 959/959 three runs in a row
- 🎵 **Media polling policy**: extracted a testable `MediaPollingPolicy` that centralises throttling for hidden, minimised, locked, full-screen and low-battery states, with unit tests
- 🛍️ **Plugin marketplace**: the index now supports ratings, download counts and ECDSA publisher signatures, with publisher and trust state shown before install
- 🌦️ **macOS weather parity**: the expanded island now shows a 7-hour forecast, AQI / PM2.5, sunrise/sunset and multi-city rotation; air-quality or astronomy failures do not hide current conditions, the expanded height adapts to prevent clipping, and each detail block can be disabled in Settings
- 📚 **Feature matrix and website release sync**: added a Windows / macOS feature matrix, and the website release data and RSS feed can now sync automatically from GitHub Releases

---

## WinIslands 3.1.9（正式版 / Stable）
### 更新内容

- 🩺 **运行稳定性**：新增界面健康监测、卡顿与未响应检测、崩溃转储与异常退出保护；启动与后台服务延后初始化，降低首帧卡顿
- 🪟 **展开布局重新设计**：统一各页展开尺寸，歌词字号更紧凑，播放控制固定在底部；顶部时间与设置按钮完整显示；展开 / 收起状态机重写，收起后立即保持圆角，不再出现直角闪烁
- 🖱️ **交互重新设计**：鼠标悬停自动展开并可配置延迟，滚轮在展开页之间切换；切页动画只渲染目标页，不再闪到其他页面；快捷键支持实时冲突检测
- 🔔 **通知重新设计**：通知按队列展示并自动去抖，复制成功显示闪电反馈；过期通知彻底清理，不再残留圆形应用图标；展开模式移除通知历史；支持发送测试通知与规则 JSON 导入导出
- 🧩 **插件体系完善**：插件清单校验与权限提示，支持本地 zip 与 https 网址导入；新增 Hello World 示例、插件模板、开发指南与安全说明；设置页新增插件入口
- 🎵 **媒体与歌词**：支持相对跳转、音量、随机播放与循环模式切换；歌词请求加入本地缓存，多来源切换更稳定，进度条与封面、文字不再重叠
- 🔐 **供应链与发布**：工作流依赖固定到完整 SHA，新增 CodeQL 与 Dependabot；发布生成 CycloneDX SBOM，SHA256SUMS 覆盖 SBOM；新增性能预算门禁、冷启动基准与空闲 CPU 门禁，并为发布产物生成 SLSA 构建来源证明；支持 Windows 签名与 macOS 公证
- 🧹 **功能精简**：移除会议监测与自动勿扰、截图录音提醒、待办、番茄钟、日程与节假日倒计时、剪贴板历史、验证码识别与大文本复制进度提示
- 📚 **文档与社区**：新增安全政策、贡献指南、行为准则、性能预算、供应链验证、发布与回滚文档，以及插件 Issue 模板
- ✅ **质量验证**：Windows 828 项测试全部通过；macOS 核心测试通过；发布版冷启动基准约 3.6 秒、工作集约 314 MiB、私有内存约 141 MiB，均在预算内

## WinIslands 3.1.9 (Stable)
### What's New

- 🩺 **Runtime stability**: added UI health monitoring, hang detection, crash dumps and abnormal-exit protection; startup and background services initialize later to reduce first-frame stalls
- 🪟 **Redesigned expanded layout**: every page shares one expanded size, lyrics are more compact, and playback controls stay pinned to the bottom; the clock and settings button are fully visible; the expand/collapse state machine was rewritten so rounded corners remain immediately after collapse
- 🖱️ **Redesigned interaction**: hover expands the island with a configurable delay, and the wheel switches between expanded pages; page transitions render only the target page and no longer flash another page
- 🔔 **Redesigned notifications**: notifications are queued and debounced, copy actions show a lightning confirmation, expired notices are fully cleared without leaving an app icon, notification history is removed from expanded mode, and rules can be exported/imported as JSON or tested on demand
- 🧩 **Plugin improvements**: manifest validation and permission prompts, local zip and https URL import, a Hello World example, plugin template, development guide and security notes; plugins now have a dedicated entry in Settings
- 🎵 **Media and lyrics**: relative seeking, volume, shuffle and repeat-mode switching; lyrics requests are cached locally and source switching is more stable; the progress bar no longer overlaps the artwork or text
- 🔐 **Supply chain and release**: workflow dependencies are pinned to full SHAs, CodeQL and Dependabot were added, releases publish a CycloneDX SBOM and cover it in SHA256SUMS, a performance-budget gate and cold-start benchmark run on every release, and Windows signing plus macOS notarization are supported
- 🧹 **Simplified feature set**: removed meeting detection and auto Do Not Disturb, screenshot/recording reminders, to-dos, Pomodoro timers, schedule and holiday countdowns, clipboard history, verification-code detection and large-text copy progress
- 📚 **Docs and community**: added security policy, contributing guide, code of conduct, performance budget, supply-chain verification, release and rollback docs, and a plugin issue template
- ✅ **Verification**: all 828 Windows tests pass, macOS core tests pass, and the release cold-start benchmark is about 3.6 s with a 314 MiB working set and 141 MiB private memory, all within budget

### 校验

发布资产附带 `SHA256SUMS.txt`，可用 `sha256sum -c SHA256SUMS.txt`（macOS/Linux）或 `Get-FileHash`（Windows）核对下载文件完整性。

### Checksums

Every release asset ships with `SHA256SUMS.txt`; verify downloads with `sha256sum -c SHA256SUMS.txt` (macOS/Linux) or `Get-FileHash` (Windows).

## WinIslands 3.1.8（正式版 / Stable）
### 更新内容

- 🔐 **插件安全体系**：插件入口文件必须通过 SHA-256 校验后才会运行；新增「校验并信任」流程、权限白名单与工作目录逃逸防护，导入前会明确展示插件申请的权限；插件进程纳入系统作业对象沙箱，主程序退出时自动结束，单个插件内存上限 1 GB，未声明 processes 权限时禁止派生子进程
- ♿ **可访问性**：自动为按钮、输入框、滑块等控件补齐屏幕阅读器名称和帮助文本；新通知与复制成功提示可通过 UI Automation 播报；高对比度模式下关闭半透明光学层并改用系统颜色，内容始终保持清晰可读
- 🔄 **更新流程加固**：下载完成后对落盘文件再次校验 SHA-256 与文件大小，校验失败立即删除临时文件；设置页可直接查看下载进度与校验结果，并一键重启完成安装
- 🧪 **稳定性验证**：新增连续展开/收起 2000 次压力测试、动画令牌失效测试与更新包校验测试，旧的动画回调不会再改写最终状态
- ⚙️ **构建与发布**：升级到 .NET 10；新增 Windows x64 / ARM64 与 macOS Intel / Apple Silicon 自动化构建流水线，包含安装包、签名脚本与发布资产 SHA256 清单
- 📚 **文档整理**：更新日志按版本归档，新增常见问题、故障排查与插件安全指南，旧链接自动指向新的归档位置
- ✅ **质量验证**：Release 编译 0 错误，全部 701 项单元测试通过；Windows x64 / ARM64 便携版与安装包已完成校验

## WinIslands 3.1.8 (Stable)
### What's New

- 🔐 **Plugin security**: plugin entry files now run only after SHA-256 verification. Added a verify-and-trust flow, a permission allow-list, and working-directory escape protection; requested permissions are shown before import. Plugin processes run inside a system job object that ends with the app, caps each plugin at 1 GB of memory, and blocks child processes unless the plugin declares the processes permission
- ♿ **Accessibility**: buttons, text boxes and sliders automatically receive screen-reader names and help text; new notices and copy confirmations can be announced through UI Automation; high-contrast mode disables translucent optical layers and switches to system colors for readability
- 🔄 **Hardened updates**: the downloaded file is re-verified against its SHA-256 hash and size, and the temporary file is deleted on mismatch. Settings now shows download progress and verification status with a one-click restart to install
- 🧪 **Stability**: added a 2000-iteration expand/collapse stress test, animation-token invalidation tests and update-package verification tests, so stale animation callbacks can no longer overwrite the final state
- ⚙️ **Build and release**: upgraded to .NET 10; added automated pipelines for Windows x64 / ARM64 and macOS Intel / Apple Silicon, including an installer, signing scripts and a SHA256 manifest for release assets
- 📚 **Documentation**: release notes are archived per version, with new FAQ, troubleshooting and plugin-security guides; old links now point to the archive
- ✅ **Verification**: Release build with 0 errors and all 701 unit tests passing; Windows x64 / ARM64 portable builds and the installer were verified

### 校验

发布资产附带 `SHA256SUMS.txt`，可用 `sha256sum -c SHA256SUMS.txt`（macOS/Linux）或 `Get-FileHash`（Windows）核对下载文件完整性。

### Checksums

Every release asset ships with `SHA256SUMS.txt`; verify downloads with `sha256sum -c SHA256SUMS.txt` (macOS/Linux) or `Get-FileHash` (Windows).

## WinIslands 3.1.7（正式版 / Stable）
### 更新内容

- 🧊 **界面质感重新设计**：设置、右键菜单、托盘菜单、首次引导与媒体源检查页统一为真实桌面采样的高斯毛玻璃；灵动岛与展开态保持经典纯黑，不引入液态玻璃
- 🖼️ **毛玻璃背景修复**：新增 Windows 11 主题壁纸回退读取（TranscodedWallpaper 与缓存缩略图），注册表壁纸路径为空或系统接口拒绝访问时，仍能显示真实模糊背景
- 🚪 **首次启动引导**：新增三步引导，依次确认媒体来源、在线歌词与通知权限，并可直接检查当前播放器连接；老用户升级不会重复弹出
- 🔎 **设置页增强**：新增设置搜索、恢复默认设置、创建示例插件与插件依赖提示，查找和调试更直接
- 🔔 **通知合并与免打扰**：同一应用的连续通知合并显示并标注 ×N 次数；开启免打扰后不再弹出通知，也不会残留圆形应用图标
- 🧭 **展开/收起稳定性**：新增展开动画状态机，旧动画的延迟回调会被丢弃，连续展开、收起不再出现方形直角、尺寸错位或画面闪回
- ⚡ **后台活动节流**：锁屏、全屏、省电模式或隐藏灵动岛时自动暂停或降频后台轮询，降低常驻资源占用
- 🎵 **歌词与媒体页细节**：歌词翻译/复制按钮改为紧凑样式；展开音乐页进度条独立占行，时间文字与封面、歌名、控制按钮不再重叠
- 🛠️ **代码结构整理**：窗口与视图模型按媒体、歌词、动画、通知等职责拆分，便于后续维护；新增引导、后台节流、展开状态机等单元测试
- ✅ **质量验证**：Release 编译 0 错误，682 项单元测试全部通过；Windows x64 / ARM64 便携版与通用安装包、macOS Intel / Apple Silicon 版本均已构建

## WinIslands 3.1.7 (Stable)
### What's New

- 🧊 **Refined interface material**: settings, context menu, tray menu, first-run onboarding and the media-source check now share true desktop-sampled Gaussian frosted glass. The island and expanded layout remain classic solid black with no liquid-glass effect
- 🖼️ **Frosted-glass background fix**: added a Windows 11 wallpaper fallback (TranscodedWallpaper and cached thumbnails), so a real blurred backdrop still appears when the registry wallpaper path is empty or the system API denies access
- 🚪 **First-run onboarding**: a three-step guide confirms media sources, online lyrics and notification access, and can check the current player connection. Existing users are not prompted again after upgrading
- 🔎 **Settings improvements**: added settings search, restore-defaults, sample-plugin creation and plugin dependency hints
- 🔔 **Notification grouping and Do Not Disturb**: consecutive notifications from the same app merge into one card with an ×N counter; Do Not Disturb suppresses notifications and no longer leaves a circular app icon behind
- 🧭 **Stable expand/collapse**: a new motion state machine discards late callbacks from stale animations, so repeated expand/collapse no longer produces square corners, wrong sizes or visual flashbacks
- ⚡ **Background activity throttling**: background polling pauses or slows down while the session is locked, a full-screen app is active, battery saver is on, or the island is hidden
- 🎵 **Lyrics and media polish**: compact translate/copy buttons for lyrics; the expanded music progress bar has its own row, with time labels no longer overlapping artwork, title or controls
- 🛠️ **Code organization**: windows and view models are split by responsibility (media, lyrics, animation, notifications), with new unit tests for onboarding, background gating and the motion state machine
- ✅ **Verification**: Release build completed with 0 errors and all 682 unit tests passed. Windows x64 / ARM64 portable builds plus the universal installer, and macOS Intel / Apple Silicon builds, were all produced successfully

### SHA256

| File | SHA256 |
| --- | --- |
| WinIslands-3.1.7-win-x64.exe | 6c147f1dce400afb50c158af5b3c64293cac8e21a8ae3fb2676d72323ea0f98e |
| WinIslands-3.1.7-win-arm64.exe | 507845700fb891558efca1be33dbeae19f5cb0ed7993010f7d0639ce4db705d1 |
| WinIslands-Setup-3.1.7.exe | 45f9b3d687eaeee153f0506611b756a7184fd32035e6799461eff1e018fd4b9a |
| WinIslands-3.1.7-osx-x64.zip | 3a17a045dd54b210c6c26a461ad511c75ec30d96c6def0108f146ce2ff9836ff |
| WinIslands-3.1.7-osx-arm64.zip | 8cfa81a87d645e763dee4e869451832d578abac88ada1270181f92ee6c2b66ca |
---

## 历史版本归档

| 系列 | 归档文件 |
| --- | --- |
| 1.0.x | [docs/release-notes/1.0.md](docs/release-notes/1.0.md) |
| 1.1.x | [docs/release-notes/1.1.md](docs/release-notes/1.1.md) |
| 1.2.x | [docs/release-notes/1.2.md](docs/release-notes/1.2.md) |
| 1.3.x | [docs/release-notes/1.3.md](docs/release-notes/1.3.md) |
| 1.4.x | [docs/release-notes/1.4.md](docs/release-notes/1.4.md) |
| 1.5.x | [docs/release-notes/1.5.md](docs/release-notes/1.5.md) |
| 1.6.x | [docs/release-notes/1.6.md](docs/release-notes/1.6.md) |
| 1.7.x | [docs/release-notes/1.7.md](docs/release-notes/1.7.md) |
| 1.8.x | [docs/release-notes/1.8.md](docs/release-notes/1.8.md) |
| 1.9.x | [docs/release-notes/1.9.md](docs/release-notes/1.9.md) |
| 2.0.x | [docs/release-notes/2.0.md](docs/release-notes/2.0.md) |
| 2.1.x | [docs/release-notes/2.1.md](docs/release-notes/2.1.md) |
| 2.2.x | [docs/release-notes/2.2.md](docs/release-notes/2.2.md) |
| 2.3.x | [docs/release-notes/2.3.md](docs/release-notes/2.3.md) |
| 2.4.x | [docs/release-notes/2.4.md](docs/release-notes/2.4.md) |
| 2.5.x | [docs/release-notes/2.5.md](docs/release-notes/2.5.md) |
| 2.6.x | [docs/release-notes/2.6.md](docs/release-notes/2.6.md) |
| 2.7.x | [docs/release-notes/2.7.md](docs/release-notes/2.7.md) |
| 2.8.x | [docs/release-notes/2.8.md](docs/release-notes/2.8.md) |
| 2.9.x | [docs/release-notes/2.9.md](docs/release-notes/2.9.md) |
| 3.1.x | [docs/release-notes/3.1.md](docs/release-notes/3.1.md) |
