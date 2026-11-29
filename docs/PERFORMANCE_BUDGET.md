# 性能预算

WinIslands 在发布流程中执行体积与运行时预算检查，防止版本迭代悄悄变慢、变重。

## 预算指标

预算定义在 [build/performance-budget.json](../build/performance-budget.json)：

| 指标 | 上限 | 说明 |
| --- | ---: | --- |
| 便携版可执行文件 | 90 MiB | 单个自包含 `WinIslands.exe` |
| 安装包 | 160 MiB | 通用安装包，同时包含 x64 与 ARM64 载荷 |
| 冷启动 | 12 000 ms | 进程启动到首个空闲采样点 |
| 工作集 | 350 MiB | 采样时的 `Environment.WorkingSet` |
| 私有内存 | 300 MiB | 采样时的 `PrivateMemorySize64` |
| 空闲 CPU | 单核 5% | 启动 12 秒后连续 8 秒采样的进程 CPU 占用 |
| 空闲私有内存 | 300 MiB | 同一采样窗口内的 `PrivateMemorySize64`（主要判据） |
| 空闲工作集 | 600 MiB | 同一采样窗口内的 `WorkingSet64`；CI 无 GPU 合成时包含软件渲染表面，仅作粗上限 |

这些数值是发布门禁，不是产品承诺的绝对上限；低配设备或开启大量插件时可能更高。

## 场景化降级

除了发布门禁，运行时也会根据机器状态自动降级，全部只读探测、失败时回退到全速：

| 场景 | 检测 | 行为 |
| --- | --- | --- |
| 远程桌面 | `SystemParameters.IsRemoteSession` | 动画 30 FPS |
| 无硬件加速 | WPF `RenderCapability.Tier` 低档 | 关闭壁纸模糊 / 亚克力 |
| 电池供电 / Battery Saver | `GetSystemPowerStatus`（缓存 10 秒） | 动画 30 FPS、隐藏轮询 10 秒、系统状态与快捷开关隔秒采样、关闭壁纸模糊 |
| 岛隐藏 | `IsVisible` | 轮询 5 秒（省电档 10 秒） |

实现：`src/WinIslands/Services/PowerSavePolicy.cs`（纯策略，可单测）与 `src/WinIslands/UI/PerformanceProfile.cs`（平台探测）。

## 测量方式

应用支持诊断参数：

```text
WinIslands.exe --startup-benchmark=<报告路径>
```

启动后会等待界面、绑定、定时器与后台服务进入空闲（约 1.5 秒），再记录：

- 从进程创建到采样的耗时；
- 当前工作集与私有内存；
- 线程数；
- 是否在预算内以及具体超限项。

采样完成后应用立即退出，返回码：

| 返回码 | 含义 |
| ---: | --- |
| 0 | 在预算内 |
| 1 | 采样失败（路径无效、写入失败等） |
| 2 | 超出预算 |

该参数只用于诊断与 CI，不会影响正常启动，也不会出现在新手引导流程里。

## macOS 冷启动 / 内存基准

macOS 应用支持同样的诊断参数：

```bash
python3 macos/tools/bench_startup.py --app "macos/build/publish-macos11/osx-arm64/WinIslands.app"
```

应用会以 `--startup-benchmark=<报告路径>` 启动，等首帧与后台服务空闲约 1.5 秒后写入
`elapsed_ms`、`working_set_bytes`、`private_memory_bytes` 与线程数并退出。脚本默认门禁与 Windows 一致：
冷启动 12 000 ms、工作集 350 MiB；退出码 0 = 通过，1 = 采样失败，2 = 超预算。该模式只使用托管 API，
macOS 构建同样可用，正常启动时零开销。脚本按 `CFBundleExecutable`（`WinIslands`）解析真实可执行文件；CI 在分别打包两个 macOS DMG 后自动运行并上传报告（公开仓库托管 runner 的图形会话不稳定时标记为 informational，不阻塞合并）。

## macOS 运行时省电降级

`MacPowerMonitor` 在后台每 30 秒执行一次 `/usr/bin/pmset -g batt`（macOS 11 起可用、无需额外权限、子进程在线程池而非 UI 线程），检测到 `'Battery Power'` 时只触发一次状态变化事件。

使用电池且设置项 `AutoLowPowerOnBattery`（默认开启）打开时，灵动岛自动降频：

| 定时器 | 外接电源 | 电池供电 |
| --- | ---: | ---: |
| 播放进度轮询 | 200 ms | 500 ms |
| 时钟刷新 | 1 s | 3 s |

读取失败（台式机、权限异常、pmset 缺失）一律视为外接电源，不会误降频；设置页可关闭自动降频，手动低功耗模式仍可强制开启。该逻辑不引入任何 macOS 12+ API，`net7.0` macOS 构建同样生效。
## 本机实测（2026-11-29）

环境：Windows 11、win-x64 自包含发布版（`dotnet publish -c Release -r win-x64 --self-contained true`），空配置首次启动。

| 指标 | 实测 | 预算 | 结果 |
| --- | ---: | ---: | :---: |
| 便携版可执行文件 | 44.7 MiB | 90 MiB | PASS |
| 冷启动 | 9 734 ms | 12 000 ms | PASS |
| 热启动（第二次） | 4 728 ms | 12 000 ms | PASS |
| 启动采样工作集 | 263.4 MiB | 350 MiB | PASS |
| 启动采样私有内存 | 150.0 MiB | 300 MiB | PASS |
| 2 分钟压测工作集增长 | 0 MiB | 128 MiB | PASS |
| 2 分钟压测私有内存增长 | 0 MiB | 64 MiB | PASS |
| 2 分钟压测托管堆增长 | 0.2 MiB | 32 MiB | PASS |
| 2 分钟压测句柄增长 | 2 | 256 | PASS |
| 压测平均 CPU（预热后） | 2.9% 单核 | 10% | PASS |

冷启动包含首次 JIT 与杀毒软件扫描，热启动更接近用户日常体验；压测结束后工作集回落到约 53 MiB。
## 本地验证

```powershell
# 1. 发布与 CI 相同配置的 x64 自包含版本
dotnet publish src/WinIslands/WinIslands.csproj -c Release -r win-x64 --self-contained true -o artifacts/perf-local

# 2. 采样启动与内存
$report = Join-Path $PWD 'artifacts/perf-local/startup-report.json'
$process = Start-Process -FilePath 'artifacts/perf-local/WinIslands.exe' `
  -ArgumentList "--startup-benchmark=$report" -WindowStyle Hidden -PassThru
$process.WaitForExit(60000) | Out-Null

# 3. 检查体积与运行时报告
./build/check-performance-budget.ps1 `
  -PortableExe 'artifacts/perf-local/WinIslands.exe' `
  -RuntimeReport $report
```

脚本会逐项输出 `PASS` / `FAIL`，任一项超限即以非零退出码结束。

## CI 门禁

Release 工作流在打包后执行两步：

1. **产物体积检查**：对两个架构的便携版和安装包运行 `check-performance-budget.ps1`；
2. **冷启动采样**：启动 x64 发布版并生成 `startup-benchmark.json`，随后校验启动时间、工作集与私有内存。

任一项超预算都会让 Release 构建失败，不会生成正式发布。

## 长驻稳定性（Soak）

除冷启动外，发布前还应验证长时间驻留不会持续增长内存或句柄。应用内置了可重复的压测模式：

```text
WinIslands.exe --soak-minutes=480 --soak-report=<报告路径>
```

- `--soak-minutes`：压测时长（分钟，支持小数）。8 小时长测使用 `480`。
- `--soak-report`：可选 JSON 报告路径；省略时写入日志目录下的 `soak-report.json`。
- 每秒采样工作集、私有内存、托管堆、线程数、句柄数、GC 次数与进程 CPU 时间。
- 默认跳过启动预热 60 秒再统计 CPU，避免 JIT 与首帧动画被误判为空闲占用。
- 增长量取首尾各 10% 样本的中位数之差，一次性启动分配不会算作泄漏。
- 达到时长后应用自动退出：返回码 `0` 表示全部门禁通过，`1` 表示采样失败，`2` 表示超限。

默认门禁（见 `SoakLimits`）：

| 指标 | 上限 |
| --- | ---: |
| 工作集增长 | 128 MiB |
| 私有内存增长 | 64 MiB |
| 托管堆增长 | 32 MiB |
| 线程增长 | 16 |
| 句柄增长 | 256 |
| 平均 CPU（预热后） | 单核 10% |

本地长测建议使用独立的用户数据目录，避免影响日常配置：

```powershell
$env:WINISLANDS_APPDATA = Join-Path $env:TEMP 'winislands-soak'
$report = Join-Path $PWD 'artifacts/soak-report.json'
$process = Start-Process -FilePath 'artifacts/perf-local/WinIslands.exe' `
  -ArgumentList '--soak-minutes=480', "--soak-report=$report" -WindowStyle Hidden -PassThru
$process.WaitForExit()
$process.ExitCode
```

长测时长较长，建议放在夜间或专用机器执行；CI 只在手动触发的工作流中运行短时冒烟版本。

## 调整预算

预算只能在有明确理由时调整：

1. 在 PR 中附上调整前后的测量数据；
2. 说明新增功能或依赖为何必须增加预算；
3. 同步修改 `build/performance-budget.json`、`PerformanceBudgetLimits.Fallback` 与本文件；
4. 确认 Windows 与 macOS 测试仍然通过。

## 注意事项

- 冷启动受磁盘、杀毒软件与首次运行影响，CI 数据以发布 runner 为准。
- 采样点选择在首个空闲帧，不包含用户后续操作产生的内存增长。
- 插件在采样前不会主动加载重型任务；插件自身的内存占用不计入本预算。
