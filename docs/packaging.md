# 生成和核对试用包

使用 PowerShell 7.2+。从项目根目录运行。打包脚本只向本机 `private/` 输出 ZIP 和同名的 `.sha256`，不上传、不签名。每个包都含一个 `ForkGauge` 顶层目录。

## 统一版

使用下方完整构建输入，执行 `pwsh -NoProfile -File scripts/package.ps1 -SideBySide -Batch alpha13`，再加 `-VerifyOnly` 核对。使用未占用的批次名。项目用量授权独立于模型连接。旧版分包保留作历史参照。

开箱脚本在新建的合成配置中核验多选授权、计时器自动切换、编辑中保护、手动固定、历史、活动与归档去重、同名项目隔离、未外发正文计数、重启恢复、不同启动目录、暂停和单独撤销。测试副本会生成文件，请将干净交付目录与测试目录分开。

可在空解压副本上执行下方开箱脚本。脚本只有在能独占两个回环端口时才做本机匹配的模拟测试，任一端口被占即跳过，不会查询用户正在使用的模型服务。

## 仅源码

准备 Node.js 22 或更高版本。先执行测试，再调用打包脚本。

```powershell
node --test
node cli.mjs bench --zh
pwsh -NoProfile -File scripts/package.ps1 -SourceOnly -Batch review
pwsh -NoProfile -File scripts/package.ps1 -SourceOnly -Batch review -VerifyOnly
```

源码包包含 CLI、桌面源码、测试、合成数据、文档和 Skill 预览。未附带运行时或编译产物。ForkGauge 自有代码采用 [MIT](../LICENSE)。随包依赖保留各自许可。

## Windows x64 便携包

准备 .NET Framework 4.8、PowerShell 7.2+、可用的 Windows 桌面环境。运行时固定为 [Node.js 26.15.1 win-x64](https://nodejs.org/dist/v26.15.1/win-x64/node.exe)。从 [官方校验表](https://nodejs.org/dist/v26.15.1/SHASUMS256.txt) 核对 win-x64/node.exe。将 [对应发行版 LICENSE 原始字节](https://raw.githubusercontent.com/nodejs/node/v26.15.1/LICENSE) 按原样保存在 `private/node-v26.15.1-LICENSE.txt`。不要更改换行或编码。脚本不会下载运行时、许可或其他工具。

```powershell
node --test
node cli.mjs bench --zh
pwsh -NoProfile -File scripts/package.ps1 -Batch trial
pwsh -NoProfile -File scripts/package.ps1 -Batch trial -VerifyOnly
```

可通过 `-NodePath` 和 `-NodeLicense` 明确指定本机文件。脚本固定了两个文件的 SHA-256 值，打包时还要求 Node 数字签名有效。编译用的 Node 须在标准安装目录或 PATH 中。WPF 离屏检查和编译分别生成开发目录下的 DesktopCheck.exe 和 ForkGauge.exe。开始前请关闭旧程序。便携包内的 ForkGauge.exe 未签名，Node 的签名只针对 Node。

另备 [Magpie 0.1.7651 官方发行版](https://github.com/yetone/magpie/releases/tag/v0.1.7651) 的 `magpie-windows-amd64.exe`，保存为 `private/magpie-0.1.7651/magpie.exe`，或用 `-GatewayPath` 指定构建输入。打包和启动时均核对固定 SHA-256 `df23042c7e6a0205ca5b6dc3cf5dc1792c01d77d6a904ed7a46fec1cb2b4576a`。随包附上 desktop/Magpie-LICENSE.txt。只打包程序与许可，不复制任何账号、设置或缓存。纯源码包不附该二进制文件。

## 离线计数与工作流对照

计数代码从已校验的 gpt-tokenizer 4.1.2 的 ESM 目录选择 o200k_base 所需模块并保留许可，见 [来源与取舍](toolbox.md)。不运行安装脚本，不在启动时联网拉取。打包前以固定 SHA-256 核对 files.json 和每个列出的文件。编译器生成的查找表类型名只在与本次 PE 的模块标识完全相符、只出现一次时单独处理。其他 UUID 仍按原规则拦截。

可在 Windows 用以下命令从可信的旧、新程序集复核工作流。请使用新的输出目录。脚本仅调用静态本机规则及分项解析，使用本项目导入项、发行清单、待办和本地 TAP 日志。每项预热一次、运行 31 次，不启动模型或网关。

```powershell
node --test --test-reporter=tap > private/check.tap
node scripts/check-workflow.mjs "旧版/ForkGauge.exe" "新版/ForkGauge.exe" private/check.tap private/check-result
```

## 复核

在 Windows 上另解压一份测试副本。运行 `node scripts/check-direct.mjs "测试副本/ForkGauge"`，目录内应有正式程序和 app。脚本只在该副本添加测试程序和临时空个人目录。使用正式 WPF 程序集、随包运行时、真实内置网关和回环模拟供应商，验证本机待办、ChatGPT 登录说明与返回、管理页、本机密钥、重启、路由组、次数限制、进程退出、交接、手填模型和计量。网关可在后台刷新公开目录。默认不发起登录，不打开浏览器，不向外部模型发送任务。另建只放正式 EXE 的目录可用同一脚本核验单文件模式。

开发目录中的旧程序正在使用时，可为打包和后续 `-VerifyOnly` 两次命令都加上 `-SideBySide`。它在该目录构建 `ForkGaugePreview.exe`，保留原有 `ForkGauge.exe`。便携包内入口仍为 `ForkGauge.exe`。不同版本请分别解压。

- 指定新的 `-Batch` 名称可保留上次产物。不指定时写入 `private/`。拒绝覆盖已有分发包。
- 每份 ZIP 根据固定文件清单创建。脚本排除真实记录、个人交接、环境文件和诊断目录，并拒绝意外的用户路径、常见敏感标记及非合成 UUID。新增文件须先人工核对，再更新清单。模式扫描无法保证所有个人数据都能识别。
- `-VerifyOnly` 将 ZIP 内每个文件的名称与 SHA-256 逐项对照本次构建目录，并核对旁边的校验文件。它适用于原构建目录未改变的情况。独立重新编译时，编译器可能写入新的元数据。
- 分发前在独立目录完整解压，用普通用户权限测试启动、示例、跟踪暂停、报告导入和关闭。不要将测试产生的文件再次封入包内。验收后仅将对应分发包提供给获准的试用者。
