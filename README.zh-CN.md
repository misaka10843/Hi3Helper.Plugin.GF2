<div align="center">

# Hi3Helper.Plugin.GF2

[English](./README.md) · **简体中文**

为 [Collapse Launcher](https://collapselauncher.com/) 开发的第三方插件，支持 **少女前线2：追放** 的下载、更新与启动。

**支持区服**：中国大陆官服。

</div>

> [!IMPORTANT]
> 本插件并非由 Collapse 官方维护。插件相关问题请在本仓库提交。
>
> GF2 分发目录发布后才能使用在线分发与自更新。

## ✨ 功能

- 版本检测：获取官方客户端与资源版本。
- 游戏管理：支持下载、安装、更新、启动与断点续传。
- 完整性验证：最多四路并行校验并上报实时校验吞吐速度，安装、更新后校验客户端和资源文件，并修复缺失或损坏的文件。
- 信息获取：显示官方新闻、轮播图与动态背景，视频不可用时回退至图片。
- 社交媒体栏：提供官方社区入口与微信公众号二维码。
- 进度显示：显示下载速度与安装阶段，并写入本地诊断日志。

目前不支持预下载、增量补丁、其他区服与启动器内游戏设置。

## 🧩 安装插件

1. 获取构建工作流生成的安装包，或下载已发布的版本。
2. 在 Collapse 中打开 **设置 → 插件管理菜单**。
3. 选择添加 `.zip` 或 `manifest.json`，导入安装包后重启启动器。

请使用 Indexer 生成的安装包，其内部文件使用 Brotli 压缩。直接压缩 DLL 得到的普通 ZIP 无法作为插件安装包使用。

插件使用 Core API `0.1.6`，已对接 Collapse Launcher `1.84.10`。

## 🔨 开发

需要 Windows x64、PowerShell 7、`global.json` 指定的 .NET SDK，以及 Native AOT 所需的 MSVC 和 Windows SDK。

```powershell
git submodule update --init --recursive
./CompileAOTAndShip.bat
```

脚本会校验 Indexer、编译 Native AOT、分离调试符号，并验证清单及安装包。输出位于 `artifacts/packages/`。默认 `ReleasePublish-O1` 优先减小体积，`-PublishProfile ReleasePublish-O2` 优先运行速度。

```powershell
dotnet run --project tests/ProtocolTests -c Release
dotnet run --project tests/PresentationTests -c Release
./.github/scripts/Test-PluginRelease.ps1
dotnet run --project tests/AbiSmoke -c Release -- <output>/runtime/GF2.dll
```

测试默认离线运行，可选 `--live` 检查访问官方公开接口。实际安装与游戏运行仍需在启动器中验证。

`Hi3Helper.GF2.Core` 实现协议、传输、解包与安装流程。`Hi3Helper.Plugin.GF2` 通过 `Management`、`Management/Api`、`Management/PresetConfig` 和 `Utils` 对接 Collapse；上游 Core 子模块提供宿主 ABI。

安装日志即时写入 `<游戏目录>/_Hi3_GF2/logs/`。大小查询仅检查元数据与文件长度，完整性校验在具有进度反馈的安装阶段执行。

## 📦 发布

构建工作流上传 `release-GF2` 与独立调试符号。正式版和预发布均构建选定提交，创建不可覆盖的 `GF2@v<version>` 标签；预发布不更新稳定分发源。

正式发布向 `misaka10843/CollapsePlugin-ReleaseRepo` 的 `GF2/` 目录提交 PR，需要配置具备创建分支及 PR 权限的 `RELEASE_REPO_TOKEN`。PR 合并并同步 CDN 后，分发与自更新才会生效。源分支已有新提交时，工作流跳过版本回写。

## ⚠️ 免责声明

本项目是第三方插件，与散爆及 Collapse Launcher 团队没有隶属关系。游戏素材及商标归各自权利人所有。
