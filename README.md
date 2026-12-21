# SAGE Unlocked · 红警 3 原版与日冕

帧率解锁、单机自动视距与建筑自动修理。原版和日冕共用同一份游戏时只需安装一次。

- 默认 120 FPS、1.5 倍视距，仍可用滚轮调整。
- 自动修理默认开启，按 **Ctrl+Alt+R** 切换，沿用游戏原生费用和速度。
- 联机和录像中自动停用修理；后台开着战网不影响单机。
- 无需修改地图，镜头外建筑也可修理；大地图分批检查。
- 修复高帧率下日冕帝国电厂的发光闪烁。

面向红警 3 原版 1.12 / 1.13 和日冕。日冕 3.259 使用 1.12 引擎。其他 MOD 和双机联机兼容性待验证。

## 安装

[下载最新版](https://github.com/brainiackaler/SAGE-Unlocked-Corona/releases/latest/download/SAGE-Unlocked-Corona.zip)。退出游戏，备份原插件及配置后，将文件放入游戏的 `Data` 目录：

| 下载包文件 | 安装后的文件名 |
| --- | --- |
| `SAGECorona.1.2.dll` | `CnCFpsUnlocker.dll` |
| `CnCFpsUnlocker.dll` | `CnCFpsUnlocker.original.dll` |
| `SAGEUnlocked.ini` | `SAGEUnlocked.ini`，已有配置可保留 |

首次使用需先安装 [SAGE Unlocked 1.9.5](https://github.com/TheeHorse/SAGE-Unlocked/releases/tag/v1.9.5)，保留其 `d3d9.dll` 加载器。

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

通用核心跟随 TheeHorse 的 [SAGE Unlocked](https://github.com/TheeHorse/SAGE-Unlocked)，原版和日冕共用的扩展位于 [corona](corona)。[当前上游版本](.github/upstream/version.json) · [上游说明](README.upstream.md)

源码遵循 [GPL-3.0](LICENSE)，保留上游署名及各文件的额外许可声明。
