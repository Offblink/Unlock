# Unlock

Unlock automatically when move, delete or rename the files or folders.

Windows 右键工具：文件/文件夹被占用、移动/删除/重命名失败时，找出占用进程并强制完成操作。

## 它做什么

右键任意文件或文件夹 → **Unlock**，三个动作：

| 动作 | 行为 |
|---|---|
| 强制移动 | 先列出占用进程，点「移动」才选目标文件夹，再执行 |
| 强制删除 | 先列出占用进程，点「删除」才执行（二次确认，防误删） |
| 强制重命名 | 就地输入新名称，回车执行 |

「强制」只有两条真实的用户态路径：**结束占用进程**（先 `WM_CLOSE` 给 1 秒保存机会，再 `TerminateProcess`），或**排入重启队列**（`PendingFileRenameOperations`，需一次管理员权限）。不杀进程、不重启就解开「未共享 delete」的锁，没有用户态方案。

## 下载

[⬇ Unlock v1.0.0](https://github.com/Offblink/Unlock/releases/latest)：下载 `Unlock-v1.0.0.zip`，解压后运行 `install.ps1`。

未签名 exe，首次运行 SmartScreen 会拦一次：**更多信息 → 仍要运行**。

## 安装

要求 Windows 10 1903+ / Windows 11，系统自带 .NET Framework 4.8，无需另装运行时。zip 解压目录或源码仓库根目录都可以直接运行 `install.ps1`。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1
```

装到 `%LOCALAPPDATA%\Programs\Unlock\`，菜单写在 HKCU，**不触发 UAC**（只有排重启那一步需要）。卸载：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File uninstall.ps1
```

Windows 11 上入口在「显示更多选项」里。

## 从源码构建

```powershell
dotnet build -c Release src/Unlock/Unlock.csproj
```

产物 `src/Unlock/bin/Release/net48/Unlock.exe`，单文件约 90 KB，无 `app.config`、无第三方依赖。

## 自测

```powershell
Unlock.exe --selftest
```

12 项用例：Restart Manager 与句柄表扫描、共享/独占删除、占用中的重命名、同卷移动、目录删除、跨卷复制回滚、菜单注册与卸载、CLI 参数兼容。退出码即结论。

只读诊断：

```powershell
Unlock.exe --scan --path "<文件或目录>"
```

无窗口执行（自动化）：

```powershell
Unlock.exe --action delete --path "<路径>" --no-ui
```

## 边界

- 不装驱动、不常驻、不联网；安装只写 HKCU。
- 网络盘（SMB）持有人在服务端，不支持。
- 系统目录删除默认拒绝（`--allow-system` 可越过，右键菜单不带该参数）。
- 不结束 `csrss / lsass / winlogon / services` 等系统关键进程。
- Shell 在派发 `*` 词条前会把 `.lnk` 解析成目标；快捷方式走类专属词条时作用的是链接本身。

## 规格

实现契约（CLI、退出码、窗口规格、验收项）见 [spec.md](spec.md)。

MIT License。
