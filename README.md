---
AIGC:
    Label: "1"
    ContentProducer: 001191440300708461136T1XGW3
    ProduceID: 70106d6d8cbb880022acee323b146898_3b231148f24411f189f7525400f8a581
    ReservedCode1: uLBN/0JH3rNKA1daVNdXeaYyClEjHa6Ddrxow2oV85blpZEbOq/SpW5JmU5cHT4yuOdWxBQGrPBx2dzrMTOKEdw5rOKd+NN9GAHYrDosm8fszkpeNz3zWRECeCh5oux2nHsgm4G58+lAZJOC/Csy7gEznczEDSmoPjAEIEIKZxrVm/CWIxLmZkCx2Yc=
    ContentPropagator: 001191440300708461136T1XGW3
    PropagateID: 70106d6d8cbb880022acee323b146898_3b231148f24411f189f7525400f8a581
    ReservedCode2: uLBN/0JH3rNKA1daVNdXeaYyClEjHa6Ddrxow2oV85blpZEbOq/SpW5JmU5cHT4yuOdWxBQGrPBx2dzrMTOKEdw5rOKd+NN9GAHYrDosm8fszkpeNz3zWRECeCh5oux2nHsgm4G58+lAZJOC/Csy7gEznczEDSmoPjAEIEIKZxrVm/CWIxLmZkCx2Yc=
---

# MiniStew —— 轻量型 PC 管家

[![Build](https://img.shields.io/badge/build-GitHub%20Actions-brightgreen)](.github/workflows/build.yml)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/dotnet-8.0-orange)](https://dotnet.microsoft.com/)

**MiniStew** 是一款面向 Windows 的轻量级 PC 管家，对标微软电脑管家（Microsoft PC Manager）。技术栈：**C# / .NET 8 + WinForms**，发布形态为 **win-x64 自包含单文件 exe**（目标机无需安装 .NET 运行时）。核心设计目标：**体积可控、占用低、启动快、全程可逆、可开源**。

- 双进程架构：`MiniStew.Service` 后台守护 + `MiniStew.UI` 按需拉起，UI 关闭即释放界面资源。
- 全部系统操作走 Win32 P/Invoke（psapi / kernel32 / shell32 / advapi32 / user32），**不使用 WMI、不使用反射与 `dynamic`**。
- 一切破坏性动作（结束进程、清理文件、禁用启动项、文件粉碎）都必须经过「预览 → 勾选 → 二次确认」。
- 源码完全开放，MIT 许可，欢迎 Fork、Issue、PR。

---

## 一、功能总览

### 1.1 主界面六大模块

| 模块 | 导航索引 | 主要能力 | 默认状态 / 默认参数 |
| --- | --- | --- | --- |
| **首页** | 0 | CPU / 内存 / 磁盘真实仪表盘 + 一键加速入口 + 系统概览 | 打开即采集，**每 1.5 秒刷新一次**；关闭窗口即停止刷新（无后台轮询） |
| **加速** | 1 | 一键加速：扫描预览 → 勾选 → 二次确认 → 执行 → 明细报告 | 扫描阶段**只统计不操作**；低风险清理项**默认勾选**，回收站等高影响项**默认不勾选**；进程结束项**默认不勾选** |
| **启动项** | 2 | 采集 5 类启动项来源，可逐项/批量禁用与恢复 | 进入页面后**后台线程自动枚举**（只读）；不做任何自动禁用；表格「选择」列默认全不勾选 |
| **存储** | 3 | 目录大小占比、大文件 Top 100、SHA-256 重复文件检测、回收站清理 | 默认分析盘符 **C:**；进入页面不自动扫描，需手动点「开始分析」；重复文件与删除操作均需手动勾选 + 二次确认 |
| **工具箱** | 4 | 截图、文件粉碎、剪贴板历史、录屏（规划中） | 截图默认保存至 **`图片\MiniStew截图`**（PNG）；文件粉碎默认 **1 次覆写**，需红色高危确认并手动输入「粉碎」；剪贴板历史监听**默认关闭**；录屏按钮**禁用不可点**，标注「规划中（即将推出）」 |
| **设置** | 5 | 高对比度主题、开机自启开关、日志与备份目录跳转、安全策略说明、关于信息、打开回收站与数据目录 | 主题与开机自启由用户显式切换并持久化到数据目录 `settings.json`；其余为只读说明与快捷跳转 |

### 1.2 两个独立防护/修复能力

| 能力 | 说明 | 默认状态 |
| --- | --- | --- |
| **弹窗拦截** | 按规则匹配窗口（标题/类名/进程），观察模式只记录日志；拦截模式仅发送 `WM_CLOSE` 关闭弹窗，**绝不结束进程**；白名单优先放行 | **默认关闭**（`Enabled=false`），模式默认 **`Observe`（观察）**；规则文件 `D:\MiniStew\Data\popup-rules.json`（D 盘不可用时回退 `%LOCALAPPDATA%\MiniStew`），首次运行自动创建默认规则 |
| **浏览器保护（BrowserGuard）** | 检测 Chrome / Edge / Firefox / 360 浏览器 / QQ 浏览器；一键修复被篡改的快捷方式（还原 Target 为浏览器主程序并清空 Arguments）、备份注册表相关项、检查常见配置项问题 | **不自动执行**，全部为手动触发；修复前**强制备份**：快捷方式备份至 `D:\MiniStew\Data\backup\shortcuts`，注册表备份以 JSON 追加写入 `D:\MiniStew\Data\backup\registry`；配置类问题**只提示不代改**（避免运行中被浏览器覆盖） |

### 1.3 能力明细

| 类别 | 说明 |
| --- | --- |
| 双进程架构 | `MiniStew.Service`（Windows Service / 前台模式）+ `MiniStew.UI`（WinForms），按需拉起 |
| 实时采集 | 内存 / CPU / 磁盘用量仪表盘，真实数据 1.5 秒刷新；采集实现全部为 P/Invoke 直读 |
| 一键加速闭环 | `AccelerationService.ScanAsync`（只扫描）→ `ExecuteAsync`（按选中项执行）→ `AccelerateReport`（磁盘释放、内存释放、清理项数、结束进程、失败明细、耗时） |
| 受保护进程 | 内置系统关键进程白名单（System / csrss / lsass / explorer 等），禁止误杀 |
| 内存优化 | `EmptyWorkingSet` + `SetProcessWorkingSetSizeEx` 裁剪工作集，不使用 WMI |
| 启动项管理 | 注册表 Run / RunOnce（含 WOW6432Node）、用户与公共启动文件夹、用户级计划任务，共 5 类来源 |
| 可逆禁用 | 禁用 = 移动到 MiniStew 备份位置（注册表备份键 / 备份目录 / 任务状态），**绝不删除**，可逐项或一键恢复 |
| 存储分析 | 目录大小占比、大文件 Top 100、SHA-256 重复文件检测（仅 < 500MB 文件参与哈希），后台可取消 |
| 回收站清理 | 文件清理一律走回收站（`SHFileOperation` + `FOF_ALLOWUNDO`），可从回收站还原 |
| 工具箱 | 截图（全屏 / 区域 / 窗口，PNG 或剪贴板）、文件粉碎（多次随机覆写后删除）、剪贴板历史（最近 50 条文本）、录屏（规划中） |
| 日志 | 轻量文件日志，默认 `D:\MiniStew\Data\Logs\MiniStew-YYYYMMDD.log`（D 盘不可用时回退 `%LOCALAPPDATA%\MiniStew\Logs`） |
| 可扩展 | 清理策略与采集器均为抽象基类（`CleanupStrategyBase` / `CollectorBase`），可直接继承扩展 |
| 开源许可 | MIT，允许自由商用与二次开发 |

> 说明：文件粉碎是本项目**唯一不可恢复**的操作，因此在 UI 上采用红色高危样式 + 列出文件名 + 要求手动输入「粉碎」才可执行。

---

## 二、架构

```
┌───────────────────────────────────────────────┐
│                 用户交互层                      │
│            MiniStew.UI (WinForms)             │
│  首页 / 加速 / 启动项 / 存储 / 工具箱 / 设置     │
└──────────────────────┬────────────────────────┘
                       │ 引用（同进程内直调）
              ┌────────▼────────────────────────┐
              │        MiniStew.Core            │
              │ · Models / Models.ThirdBatch    │
              │ · Interop（全部 P/Invoke 集中）  │
              │ · Collectors / Logging          │
              │ · Services：Cleanup / Process /  │
              │   Memory / Startup / Storage /   │
              │   PopupBlocker / BrowserGuard    │
              │ · Tools：Screenshot / Shredder / │
              │   ClipboardHistory               │
              │ · AccelerationService            │
              └────────▲────────────────────────┘
                       │ 引用
       ┌───────────────┴────────────────┐
       ▼                                ▼
┌──────────────────────┐      ┌──────────────────────┐
│ MiniStew.Service     │      │ 数据目录              │
│ · SCM 注册/延迟自启   │      │ D:\MiniStew\Data\    │
│ · 单例 + 心跳健康检查 │      │   MiniStew\          │
│ · --status/--scan/   │      │   Logs / Disabled-   │
│   --accelerate/      │      │   Startup / backup / │
│   --startup/--storage│      │   popup-rules.json   │
└──────────────────────┘      └──────────────────────┘
```

工程结构：

| 工程 | 目标框架 | 输出类型 | 职责 |
| --- | --- | --- | --- |
| `MiniStew.Core` | net8.0-windows | 类库 | 模型、P/Invoke、采集器、全部业务服务与工具实现 |
| `MiniStew.Service` | net8.0-windows | WinExe（可注册为 Windows Service） | 后台守护、命令行验证入口 |
| `MiniStew.UI` | net8.0-windows / WinForms | WinExe | 六大模块界面与交互确认 |

---

## 三、构建与运行

### 3.1 环境要求

- Windows 10 / 11 x64
- [.NET SDK 8.x](https://dotnet.microsoft.com/download/dotnet/8.0)（仅**编译**需要；发布出的单文件 exe 在目标机不需任何运行时）
  - 本机实测：**SDK 8.0.428**，安装目录 `D:\dotnet`，随附 `Microsoft.NETCore.App 8.0.34` / `Microsoft.WindowsDesktop.App 8.0.34`
- Git（可选）

### 3.2 编译

```powershell
# 本机全路径（已打开的老终端不会继承新 PATH）
D:\dotnet\dotnet.exe build "D:\develop\MiniStew\MiniStew.sln"

# Release
D:\dotnet\dotnet.exe build "D:\develop\MiniStew\MiniStew.sln" -c Release
```

实测结果：**生成成功，0 个警告，0 个错误**。

### 3.3 发布（自包含单文件）

```powershell
D:\dotnet\dotnet.exe publish "D:\develop\MiniStew\src\MiniStew.UI\MiniStew.UI.csproj" -c Release -r win-x64
D:\dotnet\dotnet.exe publish "D:\develop\MiniStew\src\MiniStew.Service\MiniStew.Service.csproj" -c Release -r win-x64
```

Release 配置已写入两个 `.csproj`，无需额外传参：

| 属性 | 取值 | 作用 |
| --- | --- | --- |
| `RuntimeIdentifier` | `win-x64` | 固定 x64 目标 |
| `SelfContained` | `true` | 自带 .NET 运行时，目标机无需安装 |
| `PublishSingleFile` | `true` | 输出单个 exe |
| `IncludeNativeLibrariesForSelfExtract` | `true` | 原生库内联进单文件 |
| `EnableCompressionInSingleFile` | `true` | 单文件压缩，显著减小体积 |
| `PublishReadyToRun` | `true` | 预编译热点代码，缩短冷启动 |
| `DebugType` | `embedded` | 调试符号内联，避免发布目录出现散落 pdb |
| `SatelliteResourceLanguages` | `zh-Hans;en` | 只保留中文/英文卫星资源，避免几十个语言包 |
| `AllowedReferenceRelatedFileExtensions` | 空 | 阻止引用工程的 pdb / xml 复制到发布目录 |

发布产物（实测，单目录仅一个 exe）：

| 产物 | 路径 | 体积 |
| --- | --- | --- |
| `MiniStew.UI.exe` | `src\MiniStew.UI\bin\Release\net8.0-windows\win-x64\publish\MiniStew.UI.exe` | **67.58 MB** |
| `MiniStew.Service.exe` | `src\MiniStew.Service\bin\Release\net8.0-windows\win-x64\publish\MiniStew.Service.exe` | **35.59 MB** |

### 3.4 发布方案与体积对比（含 AOT 结论）

| 方案 | UI | Service | 结果 |
| --- | --- | --- | --- |
| **NativeAOT**（`PublishAot=true` + `SelfContained` + `InvariantGlobalization` + `StripSymbols`） | — | — | ❌ **不可用**，还原成功但发布失败，SDK 原文：`NETSDK1175: 启用剪裁时，不支持或不推荐使用 Windows 窗体` |
| **自包含单文件 + 压缩 + ReadyToRun**（当前默认） | 67.58 MB | 35.59 MB | ✅ 采用 |
| 自包含单文件 + 压缩（关闭 ReadyToRun，实测对照） | 63.38 MB | 33.59 MB | 体积略小（−4.2 MB / −2.0 MB），但放弃预编译，冷启动更慢 |

**为什么不用 NativeAOT**：`MiniStew.UI` 使用 WinForms，SDK 明确不支持在开启剪裁的前提下构建 Windows 窗体（`NETSDK1175`）；而 `MiniStew.Service` 与 UI 共享 `MiniStew.Core`，Core 中的 Shell COM 接口、`ShellLink`、Win32 结构与 WinForms 组件交织，单独对 Service 开 AOT 会得到行为不一致的两套二进制，维护成本高于收益。因此两个工程统一采用 **自包含单文件**，并在代码层面继续保留 AOT 友好约束（无反射、无 `dynamic`、JSON 走 `JsonSerializerContext` 源生成），便于后续框架支持后平滑切换。

**为什么保留 ReadyToRun**：多出的约 6 MB 换来框架代码免 JIT，UI 冷启动更快，符合「轻量 + 秒开」的定位。

### 3.5 安装包（Inno Setup，默认装到 D 盘）

仓库内置 [installer/MiniStew.iss](installer/MiniStew.iss) 与简体中文语言包 [installer/ChineseSimplified.isl](installer/ChineseSimplified.isl)：

```powershell
# 先按 3.3 发布两个单文件 exe，然后编译安装包（需 Inno Setup 6）
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" "installer\MiniStew.iss"
# 产物：artifacts\MiniStew-1.0.0-Setup.exe（约 91.87 MB）
```

| 项目 | 默认位置 |
| --- | --- |
| 安装目录 | **`D:\MiniStew`**（安装向导中可改为任意盘符） |
| 程序文件 | `D:\MiniStew\MiniStew.UI.exe`、`D:\MiniStew\MiniStew.Service.exe` |
| 数据目录 | **`D:\MiniStew\Data`**（日志、设置、启动项备份、浏览器修复备份、弹窗规则） |
| 注册表标记 | `HKCU\Software\MiniStew\DataRoot = D:\MiniStew\Data` |
| 快捷方式 | 开始菜单 `MiniStew` + 可选桌面快捷方式 |
| 卸载 | 开始菜单「卸载 MiniStew」；**卸载只删程序与 DataRoot 值，完整保留 `Data` 中的用户数据** |

数据目录解析优先级：环境变量 `MINISTEW_DATA_ROOT` > 注册表 `DataRoot` > `D:\MiniStew\Data` > `%LOCALAPPDATA%\MiniStew`。若 D 盘不存在或不可写，程序自动回退到 `%LOCALAPPDATA%\MiniStew`，不会因磁盘缺失而启动失败。绿色单文件直接双击运行时，也会默认使用 `D:\MiniStew\Data`。

### 3.6 发布产物可运行性验证（本机实测）

| 验证项 | 方法 | 结果 |
| --- | --- | --- |
| Service 独立运行 | 清空 `DOTNET_ROOT`、`DOTNET_MULTILEVEL_LOOKUP=0` 后执行 `MiniStew.Service.exe --status` | ✅ 退出码 `0`，正常输出 CPU / 内存 / 磁盘 / Top 进程（内存 14.62 / 15.64 GB、C: 137.45 GB 可用等真实数据） |
| UI 双击可运行 | `Start-Process` 启动 `MiniStew.UI.exe`，等待 6 秒检查进程 | ✅ 进程存活，标题 `MiniStew — 轻量 PC 管家`，`Responding=True`，工作集约 163.4 MB；测试后已主动关闭 |
| 运行时依赖 | 上述两项均在 `DOTNET_ROOT` 为空的环境下执行 | ✅ 无需目标机安装 .NET 运行时，也不需要 `DOTNET_ROOT` |

### 3.7 运行与命令行验证入口

```powershell
# 前台模式启动守护进程（调试用）
Start-Process ".\src\MiniStew.Service\bin\Release\net8.0-windows\win-x64\publish\MiniStew.Service.exe"

# 注册 / 卸载 Windows 服务（需管理员权限）
Start-Process -Verb RunAs -FilePath ".\src\MiniStew.Service\bin\Release\net8.0-windows\win-x64\publish\MiniStew.Service.exe" -ArgumentList "--install"
Start-Service MiniStew
Start-Process -Verb RunAs -FilePath ".\src\MiniStew.Service\bin\Release\net8.0-windows\win-x64\publish\MiniStew.Service.exe" -ArgumentList "--uninstall"

# 拉起主界面
Start-Process ".\src\MiniStew.UI\bin\Release\net8.0-windows\win-x64\publish\MiniStew.UI.exe"
```

只读验证入口（不修改任何系统状态）：

```powershell
.\MiniStew.Service.exe --status                    # 一次性输出真实状态
.\MiniStew.Service.exe --scan                      # 一键加速扫描预览（只统计）
.\MiniStew.Service.exe --accelerate                # 仅低风险项 + 工作集裁剪（非交互）
.\MiniStew.Service.exe --startup                   # 枚举全部启动项（实测采到 21 项）
.\MiniStew.Service.exe --storage "D:\SomeFolder"   # 存储分析（不传目录默认 C:\）
.\MiniStew.Service.exe --startup-toggle "HKCU_Run|Weixin" off   # 禁用单个启动项（可逆）
.\MiniStew.Service.exe --startup-toggle "HKCU_Run|Weixin" on    # 恢复单个启动项
```

> `--startup-toggle` 的启动项 Id 格式为 `<位置键>|<值名或文件名>`，可从 `--startup` 输出直接复制。

### 3.8 启动项禁用后的存储位置（完全可逆，绝不删除）

| 启动项来源 | 禁用的实际动作 | 备份位置 | 恢复动作 |
| --- | --- | --- | --- |
| HKCU / HKLM Run、RunOnce、WOW6432Node | 读原值（含类型），写入备份键后从原键删除该值 | `HKCU\Software\MiniStew\DisabledStartup\<位置键>`，用 `<值名>#kind` 记录原值类型 | 按记录类型写回原键，并清理备份值与空备份键 |
| 用户 / 公共启动文件夹 | 文件整体移动到备份目录 | `D:\MiniStew\Data\DisabledStartup\user` 与 `...\common`，附 `.ministew.txt` 记录原路径 | 文件移回原启动文件夹 |
| 计划任务（用户级） | `schtasks /Change /TN <名> /DISABLE` | 任务留在系统中仅状态变更；记录写入 `D:\MiniStew\Data\DisabledStartup\disabled-tasks.txt` | `schtasks /Change /TN <名> /ENABLE` |

> 所有备份动作都是「先写备份、再改原位置」，任一步失败只记日志并计入失败明细，不影响其它条目。

---

## 四、持续集成

`.github\workflows\build.yml` 已提供 Windows 构建流水线：

| 环节 | 内容 |
| --- | --- |
| 触发 | `push` / `pull_request`（`main`、`master` 分支）、`workflow_dispatch` 手动触发 |
| Runner | `windows-latest` |
| SDK | `actions/setup-dotnet@v4`，`dotnet-version: 8.0.x` |
| 步骤 | `dotnet restore`（带 `-r win-x64`）→ `dotnet build -c Release`（`-warnaserror`）→ 分别 `dotnet publish` UI 与 Service → 打印两个 exe 体积 → `actions/upload-artifact@v4` 上传 |
| 产物 | `MiniStew.UI-win-x64`、`MiniStew.Service-win-x64`、`MiniStew-Setup-win-x64`（安装包默认 `D:\MiniStew`，各保留 7 天） |

---

## 五、安全边界

**MiniStew 明确不做的事：**

1. **不做病毒查杀**：没有病毒库、没有实时防护、没有行为拦截引擎，不替代任何杀毒软件。
2. **不做内核驱动防护**：纯用户态程序，不加载驱动、不挂钩内核回调、不做自保护，不防勒索/不防提权。
3. **不修改系统设置**：不关服务、不改策略、不动注册表里的系统关键项；设置页仅提供高对比度主题与自身开机自启两个显式开关，不静默更改任何系统项。
4. **不联网**：全部功能本地执行，不上传任何数据，无遥测。

**MiniStew 的安全承诺：**

| 承诺 | 具体实现 |
| --- | --- |
| 所有破坏性操作均需二次确认 | 结束进程、清理文件、恢复/禁用启动项、快捷方式修复、文件粉碎，全部弹窗列出具体对象后再执行 |
| 启动项禁用完全可逆 | 禁用 = 移动 / 改状态，从不删除；支持逐项恢复与「恢复全部备份」 |
| 文件删除走回收站 | `SHFileOperation` + `FOF_ALLOWUNDO`，可从回收站还原；受保护路径（`C:\Windows`、`$Recycle.Bin`、`System Volume Information`、`pagefile.sys` 等）拒绝操作 |
| 扫描与执行分离 | 扫描阶段只统计，不产生任何副作用；扫描结果由用户逐项勾选后才执行 |
| 受保护进程白名单 | System / csrss / lsass / explorer 等关键进程禁止结束 |
| 弹窗拦截不杀进程 | 拦截模式仅 `PostMessage(WM_CLOSE)`；观察模式只记录；默认关闭 |
| 浏览器修复先备份 | 快捷方式与注册表项修复前强制备份到 `D:\MiniStew\Data\backup` |
| 唯一不可恢复项有强提示 | 文件粉碎（1/3/7 次随机覆写后删除）为不可恢复操作，UI 使用红色高危确认并要求手动输入「粉碎」 |
| 无隐藏行为 | 无后台定时清理、无静默改配置、无开机自启写入（服务注册需用户显式执行 `--install`） |

---

## 六、与腾讯电脑管家对比

| 维度 | 腾讯电脑管家 | MiniStew（本仓库） |
| --- | --- | --- |
| 厂商 | 腾讯 | 社区开源 |
| 架构 | C++ / Qt 混合 | C# / .NET 8 + WinForms |
| 运行时依赖 | 自有运行时库 | **无**（自包含单文件） |
| 发布体积 | 安装包 ~150–250 MB | 单文件 UI 67.58 MB / Service 35.59 MB |
| 是否支持离线 | 部分功能在线 | 全部功能本地执行 |
| 许可证 | 闭源商业授权 | MIT |
| 扩展性 | 插件市场封闭 | 源码即文档，策略类可直接继承 |
| 适用场景 | 普通用户一站式管家 | 开发者 / 极客、定制化管理需求 |

---

## 七、开发计划 P0 – P3

| 优先级 | 阶段 | 内容摘要 | 状态 |
| --- | --- | --- | --- |
| **P0** | 基础框架 | 三工程搭建、Core 模型、Service 注册为 Windows Service、仪表盘 UI | ✅ 已完成 |
| **P1** | 数据采集 | CPU / 内存 / 磁盘实时监控（P/Invoke 直读）、心跳健康检查 | ✅ 已完成 |
| **P2** | 功能模块 | 一键加速（两阶段清理 + 进程管理 + 内存优化 + 编排）、存储分析（占比 + 大文件 + 重复文件 + 回收站）、设置中心 | ✅ 已完成 |
| **P3** | 体验打磨 | 启动项管理（5 类来源 + 可逆禁用）、工具箱、发布与 CI、文档收尾 | ✅ 已完成（录屏仍规划中） |

---

## 八、许可证

本项目采用 **MIT License**，完整文本见仓库根目录 [LICENSE](LICENSE)。

- 允许：自由使用、复制、修改、合并、发布、再授权、商业销售。
- 要求：保留版权声明与许可声明。
- 免责：软件按「原样」提供，不附带任何明示或暗示担保。

> 提交 PR 即表示同意以 MIT 协议授权你的贡献。

---

## 九、贡献指南

1. **Fork 本仓库**，从 `main` 切出分支 `feature/<your-name>` 或 `fix/<issue-id>`。
2. 遵循现有约定：命名空间 `MiniStew.<Project>.<Layer>`；类型后缀如 `CollectorBase`、`CleanupStrategy`、`*Manager`、`*Tool`；Win32 声明只允许出现在 `src\MiniStew.Core\Interop\`。
3. 保持 AOT 友好：不使用反射、不使用 `dynamic`；JSON 序列化必须经 `MiniStewJsonContext` 源生成，不新开 `JsonSerializer` 反射路径。
4. 新增破坏性操作必须同时具备：预览列表、二次确认、可逆或回收站兜底，并在 PR 描述中说明风险与权限要求。
5. 提交前确保 `dotnet build MiniStew.sln -c Release` 为 **0 警告 0 错误**，且 `dotnet test MiniStew.sln -c Release` 全部通过。
6. 涉及启动项、注册表、计划任务的改动，请在 PR 中附上禁用前后的实测输出，便于复核可逆性。
7. Issue 请按「Bug Report」/「Feature Request」模板填写；报告问题请附系统版本、MiniStew 版本与 `D:\MiniStew\Data\Logs` 中的相关日志片段。

---

**免责声明**：MiniStew 仅供学习与参考，请勿在生产环境中盲目使用其加速 / 清理功能。使用任何优化操作前建议备份重要数据。
*（内容由AI生成，仅供参考）*
