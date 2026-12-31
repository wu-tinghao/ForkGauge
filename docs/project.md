# 多项目授权与自动切换

## 第一次使用

在 Windows 统一版首页点 **查找项目**。这一步按 Codex 会话首行识别本机目录，列出完整路径和记录数。勾选需要的目录，点一次 **授权所选项目**。不用拖文件、导出用量报告、填写模型名或登录模型账号。只有单独的 EXE 时，请从保留了 app 的完整目录启动。

查找时只预选匹配的启动线程或启动目录，其余由你勾选。找不到会话时，可从项目文件夹启动统一版并授权该目录，等新记录出现。程序自身目录和系统目录不会被推荐。**项目详情 → 添加项目** 可增补，最多同时授权 128 个目录。新发现的目录不会自动获得授权。

## 如何判断当前项目

- 首页列出当前目录、依据和合计。若启动时指定了 Codex 线程，只按该线程归属定位。线程找不到、未获授权或与手动固定冲突时，暂停展示新读数，先核对选择。可以从统一版直接启动以解除启动线程限制。
- 未指定线程时，手动固定优先。自动模式下先看启动工作目录，再看已授权活动会话中最近的带时间戳用户输入。保留上次选择，只有更新的证据才触发切换。首用缺少有效信号时显示所选列表的首项。可用 **固定当前项目**、**切换并固定** 和 **恢复自动切换** 修正。
- 启动后跟随已授权目录中的新用户消息。归档、子代理、分叉继承、批处理、工具输出和文件更新时间不会单独触发切换。多项目输入同时出现时保留当前选择。日志无法识别只切换编辑器窗口或尚未被记录的操作，程序不监听窗口、键盘或剪贴板。
- 正在编辑、待发送或仍展示本次任务时会暂缓切换。完成或清空编辑，或在任务结束后点 **新任务**，再等一次刷新。切换会隔离任务正文、同题复用、草稿、临时报告、对照、连接许可和输入框，窗口级请求上限与已用次数继续生效。

## 自动读取的范围

| 来源 | 读取规则 | 计量方式 |
| --- | --- | --- |
| Codex | 在 `CODEX_HOME` 的 `sessions` 和 `archived_sessions` 查找标准 rollout JSONL。默认根目录是个人目录中的 `.codex`。 | 约每 3 秒核对一次。只分析工作目录完全匹配的会话，计算该项目可核验的历史用量。另展示指定线程或项目内最近活动会话的体检结果。 |
| Token Harness | 识别本机已有归属标识和 `TokenHarness/metrics` 当月、跨月时上月的规范事件文件。 | 仅汇总过去 7 天与当前项目匹配的有效操作。按测量类别和单位分列，保留增加量。不启动工具、不创建标识、不会在归属缺失时改读全局总数。 |
| ForkGauge | 关联且分析有效期间，在本窗口完成并验收的任务。 | 自动累计本机完成项、未外发字符、正文估算、主动复用次数及合并少发的请求。未验收、内置示例和重复点验收不追加。复用不增加合格项数。 |
| 项目已有报告 | 检查项目的 `.forkgauge/reports` 下与下文名称完全一致的 JSON。 | 约每 30 秒连同 Token Harness 检查。目录位置不能证明报告的统计范围，报告只作独立参照，不增加任何项目合计。 |

可选报告名为 `agent-office.json`、`ccusage.json`、`ccam.json`、`codeburn.json` 和 `token-harness.json`。只打开指定文件，校验来源和结构。无需准备这些文件即可使用会话分析和本机计数。其他位置的报告可从 **补充导入** 打开。全项目工具查询仍需单独确认，不随项目授权启动。

## 怎么看数字

- 首页显示项目合计，**检查对话** 展示一份会话。项目详情中的活动、归档是文件数，合计按核对结果去重。两份文件可以只代表一次会话。已计入项目的会话不再另加。
- 双源合计采用 `token_usage_record` 与 `token_count` 一致的读数。另列单源小计。未缓存输入、缓存输入与输出分别显示，缓存已含在输入里。缺数据时显示空缺。
- 同一会话的相同副本，或能证明具有完全相同请求编号及计数的会话，仅计一次。独立请求即使用量相同也不会按数值合并。不同目录复用同一会话编号时隔离两边。已授权目录间重复的响应编号、Token Harness 事件编号或相同提供方的原生事件编号均暂缓计入。分叉继承、部分重叠、工作目录变化、记录未写完或内容损坏时暂缓归属。未授权的会话不解析正文，无法检查其响应编号。没有可识别的来源信息时，程序无法证明两份记录是否独立。
- 本机处理的文字按随包的 o200k_base 估算，描述的是没有发送的正文。相同任务复用统计的是少一次提交的操作。Token Harness 的变化属于本地工具输出，可能涉及同一份输入。三者不能相加。程序不把实际用量、成本估算和订阅扣量混算，也不会为了做对照而补发一次请求。

## 历史、暂停和撤销

**项目详情** 按完整目录列出最近可核对的数值。有多个日期时点 **查看历史**。首次授权时根据现有活动与归档会话复算可用总量。自授权起，每个本地日期保留当天最后一份可核对的累计快照，不回填此前每天的快照。不要跨天相加，也不能把快照间的差值当作当天账单。缺失、暂不可用或尚未完成的会话不会以零覆盖已有快照。当前合计只来自本轮可核对的记录。各项目的本机验收和复用分别累计。

在 **项目详情** 暂停、恢复或撤销。暂停停止轮询，重启后保持暂停。打开手动选定的会话会固定快照，需恢复项目才能继续自动更新。退出时关闭本机观察进程。没有暂停时，重启后会自动核对同一授权。

范围和历史由 Windows 当前用户加密保护，位于 `%LOCALAPPDATA%\ForkGauge\Projects-2.dat`。同一时间只有一个窗口写入，采用完整写入后原子替换。记录中不保存会话内容、命令、工具输出、任务正文或模型凭证。**撤销此项目** 或 **全部撤销** 后，停止相应读取并移除相应授权路径，仅保留项目标识及数值历史，重新勾选同一用户、数据源和目录后恢复。单个项目时按钮为 **撤销授权**。原始会话与报表保持原样。

从 alpha.11 升级时勾选原项目，可在首次加入时沿用同一标识、同一目录的本机累计，不会重复相加。旧版的 `Project-1.dat` 只读保留。请先退出正在使用旧记录的窗口。两个版本各自保存授权，在新版撤销不影响旧版。

项目范围以元数据记录的完整目录为准。Windows 下忽略大小写及末尾分隔符。不同父目录、子文件夹、工作树和同名仓库不会自动合并。启动目录与授权项目不一致且没有线程提示时，暂停等待确认。指定线程丢失、归属冲突或数据根目录改变时不会转向其他项目。仅支持本机普通目录，排除目录链接、UNC 和压缩日志。会话首行上限 512 KiB，每份自动分析的会话上限 64 MiB，单月指标文件上限 16 MiB，单份报告上限 8 MiB。

## 复用依据

- [CodexBar 的项目目录解析](https://github.com/steipete/CodexBar/blob/4fe80b9893462a85ea3a472f76afdcba2d913a27/Sources/CodexBarCore/CodexLocalProjectRootResolver.swift)和[项目用量索引](https://github.com/steipete/CodexBar/blob/4fe80b9893462a85ea3a472f76afdcba2d913a27/Sources/CodexBarCore/CodexLocalProjectUsageIndexer.swift)（MIT）。借鉴按目录和会话建立索引、谨慎解释失效目录的做法。继续使用 Windows 本机路径和现有 Node 计量引擎，不引入 Swift 运行时。
- [Codex 协议](https://github.com/openai/codex/blob/3d86e43b075adeba2193ec5c22ac92f55afd82e6/codex-rs/protocol/src/protocol.rs)和[会话元数据](https://github.com/openai/codex/blob/3d86e43b075adeba2193ec5c22ac92f55afd82e6/codex-rs/rollout/src/metadata.rs)（Apache-2.0）。区分用户输入、任务开始、会话来源和代理活动。保留显式线程边界。

- [ccusage 的 Codex 数据源](https://github.com/ccusage/ccusage/blob/cfc22251edab81172c27c128f41639394378f0d9/rust/adapters/codex/src/paths.rs)、[来源去重](https://github.com/ccusage/ccusage/blob/cfc22251edab81172c27c128f41639394378f0d9/rust/adapters/codex/src/aggregate/dedupe.rs)和[回放过滤](https://github.com/ccusage/ccusage/blob/cfc22251edab81172c27c128f41639394378f0d9/rust/adapters/codex/src/parser/replay_filter.rs)（MIT）。借鉴活动与归档分开查找和来源核对，继续使用 ForkGauge 的双源核算，未引入 Rust 运行依赖。
- [CodeBurn 0.9.29 的 Codex 适配](https://github.com/getagentseal/codeburn/blob/2dac5e8a1f37cf90dcdb1bdacf9441045bc7b03b/src/providers/codex.ts)和[分叉处理](https://github.com/getagentseal/codeburn/blob/2dac5e8a1f37cf90dcdb1bdacf9441045bc7b03b/src/codex-fork-replay.ts)（MIT）。只取规定层级的项目字段。无法直接归属的继承用量先排除，保留已有独立只读适配器。
- Token Harness 0.1.36 的[项目标识](https://github.com/giuliastro/token-harness/blob/cfa97a0051853603a8e2e40da69f09f52befe393/packages/core/src/metrics/attribution.ts)、[事件协议](https://github.com/giuliastro/token-harness/blob/cfa97a0051853603a8e2e40da69f09f52befe393/packages/core/src/metrics/events.ts)和[指标查询](https://github.com/giuliastro/token-harness/blob/cfa97a0051853603a8e2e40da69f09f52befe393/apps/cli/src/commands/metrics.ts)（Apache-2.0）。沿用公开归属格式和版本 1 事件语义，不执行自动发现的第三方程序，不复制工具源码。
