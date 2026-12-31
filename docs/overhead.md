# Codex 额外输入与可验证的减量

## 如何核算请求合并前后的差额

以下是用于验证计算的合成数据。固定的 3,600 Token 差额来自示例设定。公开目录中同名模板的估算值为 3,552 Token，实际服务端指令取决于路由和账号配置。

|合成样本|正文估算|服务输入|缓存输入|未缓存输入|输出|总量|
|---|---:|---:|---:|---:|---:|---:|
|短提示甲|49|3,649|3,200|449|51|3,700|
|短提示乙|51|3,651|3,300|351|69|3,720|
|短提示合并甲乙|82|3,682|3,300|382|118|3,800|
|短提示甲复测|49|3,649|3,300|349|91|3,740|

甲乙单独提交共 7,420 Token，合并一次为 3,800，相差 3,620。其中缓存输入相差 3,200，未缓存输入相差 418，输出相差 2。复测行单独比较。实际费用取决于费率和账单。

## 从请求到上游

1. 工作台给网关的 Chat Completions 请求只有所选模型名、非流式选项和一条用户消息。每次单独生成会话标识。Magpie v0.1.7651 [解析聊天请求](https://github.com/yetone/magpie/blob/v0.1.7651/internal/gateway/gateway.go#L14569-L14580)，按目标协议[构造 Responses](https://github.com/yetone/magpie/blob/v0.1.7651/internal/gateway/gateway.go#L14691-L14698)，[转发前](https://github.com/yetone/magpie/blob/v0.1.7651/internal/gateway/gateway.go#L12895-L12900)再做[账号适配](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/account.go#L394-L400)。
2. [Codex 账号](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/account.go#L1494-L1499)经 codexBody 处理。[指令来源](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/codex_request.go#L554-L570)依次为账号已保存的模型列表、CLI 缓存、[内置公开目录](https://github.com/yetone/magpie/blob/v0.1.7651/internal/codexcat/codex_instructions.json)。[普通请求](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/codex_request.go#L636-L673)会补入基础指令。单换 Responses 接口或另加一段简短系统提示不能保证去除它。完整前缀去重与 Responses Lite 处理针对相应的请求结构。[额外字段](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/extrabody.go#L70-L74)也保留了 instructions。
3. [默认缓存键](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/codex_request.go#L771-L786)的计算包含第一条用户输入。前缀命中只改变缓存量。工作台保留会话隔离，不拼接历史来争取命中。Magpie [另一个已核对版本](https://github.com/yetone/magpie/blob/b00d46b45248619fe26f56720880ae764ebcd5ac/internal/provider/codex_request.go)仍有这条指令路径。
4. 同名 [ChatGPT 文本路由](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/chatgpt_api.go#L778-L839)走 siwcBody，未见相同的基础指令注入。它使用[另一套连接](https://github.com/yetone/magpie/blob/v0.1.7651/internal/provider/chatgpt_api.go#L3-L17)。只有用户主动选择且目录列出同名模型，才会重新预览。模型名相同不能保证底层模型、推理设置、权限、质量或费率相同。没有新实测降幅。
5. 原生 Codex CLI 使用另一条路径。虽然 [官方源码](https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/core/src/config/mod.rs#L4408-L4417)接受自定指令文件，[配置说明](https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/core/config.schema.json#L9122)明确提示偏离推荐指令可能损害表现。保留 CLI 的原调用参数、默认指令、工具限制和只读边界。模拟差额不套用到原生 CLI、路由组、其他型号或本机模型。

## 复用成熟做法

|依据|取舍|
|---|---|
|[CLIProxyAPI 请求处理](https://github.com/router-for-me/CLIProxyAPI/blob/3fd0027da3ff6dd85e2f8d9e5d07a7c0e0908789/internal/runtime/executor/codex_executor_request.go#L891-L901)和[会话指令](https://github.com/router-for-me/CLIProxyAPI/blob/3fd0027da3ff6dd85e2f8d9e5d07a7c0e0908789/internal/runtime/executor/helps/codex_session_instructions.go#L285-L359)，MIT|该项目有自己的适配和逐轮关联规则。非增量请求仍可能重新携带基础内容。没有引入第二个常驻网关、共用会话或复制登录。|
|[LiteLLM 精确键](https://github.com/BerriAI/litellm/blob/af0e5fda2e66a4ff370a6217646ecf7d3aa39e63/litellm/caching/caching.py#L904-L950)，该文件适用 MIT|借鉴模型、请求参数和作用域一起匹配的做法。只在明确要求保留时暂存本窗口一份验收答复。使用系统自带 SHA-256，不装数据库或向量模型。|
|[RouteLLM 校准逻辑](https://github.com/lm-sys/RouteLLM/blob/0b64fdafe049e596a3f5657c219329f24af24198/routellm/calibrate_threshold.py#L43-L57)和[校准限制](https://github.com/lm-sys/RouteLLM/blob/0b64fdafe049e596a3f5657c219329f24af24198/README.md#L140-L151)，Apache-2.0|路由阈值与任务分布有关。没有同题质量数据时，不以短输入为由将已选型号替换为小模型。保留已有本机模型入口，不附带新权重。|
|[codex-replay 轮次解析](https://github.com/CarloWood/codex-replay/blob/16c7457fd558fcb9cb6b12636c87edabbcd8685e/src/parser.mjs#L522-L536)和 [codex-trace 会话汇总](https://github.com/PixelPaw-Labs/codex-trace/blob/1ef9acd37ad022f5de4d553d4cd4871c1ce1a019/src-tauri/src/parser/session.rs#L125-L179)，均为 MIT|参考按轮次投影与结束边界，复用工作台已有的两路计数核对。只把行号和数值带入草稿，不引入完整对话播放器或新的桌面运行时。|

## 离线复核

从源码包运行 `node scripts/check-overhead.mjs <Magpie-v0.1.7651-源码目录>`。脚本校验七个公开文件的原始字节散列，使用项目随附词表复算公开基础指令和三条示例正文，再校核合成计数。需要原始换行。路径应指向已核对的公开源码树，切勿指向账号目录。脚本不会下载、编译或执行上游代码。

判断新版本是否更优，应固定任务、正文和验收要求，比较两次完整成果的总输入、缓存、未缓存、输出、等待、复核和返工。预览减少的提交次数、离线估算和模拟网关的回执，只能证明各自对应的行为。本版未发起真实推理。
