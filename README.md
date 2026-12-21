# Deadlock 服务器选取器 · Deadlock Server Picker

实时看每个 Steam 中继节点的延迟，只放行你要的区，其余用 Windows 防火墙挡掉——匹配就只会落在你留下的地方。

![界面预览（v1.2 截图）](docs/preview-zh.png)

Windows 10 / 11 x64　·　.NET 9 + Avalonia　·　GPL-3.0　·　绿色免安装，解压即用

---

## 这是什么

Deadlock 的匹配由 Steam 分配中继（SDR）节点，玩家没法选。这个工具把 appid 1422450 的 34 个中继节点全部列出来（以 Steam 节点表为准，以后 Valve 再加也会自己列出来），实时测每个节点的延迟，你勾选允许的节点，点一下「应用防火墙规则」，它就往本机防火墙里写一批出站规则，把没勾的节点挡掉。游戏匹配时只能连到你放行的节点，等于自己挑区。

它不中转流量、不注入进程、不碰游戏文件。改的是你本机的 Windows 防火墙。

## 功能

- **实时延迟**：34 个节点全部实时探测，不勾选也能看见；首次测完按延迟从低到高排
- **区域标注**：国旗 + 地域名（北美东部、西欧、东南亚……），认不出的国家不硬套美国旗
- **按延迟排序**：点列头切换升降序，没测到 / 超时的排在最后
- **只打一个区**：勾选 → 应用防火墙规则 → 其他区进不来
- **全部放行**：一键清规则，退回默认匹配；一条屏蔽规则都没有时不弹 UAC
- **节点表更新提醒**：Steam 加节点或换节点表时在底部提示。已经在用屏蔽名单的，新节点默认不勾选，不会偷偷放行；本来全放行的机器保持全放行
- **重新获取节点**：从 Steam 拉最新中继表
- **匹配推荐**：右上角按 deadlock-api 当前活跃对局的区域占比给推荐
- **中英切换**：运行时点 EN / 中文 直接切，托盘菜单和提示一起变
- **托盘常驻**：最小化后继续刷新延迟和人数

## 下载

到 [Releases](https://github.com/XuMi66/deadlock-server-picker/releases) 下最新版：

| 文件 | 说明 |
| --- | --- |
| `DeadlockServerPicker-v1.3.0-win64-zh.zip` | 默认中文界面 |
| `DeadlockServerPicker-v1.3.0-win64-en.zip` | 默认英文界面 |

解压到任意固定目录，双击里面的 `DeadlockServerPicker.exe`。不用装 .NET，运行时随包带着。

> **从 v1.2 升级**：整个文件夹覆盖解压就行，设置和防火墙规则不用动。v1.3 补上了 Steam 新加的 Helsinki 节点（`Datapacket Helsinki (Finland)`）：如果你原来的屏蔽名单已经在用，新节点默认不勾选，窗口底部会提示，点一次「应用防火墙规则」生效；如果你本来是全放行，它也会默认放行，不用多做什么。以后 Valve 再改节点表，以管理员身份运行时会按当前勾选自动重应用并提示，普通权限运行则提示你点一次应用。
>
> **从 v1.1 升级**：v1.1 是单文件 exe，启动前要先把运行时解包到 `%TEMP%\.net\`。那个目录被系统清理、被安全软件挡住、或者以前用管理员身份跑过一次导致权限只留给管理员时，解包会失败，进程直接退出——也就是“双击没反应”。v1.2.0 改成文件夹版，不再解包，同时启动更快。

GitHub 在部分地区直连较慢，下载卡住可以换个网络或用代理。

## 怎么用

1. 下载对应语言的 zip，解压到一个固定目录（以后更新直接覆盖）
2. 直接双击 `DeadlockServerPicker.exe`。普通权限就能看延迟、勾选节点，点「应用防火墙规则」时程序会自己申请一次管理员授权
3. 等延迟刷出来，默认按延迟从低到高排；点「延迟」列头可以切换方向
4. 勾上你想打的节点（比如想只打香港，就只勾 Hong Kong）
5. 点「应用防火墙规则」。没有改动时它不会白弹一次 UAC
6. 开游戏匹配

“放行”表示这个节点不在屏蔽规则里。“已屏蔽 / 待应用”是防火墙里实际规则的状态：改了勾选但没点应用之前，状态列不会跟着勾选变，没勾的会显示待应用。规则创建到一半失败时，程序会回读实际生效的规则，不会把失败说成成功。

想恢复默认：点「全部放行」，或者到 Windows 防火墙里删掉名字以 `CS2ServerPicker_` 开头的出站规则。前缀沿用上游项目，所以你以前用过 CS2 那版的话，旧规则也能被接管。

## 关于数字的口径

这几个数容易被误会，先说清楚：

- **延迟**：实时探测结果。被防火墙挡住的节点测不到，改用同 /24 的邻居 IP 近似，数字前面带 `≈`。
- **右上角「当前在线玩家」**：估算值，不是实时在线人数。算法是用近期每日对局数 × 平均局长推算的同时在场人数，公开接口只覆盖约 1% 的对局。
- **匹配推荐**：按 deadlock-api 观战列表里当前活跃对局（每次最多 200 场）的区域占比判断，是抽样不是全量，只做相对比较。卡片上写的是接口给的地区名：ROW（其他地区）、欧服、东南亚、南美服、俄服、大洋洲；ROW 涵盖北美等多地区，没法对应到单一节点区，所以不额外给屏蔽建议。
- **节点表日期**：Steam 返回的 revision 是 Unix 时间戳，界面按本机时区显示成日期。

## 环境与文件

- Windows 10 / 11 x64；应用防火墙规则时需要管理员授权（程序会自己提权）
- 设置和日志：`%APPDATA%\DeadlockServerPicker\`；设置里会记住你见过的节点表，用来认出 Valve 以后新加的节点
- 单实例运行，重复打开会把已有窗口唤出来
- 防火墙规则不改系统其他规则，只增删自己前缀的那些

## 从源码构建

需要 .NET 9 SDK。

```bash
dotnet publish -c Release -r win-x64 --self-contained true -o publish
```

中英文版分别加 `-p:DefaultLanguage=zh` / `-p:DefaultLanguage=en`。`publish/` 是“文件夹 + exe”的可分发形态，压成 zip 即可发布。想要单文件版加 `-p:SingleFile=true`，但那样每次启动都要解包到 `%TEMP%`，正是 v1.1 静默打不开的原因。Debug 构建不带管理员清单，要测防火墙功能请用 Release 或手动提权。

## 更新记录

### v1.3.0

- 补上 Steam 节点表新增的 `Datapacket Helsinki (Finland)`（dhel，北欧，芬兰国旗），节点数从 33 变 34
- 节点表变动时底部给出提示；已用屏蔽名单的机器上新节点默认不勾选，避免升级后悄悄放行新节点
- 未知节点 / 未知地区不再硬归到北美、硬套美国旗
- 匹配推荐按 deadlock-api 的 6 种地区名显示；提示文案说明“最多 200 场活跃对局”的抽样口径
- 表头全选框支持半选状态（部分勾选 / 全部 / 无）
- 节点名、地区列可排序；延迟列把未测到 / 超时排到最后；首次测完自动按延迟排序
- 「应用防火墙规则」在无改动时不再白弹 UAC；部分失败会回读规则并保留“待应用”
- 「全部放行」在本来就没有规则时只恢复勾选；失败时不再把勾选清掉并谎称成功
- 英文界面补齐提权错误、子进程提示、托盘菜单、延迟更新时间等翻译
- 版本号显示为节点表更新日期（原来直接显示 Unix revision）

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

![English UI (v1.2 screenshot)](docs/preview-en.png)

## Features

- Live ping for all 34 relays of appid 1422450, measured whether you allow them or not; fastest first after the first pass
- Flags and region labels; a country the app does not recognise gets no flag instead of a guessed US flag
- Sortable columns — click a header to sort; unmeasured / timed-out relays sort last
- Allow-list only: check the nodes you want, hit Apply rules, everything else is blocked
- Allow all and Reload nodes, one click each; asking for nothing pending does not raise a UAC prompt
- Node-table change notice: when Valve adds or changes relays you see it at the bottom. If your block list is already in use, a new node starts unchecked so nothing is allowed silently; if you allow everything, it stays allowed
- Matchmaking hint card plus an estimated online-player figure
- Runtime zh / en switch (tray menu follows), tray resident, single instance

## Download

Grab `DeadlockServerPicker-v1.3.0-win64-zh.zip` (Chinese UI) or `DeadlockServerPicker-v1.3.0-win64-en.zip` (English UI) from [Releases](https://github.com/XuMi66/deadlock-server-picker/releases). Self-contained folder build: unzip to a fixed folder and run `DeadlockServerPicker.exe`; no .NET install needed.

Without elevation you can still see pings and tick nodes; it asks for administrator rights once when you press Apply rules.

**Upgrading from v1.2**: overwrite the folder with the new unzip; settings and firewall rules stay. v1.3 adds Valve's Helsinki relay (`Datapacket Helsinki (Finland)`). If your block list is in use, the new node is left unticked and a notice at the bottom asks you to press Apply rules once; if you allowed everything, nothing extra is needed. Later on, when the relay table changes and you run elevated, the rules are re-applied automatically to match your current selection and a notice says so; an unelevated run asks you to press Apply rules once.

## How it works

The relay list comes from the Steam SDR directory. Ping is measured live. Checked nodes are allowed through Windows Firewall; unchecked ones get their outbound traffic blocked, so matchmaking can only land on what you allowed.

“Allowed” means the node has no block rule. “Blocked / Pending” is the state of what is actually in the firewall: changing a tick does not change the state column until you press Apply rules, and an unticked node with no rule yet shows Pending. If creating some rules fails halfway, the app reads the real rules back instead of claiming success.

## Notes on the numbers

- Ping is live. Blocked nodes cannot answer, so they are probed through a /24 neighbour and shown with a `≈` prefix.
- The online-player figure is an estimate derived from recent match counts, not a live player count. The public API covers roughly 1% of matches.
- The matchmaking hint uses the regional share of currently active matches in deadlock-api's spectate list (up to 200 per sample), not a full census, and only compares regions. The cards show the API's own region names: ROW (Rest of World), Europe, SE Asia, S. America, Russia, Oceania. ROW spans several of our node buckets, so no blocking hint is attached to it.
- The node-table date shown in the subtitle is Steam's Unix-timestamp revision rendered in your local time zone.

## Settings and files

- Settings and logs live in `%APPDATA%\DeadlockServerPicker\`; the settings remember which relays you have seen so nodes Valve adds later can be recognised
- Firewall rules use the `CS2ServerPicker_` prefix (kept from the upstream project) and only those rules are added or removed

## Build

```bash
dotnet publish -c Release -r win-x64 --self-contained true -o publish
```

Add `-p:DefaultLanguage=zh` or `-p:DefaultLanguage=en` for each language. The publish folder is the distributable form — zip it. A single-file build (`-p:SingleFile=true`) has to unpack to `%TEMP%` on every start, which is what made v1.1 fail silently. Debug builds have no elevation manifest; test firewall features with Release or run elevated manually.

## Known limitations

- Windows only — it relies on the NetSecurity module of Windows Firewall
- Filtering is per relay node, not per city; Deadlock's relay granularity stops there
- Rules persist after the app exits on purpose, so “Allow all” with the app or deleting `CS2ServerPicker_*` rules in Windows Firewall is how you undo it

## License

GPL-3.0.
