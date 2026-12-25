using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ChronicleClaw
{
    /// <summary>
    /// 自检（2026-12-21 重做：替代 12-07 的旧版「_夜晚自检.md / _selfcheck.txt」两份过时产物）。
    /// 做两件事：
    ///   ① 进入世界 8 秒后自动跑一遍（不弹窗，写报告 + Player.log 一行结论）；
    ///   ② 「设置 → 自检」随时手动触发（与自动同一套检查，当场弹窗看结果）。
    /// 检查对象是现行全部记录通道（世界史 + 神鉴 + 诊断），每项三态：✓ 正常 / ! 留意 / ✗ 异常。
    /// 整份报告写 ChronicleClaws\_自检报告.md（手动与自动都写）。
    /// 文案自带三语（按 I18n.Current 取），宿主用原生 GUILayout.Label 展示，不要再过 I18n.T。
    /// </summary>
    internal static class SelfTest
    {
        internal const int Ok = 0, Warn = 1, Bad = 2;

        internal const string FileName = "_自检报告.md";

        // rich text 颜色（深褐面板 / 米色字上可读）
        const string ColOk = "#9CCB7A", ColWarn = "#E5B95A", ColBad = "#E4796A", ColDim = "#B3A992";

        internal class Row
        {
            public int level;
            public string name = "";
            public string detail = "";
        }

        internal class Section
        {
            public string title = "";
            public readonly List<Row> rows = new List<Row>();
        }

        internal class Report
        {
            public DateTime at;
            public string when = "";
            public string world = "", lineName = "";
            public int year = -1, month = -1, recorded;
            public bool manual;
            public readonly List<Section> sections = new List<Section>();
            public int ok, warn, bad;
            public string file = "";
            public string fileError = "";
            public int Total { get { return ok + warn + bad; } }
        }

        /// <summary>最近一次自检的结果（宿主设置页「上次自检」行与小窗都用它）。</summary>
        internal static Report Last;

        static bool _done;
        static float _timer;
        static float _beat;

        internal static void Reset()
        {
            _done = false;
            _timer = 0f;
            _beat = 0f;
            Last = null;
        }

        // ---------- 文案 ----------

        static string Tr(string zh, string en, string ru)
        {
            I18n.Lang l = I18n.Current;
            if (l == I18n.Lang.En) return en;
            if (l == I18n.Lang.Ru) return ru;
            return zh;
        }

        static string Glyph(int level)
        {
            return level == Ok ? "✓" : level == Warn ? "!" : "✗";
        }

        static string Col(int level)
        {
            return level == Ok ? ColOk : level == Warn ? ColWarn : ColBad;
        }

        static string BioCatLabel(string key)
        {
            switch (key)
            {
                case "king": return Tr("国王", "kings", "короли");
                case "leader": return Tr("领袖", "leaders", "лидеры");
                case "warrior": return Tr("勇士", "warriors", "воины");
                case "strong": return Tr("强者", "the strong", "сильнейшие");
                case "longevity": return Tr("长寿", "long-lived", "долгожители");
                case "wealthy": return Tr("富豪", "the wealthy", "богачи");
                case "fertile": return Tr("多子", "prolific", "многодетные");
                case "renowned": return Tr("名望", "the renowned", "знаменитые");
                case "miracle": return Tr("神眷", "god-touched", "отмеченные богом");
                default: return key;
            }
        }

        // ---------- 对外文案（宿主展示用，已是当前语言） ----------

        internal static string SummaryText(Report r)
        {
            if (r == null) return "";
            int n = r.Total;
            if (r.bad > 0 && r.warn > 0)
                return Tr("✗ " + r.bad + " 项异常 · ! " + r.warn + " 项留意（共 " + n + " 项）",
                          "✗ " + r.bad + " problems · ! " + r.warn + " notes (" + n + " checks)",
                          "✗ проблем: " + r.bad + " · ! замечаний: " + r.warn + " (всего " + n + ")");
            if (r.bad > 0)
                return Tr("✗ " + r.bad + " 项异常（共 " + n + " 项）",
                          "✗ " + r.bad + " problems (" + n + " checks)",
                          "✗ проблем: " + r.bad + " (всего " + n + ")");
            if (r.warn > 0)
                return Tr("! " + r.warn + " 项留意（共 " + n + " 项）",
                          "! " + r.warn + " notes (" + n + " checks)",
                          "! замечаний: " + r.warn + " (всего " + n + ")");
            return Tr("✓ 全部正常（共 " + n + " 项）",
                      "✓ All good (" + n + " checks)",
                      "✓ Всё в порядке (" + n + " проверок)");
        }

        internal static string RichSummary(Report r)
        {
            if (r == null) return "";
            int lv = r.bad > 0 ? Bad : (r.warn > 0 ? Warn : Ok);
            return "<color=" + Col(lv) + ">" + SummaryText(r) + "</color>";
        }

        internal static string RichRow(Row row)
        {
            string s = "<color=" + Col(row.level) + "><b>" + Glyph(row.level) + "</b></color>  " + row.name;
            if (!string.IsNullOrEmpty(row.detail))
                s += "  <color=" + ColDim + ">· " + row.detail + "</color>";
            return s;
        }

        internal static string HeaderLine(Report r)
        {
            if (r == null) return "";
            return Tr("世界：" + r.world + " · 第 " + r.year + " 年 · " + r.lineName + " · 已录 " + r.recorded + " 条",
                      "World: " + r.world + " · Year " + r.year + " · " + r.lineName + " · " + r.recorded + " entries",
                      "Мир: " + r.world + " · Год " + r.year + " · " + r.lineName + " · записей: " + r.recorded);
        }

        /// <summary>设置页「上次自检」一行。</summary>
        internal static string LastLine(Report r)
        {
            if (r == null) return "";
            return Tr("上次自检：" + r.when + " · " + SummaryText(r),
                      "Last self-check: " + r.when + " · " + SummaryText(r),
                      "Последняя самопроверка: " + r.when + " · " + SummaryText(r));
        }

        internal static string FileLine(Report r)
        {
            if (r == null) return "";
            if (!string.IsNullOrEmpty(r.fileError))
                return Tr("写入报告失败：" + r.fileError, "Failed to write report: " + r.fileError, "Не удалось записать отчёт: " + r.fileError);
            return Tr("已写入 ChronicleClaws\\" + FileName + " · " + r.at.ToString("HH:mm:ss"),
                      "Saved to ChronicleClaws\\" + FileName + " · " + r.at.ToString("HH:mm:ss"),
                      "Сохранено в ChronicleClaws\\" + FileName + " · " + r.at.ToString("HH:mm:ss"));
        }

        internal static string NoReportLine()
        {
            return Tr("还没有自检结果。", "No self-check result yet.", "Результатов самопроверки пока нет.");
        }

        // ---------- 入口 ----------

        /// <summary>进入世界 8 秒后自动跑（不弹窗）。由 Chronicler.Poll → SelfTest.Tick 驱动。</summary>
        internal static void Tick(float dt)
        {
            if (_done) return;
            if (string.IsNullOrEmpty(Chronicler.LineDir)) return;
            if (GameBridge.Year < 0 || string.IsNullOrEmpty(GameBridge.WorldName)) return;

            _timer += dt;
            if (Chronicler.DiagOn() && _timer - _beat >= 3f)
            {
                _beat = _timer;
                Debug.Log("[ChronicleClaw] beat · 年=" + GameBridge.Year + " · 线=" + Chronicler.LineTag +
                          " · 计时=" + _timer.ToString("0.0") + " · 钩数=" + PowerHook.Hooked +
                          " · 条数=" + Chronicler.Recorded);
            }
            if (_timer < 8f) return;
            _done = true;
            try
            {
                Report r = RunCore(false);
                Debug.Log("[ChronicleClaw] 自检：" + SummaryText(r) + " → " + (string.IsNullOrEmpty(r.fileError) ? r.file : r.fileError));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] 自检异常：" + e);
            }
        }

        /// <summary>手动自检（设置页按钮）：跑一遍、写报告、记在 Last 里给弹窗用。</summary>
        internal static Report RunManual()
        {
            _done = true;   // 手动跑过就不再自动跑
            Report r;
            try { r = RunCore(true); }
            catch (Exception e)
            {
                r = new Report();
                r.at = DateTime.Now;
                r.when = r.at.ToString("yyyy-MM-dd HH:mm:ss");
                r.manual = true;
                r.world = string.IsNullOrEmpty(GameBridge.WorldName) ? "—" : GameBridge.WorldName;
                r.year = GameBridge.Year;
                r.month = GameBridge.Month;
                r.recorded = Chronicler.Recorded;
                r.lineName = string.IsNullOrEmpty(Chronicler.LineDir) ? "—" : Path.GetFileName(Chronicler.LineDir);
                Section s = NewSection(r, Tr("自检", "Self-check", "Самопроверка"));
                Add(s, r, Bad, Tr("自检自身出错", "Self-check crashed", "Сбой самопроверки"), e.GetType().Name + ": " + e.Message);
                r.fileError = e.GetType().Name + ": " + e.Message;
            }
            Last = r;
            return r;
        }

        static Report RunCore(bool manual)
        {
            Report r = Build(manual);
            string err;
            string path = WriteReport(r, out err);
            r.file = path ?? "";
            r.fileError = err ?? "";
            Last = r;   // 自动与手动都要记下最近一次结果（设置页「上次自检」行靠它）
            return r;
        }

        // ---------- 组装 ----------

        static Section NewSection(Report r, string title)
        {
            Section s = new Section();
            s.title = title;
            r.sections.Add(s);
            return s;
        }

        static void Add(Section s, Report r, int level, string name, string detail)
        {
            Row row = new Row();
            row.level = level;
            row.name = name ?? "";
            row.detail = detail ?? "";
            s.rows.Add(row);
            if (level == Ok) r.ok++;
            else if (level == Warn) r.warn++;
            else r.bad++;
        }

        static void Fail(Report r, Section s, Exception e)
        {
            Add(s, r, Bad, Tr("自检小节出错", "Section check crashed", "Сбой раздела проверки"),
                e.GetType().Name + ": " + e.Message);
        }

        static Report Build(bool manual)
        {
            Report r = new Report();
            r.at = DateTime.Now;
            r.when = r.at.ToString("yyyy-MM-dd HH:mm:ss");
            r.manual = manual;
            r.world = string.IsNullOrEmpty(GameBridge.WorldName) ? "—" : GameBridge.WorldName;
            r.year = GameBridge.Year;
            r.month = GameBridge.Month;
            r.recorded = Chronicler.Recorded;
            r.lineName = string.IsNullOrEmpty(Chronicler.LineDir) ? "—" : Path.GetFileName(Chronicler.LineDir);

            Section run = NewSection(r, Tr("运行", "Runtime", "Работа"));
            try { BuildRun(r, run); } catch (Exception e) { Fail(r, run, e); }

            Section hist = NewSection(r, Tr("世界史通道", "World-history channels", "Каналы истории мира"));
            try { BuildHistory(r, hist); } catch (Exception e) { Fail(r, hist, e); }

            Section gaz = NewSection(r, Tr("神鉴档案", "Gazetteer archive", "Архив справочника"));
            try { BuildGazetteer(r, gaz); } catch (Exception e) { Fail(r, gaz, e); }

            Section diag = NewSection(r, Tr("诊断提示", "Diagnostics", "Диагностика"));
            try { BuildDiagnostics(r, diag); } catch (Exception e) { Fail(r, diag, e); }
            if (diag.rows.Count == 0)
                Add(diag, r, Ok, Tr("诊断", "Diagnostics", "Диагностика"),
                    Tr("无异常记录", "no issues recorded", "проблем не отмечено"));

            return r;
        }

        static void BuildRun(Report r, Section s)
        {
            bool inWorld = !string.IsNullOrEmpty(Chronicler.LineDir) && r.year >= 0;
            Add(s, r, inWorld ? Ok : Bad,
                Tr("世界", "World", "Мир"),
                inWorld
                    ? Tr("第 " + r.year + " 年 · 第 " + r.month + " 月",
                         "Year " + r.year + " · Month " + r.month,
                         "Год " + r.year + " · месяц " + r.month)
                    : Tr("尚未进入世界", "not in a world yet", "мир ещё не загружен"));

            bool w = Chronicler.WriterOpen;
            Add(s, r, w ? Ok : Bad,
                Tr("史书写入", "Chronicle writer", "Запись летописи"),
                w ? Tr("events.jsonl 已打开", "events.jsonl open", "events.jsonl открыт")
                  : Tr("events.jsonl 未打开", "events.jsonl not open", "events.jsonl не открыт"));

            bool settling = Chronicler.Settling;
            Add(s, r, settling ? Warn : Ok,
                Tr("差分循环", "Diff loop", "Цикл сверки"),
                settling
                    ? Tr("开局静默中，稍后才开始差分", "start-up settle, diff starts shortly", "стартовая пауза, сверка начнётся чуть позже")
                    : Tr("正在轮询", "polling", "опрос идёт"));
        }

        static IList SafeList(string field, string elem)
        {
            try { return GameBridge.GetList(field, elem); }
            catch { return null; }
        }

        static void BuildHistory(Report r, Section s)
        {
            // 王国
            {
                IList l = SafeList("kingdoms", null);
                if (l == null) Add(s, r, Bad, Tr("王国", "Kingdoms", "Королевства"), Tr("列表取不到", "list unavailable", "список недоступен"));
                else Add(s, r, Ok, Tr("王国", "Kingdoms", "Королевства"),
                    Tr("当世 " + l.Count + " 国 · 已跟踪 " + Chronicler.KingdomCount + " 国",
                       l.Count + " in the world · " + Chronicler.KingdomCount + " tracked",
                       "в мире: " + l.Count + " · отслеживается: " + Chronicler.KingdomCount));
            }
            // 城市
            {
                IList l = SafeList("cities", null);
                if (l == null) Add(s, r, Bad, Tr("城市", "Cities", "Города"), Tr("列表取不到", "list unavailable", "список недоступен"));
                else Add(s, r, Ok, Tr("城市", "Cities", "Города"),
                    Tr("当世 " + l.Count + " 城 · 已跟踪 " + Chronicler.CityCount + " 城",
                       l.Count + " in the world · " + Chronicler.CityCount + " tracked",
                       "в мире: " + l.Count + " · отслеживается: " + Chronicler.CityCount));
            }
            // 战争
            {
                IList l = SafeList("wars", null);
                if (l == null) Add(s, r, Bad, Tr("战争", "Wars", "Войны"), Tr("列表取不到", "list unavailable", "список недоступен"));
                else Add(s, r, Ok, Tr("战争", "Wars", "Войны"),
                    Tr("进行中 " + Chronicler.WarCount + " 场（游戏 " + l.Count + " 场）",
                       Chronicler.WarCount + " tracked (game: " + l.Count + ")",
                       "идёт: " + Chronicler.WarCount + " (в игре: " + l.Count + ")"));
            }
            // 联盟
            {
                IList l = SafeList("alliances", null);
                if (l == null) Add(s, r, Bad, Tr("联盟", "Alliances", "Союзы"), Tr("列表取不到", "list unavailable", "список недоступен"));
                else Add(s, r, Ok, Tr("联盟", "Alliances", "Союзы"),
                    Tr("现存 " + l.Count + " · 已跟踪 " + Chronicler.AllianceCount,
                       l.Count + " present · " + Chronicler.AllianceCount + " tracked",
                       "сейчас: " + l.Count + " · отслеживается: " + Chronicler.AllianceCount));
            }
            // 军队
            {
                IList l = SafeList("armies", "Army");
                if (l == null) Add(s, r, Bad, Tr("军队", "Armies", "Армии"), Tr("列表取不到", "list unavailable", "список недоступен"));
                else Add(s, r, Ok, Tr("军队", "Armies", "Армии"),
                    Tr("现存 " + l.Count + " · 已跟踪 " + Chronicler.ArmyCount,
                       l.Count + " present · " + Chronicler.ArmyCount + " tracked",
                       "сейчас: " + l.Count + " · отслеживается: " + Chronicler.ArmyCount));
            }
            // 典籍
            {
                IList l = SafeList("books", "Book");
                if (l == null) Add(s, r, Bad, Tr("典籍", "Books", "Книги"), Tr("列表取不到", "list unavailable", "список недоступен"));
                else Add(s, r, Ok, Tr("典籍", "Books", "Книги"),
                    Tr("现存 " + l.Count + " 部 · 已跟踪 " + Chronicler.BookCount + " 部",
                       l.Count + " present · " + Chronicler.BookCount + " tracked",
                       "сейчас: " + l.Count + " · отслеживается: " + Chronicler.BookCount));
            }
            // 计划 / 阴谋
            {
                IList l = SafeList("plots", null);
                if (l == null) Add(s, r, Bad, Tr("阴谋", "Plots", "Заговоры"), Tr("列表取不到", "list unavailable", "список недоступен"));
                else Add(s, r, Ok, Tr("阴谋", "Plots", "Заговоры"),
                    Tr("进行中 " + l.Count + " · 已跟踪 " + Chronicler.PlotCount,
                       l.Count + " active · " + Chronicler.PlotCount + " tracked",
                       "активно: " + l.Count + " · отслеживается: " + Chronicler.PlotCount));
            }
            // 原版世界提示
            {
                if (!Chronicler.CfgBool("worldlog_live"))
                    Add(s, r, Ok, Tr("原版提示", "Game prompts", "Подсказки игры"),
                        Tr("已关闭（设置里可开）", "off (can enable in settings)", "выкл. (можно включить в настройках)"));
                else
                {
                    IList l = null;
                    try { l = GameBridge.GetWorldLogMessages(); } catch { }
                    if (l == null) Add(s, r, Bad, Tr("原版提示", "Game prompts", "Подсказки игры"),
                        Tr("读口未通", "reader unavailable", "чтец недоступен"));
                    else Add(s, r, Ok, Tr("原版提示", "Game prompts", "Подсказки игры"),
                        Tr("可读 " + l.Count + " 条", l.Count + " readable", "читается: " + l.Count));
                }
            }
            // 世界法则
            {
                if (!string.IsNullOrEmpty(Chronicler.LawError))
                    Add(s, r, Bad, Tr("世界法则", "World laws", "Законы мира"), Chronicler.LawError);
                else
                    Add(s, r, Ok, Tr("世界法则", "World laws", "Законы мира"),
                        Tr(Chronicler.LawCount + " 条", Chronicler.LawCount + " laws", "законов: " + Chronicler.LawCount));
            }
            // 物种 / 单位
            {
                if (!string.IsNullOrEmpty(Chronicler.UnitError))
                    Add(s, r, Bad, Tr("物种与单位", "Species & units", "Виды и юниты"), Chronicler.UnitError);
                else
                    Add(s, r, Ok, Tr("物种与单位", "Species & units", "Виды и юниты"),
                        Tr("已知物种 " + Chronicler.SpeciesCount + " 种",
                           Chronicler.SpeciesCount + " species known",
                           "известно видов: " + Chronicler.SpeciesCount));
            }
            // 神力钩子
            {
                int hk = PowerHook.Hooked;
                if (hk > 0)
                {
                    string le = PowerHook.LastError;
                    Add(s, r, string.IsNullOrEmpty(le) ? Ok : Warn, Tr("神力钩子", "God-power hooks", "Крючки сил"),
                        Tr(hk + " 个已挂" + (string.IsNullOrEmpty(le) ? "" : " · 最近：" + le),
                           hk + " hooked" + (string.IsNullOrEmpty(le) ? "" : " · last: " + le),
                           "подключено: " + hk + (string.IsNullOrEmpty(le) ? "" : " · последнее: " + le)));
                }
                else if (!string.IsNullOrEmpty(PowerHook.LastError))
                    Add(s, r, Bad, Tr("神力钩子", "God-power hooks", "Крючки сил"), PowerHook.LastError);
                else
                    Add(s, r, Warn, Tr("神力钩子", "God-power hooks", "Крючки сил"),
                        Tr("尚未挂上（自动重试中）", "not hooked yet (retrying)", "ещё не подключено (повтор)"));
            }
            // 死亡钩子
            {
                int dn = DeathHook.Patched;
                Add(s, r, dn > 0 ? Ok : Bad, Tr("死亡钩子", "Death hook", "Крючок смерти"),
                    dn > 0 ? Tr(dn + " 个方法", dn + " methods", "методов: " + dn)
                           : Tr("未安装", "not installed", "не установлен"));
            }
            // 灾变计数
            {
                int ex = GameBridge.StatAuto("deaths_explosion", -1);
                int fi = GameBridge.StatAuto("deaths_fire", -1);
                if (ex < 0 || fi < 0)
                    Add(s, r, Bad, Tr("灾变计数", "Disaster counters", "Счётчики бедствий"),
                        Tr("统计取不到", "counters unavailable", "счётчики недоступны"));
                else
                    Add(s, r, Ok, Tr("灾变计数", "Disaster counters", "Счётчики бедствий"),
                        Tr("爆炸亡 " + ex + " · 火亡 " + fi,
                           "explosion " + ex + " · fire " + fi,
                           "взрывы " + ex + " · огонь " + fi));
            }
            // 纪元
            {
                string eid = GameBridge.EraId();
                if (string.IsNullOrEmpty(eid))
                    Add(s, r, Warn, Tr("纪元", "Era", "Эра"),
                        Tr("此刻纪元未取到", "era unavailable right now", "эра сейчас недоступна"));
                else
                {
                    string en = GameBridge.EraName();
                    if (string.IsNullOrEmpty(en)) en = eid;
                    Add(s, r, Ok, Tr("纪元", "Era", "Эра"), en);
                }
            }
        }

        static void BuildGazetteer(Report r, Section s)
        {
            bool bound = !string.IsNullOrEmpty(Registry.FilePath);
            int ka = Registry.CountOf(Registry.KindKingdom, Registry.StateAlive);
            int kd = Registry.CountOf(Registry.KindKingdom, Registry.StateGone);
            int ca = Registry.CountOf(Registry.KindCity, Registry.StateAlive);
            int cd = Registry.CountOf(Registry.KindCity, Registry.StateGone);
            int ac = Registry.CountOf(Registry.KindActor, -1);
            Add(s, r, bound ? Ok : Bad, Tr("活档案", "Living archive", "Живой архив"),
                !bound ? Tr("未绑定档案文件", "archive file not bound", "файл архива не привязан")
                       : Tr("王国 " + ka + " 存 / " + kd + " 亡 · 城市 " + ca + " 存 / " + cd + " 毁 · 人物 " + ac,
                            "Kingdoms " + ka + " alive / " + kd + " fallen · Cities " + ca + " alive / " + cd + " ruined · People " + ac,
                            "Государства: " + ka + " живых / " + kd + " павших · Города: " + ca + " живых / " + cd + " разрушенных · Личности: " + ac));

            int rl = Registry.CountOfSub("religion"), cu = Registry.CountOfSub("culture"), la = Registry.CountOfSub("language");
            int cl = Registry.CountOfSub("clan"), am = Registry.CountOfSub("army"), al = Registry.CountOfSub("alliance");
            int gsum = rl + cu + la + cl + am + al;
            Add(s, r, Ok, Tr("群体名册", "Groups", "Группы"),
                gsum == 0 ? Tr("尚无条目", "none yet", "пока пусто")
                          : Tr("宗教 " + rl + " · 文化 " + cu + " · 语言 " + la + " · 氏族 " + cl + " · 军队 " + am + " · 联盟 " + al,
                               "Religions " + rl + " · Cultures " + cu + " · Languages " + la + " · Clans " + cl + " · Armies " + am + " · Alliances " + al,
                               "Религии " + rl + " · Культуры " + cu + " · Языки " + la + " · Кланы " + cl + " · Армии " + am + " · Союзы " + al));

            int bn = Chronicler.Bios.Count;
            string bk = "";
            string[] keys = { "king", "leader", "warrior", "strong", "longevity", "wealthy", "fertile", "renowned", "miracle" };
            for (int i = 0; i < keys.Length; i++)
            {
                int c = Chronicler.CountBioCat(keys[i]);
                if (c <= 0) continue;
                if (bk.Length > 0) bk += " · ";
                bk += BioCatLabel(keys[i]) + " " + c;
            }
            Add(s, r, Ok, Tr("名人册", "Biographies", "Биографии"),
                bn == 0 ? Tr("尚无入册者", "no one registered yet", "пока никого")
                        : Tr(bn + " 人" + (bk.Length > 0 ? "（" + bk + "）" : ""),
                             bn + " people" + (bk.Length > 0 ? " (" + bk + ")" : ""),
                             "лиц: " + bn + (bk.Length > 0 ? " (" + bk + ")" : "")));

            int an = Chronicler.Artifacts.Count;
            Add(s, r, Ok, Tr("受造者", "God-touched", "Затронутые богом"),
                an == 0 ? Tr("尚无", "none", "нет") : Tr(an + " 人", an + " people", "лиц: " + an));

            if (bound)
            {
                string path = Registry.FilePath;
                if (File.Exists(path))
                {
                    long len = 0;
                    try { len = new FileInfo(path).Length; } catch { }
                    Add(s, r, Ok, Tr("档案文件", "Archive file", "Файл архива"),
                        "registry.tsv · " + Math.Max(1, (int)(len / 1024)) + " KB");
                }
                else
                {
                    Add(s, r, Ok, Tr("档案文件", "Archive file", "Файл архива"),
                        Tr("尚未落盘（有变更后自动写）", "not saved yet (auto on next change)", "ещё не сохранён (запишется после изменения)"));
                }
            }

            // 王位世系单线化与无时间倒挂校验（跨回放线合并后仍应每段 end>=start、起始年不降序）
            int kChecked = 0, kBad = 0;
            string kFirstBad = "";
            List<Registry.Row> kRows = Registry.Rows(Registry.KindKingdom, "", -1);
            for (int i = 0; i < kRows.Count; i++)
            {
                Registry.Row kr = kRows[i];
                string kid = kr.id != null && kr.id.StartsWith("K:", StringComparison.Ordinal) ? kr.id.Substring(2) : "";
                if (kid.Length == 0) continue;
                List<string> kl = Chronicler.KingLine(kid);
                int prevStart = -1;
                for (int j = 0; j < kl.Count; j++)
                {
                    string row = kl[j];
                    int sep = row.LastIndexOf('　');
                    if (sep < 0) { kBad++; kFirstBad = row; break; }
                    int dash = row.IndexOf('–', sep);
                    int s0, e0;
                    if (dash < 0 || !int.TryParse(row.Substring(sep + 1, dash - sep - 1).Replace(",", ""), out s0) ||
                        !int.TryParse(row.Substring(dash + 1).Replace(",", ""), out e0))
                    { kBad++; kFirstBad = row; break; }
                    if (e0 < s0 || s0 < prevStart) { kBad++; kFirstBad = row + " (prevStart=" + prevStart + ")"; break; }
                    prevStart = s0;
                }
                kChecked++;
            }
            Add(s, r, kBad == 0 ? Ok : Bad,
                Tr("王位世系连续性", "Succession continuity", "Непрерывность династии"),
                kBad == 0
                    ? Tr(kChecked + " 个王国世系无时间倒挂", kChecked + " kingdom lines free of time inversion", "Линий без временных сдвигов: " + kChecked)
                    : Tr("发现 " + kBad + " 处：" + kFirstBad, "Issues: " + kBad + " — " + kFirstBad, "Нарушений: " + kBad + " — " + kFirstBad));

            // 分卷合并/另起一致性（纯内存校验，自动还原）
            string cMsg;
            bool cOk = Chronicler.DebugChapterCheck(out cMsg);
            Add(s, r, cOk ? Ok : Bad,
                Tr("分卷并卷一致性", "Volume merge consistency", "Согласованность слияния томов"),
                Tr(cMsg, cMsg, cMsg));

            // 三语固定标签（外文界面下不应残留中文）
            if (I18n.Current != I18n.Lang.Zh)
            {
                string[] fl = { "纪略", "国史", "小传", "心境", "描述", "本线", "全部线", "← 目录", "始末" };
                int fBad = 0;
                string fSample = "";
                for (int i = 0; i < fl.Length; i++)
                {
                    string tr = I18n.T(fl[i]);
                    for (int c = 0; c < tr.Length; c++)
                        if (tr[c] >= 0x4e00 && tr[c] <= 0x9fff) { fBad++; fSample = fl[i] + "→" + tr; break; }
                }
                Add(s, r, fBad == 0 ? Ok : Bad,
                    Tr("三语固定标签", "Trilingual fixed labels", "Фиксированные подписи (3 языка)"),
                    fBad == 0 ? Tr("外文标签无中文残留", "no CJK left in translated labels", "нет китайских иероглифов в подписях")
                              : Tr("残留 " + fBad + " 个：" + fSample, "leftover: " + fSample, "остатки: " + fSample));
            }
        }

        static void BuildDiagnostics(Report r, Section s)
        {
            string cn = Chronicler.CrashNote;
            if (!string.IsNullOrEmpty(cn))
            {
                string shown = cn;
                if (I18n.Current != I18n.Lang.Zh) { try { shown = I18n.T(cn); } catch { } }
                Add(s, r, Warn, Tr("上次中断", "Last interruption", "Прошлый сбой"), shown);
            }

            string ge = GameBridge.Error;
            if (!string.IsNullOrEmpty(ge))
                Add(s, r, Bad, Tr("读口错误", "Reader error", "Ошибка чтения"), ge);

            string msg = Chronicler.LastMessage ?? "";
            if (msg.StartsWith("采集异常", StringComparison.Ordinal) || msg.StartsWith("初始化失败", StringComparison.Ordinal))
                Add(s, r, Bad, Tr("运行提示", "Runtime message", "Сообщение среды"), msg);
        }

        // ---------- 写报告 ----------

        static string WriteReport(Report r, out string err)
        {
            err = "";
            try
            {
                if (string.IsNullOrEmpty(Chronicler.RootDir))
                {
                    err = Tr("数据目录为空", "data folder is empty", "папка данных пуста");
                    return "";
                }
                string path = Path.Combine(Chronicler.RootDir, FileName);
                File.WriteAllText(path, ToMarkdown(r), new UTF8Encoding(false));
                return path;
            }
            catch (Exception e)
            {
                err = e.GetType().Name + ": " + e.Message;
                return "";
            }
        }

        static string ToMarkdown(Report r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# " + Tr("ChronicleClaw 自检报告", "ChronicleClaw self-check report", "Отчёт самопроверки ChronicleClaw"));
            sb.AppendLine();
            string yearTxt = Tr("第 " + r.year + " 年", "year " + r.year, "год " + r.year);
            string recTxt = Tr(r.recorded + " 条", r.recorded + " entries", r.recorded + " записей");
            sb.AppendLine("- " + Tr("时间", "Time", "Время") + "：" + r.when + "（" + (r.manual ? Tr("手动", "manual", "вручную") : Tr("自动", "auto", "авто")) + "）");
            sb.AppendLine("- " + Tr("世界", "World", "Мир") + "：" + r.world + " · " + yearTxt + " · " + r.lineName);
            sb.AppendLine("- " + Tr("已录", "Recorded", "Записей") + "：" + recTxt);
            sb.AppendLine("- " + Tr("结论", "Result", "Итог") + "：" + SummaryText(r));
            sb.AppendLine();

            for (int si = 0; si < r.sections.Count; si++)
            {
                Section sec = r.sections[si];
                sb.AppendLine("## " + sec.title);
                sb.AppendLine();
                sb.AppendLine("| " + Tr("状态", "State", "Статус") + " | " + Tr("检查项", "Item", "Пункт") + " | " + Tr("读数", "Reading", "Значение") + " |");
                sb.AppendLine("|---|---|---|");
                for (int i = 0; i < sec.rows.Count; i++)
                {
                    Row row = sec.rows[i];
                    sb.AppendLine("| " + Glyph(row.level) + " | " + Esc(row.name) + " | " + Esc(row.detail) + " |");
                }
                sb.AppendLine();
            }

            // 最近记录（看一眼现行通道到底在写什么）
            List<Chronicler.Entry> es = Chronicler.Entries;
            if (es.Count > 0)
            {
                sb.AppendLine("## " + Tr("最近记录（10 条）", "Latest entries (10)", "Последние записи (10)"));
                sb.AppendLine();
                int start = Math.Max(0, es.Count - 10);
                for (int i = start; i < es.Count; i++)
                {
                    Chronicler.Entry e = es[i];
                    string t = (e.text ?? "").Replace("\r", " ").Replace("\n", " ");
                    sb.AppendLine("- [" + e.cat + "] " + t);
                }
                sb.AppendLine();
            }

            sb.AppendLine("> " + Tr("由「设置 → 自检」或进入世界 8 秒后的自动自检生成，每次覆盖本文件。",
                                    "Generated by Settings → Self-check or automatically 8 s after entering a world; each run overwrites this file.",
                                    "Создано кнопкой «Настройки → Самопроверка» или автоматически через 8 с после входа в мир; файл перезаписывается."));
            return sb.ToString();
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }
    }
}