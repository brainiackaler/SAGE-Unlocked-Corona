# 红警 3 高帧率与自动修理 · 日冕定制版

Windows 版《红色警戒 3》1.12 / 1.13。默认目标 120 FPS，单机开局拉远到 1.5 倍视距，自己的可修建筑受损后自动按游戏原价维修。

## 安装与升级

1. 退出游戏，[下载发布包](https://github.com/brainiackaler/SAGE-Unlocked-Corona/releases/latest/download/SAGE-Unlocked-Corona.zip)，右键 ZIP 选“全部解压”。以下步骤适用于 v1.3 安装包。
2. 打开 **红警3高帧与自动修理_一键安装.exe**，确认选中红警 3 的游戏目录，点 **一键安装**。v1.3 包含加载器，已有的 `SAGEUnlocked.ini` 会保留。
3. 看到“安装完成，文件已校验”后关掉安装器，照常启动原版或使用日冕启动器。共用同一份游戏时只需装一次。

找不到目录时，在 Steam 库里右键红警 3，点“管理”→“浏览本地文件”。选打开的目录或其中的 `Data`，里面应有 `RA3_1.12.game` 或 `RA3_1.13.game`。不要选日冕启动器或文档里的 Mods 文件夹。

**还原**时退出游戏，重开安装器，选回同一目录，点 **还原备份**。首次备份保存在游戏目录下的 `SAGE-Corona-Backup`。如果安装前已有旧版，就会恢复到旧版。

## 哪些场景能用

| 场景 | 高帧率 | 额外视距 | 自动修理 |
| --- | --- | --- | --- |
| 单机遭遇战 | 开启 | 默认 1.5 倍，可滚轮调整 | 默认开启，Ctrl + Alt + R 切换 |
| 局域网 / 网络对局 | 保留 | 原版范围 | 停用 |
| 录像 | 保留 | 可使用 | 停用 |

后台开着战网不影响单机。1.12 已实测原版遭遇战、高清阴影资源 Mod 样例及本机带 AI 的局域网对局。日冕 3.259 单机此前在 v1.2 实测。1.13 已核对游戏文件中的关键代码。双机同步、战网真人对局、v1.3 完整日冕及其他大型 Mod 尚未实测。独立客户端或自带 `d3d9.dll` 的 Mod 请先确认兼容性。

改帧率、关闭功能、查看日志或手动安装，见[安装说明](corona/setup/instructions.txt)。

## 从源码构建

在 Windows 下使用 .NET Framework 4.x、Python 3.11+ 和 `unicorn==2.1.4`。在仓库根目录运行以下命令。

```powershell
.\corona\Build.ps1 -Verify
python -I corona/setup/package.py
```

生成 `SAGE-Unlocked-Corona.zip`。打包时下载并核验上游 1.9.5 加载器。离线构建可给第二条命令加上 `--loader "手动安装\d3d9.dll"`，路径指向解压出的加载器。自行编译加载器可用 32 位 MinGW 和 `dll\build.bat`，正式安装包只接受已核验版本。技术细节见[实现说明](docs/TECHNICAL.md)。

基于 TheeHorse 的 [SAGE Unlocked v1.9.5](https://github.com/TheeHorse/SAGE-Unlocked/tree/v1.9.5) 独立维护。源码遵循 [GPL-3.0](LICENSE)，保留[上游说明](README.upstream.md)及原有许可声明。
