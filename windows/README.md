# TokenPanel Windows 版

和 Mac 版同样的用量面板，放在任务栏右下角的托盘里。需要 Windows 10 2004 或更新的 64 位（x64）系统，不用另装 .NET。

## 安装和使用

1. 解压 `TokenPanel-windows-x64.zip`，把整个 `TokenPanel` 文件夹放到固定的位置。`engine` 文件夹要和 `TokenPanel.exe` 放在一起。
2. 双击 `TokenPanel.exe`。程序没有购买代码签名，Windows 可能提示“已保护你的电脑”；确认文件来自本仓库后，点“更多信息”→“仍要运行”。
3. 托盘图标可能收在任务栏的 `^` 里，拖到任务栏上就会一直显示。左键点图标打开面板，右键有菜单。关闭窗口后程序留在托盘，要退出请用菜单。

- 提示缺少 VC++ 运行库时，点“下载”安装微软的运行库，再点刷新。
- 删除：退出程序，删掉文件夹，再删掉 `%APPDATA%\TokenPanel`（设置）和 `%LOCALAPPDATA%\TokenPanel`（加密的 WorkBuddy 登录凭证、错误记录）。

## 和 Mac 版不同的地方

| | Mac | Windows |
|---|---|---|
| 界面 | SwiftUI | C# + WPF（.NET 10） |
| 数字显示在 | 菜单栏文字 | 画在托盘图标里，停在图标上看完整数字 |
| 统计程序 | tokscale 4.29.0 arm64 | tokscale 4.29.0 win32-x64（官方 npm 包） |
| tokscale 设置 | `~/.config/tokscale` | `%APPDATA%\tokscale` |
| 统计时禁止联网 | 系统沙箱强制禁止 | tokscale 的离线模式，代理再指向一个不通的地址；没有系统级强制 |
| 省电 | 放到省电核心 | EcoQoS 加最低优先级，在有省电核心的电脑上会优先用它们 |
| 24 小时用的临时设置 | 符号链接 | 目录联接和硬链接，不需要管理员权限 |
| WorkBuddy 登录凭证 | 钥匙串 | 用 DPAPI 加密的文件，只有当前 Windows 用户能解开 |
| 识别工具 | PATH、常见位置、应用程序文件夹 | PATH、winget / npm / Scoop / Chocolatey 等位置、注册表的已安装列表、应用商店的包 |

装在 WSL 里的工具，记录在 Linux 那边，统计不到。

## 打包

在 Windows 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download) 后运行：

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

脚本会下载 tokscale 并核对校验值、跑测试、打包、打开真正的窗口自检，最后生成 `windows\dist\TokenPanel-windows-x64.zip`。`-Only tests` 只跑测试，`-Only app` 只打包和自检。

推送到 `windows` 分支时，GitHub Actions 会在 Windows 机器上做同样的事，再实际启动一次程序。截图在构建页面的 `selfcheck`，程序在 `TokenPanel-windows-x64`。

Mac 上也能编译和跑核心测试：`dotnet run --project windows/Tests`、`dotnet build windows/App`，但界面不能运行。

## 检查数字

```powershell
.\TokenPanel.exe --check check.txt
```

统计一次、查一次各工具的额度，把结果写进 `check.txt`，可以和 tokscale 自己的结果对比。里面没有对话内容和登录凭证，但有 Token 用量和程序的安装位置。

## 代码

| 文件 | 内容 |
|---|---|
| `Core/` | 计算、识别、额度、登录、运行外部程序，不含界面；和 Mac 版的 `Sources/` 同名文件对应 |
| `Core/Native.cs`、`Child.cs` | Windows 的系统调用：省电、连同子程序一起结束、目录联接 |
| `App/Store.cs`、`Options.cs` | 界面状态、设置 |
| `App/PanelPage.cs`、`SettingsPage.cs`、`Charts.cs`、`Look.cs` | 面板、设置、图表、颜色 |
| `App/Host.cs`、`Tray.cs`、`Desktop.cs`、`Start.cs` | 窗口、托盘、系统状态、启动 |
| `App/SelfCheck.cs` | 用造的数据截图，打开真正的窗口检查 |
| `Tests/` | 核心测试 |
| `try.ps1` | 像用户一样启动一次，测关着窗口时的占用 |
