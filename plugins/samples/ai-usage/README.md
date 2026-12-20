# AI Agent 用量

把本机几个 AI Agent 今天的用量收成灵动岛上的一个组件。

## 数据来源（只读用量数字，不读对话内容）

| Agent | 读取位置 | 统计口径 |
| --- | --- | --- |
| DSH | `%USERPROFILE%\.dsh\storages\cost-meter\ledger.json` | 当天 `input + output + cacheRead + cacheWrite`，附调用次数与人民币成本 |
| Codex | `%USERPROFILE%\.codex\sessions\**\*.jsonl` | 当天 `token_usage_record` 的 `payload.usage.total_tokens` 累加 |
| Claude Code | `%USERPROFILE%\.claude\projects\**\*.jsonl` | 当天 assistant 消息的 `usage` 四项之和 |

某个 Agent 当天没有记录时不会出现在组件里；三个都没有时组件清空，不显示 0。

## 余额（可选）

- 在插件配置里填 `deepseek_api_key`（`sk-` 开头）→ 调 `https://api.deepseek.com/user/balance` 查官方余额；
- 不填 → 用 DSH 账本里的最近一次余额快照（24 小时内有效），提示里会标明来源。

## 输出

- `AI 392M`：今天所有 Agent 的 token 合计；悬停可看到每个 Agent 的 token / 调用次数 / 成本。
- `¥11.84`：DeepSeek 余额（仅在拿到数据时出现）。

## 说明

- 刷新间隔 10 分钟；只扫描最近一天内有改动的会话文件，正常耗时可忽略。
- 只使用 `filesystem`（读上述目录）与 `network`（查余额）两项权限；余额请求只在配置了 Key 时发出。