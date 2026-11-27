# RunMedic · 运行库与系统修复

> 一个免费、开源、可审计的 Windows 运行环境修复工具。
> 检测并修复 VC++ 运行库、.NET、DirectX/游戏组件、系统 DLL、系统文件，以及通过 Windows Update 官方源更新驱动。

**单文件 505 KB，零外部依赖，Windows 7 SP1 及以上直接运行。**

---

## 这是什么

RunMedic 把分散在五六个地方的 Windows 运行环境问题收敛成三步：**一键检测 → 逐项勾选 → 一键修复**。

它不会做这些事（很多同类工具会）：

- ❌ 不下载单个 DLL 文件覆盖系统目录
- ❌ 不捆绑、不改主页、不装推广软件
- ❌ 不需要账号、不登录、不上传任何数据
- ❌ 不静默刷写固件
- ❌ 不使用任何加壳或混淆

## 功能

| 模块 | 检测内容 | 修复方式 |
|---|---|---|
| **运行库修复** | VC++ 2005 / 2008 / 2010 / 2012 / 2013 / 2015-2022，x86 + x64 共 12 项 | 微软官方安装包，静默安装 |
| **.NET 运行库修复** | .NET Framework 4.8（注册表 Release 判定）、.NET Desktop Runtime 6/8 | 微软官方安装包 |
| **系统文件修复** | DISM / SFC 可用性、WinSxS 组件存储、上次 SFC 结论 | `DISM /RestoreHealth` + `sfc /scannow` |
| **游戏组件修复** | DirectX 9/10/11、XInput、XAudio2、XACT、DirectPlay、OpenAL、PhysX、XNA（14 组） | DirectX June 2010 / OpenAL 官方包 |
| **系统 DLL 修复** | 34 个 Windows 核心 DLL 存在性 | 只走 SFC/DISM，**不覆盖文件** |
| **驱动更新** | Windows Update 官方源，按 HardwareID 精确匹配本机硬件 | WUA 官方下载安装，固件项排除 |

## 安全设计

这是本项目与同类工具最大的区别。每一条都可以在源码里核对：

### 1. 每一行下载都验签

```csharp
// RepairEngine.cs —— 下载后、执行前
if (Signer.LooksLikePe(dl.Path))
{
    bool ok = Signer.Verify(dl.Path, out why);   // WinVerifyTrust
    if (!ok) { Log.Error("签名校验未通过，拒绝执行"); continue; }
}
```

用 Windows 自身的 `WinVerifyTrust` 校验 Authenticode 签名。签名无效、未签名、证书过期、根证书不受信任——任何一项不过就**不执行**。

### 2. 只允许 https，拒绝私网地址

`Downloader.IsAllowedUrl()` 拒绝 `http:` / `file:` / `ftp:`，以及 `127.0.0.1`、`192.168.x`、`10.x`、`169.254.x`、`localhost`。防 SSRF 与 NTLM 外带。

### 3. 逐项可控，只修用户勾选的项

修复队列**只包含用户实际勾选的项**，不存在"检测出什么就修什么"的隐式行为。
「无法判定」的项在 UI 上禁用复选框，并在数据层由 `CheckItem.Selectable` 与
`RepairEngine` 双重拦截。

### 4. 只修"确认缺失"，不碰"无法判定"

`CheckStatus` 有四种状态：`Ok` / `Missing` / `Outdated` / `Unknown`。
**`Unknown` 永远不进修复队列**——无法判定不算缺失，宁可不修也不乱修。

### 5. 系统 DLL 只用 SFC 修，不用文件覆盖

系统 DLL 缺失说明系统映像受损。从网上抓一个"同名文件"放回 System32 是**危险且错误**的：版本不匹配会让情况更糟。RunMedic 对这类项只提供 `sfc /scannow` 与 `DISM /RestoreHealth`。

### 6. 固件更新永不自动执行

固件（BIOS/UEFI/EC）刷写中断可能导致设备无法启动。代码里有**双保险**：

```csharp
// DriverModule：固件标为 Unknown，不进修复队列
// RepairEngine：即使上游被改动，引擎层再次拒绝
if (Modules.DriverModule.IsFirmware(item.Id))
{
    r.Outcome = RepairOutcome.Skipped;
    r.Message = "固件更新不在自动修复范围内…请到厂商官网手动更新";
    return r;
}
```

### 7. 驱动按 HardwareID 精确匹配

不使用任何自建驱动库。通过 Windows Update Agent 查询官方驱动更新，再用 `Win32_PnPEntity` 收集本机全部 HardwareID 做精确匹配——不匹配的项标为 `Unknown`，不会推荐给用户。

### 8. 修复前可选创建还原点

```
Checkpoint-Computer -Description "RunMedic 修复前自动还原点" -RestorePointType MODIFY_SETTINGS
```

失败不阻断（只记警告），成功则给用户一条退路。

### 9. 全程可审计日志

- 内存缓冲（UI 实时显示）+ 磁盘滚动文件 `%ProgramData%\RunMedic\logs\yyyy-MM-dd.log`
- 每次下载记录 SHA256
- 每次执行记录退出码与输出摘要
- 日志自身异常绝不外抛

## 快速开始

### 使用

1. 下载 / 编译得到 `RunMedic.exe`
2. 双击运行（**检测不需要管理员权限**）
3. 点「一键检测」
4. **在右侧列表逐项勾选**要修复的内容（见下）
5. 点「一键修复」
6. 若修复涉及系统文件、驱动或运行库/组件安装，程序会提示以管理员身份重启
   （VC++、DirectX 等安装包的壳普遍要求管理员权限，非提权连静默解包都无法启动）

### 逐项勾选

检测完成后，右侧表格每行前面有一个「修复」复选框：

| 行为 | 说明 |
|---|---|
| **自动勾选** | 默认只勾选「缺失」项；「可更新」（如驱动有新版本）**不会**自动勾选，避免擅自升级 |
| **缺失项置顶** | 列表按 缺失 → 可更新 → 无法判定 → 正常 排序，需要处理的永远在最上面 |
| **不可勾选项** | 「正常」无需修复；「无法判定」一律灰色禁用——判定不了的东西不能拿去修 |
| **本页全选** | 勾选当前模块的全部可修复项（作用域仅限本页） |
| **清空全部选择** | 跨所有模块清空，因为「一键修复」是全局作用域 |
| **跨模块保留** | 切换模块页签不会丢失已勾选状态 |

勾选状态显示在详情头部，例如 `本页已选 8/8    全部已选 15/19`。
修复前的确认框会按模块分组列出将要修复的内容。

### 从源码构建

只需要 .NET Framework 4.x 与 C# 编译器，**不需要 Visual Studio 完整安装**：

```powershell
.\build.ps1              # 编译到 dist\RunMedic.exe
.\build.ps1 -Run         # 编译并运行
.\build.ps1 -Clean       # 清理
```

`build.ps1` 会按以下顺序寻找编译器：

1. Visual Studio / Build Tools 的 Roslyn（`vswhere` 定位，支持现代 C#）
2. 常见安装路径下的 Build Tools
3. 兜底：`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（C# 5）

## 验证

项目自带五套可复现的验证入口，全部**不依赖 GUI 操作**：

```powershell
.\dist\RunMedic.exe --selftest    # 检测原语自检（11 项）
.\dist\RunMedic.exe --diag        # 逐项输出检测结果，供人工核对
.\dist\RunMedic.exe --verifytest  # 下载与验签链路（真实下载 + 正负例）
.\dist\RunMedic.exe --uitest      # UI 冒烟（建窗体、跑检测、切页签）
.\dist\RunMedic.exe --dryrun      # 修复流程演练（下载+验签，不安装）
.\dist\RunMedic.exe --payload     # 各官方包的执行计划（只解析不安装）
.\dist\RunMedic.exe --installone vc2005_x64   # 单包真实安装验证（会提权+弹UAC）
```

实测记录（2026-11-26，Windows 11 / Intel Arc 笔记本）：

| 验证 | 结果 |
|---|---|
| `--selftest` | 11 项全部 OK；卸载表 259 条、VC++ 12 项、WUA 6 个驱动更新、593 个 HardwareID |
| `--verifytest` | 下载 24.4 MB 微软官方包 → 验签「签名有效」；自建未签名 exe 被拒（`TRUST_E_NOSIGNATURE`）；SHA256 不匹配被拦截；缓存复用正常 |
| `--uitest` | 窗体 1142×776 正常显示；控件树完整；检测 8.8 秒完成；6 模块切换正常 |
| `--dryrun` | 15 项修复队列全部有修复路径；固件 1 个、进队 0 个；OpenAL 演练停在"已验签未安装" |
| `--payload` | 8 个官方包执行计划全 [OK]：vc2005→msiexec /qn、vc2008/2010→壳直传、DirectX→预解压 DXSETUP |
| `--installone vc2005_x64` | 提权真实安装：验签 → 预解压 → msiexec /qn → 退出码 0 → 复核 Ok，1.9 秒完成，无弹窗 |
| `--installone vc2008_x64` | 提权真实安装：壳静默安装 → MSI 日志 Installation completed successfully → 复核 9.0.30729.6161 |

### 安装包壳类型与参数分派（实测）

不同年代的微软安装包用了三种自解压壳，参数语法完全不同——直接把 MSI 参数
传给壳会触发 "Command line option syntax error" 弹窗（修复前的真实 bug）：

| 包 | 壳类型 | 特征 | 静默方式 |
|---|---|---|---|
| VC++ 2005 / DirectX June2010 | WEXTRACT | PE 内含 `WEXTRACT` 字符串 | 先 `/Q /T:dir /C` 预解压出内层 MSI/setup，再分别用 msiexec /qn 或 /silent 执行 |
| VC++ 2008 / 2010 | IExpress | PE 内含 `_sfx_manifest_` | 官方参数直传（壳把 /q、/qb 透传给内层安装器）；不支持 extract-only 预解压 |
| VC++ 2012 及以后 | WiX Burn | PE 段名 `.wixburn8` | 不是自解压壳，/quiet /norestart 原生支持 |

## 已知限制

诚实列出，不掩饰：

| 项 | 说明 |
|---|---|
| DISM/SFC 耗时 | 10–60 分钟，且需要管理员。程序会提示但无法加速 |
| 驱动匹配依赖 Windows Update | 厂商未向 WU 推送的驱动，本工具查不到。这是设计取舍：宁可查不到，也不接不可信来源 |
| VC++ 2010 安装包本机装不上 | 三次提权实测壳均退出码 5（无日志、无弹窗、进程正常退出），疑似 VS2010 安装框架与 Win11 环境不兼容。程序会干净报错，不会静默失败；需要时可手动安装 VC2010 SP1 合并包 |
| VC++ 2005/2008 在 Win11 | 微软已停止支持。本机实测 2005/2008 x64 均能静默装上（见验证记录），但其他环境不保证 |
| DirectX 修复粒度 | June 2010 是整体包，不能单独装某个 `d3dx9_xx.dll` |
| 非 PE 文件无 Authenticode | OpenAL 提供的是 zip，只能靠 https 传输保证，无法验签 |
| 仅 Windows | 未做跨平台，也不打算做 |

## 与原软件的关系（重要）

本项目的**功能需求**参考了 `sunwoo驱动大师 v1.0.4` 的产品说明与行为观察，但：

- **代码 100% 独立实现**，未复制原程序任何代码
- **未使用**原程序任何图标、图片、文案、配色、商标
- **不调用** `sunwoosoft.com` 的任何接口
- 分析过程与证据见 [`docs/SPEC.md`](docs/SPEC.md)，其中只记录**行为事实**（如检测哪些注册表键、下载哪些官方 URL），不含原程序实现代码

原软件的"官方源安全修复"这一主张经核实是真实的：其下载源确实全部指向
`download.microsoft.com` / `aka.ms` / `openal.org` 等官方域名。
这些 URL 属于公共资源，不属于 sunwoo。本项目使用同一批官方地址，但增加了
原程序没有的 **Authenticode 验签** 环节。

本项目与寻乌洋葱科技有限公司（sunwoo）**没有任何关联**，未获其授权或背书。

## 目录结构

```
RunMedic/
├── build.ps1                 # 构建脚本（自动定位 Roslyn）
├── dist/                     # 编译产物
├── docs/
│   └── SPEC.md               # 行为规格书（逆向分析产出，仅记录行为）
└── src/
    ├── Program.cs            # 入口 + 自检
    ├── app.manifest          # asInvoker + Win7~11 兼容 + PerMonitorV2 DPI
    ├── app.ico               # 程序图标（程序化生成）
    ├── Core/
    │   ├── Log.cs            # 双通道日志
    │   ├── Models.cs         # CheckItem / ModuleResult / CheckStatus
    │   ├── Win32.cs          # 注册表 32/64 双视图、进程、提权
    │   ├── Signer.cs         # WinVerifyTrust 验签
    │   ├── Downloader.cs     # https-only 下载 + SHA256 + 进度节流
    │   ├── WindowsUpdate.cs  # WUA 驱动搜索/安装
    │   ├── Catalog.cs        # 组件与官方源清单
    │   └── RepairEngine.cs   # 三条修复通道
    ├── Modules/              # 六个检测模块
    │   ├── VCRuntimeModule.cs
    │   ├── DotNetModule.cs
    │   ├── SystemFileModule.cs
    │   ├── GameComponentModule.cs
    │   ├── SystemDllModule.cs
    │   └── DriverModule.cs
    ├── Ui/
    │   ├── MainForm.cs       # 主窗体
    │   └── UiProbe.cs        # 测试访问器（partial）
    └── *Test.cs / Diag.cs    # 五套验证入口的实现
```

## 许可

[MIT](LICENSE)。可自由使用、修改、分发，包括商业用途，保留版权声明即可。

## 免责声明

见 [DISCLAIMER.md](DISCLAIMER.md)。简言之：**本软件按"现状"提供，修复系统文件与驱动存在风险，请先备份重要数据并创建还原点。**
