# TokenPanel

Mac 菜单栏里的 Token 用量面板：看各个 AI 编程工具用了多少 Token、大约值多少钱。不用注册，不上传。

- **统计**：由打包在里面的 [tokscale](https://github.com/junhoyeo/tokscale) 4.29.0（MIT）读取本机记录。统计时用 macOS 的 `sandbox-exec` 禁止它联网。
- **多久统计一次**：面板看得见时每 15 分钟，看不见但菜单栏显示数字时每 30 分钟，菜单栏只显示图标时不自动统计；低电量模式间隔加倍。打开面板时，太旧的数据会马上更新，较新的数据在后台低优先级重算。
- **联网**：统计用量不联网。只有两件事联网：查额度，以及在设置里点“更新价格表”。
- **额度**：自动找出这台 Mac 上有哪些工具，在齿轮菜单的“显示哪些额度”里可以逐个关掉。面板打开时才查，自动查询时同一工具最多每 5 分钟一次；点刷新按钮会马上重查。
  - Claude Code、Codex、Antigravity、Copilot：运行它们自己的命令行程序去查，用的是它们自己的登录，不消耗 Token。这个 App 不读取密码、Cookie 或登录凭证。
  - ZCode：没有查询命令，读它日志里的最近一次余额，所以可能是旧的；周期过了就显示“—”。
  - WorkBuddy：没有查询命令，要点“用浏览器登录”登录一次。用的是 WorkBuddy 自己的 App 也在用的登录步骤（不是公开接口，以后可能失效）。登录凭证存在 macOS 钥匙串里，只发给 www.workbuddy.ai，只用来查积分；齿轮菜单里可以退出。重新打包 App 后要再登录一次。
- **费用**：按公开价格估算，不是账单。
- **时区**：日期按 `~/.config/tokscale/settings.json` 里的 `scanner.bucketTimezone` 划分，第一次运行时按 Mac 当时的时区写入。换了国家要改这里，比如改成 `Europe/London`。
- **看不到的**：隔离派活的记录随副本删除，统计不到。
- 界面布局参考了 [Vibe Usage](https://github.com/vibe-cafe/vibe-usage-app)，代码是重新写的。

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
| `Sources/Quota.swift` | 各工具的额度：怎样查、怎样读回答 |
| `Sources/WorkBuddy.swift` | WorkBuddy 的浏览器登录和积分 |
| `Sources/Store.swift` | 界面状态，按需要安排下一次更新 |
| `Sources/Panel.swift` | 界面 |
| `Sources/App.swift`、`main.swift` | 菜单栏图标、窗口；`--dump` 打印面板上的数字 |
| `Tests/main.swift` | 计算部分的测试 |
| `Tests/signin.swift` | 用假网站测试 WorkBuddy 登录 |
| `scripts/selfcheck.swift` | 打开真正的窗口并模拟点击 |
| `scripts/picture.swift` | 把界面画成图片 |
