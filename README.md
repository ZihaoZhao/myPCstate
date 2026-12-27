# FloatMonitor · 桌面硬件与 AI 服务监控

一个常驻桌面角落的轻量悬浮窗。使用 C#（.NET Framework 4.8 + WinForms）编写，
单文件 exe、免安装、无第三方依赖。

> 本仓库只包含程序源码、构建脚本和图标；编译产物 `FloatMonitor.exe` 不纳入仓库。
> 运行期的 `settings.ini`、`*-tokens.txt`、`cost-ledger.log`、`*.log`、截图等私人数据也均未上传。

## 功能

- **本机硬件**：CPU / GPU / 显存 / 内存 / 磁盘 / 网络，核心占用、温度、功耗、风扇等信息。
- **AI 服务与会话**：本机 8180 模型（自动识别 Delta / Strata 引擎并显示对应标签）状态与进度；备机当前实际运行的 Strata / ComfyUI / Ollama / GPU 任务；
  会话进度图与时间窗（10 分钟 / 1 小时 / 3 小时 / 12 小时 / 24 小时）。
  本地 `activity-history.log` 持久化忙闲区间，并从硬件关键日志 / DSH 本地模型代理日志回填历史，
  12h / 24h 忙碌占比不再受服务端仅保留最近 12~500 条请求的限制；单击上半区可循环切换档位。
  本机模型速度同时区分：顶部为服务端最近 2 秒实时解码速度，实时行“本单”为本次请求自首字以来的均值，
  “解码均”为最近已完成请求的纯解码速度（`decode_tok_s`，不含读词/收尾）；完成的会话行直接显示当次解码 tok/s；
  空闲时保留“上次解码 / 首字耗时 / 近期均值”。读取提示阶段始终显示预估进度百分比、读取速度、已跑时间与预计剩余：
  引擎 `prompt_read` 按块上报时，用本轮平均预填充速度在两次上报之间单调外推，避免进度条/数字卡住；
  若暂时没有 `prompt_read`，则用历史新增 token 与 `prompt_ms` 估算总耗时和进度，并按时间占比给出预估百分比。
  读词阶段的停滞检测使用平滑外推进度，不会因真实进度分块上报间隔较长而误报“停滞”。
- **备机硬件**：通过 SSH 只读探测备机 GPU、CPU、内存、显存等资源。
- **ComfyUI**：本地生成进度、队列、步骤与速度；费用同时统计本机与备机 ComfyUI 产出的视频和图片。
  视频按 Seedance 2.0 等价价（0.95 元/秒 @1280×720，按实际像素与时长折算），图片按约 0.2 元/张等价 API 价。
- **费用统计**：文本（本机 / 备机 / DeepSeek）与 ComfyUI 媒体费用，使用本地 append-only 费用账本
  `cost-ledger.log`，界面总费用只读账本，历史记录不会被重启或界面更新重算。
- **两种界面**：完整模式与迷你模式，迷你模式只显示各区块最主要的信息。
- **本地日志**：运行日志、硬件关键日志和费用账本均保存在本机数据目录。

## 仓库结构

```text
FloatMonitor/
├─ src/FloatMonitor.cs     单文件程序源码
├─ app.ico                 应用图标
├─ build.bat               编译脚本（生成 FloatMonitor.exe）
├─ 启动监控.bat            启动脚本
├─ README.md
└─ .gitignore
```

## 构建

环境：Windows + .NET Framework 4.x（自带 `csc.exe`）。

```bat
build.bat
```

输出为仓库根目录的 `FloatMonitor.exe`。脚本使用：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /optimize+ ^
  /codepage:65001 /win32icon:app.ico /out:FloatMonitor.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
  src\FloatMonitor.cs
```

## 运行与配置

双击 `FloatMonitor.exe` 或 `启动监控.bat` 运行。

配置保存在数据目录的 `settings.ini` 中（优先 `%APPDATA%\FloatMonitor`，不可写时使用 exe 同目录）。
常用配置项：

| 键 | 说明 |
| --- | --- |
| `x`, `y` | 窗口位置 |
| `topmost`, `compact`, `opacity` | 置顶、迷你模式、不透明度 |
| `interval` | 采样间隔（毫秒） |
| `net`, `strata`, `maya`, `sess`, `comfy` | 各区块显示开关 |
| `sessspan` | 会话进度图时间窗（秒） |
| `lanstrata` | 备机 Strata 地址，如 `http://192.168.1.10:8080`，留空则不监控备机 |
| `lankey` | 备机 API Key（敏感信息，请勿提交或分享） |
| `lancomfyout` | 备机 ComfyUI 输出目录（多个用 `;` 分隔）；用于通过 SSH 只读统计备机视频/图片费用，留空则不计备机 |
| `lanffprobe` | 备机 ffprobe 可执行文件路径（读取远程视频时长/分辨率） |
| `mayaurl` | 本机 DeepSeek 地址，默认 `http://127.0.0.1:8180` |
| `routerqueue` | 会话排队信息地址 |
| `comfyout`, `comfylog` | ComfyUI 输出目录与日志路径 |
| `ui` | 界面缩放百分比（80–200） |

> 备机硬件使用 SSH 只读探测，需要本机 OpenSSH 私钥已配置到备机；
> 默认探测用户为 `Administrator`，远程 Python 为 `C:\Python314\python.exe`。
> 请根据自己的环境修改源码或部署配置。

## 本地数据（不进入仓库）

| 文件 | 说明 |
| --- | --- |
| `settings.ini` | 窗口位置、服务地址、密钥等私人配置 |
| `*-tokens.txt` | 各计费组件的历史 token / 费用状态 |
| `cost-ledger.log` | 本地规范费用账本（只追加，不改历史） |
| `activity-history.log` | 忙闲历史区间（供 12h/24h 占用轨与忙碌占比使用） |
| `strata-daily.csv` | 历史每日 token 汇总 |
| `FloatMonitor.log`, `hardware.log` | 运行与硬件关键日志 |

费用账本格式：

```text
# base: time|base|component|total|today|day
# delta: time|delta|component|amount|day
# hist: time|hist|component|amount|day
```

首次启动会把各组件已有累计写为一次 `base`，之后只追加实际新增费用的 `delta`；
`hist` 用于把新纳入统计的历史媒体（如首次接入的备机 ComfyUI 产出、本地历史图片）补录进累计，只增加总额，不推高“今日”费用。
组件 `video` 的口径已扩展为 ComfyUI 媒体（本地+备机、视频+图片），历史 base 保持兼容。
界面上的费用合计直接读取该账本，不会因为备机离线、任务切换、程序重启或界面改版而回退。

## 版本

- **v1.0.8**（2026-12-27）：修复忙闲进度条漏掉跨重启忙碌时段：启动时若硬件关键日志显示本地/备机仍在忙碌，先记住真实忙碌起点，第一次拿到有效模型状态后补回前半段；进行中的区间立即参与轨道渲染，不再等到空闲落盘；实测补回 12:21:59–12:22:46、13:24:36–13:29:30 等被重启截断的忙碌片段。源码版本 1.0.8.0。
- **v1.0.7**（2026-12-27）：修复本地模型活动会话进度条显示：活动会话行改为按真实任务进度填充（读词按预估已读比例、生成按 Generated/MaxTokens），不再沿用大时间轴导致当前请求只在最右端留下小刻度、整条像空白；已完成行仍保留时间轴刻度。源码版本 1.0.7.0。
- **v1.0.6**（2026-12-27）：修正备机 Strata 显示：模型名改用 `/health.model` 对外主模型 ID（如 `swift-1.5-iq3_s`），不再显示内部引擎名 `Qwen4-…strata`；
  备机“累计”输入/输出与缓存命中改用本地持久化跨实例累计（不再用服务端当前实例计数导致累计小于今日）；
  备机读取阶段同样采用 token 已读/总量、窗口速率、细分 ETA 与停滞误报修复；生成/空闲时显示纯解码均值、上次解码与首字延迟。源码版本 1.0.6.0。
- **v1.0.5**（2026-12-27）：读取提示阶段改为显示「预估已读 / 总共需要」的 token 数（`≈已读/总`），并显示稳定的读取速度与更细的 ETA（分钟+秒）；
  速率/ETA 改用最近最多 8 个真实进度样本、最近 4 个样本的窗口速率外推块间进度，不再使用会逐秒衰减的瞬时预填充均值；新块到达时按真实已读数校准。源码版本 1.0.5.0。
- **v1.0.4**（2026-12-27）：兼容旧 Delta 的工具调用阶段名 `tool call complete`，与 Strata 的 `writing a tool call: xxx` 一样显示“调用工具 + tok/s”；
  旧 Delta 实际在工具参数生成期间大量上报前者，之前落到“生成中”，导致几乎看不到“调用工具”标签。源码版本 1.0.4.0。
- **v1.0.3**（2026-12-27）：读取提示阶段新增预估进度与读取速度：完整模式与迷你模式显示 `读词 ≈XX% · X.XK tok/s · 已跑 · 还需≈`；
  `prompt_read` 分块上报期间按预填充速度在块间平滑外推（只在块到达时校准、不回退），缺失进度字段时使用历史估算；
  活动会话行、底栏同步使用预估进度与读取速度；修复分块间隔导致的“停滞”误报。源码版本 1.0.3.0。
- **v1.0.2**（2026-12-27）：修正本地模型 token/速度展示：识别 8180 上的 Strata 引擎并显示“本机 Strata”；
  解析已完成请求的 `decode_tok_s`、`first_engine_token_s`、草稿接受统计；实时行区分本单均值与纯解码均值，
  完成会话行显示解码速度，空闲时保留上次速度与首字延迟；Strata 不返回 `prompt_read` 时读取阶段改显示预填 tok/s。
  token 计数口径经核对与服务端 `totals` / `requests` 一致（缓存复用 token 计入输入，accepted draft 不重复计输出）。源码版本 1.0.2.0。
- **v1.0.1**（2026-12-26）：新增 12 小时时间窗；持久化并回填忙闲历史，修复 12h/24h 忙碌占比严重偏低；
  ComfyUI 费用扩展为本地+备机、视频+图片完整统计（备机通过 SSH 只读扫描），历史补录不计入今日费用；
  修复本地 DeepSeek 排队被显示为空闲、旧 `Maya` 标签、慢响应卡住轮询、本地视频扫描阻塞采样等问题。源码版本 1.0.1.0。
- **v1.0.0**（2026-12-20）：整理仓库结构、脱敏默认配置、补充费用账本与迷你界面说明；源码版本 1.0.0.0。
