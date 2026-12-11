# Unlock — 规格说明 v1.0

> 状态：待评审（2026-12-11 定稿四项决策）。本文件是开发前的唯一契约，实现与本文件冲突时以本文件为准或先改本文件。

## 1. 定位与不变量

解决「文件/文件夹被占用，无法移动、删除、重命名」。用户在 Explorer 右键选中对象，子菜单里选动作，工具负责找占用方并执行。

不变量（任何版本都不能破）：

- **单 exe**：`Unlock.exe` 一个文件，无可执行依赖、无 app.config。
- **无驱动、无服务、无常驻、无托盘、无 COM 注册、无安装包**。
- **安装只写 HKCU**，全程不触发 UAC；只有「排到重启执行」这一步需要一次提权。
- **不联网**。
- **动作即授权**：重命名给定名称即执行；移动/删除先在窗口里确认（「移动」/「删除」），移动确认后才弹目录选择器。前置阻断只有 §6.1 的路径校验。
- 卸载 = 删目录 + 删三处挂载键与子菜单键。

## 2. 已定决策

| 决策 | 结论 | 理由 |
|---|---|---|
| 运行时 / UI | **.NET Framework 4.8 + WinForms，纯代码建控件** | 产物 ~60 KB，Win10 1903+/Win11 自带运行时；本机已实测 `net48` 可用 SDK 10 直接 `dotnet build`。WinForms 手绘足以支撑一个 400×320 的窗口，不必为此引入 MB 级框架 |
| 右键菜单位置 | **注册表 `HKCU\Software\Classes`，经典菜单** | Win11 一级菜单需要稀疏 MSIX + 签名证书 + in-proc COM，与「脚本即入口」冲突；接受 Win11 下点「显示更多选项」 |
| 「强制」的力度 | **选中动作即授权，不设二次确认；窗口只展示占用方与结果** | 右键点「强制删除」就等于 ta 确认了删除。工具直接执行，必要时结束占用进程（= Windows 的 kill -9），并把被结束的进程列在窗口里。系统关键进程除外 |
| v1 范围 | **文件 + 文件夹** | 文件夹需要递归扫描与逐子项执行，见 §7 |

## 3. 交互契约

### 3.1 菜单注册表

两处挂载点共享同一个子菜单键。命令串必须给 `%1` 加引号（路径含空格/括号时不加就炸）。

```
HKCU\Software\Classes\*\shell\Unlock
    MUIVerb                = Unlock(&U)
    Icon                   = %LOCALAPPDATA%\Programs\Unlock\Unlock.exe,0
    ExtendedSubCommandsKey = Unlock.Menu
    MultiSelectModel       = Single

HKCU\Software\Classes\Directory\shell\Unlock
    （同上四个值）

HKCU\Software\Classes\lnkfile\shell\Unlock
    （同上四个值；.lnk 的类专属词条）

HKCU\Software\Classes\Unlock.Menu\shell\01move
    MUIVerb = 强制移动到…
    command\(Default) = "<exe>" --action move --path "%1"
HKCU\Software\Classes\Unlock.Menu\shell\02delete
    MUIVerb = 强制删除
    command\(Default) = "<exe>" --action delete --path "%1"
HKCU\Software\Classes\Unlock.Menu\shell\03rename
    MUIVerb = 强制重命名…
    command\(Default) = "<exe>" --action rename --path "%1"
```

- 命令串必须带 `--path`：只给 `%1` 不加选项会被参数解析拒绝（退出码 2、无窗口，表现为「点了没反应」）。解析器保留「单个非选项参数视为路径」的兼容分支，防止旧注册残留。
- `*`、`Directory`、`lnkfile` 三处都挂。**Shell 对 `*` 词条会先把 `.lnk` 解析成目标**，类专属词条拿到的才是快捷方式本身；删除的确认窗口必须先显示对象全路径，让解析结果可见。
- 子菜单顺序由键名前缀 `01/02/03` 决定（Shell 按键名排序）。
- `MultiSelectModel=Single`：多选时不显示，避免半可用状态。
- `--install` / `--uninstall` 写/删上述键后调用 `SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, …)`，让 Explorer 立即刷新菜单，无需重启。
- HKCU 的 Classes 优先于 HKLM，无需管理员；不影响其他用户的菜单。

### 3.2 CLI

```
Unlock.exe --action <move|delete|rename> --path "<路径>" [--dest "<目标>"] [--allow-system] [--no-ui]
Unlock.exe --install | --uninstall
Unlock.exe --selftest [--log "<日志路径>"]
Unlock.exe --scan --path "<路径>"                                  # 只读诊断：列出占用方
Unlock.exe --schedule --manifest "<清单>" [--log "<日志路径>"]      # 内部：提权子进程
Unlock.exe --hold --path "<路径>" --share <read|all|none> --seconds N [--create]   # 内部：selftest 夹具
```

`--no-ui` 只给自动化用；从资源管理器调用时不带它，走窗口。单个非选项参数也可直接作为路径（兼容旧菜单命令）。

| 退出码 | 含义 |
|---|---|
| 0 | 成功 |
| 1 | 用户取消 |
| 2 | 参数/路径非法（不存在、卷根、系统目录被拒、网络盘） |
| 3 | 仍被占用（用户中途停止，或结束进程后仍被占用） |
| 4 | 已排入重启执行 |
| 5 | 需要提权（排重启时 UAC 被拒） |

`--action` 与 `--path` 缺失时打印用法到 stderr 并退出 2。**不做 GUI 单实例**：每次调用一个进程，用完即退。

### 3.3 窗口

窗口是**执行与状态面板**：重命名给出名称后立即开始；移动/删除先显示对象全路径和「移动 / 取消」「删除 / 取消」，点了才动文件。

- 尺寸 420×330（固定，不缩放；内容超出时表内滚动）。标题 = 动作 + 文件名。
- 顶部：文件图标（`SHGetFileInfo`）+ 文件名（16pt，长名中间省略）+ 完整路径（9pt 次要色，可选中复制）。
- 中部：占用方表，列：进程名 / PID / 会话 / 状态。状态实时更新：`持有中` → `已请求关闭` → `已结束` / `已释放`。表下显示大小（目录显示「N 项 / M 个被占用」）。
- 快路径：先做原生操作，**只有失败时才扫描占用方**并展示；无占用时窗口直接给出结果，不白等一次全系统句柄枚举。
- 底部：`停止`（执行中）/ `关闭`（结束），加一行结果（成功 / 失败原因）。
- 输入/确认先行：`rename` 先进入输入态；`move`、`delete` 先进入确认态（确认态里后台扫描占用方填表，不阻断按钮）。`move` 只有点了「移动」才弹 `IFileOpenDialog`（`FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM`，初始定位当前父目录）；取消选目录回到确认态，窗口不关。
- 确认态：窗口显示对象全路径与「移动 / 删除」+「取消」；未点确认不改动任何东西。Esc/取消退出码 1。
- `move`：目标等于源目录直接退出；目标已存在同名对象则失败并提示，不覆盖。
- `rename` 输入态：预填当前名、**选区只覆盖主名不含扩展名**（同 Explorer F2）；校验 `\ / : * ? " < > |`、结尾空格或点、保留名（CON/PRN/AUX/NUL/COM1-9/LPT1-9）、长度 >255、目标已存在，就地提示不弹框。
- 键位：Enter = 提交输入 / 确认移动或删除；Esc = 输入态或确认态放弃（退出码 1）/ 执行中停止 / 完成后关闭；F5 = 重扫。
- 成功时窗口保留并显示「已解除 N 个占用」与结果，用户看完自行关闭；失败时保持打开并给出下一步（排重启 / 需要管理员 / 驱动持有）。
- 视觉：Segoe UI Variable（缺失回落 Segoe UI）；正文 10–12pt / 标题 16pt / 次要 9pt；间距 4/8/12/16 栅格；`DwmSetWindowAttribute(DWMWA_USE_IMMERSIVE_DARK_MODE=20)` 跟随系统与 accent 色；高对比度主题下不覆盖系统色。
- DPI：manifest 内嵌 `dpiAwareness=PerMonitorV2`；Main 入口再调 `SetProcessDpiAwarenessContext(PER_MONITOR_AWARE_V2)` 兜底。
- 长路径：Main 入口 `AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false)` 与 `BlockLongPaths=false`，manifest 加 `longPathAware`；所有 P/Invoke 传 `\\?\` 前缀形式。**因此不需要 app.config，产物仍是单 exe。**

## 4. 占用扫描

两路，按顺序：

1. **Restart Manager**（`rstrtmgr.dll`）：`RmStartSession` → `RmRegisterResources`（每项一次，目录按 §7 展开）→ `RmGetList` 双遍。返回 PID + 应用名。免管理员，覆盖绝大多数场景。
2. **句柄枚举兜底**（RM 为空或用户按 F5 时才跑）：`NtQuerySystemInformation(SystemExtendedHandleInformation=64)` 拿句柄表，先用 `NtQueryObject(ObjectTypeInformation)` 过滤出 `File` 类型，再取 `FileNameInformation` 比对路径。
   - **必须在 worker 线程 + 2 秒超时**：`NtQueryObject` 在同步管道/设备句柄上会无限挂起（已知问题）。
   - 跳过 PID 0（Idle）与 4（System）的句柄明细。
   - 取不到映像路径时显示 `[拒绝访问]`，不隐藏该进程。
   - 跨会话读取需要管理员；失败静默降级为「仅本会话可见」。

输出：按 PID 去重，同会话优先排序；同名不同路径的进程必须并列显示完整路径。

**目录**：先对目录自身扫一次（目录被当作 CWD 或已打开句柄时同样会挡改名），再深度优先展开子项；条目上限 2000，超出时只保留「最深的被占项」前 200 条并标注「已截断」。

## 5. 语义矩阵

| 占用方打开方式 | 删除 | 重命名 / 同卷移动 | 跨卷移动 |
|---|---|---|---|
| 共享了 `FILE_SHARE_DELETE` | `DeleteFile` 直接成功；Win10 1709+ 可用 `FileDispositionInfoEx` + `FILE_DISPOSITION_POSIX_SEMANTICS` 立即摘名（数据在最后一个句柄关闭后回收） | `MoveFileEx` 成功 | 读+写+删 全成功 |
| 只共享读 | 失败（本工具以 `DELETE` 权限打开时先撞共享冲突，POSIX 语义也救不了） | 失败 | 复制成功、删源失败 → 必须回滚 |
| 独占 | 失败 | 失败 | 失败 |

推论：**用户态只有两条真路**——结束占用进程，或排入 `PendingFileRenameOperations` 重启执行。任何「无需杀进程也无需重启」的承诺都是假的。

## 6. 执行阶梯

### 6.1 校验（退出 2）

路径存在、非卷根、非网络盘（`DRIVE_REMOTE`）、非保留设备名；`delete` 动作默认拒绝 `%WINDIR%`、`%ProgramFiles%`、`%ProgramFiles(x86)%` 之下的对象（`--allow-system` 可越过，右键菜单不带该参数，故菜单路径永远拒绝）。

### 6.2 原生尝试

1. 文件：清只读属性后重试一次。
2. 删除：`DeleteFile` → 失败则 `SetFileInformationByHandle(FileDispositionInfoEx, POSIX_SEMANTICS)`。
3. 改名/移动：`MoveFileEx`（同卷）。跨卷：见 §7.3。

### 6.3 直接强制（kill -9 语义）

删除已在窗口里点过「删除」，执行阶段不再询问、不弹窗：

1. 对每个占用进程：若有可见顶层窗口，先 `PostMessage(WM_CLOSE)`，自动等 1 s（给应用保存数据的机会，不阻断流程）；
2. 仍存活则 `TerminateProcess`（Windows 等价于 `kill -9`：不做清理、不发通知、不可撤销）；
3. 重扫 → 若仍被占用，继续对剩余的持有者重复，直到无占用或用户停止；
4. 全部结束后重跑 §6.2。

Windows 没有通用的 `SIGTERM`：GUI 应用只有 `WM_CLOSE`（就是上面第 1 步），控制台应用只有 `GenerateConsoleCtrlEvent`（且受进程组限制）。所以「先请它自己关，再杀」是唯一比纯 kill -9 更体面的做法。

**永不提供结束按钮**：`System(4)`、`csrss`、`wininit`、`services`、`lsass`、`winlogon`、`smss`、`Registry`。杀它们会蓝屏或丢会话，工具不背这个锅；UI 上说明「该进程属于系统关键进程，无法结束」。

### 6.4 排重启（退出 4）

原生与结束进程都无法解除时（内核/驱动/映像区持有，常见于 AV、正在运行的 DLL）：

- 提权子进程 `--schedule`，写 `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\PendingFileRenameOperations`；
- 删除 = 源/空串一对；改名/同卷移动 = 源/目标一对；目录删除 = 逐个子项登记，最后登记空目录；
- UAC 被拒 → 退出 5，文案说明「需要管理员才能排入重启队列」。

### 6.5 死路

驱动级持有（如实时防护直接锁卷）时明确告知「用户态无法解除」，给出占用方与建议（关闭对应防护/退出对应程序），不假装能处理。

## 7. 目录的特殊处理

### 7.1 改名 / 同卷移动

子项句柄不阻止父目录改名，通常直接成功；被挡的是目录自身被作为某进程当前目录或已打开句柄的情况——这就是 §4 要先扫目录自身的原因。

### 7.2 删除

必须空目录，所以递归：自底向上逐项走 §6.2～§6.4。被占子项按文件流程处理（结束进程 / 排重启）。UI 显示「N 项，已删 M 项」，取消可中断且保留已删部分（不做假的事务）。

### 7.3 跨卷移动

复制树（保留时间戳）→ 校验条目数与总字节 → 删源树。删源任一项失败则回滚：删除已复制的副本，报错并保留源。**不允许留下「两边都有」或「一半」的状态。** 大目录显示进度；取消时同样回滚。

## 8. 安全红线

- 结束进程前必须显示完整映像路径；同名不同路径不可混淆。
- 默认不跟随符号链接/重解析点（只操作链接本身），目录树的联接点跳过。
- 不覆盖已存在的目标。
- 系统目录删除需 `--allow-system`，菜单路径拿不到该参数。
- 所有跨卷移动失败路径必须回滚。
- 任何动作失败都给出「为什么」（共享冲突 / 权限不足 / 映像区 / 驱动持有），不吞异常。

## 9. 工程结构

```
Unlock/
  src/Unlock/Unlock.csproj   net48 · WinExe · ApplicationIcon · ApplicationManifest
  src/Unlock/app.ico                16/24/32/48/64/128/256 多尺寸
  src/Unlock/app.manifest           PerMonitorV2 · longPathAware · asInvoker
  src/Unlock/Program.cs             arg 解析 / 分发 / 退出码 / DPI 与长路径开关
  src/Unlock/Native/                P/Invoke 集中：rstrtmgr · ntdll · kernel32 · user32 · shell32 · dwmapi · COM(IFileOpenDialog)
  src/Unlock/Scan/HolderScanner.cs  两路扫描 + 目录展开
  src/Unlock/Ops/FileOps.cs         语义矩阵与阶梯；纯函数化，便于自测
  src/Unlock/Ops/DirOps.cs          递归 / 回滚 / 进度回调
  src/Unlock/UI/MainForm.cs         单窗口（纯代码布局）
  src/Unlock/UI/FolderPicker.cs     IFileOpenDialog 包装
  install.ps1 / uninstall.ps1              复制 → --install / --uninstall
```

构建：`dotnet build -c Release` → `bin\Release\net48\Unlock.exe`（单文件）。安装脚本三步：建 `%LOCALAPPDATA%\Programs\Unlock\` → 拷 exe → 执行 `--install`。

## 10. 验收

`--selftest`（无 UI，stdout 打印逐项 PASS/FAIL，退出码反映结果；关闭排重启以免弹 UAC）：

1. 安装 / 卸载右键菜单：三个挂载点（`*` / `Directory` / `lnkfile`）键值写读一致，命令串含 `--path`，卸载后键消失。
2. CLI：省略 `--path` 时接受位置参数（旧菜单命令兼容）。
3. 扫描：Restart Manager 识别夹具进程。
4. 扫描：句柄表兜底定位到具体文件路径（探针句柄自学习 File 类型索引）。
5. 删除：占用方共享 `DELETE` 时可立即摘名。
6. 删除：独占时结束占用进程后成功。
7. 重命名：占用时结束进程后成功。
8. 移动：同卷。
9. 重命名：非法名称（非法字符 / 保留名 / 尾随点空格 / 空串）全部拒绝。
10. 删除目录：子文件被占用 → 结束进程后整棵树删净。
11. 重命名目录。
12. 跨卷复制失败时清理半成品（`CopyTree` 失败 + `DeleteTreeQuiet` 回滚）。

Explorer 手测（每版必过）：

1. 任意文件右键出现「Unlock ▶」三级结构与三个子项。
2. Win11 下在「显示更多选项」中可见；Win10 下直接可见。
3. 中文、空格、括号、emoji、260+ 字符路径的文件名均正确传入。
4. 文件夹右键同样可用；目录删除能指名被占子项。
5. 点「强制删除」→ 窗口先显示「删除 / 取消」；点删除才执行，取消退出码 1。
6. 点「强制移动」→ 窗口先显示占用方与「移动 / 取消」，**不弹选择器**；点移动才弹，取消选目录回到窗口。
7. 快捷方式：右键 `.lnk`，确认窗口必须先显示对象全路径；未点删除前不产生任何改动（Shell 可能已把快捷方式解析成目标）。
8. 卸载后菜单项消失（无需重启 Explorer）。

## 11. 明确不做（v1）

- 网络盘 / SMB 共享上的占用（语义不同，需服务端视角）。
- 驱动级/文件系统过滤器的强制解绑。
- Win11 一级菜单（稀疏 MSIX）。
- 常驻、托盘、后台监视、自动解锁。
- 权限/所有权修复（takeown/icacls）、恢复已删除内容。
- 直接关闭他人进程内的句柄（`NtDuplicateObject` + `NtClose`，即 `handle.exe -c` 的路子）。风险高于收益，留作 v2 可选项，默认关闭。

## 12. 里程碑

1. `--selftest` + CLI + 扫描 + 文件三种动作（无 UI，控制台验证）。
2. 单窗口 + 菜单注册 + `IFileOpenDialog`。
3. 目录递归、跨卷回滚、排重启。
4. 视觉与键位打磨、安装/卸载脚本、验收清单全绿。
