# ChronicleClaw · WorldBox 世界编年史 Mod

> **这是游戏《WorldBox》的 Mod，不是独立游戏。** 需先拥有游戏本体并安装 NeoModLoader。

![WorldBox Mod](https://img.shields.io/badge/WorldBox-Mod-orange)
![Game Version](https://img.shields.io/badge/game-0.51.2-orange)
![Unity](https://img.shields.io/badge/Unity-2022.3.60f1-blue)
![Loader](https://img.shields.io/badge/loader-NeoModLoader-blue)
![License](https://img.shields.io/badge/license-MIT-green)

[中文](#中文) · [English](#english)

---

## 中文

### 这是什么

**史钳（ChronicleClaw）** 挂在 [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader) 上，把《WorldBox》里一个世界的变迁写成一部可翻阅的三语编年史：

- 王国兴亡、王位更替、战争外交
- 城市建毁、世界法则开关、神力施放
- 灾变、神之编辑与群体教义变化

记录按年月分卷成书，可搜索、可点条目把镜头跳到事件发生地，附带神鉴与导出。进入世界后按 **F9** 打开。

### 名字：ChronicleClaw = chronicle + claw

| 语言 | 名字 | 拆解 |
|---|---|---|
| 中文 | **史钳** | 史（史官、历史）+ 钳（蟹钳，夹笔而书）；与「史前」同音 |
| English | **ChronicleClaw** | chronicle（编年史）+ claw（蟹钳），两个词完整写出 |
| Русский | **Хроноклеш** | хроно-（时间）+ клешня（蟹螯、钳子） |

> 此前使用的名字 `Chroniclaw` 容易被读成 **chronic law**（编年法），因为 `claw` 里正好嵌着 `law`。现已改名 **ChronicleClaw**，把 chronicle 和 claw 完整拼出来，不再有歧义。中文名「史钳」与俄文名「Хроноклеш」保持不变。

### 特性

- **分卷编年史**：按纪元与百年成卷，长纪元自动拆卷；首次安装会补录此前历史，缺卷附说明。
- **结构化事件**：每条事件带实体 ID、坐标与模板，支持全文搜索，点击条目镜头跳到事件发生地。
- **神鉴**：王国、城市、群体、人物四类档案，另有人物志。
- **可配置**：五组设置，全局与本世界两级覆盖。
- **归档 / 抹除 / 导出**：三步确认的抹除，导出 `md` / `txt` / `jsonl`。
- **不丢历史**：`events.jsonl` 仅追加、异步刷写 + WAL，崩溃后可恢复。
- **三语一键切换**：中文 / English / Русский，首次运行跟随游戏语言。

### 语言

WorldBox 作者 Maxim Karpenko 出生于俄罗斯，游戏原生支持俄语且俄语玩家众多，因此本 Mod 提供 **中文 / English / Русский**。

游戏左侧「史钳」入口下方常驻一个 **Language: ZH / EN / RU** 按钮（书页页眉也有一个），点击按顺序循环切换，状态存于 `ChronicleClaws/lang.txt`。按钮直接写出 `Language:`，任何语言的玩家都能认出这是语言切换。

**首次运行会跟随你的游戏语言**：读取游戏自身的本地化文本，判断是中文、俄文还是其他拉丁字母语言（一律按英文），直接把书页开成对应语言。之后以你的手动选择为准，不再自动改动。

- 每种语言覆盖全部界面文案、事件正文、月份、设置项、状态栏与导出文件。
- **`events.jsonl` 与卷册始终保持中文原文**，切换语言绝不改写历史。
- 外文模式下窗口与面板自动加宽，避免长文本溢出。

### 安装

1. 安装 [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader/releases/latest)（需开启游戏实验模式）。
2. 把 `ChronicleClaw/` 目录放到 `WorldBox/Mods/ChronicleClaw/`。
3. 启动游戏，进入世界后按 **F9** 打开编年史。

详见 [INSTALL.md](ChronicleClaw/INSTALL.md)。

### 构建

```bash
cd ChronicleClaw
dotnet build ChronicleClaw.csproj -c Release
cp bin/Release/ChronicleClaw.dll <WorldBox>/Mods/ChronicleClaw/
```

需要 .NET SDK，目标框架 **.NET Framework 4.8**，C# 7.3。
编译后必须**完全退出游戏再启动**，NML 只在启动时加载 DLL。

### 项目结构

```
ChronicleClaw/     Mod C# 源码（GameBridge = 反射层，I18n = 三语词表，UI = GUI 包装）
mod-tools/         Python 工具（对账、自检、自动化、文本提取）
docs/              设计文档与交接说明
```

### AI 使用声明

本项目的**代码、文档与三语词表在 AI 辅助下完成**，界面图像（执笔蟹 `crab*.png`、`icon.png`）为 **AI 生成**。

| 内容 | AI 参与方式 |
|---|---|
| 代码（`ChronicleClaw/*.cs`） | AI 编码助手按作者的设计意图与逐条反馈编写；架构取舍、功能设计与验收标准由作者决定 |
| 文档（README、INSTALL、设计文档） | AI 起草，作者审校 |
| 多语言词表（中文 → 英文 / 俄文） | AI 生成，作者审阅 |
| 界面图像（执笔蟹、图标） | AI 图像生成 |

未复制其他 mod 的代码或素材；仓库不含游戏本体二进制（`Assembly-CSharp.dll` 等），仅在编译期引用本机游戏程序集，与游戏的交互全部通过反射读取公开接口实现。

---

## English

### What this is

**ChronicleClaw** is a mod for [WorldBox](https://store.steampowered.com/app/1206560/WorldBox/) built on [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader). It writes a world's history into a browsable trilingual chronicle, covering:

- Kingdoms rising and falling, royal successions, wars and diplomacy
- Cities founded and destroyed, world laws toggled, god powers unleashed
- Disasters, divine edits, and changes to group traits and religions

Entries are written volume by volume and are fully searchable; clicking an entry moves the camera to where it happened. A gazetteer and export tools are included. Press **F9** in game to open the book.

### The name: ChronicleClaw = chronicle + claw

| Language | Name | Breakdown |
|---|---|---|
| Chinese | **史钳** | 史 (history / court historian) + 钳 (crab claw, holding the brush); homophone of 史前 ("prehistory") |
| English | **ChronicleClaw** | chronicle + claw, both words spelled out in full |
| Russian | **Хроноклеш** | хроно- (time) + клешня (crab pincer) |

> The previous name, `Chroniclaw`, was easily misread as "chronic law" because `claw` contains `law`. It is now **ChronicleClaw** — chronicle and claw written out in full, with no ambiguity. The Chinese and Russian names are unchanged.

### Features

- **Volumes by era**: chronicle volumes grouped by era and century, long eras split automatically; first install backfills earlier history and annotates gaps.
- **Structured events**: entity IDs, coordinates and templates, full-text search, click-to-locate on the map.
- **Gazetteer**: profiles for kingdoms, cities, groups and people, plus biographies.
- **Configurable**: five groups of settings, with global and per-world overrides.
- **Archive / erase / export**: three-step erase confirmation; export to `md` / `txt` / `jsonl`.
- **History that survives**: append-only `events.jsonl`, async flushing with WAL and crash recovery.
- **Three languages, one click**: Chinese / English / Russian; follows your game language on first run.

### Languages

WorldBox's creator Maxim Karpenko is Russian-born and the game natively supports Russian, so this mod ships with **Chinese / English / Russian**.

A persistent **Language: ZH / EN / RU** button sits below the launcher and in the book header; it cycles through the languages and stores the choice in `ChronicleClaws/lang.txt`. On first run the book opens in your game's own language; afterwards your manual choice always wins.

- Every interface string, event body, month name, setting, status line and export respects the selected language.
- **`events.jsonl` and the volumes always keep the original Chinese text** — switching languages never rewrites history.
- Windows and panels widen automatically in foreign-language modes to prevent text overflow.

### Installation

1. Install [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader/releases/latest) (enable experimental mode in game).
2. Copy the `ChronicleClaw/` folder to `WorldBox/Mods/ChronicleClaw/`.
3. Launch the game, enter a world and press **F9**.

See [INSTALL.md](ChronicleClaw/INSTALL.md) for details.

### Build

```bash
cd ChronicleClaw
dotnet build ChronicleClaw.csproj -c Release
cp bin/Release/ChronicleClaw.dll <WorldBox>/Mods/ChronicleClaw/
```

Requires the .NET SDK, targeting **.NET Framework 4.8** and C# 7.3.
After rebuilding, fully exit and restart the game — NML only loads DLLs at startup.

### Structure

```
ChronicleClaw/     Mod C# source (GameBridge = reflection layer, I18n = string tables, UI = GUI wrapper)
mod-tools/         Python tooling (audit, self-check, automation, string extraction)
docs/              Design document and handover notes
```

### AI Disclosure

The **code, documentation and trilingual string tables were produced with AI assistance**, and the interface artwork (the crab writer `crab*.png`, `icon.png`) is **AI-generated**.

| Content | How AI was used |
|---|---|
| Code (`ChronicleClaw/*.cs`) | Written with an AI coding assistant under the author's design direction and line-by-line feedback; architecture, feature decisions and acceptance criteria were set by the author |
| Documentation (README, INSTALL, design docs) | AI-drafted, reviewed by the author |
| String tables (Chinese → English / Russian) | AI-generated, reviewed by the author |
| Interface artwork (crab writer, icon) | AI image generation |

No code or assets were copied from other mods. The repository contains no game binaries (`Assembly-CSharp.dll` etc.); game assemblies are referenced only at build time, and every interaction with the game goes through reflection over public interfaces.

---

## License / 许可

MIT © 2678369588

## Environment / 环境

WorldBox 0.51.2 / Unity 2022.3.60f1 / NeoModLoader
