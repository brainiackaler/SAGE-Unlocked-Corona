# SAGE Unlocked 日冕定制版

红警 3 帧率解锁、单机自动视距与建筑自动修理。

- 默认 120 FPS、1.5 倍视距，仍可用滚轮调整。
- 自动修理默认开启，按 **Ctrl+Alt+R** 切换，沿用游戏原生费用和速度。
- 联机和录像中自动停用修理；后台开着战网不影响单机。
- 无需修改地图，镜头外建筑也可修理；大地图分批检查。
- 修复高帧率下日冕帝国电厂的发光闪烁。

支持红警 3 1.12 / 1.13。本次 1.2 扩展在红警 3 1.12 原版和日冕 3.259 上通过本机局域网建房与 AI 对局测试，尚未验证多台电脑之间的同步。

## 安装

[下载最新版](https://github.com/brainiackaler/SAGE-Unlocked-Corona/releases/latest/download/SAGE-Unlocked-Corona.zip)。退出游戏，备份原插件及配置后，将文件放入游戏的 `Data` 目录：

| 下载包文件 | 安装后的文件名 |
| --- | --- |
| `SAGECorona.1.2.dll` | `CnCFpsUnlocker.dll` |
| `CnCFpsUnlocker.dll` | `CnCFpsUnlocker.original.dll` |
| `SAGEUnlocked.ini` | `SAGEUnlocked.ini`，已有配置可保留 |

首次使用需先安装 [SAGE Unlocked 1.9.5](https://github.com/TheeHorse/SAGE-Unlocked/releases/tag/v1.9.5)，保留其 `d3d9.dll` 加载器。

## 1.2 渲染改进

启动时合并扩展扫描，帧间有余量时减少空转，并保护粒子资源暂时不可用时的容量读取。游戏文件、画质设置、模拟时钟和联机协议保持原样。短等待和粒子容量保护可分别关闭，参见[运行选项和测试方法](corona/performance/README.md)。

## 配置

```ini
fps=120
zoom=1.5
autozoom=1
autozoomtrace=0
autorepair=1
```

FPS 可设为 30–240 之间的 15 倍数。`autozoom=0` 关闭开局视距；`autorepair=0` 关闭自动修理模块。缺少 `autorepair` 配置项时默认开启。配置修改后重启游戏生效；快捷键开关作用于本次运行，已经开始的维修会继续完成。

需要回退时，退出游戏并恢复备份的插件和配置。

## 开发

构建：`.\corona\Build.ps1`。验证：安装 `unicorn==2.1.4` 后运行 `.\corona\Build.ps1 -Verify`。实现说明见 [技术文档](docs/TECHNICAL.md)。

基于 TheeHorse 的 [SAGE Unlocked v1.9.5](https://github.com/TheeHorse/SAGE-Unlocked/tree/v1.9.5) 独立维护，保留上游署名与许可。源码遵循 [GPL-3.0](LICENSE)，上游文件的额外许可声明仍然适用。[上游说明](README.upstream.md)。
