# ChronicleClaw · WorldBox 世界编年史 Mod

> **这是游戏《WorldBox》的 Mod，不是独立游戏。** 需先拥有游戏本体并安装 NeoModLoader。

![WorldBox Mod](https://img.shields.io/badge/WorldBox-Mod-orange)
![Game Version](https://img.shields.io/badge/game-0.51.2-orange)
![Unity](https://img.shields.io/badge/Unity-2022.3.60f1-blue)
![Loader](https://img.shields.io/badge/loader-NeoModLoader-blue)
![License](https://img.shields.io/badge/license-MIT-green)

[中文](#中文) · [English](#english) · [Русский](#русский)

---

## 中文

### 这是什么

**史钳（ChronicleClaw）** 挂在 [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader) 上，把《WorldBox》里一个世界的变迁写成一部可翻阅的三语编年史：

- 王国兴亡、王位更替、战争、联盟与阴谋
- 城市建毁、军队编成与易将、典籍著述、世界法则开关、神力施放
- 灾变、神之编辑与群体教义变化

记录按年月分卷成书，支持全文搜索；点一条记录，镜头就跳到事发地。窗口分**世界史 / 神鉴 / 谋战 / 设置**四个页签，另附导出。进入世界后按 **F9** 打开。

### 名字：ChronicleClaw = chronicle + claw

| 语言 | 名字 | 拆解 |
|---|---|---|
| 中文 | **史钳** | 史（史官、历史）+ 钳（蟹钳，夹笔而书）；与「史前」同音 |
| English | **ChronicleClaw** | chronicle（编年史）+ claw（蟹钳），两个词完整写出 |
| Русский | **Хроноклешня** | хроно-（时间）+ клешня（蟹螯、钳子） |

> 此前使用的名字 `Chroniclaw` 容易被读成 **chronic law**（编年法），因为 `claw` 里正好嵌着 `law`。现已改名 **ChronicleClaw**，把 chronicle 和 claw 完整拼出来，不再有歧义。中文名「史钳」不变；俄文名由 `Хроноклеш` 调整为 **`Хроноклешня`**，把 `клешня`（蟹螯）整个词写全，读音和含义都更清楚。

### 特性

- **分卷编年史**：按纪元与百年成卷，长纪元自动拆卷；首次安装会补录此前历史，缺卷另附说明。
- **四个页签**：世界史、神鉴、谋战、设置。
- **记录范围**：王国兴亡、王位更替、战争、联盟与阴谋、城市建毁、军队编成与易将、典籍成书与亡佚、世界法则、神力施放、灾变、物种现身与绝迹，以及你用编辑器做的手改（特质、装备、心志、信仰与氏族、血脉）。神之编辑与镜头跟随必录，不会被当作噪声略过。
- **结构化事件**：每条记录带实体 ID、坐标和模板，可全文搜索，点开即可把镜头移到事发地。
- **谋战**：计划与阴谋、战争各自成栏，左侧按百年归档；阴谋可按类别（权谋、法术、文事、其他）与结局（事成、事败、未竟）筛选，战争可按状态（已和、未和、失载）与规模（两国之战、世间之战）筛选；同一场阴谋或战争跨年连缀合并，去重降噪。
- **神鉴**：王国志（国史提要、疆域与极盛、王位世系、城邑、邦交与战事、王国编年）与群体志（氏族、宗教、文化、语言、军队、联盟的纪略、奉行王国、历任将与编年），连同游戏原生的描述句、格言与属性（人口、创立者、国教、典籍、忠诚、储粮、民力等）；已亡者保留在「已亡」筛选里。
- **人物志分栏目**：国王（在位时长达到本族寿命的六成）、领袖、勇士、神眷，以及强者、寿者、富豪、多子、名士，各有小传、语录与生平事迹，随游戏进程实时更新。
- **自检与刷写**：设置页「自检」列出运行、世界史通道、神鉴档案、诊断提示四段二十余项体检并写入 `_自检报告.md`；「立即刷写」强制落盘并回执文件大小与条目数。
- **噪声可调**：物种死亡按年合并，易将潮按年数合并，风味密度分关、低、中、高三档；野生螃蟹不再被当成玩家投放的物种。
- **可配置**：五组设置，分全局与本世界两级；底栏「恢复初始设置」点两次确认后生效，已写下的史书不受影响。
- **归档 / 抹除 / 导出**：抹除需三次确认；可导出 `md` / `txt` / `jsonl`。
- **不丢历史**：`events.jsonl` 只追加、不改写；异步刷盘并带 WAL，崩溃后可恢复。
- **三语切换**：中文 / English / Русский，首次运行跟随游戏语言。
- **界面**：左下角「史钳」铜印徽章入口（执笔蟹与题字），开窗、关窗、悬停三态。

### 语言

WorldBox 作者 Maxim Karpenko 出生于俄罗斯，游戏原生支持俄语且俄语玩家众多，因此本 Mod 提供 **中文 / English / Русский**。

游戏左侧「史钳」入口下方常驻一个 **Language: ZH / EN / RU** 按钮（书页页眉也有一个），点击按顺序循环切换，状态存于 `ChronicleClaws/lang.txt`。按钮带 `Language:` 字样，不懂中文的玩家也能认出。

**首次运行会跟随你的游戏语言**：读取游戏自身的本地化文本，判断游戏是中文、俄文还是其他拉丁字母语言（一律按英文处理），直接把书页开成对应语言。之后以手动选择为准，不再自动改动。

- 每种语言覆盖全部界面文案、事件正文、月份、设置项、状态栏与导出文件。
- **`events.jsonl` 与卷册始终保持中文原文**，切换语言不会改写已经写下的历史。
- 窗口固定为 840×710，切换语言不会改变大小；长文本按译文实测宽度排布，不会溢出。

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

- Kingdoms rising and falling, royal successions, wars, alliances and plots
- Cities founded and destroyed, armies and changes of captain, books written and lost, world laws toggled, god powers unleashed
- Disasters, divine edits, and changes to group traits and religions

Entries are written volume by volume and are fully searchable; clicking an entry moves the camera to where it happened. The window has four tabs — **World History, Gazetteer, Wars & Plots, Settings** — and export tools are included. Press **F9** in game to open the book.

### The name: ChronicleClaw = chronicle + claw

| Language | Name | Breakdown |
|---|---|---|
| Chinese | **史钳** | 史 (history / court historian) + 钳 (crab claw, holding the brush); homophone of 史前 ("prehistory") |
| English | **ChronicleClaw** | chronicle + claw, both words spelled out in full |
| Russian | **Хроноклешня** | хроно- (time, as in «хроника») + клешня (crab pincer) |

> The previous name, `Chroniclaw`, was easily misread as "chronic law" because `claw` contains `law`. It is now **ChronicleClaw**: chronicle and claw written out in full, with no ambiguity. The Chinese name 史钳 is unchanged; the Russian name is refined from `Хроноклеш` to **`Хроноклешня`**, spelling out клешня (crab pincer) in full.

### Features

- **Volumes by era**: chronicle volumes grouped by era and century, long eras split automatically; first install backfills earlier history and annotates gaps.
- **Four tabs**: World History, Gazetteer, Wars & Plots, Settings.
- **What gets recorded**: kingdoms rising and falling, successions, wars, alliances and plots, cities founded and destroyed, armies and changes of captain, books written and lost, world laws, god powers, disasters, species appearing and dying out, and whatever you change in the editors (traits, equipment, decisions, faith and clan, bloodlines). Divine edits and camera follows are always kept, never sampled as noise.
- **Structured events**: entity IDs, coordinates and templates, full-text search, click-to-locate on the map.
- **Wars & Plots**: plots and wars each in their own tab, with a century index on the left. Plots filter by category (intrigue, sorcery, letters, other) and outcome (succeeded, failed, unfinished); wars by status (settled, unsettled, start lost) and scope (two-realm wars, wars on the world). A plot or war spanning years is stitched together and de-duplicated.
- **Gazetteer**: kingdom dossiers (founding, golden age and realm size, royal line, cities, wars and diplomacy, kingdom annals) and group dossiers (clans, religions, cultures, languages, armies, alliances with their outlines, kingdoms, captains and annals), alongside the game's own descriptive sentences, mottos and stats (population, founder, state religion, books, loyalty, food, manpower and more). The fallen stay under the "deceased" filter.
- **Biographies by category**: kings (reigning for at least 60% of their species' lifespan), leaders, warriors, the divinely favoured, plus strong, long-lived, wealthy, prolific and renowned figures, each with a short biography, a quote and their deeds, updated as the game runs.
- **Self-check and flush**: the Settings tab's Self-check opens a 23-item report (runtime, chronicle channels, gazetteer records, diagnostics) and writes `_自检报告.md`; Flush now forces a durable write and reports the file size and entry count.
- **Tunable noise**: species deaths merged per year, changes of captain merged over a span of years, flavour density in four levels; wild crabs are no longer mistaken for species you released.
- **Configurable**: five groups of settings, with global and per-world overrides; "Restore defaults" at the bottom resets both after a second confirming click (the chronicle itself is untouched).
- **Archive / erase / export**: three-step erase confirmation; export to `md` / `txt` / `jsonl`.
- **Crash-safe history**: append-only `events.jsonl`, async flushing with WAL and crash recovery.
- **Three languages, one click**: Chinese / English / Russian; follows your game language on first run.
- **Interface**: a bronze-medallion launcher at the bottom left (the crab writer and its caption) with closed, open and hover states.

### Languages

WorldBox's creator Maxim Karpenko is Russian-born and the game natively supports Russian, so this mod ships with **Chinese / English / Russian**.

A persistent **Language: ZH / EN / RU** button sits below the launcher and in the book header; it cycles through the languages and stores the choice in `ChronicleClaws/lang.txt`. On first run the book opens in your game's own language; afterwards your manual choice always wins.

- Every interface string, event body, month name, setting, status line and export respects the selected language.
- **`events.jsonl` and the volumes always keep the original Chinese text**; switching languages never rewrites history.
- The window stays a fixed 840 wide (710 high) in every language, so switching language no longer resizes it; long labels are measured to fit without overflow.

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
After rebuilding, fully exit and restart the game; NML only loads DLLs at startup.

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

## Русский

### Что это

**Хроноклешня** (ChronicleClaw) — мод для [WorldBox](https://store.steampowered.com/app/1206560/WorldBox/), работающий на [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader). Он записывает историю мира в трёхъязычную хронику, которую можно листать:

- возвышение и падение королевств, смена правителей, войны, союзы и заговоры;
- основание и разрушение городов, армии и смена полководцев, книги, законы мира, божественные силы;
- катастрофы, божественные правки и изменения черт и религий групп.

Записи складываются в тома по годам; работает полнотекстовый поиск, а щелчок по записи переносит камеру к месту события. В окне четыре вкладки — **«Мировая история», «Справочник», «Войны и заговоры», «Настройки»** — плюс экспорт. Нажмите **F9** в игре, чтобы открыть книгу.

### Название: Хроноклешня = хроно + клешня

| Язык | Название | Разбор |
|---|---|---|
| Китайский | **史钳** | 史 (история, придворный историограф) + 钳 (клешня краба, держащая кисть); омоним 史前 («предыстория») |
| Английский | **ChronicleClaw** | chronicle (хроника) + claw (клешня), оба слова написаны полностью |
| Русский | **Хроноклешня** | хроно- (время, как в слове «хроника») + клешня (крабовая клешня) |

> Прежнее название `Chroniclaw` легко читалось как «chronic law» («хронический закон»), потому что внутри `claw` спрятано `law`. Теперь мод называется **ChronicleClaw** — chronicle и claw написаны полностью, двусмысленности нет. Китайское имя 史钳 не менялось; русское уточнено с прежнего «Хроноклеш» до **«Хроноклешня»**, чтобы слово «клешня» читалось целиком.

### Возможности

- **Тома по эпохам**: тома хроники группируются по эпохам и векам, длинные эпохи делятся автоматически; при первой установке восстанавливается и более ранняя история, пропуски помечаются примечаниями.
- **Четыре вкладки**: «Мировая история», «Справочник», «Войны и заговоры», «Настройки».
- **Что записывается**: возвышение и падение королевств, смена правителей, войны, союзы и заговоры, основание и разрушение городов, армии и смена полководцев, создание и утрата книг, законы мира, божественные силы, катастрофы, появление и вымирание видов, а также всё, что вы меняете в редакторах (черты, снаряжение, решения, вера и род, кровные линии). Божественные правки и слежение камерой записываются всегда и не отсеиваются как шум.
- **Структурированные события**: у записей есть ID сущностей, координаты и шаблоны, работает полнотекстовый поиск, щелчок по записи показывает её место на карте.
- **Войны и заговоры**: заговоры и войны в отдельных вкладках с указателем веков слева. Заговоры фильтруются по разряду (интриги, колдовство, словесность, прочее) и исходу (удался, провалился, не завершён), войны — по состоянию (примирение, без мира, начало утрачено) и размаху (войны держав, войны миру). Один заговор или одна война, тянущиеся годами, склеиваются и не повторяются.
- **Справочник**: очерки королевств (основание, расцвет и размеры, династия, города, войны и дипломатия, летопись королевства) и групп (роды, религии, культуры, языки, армии, союзы: краткий очерк, королевства, полководцы, летопись) вместе с собственными описаниями, девизами и характеристиками игры (население, основатель, государственная религия, книги, верность, запасы, людские силы). Павшие остаются под фильтром «умершие».
- **Биографии по разделам**: короли (правление не меньше 60% продолжительности жизни своего вида), лидеры, воины, отмеченные богами, а также силачи, долгожители, богачи, многодетные и знаменитости: у каждого краткая биография, цитата и дела, обновляемые по ходу игры.
- **Самопроверка и запись**: кнопка самопроверки на вкладке настроек открывает отчёт из 23 пунктов (работа, каналы хроники, архивы справочника, диагностика) и сохраняет `_自检报告.md`; «Записать сейчас» принудительно сбрасывает данные на диск и сообщает размер файла и число записей.
- **Настраиваемый шум**: смерти видов суммируются за год, смены полководцев объединяются за несколько лет, плотность деталей имеет четыре уровня; дикие крабы больше не считаются видами, выпущенными игроком.
- **Настраиваемость**: пять групп параметров, глобальный уровень и уровень отдельного мира; внизу есть «Сбросить настройки» — второй клик подтверждает сброс к значениям по умолчанию (сама хроника не затрагивается).
- **Архив / стирание / экспорт**: стирание с трёхшаговым подтверждением, экспорт в `md` / `txt` / `jsonl`.
- **История не теряется**: `events.jsonl` только дополняется, асинхронная запись с WAL и восстановлением после сбоя.
- **Три языка в один клик**: 中文 / English / Русский; при первом запуске язык берётся из игры.
- **Интерфейс**: бронзовый медальон-вход внизу слева (краб-писец и подпись), три состояния: закрыто, открыто, наведение.

### Языки

Создатель WorldBox Максим Карпенко родом из России, игра изначально поддерживает русский, и русскоязычных игроков много, поэтому мод выходит на **китайском / английском / русском**.

Постоянная кнопка **Language: ZH / EN / RU** находится под кнопкой входа слева и в шапке книги; она переключает языки по кругу и сохраняет выбор в `ChronicleClaws/lang.txt`. При первом запуске книга открывается на языке игры, а дальше ручной выбор всегда главнее.

- От выбранного языка зависят все строки интерфейса, тексты событий, названия месяцев, настройки, строка состояния и экспорт.
- **`events.jsonl` и тома всегда хранят исходный китайский текст** — переключение языка никогда не переписывает историю.
- Окно имеет единую ширину 840 (высоту 710) для всех языков и не меняет размер при переключении; длинные подписи измеряются по тексту и не выходят за поля.

### Установка

1. Установите [NeoModLoader](https://github.com/WorldBoxOpenMods/ModLoader/releases/latest) (в игре нужно включить экспериментальный режим).
2. Скопируйте папку `ChronicleClaw/` в `WorldBox/Mods/ChronicleClaw/`.
3. Запустите игру, войдите в мир и нажмите **F9**.

Подробнее — в [INSTALL.md](ChronicleClaw/INSTALL.md).

### Сборка

```bash
cd ChronicleClaw
dotnet build ChronicleClaw.csproj -c Release
cp bin/Release/ChronicleClaw.dll <WorldBox>/Mods/ChronicleClaw/
```

Нужен .NET SDK, целевая платформа **.NET Framework 4.8**, C# 7.3.
После сборки полностью выйдите из игры и запустите её заново — NML загружает DLL только при старте.

### Структура проекта

```
ChronicleClaw/     исходники мода на C# (GameBridge = слой рефлексии, I18n = словари, UI = обёртка GUI)
mod-tools/         инструменты на Python (сверка, самопроверка, автоматизация, извлечение строк)
docs/              проектная документация и заметки о передаче
```

### Заявление об использовании ИИ

**Код, документация и словари трёх языков созданы при помощи ИИ**, а изображения интерфейса (краб-писец `crab*.png`, `icon.png`) **сгенерированы ИИ**.

| Содержимое | Как использовался ИИ |
|---|---|
| Код (`ChronicleClaw/*.cs`) | написан ИИ-ассистентом по замыслу автора и его построчным замечаниям; архитектуру, набор функций и критерии приёмки определял автор |
| Документация (README, INSTALL, проектные документы) | черновики ИИ, проверка автора |
| Словари (китайский → английский / русский) | сгенерированы ИИ, проверены автором |
| Изображения интерфейса (краб-писец, иконка) | генерация изображений ИИ |

Код и материалы других модов не копировались. В репозитории нет игровых бинарников (`Assembly-CSharp.dll` и т. п.): сборки игры подключаются только при сборке, а всё взаимодействие с игрой идёт через рефлексию по публичным интерфейсам.

---

## License / 许可

MIT © 2678369588

## Environment / 环境

WorldBox 0.51.2 / Unity 2022.3.60f1 / NeoModLoader
