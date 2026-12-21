# ChronicleClaw 史钳 · 安装说明

适用于 ChronicleClaw 0.3.x（WorldBox 0.51.2 / NeoModLoader）。这是游戏 Mod，需先拥有《WorldBox》本体并安装 NeoModLoader。

## 前置

- WorldBox 0.51.2（Steam 版）
- [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader/releases/latest)（下称 NML），并在游戏设置中开启实验模式
- 无需 .NET 运行时；只有自行编译源码才需要 .NET SDK

## 安装

1. 按 NML 发布页说明装好 NeoModLoader。
2. 把 `ChronicleClaw/` 整个文件夹放进游戏根目录的 `Mods/`，即 `WorldBox/Mods/ChronicleClaw/`。
   文件夹内应有 `ChronicleClaw.dll`、`mod.json`、`icon.png` 和 `crab*.png`。
3. 启动游戏，进入世界后按 **F9** 打开编年史窗口；也可以点游戏左侧的「史钳」入口。

首次运行时，书页会按游戏当前语言自动选用中文、English 或 Русский；之后以游戏内 Language: ZH / EN / RU 按钮的手动切换为准。

## 数据放在哪

所有记录都在游戏根目录的 `ChronicleClaws/` 下，与游戏存档分开：

| 路径 | 内容 |
|---|---|
| `ChronicleClaws/WorldHistory/<世界名>/line_NN/` | 该世界的卷册、`events.jsonl`、活档案 |
| `ChronicleClaws/WorldHistory/<世界名>/settings.json` | 本世界的设置覆盖 |
| `ChronicleClaws/config.json` | 全局设置 |
| `ChronicleClaws/setting_slot_1..3.json` | 三个设置槽位 |
| `ChronicleClaws/lang.txt` | 界面语言（`zh` / `en` / `ru`） |
| `ChronicleClaws/ui.json` | 窗口位置与大小 |
| `ChronicleClaws/_exports/` | 导出的 md / txt / jsonl |
| `ChronicleClaws/_archive/`、`_discarded/` | 归档与软删除的卷 |
| `ChronicleClaws/_自检报告.md` | 自检结果（进入世界 8 秒后自动写一次；设置页点「自检」也会重写并弹窗显示） |

## 注意

- 换 DLL 或更新 Mod 后，必须完全退出游戏再启动；NML 只在启动时加载程序集。
- 更新时保留 `ChronicleClaws/` 目录即可保留历史；删掉它等于清空本 Mod 的全部记录，不会动游戏存档。
- 同名世界重开或读档回退时，会另起 `line_NN`，旧线文件保留不动。
- `events.jsonl` 只追加、不改写；切换界面语言不改变已写下的中文原文。

## 构建（可选）

需要 .NET SDK，目标框架 .NET Framework 4.8，C# 7.3：

```bash
cd ChronicleClaw
dotnet build ChronicleClaw.csproj -c Release
cp bin/Release/ChronicleClaw.dll <WorldBox>/Mods/ChronicleClaw/
```

编译后同样要完全退出游戏再启动。

## 卸载

删除 `Mods/ChronicleClaw/` 文件夹即可。`ChronicleClaws/` 里的记录不会随之删除，需要的话自行保留或移走。
