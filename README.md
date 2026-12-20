# FloatMonitor · 桌面硬件与 AI 服务监控

一个常驻桌面角落的轻量悬浮窗。使用 C#（.NET Framework 4.8 + WinForms）编写，
单文件 exe、免安装、无第三方依赖。

> 本仓库只包含程序源码、构建脚本和图标；编译产物 `FloatMonitor.exe` 不纳入仓库。
> 运行期的 `settings.ini`、`*-tokens.txt`、`cost-ledger.log`、`*.log`、截图等私人数据也均未上传。

## 功能

- **本机硬件**：CPU / GPU / 显存 / 内存 / 磁盘 / 网络，核心占用、温度、功耗、风扇等信息。
- **AI 服务与会话**：本机 DeepSeek 状态与进度；备机当前实际运行的 Strata / ComfyUI / Ollama / GPU 任务；
  会话进度图与时间窗（10 分钟 / 1 小时 / 3 小时 / 24 小时）。
- **备机硬件**：通过 SSH 只读探测备机 GPU、CPU、内存、显存等资源。
- **ComfyUI**：本地生成进度、队列、步骤与速度。
- **费用统计**：文本（本机 / 备机 / DeepSeek）与视频费用，使用本地 append-only 费用账本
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
| `strata-daily.csv` | 历史每日 token 汇总 |
| `FloatMonitor.log`, `hardware.log` | 运行与硬件关键日志 |

费用账本格式：

```text
# base:  time|base|component|total|today|day
# delta: time|delta|component|amount|day
```

首次启动会把各组件已有累计写为一次 `base`，之后只追加实际新增费用的 `delta`。
界面上的费用合计直接读取该账本，不会因为备机离线、任务切换、程序重启或界面改版而回退。

## 版本

- **v1.0.0**（2026-12-20）：整理仓库结构、脱敏默认配置、补充费用账本与迷你界面说明；源码版本 1.0.0.0。
