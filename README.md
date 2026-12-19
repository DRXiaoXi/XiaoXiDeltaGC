# 晓夕洲GC检测工具 (`XiaoXiDeltaGC` v2.6.2)

> **开源协议**：原创代码以 **[GPL-3.0-only](LICENSE)** 发布｜**官网下载**：https://deltaxiaoxi.xin/gc/ ｜**Releases**：https://github.com/DRXiaoXi/XiaoXiDeltaGC/releases/latest

## 一、工具简介

面向《三角洲行动》（天美工作室群旗下琳琅天上工作室 Team Jade，UE4.24 Shipping / DX12）玩家的轻量级绿色性能体检与 **AI 协同排障** 工具，基于 Windows 内置 `.NET Framework 4.x` 编译（零外部依赖、单文件仅 ~600 KB、内嵌高清图标、开箱即用），纯只读解析游戏日志即可一键诊断 **GC 卡顿、局内帧率走势、9 大已知卡顿元凶、着色器预热完整性、内存泄漏与硬件线程配置**，内置高上下文提示词引擎与自建服务器 + GitHub 双通道自动更新。

### 六大核心功能页签（v2.6.2）

1. **GC 延迟分析**
   - 自动扫描 **WeGame 国服 / 官方独立启动器 / Steam 国际服** 的 `DeltaForce\Saved\Logs`，支持直接拖放 `.log` / 文件夹 / **10GB+ `.zip` / `.7z` / `.rar` 压缩包**流式解析，自动识别 **XOR-`0x5C` 加密**与明文日志；
   - 精准区分 **实战 30s 周期 GC**、**大厅/特勤处 GC** 与 **按 Esc 进设置 / `OnTrimMemory` 触发的强制长 GC**；
   - 支持 `-alllog` 子阶段拆解（`Mark` / `Reachability` / `Gather` / 每 10 万活跃对象归一化耗时）与 CPU 智能诊断（AMD 双 CCD 含 `9955HX`/`7945HX3D`、Intel 大小核、`8P8T` 关 E 核 + 关超线程饥饿预警、`-corelimit` 全角等号失效、`ErrorCode 0057` 硬锁核冲突）；
   - 支持可折叠结构化诊断卡片、一键复制推荐启动项、图表/表格拖拽分隔与 **「全会话对比」** 弹窗。
2. **估算 FPS 曲线**
   - 基于 UE4 日志行头 `[时间戳][帧号 mod 1000]` 零开销步进采样，按 `ΔFrame / ΔTime` 自动过滤回绕与静默间隙，每 2 秒分桶还原**局内估算均值 FPS、P50 中位数、P10 低帧与整局帧率趋势曲线**（支持导出高清 PNG）。
3. **卡顿元凶 / Jank / 周期体检与着色器核算（双健康卡片）**
   - **非 GC 周期性卡顿 & 3–5 分钟风暴体检**：精准识别 **游戏加加 481s 掉帧与微卡顿**、**ACE-PBC 客户端启动第 3–5 分钟冷启动风暴（`+155s..+330s`）**、**1–5 秒级帧间纯等待谐波周期**、**音频/USB 外设周期性断连（25–35s）** 与外部阻塞型大卡顿；自动剔除切屏后台 `5 FPS` 伪卡顿；
   - **着色器 (PSO) 预热完整性与独立核算**：标准日志与 `-alllog` 均直接提取 `OverallProgress`（0–100%）、`PrecompilePSOInLaunch`、进图读条预编译耗时、DXCache 体积与缓存失效标记，精准拦截缓存丢失导致的静默重编抽帧；同时检查 N 卡「着色器缓存大小」是否被误改为非 `DriverDefault`；开启 `-alllog` 后额外核算表外新 PSO 尖峰次数与耗时占比，输出 **红线建议重预热 / 黄线观察下局 / 绿线免重预热** 三档判定；
   - 统计全部非 GC **`FHeavyTaskMonitor`（≥10 ms）+ `LogLuaPerfData` 单帧暴涨 + 3D 图标捕获 + 流送节流** TOP 元凶榜。
4. **内存与对象走势**
   - 双轴可视化展示 **活跃 `UObject` 数**（左轴）与 **Lua 虚拟机内存 MB**（右轴），自动计算 **10 分钟线性增长斜率**排查泄漏趋势，记录 `OnTrimMemory`、流送及 RT 池新建次数。
5. **硬件与渲染体检（分类筛选 + 搜索 + 完整详情栏）**
   - 一览真实 CPU/内存/VRAM、真实显卡 vs D3D12 识别显卡、NVIDIA `621.x` 驱动提示、`-corelimit` / `Cores` / `TaskGraph` / `GC NT`、DLSS 版本与预设、音频断连及 `LogPerfGear` 画质档位；
   - 支持在**标准日志与 `-alllog` 下均识别纹理池阶梯（低纹理 80–180 MB 过窄 + 网格池 150 MB 雷区 / 高纹理 680–1000 MB 甜点 / 极致极限 900 MB 封顶）**、大地图区块流送（`StreamingQuality`）、纹理过滤（`1x–16x`）及视距/体积雾/阴影/反射/光追 AO/粒子等高开销画质体检。
6. **AI 协同排障中心（大白话表达与防误判红线）**
   - 内置 **6 大动态排查剧本**（综合全科、外部阻塞/WPR 深度取证、GC/CPU 调优、着色器/900MB 流送池/621.x 驱动、网页端免 API 完整包、远程协助给对方电脑 AI Agent 取证），根据当前日志检出问题自动高亮 **`推荐`**；
   - 支持 **本机 AI Agent（直连 `127.0.0.1` API）** 与 **网页端 AI（免 API 完整包）** 双模式一键复制或导出 `.md`，强制内嵌 100% 只读反作弊安全红线与 Tier-1/Tier-2 证据分级规范。
7. **对局期只读实时监听 + 圆角置顶悬浮 HUD + 本地 Agent HTTP API**
   - 纯只读追踪 `DeltaForce.log`（支持游戏重启自动重置）并联动圆角半透明置顶浮窗（支持拖拽、透明度调节与鼠标穿透）；
   - 默认在 `http://127.0.0.1:19731` 暴露免令牌本机 REST API（含 `/api/v1/help`、`/api/v1/prompt`、`/api/v1/session`、`/api/v1/export` 等），发现文件位于 `%LOCALAPPDATA%\XiaoXiDeltaGC\agent_api.json`，详阅 [AGENT_API.md](AGENT_API.md)。

---

## 二、安全与反作弊声明

- **100% 纯只读磁盘日志解析**：零进程注入、零 Hook、零内存读写、零驱动加载、零修改游戏文件、绝不上传任何游戏日志或个人数据，完全不触碰 ACE 反作弊。
- **自动更新说明**：客户端默认优先直连自建更新源 `https://deltaxiaoxi.xin/xiaoxideltagc/update_manifest.json`，不可达时自动回退至 GitHub Releases 与国内镜像；更新过程强制校验 SHA-256 指纹与 Windows PE 文件头，校验失败自动中止并保护本地主程序。
- **说明**：日常游玩建议保持标准日志（勿常驻 `-alllog`）；深度排查 GC 子阶段、逐帧微卡顿或着色器占比时，可临时加启动项 `-alllog -LOCALLOGTIMES` 打 1 局后导入分析，排查完再删。

---

## 三、命令行用法

```powershell
# 启动图形界面（默认开启本地 Agent API: http://127.0.0.1:19731）
.\XiaoXiDeltaGC.exe

# 指定 Agent API 端口或关闭 API
.\XiaoXiDeltaGC.exe --api-port=19800
.\XiaoXiDeltaGC.exe --no-api

# 启动并直接打开置顶浮窗
.\XiaoXiDeltaGC.exe --hud

# 命令行分析单个日志、目录或 .zip / .7z / .rar 压缩包并输出完整体检报告
.\XiaoXiDeltaGC.exe --analyze "C:\Path\To\Logs.zip" --compare --md report.md
```

---

## 四、从源码重新编译与打包安装包

```powershell
# 仅重新编译主程序 XiaoXiDeltaGC.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 一键编译并打包安装程序 (Setup.exe) + 便携绿色包 (Portable.zip) + SHA256 + 更新清单
powershell -ExecutionPolicy Bypass -File .\package.ps1
```

---

## 五、开源协议（License）

本项目原创源代码以 **[GNU General Public License v3.0 only (`GPL-3.0-only`)](LICENSE)** 开源发布。

- 你可以自由阅读、学习、修改与分发本项目代码；
- 任何基于本项目的修改版或衍生软件在分发时**必须同样以 `GPL-3.0-only` 开源**并保留原作者版权声明；
- 本软件不附带任何担保（参见 `LICENSE` 第 15–16 条）。
- 《三角洲行动》及相关商标归其权利人所有；本项目为个人玩家工具，与游戏开发商、发行商及反作弊服务商无隶属或授权关系。
