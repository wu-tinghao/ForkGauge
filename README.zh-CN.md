# ForkGauge

[English](README.md) · [复算协议](docs/protocol.md) · [用量工具与实验索引](docs/toolbox.md)

ForkGauge 在本机体检 Codex 会话。它能标出重复读取、连续失败和超长工具输出，并附上可核查的日志行号和下一步建议。

**Windows x64** · [下载 ZIP](https://github.com/wu-tinghao/ForkGauge/releases/download/v0.2.0-alpha.13/ForkGauge-0.2.0-alpha.13-windows-x64.zip) · [SHA-256 校验文件](https://github.com/wu-tinghao/ForkGauge/releases/download/v0.2.0-alpha.13/ForkGauge-0.2.0-alpha.13-windows-x64.zip.sha256) · **EXE 未签名**

[各平台下载](https://github.com/wu-tinghao/ForkGauge/releases/tag/v0.2.0-alpha.13) · [隐私说明](docs/privacy.md) · [MIT 许可](LICENSE) · [自动检查](https://github.com/wu-tinghao/ForkGauge/actions/workflows/checks.yml)

## 三步体验

**命令行（Windows、macOS、Linux）**。安装 Git 与 Node.js 22 或更新版本。已下载源码包时，在解压后的 `ForkGauge` 目录直接运行最后一条命令。

```sh
git clone https://github.com/wu-tinghao/ForkGauge.git
cd ForkGauge
node cli.mjs demo --zh
```

示例会标出一次返回同样 2,200 字节的重复读取、连续三次失败，以及一次超长输出。报告同时列出对应行号，并将字节数和 Token 分开。可先体验，再决定是否查看自己的会话。

![ForkGauge 桌面体检界面，用合成会话展示记录行号、用量构成和重复读取线索](docs/images/session-audit.png)

**Windows x64 桌面体验**。需要 .NET Framework 4.8。核对 ZIP 的 SHA-256 后完整解压，保留 EXE 旁的 `app` 文件夹，再打开 `ForkGauge.exe`，点 **试用示例 → 查看体检**。可在下载目录运行 `Get-FileHash -Algorithm SHA256 "ForkGauge-0.2.0-alpha.13-windows-x64.zip"`，将输出的哈希与校验文件中的值比较。[构建说明](docs/packaging.md)

需要看真实项目时，点 **查找项目** 并勾选具体目录。项目监控按目录归属统计，折叠活动记录和归档副本。[查看多项目统计界面](docs/images/project-usage.png) · [项目统计口径](docs/project.md)

| 操作 | 数据边界 |
| --- | --- |
| 试用示例 | 使用内置合成数据，本机运行，无需模型账号。 |
| `doctor` | 在本机读取你指定的会话文件，输出线索和证据行号。 |
| 项目监控 | 发现项目时读取会话头，授权后在本机分析匹配记录，授权和数值历史受当前 Windows 用户保护。 |
| 模型连接 | 按需开启。发送前确认接收方和正文。所选服务可能按自己的策略保存数据。 |

撤销项目、保存位置和供应商退出方式见[隐私说明](docs/privacy.md)。反馈请在 [Issues](https://github.com/wu-tinghao/ForkGauge/issues) 使用合成输入。安全问题见[私下反馈方式](SECURITY.md)。

## 其他工具

桌面版还提供本机文本清洗、交接稿和可选模型分流。命令行可按明确假设比较工作流方案。参见[试用指南](docs/trial.md)和[桌面说明](docs/desktop.md)。

**同一件工作，什么时候值得开新会话？** 先用实际记录定位可核查的问题，再用任务依赖和一组明确假设比较做法。若某个假设改变就会推翻结论，报告会告诉你临界点。

私有开发预览。以下命令需要 Node.js 22 或更新版本。没有安装步骤、额外模型调用、遥测或后台服务。所有示例均为合成数据。

## 五分钟体验

在本目录依次运行。加 `--json` 可获取完整机器可读报告。

```sh
node cli.mjs demo --zh
node cli.mjs plan examples/workflow.json --zh
node cli.mjs bench --zh
node cli.mjs ledger examples/overlap.json --zh
node cli.mjs replay examples/paired.json --zh
node --test
```

第一条会定位三种可核查的现象。第二条展示实现和测试夹具可以同时推进，最终验证要等两者完成。示例中，复用每单位上下文的相对权重在 0–45‰ 时继续，46–360‰ 时开头交接，此后改为分段。权重是输入的情景假设，不能直接填缓存命中率。

`bench` 实际执行的是本地列表变换。12 个合成场景中有 48 次产物核验、4,012 次权重对照和 26 次漏传决定的反例。未运行真实模型。`ledger` 用 10、15、7 验证两个范围相交后只算 32。`replay` 展示总量少 230 tokens 的结论如何被移除一个样本推翻。

把分段搜索与每个权重点上最好的固定方案对照，9 个可比场景中有 6 个没有额外收益。其余 3 个只在部分权重下更优，且都来自同一个两步任务。详见[复算结果与限制](docs/evidence.md)。

## 分析自己明确选定的一次 Codex 会话

在**对应项目的工作目录**运行，替换两个文件路径。建议先从已完成、范围清楚的短会话开始。

```sh
node "/path/to/forkgauge/cli.mjs" doctor "/path/to/session.jsonl" --zh
node "/path/to/forkgauge/cli.mjs" doctor "/path/to/session.jsonl" --through 100 --json
node "/path/to/forkgauge/cli.mjs" advise "/path/to/session.jsonl" --zh
node "/path/to/forkgauge/cli.mjs" compare "/path/to/reference.jsonl" "/path/to/candidate.jsonl" --ref-accepted 3 --cand-accepted 6 --zh
```

`advise` 在计量可归属且上下文窗口可见时，给出「继续 / 考虑压缩后继续 / 考虑新会话交接」的受限建议及回本条件；证据不足时只显示「证据不足」。它不自动压缩、派工或切换模型。当确认存在同范围且内容相同的成功重复读取时，会额外给出一项「考虑本地脚本」备选及回本条件，用于计数、筛选或比对类步骤。并行仍需在 `plan` 中提供任务独立性与可行性信息。

`compare` 对两份已明确选择的会话做同标准对照：只需填写各自通过验收的项数，其余总量与计量状态自动读取。仅在两份会话用量均双源一致、总量可用且来源不同时，给出单位用量升降和「同样通过 N 项时总量最多多少 Token 才更省」的严格上限；一次对照不能证明变化由某个建议引起。

- 重读证据 `L5→L6→L7→L8` 依次指第一次调用、返回、下一次调用和返回。先看有没有独立复核的必要。若无需复核，下次只取变更段。
- 同一调用连续三次返回相同非零退出码和相同正文时，先查一个前置条件。命令结果过长时先取计数、匹配行或末尾错误。
- 未发现问题时，看有效配对数和识别读取数。低覆盖不能证明没有浪费。截断、修改或任务边界会限制判断。
- 体检输出不包含命令正文、文件名、会话标识或额度余额。它需要在内存中解析所选文件，不遍历目录、不执行日志内容、不写入报告。对外分享前仍请自行检查统计数据和行号。
- 旧版 `usage.mjs` 保留，可能含额度快照。用量、费用、订阅扣减各自独立。未知值用 `null` 或问号表示，输出字节不折算成节省量。

## 替换样例

参考 [复算协议](docs/protocol.md) 和 [任务图](examples/workflow.json)。使用匿名短标签描述资源和任务。`decision` 表示切换时必须传递的决定，`file` 表示允许从本地重新取得的资料。`time` 是自定义统一时间单位。只有确认脚本能满足同样验收条件时，才填写 `local` 的审查开销。

`plan` 只给建议，没有实际派工和压缩功能。`replay` 仅检查导入记录的一致性，无法独立核实用户填报是否真实。ForkGauge 采用 [MIT 许可](LICENSE)。
