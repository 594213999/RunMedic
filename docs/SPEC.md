# sunwoo驱动大师 v1.0.4 — 行为规格书（只读逆向产出）

> 本文件只记录**观察到的行为事实**，用于 clean-room 独立实现。
> 不含任何原程序代码、资源、商标或文案。所有结论标注证据来源与置信度。

## 0. 证据来源与置信度图例

| 来源 | 方法 | 置信度 |
|---|---|---|
| **E1** 官方分发清单 | `download.sunwoosoft.com/sunwoo-driver/manifest.json`（HTTP 200，含 sha256） | 确定 |
| **E2** 安装器静态分析 | PE 头解析 + 节区表 + Authenticode 目录 | 确定 |
| **E3** 主程序字符串分析 | `sunwoo-driver.exe`（23.7 MB，未加壳）`.rdata` 扫描 | 高（字符串原文） |
| **E4** Rust 源码路径 | 编译期嵌入的 `src\xxx\mod.rs` 路径 | 高（模块划分） |
| **E5** 前端资源引用 | 二进制内 `/assets/...`、`index.html` 引用 | 中（结构，非内容） |

分析日期：2026-11-26。样本 SHA256 见 §1。

---

## 1. 软件身份

| 项 | 值 | 来源 |
|---|---|---|
| 产品名 | sunwoo驱动大师 | E1 |
| 版本 | 1.0.4 | E1 |
| publisher | 寻乌洋葱科技有限公司 | E1 |
| identifier | `com.sunwoo.driver` | E1 |
| defaultInstallDir | `%LOCALAPPDATA%\sunwoo驱动大师` | E1 |
| executableRelativePath | `sunwoo-driver.exe` | E1 |
| minWindowsVersion | win7 | E1 |
| 官方站 | https://sunwoosoft.com/sunwoo-driver | E1 |

**官方安装包校验（已验证）**
```
URL : https://download.sunwoosoft.com/sunwoo-driver/release/v1.0.4/sunwoo驱动大师_1.0.4_x64-setup.exe
size: 7,696,400 bytes
sha256: 13ad75a9dea1261a4bf662ca4f1965e1002b6dbd0dfacf029198e708de16a3f1
```

---

## 2. 技术架构

```
外层分发 installer（12.6 MB .exe）
  └─ PE32+ x64, Authenticode 已签名（Certum CA 链）
  └─ 节区含 .enigma1 / .enigma2  →  Enigma Protector 加壳
     用途：防逆向；真实代码被虚拟化，导入表被壳重建（Import RVA 0x14F000 落在节区外）

实际应用包（7.69 MB nsis-setup.exe）
  └─ NSIS 安装器，解出：
      ├─ sunwoo-driver.exe      23.7 MB  ← 真正的应用
      ├─ MicrosoftEdgeWebview2Setup.exe
      └─ $PLUGINSDIR/nsis_tauri_utils.dll   ← Tauri 标志
```

**主程序 `sunwoo-driver.exe`**
- PE32+ x64，**未加壳**（节区正常：.text/.rdata/.data/.pdata/.rsrc/.reloc）
- **Tauri 应用**：`tauri`(276)、`wry`(31)、`WebView2`(10)、`__TAURI_INVOKE__`(2)
- Rust crate 名：**`tauri_um_lib`**（源自 panic 路径字符串）
- 内部源码模块（E4）：
  - `src\dll_repair\mod.rs` — DLL 修复
  - `src\config.rs` — 配置
- 前端资源路径（E5）：`/assets/pay/wx.svg`、`/assets/icon/vip-gray.svg`、`/assets/img/kf-qrcode.png`

> 结论：**UI 是 Tauri + WebView2 的 HTML/JS 前端；后端逻辑在 Rust**。有 VIP/支付入口（vip-gray、pay/wx）。

---

## 3. 功能模块与 IPC 命令

从 `#[tauri::command]` 生成的字符串表还原（E3）：

| 命令名 | 推断职责 |
|---|---|
| `start_sfc_check` | 启动 SFC 检测 |
| `scan_runtime` | 扫描运行库 |
| `fix_runtimes` | 修复运行库（参数 `runtimeId`, `selectedDlls`） |
| `fix_runtime_progress` | 修复进度回调 |
| `dll_repair` | DLL 修复（对应 `src\dll_repair\mod.rs`） |
| `check_file_exists` | 单文件存在性 |
| `check_files_exist` | 批量文件存在性 |
| `get_disk_space_info` | 磁盘空间 |
| `format_bytes_str` | 字节格式化 |
| `check_permissions` | 权限检查（是否管理员） |
| `download_and_install` | 下载并安装 |

UI 侧对应五个标签页（官方页描述 + 前端结构）：
1. 运行库修复 2. .NET 运行库修复 3. 系统文件修复 4. 游戏组件修复 5. 系统 DLL 修复

---

## 4. 检测逻辑（核心）

### 4.1 VC++ 运行库（注册表卸载表）

**注册表键**（E3 原文）：
```
SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall
SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall
```
**读取值**：`DisplayName`、`DisplayVersion`

**架构判定**：`x86` / `x64` / `amd64`

**版本分组**：`2012` / `2013` / `2015-2022` / `2017-2022`

**版本匹配**：字符串包含 `14.` 前缀判定为 v14 系列（样本中见 `14.44.35211`）

**内部日志格式**（E3 原文）：
```
legacy=, v14_x64=, v14_x86=
```

### 4.2 DirectX / 游戏组件

**DLL 存在性清单**（E3 原文，去重）：
```
xinput1_4.dll
xinput9_1_0.dll
xactengine3_7.dll
dsound.dll
dinput8.dll
d3dcompiler_*.dll
dplayx.dll
dpvoa.dll          （疑为 dpvoice 的字符串粘连）
dsound.dll
dinput.dll
```

### 4.3 OpenAL

**检查路径**（E3 原文）：
```
\System32\OpenAL32.dll
\SysWOW64\OpenAL32.dll
```

### 4.4 VC++ 运行时 DLL 清单

**受检 DLL 家族**（E3 原文）：
```
msvcp80 / msvcp90 / msvcp100 / msvcp110 / msvcp120 / msvcp140
msvcr*
mfc*
concrt*
vcomp*
atl*
vcruntime140_1.dll
d3dcompiler_*
libeay32 / ssleay32
msxml*
winnls32
```
**搜索目录**：`\System32\`、`\SysWOW64\`

### 4.5 系统文件修复（DISM + SFC）

**执行命令**（E3 原文）：
```
DISM /Online /Cleanup-Image /CheckHealth
DISM /Online /Cleanup-Image /NoRestart      ← 实际为 /RestoreHealth /NoRestart
dism /Online /Cleanup-Image /NoRestart
SFC /scannow
```

**输出解析关键词**（E3 原文，用于判定结果）：
```
component store corruption
repairable
no component store corruption
no corruption was detected
```

**超时**：字符串中见 `10`、`30`（推断为 10–30 分钟等待）

---

## 5. 官方下载源映射（完整）

从 `.rdata` 还原的「组件 → URL」表（E3）。**全部为厂商官方域名**：

| 组件 | URL |
|---|---|
| VC++ 2005 x64 | `https://download.microsoft.com/download/8/B/4/8B42259F-5D70-43F4-AC2E-4B208FD8D66A/vcredist_x64.EXE` |
| VC++ 2005 x86 | 同上目录 `vcredist_x86.EXE` |
| VC++ 2008 x64 | `https://download.microsoft.com/download/5/D/8/5D8C65CB-C849-4025-8E95-C3966CAFD8AE/vcredist_x64.exe` |
| VC++ 2008 x86 | 同上 `vcredist_x86.exe` |
| VC++ 2010 x64 | `https://download.microsoft.com/download/1/6/5/165255E7-1014-4D0A-B094-B6A430A6BFFC/vcredist_x64.exe` |
| VC++ 2010 x86 | 同上 `vcredist_x86.exe` |
| VC++ 2012 x64 | `https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x64.exe` |
| VC++ 2013 x64 | `https://aka.ms/highdpimfc2013x64enu` |
| VC++ 2013 x86 | `https://aka.ms/highdpimfc2013x86enu` |
| VC++ 2015-2022 x64 | `https://aka.ms/vs/17/release/vc_redist.x64.exe` |
| VC++ 2015-2022 x86 | `https://aka.ms/vs/17/release/vc_redist.x86.exe` |
| DirectX (Jun2010) | `https://download.microsoft.com/download/8/4/a/84a35bf1-dafe-4ae8-82af-ad2ae20b6b14/directx_Jun2010_redist.exe` |
| OpenAL | `https://www.openal.org/downloads/oalinst.zip` |
| .NET Framework 4.8 | `https://go.microsoft.com/fwlink/?linkid=2088631` |
| .NET Desktop Runtime 6.0.36 | `https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/6.0.36/windowsdesktop-runtime-6.0.36-win-x64.exe` |
| 更新检查 | `https://update.sunwoosoft.com/sunwoo-driver/release/latest.json`（minisign 公钥验证） |

> **关键结论**：所谓"官方源"就是微软/OpenAL 官方地址，与厂商自己的 CDN 无关。
> 我们的实现可以直接用同一批 URL，并加 Authenticode 验签，比原程序更严格。

---

## 6. 权限与提权

- 检测阶段：**不需要管理员**（仅读注册表与文件系统）
- 修复阶段：`ShellExecute` + `runas` 触发 UAC（E3 原文 `runas`、`UAC`）
- 有 `check_permissions` 命令用于启动时探测

---

## 7. 与原实现的差异设计（我们的实现）

| 维度 | 原软件 | 本实现（RunMedic） |
|---|---|---|
| UI 技术 | Tauri + WebView2（需 WebView2 运行时，Win7 需另装） | **C# WinForms 单文件 exe，零依赖，Win7 SP1 直接跑** |
| 代码 | 闭源 + Enigma 加壳 | **完全开源**（MIT），可审计 |
| 下载校验 | 仅 https | **https + Authenticode 签名验证 + SHA256 清单** |
| 驱动 | 闭源驱动库 | **Windows Update Agent 官方源 + HardwareID 精确匹配** |
| 遥测 | 有账号/支付/VIP | **无账号、无遥测、无网络除非用户点修复** |
| 商标 | sunwoo驱动大师 | RunMedic（无关联，独立品牌） |

### 明确不做的事

- 不复制原程序的任何代码、图标、文案、配色
- 不调用 `sunwoosoft.com` 的任何接口
- 不实现 VIP/支付/登录
- 不使用 Enigma 或任何加壳
- 不下载单个 DLL 文件覆盖系统目录（这是原实现的风险点，我们拒绝）

---

## 8. 未解明的部分（诚实标注）

| 项 | 状态 | 原因 |
|---|---|---|
| DISM 具体参数组合 | 部分 | 字符串粘连，`/RestoreHealth` 与 `/NoRestart` 分开出现 |
| 修复 UI 的交互细节 | 未解 | 前端资源被 Tauri 压缩嵌入，未提取 |
| 驱动模块是否存在 | 存疑 | 产品名含"驱动"，但字符串中未见 SetupAPI 驱动安装调用；可能仅检测不安装 |
| VIP 功能边界 | 未解 | 见 `vip-gray.svg`、`pay/wx.svg`，具体限制未知 |
| Rust 业务源码 | 未反编译 | Tauri 主程序虽未加壳，但 Rust 优化后反编译可读性差；已用字符串+路径证据替代 |

---

## 9. 结论

**原软件的"官方源安全修复"这一核心主张是真实的**：下载源确实全部指向微软/OpenAL 官方域名。
这让我们可以合法地实现同样行为——因为**这些 URL 属于公共资源，不属于 sunwoo**。

真正需要独立实现的是：
1. 检测逻辑（注册表键、DLL 清单、版本判定）— **已从二进制中取得事实**
2. UI 交互（五模块 + 一键检测）
3. 下载/验签/静默安装流水线
4. 驱动检测（用 WUA，比原实现更安全）

以上均可用公开 API 与已知事实独立实现，不构成对原程序的复制。
