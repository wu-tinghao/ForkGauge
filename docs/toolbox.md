# AI 编程用量工具与可复现实验索引

2026-12-27 核对。工作台支持下表中的五种报告。五种报告的生成工具不随试用包分发。alpha.8 统一为一个 Windows x64 便携包，附带 Magpie 网关和 Node 运行时，启动时不开服务。

## alpha.12 实现依据

[多项目自动切换与核算](project.md)记录 CodexBar 按目录归属的索引方式与 Codex 上游的用户输入事件。一次核对全部已选目录的会话首行，按项目独立计量。后台写入、子代理和归档回放不触发切换。

## alpha.11 实现依据

[项目自动分析](project.md)记录 2026-12-28 核对的 ccusage、CodeBurn、Token Harness 源码与版本。按项目归属过滤，再按会话、请求和操作去重。与直接运行本机报表工具的全项目权限分开。

## alpha.10 实现依据

[Codex 额外输入与可验证的减量](overhead.md)记录 2026-12-28 核对的网关与 CLI 版本、上游请求构造、CLIProxyAPI、LiteLLM、RouteLLM、codex-replay 和 codex-trace 的相关实现、许可证及取舍。保留既有 Node、Magpie 和分词器版本，未引入额外模型。

## alpha.9 实现依据

沿用 alpha.8 已验证的 Magpie、Node、Ollama 和 LM Studio 版本及安装方式。本轮只核对下列增量。

| 组件 | 用在哪里 | 复用与限制 |
| --- | --- | --- |
| [Windows App SDK 包定位](https://github.com/microsoft/WindowsAppSDK/blob/main/dev/Deployment/DeploymentManager.cpp) · [MIT](https://github.com/microsoft/WindowsAppSDK/blob/main/LICENSE) | [查询当前用户安装包](https://learn.microsoft.com/en-us/windows/win32/api/appmodel/nf-appmodel-getpackagesbypackagefamily)与[取得注册路径](https://learn.microsoft.com/en-us/windows/win32/api/appmodel/nf-appmodel-getpackagepathbyfullname) | 调用系统 API 获取指定发行方的官方 Windows 包路径。只在授权范围下发现程序，状态由官方 CLI 返回。未集成其他 OAuth、密钥读取或 App SDK 运行时。 |
| [Ollama 模型类型](https://github.com/ollama/ollama/blob/main/api/types.go) · [MIT](https://github.com/ollama/ollama/blob/main/LICENSE) | [运行清单](https://docs.ollama.com/api/ps)与安装清单比对 | 只将同名且摘要一致的已安装候选标记为已加载。运行目录缺失或超时不新增候选。 |
| [llama.cpp 服务端](https://github.com/ggml-org/llama.cpp/blob/fd36a77cf9f29abaabf0ab43dbd0667110077e15/tools/server/server-context.cpp#L6093-L6183) · [MIT](https://github.com/ggml-org/llama.cpp/blob/fd36a77cf9f29abaabf0ab43dbd0667110077e15/LICENSE) | [服务属性和 OpenAI 兼容目录](https://github.com/ggml-org/llama.cpp/blob/fd36a77cf9f29abaabf0ab43dbd0667110077e15/tools/server/README.md) | 单独允许后查 8080 的 GET /props 与 /v1/models。仅支持信息齐全的单候选。不记录路径、下载权重或启动服务。目录无法证明第三方服务内部行为。 |
| [TextFieldParser 实现](https://github.com/dotnet/runtime/blob/v8.0.0/src/libraries/Microsoft.VisualBasic.Core/src/Microsoft/VisualBasic/FileIO/TextFieldParser.vb) · [MIT](https://github.com/dotnet/runtime/blob/v8.0.0/LICENSE.TXT) | CSV、TSV 解析复用 Windows .NET Framework 4.8 自带的 Microsoft.VisualBasic.FileIO | 对照公开实现，使用目标系统自带程序集。业务层限定表头、记录形状和输出上限，未引入电子表格引擎。 |
| [gpt-tokenizer 4.1.2](https://github.com/niieani/gpt-tokenizer/blob/785c2695acbda31ae31ef8ab6343bcd7f1dde72f/src/GptEncoding.ts) · [MIT](https://github.com/niieani/gpt-tokenizer/blob/785c2695acbda31ae31ef8ab6343bcd7f1dde72f/LICENSE) | [发行包](https://registry.npmjs.org/gpt-tokenizer/4.1.2)中的 o200k_base 模块和许可，按 [OpenAI tiktoken](https://github.com/openai/tiktoken) 的对应编码复算旧正文 | 核对 npm SHA-512 完整性后，仅保留 ESM 入口所需的 23 个模块和许可，未运行安装脚本。随包 files.json 记录各文件 SHA-256。与手写估算相比可直接复用公开词表和分词逻辑。计数不涵盖服务封装。 |
| [Magpie 的 Codex 请求适配](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/codex_request.go#L636-L672) · [MIT](https://github.com/yetone/magpie/blob/v0.1.7651/LICENSE) | 同网关同名文本通道可另选预览，保留默认 Codex 路径 | 不更改基础指令、上游推理参数或账号配置。约 3,600 Token 是合成样本输入减去正文估算。只按实际回执比较，未确认切换后降幅。 |

## alpha.8 自动处理

明确的待办整理、逐行去重、删除空行和行数统计用本机规则完成。需要模型时，先按当前窗口的权限检查本机模型。只有本机未匹配且允许检查已有账号时，才检查已授权的 ChatGPT、官方 Codex 默认登录、已配置的内置网关和外部 Magpie 的本机默认端口 3425。记住的账号来源优先，找到候选即预览，确认后才发送。

沿用本机官方 CLI 的 [Codex 登录状态检查](https://github.com/openai/codex/blob/main/codex-rs/cli/src/login.rs#L533-L579)（Apache-2.0）。执行 `codex login status` 只看退出码，丢弃标准输出和错误输出，避免展示账号信息。无需另装登录组件，不复用网页 Cookie，不代替用户登录。已登录仍需核对默认账号和模型权限。

## alpha.8 本机接口匹配

2026-12-27 定向核对 [Ollama 类型定义](https://github.com/ollama/ollama/blob/main/api/types.go)、[远程模型处理](https://github.com/ollama/ollama/blob/main/server/routes.go)、[OpenAI 兼容目录](https://github.com/ollama/ollama/blob/main/docs/openapi.yaml)和 [MIT 许可](https://github.com/ollama/ollama/blob/main/LICENSE)。另一端使用 [LM Studio v1 模型清单](https://lmstudio.ai/docs/developer/rest/list)和[兼容模型目录](https://lmstudio.ai/docs/developer/openai-compat/models)。对照 [LM Studio JS SDK 许可](https://github.com/lmstudio-ai/lmstudio-js/blob/main/LICENSE)。沿用 .NET HTTP 客户端做协议适配，不引入 SDK、服务、权重或额外进程。适用范围按接口字段判断，未验证实际用户的服务版本。仅回环合成端点完成回归，不能据此确认真实模型加载或推理速度。

## alpha.8 独立网关

- 手动登录复用同一 MIT 发行件的[管理接口](https://github.com/yetone/magpie/blob/v0.1.7651/internal/gui/providers.go#L5308-L5347)和 [ChatGPT 账号通道](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/chatgpt_api.go#L972-L999)。上游进程生成授权地址、处理回调及令牌，桌面只校验登录地址、打开浏览器、轮询状态及读取模型。该通道[构造请求](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/chatgpt_api.go#L778-L830)时沿用应用指令。目录可能[补入其他 GPT 型号](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/chatgpt_api.go#L645-L663)，列出不保证有调用权限。
- [关闭账号发现](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/signin.go#L267-L271)也会阻止主动登录，因此单设 ChatGPT-1 配置，清空继承环境并隔离主目录，用 [MAGPIE_NO_KEYCHAIN](https://github.com/yetone/magpie/blob/v0.1.7651/internal/settings/accounts.go#L41-L52) 禁用系统凭据库。原有 Gateway-1 继续禁用账号发现。无需引入额外 OAuth 库或读取现有客户端凭据。

- 复用 [Magpie v0.1.7651 官方 Windows x64 程序](https://github.com/yetone/magpie/releases/tag/v0.1.7651)及 [MIT 许可](https://github.com/yetone/magpie/blob/v0.1.7651/LICENSE)。使用上游 [独立网关与本机管理页](https://github.com/yetone/magpie/blob/v0.1.7651/internal/cli/web_cli.go#L226-L277)，保留账号管理、模型目录、路由组和按密钥限额。由工作台负责独立配置、回环地址、进程生命周期和发送确认。这样无需复制 Go 的内部实现或另外安装服务。
- 参考 [配置目录](https://github.com/yetone/magpie/blob/v0.1.7651/internal/appdir/appdir.go#L265-L275)、[本机访问验证](https://github.com/yetone/magpie/blob/v0.1.7651/internal/gateway/localkey.go)和[网关限额](https://github.com/yetone/magpie/blob/v0.1.7651/internal/budget/budget.go)。工作台另设单窗口首页发送上限。模型调用次数和网关回执分开统计。
- 查阅 [Microsoft Recognizers Text](https://github.com/microsoft/Recognizers-Text) 的中文日期提取及 MIT 许可。这里只保留日期原文和逐条待办，无需日历解析。沿用 .NET 正则，只对能逐段匹配的短文本提供本机整理。

## 已接入的只读接口

| 项目与许可 | 核对位置 | 使用边界 |
| --- | --- | --- |
| Agent Office · MIT | [codex_usage.py](https://github.com/kjwlegend/agent-office/blob/7e0d773468fc32e7f66fbf5bdb246858c63a3301/codex_usage.py) | 导入 `report --format json` 的分组行和合计，无需 Python 服务 |
| ccusage · MIT | [Codex JSON](https://github.com/ccusage/ccusage/blob/cfc22251edab81172c27c128f41639394378f0d9/rust/adapters/codex/src/report/json.rs) | 导入 `ccusage codex daily --json`，与 Agent Office 逐日核对 |
| CCAM 2.5.1 · MIT | [analytics](https://github.com/hoangsonww/Claude-Code-Agent-Monitor/blob/d0af34a68472921bd7e1689a67d2e2a1702800aa/server/routes/analytics.js) | 仅导入现有 `/api/analytics` 的 JSON，不读取完整数据库备份 |
| CodeBurn 0.9.29 · MIT | [上游版本](https://github.com/getagentseal/codeburn/tree/2dac5e8a1f37cf90dcdb1bdacf9441045bc7b03b) | 导入或经确认运行 `report --provider codex --period today --format json` |
| Token Harness 0.1.36 · Apache-2.0 | [上游版本](https://github.com/giuliastro/token-harness/tree/cfa97a0051853603a8e2e40da69f09f52befe393) | 导入或经确认运行 `metrics --since 7d --read-only --json` |

前三种按已核对的输出格式和合成样本验证，后两种还使用了本机对应版本与合成目录。未对接远程账号。不同工具的消耗可能重合，禁止直接求和。ForkGauge 只接收必要字段，不复制这五个工具的实现。

## alpha.7 模型直连

- 实测环境为 Magpie 0.1.7651。核对同版本 [Codex 适配器](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/account.go#L1494-L1498)和[请求构造](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/codex_request.go#L554-L570)。普通聊天经此通道转发时可能带上基础指令。保留网关的身份与指令处理，优先减少可合并的重复调用。[词表映射](https://github.com/openai/tiktoken/blob/main/tiktoken/model.py)和[编码定义](https://github.com/openai/tiktoken/blob/main/tiktoken_ext/openai_public.py#L95-L120)仅供离线复核，未把词表或分词器加入便携包。

- [Magpie 集成接口](https://github.com/yetone/magpie/blob/cf568b9dbca0a2e3d15e08983d6227859ddda800/docs/integrating.md)（MIT），同时核对 [网关限额实现](https://github.com/yetone/magpie/blob/cf568b9dbca0a2e3d15e08983d6227859ddda800/internal/gateway/key_limit.go)。沿用本机模型目录、路由组和限额，按请求隔离会话，不读取配置、日志或保存的密钥。
- [OpenAI .NET 客户端](https://github.com/openai/openai-dotnet/blob/9a77d0bc990b2a6d0be78e6019fc8a896d3830a3/OpenAI/src/Custom/Chat/ChatClient.cs)（MIT）。只需模型目录与 Chat Completions 文本接口，沿用 .NET Framework 内置 HttpClient，保留无 NuGet 构建。原生 Codex 复用下述 CLI。

## alpha.6 桌面操作

- [RTK 0.49.0 日志命令](https://github.com/rtk-ai/rtk/blob/71ee8894753c3069f1d7170af8018e20cae2e998/src/cmds/system/log_cmd.rs)（[Apache-2.0 与版本](https://github.com/rtk-ai/rtk/blob/71ee8894753c3069f1d7170af8018e20cae2e998/Cargo.toml)）。参考重复计数、错误优先和结果变长时回退。上游会记录统计并归一化某些编号。这里需要原行号和准确区分不同错误码，因此仅在窗口内比较遮盖后的整行，不嵌入 Rust、不装钩子。
- [OpenAI Codex CLI](https://github.com/openai/codex/blob/2c3aa99b28a441c46d5ccff3deb0e794d7cef93b/codex-rs/exec/src/cli.rs)（Apache-2.0）。直接调用用户已有的可执行文件，复用 [JSONL 事件](https://github.com/openai/codex/blob/2c3aa99b28a441c46d5ccff3deb0e794d7cef93b/sdk/typescript/src/events.ts)和[消息阶段](https://github.com/openai/codex/blob/2c3aa99b28a441c46d5ccff3deb0e794d7cef93b/sdk/typescript/src/items.ts)。本机 0.180.0-alpha.5.1 核对命令帮助和开关，离线模拟两个进程。采用先执行、再独立复核，每次另行确认，不分发 CLI 或替用户登录。其他版本若不支持参数，可复制任务并粘贴结果。

## 个人怎么选

先挑一个有明确验收结果的已完成任务。只处理自己有权查看的记录，先确认是用量增加、长工具输出、来回复核，还是额度重置时间不合适。一次只改变一项做法，保留失败和返工。

| 需求 | 优先看 | 用法和边界 |
| --- | --- | --- |
| 快速看 Codex 按日或会话的历史趋势 | [ccusage](https://github.com/ccusage/ccusage) · MIT | 已安装时可从 `ccusage codex daily --offline` 开始。先确认读取范围。估算价不能替代订阅扣减。 |
| 确认哪次操作导致会话变长 | [OpenTab](https://github.com/hamidi-dev/opentab) · MIT 或 [CodeBurn](https://github.com/getagentseal/codeburn) · MIT | 前者沿时间线查看工具与文件操作，后者支持多来源分析和优化提示。部分规则偏向 Claude。涉及正文和配置时先检查读取边界。 |
| 复核额度与重置时间 | [CodexBar](https://github.com/steipete/CodexBar) · MIT | 主界面面向 macOS、Linux。部分数据源复用登录状态，可能涉及凭证。只需要离线日志计数时可跳过。 |
| 避免终端长输出进入上下文 | [RTK](https://github.com/rtk-ai/rtk) · Apache-2.0 | 有 Windows 支持。先用单条命令试读，保留原始错误以便回看。自动改写命令、模型管线和全局钩子需另行评估。 |
| 本地索引和复用长结果 | [Context Mode](https://github.com/mksglu/context-mode) · [Elastic License 2.0](https://github.com/mksglu/context-mode/blob/main/LICENSE) | 提供本地执行和检索。会引入插件、存储和工具边界。只作独立候选，不作为可自由再分发的依赖。 |
| 识别重复探索和失败循环 | [TokenEconomizer](https://github.com/microsoft/TokenEconomizer) · MIT | 检查微技能和循环判断。留意安装方式、持久化内容与可选模型判断。 |
| 追踪 Codex 任务和子任务 | [Codex Run Budget](https://github.com/easyvibecoding/codex-run-budget) · MIT | 关注请求回执、任务树和预算统计。用户定义预算、平台硬限额和订阅扣减分开核实。 |
| 判断会话恢复成本 | [optimAIzr](https://github.com/blendbunjaku/optimaizr) · MIT | 关注缓存失效和继续对话的代价。拦截类功能有宿主限制，先核对 Claude 与 Codex 差异。 |
| 筛选仓库背景和找出浪费信号 | [Prismo](https://github.com/shanirsh/prismodev) · MIT | 先读评估协议和只预览选项。修复命令可能写入文件，模型对照可能产生消耗。 |
| 比较输出过滤和跨会话记忆 | [token-optimizer-mcp](https://github.com/ooples/token-optimizer-mcp) · MIT | 同时看检索遗漏、重读与合格率。优先核查实际工作负载是否匹配作者的实验。 |
| 核对交接时该保留什么 | [context-handoff](https://github.com/timyeou1234/context-handoff) · MIT 与 [agent-thread-tools](https://github.com/zenzig/agent-thread-tools) · MIT | 关注接续时机、恢复和验收。某些模式会增加钩子或模型调用。 |

**最省事的起点**是先在一份已选会话中复核最贵的重复操作。若输出过长，先只保留失败用例、匹配行和关键差异。若反复重读同一背景，先留行号和版本依据。若只是想知道每周还能用多久，优先查服务商的额度窗口。不要把一串有重叠功能的插件同时装上。

## 做同标准对照时值得读的实现

下表固定到本次查看的公开提交。仅参考设计和评估方法，无代码拷贝。部分原项目会调模型、运行评测脚本或改写配置。

| 项目与许可 | 直接证据 | 复用取舍 |
| --- | --- | --- |
| [Prismo](https://github.com/shanirsh/prismodev) · MIT | [配对任务与抽样区间](https://github.com/shanirsh/prismodev/blob/dbd2220a177dd0ca5a44afe8c502be4ddf2e0a7f/lib/prismo-dev/evaluation.js) | 学习按独立任务配对。默认不运行带模型的干预试验。 |
| [CodeBurn](https://github.com/getagentseal/codeburn) · MIT | [优化规则](https://github.com/getagentseal/codeburn/blob/2dac5e8a1f37cf90dcdb1bdacf9441045bc7b03b/src/optimize.ts) | 优先直接用它做成熟的多来源回顾，ForkGauge 只处理单个明确选择的文件。 |
| [SquidAgent](https://github.com/tmllab/2026_NeurIPS_SquidAgent) · MIT | [逐层调度](https://github.com/tmllab/2026_NeurIPS_SquidAgent/blob/78ffda054c17a6bb8e76d94bfdd50f9d08cca732/squidagent/scheduler.py) | 可借鉴串并行与协调开销判断。执行器依赖不同宿主和工作流，当前不自动派工。 |
| [Co-Coder](https://github.com/Flitternie/CoCoder) · Apache-2.0 | [图分区](https://github.com/Flitternie/CoCoder/blob/64fddee20db2b7ec992fa7e0f5b088fb9147a0fa/code_team/cohesionbase/partition/clustering.py) | 适合研究更复杂的分区。当前固定顺序与人工声明的资源只覆盖小问题。 |
| [Codex AgenTeam](https://github.com/yimwoo/codex-agenteam) · MIT | [标准任务、证据及结果归集](https://github.com/yimwoo/codex-agenteam/blob/ace9ec92cbac78246701af8d25e362ce75d15788/runtime/agenteam/benchmark.py) | 可借鉴基准协议。比较组织方式时，模型、推理档位、设置和验收需要配对固定。 |
| [Agent Context Benchmark](https://github.com/iannuttall/agent-context-benchmark) · MIT | [运行器和单独评分](https://github.com/iannuttall/agent-context-benchmark/blob/ffde1e5d8eb75c3191f2505b8196154202e5e888/src/cli.mjs) | 接续、压缩和交接任务适合作为未来外部对照。必须单独确认真实模型和成本条件。 |
| [Handoff Debt](https://github.com/anjilab/agent-handoff-debt) · MIT | [冻结状态的研究设计](https://arxiv.org/abs/2606.02875) 与 [运行报告](https://github.com/anjilab/agent-handoff-debt/blob/7ae51d0b8e9d0d85c4326dc7eab4bcd9de560e78/src/handoff_debt/reporting.py) | 学习把恢复成本与实际测试并列。其结果不能直接转成另一种账号的节省率。 |
| [Quartermaster](https://github.com/narehart/quartermaster) · MIT | [实验记录](https://github.com/narehart/quartermaster/blob/540f0fe77889c8ac878ca5b2c4c60a747a311d73/bench/docs/CAMPAIGN_WRITEUP.md) 与 [计费维度](https://github.com/narehart/quartermaster/blob/540f0fe77889c8ac878ca5b2c4c60a747a311d73/bench/swebench_live/metrics.py) | 学习预先登记试验、按合格成果计量、保留失败结果。不要未经允许更改宿主设置。 |
| [AWS sample-agent-cost-bench](https://github.com/aws-samples/sample-agent-cost-bench) · MIT-0 | [运行入口](https://github.com/aws-samples/sample-agent-cost-bench/blob/22ee6ed9f2a8b287e7201110ebaa16d3abfccc3d/run.sh) | 适合多工具真实对照，执行成本和环境要求高于本地合成回归。 |

## 会改变结论的研究

- [OrchBench](https://arxiv.org/abs/2607.25656) 已经对任务依赖、上下文上限、跨智能体传输和保留比例做确定性模拟。用它检验离线方案有没有真正超过模拟基准。
- [TurnCost](https://arxiv.org/abs/2610.15093) 分析代理循环、缓存与委派临界点。只盯最大输出容易漏掉回合数。
- [Context Has a Price](https://arxiv.org/abs/2611.22238) 展示删除历史在不同缓存条件下可能产生相反效果。必须保留缓存、调用次数及完成质量。
- [CADOC](https://arxiv.org/abs/2609.37012) 研究何时批量替换上下文对象以平衡等待与缓存重建。与工作切分的目标有交集。
- [CompactionBench](https://www.microsoft.com/en-us/research/publication/benchmarking-long-horizon-agent-context-compaction-with-compactionbench/) 和 [AutoCompact](https://arxiv.org/abs/2610.02163) 都适合审查压缩后的任务连续性。

这份清单没有复现第三方节省率。项目页面、许可证和功能会变动，正式引入前仍需对选定版本复核。
