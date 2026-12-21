<div align="center">

# TwinShift

**切换账号，接着上次的对话。**

Windows 上的 ChatGPT / Codex 双账号启动器 · 本地编译 · MIT

<img src="preview.png" width="410" alt="TwinShift 选择器，两个虚构账号及剩余额度圆环">

[快速安装](#快速安装) · [继续旧对话](#继续旧对话) · [常见问题](#常见问题) · [交给本地-AI-安装](#交给本地-ai-安装)

</div>

在同一台 Windows 电脑上保留两个登录状态。打开 TwinShift，选账号，查看额度，再决定是否切换。登录和任务仍在官方客户端里完成。

| 你想做什么 | TwinShift 怎么做 |
| --- | --- |
| 区分两个账号 | A 沿用默认目录，B 使用独立的登录和浏览器数据目录。首次登录后显示邮箱，默认用邮箱前缀和首字母。 |
| 切号前看额度 | 悬停圆环看剩余百分比，点击看套餐、重置时间和可用余额。额度来自官方 Codex 用量接口，具体字段因账号而异。 |
| 保护进行中的工作 | 检查本地任务和队列，向已确认的窗口请求正常退出，等待进程结束。遇到冲突、未知窗口或超时会停止。 |
| 用另一个账号继续本地工作 | 可选同步本地项目、对话、部分附件和桌面偏好，保留原对话 ID。两个账号直接打开同一份项目文件。 |

这是独立社区工具，与 OpenAI 无隶属关系。一次只运行一个桌面实例，手动选择账号。工具不自动轮换账号，不改变配额、账号权限或云端对话归属。请遵守服务条款和组织的数据管理要求。

## 快速安装

需要 **Windows x64、Windows PowerShell 5.1、.NET Framework 4.8、Python 3.12–3.14**。推荐 [Python 3.13](https://www.python.org/downloads/windows/)，只用标准库，无需 pip、Visual Studio 或 API Key。

1. 安装并打开 Windows 官方桌面应用，登录账号 A。使用默认的 `%USERPROFILE%\.codex`，不要在系统或用户环境中永久设置 `CODEX_HOME`。先完成任务，正常退出客户端。
2. [下载源码 ZIP](https://github.com/GADCA/TwinShift/archive/refs/heads/main.zip)，完整解压到自己的固定目录。也可以运行下面两行命令。

   ```powershell
   git clone https://github.com/GADCA/TwinShift.git
   cd TwinShift
   ```
3. 在含 `Install.ps1` 的目录打开 PowerShell，使用普通用户权限运行预检和安装。参数仅对本次 PowerShell 进程生效，不修改长期执行策略。

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -CheckOnly
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
   ```
4. 看到 `TwinShift installed` 后双击根目录的 **TwinShift.lnk**。选择「账号 B」并打开，在官方窗口中亲自登录第二个账号。完成后再次打开选择器，核对两行邮箱。若选择器暂时读不到邮箱，请在官方窗口确认账号。
5. 需要跨账号接着聊时，按下一节开启同步。只想切换登录状态，到这里就可以用了。可以把快捷方式复制到桌面，请保留安装目录。

**兼容范围**　已在应用包 `OpenAI.Codex_2p2nqsd0c76g0` 版本 `26.1215.5372.0` 做过安装与启动预检。客户端必须带有 `app\ChatGPT.exe`、`resources\codex.exe` 和 `resources\app.asar`。其他同名应用、网页版、单独的 CLI、macOS 和 Linux 不适用。安装检查会拒绝缺少关键组件的版本。

## 继续旧对话

**默认关闭同步。** 仅当两个账号都获准处理同样的全部本地内容时开启。开启后，已有及以后的本地会话都可能复制到另一边，包括归档记录、粘贴文本、命令输出、路径和部分生成图片，没有逐条选择。继续聊天时，官方客户端可能把上下文发送给当前账号使用的服务。个人账号与受限的工作账号请保持隔离。

1. 确认 A、B 都已登录过。结束任务，退出客户端和选择器，暂停会写入同一目录的 CLI、IDE 等工具。首次启用前，在私有位置备份 `%USERPROFILE%\.codex` 和 `%USERPROFILE%\.chatgpt-switcher`。备份可能包含登录信息，请勿上传。
2. 在安装目录运行下方命令。看到 `sync ON` 表示已开启。安装本身不会立即复制会话。

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -SyncHistory
   ```
3. 用 TwinShift 选 A，创建一条无敏感信息的本地测试对话，等回复结束。再用 TwinShift 选 B，找到原项目和对话，尝试继续。切回 A 检查新增回复。第一次打开项目时可能需要手动确认信任。
4. 想停止同步时，关闭选择器，重新运行**不带** `-SyncHistory` 的安装命令。已复制的数据会保留，删除一边的对话不会自动删除另一边。

同步在下一次通过选择器启动目标账号前运行。仅唤回同一账号的现有窗口时不会同步。直接点 Windows 任务栏或开始菜单的官方图标会绕过选择器。首次初始化若还没有数据库，先在两个账号各打开一次本地项目，再切换。

### 哪些内容会同步

- 同步普通本地项目清单、顺序、部分界面偏好，以及兼容的本地会话与分页记录。两个账号共用的磁盘文件只有一份，任一边编辑都会改变原文件。
- 历史同步依赖客户端内部格式，目前检查 `state_5.sqlite` 迁移版本 64、`thread_history_1.sqlite` 和 `.codex-global-state.sqlite`。遇到双方修改同一会话、未知结构或不支持的项目关联时可能停止。云聊天、远程工作区、全部附件和跨账号接续能力均不保证。
- 旧聊天可能引用 `openai_https`。只有当另一边使用项目中定义的标准 OpenAI HTTPS 配置且目标缺少同名配置时，才会备份后添加这个名称。已有同名项不会被覆盖。其他提供商、密钥、登录、默认模型、MCP 和信任设置各自独立。

### 可选共享自定义技能

完全退出客户端后运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\launcher\Skills.ps1`。默认把 A 的 `.codex\skills` 中包含 `SKILL.md` 的普通子目录以 Windows 目录联接方式提供给 B。可用 `-Source "C:\MySkills"` 指定本地技能库。跳过已有目录、链接和不符合命名规则的目录。只共享信任的技能，编辑或删除联接中的文件也会影响原件。给同一命令加 `-Undo` 可以解除该脚本登记的联接。

## 常见问题

| 现象 | 处理方式 |
| --- | --- |
| 找不到 Python | 安装 64 位 Python 3.13，或在安装命令末尾加 `-Python "C:\Python313\python.exe"`，替换成实际路径。 |
| 预检报找不到应用包 | 在 Windows PowerShell 运行 `Get-AppxPackage OpenAI.Codex`，核对包名和版本。若目录结构不同，请等兼容更新，不要复制其他版本的程序文件。 |
| B 检查失败 | 关闭选择器，检查 B 的 `home\config.toml` 顶层是否有 `cli_auth_credentials_store = "file"`。已有配置不会被安装器覆盖。不要复制 A 的登录文件。 |
| 原聊天显示「模型提供商不可用」 | 确认已开启同步，再用选择器重新启动目标账号。若仍提示，核对原对话的提供商名称，并在目标账号官方设置中配置获准使用的服务。 |
| 任务未结束或窗口仍在运行 | 先处理官方退出提示、排队项或托盘驻留。切换时不要抢焦点。工具看不到所有外部终端或未保存内容，不会强制结束客户端。 |
| 用量空白或已过期 | 重开选择器刷新。用量通过官方 [app-server](https://developers.openai.com/codex/app-server/) 查询。也可查看[官方用量页](https://chatgpt.com/codex/settings/usage)，先核对浏览器里的账号。 |
| 两端冲突、版本变化或同步中断 | 保留两端数据和备份。不要删 `history\pending.json`，不要手改数据库。关闭同步可以避免新的传输，但中断标记仍会阻止启动。先检查中断时的备份。 |

## 数据、回滚与卸载

| 位置 | 用途 |
| --- | --- |
| `%USERPROFILE%\.codex` | A 的默认配置和本地会话 |
| `%USERPROFILE%\.chatgpt-switcher\B\home` 与 `B\web` | B 的客户端数据与登录状态 |
| `%USERPROFILE%\.chatgpt-switcher` 下的 `display-*.json`、`profiles`、`backups` 和 `history` | 本地资料、用量、配置和历史备份。可能含私人信息，请勿提交到 Git 或贴到 Issue |
| 安装目录下的 `launcher` | 本地编译的启动器、Python 路径和同步开关。不要让其他用户修改这个目录 |

登录由官方应用完成。选择器调用随应用安装的本地程序查询两边的账号和额度，官方程序可能维护登录状态。切换器不替换两边的登录文件。两个目录属于同一个 Windows 用户，不能提供操作系统级别的访问隔离。

**回滚**　完全退出客户端及选择器后，在安装目录运行需要的那一行。示例目标为 B，A 则替换为 A。History 仅支持最近一次成功同步的目标端，后续修改可能导致回滚被拒绝。三条命令各自独立。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\launcher\Restore.ps1 B History
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\launcher\Restore.ps1 B Projects
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\launcher\Restore.ps1 B Desktop
```

**升级**　关闭客户端和选择器后运行 `git pull --ff-only` 或重新解压源码，按原模式重新安装。启用同步的用户记得保留 `-SyncHistory`。移动安装目录后请重新生成快捷方式。

**卸载**　关闭客户端和选择器后运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\launcher\Uninstall.ps1`。脚本移除本地启动器、仓库内匹配的快捷方式、运行路径、同步开关和已登记的技能联接。账号数据、历史备份和源码会保留。自行复制到桌面的快捷方式需另行移除。

## 开发与验证

Python 测试使用临时目录、模拟会话和精简表结构。C# 测试使用模拟窗口状态。以下命令不会登录或切换真实账号。

```powershell
python -B -m unittest discover -s launcher -v
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\launcher\Build.ps1 -Tests
.\launcher\PickerTests.exe --logic
```

欢迎提交兼容性反馈。只需提供应用包版本、Windows 和 Python 版本、脱敏后的错误提示及复现步骤。预览图使用虚构账号。项目源码采用 [MIT 许可证](LICENSE)，不分发官方客户端及其资源。

## 交给本地 AI 安装

复制下面这一句话给有本地终端权限的 AI 助手。登录、验证码和跨账号数据授权由你本人完成。

> 请从 https://github.com/GADCA/TwinShift 获取源码，先阅读 README 和安装脚本，在我的 Windows 电脑上检查兼容性并按需安装依赖，以普通用户运行预检和安装，验证 TwinShift 快捷方式与 A/B 检查结果，保留已有数据并让我亲自登录两个账号，说明同步范围并在我明确同意且已备份后才开启 -SyncHistory，最后引导我用无敏感内容的测试对话验证切换和接续，全程不要读取或上传我的密钥、登录文件和聊天内容。
