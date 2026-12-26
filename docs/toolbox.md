# AI 编程用量工具与可复现实验索引

2026-12-26 核对。这里收集的是独立项目和研究资料。ForkGauge 没有内置、安装或运行这些工具。许可按各项目公开文件或仓库元数据记录，具体版本可能变化。统计输出、压缩输入和提高合格交付量是三个不同问题。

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
