# Deadlock 服务器选取器 · Deadlock Server Picker

实时看每个 Steam 中继节点的延迟，只放行你要的区，其余用 Windows 防火墙挡掉——匹配就只会落在你留下的地方。

![界面预览](docs/preview-zh.png)

Windows 10 / 11 x64　·　.NET 9 + Avalonia　·　GPL-3.0　·　绿色免安装，解压即用

---

## 这是什么

Deadlock 的匹配由 Steam 分配中继（SDR）节点，玩家没法选。这个工具把 appid 1422450 的 33 个中继节点全部列出来，实时测每个节点的延迟，你勾选允许的节点，点一下「应用防火墙规则」，它就往本机防火墙里写一批出站规则，把没勾的节点挡掉。游戏匹配时只能连到你放行的节点，等于自己挑区。

它不中转流量、不注入进程、不碰游戏文件。改的是你本机的 Windows 防火墙。

## 功能

- **实时延迟**：33 个节点全部实时探测，不勾选也能看见
- **区域标注**：国旗 + 中文地域名（北美东部、西欧、东南亚……）
- **按延迟排序**：点列头，离你最近的排最上面
- **只打一个区**：勾选 → 应用防火墙规则 → 其他区进不来
- **全部放行**：一键清规则，退回默认匹配
- **重新获取节点**：从 Steam 拉最新中继表
- **匹配推荐**：右上角按各区活跃对局给推荐（只到亚 / 北美 / 欧 / 南美四档）
- **中英切换**：运行时点 EN / 中文 直接切
- **托盘常驻**：最小化后继续刷新延迟和人数

## 下载

到 [Releases](https://github.com/XuMi66/deadlock-server-picker/releases) 下最新版：

| 文件 | 说明 |
| --- | --- |
| `DeadlockServerPicker-v1.2.0-win64-zh.zip` | 默认中文界面 |
| `DeadlockServerPicker-v1.2.0-win64-en.zip` | 默认英文界面 |

解压到任意固定目录，双击里面的 `DeadlockServerPicker.exe`。不用装 .NET，运行时随包带着。

> **从 v1.1 升级**：v1.1 是单文件 exe，启动前要先把运行时解包到 `%TEMP%\.net\`。那个目录被系统清理、被安全软件挡住、或者以前用管理员身份跑过一次导致权限只留给管理员时，解包会失败，进程直接退出——也就是“双击没反应”。v1.2.0 改成文件夹版，不再解包，同时启动更快。

GitHub 在部分地区直连较慢，下载卡住可以换个网络或用代理。

## 怎么用

1. 下载对应语言的 zip，解压到一个固定目录（以后更新直接覆盖）
2. 直接双击 `DeadlockServerPicker.exe`。普通权限就能看延迟、勾选节点，点「应用防火墙规则」时程序会自己申请一次管理员授权
3. 等延迟刷出来，点「延迟」列头排序
4. 勾上你想打的节点（比如想只打香港，就只勾 Hong Kong）
5. 点「应用防火墙规则」
6. 开游戏匹配

想恢复默认：点「全部放行」，或者到 Windows 防火墙里删掉名字以 `CS2ServerPicker_` 开头的出站规则。前缀沿用上游项目，所以你以前用过 CS2 那版的话，旧规则也能被接管。

## 关于数字的口径

这几个数容易被误会，先说清楚：

- **延迟**：实时探测结果。被防火墙挡住的节点测不到，改用同 /24 的邻居 IP 近似，数字前面带 `≈`。
- **右上角「当前在线玩家」**：估算值，不是实时在线人数。算法是用近期每日对局数 × 平均局长推算的同时在场人数，公开接口只覆盖约 1% 的对局。
- **匹配推荐**：只到四大区。数据接口的 region 粒度只有这几档，再细分就是编的了。

## 环境与文件

- Windows 10 / 11 x64；应用防火墙规则时需要管理员授权（程序会自己提权）
- 设置和日志：`%APPDATA%\DeadlockServerPicker\`
- 单实例运行，重复打开会把已有窗口唤出来

## 从源码构建

需要 .NET 9 SDK。

```bash
dotnet publish -c Release -r win-x64 --self-contained true -o publish
```

`publish/` 是“文件夹 + exe”的可分发形态，压成 zip 即可发布。想要单文件版加 `-p:SingleFile=true`，但那样每次启动都要解包到 `%TEMP%`，正是 v1.1 静默打不开的原因。Debug 构建不带管理员清单，要测防火墙功能请用 Release 或手动提权。

## 已知限制

- 只支持 Windows，因为依赖 Windows 防火墙的 NetSecurity 模块
- 只能按节点粗筛，没法指定到具体城市；Deadlock 的中继粒度就到这一层
- 规则写进系统后会持久生效，退出程序也不失效，这是刻意的设计（不然关掉工具就前功尽弃），所以恢复请用「全部放行」

## 致谢

界面结构参考同源的 CS2 服务器选取器（cs2-server-picker-plus，.NET 9 + Avalonia），中继表查询与防火墙调用方式一脉相承。

## License

GPL-3.0。分发或修改请遵循该协议。

---

# English

Pick which Steam relay nodes Deadlock is allowed to match you onto, using Windows Firewall outbound rules. No traffic relay, no process injection, no game file edits — it only touches your local firewall.

![English UI](docs/preview-en.png)

## Features

- Live ping for all 33 relays of appid 1422450, measured whether you allow them or not
- Flags and region labels, sortable by ping
- Allow-list only: check the nodes you want, hit Apply rules, everything else is blocked
- Allow all and Reload nodes, one click each
- Matchmaking hint card plus an estimated online-player figure
- Runtime zh / en switch, tray resident, single instance

## Download

Grab `DeadlockServerPicker-zh.exe` or `DeadlockServerPicker-en.exe` from [Releases](https://github.com/XuMi66/deadlock-server-picker/releases). Self-contained single file, no .NET install needed.

Right-click → **Run as administrator**. It writes firewall rules, so an unelevated run will fail.

## How it works

The relay list comes from the Steam SDR directory. Ping is measured live. Checked nodes are allowed through Windows Firewall; unchecked ones get their outbound traffic blocked, so matchmaking can only land on what you allowed.

## Notes on the numbers

- Ping is live. Blocked nodes cannot answer, so they are probed through a /24 neighbour and shown with a `≈` prefix.
- The online-player figure is an estimate derived from recent match counts, not a live player count. The public API covers roughly 1% of matches.
- Region hints stop at the four major buckets, which is the granularity the API exposes.

## Build

```bash
dotnet publish -c Release -r win-x64 --self-contained true -o publish
```

## License

GPL-3.0.