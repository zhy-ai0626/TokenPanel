# TokenPanel

Mac 菜单栏里的 Token 用量面板：看各个 AI 编程工具用了多少 Token、大约值多少钱。不用注册，不上传。

**Windows 版**：从[下载页](https://github.com/zhy-ai0626/TokenPanel/releases)下载，用法见 [windows/README.md](windows/README.md)。下面写的是 Mac 版。

- **统计**：由打包在里面的 [tokscale](https://github.com/junhoyeo/tokscale) 4.29.0（MIT）读取本机记录。统计时用 macOS 的 `sandbox-exec` 禁止它联网。
- **多久统计一次**：面板看得见时每 15 分钟，看不见但菜单栏显示数字时每 30 分钟，菜单栏只显示图标时不自动统计；低电量模式间隔加倍。打开面板时，太旧的数据会马上更新，较新的数据在后台低优先级重算。
- **联网**：统计用量不联网。只有两件事联网：查额度，以及在设置里更新价格表。
- **额度**：每条进度条显示用了多少，竖线是这个周期的时间走到了哪里，下面写着“32 分钟 / 5 小时”或“第 7 天（共 7 天）”和几点重置。面板打开时才查，自动查询时同一工具最多每 5 分钟一次；点刷新按钮会马上重查。
  - Claude Code、Codex、Antigravity、Copilot：运行它们自己的命令行程序去查，用的是它们自己的登录，不消耗 Token。这个 App 不读取密码、Cookie 或登录凭证。
  - ZCode：没有查询命令，读它日志里的最近一次余额，所以可能是旧的；周期过了就显示“—”。
  - WorkBuddy：没有查询命令，要点“用浏览器登录”登录一次。用的是 WorkBuddy 自己的 App 也在用的登录步骤（不是公开接口，以后可能失效）。登录凭证存在 macOS 钥匙串里，只发给 www.workbuddy.ai，只用来查积分；设置里可以退出。重新打包 App 后要再登录一次。
- **识别已安装的工具**：找命令行程序（系统的 PATH 列表和常见安装位置，包括 nvm、Volta、mise 等）和桌面 App。只剩下记录的算“只剩记录”，光有一个文件夹不算。结果和依据在设置的“AI 工具”里，那里也能逐个关掉额度。查额度要用命令行程序，只装桌面版的 Claude Code、Codex、Antigravity 只统计用量（ChatGPT App 自带 Codex 命令行，可以查）。
- **语言**：简体中文和 English，默认跟随系统，在设置里换。
- **24 小时**：tokscale 的按小时统计分不到模型，所以选“24 小时”时会换一个时区再按天统计一次，让那一天正好是最近 24 小时。用的是临时设置，不改你的 tokscale 设置。时区不是整点的地方（比如印度）和夏令时切换那天没有模型分布。
- **费用**：按公开价格估算，不是账单。
- **时区**：日期按 `~/.config/tokscale/settings.json` 里的 `scanner.bucketTimezone` 划分，第一次运行时按 Mac 当时的时区写入。换了国家要改这里，比如改成 `Europe/London`。
- **看不到的**：隔离派活的记录随副本删除，统计不到。
- 界面布局参考了 [Vibe Usage](https://github.com/vibe-cafe/vibe-usage-app)，识别工具的思路参考了 [clawd-on-desk](https://github.com/rullerzhou-afk/clawd-on-desk)，代码都是重新写的。

## 重新打包

```bash
scripts/build.sh
```

需要 Apple 芯片、macOS 14 以上和命令行开发工具，不需要 Xcode。不需要 Node.js。会先跑测试，再生成 `dist/TokenPanel.app`。第一次会从 npm 下载 tokscale（约 24 MB）并核对校验值。

## 代码

| 文件 | 内容 |
|---|---|
| `Sources/Core.swift` | 计算：时间范围、筛选、每根柱子、Codex 的本机记录、数字写法 |
| `Sources/Engine.swift` | 运行 tokscale |
| `Sources/Schedule.swift` | 多久统计、什么时候刷新 |
| `Sources/Words.swift` | 中英文切换；两种文字写在一起：`L("中文", "English")` |
| `Sources/Finder.swift` | 识别这台 Mac 上装了哪些工具 |
| `Sources/Quota.swift` | 各工具的额度：怎样查、怎样读回答 |
| `Sources/WorkBuddy.swift` | WorkBuddy 的浏览器登录和积分 |
| `Sources/Store.swift` | 界面状态，按需要安排下一次更新 |
| `Sources/Panel.swift` | 面板 |
| `Sources/Settings.swift` | 设置窗口 |
| `Sources/App.swift`、`main.swift` | 菜单栏图标、窗口；`--dump` 打印面板上的数字 |
| `Tests/main.swift` | 计算部分的测试 |
| `Tests/signin.swift` | 用假网站测试 WorkBuddy 登录 |
| `scripts/selfcheck.swift` | 打开真正的窗口并模拟点击 |
| `scripts/picture.swift` | 把界面画成图片 |
