# Privacy / 隐私说明

| Mode / 模式 | Reads / 读取 | Stores / 保存 | Network / 联网 |
|---|---|---|---|
| CLI `demo` and desktop demo / 合成示例 | Built-in synthetic data / 合成数据 | CLI prints its report. Desktop shows the sample in the window / 命令行打印结果，桌面仅在窗口显示示例 | None for the demo / 示例本身不联网 |
| CLI `doctor` / 单会话体检 | The file you explicitly select / 指定会话文件 | Report to stdout, with evidence line numbers. Save or share it only after review / 标出证据行号，输出经核对后再保存或分享 | None / 无 |
| Desktop project monitoring / 桌面项目监控 | Discovery reads session headers. After approval it analyzes matching Codex session files and may read matching Token Harness metrics and known project reports / 发现项目时读取会话首行，授权后分析对应会话，并检查匹配的本地指标和报告 | Local project grants and numeric history under `%LOCALAPPDATA%\ForkGauge`, protected for the current Windows user / 项目授权与数值历史受当前 Windows 用户保护 | Monitoring is local / 监控本身不联网 |
| Model connections and sends / 模型连接与发送 | Connection checks may query available models once allowed. A confirmed request sends the previewed model task to the chosen endpoint / 授权后可能查询模型清单，确认发送后把预览中的模型任务交给所选接收方 | This window holds task and result. Optional sign-in and gateway profiles are stored separately on this machine / 任务和答复留在窗口，主动登录和网关配置独立保存在本机 | A local server, gateway, or provider can receive and retain data according to its own settings. Native Codex may attach environment metadata and instructions / 所选服务可能按其规则记录数据，原生 Codex 可能附加指令和环境信息 |

Project approval and model connection permission are separate. Revoking a project stops reading it and removes its grant path. Its numeric history can be restored when reauthorized. Closing the window clears task state. It does not sign you out of provider accounts. Imports and one-time queries of third-party tools have separate controls.

项目授权与模型连接许可相互独立。撤销项目后停止读取并移除授权路径，重新关联时可恢复该项目的数值历史。关窗会清理任务状态，供应商登录需从连接设置单独退出。导入报告与一次性查询本机工具有独立入口。

Review output before sharing. Raw session files, the legacy `usage.mjs` output, screenshots of real projects, and gateway profiles may expose private paths, messages, account details, or credentials. Use the synthetic demo to report issues.

分享前请检查输出。原始会话、旧版 `usage.mjs` 的输出、真实项目截图和网关配置可能包含路径、消息、账号资料或凭证。反馈问题时优先用合成数据。

[Project data sources / 项目数据来源](project.md) · [Connection options / 连接方式](desktop.md) · [Security reporting / 安全反馈](../SECURITY.md)
