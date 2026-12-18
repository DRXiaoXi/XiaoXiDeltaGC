# 晓夕洲GC检测工具 (XiaoXiDeltaGC)

> 本仓库仅用于托管 **晓夕洲GC检测工具 (XiaoXiDeltaGC)** 的正式版安装包、绿色便携包与客户端自动更新源（不含源代码）。

## 最新版下载

请前往右侧 **[Releases 页面](https://github.com/DRXiaoXi/XiaoXiDeltaGC/releases/latest)** 下载：
- **XiaoXiDeltaGC_vX.Y_Setup.exe**：原生暗黑安装向导（带开始菜单/桌面快捷方式与卸载入口）
- **XiaoXiDeltaGC_vX.Y_Portable.zip**：免安装绿色便携包（解压即用）
- **XiaoXiDeltaGC.exe** + **update_manifest.json** + **SHA256SUMS.txt**：客户端自动更新与完整性校验文件

## 100% 安全与反作弊声明
- 仅以只读共享方式（FileShare.ReadWrite）解析本地《三角洲行动》Saved\Logs 日志文件。
- **零进程注入、零 Hook、零内存读写、零驱动加载、零修改游戏文件**，完全不触碰 ACE 反作弊。
- 自动更新过程强制校验 **SHA-256 指纹** 与 PE 头，校验失败自动中止，绝不替换本地主程序。

## 核心功能亮点 (v2.6)
1. **30 秒周期 GC 延迟与 CPU 线程调度诊断**：精准识别 Intel 大小核 / Win10 8P8T 缺核、AMD 双 CCD、-corelimit 过低、中文全角等号失效与 Process Lasso 硬锁核 (ErrorCode: 0057)。
2. **局内估算 FPS 与大卡顿 / 逐帧微卡顿归因**：自动排除切屏 5 FPS 伪卡顿，关联重任务、外设断连、新 PSO 编译与外部阻塞。
3. **非 GC 周期性卡顿 & 启动 3–5 分钟风暴体检**：识别游戏加加 481s 定时掉帧、无线外设断连及 ACE-PBC 启动冷启动窗口。
4. **着色器缓存完整性校验 & 重预热界限**：标准日志即可直接识别预热总进度 (OverallProgress < 100%)、进图读条预编译耗时与 N 卡着色器缓存非默认值。
5. **画质与纹理流送底层体检**：识别 900 MB 流送池封顶错配、低纹理 80 MB 雷区、低纹理流送关闭贴花多线程反向优化与高视距虚拟纹理池暴涨。
6. **AI 协同排障中心 & 自动更新**：一键生成玩家友好的 AI 排障提示词（支持本机 AI 直连本地 HTTP API 与网页端 AI 免 API 包），支持 GitHub + 国内镜像自动检测更新。