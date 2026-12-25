using System;
using System.Collections;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;

namespace ChronicleClaw
{
    /// <summary>
    /// 采集 → 写入。
    /// v0.2 改走「世界状态差分」：王国/城市的增删改名与国王更替都在 MapBox 的公开集合里，
    /// 不再依赖抓不到的 WorldLog 消息列表。逐年另有统计条（MapStats 计数器差值）。
    /// </summary>
    internal static class Chronicler
    {
        internal static string RootDir = "";
        internal static string HistoryRootDir = "";
        internal static string WorldDir = "";
        internal static string LineDir = "";
        /// <summary>当前线标签，如 line_02（神鉴与档案都用它标「这是第几线」）。</summary>
        internal static string LineTag { get { return "line_" + _lineIndex.ToString("00"); } }
        internal static int CurrentLineIndex { get { return _lineIndex; } }
        internal static string LastMessage = "尚未开始";
        internal static int Recorded;
        internal static long Seq;
        internal static readonly List<string> Recent = new List<string>();

        internal class Entry
        {
            public int year;
            public int month;
            public bool hasDate;
            public string cat = "";
            public string id = "";
            public string body = "";
            public string text = "";
            // 事件的结构化字段（跳地图 / 检索 / 列传的前置）。
            // 旧条目没有这些字段，回载时留空，正文照常显示。
            public string eid = "";     // "K:12|K:34" 之类的稳定实体 id，多实体用 | 分隔
            public string ename = "";   // 写入时的名字快照，同上分隔
            public string sp = "";      // 原始 special1-3，多值用 | 分隔
            public string src = "";     // poll / backfill / derive / hook / system
            public string tpl = "";     // 模板 id
            public int x = -1, y = -1;  // 坐标（没有就不跳地图）
            public long seq;
            public int line;            // 瞬态：来自哪条世界线（line_NN 的 N；不落盘），谋战按线配对用（2026-12-22）
        }

        internal class KingdomRow
        {
            public string name = "";
            public string king = "";
            public int cities;
            public int founded = -1;
            public int population = -1;
        }

        internal class CityRow
        {
            public string name = "";
            public string kingdom = "";
            public int population = -1;
            public int founded = -1;
        }

        internal static readonly List<Entry> Entries = new List<Entry>();
        internal static readonly List<KingdomRow> KingdomRows = new List<KingdomRow>();
        internal static readonly List<CityRow> CityRows = new List<CityRow>();
        internal static readonly List<string> DeadNames = new List<string>();

        /// <summary>名人登记簿的一行：候选 → 名人 → 亡故（设计定稿 §6.3 / §10.4）。</summary>
        internal class BioRow
        {
            public string name = "";
            public string title = "";
            public string reason = "";
            public string kingdom = "";
            public int first = -1, last = -1, death = -1;
            public int kills = -1, level = -1;      // 来自活档案的采样，没采过就是 -1
            public int reign = -1;                  // 王的在位年数（下任即位年 − 本人即位年）
            public bool lastKing;                   // 亡国之君：一律立传
            public bool miracle;                    // 有过神迹（垂青/降身/赐名/圣痕）→ 无条件立传
            // 2026-12-19：人物志扩写（来自活档案采样 + 死亡钩子）
            public string role = "";                // 身份细目：国王 / 城主 / 战士 / 平民…
            public string species = "", sex = "";
            public string city = "", clan = "", religion = "", culture = "", language = "";
            public string traits = "", quote = "", cause = "";
            public int age = -1, renown = -1, happiness = -1, birthApprox = -1;
            public int life = -1, children = -1, money = -1;   // 「有趣的生物」指标 + 本族寿命
            public readonly List<string> cats = new List<string>();   // 所属栏目（可多属）
            public string summary = "";             // 小传（由数据拼成的一段话）
            public bool HasCat(string k) { return string.IsNullOrEmpty(k) || cats.Contains(k); }
            public string CatText()
            {
                if (cats.Count == 0) return "";
                string s = "";
                for (int i = 0; i < cats.Count; i++)
                    s += (s.Length > 0 ? "、" : "") + CatName(cats[i]);
                return s;
            }
            public bool dead { get { return death >= 0; } }
            public int tenure
            {
                get
                {
                    if (reign >= 0) return reign;
                    return first < 0 ? 0 : (last >= 0 ? last : 0) - first + 1;
                }
            }
        }
        internal static readonly List<BioRow> Bios = new List<BioRow>();

        internal static string CatName(string key)
        {
            switch (key)
            {
                case "king": return "国王";
                case "leader": return "领袖";
                case "warrior": return "勇士";
                case "strong": return "强者";
                case "longevity": return "长寿";
                case "wealthy": return "富豪";
                case "fertile": return "多子";
                case "renowned": return "名望";
                case "miracle": return "神眷";
                default: return "人物";
            }
        }

        internal static int CountBioCat(string key)
        {
            int n = 0;
            for (int i = 0; i < Bios.Count; i++) if (Bios[i].HasCat(key)) n++;
            return n;
        }

        /// <summary>受造者简表：被神点过的无名者/野怪，不占列传，只在人物页底折起来一行一条。</summary>
        internal class ArtifactRow
        {
            public string name = "";
            public string deed = "";
            public int year = -1;
        }
        internal static readonly List<ArtifactRow> Artifacts = new List<ArtifactRow>();

        class PendingRename { public string body, eid, names; public object focus; }
        static readonly Dictionary<string, PendingRename> _pendingRenames = new Dictionary<string, PendingRename>();
        internal static readonly Dictionary<long, int> _cityFounded = new Dictionary<long, int>();

        static string _curWorld = "";
        static string _curDna = "";
        static int _lineIndex = 1;
        static int _maxYear = -1;
        static string _lastEra = "";

        static StreamWriter _jsonl;
        // WAL：每条事件同时写一份冗余日志，后台每秒/每 64 条刷一次；
        // 崩溃后启动时把 WAL 里 seq 更大的行补回 events.jsonl（不改旧条目）。
        static StreamWriter _wal;
        static string _walPath;
        static long _walBytes;
        static int _walSince;
        static readonly object _flushLock = new object();
        static Thread _flushThread;
        static volatile bool _stopFlush;
        static string _crashNote = "";
        static float _flushTimer, _retryTimer, _diffTimer;
        // 有未落盘的内容才写：以前每秒无条件 Flush 一次，空转也在写盘
        static bool _dirty;
        // 换存档/换世界标记：Restart 置位，下一次成功 Init 时强制另起世界线。
        // 修复：以前换档走 Restart→Init→PickLine 会复用旧 line_NN，新世界的记录直接混进旧线。
        static bool _forceNewLine;
        static bool _rewindLogged;
        static int _lastYear = -1;
        static int _lastMonth = -1;

        static Dictionary<long, string> _king = new Dictionary<long, string>();
        static Dictionary<long, string> _city = new Dictionary<long, string>();
        // 城市对象缓存：王国事件要借首都的位置跳地图（王国数据本身没有 x/y）
        static Dictionary<long, object> _cityObjs = new Dictionary<long, object>();
        static readonly Dictionary<long, int> _kingSince = new Dictionary<long, int>();
        static readonly Dictionary<long, int> _kingdomFounded = new Dictionary<long, int>();
        static Dictionary<string, bool> _laws = new Dictionary<string, bool>();
        static Dictionary<long, string> _units = new Dictionary<long, string>();
        static int _unitTick;
        static float _dropTimer;
        static string _lawError = "";
        static readonly Dictionary<string, int> _base = new Dictionary<string, int>();
        static string _listError = "";

        static readonly string[] Months =
        {
            "首春月", "仲春月", "余春月", "新夏月", "盛夏月", "晚夏月",
            "初秋月", "秋半月", "凉秋月", "早冬月", "霜寒月", "暮冬月"
        };

        // ---------- 完整设置：五组，全局 config.json / 本世界 settings.json 两级 ----------
        // 优先级：本世界 > 全局 > 默认值。UI 里每项右侧的小标记点一下切作用域。
        internal enum CfgKind { Bool, Int, Enum, Text }

        internal class SettingDef
        {
            internal string Key, Label, Default;
            internal int Group;
            internal CfgKind Kind;
            internal string[] Options;
            internal SettingDef(string k, string l, int g, CfgKind kd, string d, params string[] opts)
            { Key = k; Label = l; Group = g; Kind = kd; Default = d; Options = opts; }
        }

        internal static readonly string[] CfgGroupNames = { "记录内容", "时间与归档", "输出与保存", "界面与史官", "高级与兼容" };

        internal static readonly string[] CatKeys =
        {
            "kingdom", "crown", "city", "war", "law", "power",
            "unit", "edit", "group", "disaster", "drop", "era_stats", "plot", "book"
        };
        internal static readonly string[] CatLabels =
        {
            "王国兴亡", "王位更替", "城市建毁", "战争外交", "法则更替", "神力施放",
            "物种与最爱", "神之编辑", "群体教义", "灾变", "掉落物", "纪元与年总结", "阴谋计划", "典籍著述"
        };

        internal static readonly SettingDef[] Defs =
        {
            new SettingDef("power_mode","神力记录",0,CfgKind.Enum,"阈值","阈值","全记","关"),
            new SettingDef("unclassified","未分类事件照录",0,CfgKind.Bool,"true"),
            new SettingDef("flavor_density","风味密度",0,CfgKind.Enum,"中","关","低","中","高"),
            new SettingDef("flavor_battles","收录：决定性战役",0,CfgKind.Bool,"true"),
            new SettingDef("flavor_extinctions","收录：物种灭绝",0,CfgKind.Bool,"true"),
            new SettingDef("flavor_feats","收录：名人战绩",0,CfgKind.Bool,"true"),
            new SettingDef("flavor_milestones","收录：人口里程碑",0,CfgKind.Bool,"true"),
            new SettingDef("rename_mode","改名入史粒度",0,CfgKind.Enum,"全部","全部","仅国号","关"),
            new SettingDef("rename_delay","改名延迟一年确认",0,CfgKind.Bool,"true"),
            new SettingDef("army_wave","易将合并年数",0,CfgKind.Int,"5"),
            new SettingDef("unit_scan_interval","单位扫描间隔（秒）",0,CfgKind.Int,"5"),
            new SettingDef("unit_cap","单位收录上限",0,CfgKind.Int,"300"),

            new SettingDef("chapter_mode","章节切法",1,CfgKind.Enum,"纪元优先","纪元优先","固定百年"),
            new SettingDef("chapter_years","百年章长",1,CfgKind.Int,"100"),
            new SettingDef("era_merge","纪元合卷阈值（年）",1,CfgKind.Int,"50"),
            new SettingDef("era_split","纪元拆卷阈值（年）",1,CfgKind.Int,"500"),
            new SettingDef("millennium","千年索引",1,CfgKind.Bool,"true"),
            new SettingDef("month_precision","月精度",1,CfgKind.Enum,"全月名","全月名","四季","关"),
            new SettingDef("gap_note","缺卷保留",1,CfgKind.Bool,"true"),

            new SettingDef("output_dir","编年史目录",2,CfgKind.Text,"ChronicleClaws\\WorldHistory"),
            new SettingDef("export_format","导出格式",2,CfgKind.Enum,"md+jsonl","md","md+jsonl","txt"),
            new SettingDef("autosave","自动保存",2,CfgKind.Enum,"成卷","成卷","定时","退出"),
            new SettingDef("autosave_interval","定时间隔（秒）",2,CfgKind.Int,"600"),
            new SettingDef("backup_keep","备份保留（份）",2,CfgKind.Int,"3"),
            new SettingDef("first_backfill","首次补录",2,CfgKind.Bool,"true"),
            new SettingDef("backfill_mark","补录 ⟲ 标记",2,CfgKind.Bool,"true"),
            new SettingDef("auto_archive","终卷自动归档",2,CfgKind.Bool,"false"),
            new SettingDef("archive_manage","编年史管理",2,CfgKind.Text,"按钮"),

            new SettingDef("show_claw","显示史钳",3,CfgKind.Bool,"true"),
            new SettingDef("signoff","卷末落款",3,CfgKind.Bool,"true"),
            new SettingDef("signature","署名",3,CfgKind.Text,"史钳"),
            new SettingDef("theme","正文主题",3,CfgKind.Enum,"素纸","素纸","夜读"),
            new SettingDef("font","正文字体",3,CfgKind.Enum,"雅黑","雅黑","黑体","Noto"),
            new SettingDef("font_size","正文字号",3,CfgKind.Int,"14"),
            new SettingDef("jump_map","条目跳转地图",3,CfgKind.Bool,"true"),

            new SettingDef("power_death_threshold","神力死亡阈值",4,CfgKind.Int,"15"),
            new SettingDef("war_min_size","战争规模下限",4,CfgKind.Int,"20"),
            new SettingDef("flavor_ratio_cap","风味占比上限（%）",4,CfgKind.Int,"30"),
            new SettingDef("notable_tenure","名人：在位占寿命比例（%）",4,CfgKind.Int,"60"),
            new SettingDef("notable_kills","名人：击杀数",4,CfgKind.Int,"50"),
            new SettingDef("notable_level","名人：等级",4,CfgKind.Int,"10"),
            new SettingDef("worldlog_live","收录：原版世界提示",0,CfgKind.Bool,"true"),
            new SettingDef("log_check_interval","日志校验间隔（秒）",4,CfgKind.Int,"300"),
            new SettingDef("async_write","异步写盘",4,CfgKind.Bool,"true"),
            new SettingDef("same_frame_merge","同帧合并",4,CfgKind.Bool,"true"),
            new SettingDef("backfill_cap","补录上限",4,CfgKind.Int,"2000"),
            new SettingDef("fsync","强同步 fsync",4,CfgKind.Bool,"false"),
            new SettingDef("wal_roll","WAL 滚切（MB）",4,CfgKind.Int,"5"),
            new SettingDef("crash_notice","崩溃提示",4,CfgKind.Bool,"true"),
            new SettingDef("debug_log","调试日志",4,CfgKind.Bool,"false"),
        };

        static readonly Dictionary<string, string> _globalCfg = new Dictionary<string, string>();
        static readonly Dictionary<string, string> _worldCfg = new Dictionary<string, string>();

        internal static bool CfgBool(string key)
        {
            bool v;
            return bool.TryParse(CfgText(key), out v) ? v : false;
        }

        internal static int CfgInt(string key)
        {
            int v;
            return int.TryParse(CfgText(key), out v) ? v : 0;
        }

        internal static string CfgText(string key)
        {
            string s;
            if (_worldCfg.TryGetValue(key, out s)) return s;
            if (_globalCfg.TryGetValue(key, out s)) return s;
            for (int i = 0; i < Defs.Length; i++) if (Defs[i].Key == key) return Defs[i].Default;
            for (int i = 0; i < CatKeys.Length; i++) if (CatKeys[i] == key) return "true";
            return "";
        }

        internal static bool CfgOptionNext(string key, out string scope)
        {
            SettingDef d = null;
            for (int i = 0; i < Defs.Length; i++) if (Defs[i].Key == key) { d = Defs[i]; break; }
            if (d == null || d.Options == null || d.Options.Length == 0) { scope = ""; return false; }
            string cur = CfgText(key), next = cur;
            for (int i = 0; i < d.Options.Length; i++)
                if (d.Options[i] == cur) { next = d.Options[(i + 1) % d.Options.Length]; break; }
            if (next == cur) next = d.Options[0];
            scope = _worldCfg.ContainsKey(key) ? "本世界" : "全局";
            SetCfg(key, next, scope == "全局");
            return true;
        }

        internal static string CfgScope(string key)
        {
            if (_worldCfg.ContainsKey(key)) return "本世界";
            if (_globalCfg.ContainsKey(key)) return "全局";
            return "默认";
        }

        internal static void SetCfg(string key, string value, bool global)
        {
            Dictionary<string, string> d = global ? _globalCfg : _worldCfg;
            d[key] = value;
            WriteCfgFile(global ? GlobalPath() : SettingsPath(), d);
        }

        /// <summary>设置项右侧的小标记：本世界 ⇄ 全局/默认 来回切。</summary>
        internal static void ToggleCfgScope(string key)
        {
            if (_worldCfg.ContainsKey(key))
            {
                _worldCfg.Remove(key);
                WriteCfgFile(SettingsPath(), _worldCfg);
            }
            else
            {
                _worldCfg[key] = CfgText(key);
                WriteCfgFile(SettingsPath(), _worldCfg);
            }
        }

        internal static bool CatEnabled(string key) { return CfgBool(key); }

        internal static void SetCatEnabled(string key, bool on) { SetCfg(key, on ? "true" : "false", false); }

        /// <summary>恢复初始设置：清空全局 config.json 与本世界 settings.json，所有项回落到默认值（不动已写下的史书）。</summary>
        internal static bool ResetAllCfg()
        {
            try
            {
                _globalCfg.Clear();
                _worldCfg.Clear();
                string gp = GlobalPath();
                if (gp != null && File.Exists(gp)) File.Delete(gp);
                string sp = SettingsPath();
                if (sp != null && File.Exists(sp)) File.Delete(sp);
                Debug.Log("[ChronicleClaw] 已恢复初始设置（config.json / settings.json 已清空）");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] ResetAllCfg: " + e.Message);
                return false;
            }
        }

        // ---------- 设置槽位：3 个可命名方案，保存当前全局+本世界覆盖 ----------

        internal const int SettingSlotCount = 3;

        static string SettingSlotPath(int slot)
        {
            if (string.IsNullOrEmpty(RootDir) || slot < 0 || slot >= SettingSlotCount) return null;
            return Path.Combine(RootDir, "setting_slot_" + (slot + 1) + ".json");
        }

        internal static string SettingSlotName(int slot)
        {
            try
            {
                string p = SettingSlotPath(slot);
                if (p == null || !File.Exists(p)) return "";
                string s = File.ReadAllText(p, Encoding.UTF8);
                Match m = Regex.Match(s, "\"name\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
                return m.Success ? UnescapeJson(m.Groups[1].Value) : "槽位 " + (slot + 1);
            }
            catch { return "槽位 " + (slot + 1); }
        }

        internal static bool SettingSlotExists(int slot)
        {
            string p = SettingSlotPath(slot);
            return p != null && File.Exists(p);
        }

        internal static bool SaveSettingSlot(int slot, string name)
        {
            try
            {
                string p = SettingSlotPath(slot);
                if (p == null) return false;
                if (string.IsNullOrWhiteSpace(name)) name = "槽位 " + (slot + 1);
                StringBuilder sb = new StringBuilder("{\"schema\":1");
                sb.Append(",\"name\":\"").Append(Esc(name.Trim())).Append('"');
                AppendCfgObject(sb, "global", _globalCfg);
                AppendCfgObject(sb, "world", _worldCfg);
                sb.Append('}');
                File.WriteAllText(p, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] SaveSettingSlot: " + e.Message);
                return false;
            }
        }

        static void AppendCfgObject(StringBuilder sb, string key, Dictionary<string, string> cfg)
        {
            sb.Append(",\"").Append(key).Append("\":{");
            bool first = true;
            foreach (KeyValuePair<string, string> kv in cfg)
            {
                if (!first) sb.Append(',');
                first = false;
                bool quoted = IsTextCfg(kv.Key);
                sb.Append('"').Append(Esc(kv.Key)).Append("\":");
                if (quoted) sb.Append('"').Append(Esc(kv.Value)).Append('"');
                else sb.Append(kv.Value);
            }
            sb.Append('}');
        }

        static bool IsTextCfg(string key)
        {
            for (int i = 0; i < Defs.Length; i++)
                if (Defs[i].Key == key)
                    return Defs[i].Kind == CfgKind.Text || Defs[i].Kind == CfgKind.Enum;
            return false;
        }

        internal static bool LoadSettingSlot(int slot, out string message)
        {
            message = "";
            try
            {
                string p = SettingSlotPath(slot);
                if (p == null || !File.Exists(p)) { message = "槽位为空"; return false; }
                string json = File.ReadAllText(p, Encoding.UTF8);
                Dictionary<string, string> g = new Dictionary<string, string>();
                Dictionary<string, string> w = new Dictionary<string, string>();
                string gj = ExtractJsonObject(json, "global");
                string wj = ExtractJsonObject(json, "world");
                if (!string.IsNullOrEmpty(gj)) ReadCfg(gj, g);
                if (!string.IsNullOrEmpty(wj)) ReadCfg(wj, w);

                _globalCfg.Clear();
                _worldCfg.Clear();
                foreach (KeyValuePair<string, string> kv in g) _globalCfg[kv.Key] = kv.Value;
                foreach (KeyValuePair<string, string> kv in w) _worldCfg[kv.Key] = kv.Value;
                WriteCfgFile(GlobalPath(), _globalCfg);
                string sp = SettingsPath();
                if (!string.IsNullOrEmpty(sp))
                {
                    WriteCfgFile(sp, _worldCfg);
                    LoadSettings();
                }
                else
                {
                    message = "已读取全局设置；进入世界后本世界设置才会落盘";
                }
                Debug.Log("[ChronicleClaw] 设置槽位 " + (slot + 1) + " 已读取");
                return true;
            }
            catch (Exception e)
            {
                message = e.Message;
                Debug.LogWarning("[ChronicleClaw] LoadSettingSlot: " + e.Message);
                return false;
            }
        }

        internal static bool RenameSettingSlot(int slot, string name)
        {
            try
            {
                string p = SettingSlotPath(slot);
                if (p == null || !File.Exists(p) || string.IsNullOrWhiteSpace(name)) return false;
                string json = File.ReadAllText(p, Encoding.UTF8);
                string escaped = Esc(name.Trim());
                if (Regex.IsMatch(json, "\"name\"\\s*:\\s*\"(?:\\\\.|[^\"\\\\])*\""))
                    json = Regex.Replace(json, "\"name\"\\s*:\\s*\"(?:\\\\.|[^\"\\\\])*\"",
                                         "\"name\":\"" + escaped + "\"");
                else
                    json = "{\"schema\":1,\"name\":\"" + escaped + "\"," + json.Substring(1);
                File.WriteAllText(p, json, new UTF8Encoding(false));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] RenameSettingSlot: " + e.Message);
                return false;
            }
        }

        internal static bool DeleteSettingSlot(int slot)
        {
            try
            {
                string p = SettingSlotPath(slot);
                if (p == null || !File.Exists(p)) return false;
                File.Delete(p);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] DeleteSettingSlot: " + e.Message);
                return false;
            }
        }

        static string ExtractJsonObject(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\\{");
            if (!m.Success) return "";
            int start = json.IndexOf('{', m.Index + m.Length - 1);
            if (start < 0) return "";
            int depth = 0;
            bool inStr = false;
            bool esc = false;
            for (int i = start; i < json.Length; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    if (esc) esc = false;
                    else if (c == '\\') esc = true;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') inStr = true;
                else if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return json.Substring(start, i - start + 1);
                }
            }
            return "";
        }

        static string UnescapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n");
        }

        static string GlobalPath()
        {
            return string.IsNullOrEmpty(RootDir) ? null : Path.Combine(RootDir, "config.json");
        }

        static string SettingsPath()
        {
            return string.IsNullOrEmpty(WorldDir) ? null : Path.Combine(WorldDir, "settings.json");
        }

        static void LoadSettings()
        {
            try
            {
                _globalCfg.Clear(); _worldCfg.Clear();
                string gp = GlobalPath();
                if (gp != null && File.Exists(gp)) ReadCfg(File.ReadAllText(gp), _globalCfg);
                string p = SettingsPath();
                if (p != null && File.Exists(p)) ReadCfg(File.ReadAllText(p), _worldCfg);
                Debug.Log("[ChronicleClaw] 设置已载入 · 全局 " + _globalCfg.Count + " 项 · 本世界 " +
                          _worldCfg.Count + " 项 · 关闭 " + DisabledCatList());
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] LoadSettings: " + e.Message); }
        }

        static void ReadCfg(string s, Dictionary<string, string> into)
        {
            if (string.IsNullOrEmpty(s)) return;
            for (int i = 0; i < Defs.Length; i++) ReadOne(s, Defs[i].Key, Defs[i].Kind, into);
            for (int i = 0; i < CatKeys.Length; i++) ReadOne(s, CatKeys[i], CfgKind.Bool, into);
        }

        static void ReadOne(string s, string key, CfgKind kind, Dictionary<string, string> into)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                s, "\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"\\s*:\\s*(\"[^\"]*\"|true|false|-?\\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) return;
            string v = m.Groups[1].Value;
            if (v.StartsWith("\"")) v = v.Substring(1, Math.Max(0, v.Length - 2));
            into[key] = v;
        }

        static void WriteCfgFile(string path, Dictionary<string, string> d)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                StringBuilder sb = new StringBuilder("{\"schema\":1");
                foreach (KeyValuePair<string, string> kv in d)
                {
                    bool quoted = false;
                    for (int i = 0; i < Defs.Length; i++)
                        if (Defs[i].Key == kv.Key && (Defs[i].Kind == CfgKind.Text || Defs[i].Kind == CfgKind.Enum)) quoted = true;
                    sb.Append(",\"").Append(Esc(kv.Key)).Append("\":");
                    if (quoted) sb.Append('"').Append(Esc(kv.Value)).Append('"');
                    else sb.Append(kv.Value);
                }
                sb.Append("}");
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] 写配置失败: " + e.Message); }
        }

        static string DisabledCatList()
        {
            List<string> xs = new List<string>();
            for (int i = 0; i < CatKeys.Length; i++) if (!CatEnabled(CatKeys[i])) xs.Add(CatKeys[i]);
            return xs.Count == 0 ? "无" : string.Join(",", xs.ToArray());
        }

        static string CatKeyOf(string cat)
        {
            switch (cat)
            {
                case "kingdom": return "kingdom";
                case "crown": return "crown";
                case "city": return "city";
                case "war": case "diplo": return "war";
                case "law": return "law";
                case "power": return "power";
                case "unit": return "unit";
                case "edit": return "edit";
                case "group": return "group";
                case "disaster": return "disaster";
                case "drop": return "drop";
                case "era": case "stats": return "era_stats";
                case "plot": return "plot";
                case "book": return "book";
                default: return "";   // system / gap_note 等骨架说明不受开关影响
            }
        }

        static readonly string[] Counters =
        {
            "kingdomsCreated","kingdomsDestroyed","citiesCreated","citiesDestroyed",
            "warsStarted","peacesMade","religionsCreated","culturesCreated","languagesCreated",
            "clansCreated","clansDestroyed","alliancesMade","alliancesDissolved","deaths"
        };

        // ---------- 初始化 ----------

        static readonly StringBuilder _initSegSb = new StringBuilder(512);
        static long _initSegT0;
        static void InitSegMark(string name)
        {
            long n = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_initSegSb.Length > 0) _initSegSb.Append(' ');
            _initSegSb.Append(name).Append('=').Append(MsBetween(_initSegT0, n).ToString("0.0"));
            _initSegT0 = n;
        }

        internal static void Init()
        {
            try
            {
                _initSegSb.Length = 0;
                _initSegT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                long _initAllT0 = _initSegT0;
                string gameRoot = Path.GetDirectoryName(Application.dataPath.TrimEnd('\\', '/'));
                RootDir = Path.Combine(gameRoot, "ChronicleClaws");
                HistoryRootDir = Path.Combine(RootDir, "WorldHistory");
                Directory.CreateDirectory(RootDir);
                Directory.CreateDirectory(HistoryRootDir);
                GameBridge.Init();

                // 门槛：地图已装载 + 世界名非空 + 年份已可读。
                // 载入过程中（读图约 12 秒）世界名已经出现、年份仍是 -1，若此时初始化，
                // 基线会建在「半张图」上，随后的 LifeDna 变化还会把世界线切走 —— 必须先等年份就绪。
                if (!GameBridge.MapOk || string.IsNullOrEmpty(GameBridge.WorldName) || GameBridge.Year < 0)
                {
                    LastMessage = "等待世界载入…（地图=" + (GameBridge.MapOk ? "已装载" : "无") +
                                  " · 名=" + (string.IsNullOrEmpty(GameBridge.WorldName) ? "空" : GameBridge.WorldName) +
                                  " · 年=" + GameBridge.Year + "）";
                    // 读图等待期后台预读历史 jsonl 进 _historyFileCache（缓存自带长度与写入时间校验），
                    // 正式 Init 时 LoadHistory 直接命中缓存，免去主线程集中解析的卡顿尖峰。
                    PrewarmHistoryInBackground();
                    return;
                }

                if (!_initOneTimeDone)
                {
                    _initOneTimeDone = true;
                    MigrateAllLegacyWorldDirs();
                    // 异常中断提示：正常退出会删掉 _running；还在就说明上次没走 Shutdown。
                    // 只在年份就绪后处理一次：此前每次 1.5s 重试都删写 _running，会把第二次重试误判成「上次异常中断」且年份是 -1。
                    try
                    {
                        string run = Path.Combine(RootDir, "_running");
                        if (File.Exists(run))
                        {
                            if (string.IsNullOrEmpty(_crashNote) && CfgBool("crash_notice"))
                                _crashNote = "上次异常中断，已恢复至第 " + GameBridge.Year + " 年";
                            File.Delete(run);
                        }
                        File.WriteAllText(run, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    }
                    catch { }
                    DeathHook.Install();
                    // 旧版自检产物（_selfcheck.txt / _夜晚自检.md）退役：现统一由 SelfTest 写 _自检报告.md。
                    try
                    {
                        string legacy1 = Path.Combine(RootDir, "_selfcheck.txt");
                        if (File.Exists(legacy1)) File.Delete(legacy1);
                        string legacy2 = Path.Combine(RootDir, "_夜晚自检.md");
                        if (File.Exists(legacy2)) File.Delete(legacy2);
                    }
                    catch { }
                }
                InitSegMark("gbDeath");

                string world = Sanitize(GameBridge.WorldName);
                WorldDir = ResolveWorldDir(world);
                WriteWorldInfo();
                LoadSettings();
                InitSegMark("worldInfoCfg");
                PickLine();
                if (_forceNewLine)
                {
                    _lineIndex++;
                    LineDir = Path.Combine(WorldDir, "line_" + _lineIndex.ToString("00"));
                    _forceNewLine = false;
                    Debug.Log("[ChronicleClaw] 换档另起 " + LineDir + " · dna=" + GameBridge.LifeDna);
                }
                Directory.CreateDirectory(LineDir);
                OpenFiles();
                InitSegMark("openFiles");
                WriteMeta(null, null);
                Registry.Load(LineDir);          // 活档案，只认本线（跨线会串身份）
                LoadSpeciesSeen();               // 已现身过的物种（每条线只记一次「现身」）
                LoadNotable();                   // 玩家投放过的物种（本线 notable.txt；没投过就只有蟹斯拉）
                InitSegMark("regMeta");
                // 首次装 mod（这个世界一条记录都没有）时，把游戏自带历史库的残存记录补进书；
                // 已有记录的世界绝不补，避免和此前逐条记下的事件重复。
                Backfill();
                InitSegMark("backfill");
                LoadHistory();          // 把同世界所有旧线的条目并进书页（否则重启后看着像历史丢了）
                InitSegMark("loadHist");
                RebuildMillenniumIndex();
                _maxYear = LastYear(Path.Combine(LineDir, "events.jsonl"));
                InitSegMark("idxLastYr");
                if (GameBridge.Year > _maxYear) _maxYear = GameBridge.Year;
                _rewindLogged = false;
                Debug.Log("[ChronicleClaw] Init _maxYear=" + _maxYear + " · year=" + GameBridge.Year + " · " + LineDir);
                _curWorld = GameBridge.WorldName;
                _curDna = GameBridge.LifeDna;
                if (_crashNote.StartsWith("上次异常中断", StringComparison.Ordinal) && GameBridge.Year >= 0)
                    _crashNote = "上次异常中断，已恢复至第 " + GameBridge.Year.ToString("N0") + " 年";

                Baseline();
                InitSegMark("baseline");
                // 载入存档时「年份可读」早于「王国/城市/群体/单位列表装配完毕」：
                // 此刻 Baseline 拍到的是半张表，1.5 秒后首轮差分就会把整个世界当成刚诞生（又一轮「立国 / 现于世间」）。
                // 所以给一段静默期：期内不差分，期满清空全部「上一帧」状态重做基线。
                _settleUntil = UnityEngine.Time.realtimeSinceStartup + 3.5f;

                // 每局第一次进入世界时，把游戏内容清单倒出来一份（只读）
                if (!GameDumper.Done) GameDumper.DumpAll();
                InitSegMark("dumpAll");

                // 神力钩子：世界就绪后再挂，确保神力资产已加载
                PowerHook.Install();
                InitSegMark("powerHook");

                Debug.Log("[ChronicleClaw] Init分段(ms) " + _initSegSb.ToString() + " · total=" +
                          MsBetween(_initAllT0, System.Diagnostics.Stopwatch.GetTimestamp()).ToString("0.0"));
                LastMessage = "记录中 · " + world + " · line_" + _lineIndex.ToString("00");
                Debug.Log("[ChronicleClaw] Init OK · " + world + " · line_" + _lineIndex.ToString("00") +
                          " · 第 " + GameBridge.Year + " 年 · dna=" + GameBridge.LifeDna);
            }
            catch (Exception e)
            {
                LastMessage = "初始化失败：" + e.Message;
                Debug.LogError("[ChronicleClaw] Init: " + e);
            }
        }

        static bool _initOneTimeDone;
        static int _prewarmBusy;
        static string _prewarmDir = "";
        static float _prewarmAt = -999f;

        // 仅在主菜单/读图 Year<0 等待期触发；后台线程只做纯文件 IO 与线程安全的 ParseEntry（[ThreadStatic] 缓冲），
        // 绝不碰 Unity API 或 GameBridge 状态。写入前与正式读取前都按 (长度, LastWriteTimeUtc) 校验，旧文件被追写会自动重读。
        static void PrewarmHistoryInBackground()
        {
            try
            {
                if (!GameBridge.MapOk || string.IsNullOrEmpty(GameBridge.WorldName)) return;
                float now = UnityEngine.Time.realtimeSinceStartup;
                string wd = Path.Combine(HistoryRootDir, Sanitize(GameBridge.WorldName));
                if (_prewarmDir == wd && now - _prewarmAt < 4f) return;
                if (!Directory.Exists(wd)) return;
                if (System.Threading.Interlocked.CompareExchange(ref _prewarmBusy, 1, 0) != 0) return;
                _prewarmDir = wd;
                _prewarmAt = now;
                System.Threading.Tasks.Task.Run(delegate
                {
                    try { PrewarmHistoryFiles(wd); }
                    catch { }
                    finally { System.Threading.Interlocked.Exchange(ref _prewarmBusy, 0); }
                });
            }
            catch { System.Threading.Interlocked.Exchange(ref _prewarmBusy, 0); }
        }

        static void PrewarmHistoryFiles(string wd)
        {
            string[] dirs = Directory.GetDirectories(wd, "line_*");
            Array.Sort(dirs, StringComparer.Ordinal);
            for (int d = 0; d < dirs.Length; d++)
            {
                string f = Path.Combine(dirs[d], "events.jsonl");
                if (!File.Exists(f)) continue;
                int lno = LineNoFromDir(dirs[d]);
                try
                {
                    FileInfo fi = new FileInfo(f);
                    long flen = fi.Length;
                    long wticks = fi.LastWriteTimeUtc.Ticks;
                    lock (_historyFileCache)
                    {
                        FileEntryCache ce0;
                        if (_historyFileCache.TryGetValue(f, out ce0) && ce0.items != null && ce0.length == flen && ce0.writeTicks == wticks)
                            continue;
                    }
                    List<Entry> parsed = new List<Entry>();
                    using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        flen = fs.Length;
                        using (StreamReader rd = new StreamReader(fs, Encoding.UTF8))
                        {
                            string ln;
                            while ((ln = rd.ReadLine()) != null)
                            {
                                Entry e = ParseEntry(ln);
                                if (e != null) { e.line = lno; parsed.Add(e); }
                            }
                        }
                    }
                    long w2 = File.GetLastWriteTimeUtc(f).Ticks;
                    FileEntryCache ce = new FileEntryCache();
                    ce.length = flen;
                    ce.writeTicks = w2;
                    ce.items = parsed;
                    lock (_historyFileCache)
                    {
                        if (_historyFileCache.Count < 128 || _historyFileCache.ContainsKey(f))
                            _historyFileCache[f] = ce;
                    }
                }
                catch { }
            }
        }

        /// <summary>启动时迁移所有旧版世界目录；系统目录（_archive/_dump 等）不动。</summary>
        static void MigrateAllLegacyWorldDirs()
        {
            try
            {
                foreach (string legacy in Directory.GetDirectories(RootDir))
                {
                    string name = Path.GetFileName(legacy);
                    if (string.IsNullOrEmpty(name) ||
                        name.Equals("WorldHistory", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("_") || name.StartsWith("."))
                        continue;

                    bool looksLikeWorld =
                        Directory.GetDirectories(legacy, "line_*").Length > 0 ||
                        File.Exists(Path.Combine(legacy, "meta.json")) ||
                        File.Exists(Path.Combine(legacy, "registry.tsv")) ||
                        File.Exists(Path.Combine(legacy, "events.jsonl"));
                    if (!looksLikeWorld) continue;

                    ResolveWorldDir(name);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] 批量迁移旧历史目录失败: " + e.Message);
            }
        }

        /// <summary>
        /// 新世界史目录：ChronicleClaws/WorldHistory/&lt;世界名&gt;。
        /// 旧版本直接放在 ChronicleClaws/&lt;世界名&gt;；首次进入时整体迁移，避免“改路径后旧史消失”。
        /// </summary>
        static string ResolveWorldDir(string safeWorldName)
        {
            string preferred = Path.Combine(HistoryRootDir, safeWorldName);
            string legacy = Path.Combine(RootDir, safeWorldName);
            try
            {
                if (Directory.Exists(legacy) &&
                    !string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(preferred), StringComparison.OrdinalIgnoreCase))
                {
                    if (!Directory.Exists(preferred))
                    {
                        Directory.CreateDirectory(HistoryRootDir);
                        Directory.Move(legacy, preferred);
                        Debug.Log("[ChronicleClaw] 历史目录迁移 " + legacy + " → " + preferred);
                    }
                    else
                    {
                        MergeLegacyWorldDir(legacy, preferred);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] 历史目录迁移失败，本世界仍使用新目录: " + e.Message);
            }
            Directory.CreateDirectory(preferred);
            return preferred;
        }

        static void MergeLegacyWorldDir(string legacy, string preferred)
        {
            string backupRoot = Path.Combine(preferred, "_legacy_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            foreach (string dir in Directory.GetDirectories(legacy))
            {
                string target = Path.Combine(preferred, Path.GetFileName(dir));
                if (!Directory.Exists(target)) Directory.Move(dir, target);
                else
                {
                    Directory.CreateDirectory(backupRoot);
                    Directory.Move(dir, Path.Combine(backupRoot, Path.GetFileName(dir)));
                }
            }
            foreach (string file in Directory.GetFiles(legacy))
            {
                string target = Path.Combine(preferred, Path.GetFileName(file));
                if (!File.Exists(target)) File.Move(file, target);
                else
                {
                    Directory.CreateDirectory(backupRoot);
                    File.Move(file, Path.Combine(backupRoot, Path.GetFileName(file)));
                }
            }
            try { if (Directory.GetFileSystemEntries(legacy).Length == 0) Directory.Delete(legacy); } catch { }
            Debug.Log("[ChronicleClaw] 新旧历史目录均存在，未冲突内容已合并；冲突项备份到 " + backupRoot);
        }

        internal static void OpenHistoryFolder()
        {
            try
            {
                string d = !string.IsNullOrEmpty(WorldDir) ? WorldDir :
                           !string.IsNullOrEmpty(HistoryRootDir) ? HistoryRootDir : RootDir;
                if (string.IsNullOrEmpty(d)) return;
                Directory.CreateDirectory(d);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + d + "\"")
                {
                    UseShellExecute = true
                });
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] OpenHistoryFolder: " + e.Message); }
        }

        /// <summary>选一条世界线：已有 line_NN 里取编号最大的继续写，没有就从 01 开始。</summary>
        static void PickLine()
        {
            int max = 0;
            try
            {
                if (!string.IsNullOrEmpty(WorldDir) && Directory.Exists(WorldDir))
                {
                    string[] dirs = Directory.GetDirectories(WorldDir, "line_*");
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string name = Path.GetFileName(dirs[i]);
                        int n;
                        if (int.TryParse(name.Substring(5), out n) && n > max) max = n;
                    }
                }
            }
            catch { }
            _lineIndex = max > 0 ? max : 1;
            LineDir = Path.Combine(WorldDir, "line_" + _lineIndex.ToString("00"));
        }

        /// <summary>读档回退：不覆盖旧卷，另起一条世界线。</summary>
        static void Branch(string why)
        {
            ResetScanSlices();
            CloseWriters();

            int prev = _maxYear;
            _lineIndex++;
            LineDir = Path.Combine(WorldDir, "line_" + _lineIndex.ToString("00"));
            Directory.CreateDirectory(Path.Combine(LineDir, "卷"));

            _king.Clear(); _city.Clear(); _base.Clear(); _kingSince.Clear();
            _knownUids.Clear();
            Entries.Clear(); Recent.Clear(); KingdomRows.Clear(); CityRows.Clear(); DeadNames.Clear();
            Seq = 0;
            _chapYear = -1;
            _maxYear = GameBridge.Year;

            WriteMeta("line_" + (_lineIndex - 1).ToString("00"),
                      "读档回退 " + prev + " → " + GameBridge.Year);
            Debug.Log("[ChronicleClaw] Branch " + why + " → line_" + _lineIndex.ToString("00") +
                      "（" + prev + " → " + GameBridge.Year + "）");
            OpenFiles();
            // 另起一线后，书页要把**所有线**重新并进来。
            Registry.Reset(LineDir);         // 新线从零建档，不继承旧线的末王与国教
            LoadSpeciesSeen();               // 新线的「已现身」表从零开始
            // 投放物种登记跟着世界走：另起一线时把上一条线的 notable.txt 抄过来，
            // 否则回档后玩家投放过物种的死亡记录会无声停掉。
            try
            {
                string prevNotable = Path.Combine(Path.GetDirectoryName(LineDir),
                    "line_" + (_lineIndex - 1).ToString("00"), "notable.txt");
                if (File.Exists(prevNotable) && !File.Exists(NotablePath)) File.Copy(prevNotable, NotablePath);
            }
            catch { }
            LoadNotable();
            // 否则 Branch 时清空的 Entries 只剩新线内容，作者会以为「刚做的事没进历史」
            // （实际都写在 events.jsonl 里，只是界面看不到）。
            LoadHistory();
            RebuildMillenniumIndex();
            Baseline();
            LastMessage = "另起一线 · line_" + _lineIndex.ToString("00");
        }

        static void WriteMeta(string branchOf, string reason)
        {
            try
            {
                string p = Path.Combine(LineDir, "meta.json");
                if (File.Exists(p)) return;
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"schema\":1,\"line\":\"line_").Append(_lineIndex.ToString("00")).Append("\"");
                sb.Append(",\"world\":\"").Append(Esc(GameBridge.WorldName)).Append("\"");
                sb.Append(",\"life_dna\":\"").Append(Esc(GameBridge.LifeDna)).Append("\"");
                sb.Append(",\"start_year\":").Append(GameBridge.Year);
                sb.Append(",\"branch_of\":").Append(branchOf == null ? "null" : "\"" + branchOf + "\"");
                sb.Append(",\"reason\":").Append(reason == null ? "null" : "\"" + Esc(reason) + "\"");
                sb.Append(",\"created\":\"").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("\"}");
                File.WriteAllText(p, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ---------- world.json / 百年快照 / 千年索引 ----------

        static int _lastSnapshotYear = -1;
        static int _millennium = -1;

        static void WriteWorldInfo()
        {
            try
            {
                string p = Path.Combine(WorldDir, "world.json");
                if (File.Exists(p)) return;
                object box = GameBridge.MapBox();
                StringBuilder sb = new StringBuilder("{\"schema\":1");
                sb.Append(",\"name\":\"").Append(Esc(GameBridge.WorldName)).Append('"');
                sb.Append(",\"life_dna\":\"").Append(Esc(GameBridge.LifeDna)).Append('"');
                Type boxType = box == null ? GameBridge.FindTypePublic("MapBox") : box.GetType();
                sb.Append(",\"width\":").Append(GameBridge.StaticInt(boxType, "width"));
                sb.Append(",\"height\":").Append(GameBridge.StaticInt(boxType, "height"));
                sb.Append(",\"first_year\":").Append(GameBridge.Year);
                sb.Append(",\"created\":\"").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("\"}");
                File.WriteAllText(p, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] world.json: " + e.Message); }
        }

        static string JsonNames(List<string> xs)
        {
            StringBuilder sb = new StringBuilder("[");
            for (int i = 0; i < xs.Count && i < 30; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(Esc(xs[i])).Append('"');
            }
            return sb.Append(']').ToString();
        }

        static List<string> GroupNames(string field)
        {
            List<string> xs = new List<string>();
            try
            {
                IList list = GameBridge.GetList(field);
                if (list == null) return xs;
                for (int i = 0; i < list.Count && xs.Count < 30; i++)
                {
                    string n = list[i] == null ? "" : MetaObjName(list[i]);
                    if (!string.IsNullOrEmpty(n)) xs.Add(n);
                }
            }
            catch { }
            return xs;
        }

        // ---------- 编年史管理：归档 / 抹除三步 / 导出 ----------
        static int _discardStep;

        static void CloseWriters()
        {
            try
            {
                Flush();
                CloseChapter();
                if (_jsonl != null) { _jsonl.Dispose(); _jsonl = null; }
                if (_wal != null) { _wal.Dispose(); _wal = null; }
            }
            catch { }
        }

        static void CloseAllFiles() { CloseWriters(); }

        internal static string DiscardHint()
        {
            return "抹除 " + _discardStep + "/3" + (_discardStep == 2 ? "（再点一次确认）" : "");
        }

        internal static void ArchiveCurrent()
        {
            if (string.IsNullOrEmpty(WorldDir) || !Directory.Exists(WorldDir)) return;
            try
            {
                CloseAllFiles();
                string parent = Path.Combine(RootDir, "_archive");
                Directory.CreateDirectory(parent);
                string dest = Path.Combine(parent, Sanitize(GameBridge.WorldName) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.Move(WorldDir, dest);
                Debug.Log("[ChronicleClaw] 已归档 → " + dest);
                LastMessage = "已归档 · " + Path.GetFileName(dest);
                Restart();
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] 归档失败: " + e.Message); }
        }

        /// <summary>抹除三步：点三次才真移走；移走的是软删除，仍能在 _discarded 找回。</summary>
        internal static void DiscardCurrent()
        {
            _discardStep++;
            if (_discardStep < 3) return;
            _discardStep = 0;
            if (string.IsNullOrEmpty(WorldDir) || !Directory.Exists(WorldDir)) return;
            try
            {
                CloseAllFiles();
                string parent = Path.Combine(RootDir, "_discarded");
                Directory.CreateDirectory(parent);
                string dest = Path.Combine(parent, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Sanitize(GameBridge.WorldName));
                Directory.Move(WorldDir, dest);
                Debug.Log("[ChronicleClaw] 已软删除 → " + dest);
                LastMessage = "已抹除（可从 _discarded 找回）";
                Restart();
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] 抹除失败: " + e.Message); }
        }

        internal static void ExportCurrent()
        {
            if (string.IsNullOrEmpty(WorldDir) || !Directory.Exists(WorldDir)) return;
            try
            {
                Flush();
                string parent = Path.Combine(RootDir, "_exports");
                Directory.CreateDirectory(parent);
                string dest = Path.Combine(parent, Sanitize(GameBridge.WorldName) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory(dest);
                string fmt = CfgText("export_format");
                StringBuilder md = new StringBuilder("# " + GameBridge.WorldName + I18n.T(" · 世界编年史") + Environment.NewLine);
                StringBuilder txt = new StringBuilder();
                StringBuilder events = new StringBuilder();
                string[] lines = Directory.GetDirectories(WorldDir, "line_*");
                Array.Sort(lines, StringComparer.Ordinal);
                for (int d = 0; d < lines.Length; d++)
                {
                    string volDir = Path.Combine(lines[d], "卷");
                    if (Directory.Exists(volDir))
                    {
                        string[] vols = Directory.GetFiles(volDir, "*.md");
                        Array.Sort(vols, StringComparer.Ordinal);
                        for (int v = 0; v < vols.Length; v++)
                        {
                            // 自己的 StreamWriter 以 FileShare.Read 占着当前卷，直接 ReadAllText 会撞
                            // Sharing violation（踩过）；必须 FileShare.ReadWrite 自读。
                            using (FileStream fs = new FileStream(vols[v], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            using (StreamReader rd = new StreamReader(fs, Encoding.UTF8))
                                md.AppendLine(I18n.TranslateText(rd.ReadToEnd())).AppendLine();
                        }
                    }
                    string ef = Path.Combine(lines[d], "events.jsonl");
                    if (File.Exists(ef))
                    {
                        using (FileStream fs = new FileStream(ef, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (StreamReader rd = new StreamReader(fs, Encoding.UTF8))
                        {
                            string ln;
                            while ((ln = rd.ReadLine()) != null)
                            {
                                events.AppendLine(ln);   // jsonl 永远保留中文原文，不回改
                                Entry e = ParseEntry(ln);
                                if (e != null) txt.AppendLine(I18n.T(e.text));
                            }
                        }
                    }
                }
                if (fmt == "txt") File.WriteAllText(Path.Combine(dest, "chronicle.txt"), txt.ToString(), Encoding.UTF8);
                else
                {
                    File.WriteAllText(Path.Combine(dest, "chronicle.md"), md.ToString(), Encoding.UTF8);
                    if (fmt == "md+jsonl")
                        File.WriteAllText(Path.Combine(dest, "events.jsonl"), events.ToString(), Encoding.UTF8);
                }
                Debug.Log("[ChronicleClaw] 已导出 " + fmt + " → " + dest);
                LastMessage = "已导出 · " + fmt;
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] 导出失败: " + e.Message); }
        }

        internal static void ManageArchives() { ExportCurrent(); }

        internal static void TestSnapshot() { MaybeSnapshot(100); }

        static void MaybeSnapshot(int year)
        {
            if (year <= 0 || year % 100 != 0 || year == _lastSnapshotYear) return;
            _lastSnapshotYear = year;
            BuildBios();
            try
            {
                StringBuilder sb = new StringBuilder("{\"schema\":1,\"year\":").Append(year);
                sb.Append(",\"population\":").Append(GameBridge.StatInt("population"));
                List<string> kn = new List<string>();
                for (int i = 0; i < KingdomRows.Count && i < 30; i++)
                    kn.Add(KingdomRows[i].name + (string.IsNullOrEmpty(KingdomRows[i].king) ? "" : "（王：" + KingdomRows[i].king + "）"));
                sb.Append(",\"kingdoms\":").Append(JsonNames(kn));
                sb.Append(",\"cities\":").Append(CityRows.Count);
                sb.Append(",\"religions\":").Append(JsonNames(GroupNames("religions")));
                sb.Append(",\"cultures\":").Append(JsonNames(GroupNames("cultures")));
                sb.Append(",\"languages\":").Append(JsonNames(GroupNames("languages")));
                sb.Append(",\"clans\":").Append(JsonNames(GroupNames("clans")));
                List<string> bios = new List<string>();
                for (int i = 0; i < Bios.Count && i < 30; i++)
                    bios.Add(Bios[i].name + "（" + Bios[i].tenure + "年）");
                sb.Append(",\"notables\":").Append(JsonNames(bios));
                sb.Append(",\"deaths\":{");
                string[] deathKeys = { "deaths", "deaths_explosion", "deaths_fire", "deaths_divine",
                                       "deaths_plague", "deaths_eaten", "deaths_gravity" };
                for (int i = 0; i < deathKeys.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('"').Append(deathKeys[i]).Append("\":").Append(GameBridge.StatAuto(deathKeys[i]));
                }
                sb.Append("}}");
                string text = sb.ToString();
                string dir = Path.Combine(LineDir, "卷");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "snapshot_" + year.ToString("0000") + ".json"), text, Encoding.UTF8);
                File.WriteAllText(Path.Combine(LineDir, "snapshot.json"), text, Encoding.UTF8);
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] snapshot: " + e.Message); }
        }

        /// <summary>千年索引：每 1000 年一页，只放统计与大事索引（派生文件，可随时重造）。</summary>
        static void RebuildMillenniumIndex()
        {
            try
            {
                if (string.IsNullOrEmpty(LineDir) || !CfgBool("millennium")) return;
                List<Entry> es = Entries;
                int[] blocks = new int[es.Count];
                int n = 0;
                for (int i = 0; i < es.Count; i++)
                {
                    int b = es[i].year <= 0 ? 0 : (es[i].year / 1000) * 1000;
                    if (n == 0 || blocks[n - 1] != b) blocks[n++] = b;
                }
                StringBuilder sb = new StringBuilder("# 千年索引 · ").Append(GameBridge.WorldName).AppendLine();
                sb.AppendLine();
                int pos = 0;
                for (int k = 0; k < n; k++)
                {
                    int b = blocks[k];
                    sb.AppendLine("## 第 " + (b / 1000 + 1).ToString("N0") + " 千年（第 " +
                                  b.ToString("N0") + "–" + (b + 999).ToString("N0") + " 年）");
                    sb.AppendLine();
                    int cnt = 0;
                    while (pos < es.Count)
                    {
                        int eb = es[pos].year <= 0 ? 0 : (es[pos].year / 1000) * 1000;
                        if (eb != b) break;
                        Entry e = es[pos++];
                        string line = e.text.Length > 80 ? e.text.Substring(0, 80) + "…" : e.text;
                        sb.AppendLine("- 第 " + e.year.ToString("N0") + " 年 · " + line);
                        cnt++;
                        if (cnt > 3000) break;
                    }
                    sb.AppendLine();
                }
                File.WriteAllText(Path.Combine(LineDir, "00_千年索引.md"), sb.ToString(), Encoding.UTF8);
                _millennium = es.Count > 0 ? es[es.Count - 1].year / 1000 : 0;
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] 千年索引: " + e.Message); }
        }

        /// <summary>取日志文件里出现过的最大年份，用来判断读档回退。</summary>
        static int LastYear(string path)
        {
            try
            {
                if (!File.Exists(path)) { Debug.Log("[ChronicleClaw] LastYear: 文件不存在 " + path); return -1; }
                // 不能用 File.ReadAllBytes：自己的 StreamWriter 已以 FileShare.Read 占着文件，
                // ReadAllBytes 会吃 Sharing violation，让 LastYear 从上线起一直静默失败。
                byte[] all;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    all = new byte[fs.Length];
                    int read = 0;
                    while (read < all.Length)
                    {
                        int n = fs.Read(all, read, all.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                }
                int from = Math.Max(0, all.Length - 8192);
                string tail = Encoding.UTF8.GetString(all, from, all.Length - from);
                int i = tail.LastIndexOf("\"year\":", StringComparison.Ordinal);
                if (i < 0) { Debug.Log("[ChronicleClaw] LastYear: 尾部无 year 键（" + all.Length + "B）"); return -1; }
                i += 7;
                int j = i;
                while (j < tail.Length && (char.IsDigit(tail[j]) || tail[j] == '-')) j++;
                int v;
                if (int.TryParse(tail.Substring(i, j - i), out v))
                {
                    Debug.Log("[ChronicleClaw] LastYear=" + v + "（tail " + (all.Length - from) + "B）");
                    return v;
                }
                Debug.Log("[ChronicleClaw] LastYear: 解析失败 片段=" + tail.Substring(i, Math.Max(0, Math.Min(40, tail.Length - i))));
                return -1;
            }
            catch (Exception ex) { Debug.LogWarning("[ChronicleClaw] LastYear 失败 " + ex.Message); return -1; }
        }

        static string Sanitize(string s)
        {            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(s);
            for (int i = 0; i < sb.Length; i++)
                for (int j = 0; j < bad.Length; j++)
                    if (sb[i] == bad[j]) sb[i] = '_';
            return sb.ToString().Trim();
        }

        static void OpenFiles()
        {
            string jsonl = Path.Combine(LineDir, "events.jsonl");

            if (File.Exists(jsonl)) Seq = RepairTail(jsonl);
            ReplayWal(jsonl);
            _jsonl = new StreamWriter(new FileStream(jsonl, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                                      new UTF8Encoding(false));
            _jsonl.AutoFlush = false;

            _walPath = Path.Combine(LineDir, "events.wal");
            _wal = new StreamWriter(new FileStream(_walPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                                    new UTF8Encoding(false));
            _wal.AutoFlush = false;
            _walBytes = new FileInfo(_walPath).Length;
            _walSince = 0;
            StartFlushThread();

            Directory.CreateDirectory(Path.Combine(LineDir, "卷"));
        }

        /// <summary>崩溃恢复：WAL 里 seq 大于主文件最后 seq 的完整行补回去；坏尾行丢弃。</summary>
        static void ReplayWal(string jsonl)
        {
            try
            {
                string[] wals = Directory.GetFiles(Path.GetDirectoryName(jsonl), "*.wal");
                long maxSeq = Seq;
                List<string> pending = new List<string>();
                for (int w = 0; w < wals.Length; w++)
                {
                    using (FileStream fs = new FileStream(wals[w], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (StreamReader rd = new StreamReader(fs, Encoding.UTF8))
                    {
                        string ln;
                        while ((ln = rd.ReadLine()) != null)
                        {
                            if (ln.IndexOf("\"seq\":", StringComparison.Ordinal) < 0) continue;
                            int p = ln.IndexOf("\"seq\":", StringComparison.Ordinal) + 6;
                            int q = p;
                            while (q < ln.Length && char.IsDigit(ln[q])) q++;
                            long s;
                            if (!long.TryParse(ln.Substring(p, q - p), out s)) continue;
                            if (s <= maxSeq) continue;
                            pending.Add(ln);
                            maxSeq = s;
                        }
                    }
                }
                if (pending.Count > 0)
                {
                    using (FileStream fs = new FileStream(jsonl, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    using (StreamWriter sw = new StreamWriter(fs, new UTF8Encoding(false)))
                        for (int i = 0; i < pending.Count; i++) sw.WriteLine(pending[i]);
                    Debug.Log("[ChronicleClaw] WAL 恢复 " + pending.Count + " 条 → " + jsonl);
                    if (CfgBool("crash_notice"))
                        _crashNote = "上次异常中断，已恢复至第 " + GameBridge.Year + " 年（补回 " + pending.Count + " 条）";
                }
                for (int w = 0; w < wals.Length; w++)
                {
                    try { File.Move(wals[w], wals[w] + ".done-" + DateTime.Now.ToString("yyyyMMdd_HHmmss")); }
                    catch { }
                }
                Seq = Math.Max(Seq, maxSeq);
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] WAL 恢复失败: " + e.Message); }
        }

        static void StartFlushThread()
        {
            if (_flushThread != null && _flushThread.IsAlive) return;
            _stopFlush = false;
            _flushThread = new Thread(delegate ()
            {
                while (!_stopFlush)
                {
                    Thread.Sleep(1000);
                    try { Flush(); } catch { }
                    if (DiagOn()) { try { FlushSliceDiag(); } catch { } }
                }
            });
            _flushThread.IsBackground = true;
            _flushThread.Start();
        }

        static void WalWrite(string line)
        {
            try
            {
                if (_wal == null) return;
                _wal.WriteLine(line);
                _walBytes += Encoding.UTF8.GetByteCount(line) + 2;
                _walSince++;
                int every = Math.Max(8, 64);
                if (_walSince >= every) FlushWal();
                int rollMb = Math.Max(1, CfgInt("wal_roll"));
                if (_walBytes > rollMb * 1024 * 1024) RollWal();
            }
            catch { }
        }

        static void FlushWal()
        {
            try
            {
                if (_wal == null) return;
                _wal.Flush();
                ((FileStream)_wal.BaseStream).Flush(CfgBool("fsync"));
                _walSince = 0;
            }
            catch { }
        }

        static void RollWal()
        {
            try
            {
                FlushWal();
                _wal.Dispose();
                string done = Path.Combine(LineDir, "events_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".wal");
                File.Move(_walPath, done);
                _wal = new StreamWriter(new FileStream(_walPath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite),
                                        new UTF8Encoding(false));
                _wal.AutoFlush = false;
                _walBytes = 0;
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] WAL 滚切失败: " + e.Message); }
        }

        // ---------- 首次补录：把游戏自带历史库的残存之记补进书 ----------
        // 设计定稿 §8：src=backfill；旧条目永不回改。游戏历史库是 db.DBGetter 的
        // 静态读口（最近 2000 条结构化 WorldLogMessage，带 x/y/单位/王国 id），
        // 只在「这个世界从没有过我们的记录」时读一次，不进帧循环。

        class LogRow
        {
            public int year, month, ts;
            public string id = "", s1 = "", s2 = "", s3 = "";
            public string cat = "system", tpl = "", body = "", eid = "", names = "", sp = "";
            public int x = -1, y = -1;
        }

        static string BackfillFlag()
        {
            return string.IsNullOrEmpty(WorldDir) ? null : Path.Combine(WorldDir, "_backfilled.txt");
        }

        /// <summary>已经写进书里的事件（年|正文），补录时逐条比对，绝不重复、绝不回改旧条目。</summary>
        static HashSet<string> ExistingEventKeys()
        {
            HashSet<string> keys = new HashSet<string>();
            try
            {
                if (string.IsNullOrEmpty(WorldDir) || !Directory.Exists(WorldDir)) return keys;
                string[] dirs = Directory.GetDirectories(WorldDir, "line_*");
                for (int d = 0; d < dirs.Length; d++)
                {
                    string f = Path.Combine(dirs[d], "events.jsonl");
                    if (!File.Exists(f)) continue;
                    using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (StreamReader rd = new StreamReader(fs, Encoding.UTF8))
                    {
                        string ln;
                        while ((ln = rd.ReadLine()) != null)
                        {
                            Entry e = ParseEntry(ln);
                            if (e != null) keys.Add(e.year + "|" + e.text);
                        }
                    }
                }
            }
            catch { }
            return keys;
        }

        internal static void Backfill()
        {
            try
            {
                if (!CfgBool("first_backfill")) return;
                string flag = BackfillFlag();
                if (flag != null && File.Exists(flag)) return;   // 这个世界已经补过，绝不再补
                IList logs = GameBridge.GetWorldLogMessages();
                if (logs == null) { Debug.Log("[ChronicleClaw] 历史库不可读，跳过首次补录"); return; }

                List<LogRow> rows = new List<LogRow>();
                int guard = 0;
                int cap = Math.Max(100, CfgInt("backfill_cap"));
                for (int i = 0; i < logs.Count && guard < cap; i++, guard++)
                {
                    object msg = null;
                    try { msg = logs[i]; } catch { continue; }
                    if (msg == null) continue;
                    LogRow r = new LogRow();
                    r.ts = GameBridge.LogInt(msg, "timestamp");
                    r.year = r.ts / 60 + 1;
                    r.month = (r.ts % 60) / 5 + 1;
                    if (r.month < 1) r.month = 1;
                    if (r.month > 12) r.month = 12;
                    r.id = GameBridge.LogStr(msg, "asset_id");
                    r.s1 = GameBridge.LogStr(msg, "special1");
                    r.s2 = GameBridge.LogStr(msg, "special2");
                    r.s3 = GameBridge.LogStr(msg, "special3");
                    r.x = GameBridge.LogInt(msg, "x", -1);
                    r.y = GameBridge.LogInt(msg, "y", -1);
                    long kid = GameBridge.LogLong(msg, "kingdom_id", -1);
                    long uid = GameBridge.LogLong(msg, "unit_id", -1);
                    if (kid > 0) r.eid = "K:" + kid;
                    else if (uid > 0) r.eid = "U:" + uid;
                    r.names = Join3(r.s1, r.s2, r.s3);
                    r.sp = r.names;
                    RenderLog(r);
                    if (!string.IsNullOrEmpty(r.body)) rows.Add(r);
                }
                rows.Sort(delegate (LogRow a, LogRow b) { return a.ts.CompareTo(b.ts); });

                HashSet<string> seen = ExistingEventKeys();
                int first = -1, last = -1, added = 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    LogRow r = rows[i];
                    string key = r.year + "|" + MonthText(r.year, r.month) + r.body;
                    if (seen.Contains(key)) continue;
                    seen.Add(key);
                    if (first < 0) first = r.year;
                    last = r.year;
                    added++;
                    EmitEx(r.cat, r.id,
                           CfgBool("backfill_mark") ? "⟲ " + r.body : r.body, true, r.year, r.month,
                           "backfill", r.tpl, r.eid, r.names, r.sp, r.x, r.y);
                }
                if (added == 0)
                {
                    Debug.Log("[ChronicleClaw] 首次补录 · 历史库 " + logs.Count + " 条，无新条目（已记全）");
                    return;
                }

                // 缺卷说明：装 mod 前后的空档留一页，不补写、不掩盖（设计定稿 §4.3）
                int live = GameBridge.Year;
                if (live > 0 && CfgBool("gap_note"))
                {
                    int gapFrom = last >= 0 ? last + 1 : 1;
                    if (live - gapFrom >= 1)
                    {
                        int gapTo = live - 1;
                        string note = "第 " + gapFrom.ToString("N0") + "–" + gapTo.ToString("N0") +
                                      " 年，共 " + (gapTo - gapFrom + 1).ToString("N0") +
                                      " 年，无卷。史钳自第 " + live.ToString("N0") + " 年始录。" +
                                      (first >= 0
                                        ? "此前之事，已据存档残记尽数补入；不可考者，留白。"
                                        : "此前之事，无记可考，留白。");
                        WriteMd(gapFrom, note);
                        EmitEx("system", "gap_note", note, false, gapFrom, -1,
                               "derive", "gap", "", "", "", -1, -1);
                    }
                }
                if (flag != null) File.WriteAllText(flag, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                Flush();
                Debug.Log("[ChronicleClaw] 首次补录 · 历史库 " + logs.Count + " 条 → 入书 " + added +
                          " 条（第 " + first + "–" + last + " 年）");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] 首次补录失败（不影响后续记录）: " + e.Message);
            }
        }

        static string Join3(string a, string b, string c)
        {
            List<string> xs = new List<string>();
            if (!string.IsNullOrEmpty(a)) xs.Add(a);
            if (!string.IsNullOrEmpty(b)) xs.Add(b);
            if (!string.IsNullOrEmpty(c)) xs.Add(c);
            return string.Join("|", xs.ToArray());
        }

        static string LogLocale(string id)
        {
            string[] keys = { "disaster_" + id, "world_log_" + id, id };
            for (int i = 0; i < keys.Length; i++)
            {
                string s = GameBridge.LocText(keys[i]);
                if (!string.IsNullOrEmpty(s) && s != keys[i]) return s;
            }
            return id;
        }

        /// <summary>游戏日志键 → 史书口吻的一句话。未知键原样保留 special1-3（宁可难看，不可丢失）。</summary>
        static void RenderLog(LogRow r)
        {
            string a = r.s1, b = r.s2, c = r.s3;
            string id = r.id;
            r.tpl = id;
            if (id == "kingdom_new") { r.cat = "kingdom"; r.body = a + " 立国。"; }
            else if (id == "kingdom_destroyed") { r.cat = "kingdom"; r.body = a + " 亡。"; }
            else if (id == "kingdom_shattered" || id == "kingdom_fractured") { r.cat = "kingdom"; r.body = a + " 分裂。"; }
            else if (id == "city_new") { r.cat = "city"; r.body = a + " 建城。"; }
            else if (id == "city_destroyed") { r.cat = "city"; r.body = a + " 毁。"; }
            else if (id == "log_city_revolted") { r.cat = "city"; r.body = a + " 叛。"; }
            else if (id == "king_new") { r.cat = "crown"; r.body = a + " 王 " + b + " 即位。"; }
            else if (id == "king_dead") { r.cat = "crown"; r.body = a + " 王 " + b + " 崩。"; }
            else if (id == "king_killed") { r.cat = "crown"; r.body = a + " 王 " + b + " 遇弑。"; r.tpl = "king_killed"; }
            else if (id == "king_fled_city" || id == "king_fled_capital") { r.cat = "crown"; r.body = a + " 王 " + b + " 弃都。"; }
            else if (id == "king_left") { r.cat = "crown"; r.body = a + " 王 " + b + " 去位。"; }
            else if (id == "diplomacy_war_started") { r.cat = "war"; r.body = a + " 向 " + b + " 宣战。"; r.tpl = "war_start"; }
            else if (id == "total_war_started") { r.cat = "war"; r.body = a + " 向世间宣战。"; }
            else if (id == "diplomacy_war_ended") { r.cat = "war"; r.body = a + " 罢兵言和。"; }
            else if (id == "alliance_new") { r.cat = "diplo"; r.body = a + " 与 " + b + " 结盟。"; }
            else if (id == "alliance_dissolved") { r.cat = "diplo"; r.body = a + " 与 " + b + " 解盟。"; }
            else if (id == "kingdom_royal_clan_new") { r.cat = "clan"; r.body = a + " 立王室氏族 " + b + "。"; }
            else if (id == "kingdom_royal_clan_changed") { r.cat = "clan"; r.body = a + " 王室氏族改称 " + b + "。"; }
            else if (id == "kingdom_royal_clan_dead") { r.cat = "clan"; r.body = a + " 王室氏族 " + b + " 绝。"; }
            else if (id == "favorite_dead") { r.cat = "unit"; r.body = "神之所爱 " + a + " 亡故。"; }
            else if (id == "favorite_killed") { r.cat = "unit"; r.body = "神之所爱 " + a + " 遇害。"; }
            else if (id.StartsWith("disaster_", StringComparison.Ordinal))
            {
                r.cat = "disaster";
                r.body = "灾「" + LogLocale(id.Substring("disaster_".Length)) + "」降于世间" +
                         (string.IsNullOrEmpty(a) ? "。" : "，" + a + "。");
            }
            else
            {
                string extra = Join3(a, b, c).Replace("|", "，");
                r.body = "旧事「" + LogLocale(id) + "」" + (string.IsNullOrEmpty(extra) ? "。" : "，" + extra + "。");
            }
        }

        // ---------- 历史回载：把同一个世界所有 line_NN 的条目并进书页 ----------
        // 以前 Entries 只装「本次会话写下的」，重启后旧线条目在磁盘上、书页里看不见，
        // 作者以为是历史丢了。这里一次读全（按年/月排序），新条目照常追加。

        // 性能：按文件 (长度, 最后写入 UTC 时间) 缓存解析后的历史条目；换线/重开不再把全部旧线 events.jsonl 重读重解析。
        // 每次返回独立 CloneEntry 副本（17 字段全拷，字符串不可变可共享），all 的元素与顺序与原版逐文件逐行追加完全一致。
        sealed class FileEntryCache
        {
            public long length = -1;
            public long writeTicks = -1;
            public List<Entry> items;
        }
        static readonly Dictionary<string, FileEntryCache> _historyFileCache = new Dictionary<string, FileEntryCache>(StringComparer.OrdinalIgnoreCase);

        static Entry CloneEntry(Entry e)
        {
            return new Entry
            {
                year = e.year, month = e.month, hasDate = e.hasDate,
                cat = e.cat, id = e.id, body = e.body, text = e.text,
                eid = e.eid, ename = e.ename, sp = e.sp, src = e.src, tpl = e.tpl,
                x = e.x, y = e.y, seq = e.seq, line = e.line
            };
        }

        static void LoadHistory()
        {
            long _lhT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { LoadHistoryInner(); }
            finally { WarnSlowBlock("LoadHistory", _lhT0); }
        }

        static void LoadHistoryInner()
        {
            try
            {
                Entries.Clear();
                if (string.IsNullOrEmpty(WorldDir) || !Directory.Exists(WorldDir)) return;

                string[] dirs = Directory.GetDirectories(WorldDir, "line_*");
                Array.Sort(dirs, StringComparer.Ordinal);

                long _lhAll0 = System.Diagnostics.Stopwatch.GetTimestamp();
                int _lhGcStart = System.GC.CollectionCount(0);
                List<string> filePaths = new List<string>(dirs.Length);
                List<int> fileLnos = new List<int>(dirs.Length);
                for (int d = 0; d < dirs.Length; d++)
                {
                    string f = Path.Combine(dirs[d], "events.jsonl");
                    if (!File.Exists(f)) continue;
                    filePaths.Add(f);
                    fileLnos.Add(LineNoFromDir(dirs[d]));
                }
                int fc = filePaths.Count;
                FileEntryCache[] results = new FileEntryCache[fc];
                string[] errs = new string[fc];
                long _parT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                System.Threading.Tasks.Parallel.For(0, fc,
                    new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 8 },
                    delegate (int fi)
                    {
                        string f = filePaths[fi];
                        int lno = fileLnos[fi];
                        try
                        {
                            FileEntryCache ce;
                            using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            {
                                long flen = fs.Length;
                                long wticks = File.GetLastWriteTimeUtc(f).Ticks;
                                lock (_historyFileCache)
                                {
                                    if (_historyFileCache.TryGetValue(f, out ce) && ce.items != null && ce.length == flen && ce.writeTicks == wticks)
                                    {
                                        results[fi] = ce;
                                        return;
                                    }
                                }
                                List<Entry> parsed = new List<Entry>();
                                using (StreamReader rd = new StreamReader(fs, Encoding.UTF8))
                                {
                                    string ln;
                                    while ((ln = rd.ReadLine()) != null)
                                    {
                                        Entry e = ParseEntry(ln);
                                        if (e != null) { e.line = lno; parsed.Add(e); }
                                    }
                                }
                                ce = new FileEntryCache();
                                ce.length = flen;
                                ce.writeTicks = wticks;
                                ce.items = parsed;
                                lock (_historyFileCache) { _historyFileCache[f] = ce; }
                                results[fi] = ce;
                            }
                        }
                        catch (Exception ex) { errs[fi] = ex.Message; }
                    });
                double _lhParMs = MsBetween(_parT0, System.Diagnostics.Stopwatch.GetTimestamp());

                List<Entry> all = new List<Entry>();
                for (int fi = 0; fi < fc; fi++)
                {
                    if (errs[fi] != null) { Debug.LogWarning("[ChronicleClaw] LoadHistory 读 " + filePaths[fi] + " 失败: " + errs[fi]); continue; }
                    FileEntryCache ce = results[fi];
                    if (ce == null || ce.items == null) continue;
                    List<Entry> items = ce.items;
                    for (int k = 0; k < items.Count; k++) all.Add(CloneEntry(items[k]));
                }

                long _sortT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                all.Sort(delegate (Entry a, Entry b)
                {
                    if (a.year != b.year) return a.year.CompareTo(b.year);
                    if (a.month != b.month) return a.month.CompareTo(b.month);
                    return 0;
                });

                // 去重：多条世界线里会留下「同一个世界重启/读档时又记了一遍」的完全相同的条目
                // （典型：宗教「Ifity」现于世间 在第 129 年晚夏月连记 6 次）。文件不改，只在并进书页时合并。
                double _lhSortMs = MsBetween(_sortT0, System.Diagnostics.Stopwatch.GetTimestamp());
                long _dedT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                List<Entry> uniq = new List<Entry>(all.Count);
                HashSet<string> seen = new HashSet<string>();
                int dup = 0;
                StringBuilder keySb = new StringBuilder(256);
                for (int i = 0; i < all.Count; i++)
                {
                    Entry e = all[i];
                    keySb.Length = 0;
                    keySb.Append(e.year).Append('\u0001').Append(e.month).Append('\u0001').Append(e.id).Append('\u0001').Append(e.text);
                    string k = keySb.ToString();
                    if (!seen.Add(k)) { dup++; continue; }
                    uniq.Add(e);
                }

                // 语义去重：同一实体「立国 / 建城 / 现于世间」在世界史上只会发生一次。
                // 旧版读档时把载入世界里既有的国/城/群体误当成「新出现」又记了一遍（同 eid 的第二、三…条 *_new），
                // 这些假条目只在显示时隐去（events.jsonl 原始文件不动）。
                HashSet<string> appeared = new HashSet<string>();
                List<Entry> uniq2 = new List<Entry>(uniq.Count);
                int dup2 = 0;
                for (int i = 0; i < uniq.Count; i++)
                {
                    Entry e = uniq[i];
                    bool isNew = e.id == "kingdom_new" || e.id == "city_new" ||
                                 e.id == "clan_new" || e.id == "religion_new" ||
                                 e.id == "culture_new" || e.id == "language_new";
                    if (isNew && !string.IsNullOrEmpty(e.eid) && !appeared.Add(e.id + "|" + e.eid)) { dup2++; continue; }
                    uniq2.Add(e);
                }
                uniq = uniq2;

                int skip = Math.Max(0, uniq.Count - 3000);
                for (int i = skip; i < uniq.Count; i++) Entries.Add(uniq[i]);
                double _lhDedupMs = MsBetween(_dedT0, System.Diagnostics.Stopwatch.GetTimestamp());
                Recorded = uniq.Count;
                long _lg0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Debug.Log("[ChronicleClaw] LoadHistory · " + uniq.Count + " 条 · 来自 " + dirs.Length + " 条线 · 合并重复 " + dup + " 条 + 重影 " + dup2 + " 条");
                double _lhLogMs = MsBetween(_lg0, System.Diagnostics.Stopwatch.GetTimestamp());
                Debug.Log("[ChronicleClaw] LoadHistory分段(ms) parReadParse=" + _lhParMs.ToString("0.0") +
                          " log=" + _lhLogMs.ToString("0.0") +
                          " sort=" + _lhSortMs.ToString("0.0") + " dedup=" + _lhDedupMs.ToString("0.0") +
                          " allLines=" + all.Count + " gc0=+" + (System.GC.CollectionCount(0) - _lhGcStart) +
                          " total=" + MsBetween(_lhAll0, System.Diagnostics.Stopwatch.GetTimestamp()).ToString("0.0"));
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] LoadHistory: " + e.Message); }
        }

        /// <summary>从 line_NN 目录名取线号（取不到返回 0）。</summary>
        static int LineNoFromDir(string dir)
        {
            try
            {
                string n = Path.GetFileName(dir.TrimEnd('\\', '/'));
                int us = n.LastIndexOf('_');
                int v;
                if (us >= 0 && int.TryParse(n.Substring(us + 1), out v)) return v;
            }
            catch { }
            return 0;
        }

        [ThreadStatic] static StringBuilder _peTextSb;
        static readonly StringBuilder _subSigSb = new StringBuilder(512);
        [ThreadStatic] static StringBuilder _jsSb;
        [ThreadStatic] static StringBuilder _pvSb;
        [ThreadStatic] static List<string> _pvToks;
        [ThreadStatic] static List<string> _pvVals;

        /// <summary>解析 events.jsonl 的一行：{"seq","year","month","cat","id","text"}。</summary>
        static Entry ParseEntry(string ln)
        {
            try
            {
                if (ln == null) return null;
                int iy = ln.IndexOf("\"year\":", StringComparison.Ordinal);
                int im = ln.IndexOf("\"month\":", StringComparison.Ordinal);
                int it = ln.IndexOf("\"text\":\"", StringComparison.Ordinal);
                int ic = ln.IndexOf("\"cat\":\"", StringComparison.Ordinal);
                int ii = ln.IndexOf("\"id\":\"", StringComparison.Ordinal);
                if (iy < 0 || it < 0) return null;

                int y = ReadInt(ln, iy + 7);
                int m = im < 0 ? -1 : ReadInt(ln, im + 8);

                string cat = "";
                if (ic >= 0)
                {
                    int cs = ic + 7, ce = ln.IndexOf('"', cs);
                    if (ce > cs) cat = ln.Substring(cs, ce - cs);
                }

                int ts = it + 8;
                StringBuilder sb = _peTextSb ?? (_peTextSb = new StringBuilder(512));
                sb.Length = 0;
                for (int i = ts; i < ln.Length; i++)
                {
                    char c = ln[i];
                    if (c == '\\' && i + 1 < ln.Length)
                    {
                        char n = ln[++i];
                        if (n == 'n') sb.Append('\n');
                        else if (n == 't') sb.Append('\t');
                        else if (n == 'r') sb.Append('\r');
                        else if (n == 'u' && i + 4 < ln.Length)
                        {
                            int code;
                            if (int.TryParse(ln.Substring(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out code))
                            { sb.Append((char)code); i += 4; }
                            else sb.Append(n);
                        }
                        else sb.Append(n);
                        continue;
                    }
                    if (c == '"') break;
                    sb.Append(c);
                }

                Entry e = new Entry();
                e.year = y;
                e.month = m;
                e.hasDate = false;      // text 里已含日期前缀，EntryLine 直接显示 body 即可
                e.cat = cat;
                e.id = ii >= 0 && ii < it ? JsonString(ln, "\"id\":", it) : "";
                e.text = sb.ToString();
                e.body = e.text;

                // 结构化字段：新条目有，旧条目没有。读不到就留空，正文照常。
                int headEnd = it > 0 ? it : ln.Length;
                e.eid = PairValues(ln, "\"eid\":", headEnd);
                e.ename = PairValues(ln, "\"name\":", headEnd);
                e.sp = PairValues(ln, "\"sp\":", headEnd);
                e.src = JsonString(ln, "\"src\":", headEnd);
                e.tpl = JsonString(ln, "\"tpl\":", headEnd);
                int ix = ln.IndexOf("\"x\":", StringComparison.Ordinal);
                int iy2 = ln.IndexOf("\"y\":", StringComparison.Ordinal);
                if (ix >= 0 && ix < headEnd) e.x = ReadInt(ln, ix + 4);
                if (iy2 >= 0 && iy2 < headEnd) e.y = ReadInt(ln, iy2 + 4);
                int isq = ln.IndexOf("\"seq\":", StringComparison.Ordinal);
                if (isq >= 0 && isq < headEnd) e.seq = ReadInt(ln, isq + 6);
                return e;
            }
            catch { return null; }
        }

        /// <summary>从 jsonl 行里取一个字符串值（只在 text 字段之前找，避免正文里出现同名键）。</summary>
        static string JsonString(string s, string key, int end)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0 || i + key.Length >= end) return "";
            int p = i + key.Length;
            while (p < end && s[p] != '"') p++;
            if (p >= end) return "";
            p++;
            StringBuilder sb = _jsSb ?? (_jsSb = new StringBuilder(256));
            sb.Length = 0;
            for (; p < end; p++)
            {
                char c = s[p];
                if (c == '\\' && p + 1 < end)
                {
                    char n = s[++p];
                    if (n == 'u' && p + 4 < end)
                    {
                        int code;
                        if (int.TryParse(s.Substring(p + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out code))
                        { sb.Append((char)code); p += 4; continue; }
                    }
                    sb.Append(n); continue;
                }
                if (c == '"') break;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>eid/name/sp 在 json 里是对象或数组，回载时压成 "a|b" 供界面用。</summary>
        static string PairValues(string s, string key, int end)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0 || i + key.Length >= end) return "";
            int p = i + key.Length;
            while (p < end && s[p] != '{' && s[p] != '[') p++;
            if (p >= end) return "";
            bool isObj = s[p] == '{';
            char close = isObj ? '}' : ']';
            List<string> toks = _pvToks ?? (_pvToks = new List<string>(8)); toks.Clear();
            StringBuilder sb = _pvSb ?? (_pvSb = new StringBuilder(256)); sb.Length = 0;
            bool inStr = false, esc = false;
            for (p++; p < end; p++)
            {
                char c = s[p];
                if (esc) { sb.Append(c); esc = false; continue; }
                if (c == '\\' && inStr) { esc = true; continue; }
                if (c == '"')
                {
                    if (inStr) { toks.Add(sb.ToString()); sb.Length = 0; inStr = false; }
                    else inStr = true;
                    continue;
                }
                if (!inStr && c == close) break;
                if (inStr) sb.Append(c);
            }
            List<string> vals = _pvVals ?? (_pvVals = new List<string>(8)); vals.Clear();
            // 对象形如 {"a":"K:1","b":"K:2"}：奇数下标才是值；数组全是值。
            for (int k = 0; k < toks.Count; k++)
                if (!isObj || (k & 1) == 1) vals.Add(toks[k]);
            sb.Length = 0;   // toks 已存独立字符串，复用 sb 直接拼出与 string.Join("|", ...) 完全一致的结果
            for (int k = 0; k < vals.Count; k++) { if (k > 0) sb.Append('|'); sb.Append(vals[k]); }
            return sb.ToString();
        }

        static int ReadInt(string s, int from)
        {
            int v = 0, sign = 1;
            int i = from;
            while (i < s.Length && s[i] == ' ') i++;
            if (i < s.Length && (s[i] == '-' || s[i] == '+')) { if (s[i] == '-') sign = -1; i++; }
            bool any = false;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') { v = v * 10 + (s[i] - '0'); i++; any = true; }
            return any ? v * sign : -1;
        }

        // ---------- 分卷（纪元优先，短纪元并卷，长纪元每 250 年拆卷） ----------

        static StreamWriter _chap;
        static string _chapKey = "";
        static int _chapYear = -1;
        static string _eraVolumeId = "";
        static int _eraVolumeStart = -1;
        static string _eraVolumeName = "";
        static string _chapPathLineDir = "";
        static readonly Dictionary<string, string> _chapPathByKey = new Dictionary<string, string>();
        static readonly Dictionary<string, string> _chapKeyByPath = new Dictionary<string, string>();

        static string EraDisplayName(string eraId)
        {
            string n = GameBridge.EraName();
            if (string.IsNullOrEmpty(n)) n = eraId;
            return n;
        }

        /// <summary>纪元换了要不要另起一卷：短于阈值并入当前卷（沿用当前卷的纪元标题与起始年），够长才另起。</summary>
        static void NoteEra(int year, string era)
        {
            if (string.IsNullOrEmpty(era)) return;
            if (_eraVolumeId == era && _eraVolumeStart >= 0) return;
            if (_eraVolumeId.Length > 0 && _eraVolumeStart >= 0 &&
                year - _eraVolumeStart < Math.Max(0, CfgInt("era_merge")))
            {
                // 并入当前卷：_eraVolumeId/_eraVolumeStart/_eraVolumeName 全部不动，
                // ChapterKey/ChapterTitle 因此与已打开的卷完全一致，不会另起无起始年的 era:<id> 新文件。
                if (string.IsNullOrEmpty(_eraVolumeName)) _eraVolumeName = EraDisplayName(_eraVolumeId);
                return;
            }
            _eraVolumeId = era;
            _eraVolumeStart = year;
            _eraVolumeName = EraDisplayName(era);
        }

        /// <summary>自检用：验证短纪元并卷时 key/title 与当前卷同源、长纪元另起卷。只改内存静态字段并在 finally 还原，绝不写文件。</summary>
        internal static bool DebugChapterCheck(out string msg)
        {
            string sId = _eraVolumeId, sName = _eraVolumeName;
            int sStart = _eraVolumeStart;
            try
            {
                int merge = CfgInt("era_merge");
                _eraVolumeId = "selftest_a"; _eraVolumeStart = 100; _eraVolumeName = "SelftestVolA";
                if (merge <= 1)
                {
                    // 配置关闭了合并：任意新纪元都应直接另起卷
                    NoteEra(105, "selftest_b");
                    bool ok0 = _eraVolumeId == "selftest_b" && ChapterKey(105).StartsWith("era:selftest_b:");
                    msg = ok0 ? "era_merge<=1 direct split OK" : ("unexpected key " + ChapterKey(105));
                    return ok0;
                }
                NoteEra(100 + Math.Max(1, merge - 1), "selftest_short_b");
                string k1 = ChapterKey(100 + Math.Max(1, merge - 1));
                string t1 = ChapterTitle(100 + Math.Max(1, merge - 1));
                bool mergedOk = _eraVolumeId == "selftest_a" && k1 == "era:selftest_a:100" && t1.Contains("SelftestVolA") && t1.Contains("100");
                if (!mergedOk) { msg = "merge mismatch key=" + k1 + " title=" + t1; return false; }

                NoteEra(100 + merge + 5, "selftest_long_c");
                string k2 = ChapterKey(100 + merge + 5);
                bool splitOk = _eraVolumeId == "selftest_long_c" && k2.StartsWith("era:selftest_long_c:");
                if (!splitOk) { msg = "split mismatch key=" + k2; return false; }

                // 固定百年模式下 Century key 仍正常
                msg = "merge key/title consistent (" + k1 + "); split OK (" + k2 + ")";
                return true;
            }
            catch (Exception ex) { msg = ex.GetType().Name + ": " + ex.Message; return false; }
            finally
            {
                _eraVolumeId = sId; _eraVolumeStart = sStart; _eraVolumeName = sName;
            }
        }

        static int ChapterSegStart(int year, int vstart)
        {
            int span = year - vstart;
            int splitAt = Math.Max(100, CfgInt("era_split"));
            if (span > splitAt)
            {
                int step = Math.Max(1, splitAt / 2);
                return vstart + (span / step) * step;
            }
            return vstart;
        }

        static string ChapterKey(int year)
        {
            string eraGame = CfgText("chapter_mode") == "固定百年" ? "" : GameBridge.EraId();
            string vid = !string.IsNullOrEmpty(_eraVolumeId) ? _eraVolumeId : eraGame;
            if (!string.IsNullOrEmpty(vid))
            {
                int vstart = _eraVolumeStart >= 0 ? _eraVolumeStart : Math.Max(0, year);
                int seg = ChapterSegStart(year, vstart);
                return "era:" + vid + ":" + seg;
            }
            int len = Math.Max(10, CfgInt("chapter_years"));
            int b = year <= 0 ? 0 : (year / len) * len;
            return "cent:" + b;
        }

        static string ChapterTitle(int year)
        {
            string eraGame = CfgText("chapter_mode") == "固定百年" ? "" : GameBridge.EraId();
            string vid = !string.IsNullOrEmpty(_eraVolumeId) ? _eraVolumeId : eraGame;
            if (!string.IsNullOrEmpty(vid))
            {
                string n = _eraVolumeName;
                if (string.IsNullOrEmpty(n)) n = EraDisplayName(vid);
                int vstart = _eraVolumeStart >= 0 ? _eraVolumeStart : Math.Max(0, year);
                int span = year - vstart;
                int splitAt = Math.Max(100, CfgInt("era_split"));
                if (span > splitAt)
                {
                    int step = Math.Max(1, splitAt / 2);
                    int b = ChapterSegStart(year, vstart);
                    return n + " · 第 " + b.ToString("N0") + "–" + (b + step - 1).ToString("N0") + " 年";
                }
                if (vstart >= 0 && span > 0) return n + " · 自第 " + vstart.ToString("N0") + " 年起";
                return n;
            }
            int len = Math.Max(10, CfgInt("chapter_years"));
            int c = year <= 0 ? 0 : (year / len) * len;
            return "第 " + c.ToString("N0") + "–" + (c + len - 1).ToString("N0") + " 年";
        }

        static void EnsureChapter(int year)
        {
            string key = ChapterKey(year);
            if (key == _chapKey && _chap != null) return;

            CloseChapter();

            string title = ChapterTitle(year);
            string dir = Path.Combine(LineDir, "卷");
            Directory.CreateDirectory(dir);
            string safe = Sanitize(title);
            if (_chapPathLineDir != LineDir)
            {
                _chapPathLineDir = LineDir;
                _chapPathByKey.Clear();
                _chapKeyByPath.Clear();
            }
            string path;
            if (!_chapPathByKey.TryGetValue(key, out path))
            {
                path = Path.Combine(dir, safe + ".md");
                string ownerKey;
                if (_chapKeyByPath.TryGetValue(path, out ownerKey) && ownerKey != key)
                {
                    // 另一卷 key 已占用同名文件：加 key 后缀区分，绝不把两卷写进同一个 md
                    path = Path.Combine(dir, safe + "_" + Sanitize(key) + ".md");
                }
                _chapPathByKey[key] = path;
                _chapKeyByPath[path] = key;
            }
            bool isNew = !File.Exists(path);

            _chap = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read),
                                     new UTF8Encoding(false));
            _chap.AutoFlush = false;
            _chapKey = key;
            _chapYear = -1;

            if (isNew)
            {
                _chap.WriteLine("# " + title);
                _chap.WriteLine();
                _chap.WriteLine(year <= 0
                    ? "此世初开，无国，无城，无人识字。"
                    : "此卷所记，自第 " + year.ToString("N0") + " 年起。");
                _chap.WriteLine();
            }

            AddToIndex(title, year);
        }

        static void AddToIndex(string title, int year)
        {
            try
            {
                string p = Path.Combine(LineDir, "00_卷目.md");
                bool isNew = !File.Exists(p);
                StringBuilder sb = new StringBuilder();
                if (isNew)
                {
                    sb.AppendLine("# " + GameBridge.WorldName + " · 卷目");
                    sb.AppendLine();
                }
                sb.AppendLine("- " + title + "（起于第 " + Math.Max(0, year).ToString("N0") + " 年）");
                File.AppendAllText(p, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        static void CloseChapter()
        {
            if (_chap == null) return;
            try
            {
                if (CfgBool("signoff"))
                {
                    _chap.WriteLine();
                    _chap.WriteLine("此卷终。" + CfgText("signature") + "记。");
                }
                _chap.Flush();
                _chap.Dispose();
            }
            catch { }
            _chap = null;
            _chapKey = "";
            ResetFlavorCounters();
        }

        static void WriteMd(int year, string text)
        {
            try
            {
                EnsureChapter(year);
                if (year != _chapYear)
                {
                    _chapYear = year;
                    _chap.WriteLine();
                    _chap.WriteLine("## 第 " + (year < 0 ? "?" : year.ToString("N0")) + " 年");
                    _chap.WriteLine();
                }
                _chap.WriteLine(text);
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] WriteMd: " + e.Message); }
        }

        static long RepairTail(string path)
        {
            try
            {
                byte[] all = File.ReadAllBytes(path);
                if (all.Length == 0) return 0;
                int lastNl = Array.LastIndexOf(all, (byte)'\n');
                if (lastNl != all.Length - 1)
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Write))
                        fs.SetLength(lastNl < 0 ? 0 : lastNl + 1);
                    if (lastNl < 0) return 0;
                }
                string text = Encoding.UTF8.GetString(all, 0, lastNl + 1);
                string[] lines = text.Split('\n');
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string L = lines[i].Trim();
                    int p = L.IndexOf("\"seq\":", StringComparison.Ordinal);
                    if (p < 0) continue;
                    int e = L.IndexOfAny(new char[] { ',', '}' }, p + 6);
                    if (e < 0) continue;
                    long v;
                    if (long.TryParse(L.Substring(p + 6, e - p - 6).Trim(), out v)) return v;
                }
            }
            catch (Exception ex) { Debug.LogWarning("[ChronicleClaw] RepairTail: " + ex.Message); }
            return 0;
        }

        static float _settleUntil = -1f;

        /// <summary>同一世界线里换了一个存档（同名、年份连续）时：把各类「上一帧」状态全部清掉，以当前世界重做基线。
        /// 不这样做的话，新载入世界里的王国/城市/宗教/文化/氏族/联盟/计划/物种/神迹都会被当成「刚刚出现」再记一遍。</summary>
        static void RebaselineAfterReload()
        {
            ResetScanSlices();
            _king.Clear();
            _city.Clear();
            _wars.Clear();
            _warsInit = false;
            _allianceSig.Clear(); _kingAlliance.Clear(); _allianceNames.Clear(); _allianceInit = false;
            _plots.Clear(); _plotsInit = false;
            _species.Clear(); _speciesDeathPending.Clear();
            _favorites.Clear(); _possessed.Clear(); _followed.Clear(); _favPrimed = false; ClearSpecialActors();
            _edits.Clear(); _subBirth.Clear(); _subLast.Clear(); _subBornAt.Clear();
            _groupSig.Clear(); _groupTraitSig.Clear(); _groupBsVals.Clear(); _groupNewSince.Clear(); _groupFirstSeen.Clear();
            _pendingRenames.Clear();
            _knownUids.Clear(); _actorProbed.Clear(); _quoteAt.Clear();   // 新载入的世界的同 id 未必是同一人
            Baseline();
        }

        /// <summary>以当前状态为基线：既有世界不补写历史，避免一装 mod 就伪造过去。</summary>
        static void Baseline()
        {
            long _blT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { BaselineInner(); }
            finally { WarnSlowBlock("Baseline", _blT0); }
        }

        static void BaselineInner()
        {
            ResetScanSlices();
            _lastYear = GameBridge.Year;
            _lastMonth = GameBridge.Month;
            _lastEra = GameBridge.EraId();
            _eraVolumeId = _lastEra;
            _eraVolumeStart = GameBridge.Year;
            _eraVolumeName = string.IsNullOrEmpty(_lastEra) ? "" : EraDisplayName(_lastEra);
            ResetWorldLogState();                         // 新基线：图书/军队/世界提示重新静默对表
            Snapshot(_king, "kingdoms");
            Snapshot(_city, "cities");
            DiffLaws(true);
            DiffUnits();                                   // 空表即基线
            SeedNotableActors();                           // 当世国王/城主先入神鉴人物册
            _allianceSig.Clear(); _kingAlliance.Clear(); _allianceInit = false;   // 联盟/计划也重做基线
            _plots.Clear(); _plotsInit = false;
            for (int i = 0; i < DisasterKeys.Length; i++)
                _deathBase[DisasterKeys[i][0]] = GameBridge.StatAuto(DisasterKeys[i][0]);
            _base.Clear();
            for (int i = 0; i < Counters.Length; i++) _base[Counters[i]] = GameBridge.StatInt(Counters[i]);

            if (Seq == 0)
                Emit("system", "chronicle_start", "自第 " + _lastYear.ToString("N0") + " 年起，史钳于此世执笔。", false);
        }

        // ---------- 换世界 ----------

        static void Restart()
        {
            ResetScanSlices();
            CloseWriters();

            _king.Clear();
            _city.Clear();
            _base.Clear();
            _drops.Clear();
            _dropSeen.Clear();
            _dropName.Clear();
            _dropObjs.Clear();
            _favorites.Clear();
            _possessed.Clear();
            _followed.Clear();
            _favPrimed = false;
            ClearSpecialActors();
            _species.Clear();
            _speciesSeen.Clear();
            _speciesDeathPending.Clear();
            _speciesSeenLoaded = false;
            _notable.Clear();
            _notable.Add("crabzilla");
            _notableLoaded = false;
            _quoteAt.Clear();
            _actorProbed.Clear();
            _seedTryAt = -999f;
            _editorSeen.Clear();
            _editorScanAt = -999f;
            _wars.Clear();
            _warsInit = false;
            _allianceSig.Clear();
            _kingAlliance.Clear();
            _allianceNames.Clear();
            _allianceInit = false;
            _plots.Clear();
            _plotsInit = false;
            _plotAssetLoaded = false;
            _plotAssetName.Clear();
            _plotAssetNeed.Clear();
            _edits.Clear();
            _subBirth.Clear();
            _subLast.Clear();
            _subBornAt.Clear();
            _groupSig.Clear();
            _groupTraitSig.Clear();
            _groupBsVals.Clear();
            _groupNewSince.Clear();
            _groupFirstSeen.Clear();
            _groupDumpAt.Clear();
            _groupDumpN.Clear();
            _unmarkedLog.Clear();
            _subRound.Clear();
            _lastPowerId = _lastPowerName = "";
            _lastPowerX = _lastPowerY = -1;
            _lastPowerAt = -999f;
            _kingdomFounded.Clear();
            _cityFounded.Clear();
            _kingSince.Clear();
            _knownUids.Clear();          // 漏清会让新世界的同 id 王国继承旧世界的即位年（显示「在位 500 年」）
            Registry.Reset("");
            _yearDetails.Clear();
            _pendingRenames.Clear();
            ResetWorldLogState();
            Entries.Clear();
            Recent.Clear();
            KingdomRows.Clear();
            CityRows.Clear();
            DeadNames.Clear();
            _lastYear = -1;
            _lastMonth = -1;
            _chapYear = -1;
            _lastSnapshotYear = -1;
            _millennium = -1;
            _eraVolumeId = "";
            _eraVolumeStart = -1;
            _eraVolumeName = "";
            _chapPathByKey.Clear();
            _chapKeyByPath.Clear();
            Seq = 0;
            WorldDir = "";
            LineDir = "";
            _curWorld = "";
            _curDna = "";

            SelfTest.Reset();
            ClearFlushNote();
            PowerHook.Reset();
            Init();
        }

        internal static void ResetSelfTest() { SelfTest.Reset(); }

        // ---------- 世界法则 ----------

        static bool BoolOf(object v, bool fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToBoolean(v); } catch { return fallback; }
        }

        static void DiffLaws(bool baselineOnly)
        {
            IList list = GameBridge.GetLawList();
            if (list == null) { _lawError = "法则集合取不到"; return; }
            _lawError = "";

            Dictionary<string, bool> now = new Dictionary<string, bool>();
            Dictionary<string, string> names = new Dictionary<string, string>();

            for (int i = 0; i < list.Count; i++)
            {
                object a = list[i];
                if (a == null) continue;
                string id = GameBridge.AssetId(a);            // 法则的 id 在 name 字段里
                if (string.IsNullOrEmpty(id)) continue;
                now[id] = GameBridge.Str(a, "boolVal", "False") == "True";
                names[id] = LawName(a, id);
            }

            if (baselineOnly || _laws.Count == 0)
            {
                _laws = now;
                return;
            }

            foreach (KeyValuePair<string, bool> kv in now)
            {
                bool was;
                if (!_laws.TryGetValue(kv.Key, out was) || was == kv.Value) continue;
                string n;
                if (!names.TryGetValue(kv.Key, out n) || string.IsNullOrEmpty(n)) n = kv.Key;
                Emit("law", "law_changed", "法则更替：" + n + (kv.Value ? " 已开。" : " 已闭。"), true);
            }

            _laws = now;
        }

        static string LawName(object asset, string id)
        {
            // 法则本地化键是 <完整 id>_title，例如
            // world_law_diplomacy_title = 外交 - 随机事件；world_law_bark_bites_back_title = 荆棘反击。
            // 之前拼成 world_law_<完整 id>，所以整本史书里只剩下 id。
            string s = GameBridge.LocText(id + "_title");
            if (string.IsNullOrEmpty(s)) s = GameBridge.LocText("world_law_" + id + "_title");
            if (string.IsNullOrEmpty(s)) s = GameBridge.LocText(id);
            if (string.IsNullOrEmpty(s)) s = GameBridge.AssetName(asset);
            if (string.IsNullOrEmpty(s) || s == id) return id;
            return s;
        }

        // ---------- 单位（按物种聚合，蟹斯拉这类没有单位名，名字在物种资产上） ----------

        static readonly HashSet<string> CivRaces = new HashSet<string> { "human", "elf", "orc", "dwarf" };
        static Dictionary<string, int> _species = new Dictionary<string, int>();
        static Dictionary<string, string> _speciesName = new Dictionary<string, string>();
        static string _unitError = "";

        // 2026-12-19 降噪：
        // ① 玩家反复投放螃蟹这类物种时，「现身」只在每条世界线记第一次（不再每次绝迹后重现都写一句）；
        // ② 物种死亡不再每一轮差分掉几只就写一句，攒到年底合写一句「X 死 N 只。」（绝迹时才当场落条）。
        static readonly HashSet<string> _speciesSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int> _speciesDeathPending = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static bool _speciesSeenLoaded;
        static string SpeciesSeenPath { get { return Path.Combine(LineDir, "species_seen.txt"); } }

        static void LoadSpeciesSeen()
        {
            _speciesSeen.Clear();
            _speciesDeathPending.Clear();
            _speciesSeenLoaded = true;
            try
            {
                if (!string.IsNullOrEmpty(LineDir) && File.Exists(SpeciesSeenPath))
                    foreach (string ln in File.ReadAllLines(SpeciesSeenPath, Encoding.UTF8))
                    {
                        string s = ln.Trim();
                        if (s.Length > 0) _speciesSeen.Add(s);
                    }
            }
            catch { }
        }

        static void SaveSpeciesSeen()
        {
            try
            {
                if (string.IsNullOrEmpty(LineDir)) return;
                List<string> ids = new List<string>(_speciesSeen);
                File.WriteAllLines(SpeciesSeenPath, ids.ToArray(), Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>年底把这一年攒下的物种死亡合写一句（每年每物种至多一条）。</summary>
        static void FlushSpeciesDeaths()
        {
            if (_speciesDeathPending.Count == 0) return;
            foreach (KeyValuePair<string, int> kv in _speciesDeathPending)
            {
                if (kv.Value <= 0) continue;
                string n;
                if (!_speciesName.TryGetValue(kv.Key, out n)) n = kv.Key;
                Emit("unit", "species_death", DeathText(kv.Key, n, kv.Value), true);
            }
            _speciesDeathPending.Clear();
        }

        static string SpeciesName(object asset, string id)
        {
            if (asset == null) return id;
            object v = GameBridge.Call(asset, "getLocalizedName");
            if (v != null && !string.IsNullOrEmpty(v.ToString())) return v.ToString();
            v = GameBridge.Call(asset, "getTranslatedName");
            if (v != null && !string.IsNullOrEmpty(v.ToString())) return v.ToString();
            v = GameBridge.Call(asset, "getLocaleID");
            if (v != null)
            {
                string s = GameBridge.LocText(v.ToString());
                if (!string.IsNullOrEmpty(s)) return s;
            }
            return id;
        }

        static void DiffUnits()
        {
            // 真实列表在 ActorManager.units_only_alive（不是 list）
            IList list = GameBridge.GetUnitList();
            if (list == null) list = GameBridge.GetList("units_only_wild", "Actor");
            if (list == null) { _unitError = "单位列表取不到"; return; }
            _unitError = "";

            Dictionary<string, int> now = new Dictionary<string, int>();
            int guard = 0;
            int unitCap = Math.Max(100, CfgInt("unit_cap"));
            for (int i = 0; i < list.Count && guard < unitCap; i++, guard++)
            {
                object u = list[i];
                if (u == null) continue;
                object asset = GameBridge.Get(u, "asset");
                if (asset == null) continue;
                string id = GameBridge.Str(asset, "id", "");
                if (string.IsNullOrEmpty(id) || CivRaces.Contains(id)) continue;

                int c;
                now.TryGetValue(id, out c);
                now[id] = c + 1;
                if (!_speciesName.ContainsKey(id)) _speciesName[id] = SpeciesName(asset, id);
            }

            if (_species.Count == 0)
            {
                if (!_speciesSeenLoaded) LoadSpeciesSeen();
                if (!_notableLoaded) LoadNotable();
                // 基线：开局就在场上的投放物种算「已见」，免得它绝迹后重生再补一句「现身」
                bool added = false;
                foreach (string k in now.Keys)
                    if (_notable.Contains(k) && !_speciesSeen.Contains(k)) { _speciesSeen.Add(k); added = true; }
                if (added) SaveSpeciesSeen();
                _species = now;
                return;
            }
            if (!_speciesSeenLoaded) LoadSpeciesSeen();

            foreach (KeyValuePair<string, int> kv in now)
            {
                if (_species.ContainsKey(kv.Key)) continue;
                if (!_notable.Contains(kv.Key)) continue;     // 只有玩家投放过的物种才记「现身」
                // 每条世界线只记一次「现身」（反复投放螃蟹不再每次都写）
                if (_speciesSeen.Contains(kv.Key)) continue;
                string n;
                if (!_speciesName.TryGetValue(kv.Key, out n)) n = kv.Key;
                _speciesSeen.Add(kv.Key);
                SaveSpeciesSeen();
                Emit("unit", "species_first", n + " 现身于此世。", true);
            }
            foreach (KeyValuePair<string, int> kv in _species)
            {
                if (now.ContainsKey(kv.Key))
                {
                    // 还在，但数量减少（投放过的物种才记）——先攒着，年底合写一句，避免螃蟹这类
                    // 朝生暮死的物种每 1.5 秒刷一行「螃蟹 死 N 只。」
                    int after;
                    if (!_notable.Contains(kv.Key)) continue;
                    if (!now.TryGetValue(kv.Key, out after) || after >= kv.Value) continue;
                    // 蟹斯拉由 DeathHook 按个体死亡事件记录，避免计数轮询与事件各记一条。
                    if (DeathHook.IsActive && _specialDeathSpecies.Contains(kv.Key)) continue;
                    int pend;
                    _speciesDeathPending.TryGetValue(kv.Key, out pend);
                    _speciesDeathPending[kv.Key] = pend + (kv.Value - after);
                }
                else
                {
                    string n3;
                    if (!_speciesName.TryGetValue(kv.Key, out n3)) n3 = kv.Key;
                    bool notable = _notable.Contains(kv.Key);
                    // 野怪会自动重生，「绝迹」是常态噪音，不入史（作者反馈）；
                    // 只有玩家投放过的物种才记死亡。
                    // 蟹斯拉由 DeathHook 按个体死亡事件记录，避免计数轮询与事件各记一条。
                    if (notable && !(DeathHook.IsActive && _specialDeathSpecies.Contains(kv.Key)))
                    {
                        int pend;
                        _speciesDeathPending.TryGetValue(kv.Key, out pend);
                        _speciesDeathPending.Remove(kv.Key);
                        Emit("unit", "species_death", DeathText(kv.Key, n3, pend + kv.Value), true);
                    }
                    else if (notable)
                    {
                        // 蟹斯拉由钩子逐只记，之前攒的轮询计数丢掉，免得重复
                        _speciesDeathPending.Remove(kv.Key);
                    }
                }
            }

            _species = now;
        }

        // 物种死亡文案。蟹斯拉（crabzilla）特殊：玩家操控、通常仅一只，
        // 死亡时自爆产生核爆效果，故单只死亡用专门的史书句子；多只仍按「死 N 只」记。
        // 想改措辞只动这一个方法。
        static string DeathText(string id, string name, int died)
        {
            if (!string.IsNullOrEmpty(id) && id.Equals("crabzilla", StringComparison.OrdinalIgnoreCase) && died == 1)
                return name + " 陨落，其亡也如核爆，天地为之震。";
            return name + " 死 " + died.ToString("N0") + " 只。";
        }

        static void TrackSpecialActor(object u)
        {
            try
            {
                if (u == null) return;
                object asset = GameBridge.Get(u, "asset");
                string sid = asset == null ? "" : GameBridge.AssetId(asset);
                if (string.IsNullOrEmpty(sid) || !_specialDeathSpecies.Contains(sid)) return;

                long aid = ActorKey(u);
                if (_deathEmitted.Contains(aid)) return;
                _specialAlive.Add(aid);
                _specialSpecies[aid] = sid;
                string nm = SpeciesName(asset, sid);
                if (!string.IsNullOrEmpty(nm)) _specialNames[aid] = nm;
                else if (!_specialNames.ContainsKey(aid)) _specialNames[aid] = "蟹斯拉";
            }
            catch { }
        }

        /// <summary>Harmony 死亡补丁入口：蟹斯拉可能在两次轮询之间生成并死亡，只能靠事件捕获。
        /// 同时给已上史的人物记下真实卒年/死因/享年（人物志实时更新）。</summary>
        internal static void NotifyActorDeathFromHook(object u, object[] args)
        {
            try
            {
                if (u == null) return;

                RecordKnownActorDeath(u, args);

                object asset = GameBridge.Get(u, "asset");
                string sid = asset == null ? "" : GameBridge.AssetId(asset);
                if (string.IsNullOrEmpty(sid) || !_specialDeathSpecies.Contains(sid)) return;

                bool canWrite = _jsonl != null && CatEnabled("unit");
                Debug.Log("[ChronicleClaw] 收到蟹斯拉死亡事件 · aid=" + ActorKey(u) +
                          " · 记录通道=" + (canWrite ? "开" : "未就绪/已关"));
                if (!canWrite) return;

                long aid = ActorKey(u);
                if (!_deathEmitted.Add(aid)) return;

                string nm = SpeciesName(asset, sid);
                if (string.IsNullOrEmpty(nm)) nm = "蟹斯拉";
                _specialSpecies.Remove(aid);
                _specialNames.Remove(aid);
                _specialAlive.Remove(aid);

                EmitObj("unit", "species_death", DeathText(sid, nm, 1), true,
                        "U:" + aid, nm, u, "species_death");
                Flush();   // 死亡是瞬间事件，立刻落盘，避免游戏随后自爆清场/退出造成最后一条丢失。
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] 死亡钩子记录异常: " + e.Message);
            }
        }

        internal static void NotifyActorDeathFromHook(object u) { NotifyActorDeathFromHook(u, null); }

        static readonly Dictionary<string, string> CauseCnMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"age","寿终"},{"old_age","寿终"},{"hunger","饥馑"},{"starvation","饥馑"},{"eaten","被噬"},
            {"fire","火焚"},{"acid","酸蚀"},{"gravity","重压"},{"plague","瘟疫"},{"infection","疫病"},
            {"tumor","肿瘤"},{"divine","神罚"},{"weapon","兵刃"},{"sword","兵刃"},{"arrow","兵刃"},
            {"explosion","爆炸"},{"drowning","溺水"},{"water","水厄"},{"other","其他"}
        };

        static string DeathCauseCn(object[] args)
        {
            if (args == null) return "";
            for (int i = 0; i < args.Length; i++)
            {
                object a = args[i];
                if (a == null || a is bool || a is string) continue;
                Type t = a.GetType();
                if (!t.IsEnum) continue;
                if (t.Name.IndexOf("Attack", StringComparison.OrdinalIgnoreCase) < 0 &&
                    t.Name.IndexOf("Damage", StringComparison.OrdinalIgnoreCase) < 0 &&
                    t.Name.IndexOf("Death", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string raw = a.ToString();
                string cn;
                if (CauseCnMap.TryGetValue(raw, out cn)) return cn;
                return raw;
            }
            return "";
        }

        /// <summary>已上史的人物死了：把卒年/享年/死因写进活档案（人物志「结局」那几行就是从这里读的）。</summary>
        static void RecordKnownActorDeath(object u, object[] args)
        {
            long aid = ActorKey(u);
            string uid = aid.ToString();
            string nm = ActorRealName(u);
            Registry.Row row = Registry.Find("U:" + uid);
            bool known = row != null || _knownUids.Contains(uid);
            if (!known) return;
            if (string.IsNullOrEmpty(nm)) nm = row == null ? "" : row.name;
            if (string.IsNullOrEmpty(nm)) return;

            if (row == null)
            {
                object d0 = GameBridge.Get(u, "data");
                int kills = -1, lvl = -1;
                if (d0 != null) { kills = GameBridge.Int(d0, "kills", -1); lvl = GameBridge.Int(d0, "level", -1); }
                int px0, py0; PosOf(u, out px0, out py0);
                Registry.TouchActor(uid, nm, ActorRoleOf(u, d0), kills, lvl, px0, py0);
                row = Registry.Find("U:" + uid);
            }
            if (row != null && row.state == Registry.StateDead) return;

            string age = SafeCallInt(u, "getAge");
            if (age.Length == 0) age = SafeCallInt(u, "get_age");
            if (age.Length > 0) Registry.SetAttr("U:" + uid, "deathage", age);
            string cause = DeathCauseCn(args);
            if (cause.Length > 0) Registry.SetAttr("U:" + uid, "cause", cause);
            Registry.MarkGone("U:" + uid, GameBridge.Year, true);
            Debug.Log("[ChronicleClaw] 人物卒 · " + nm + " · U:" + uid + " · 第 " + GameBridge.Year + " 年" +
                      (cause.Length > 0 ? " · " + cause : "") + (age.Length > 0 ? " · 年 " + age : ""));
        }

        static void FinishSpecialActors()
        {
            if (_specialSpecies.Count == 0) { _specialAlive.Clear(); return; }
            List<long> dead = null;
            foreach (long aid in _specialSpecies.Keys)
                if (!_specialAlive.Contains(aid)) (dead ?? (dead = new List<long>())).Add(aid);
            _specialAlive.Clear();
            if (dead == null) return;

            for (int i = 0; i < dead.Count; i++)
            {
                long aid = dead[i];
                if (_deathEmitted.Contains(aid))
                {
                    _specialSpecies.Remove(aid);
                    _specialNames.Remove(aid);
                    continue;
                }

                string sid = _specialSpecies.TryGetValue(aid, out string s) ? s : "crabzilla";
                string nm = _specialNames.TryGetValue(aid, out string n) && !string.IsNullOrEmpty(n) ? n : "蟹斯拉";
                _specialSpecies.Remove(aid);
                _specialNames.Remove(aid);
                _deathEmitted.Add(aid);
                EmitObj("unit", "species_death", DeathText(sid, nm, 1), true,
                        "U:" + aid, nm, null, "species_death");
            }
        }

        static void ClearSpecialActors()
        {
            _specialSpecies.Clear();
            _specialNames.Clear();
            _specialAlive.Clear();
            _deathEmitted.Clear();
        }

        // ---------- 玩家最爱 / 附身操控 / 镜头跟随 ----------
        // Actor.isFavorite()、Actor._has_status_possessed、Actor.isCameraFollowingUnit()
        // 是三个现成的反射读口。只追单位身份（id/引用哈希），不做物种聚合。

        static Dictionary<long, string> _favorites = new Dictionary<long, string>();
        static Dictionary<long, string> _possessed = new Dictionary<long, string>();
        static Dictionary<long, string> _followed = new Dictionary<long, string>();
        static bool _favPrimed;   // 最爱/附身/跟随是否已立过开局基线（重启后不重报既存状态）

        static long ActorKey(object u)
        {
            object v = GameBridge.Get(u, "id");
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            return ((long)u.GetHashCode()) << 1;   // 取不到真 id 时用引用哈希兜底（会话内有效）
        }

        /// <summary>试验台/诊断用：取单位显示名。</summary>
        internal static string NameOfUnit(object u) { return ActorMetaName(u); }

        static string ActorMetaName(object u)
        {
            // 真名优先（Actor.getName()）：有名字的单位一律叫真名
            string real = ActorRealName(u);
            if (!string.IsNullOrEmpty(real)) return real;
            object md = GameBridge.Get(u, "metadata");
            if (md != null)
            {
                string n = GameBridge.Str(md, "name", "");
                if (!string.IsNullOrEmpty(n)) return n.Trim();
            }
            object asset = GameBridge.Get(u, "asset");
            if (asset != null)
            {
                string id = GameBridge.Str(asset, "id", "");
                if (!string.IsNullOrEmpty(id))
                {
                    string sn;
                    if (!_speciesName.TryGetValue(id, out sn) || string.IsNullOrEmpty(sn))
                        sn = SpeciesName(asset, id);
                    if (!string.IsNullOrEmpty(sn)) return sn;
                }
            }
            return "";
        }

        /// <summary>单位自己的真名（Actor.getName() / name 属性）。没有就是空串，与物种名兜底区分开。</summary>
        static string ActorRealName(object u)
        {
            try
            {
                object n = GameBridge.Call(u, "getName");
                string s = n as string;
                if (string.IsNullOrEmpty(s)) s = GameBridge.Get(u, "name") as string;
                if (!string.IsNullOrEmpty(s)) return s.Trim();
            }
            catch { }
            return "";
        }

        /// <summary>给无名的单位用游戏自带命名器（Actor.generateNewName()）赐名。
        /// 名字会写回游戏存档，之后所有通道都认这个名字。失败就返回空串（调用方退回物种名）。
        /// 赐名成功会写入史书：「神赐名 X 为「N」。」</summary>
        static string EnsureName(object u)
        {
            string n = ActorRealName(u);
            if (!string.IsNullOrEmpty(n)) return n;
            string species = ActorMetaName(u);   // 赐名前的兜底名 = 物种名
            if (string.IsNullOrEmpty(species)) species = "生灵";
            try
            {
                GameBridge.Call(u, "generateNewName");
                n = ActorRealName(u);
                if (!string.IsNullOrEmpty(n))
                {
                    Debug.Log("[ChronicleClaw] 赐名 " + n);
                    EmitUnit("unit", "name_given", "神赐名 " + species + " 为「" + n + "」。", u, "name_given");
                    return n;
                }
            }
            catch (Exception ex) { Debug.LogWarning("[ChronicleClaw] generateNewName 失败 " + ex.Message); }
            return "";
        }

        /// <summary>决策（心智开关）的本地化名，取不到就退 id。</summary>
        static string LocDecisionName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string s = GameBridge.LocText("decision_" + id);
            if (string.IsNullOrEmpty(s)) s = GameBridge.LocText(id);
            return s;
        }

        static void DiffFavorites()
        {
            IList list = GameBridge.GetUnitList();
            if (list == null) return;

            Dictionary<long, string> favNow = new Dictionary<long, string>();
            Dictionary<long, string> possNow = new Dictionary<long, string>();
            Dictionary<long, string> folNow = new Dictionary<long, string>();
            Dictionary<long, object> unitObjs = new Dictionary<long, object>();
            HashSet<long> alive = new HashSet<long>();

            int guard = 0;
            for (int i = 0; i < list.Count && guard < 8000; i++, guard++)
            {
                object u = list[i];
                if (u == null) continue;
                long key = ActorKey(u);

                // 先读三个布尔标记位；只有最爱/附身/跟随或曾被追踪的单位才取名字、进映射表。
                // （原实现给全部野怪先算一遍真名，800 只里 99% 最后都丢弃不用）
                bool favB = false, pvB = false, folB = false;
                try
                {
                    object fav0 = GameBridge.Call(u, "isFavorite");
                    object pv0 = GameBridge.Get(u, "_has_status_possessed");
                    favB = fav0 is bool && (bool)fav0;
                    pvB = pv0 is bool && (bool)pv0;
                    object fo = GameBridge.Call(u, "isCameraFollowingUnit");
                    folB = fo is bool && (bool)fo;
                }
                catch { }

                bool cared = favB || pvB;
                bool wasTracked = _favorites.ContainsKey(key) || _possessed.ContainsKey(key);
                // alive 只在遍历 _favorites / _possessed 时查询；unitObjs 只在 favNow/possNow/folNow/旧表中查
                if (wasTracked) alive.Add(key);
                if (!(cared || folB || wasTracked)) continue;
                unitObjs[key] = u;

                if (!cared && !folB) continue;

                string name = ActorMetaName(u);
                // 神垂青/降身的无名单位 → 赐名，让「神垂青 X」有真名可呼
                if (cared && string.IsNullOrEmpty(ActorRealName(u)))
                {
                    string gn = EnsureName(u);
                    if (!string.IsNullOrEmpty(gn)) name = gn;
                }
                if (string.IsNullOrEmpty(name)) name = "无名者";

                if (favB) favNow[key] = name;
                if (pvB) possNow[key] = name;
                if (folB) folNow[key] = name;
            }

            // 开局/换档后的第一轮只立基线：已经「神垂青/附身/跟随」的单位不重报一遍
            // （以前重启一次就多一条「神之目随 X 而行」/「神垂青 X」）
            if (!_favPrimed)
            {
                _favPrimed = true;
                _favorites = favNow; _possessed = possNow; _followed = folNow;
                return;
            }

            foreach (KeyValuePair<long, string> kv in favNow)
                if (!_favorites.ContainsKey(kv.Key))
                    EmitUnit("unit", "favorite_marked", "神垂青 " + kv.Value + "，标为最爱。",
                             unitObjs.ContainsKey(kv.Key) ? unitObjs[kv.Key] : null, "favorite_marked");
            foreach (KeyValuePair<long, string> kv in _favorites)
                if (!favNow.ContainsKey(kv.Key))
                    EmitUnit("unit", alive.Contains(kv.Key) ? "favorite_unmarked" : "favorite_death",
                         alive.Contains(kv.Key) ? "神移开目光，" + kv.Value + " 失最爱之名。"
                                                : "神之所爱 " + kv.Value + " 亡故。",
                         unitObjs.ContainsKey(kv.Key) ? unitObjs[kv.Key] : null, "favorite");
            _favorites = favNow;

            foreach (KeyValuePair<long, string> kv in possNow)
                if (!_possessed.ContainsKey(kv.Key))
                    EmitUnit("unit", "possess_start", "神降身于 " + kv.Value + "，亲驭之。",
                             unitObjs.ContainsKey(kv.Key) ? unitObjs[kv.Key] : null, "possess_start");
            foreach (KeyValuePair<long, string> kv in _possessed)
                if (!possNow.ContainsKey(kv.Key))
                    EmitUnit("unit", alive.Contains(kv.Key) ? "possess_end" : "possess_death",
                         alive.Contains(kv.Key) ? "神离 " + kv.Value + " 之身。"
                                                : "神亲驭之 " + kv.Value + " 亡故。",
                         unitObjs.ContainsKey(kv.Key) ? unitObjs[kv.Key] : null, "possess");
            _possessed = possNow;

            // 跟随只记开始，不记结束（结束/切换太频繁，记了就是流水账）
            foreach (KeyValuePair<long, string> kv in folNow)
                if (!_followed.ContainsKey(kv.Key))
                    EmitUnit("unit", "follow_start", "神之目随 " + kv.Value + " 而行。",
                             unitObjs.ContainsKey(kv.Key) ? unitObjs[kv.Key] : null, "follow_start");
            _followed = folNow;
        }

        // ---------- 神之编辑：特质/装备/主脑/氏族宗教文化语言/亚种血脉 ----------
        // 反射读口（实测）：Actor.getTraits()→HashSet<ActorTrait>（元素 AssetId/AssetName 直接出中文名）、
        // Actor.equipment→ActorEquipment.helmet..amulet（ActorEquipmentSlot._item）、
        // Actor.is_ai_frozen（编辑器的主脑开关）、Actor.clan/culture/family/language/religion（资产对象）、
        // Subspecies._actor_birth_traits._traits（亚种出生特质，基因编辑器的落点之一）。
        // 注意：自然突变与神之编辑无法区分（无 Harmony 钩子），统一以「神」的口吻落笔。

        class EditState
        {
            public string Traits = "";
            public string Equip = "";
            public string Mind = "";
            public string MindPending = "";  // 心志防抖：待确认的新签名
            public bool Rec;                 // 上一轮是否可记录（recordable）
            public bool CivState;            // 上一轮是否按文明/圣痕记录社会关系
            public bool Stigma;              // 本轮是否带圣痕（圣痕=游戏给「被神编辑过」的单位打的标）
            public string Rel = "", Cul = "", Lang = "", Clan = "", Fam = "";
        }

        static Dictionary<long, EditState> _edits = new Dictionary<long, EditState>();
        static Dictionary<long, string> _subBirth = new Dictionary<long, string>();
        // 血脉去重：亚种 hash → 上次落笔的 realtime（防突变风暴一秒多条，但同月多次编辑都能落）
        static Dictionary<long, float> _subLast = new Dictionary<long, float>();
        // 亚种 hash → 最近一次「有单位初次出现（出生/新放下）」的时刻。
        // 自然突变只在出生时掷骰，所以「刚有新生 + 只变了一项」基本就是变异，不是神的手。
        static Dictionary<long, float> _subBornAt = new Dictionary<long, float>();
        // 基因编辑器状态（血脉通道的「圣痕」）：编辑器开着/刚关 15 秒内才允许血脉入史
        static Type _geneEditorType;
        static Component _geneEditorComp;
        static float _geneEditorSearchAt = -999f;
        static float _geneEditorSeen = -999f;
        // 本轮已经算过签名的亚种（每轮清空）——克隆雨几百只同亚种时省掉重复扫描
        static HashSet<long> _subRound = new HashSet<long>();

        /// <summary>这个单位值不值得记「神的编辑」：有真名 / 最爱 / 附身。
        /// 野怪的新生特质、成年特质、捡装备都是自然现象，记了就是刷屏。</summary>
        static bool GodCares(object u)
        {
            object md = GameBridge.Get(u, "metadata");
            if (md != null && !string.IsNullOrEmpty(GameBridge.Str(md, "name", ""))) return true;
            object fav = GameBridge.Call(u, "isFavorite");
            if (fav is bool && (bool)fav) return true;
            object pv = GameBridge.Get(u, "_has_status_possessed");
            return pv is bool && (bool)pv;
        }

        static HashSet<string> SetOf(string sig)
        {
            HashSet<string> s = new HashSet<string>();
            if (string.IsNullOrEmpty(sig)) return s;
            string[] parts = sig.Split('\u0001');
            for (int i = 0; i < parts.Length; i++) if (parts[i].Length > 0) s.Add(parts[i]);
            return s;
        }

        // 玩家编辑器窗口活跃时间。王国特质也会被模拟自然增减，不能像宗教/氏族内容那样无条件差分；
        // 因此王国通道只在对应编辑器打开前后的短窗口内落笔。
        static readonly Dictionary<string, float> _editorSeen = new Dictionary<string, float>();
        static float _editorScanAt = -999f;
        static long _seRuns;
        static double _seNativeSumMs, _seLoopSumMs;

        // 编辑器类型判定缓存：每个 Type 只按原版字符串规则算一次 kind，扫描时 O(1) 查字典，
        // 省去原版每 0.75s 对上万组件反复取 FullName + 10 次 IgnoreCase 子串查找的分配与耗时。
        static readonly Dictionary<Type, string> _editorKindByType = new Dictionary<Type, string>();

        static string EditorKindOfType(Type t)
        {
            if (t == null) return "";
            string kind;
            if (_editorKindByType.TryGetValue(t, out kind)) return kind;
            kind = "";
            try
            {
                string fn = t.FullName ?? "";
                if (fn.IndexOf("Editor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fn.IndexOf("TraitsGrid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fn.IndexOf("SelectedContainerTraits", StringComparison.OrdinalIgnoreCase) >= 0)
                    kind = EditorKindFromTypeName(fn);
            }
            catch { kind = ""; }
            _editorKindByType[t] = kind;
            return kind;
        }

        static readonly List<MonoBehaviour> _editorKnownComps = new List<MonoBehaviour>();
        static float _editorDiscoverAt = -999f;
        static long _seDiscRuns;

        static void ScanOpenEditors()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - _editorScanAt < 0.75f) return;
            _editorScanAt = now;
            long _seT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                // 编辑器窗口对象常驻 UI 层级（开关只是 SetActive）：每 5 秒做一次全场景发现补充新创建的窗口组件，
                // 其余 0.75s 轮次只检查已缓存的几十个窗口组件的 isActiveAndEnabled，省去每 0.75s 扫上万个 MonoBehaviour。
                bool discover = _editorDiscoverAt < 0f || now - _editorDiscoverAt >= 5f;
                if (discover)
                {
                    _editorDiscoverAt = now;
                    _seDiscRuns++;
                    MonoBehaviour[] comps = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(UnityEngine.FindObjectsSortMode.None);
                    long _seT1 = System.Diagnostics.Stopwatch.GetTimestamp();
                    _seNativeSumMs += MsBetween(_seT0, _seT1);
                    _editorKnownComps.Clear();
                    if (comps != null)
                    {
                        for (int i = 0; i < comps.Length; i++)
                        {
                            MonoBehaviour c = comps[i];
                            if (c == null) continue;
                            string kind = EditorKindOfType(c.GetType());
                            if (kind.Length == 0) continue;
                            _editorKnownComps.Add(c);
                            if (c.isActiveAndEnabled) _editorSeen[kind] = now;
                        }
                    }
                    _seLoopSumMs += MsBetween(_seT1, System.Diagnostics.Stopwatch.GetTimestamp());
                    _seRuns++;
                    return;
                }
                for (int i = 0; i < _editorKnownComps.Count; i++)
                {
                    MonoBehaviour c = _editorKnownComps[i];
                    if (c == null || !c.isActiveAndEnabled) continue;
                    string kind = EditorKindOfType(c.GetType());
                    if (kind.Length > 0) _editorSeen[kind] = now;
                }
                _seLoopSumMs += MsBetween(_seT0, System.Diagnostics.Stopwatch.GetTimestamp());
                _seRuns++;
            }
            catch { }
        }
        static string EditorKindFromTypeName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return "";
            // 泛型窗口的 FullName 会带泛型参数名，例如 WindowTraits`2[[...KingdomTrait...]]。
            if (fullName.IndexOf("Kingdom", StringComparison.OrdinalIgnoreCase) >= 0) return "kingdom";
            if (fullName.IndexOf("Religion", StringComparison.OrdinalIgnoreCase) >= 0) return "religion";
            if (fullName.IndexOf("Culture", StringComparison.OrdinalIgnoreCase) >= 0) return "culture";
            if (fullName.IndexOf("Language", StringComparison.OrdinalIgnoreCase) >= 0) return "language";
            if (fullName.IndexOf("Clan", StringComparison.OrdinalIgnoreCase) >= 0) return "clan";
            if (fullName.IndexOf("Subspecies", StringComparison.OrdinalIgnoreCase) >= 0) return "subspecies";
            if (fullName.IndexOf("Actor", StringComparison.OrdinalIgnoreCase) >= 0) return "actor";
            return "";
        }

        static bool EditorRecentlyOpen(string kind, float withinSeconds = 20f)
        {
            float t;
            if (!_editorSeen.TryGetValue(kind, out t)) return false;
            return UnityEngine.Time.realtimeSinceStartup - t <= withinSeconds;
        }

        static string UnitDisplayNameOrWuming(object u)
        {
            string s = ActorMetaName(u);
            return string.IsNullOrEmpty(s) ? "无名者" : s;
        }

        static readonly StringBuilder _traitSigSb = new StringBuilder();
        static readonly StringBuilder _equipSigSb = new StringBuilder();

        static string TraitSigOf(object u, out List<string> names)
        {
            names = new List<string>();
            StringBuilder sb = _traitSigSb;
            sb.Length = 0;
            object tr = GameBridge.Call(u, "getTraits");
            if (tr is IEnumerable)
            {
                foreach (object el in (IEnumerable)tr)
                {
                    if (el == null) continue;
                    string id = GameBridge.AssetId(el);
                    string n = GameBridge.AssetName(el);
                    if (string.IsNullOrEmpty(n)) n = id;
                    names.Add(n);
                    if (sb.Length > 0) sb.Append('\u0001');
                    sb.Append(id).Append('\u0002').Append(n);
                }
            }
            return sb.ToString();
        }

        static readonly string[] SlotFields = { "helmet", "armor", "weapon", "boots", "ring", "amulet" };

        static string EquipSigOf(object u, out List<string> items)
        {
            items = new List<string>();
            StringBuilder sb = _equipSigSb;
            sb.Length = 0;
            object eq = GameBridge.Get(u, "equipment");
            if (eq == null) return "";
            foreach (string slot in SlotFields)
            {
                object s = GameBridge.Get(eq, slot);
                if (s == null) continue;
                object item = GameBridge.Get(s, "_item");
                if (item == null) item = GameBridge.Get(s, "asset");
                if (item == null) continue;
                // 身份优先取资产 id（EquipmentAsset:ice_hammer），不是 Item 实例 id（getID()=流水号）。
                object asset = GameBridge.Call(item, "getAsset");
                string id = asset == null ? "" : GameBridge.AssetId(asset);
                if (string.IsNullOrEmpty(id) || IsDigits(id)) id = GameBridge.AssetId(item);
                if (string.IsNullOrEmpty(id)) continue;
                string n = ItemName(asset != null ? asset : item, id);
                items.Add(n);
                if (sb.Length > 0) sb.Append('\u0001');
                sb.Append(id).Append('\u0002').Append(n);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 装备/物品显示名。`AssetName` 对这类资产常返回**数字 id**（实拍「神赐 Nanehel 以「10」」），
        /// 所以多路兜底：getName / getLocalizedName / 本地化键 item_&lt;id&gt;。
        /// </summary>
        static string ItemName(object item, string id)
        {
            string n = GameBridge.AssetName(item);
            if (!string.IsNullOrEmpty(n) && !IsDigits(n)) return n;

            string[] methods = { "getName", "get_name", "getLocalizedName", "getTranslatedName", "getLocaleID" };
            for (int i = 0; i < methods.Length; i++)
            {
                object v = GameBridge.Call(item, methods[i]);
                string s = v == null ? "" : v.ToString();
                if (!string.IsNullOrEmpty(s) && !IsDigits(s)) return s;
            }

            string[] keys = { "item_" + id, "equipment_" + id, id };
            for (int i = 0; i < keys.Length; i++)
            {
                string t = GameBridge.LocText(keys[i]);
                if (!string.IsNullOrEmpty(t) && t != keys[i] && !IsDigits(t)) return t;
            }
            return string.IsNullOrEmpty(n) ? id : n;
        }

        // 社会关系字段：字段名 → (加入/改变/脱离) 文案
        struct SocField { public string Field, Join, Change, Leave; public string Tag;
            public SocField(string f, string j, string c, string l, string tag) { Field = f; Join = j; Change = c; Leave = l; Tag = tag; } }

        static readonly SocField[] SocDefs = {
            new SocField("religion",  "{0} 皈依 {1}。", "{0} 改宗 {1}。", "{0} 脱离 {1}，不知所信。", "relig"),
            new SocField("culture",   "{0} 从 {1} 之俗。", "{0} 改从 {1} 之俗。", "{0} 弃 {1} 之俗。", "cult"),
            new SocField("language",  "{0} 学会 {1}。", "{0} 改说 {1}。", "{0} 忘却 {1}。", "lang"),
            new SocField("clan",      "{0} 入氏族 {1}。", "{0} 转入氏族 {1}。", "{0} 出氏族 {1}。", "clan"),
            new SocField("family",    "{0} 归 {1} 一族。", "{0} 改归 {1} 一族。", "{0} 离 {1} 一族。", "family"),
        };

        // ---- 时间预算分片状态（跨帧推进一整轮，记录判据与一次性全量扫描完全一致）----
        static bool _editSliceActive;
        static readonly List<object> _editSliceUnits = new List<object>();
        static int _editSlicePos;
        static readonly HashSet<long> _editSliceAlive = new HashSet<long>();
        static long _pollSliceT0;
        static bool _pollSliceTiming;
        static bool _roundActive;
        static int _roundStage;
        static bool _roundDoUnits;
        const double FrameSliceBudgetMs = 3.0;

        static double ElapsedSliceMs(long t0)
        {
            return (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * (1000.0 / System.Diagnostics.Stopwatch.Frequency);
        }

        internal static void WarnSlowBlock(string tag, long t0)
        {
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * (1000.0 / System.Diagnostics.Stopwatch.Frequency);
            if (ms >= 60.0) Debug.LogWarning("[ChronicleClaw][慢块] " + tag + " = " + ms.ToString("0.0") + "ms · year=" + GameBridge.Year);
        }

        static double RemainingFrameSliceMs()
        {
            if (!_pollSliceTiming) return 2.5;
            double r = FrameSliceBudgetMs - ElapsedSliceMs(_pollSliceT0);
            return r > 0 ? r : 0;
        }

        internal static void ResetScanSlices()
        {
            _roundActive = false;
            _roundStage = 0;
            _roundDoUnits = false;
            _editSliceActive = false;
            _editSlicePos = 0;
            _editSliceUnits.Clear();
            _editSliceAlive.Clear();
            _subRound.Clear();
            _pollSliceTiming = false;
            ResetWorldLogSlice();
        }

        /// <summary>每次调用推进一小片单位（受单帧 3ms 预算约束），扫完一整轮后才统一收尾。
        /// 保留 DiffEdits 原方法名，画像挂接可继续观测单次耗时（分片后单次最大耗时应降到几 ms 级）。</summary>
        static readonly object _dsLock = new object();
        static readonly List<string> _dsSlow = new List<string>(128);
        static double _dsCalls, _dsSumWall, _dsSumPre, _dsSumLoop, _dsSumPost, _dsSumSub, _dsSumTrack, _dsSumOne;
        static long _dsProcTotal;
        static double _dsWrittenCalls;
        static long _dsGcHitSlices, _dsGcTotal;
        static double _dsPre, _dsLoop, _dsPost, _dsSub, _dsTrack, _dsOne, _dsBud;
        static int _dsProcAdd;

        static double MsBetween(long a, long b) { return (b - a) * (1000.0 / System.Diagnostics.Stopwatch.Frequency); }

        // 画像挂接入口：保留 DiffEdits 方法名，内部拆阶段计时样本交给后台线程落盘（主线程零文件 IO）。
        static void DiffEdits()
        {
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int gc0Before = System.GC.CollectionCount(0);
            DiffEditsBody();
            double wall = MsBetween(w0, System.Diagnostics.Stopwatch.GetTimestamp());
            int gcDelta = System.GC.CollectionCount(0) - gc0Before;
            lock (_dsLock)
            {
                _dsCalls++;
                _dsGcTotal += gcDelta;
                if (gcDelta > 0) _dsGcHitSlices++;
                _dsSumWall += wall; _dsSumPre += _dsPre; _dsSumLoop += _dsLoop; _dsSumPost += _dsPost;
                _dsSumSub += _dsSub; _dsSumTrack += _dsTrack; _dsSumOne += _dsOne; _dsProcTotal += _dsProcAdd;
                if (wall >= 12.0 && _dsSlow.Count < 400)
                    _dsSlow.Add(wall.ToString("0.0") + " [pre=" + _dsPre.ToString("0.00") + " loop=" + _dsLoop.ToString("0.00") +
                                " post=" + _dsPost.ToString("0.00") + " sub=" + _dsSub.ToString("0.00") +
                                " track=" + _dsTrack.ToString("0.00") + " one=" + _dsOne.ToString("0.00") + "] n=" + _dsProcAdd +
                                " bud=" + _dsBud.ToString("0.00") + " pT=" + (_pollSliceTiming ? 1 : 0) +
                                " el=" + ElapsedSliceMs(_pollSliceT0).ToString("0.0") + " gc=" + gcDelta);
            }
        }

        static void FlushSliceDiag()
        {
            string txt;
            lock (_dsLock)
            {
                if (_dsCalls == _dsWrittenCalls) return;
                _dsWrittenCalls = _dsCalls;
                StringBuilder sb = new StringBuilder(4096);
                double c = _dsCalls > 0 ? _dsCalls : 1;
                sb.AppendLine("calls=" + (long)_dsCalls + " avgWall=" + (_dsSumWall / c).ToString("0.000") +
                              " avgPre=" + (_dsSumPre / c).ToString("0.000") + " avgLoop=" + (_dsSumLoop / c).ToString("0.000") +
                              " avgPost=" + (_dsSumPost / c).ToString("0.000") + " avgSub=" + (_dsSumSub / c).ToString("0.000") +
                              " avgTrack=" + (_dsSumTrack / c).ToString("0.000") + " avgOne=" + (_dsSumOne / c).ToString("0.000") +
                              " avgUnits=" + (_dsProcTotal / c).ToString("0.0") + " sumWall=" + _dsSumWall.ToString("0.0") +
                              " gcSlices=" + _dsGcHitSlices + " gcTotal=" + _dsGcTotal);
                double sec = _seRuns > 0 ? _seRuns : 1;
                double dsec = _seDiscRuns > 0 ? _seDiscRuns : 1;
                sb.AppendLine("editorScan runs=" + _seRuns + " avgLoop=" + (_seLoopSumMs / sec).ToString("0.000") +
                              " discRuns=" + _seDiscRuns + " discAvgNative=" + (_seNativeSumMs / dsec).ToString("0.00"));
                sb.AppendLine("--- slices wall>=12ms (" + _dsSlow.Count + ") ---");
                for (int i = 0; i < _dsSlow.Count; i++) sb.AppendLine(_dsSlow[i]);
                txt = sb.ToString();
            }
            try
            {
                string dir = string.IsNullOrEmpty(RootDir) ? "." : RootDir;
                if (Directory.Exists(dir)) File.WriteAllText(Path.Combine(dir, "_slice_diag.txt"), txt, Encoding.UTF8);
            }
            catch { }
        }

        static void DiffEditsBody()
        {
            _dsPre = _dsLoop = _dsPost = _dsSub = _dsTrack = _dsOne = _dsBud = 0; _dsProcAdd = 0;
            long _s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!_editSliceActive)
            {
                // 探测基因编辑器是否开着（15s 窗口判据不变）：已找到实例直接 O(1) 读激活态；
                // 未找到时才全场景搜索，且限频到最多 1 秒一次，避免每轮扫全场景耗时几十毫秒。
                try
                {
                    float nowRt = UnityEngine.Time.realtimeSinceStartup;
                    if (_geneEditorComp != null)
                    {
                        if (_geneEditorComp.gameObject.activeInHierarchy) _geneEditorSeen = nowRt;
                    }
                    else if (nowRt - _geneEditorSearchAt >= 2f)
                    {
                        _geneEditorSearchAt = nowRt;
                        if (_geneEditorType == null) _geneEditorType = GameBridge.FindTypePublic("GeneEditor");
                        if (_geneEditorType != null)
                        {
                            // 包含未激活实例查找一次并永久缓存组件引用（关闭着的编辑器窗口对象常驻 UI 层级），
                            // 之后每轮只读 gameObject.activeInHierarchy（O(1)），不再反复全场景扫描。
                            Component[] found = UnityEngine.Object.FindObjectsByType(
                                _geneEditorType,
                                UnityEngine.FindObjectsInactive.Include,
                                UnityEngine.FindObjectsSortMode.None) as Component[];
                            if (found != null && found.Length > 0) _geneEditorComp = found[0];
                            if (_geneEditorComp != null && _geneEditorComp.gameObject.activeInHierarchy)
                                _geneEditorSeen = nowRt;
                        }
                    }
                }
                catch { }

                IList list = GameBridge.GetUnitList();
                if (list == null) { _dsPre = MsBetween(_s0, System.Diagnostics.Stopwatch.GetTimestamp()); return; }
                _editSliceUnits.Clear();
                int cap = list.Count < 8000 ? list.Count : 8000;
                for (int i = 0; i < cap; i++) _editSliceUnits.Add(list[i]);
                _editSlicePos = 0;
                _editSliceAlive.Clear();
                _subRound.Clear();
                _specialAlive.Clear();
                _editSliceActive = true;
            }

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _dsPre = MsBetween(_s0, t0);
            double budget = RemainingFrameSliceMs();
            if (budget < 0.25) budget = 0.25;
            _dsBud = budget;
            int count = _editSliceUnits.Count;
            int processed = 0;
            long lTrackTicks = 0, lOneTicks = 0;
            while (_editSlicePos < count)
            {
                if (processed > 0 && ElapsedSliceMs(t0) >= budget) break;   // 每只一查预算，严格卡住单片时间
                object u = _editSliceUnits[_editSlicePos++];
                processed++;
                if (u == null) continue;
                // 单只出异常只跳过这一只，别把整轮差分（连同世界线分支检查）一起拖死
                try
                {
                    long ta = System.Diagnostics.Stopwatch.GetTimestamp();
                    TrackSpecialActor(u);
                    long tb = System.Diagnostics.Stopwatch.GetTimestamp();
                    DiffEditsOne(u, _editSliceAlive);
                    long tc = System.Diagnostics.Stopwatch.GetTimestamp();
                    lTrackTicks += tb - ta; lOneTicks += tc - tb;
                }
                catch (Exception e) { Debug.LogWarning("[ChronicleClaw] DiffEdits 单位异常: " + e.Message); }
            }
            long tlEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            _dsLoop = MsBetween(t0, tlEnd);
            _dsTrack = MsBetween(0, lTrackTicks);
            _dsOne = MsBetween(0, lOneTicks);
            _dsProcAdd = processed;

            if (_editSlicePos < count) return;   // 未扫完：保留游标、alive 与亚种轮表，下一帧接着扫

            // 一整轮扫完才收尾（与原一次性扫描结束时完全一致）
            _editSliceActive = false;
            _editSliceUnits.Clear();
            FinishSpecialActors();

            // 亡者除名（死亡已有别的通道记）
            List<long> gone = new List<long>();
            foreach (long k in _edits.Keys) if (!_editSliceAlive.Contains(k)) gone.Add(k);
            foreach (long k in gone) _edits.Remove(k);
            _subRound.Clear();
            _dsPost = MsBetween(tlEnd, System.Diagnostics.Stopwatch.GetTimestamp());
        }

        static bool StepDiffRound()
        {
            while (_roundActive)
            {
                if (ElapsedSliceMs(_pollSliceT0) >= FrameSliceBudgetMs) return true;   // 让出本帧，下帧继续
                switch (_roundStage)
                {
                    case 0:
                        if (PowerHook.Hooked == 0) { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { PowerHook.Retry(); } finally { WarnSlowBlock("PowerHook.Retry", t0); } }
                        Diff(_king, "kingdoms", true);
                        _roundStage = 1; break;
                    case 1:
                        Diff(_city, "cities", false);
                        DiffLaws(false);
                        _roundStage = 2; break;
                    case 2:
                        DiffFavorites();
                        _roundStage = 3; break;
                    case 3:
                        DiffWars();
                        DiffAlliances();
                        _roundStage = 4; break;
                    case 4:
                        DiffArmies();
                        DiffBooks();
                        _roundStage = 5; break;
                    case 5:
                        DiffWorldLog();
                        if (!_wlSliceActive) _roundStage = 6; break;
                    case 6:
                        DiffGroups();
                        _roundStage = 7; break;
                    case 7:
                        DiffPlots();
                        _roundStage = 8; break;
                    case 8:
                        DiffKingdomEdits();
                        _roundStage = 9; break;
                    case 9:
                        CountGroupMembers();
                        _roundStage = _roundDoUnits ? 10 : 13; break;
                    case 10:
                        DiffUnits();
                        _roundStage = 11; break;
                    case 11:
                        DiffEdits();
                        if (!_editSliceActive) _roundStage = 12;
                        break;
                    case 12:
                        SampleActors();
                        _roundStage = 13; break;
                    case 13:
                        DiffDisasters();
                        _roundStage = 14; break;
                    default:
                        { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { Registry.Tick(); } finally { WarnSlowBlock("Registry.Tick", t0); } }          // 活档案节流落盘（20 秒或状态变更）
                        _roundActive = false;
                        _roundStage = 0;
                        break;
                }
            }
            return false;
        }

        static void DiffEditsOne(object u, HashSet<long> alive)
        {
            // 这个方法里的每条事件都带上单位 id / 坐标：局部函数遮蔽静态 Emit，
            // 调用点一个都不用改，行为不变，只是 jsonl 多出结构化字段。
            void Emit(string cat, string eid, string body, bool withDate)
            {
                EmitUnit(cat, eid, body, u, eid);
            }
            {
                long key = ActorKey(u);
                alive.Add(key);

                EditState st;
                bool known = _edits.TryGetValue(key, out st);
                EditState ns = new EditState();


                // ---- 特质 ----
                // 记录资格：神在乎（真名/最爱/附身）或带圣痕（圣痕=游戏给「被神编辑过」单位打的标，
                // 作者提议用它定位被编辑的野怪）。
                List<string> tnames;
                ns.Traits = TraitSigOf(u, out tnames);
                ns.Stigma = tnames.Contains("圣痕");
                bool recordable = GodCares(u) || ns.Stigma || (known && st.Stigma);
                if (known && ns.Traits != st.Traits && recordable)
                {
                    string name = UnitDisplayNameOrWuming(u);
                    // 要入史了还没有真名 → 用游戏命名器赐一个（会写回游戏，之后一直用这个名）
                    if (string.IsNullOrEmpty(ActorRealName(u)))
                    {
                        string gn = EnsureName(u);
                        if (!string.IsNullOrEmpty(gn)) name = gn;
                    }
                    // 圣痕第一次落身，值得单独一句
                    if (ns.Stigma && !(known && st.Stigma))
                        Emit("edit", "stigma_marked", "神之圣痕落于 " + name + "，自兹受造。", true);
                    HashSet<string> was = SetOf(st.Traits), now = SetOf(ns.Traits);
                    List<string> adds = new List<string>(), dels = new List<string>();
                    foreach (string s in now) { int p = s.IndexOf('\u0002'); if (!was.Contains(s)) adds.Add(s.Substring(p + 1)); }
                    foreach (string s in was) if (!now.Contains(s)) { int p = s.IndexOf('\u0002'); dels.Add(s.Substring(p + 1)); }
                    if (adds.Count + dels.Count > 6)
                        Emit("edit", "trait_mass", "神改写 " + name + " 的性情。", true);
                    else
                    {
                        foreach (string n in adds) Emit("edit", "trait_add", "神赋 " + name + "「" + n + "」之性。", true);
                        foreach (string n in dels) Emit("edit", "trait_remove", "神收 " + name + "「" + n + "」之性。", true);
                    }
                }

                // ---- 装备 ----（同特质：圣痕定位被编辑的野怪）
                List<string> eitems;
                ns.Equip = EquipSigOf(u, out eitems);
                if (known && ns.Equip != st.Equip && recordable)
                {
                    string name = UnitDisplayNameOrWuming(u);
                    HashSet<string> was = SetOf(st.Equip), now = SetOf(ns.Equip);
                    List<string> adds = new List<string>(), dels = new List<string>();
                    foreach (string s in now) if (!was.Contains(s)) { int p = s.IndexOf('\u0002'); adds.Add(s.Substring(p + 1)); }
                    foreach (string s in was) if (!now.Contains(s)) { int p = s.IndexOf('\u0002'); dels.Add(s.Substring(p + 1)); }
                    if (adds.Count == 1 && dels.Count == 0)
                        Emit("edit", "equip_add", "神赐 " + name + " 以「" + adds[0] + "」。", true);
                    else if (adds.Count == 0 && dels.Count == 1)
                        Emit("edit", "equip_remove", "神收回 " + name + " 的「" + dels[0] + "」。", true);
                    else
                        Emit("edit", "equip_change", "神改 " + name + " 的装束。", true);
                }

                // ---- 氏族/宗教/文化/语言/家族 ----
                // 只记有名有姓的单位（metadata 非空）或带圣痕的：野怪也有 kingdom（自然王国），
                // 且游戏会反复给动物重排家族/冻结状态，记了就是噪音。
                bool civ = GameBridge.Get(u, "metadata") != null || ns.Stigma || (known && st.Stigma);
                // 过渡期静默：第一次开始追踪这个单位的社会关系时只存基线（鹰眼落圣痕那刻
                // 不许把既有的归属全当成「加入」倾倒出来）
                bool socSilent = !(known && st.CivState);
                if (civ)
                {
                    foreach (SocField sf in SocDefs)
                {
                    object a = GameBridge.Get(u, sf.Field);
                    string id = "", n = "";
                    if (a != null)
                    {
                        id = GameBridge.AssetId(a);
                        if (string.IsNullOrEmpty(id)) id = a.GetHashCode().ToString();
                        n = GameBridge.AssetName(a);
                        // AssetName 对 MetaObject 返回数字 id 字符串（如 "1"），不算名字 → metadata 兜底
                        if (string.IsNullOrEmpty(n) || IsDigits(n))
                        {
                            // 家族/氏族这类不是本地化资产，名字挂 getMetaData() 上
                            object md = GameBridge.Call(a, "getMetaData");
                            n = md == null ? "" : GameBridge.Str(md, "name", "");
                        }
                        if (string.IsNullOrEmpty(n)) n = id;
                    }
                    string curSig = id + "\u0002" + n;
                    switch (sf.Tag)
                    {
                        case "relig": ns.Rel = curSig; break;
                        case "cult": ns.Cul = curSig; break;
                        case "lang": ns.Lang = curSig; break;
                        case "clan": ns.Clan = curSig; break;
                        case "family": ns.Fam = curSig; break;
                    }
                    if (!known) continue;
                    string old = "";
                    switch (sf.Tag)
                    {
                        case "relig": old = st.Rel; break;
                        case "cult": old = st.Cul; break;
                        case "lang": old = st.Lang; break;
                        case "clan": old = st.Clan; break;
                        case "family": old = st.Fam; break;
                    }
                    if (old == curSig) continue;
                    int p = old.IndexOf('\u0002');
                    string oldId = p >= 0 ? old.Substring(0, p) : "";
                    // 签名是 id + \u0002 + name，名字可能为空，p+1 处开始取，且要防越界
                    string oldName = p >= 0 && p + 1 < old.Length ? old.Substring(p + 1) : "";
                    string tmpl, ev;
                    if (oldId.Length == 0 && id.Length > 0) { tmpl = sf.Join; ev = "join"; }
                    else if (oldId.Length > 0 && id.Length == 0) { tmpl = sf.Leave; ev = "leave"; }
                    else { tmpl = sf.Change; ev = "change"; }
                    // 新群体宽限：宗教/文化/语言/氏族刚出现的 60 秒内，成员加入不落笔
                    // （新宗教一冒出来全城皈依的刷屏就是它；「现于世间」已经记过了）
                    if (ev == "join" && id.Length > 0 && sf.Tag != "family")
                    {
                        string kindKey = sf.Tag == "relig" ? "religion" : sf.Tag == "cult" ? "culture"
                                       : sf.Tag == "lang" ? "language" : sf.Tag == "clan" ? "clan" : "";
                        float newT;
                        if (kindKey.Length > 0 &&
                            _groupNewSince.TryGetValue(kindKey + ":" + id, out newT) &&
                            UnityEngine.Time.realtimeSinceStartup - newT < 60f)
                            continue;
                    }
                    if (!socSilent)
                        // 神在乎/带圣痕的单位：社会关系变动是玩家用编辑器改的（神之编辑）→ 必录
                        EmitUnit("edit", sf.Tag + "_" + ev,
                             tmpl.Replace("{0}", UnitDisplayNameOrWuming(u)).Replace("{1}", id.Length > 0 ? n : oldName), u,
                             sf.Tag + "_" + ev, recordable);
                }
                }

                // 保存：野怪的社会字段锁空（不追踪），避免日后误报「加入」
                if (!civ)
                {
                    ns.Rel = ns.Cul = ns.Lang = ns.Clan = ns.Fam = "";
                    if (known) { st.Rel = st.Cul = st.Lang = st.Clan = st.Fam = ""; }
                }
                ns.CivState = civ;

                // ---- 心志开关（心智面板：主脑/移动/逃跑/交配等决策禁用位）----
                // 只记 recordable 的单位。Actor.decisions 是 DecisionAsset[]，_decision_disabled 是同序 bool[]。
                // 防刷屏三层：① 首次可记录只存基线不落笔（鹰眼落圣痕那刻不许倾倒全部现状）
                // ② 新签名要连续两轮一致才落笔（冷却/行动导致的瞬时翻转撑不过一轮，cooldown_on_launch_failure）
                bool recBefore = known && st.Rec;
                bool mindBaseline = !recBefore || string.IsNullOrEmpty(st.Mind);
                if (recordable)
                {
                    try
                    {
                        object[] decs = GameBridge.Get(u, "decisions") as object[];
                        bool[] dis = GameBridge.Get(u, "_decision_disabled") as bool[];
                        if (decs != null && dis != null && dis.Length >= decs.Length)
                        {
                            StringBuilder msb = new StringBuilder();
                            for (int di = 0; di < decs.Length; di++)
                            {
                                if (decs[di] == null) continue;
                                string did = GameBridge.AssetId(decs[di]);
                                if (string.IsNullOrEmpty(did)) did = decs[di].GetType().Name + di;
                                string dn = GameBridge.AssetName(decs[di]);
                                if (string.IsNullOrEmpty(dn)) dn = LocDecisionName(did);
                                if (string.IsNullOrEmpty(dn)) dn = did;
                                if (msb.Length > 0) msb.Append('\u0001');
                                msb.Append(did).Append('\u0002').Append(dis[di] ? '1' : '0').Append('\u0002').Append(dn);
                            }
                            ns.Mind = msb.ToString();
                            if (!mindBaseline && ns.Mind != st.Mind && ns.Mind == st.MindPending)
                            {
                                // 连续两轮一致 → 确认变更，逐项对比禁用位
                                Dictionary<string, bool> was = new Dictionary<string, bool>(), nowD = new Dictionary<string, bool>();
                                Dictionary<string, string> nameOf = new Dictionary<string, string>();
                                foreach (string s in SetOf(st.Mind)) { string[] pr = s.Split('\u0002'); if (pr.Length >= 3) { was[pr[0]] = pr[1] == "1"; nameOf[pr[0]] = pr[2]; } }
                                foreach (string s in SetOf(ns.Mind)) { string[] pr = s.Split('\u0002'); if (pr.Length >= 3) { nowD[pr[0]] = pr[1] == "1"; nameOf[pr[0]] = pr[2]; } }
                                foreach (string did2 in nowD.Keys)
                                {
                                    bool wasDis, nowDis = nowD[did2];
                                    if (was.TryGetValue(did2, out wasDis) && wasDis == nowDis) continue;
                                    string dn2;
                                    if (!nameOf.TryGetValue(did2, out dn2)) dn2 = did2;
                                    Emit("edit", nowDis ? "mind_off" : "mind_on",
                                         nowDis ? "神禁 " + UnitDisplayNameOrWuming(u) + " 之「" + dn2 + "」。"
                                                : "神许 " + UnitDisplayNameOrWuming(u) + " 之「" + dn2 + "」。", true);
                                }
                            }
                            ns.MindPending = ns.Mind;
                        }
                        else { ns.Mind = known ? st.Mind : ""; ns.MindPending = ns.Mind; }
                    }
                    catch (Exception me) { Debug.LogWarning("[ChronicleClaw] DiffMind: " + me.Message); }
                }
                else { ns.Mind = known ? st.Mind : ""; ns.MindPending = ns.Mind; }
                ns.Rec = recordable;

                _edits[key] = ns;

                // ---- 亚种/血脉 ----
                // 0.51.2 里没有 `Subspecies` 类，只有 `SubspeciesData` + 两个容器
                // （`SubspeciesActorBirthTraits` / `SubspeciesTraitsContainer`）。
                // 旧实现只认 `_actor_birth_traits._traits`，取不到就直接 return；
                // 后来又改成全字段扫，会把染色体哈希扫进来（假条目刷屏）。
                // 现在只读下面四个**稳定 id 源**。
                object ss = GameBridge.Get(u, "subspecies");
                if (ss == null) return;
                object skv = GameBridge.Get(ss, "_hashcode");
                long sk = skv is int ? (int)skv : ss.GetHashCode();

                // 每个亚种每轮只算一次：克隆雨会一次放出几百只同亚种单位，
                // 逐只重建签名（几千个字符串）就是「一放神力就卡、内存暴涨」的主因。
                // 注意：下面的「新生标记」必须在这句**之前**——同亚种的第二只单位会在这里提前返回，
                // 但它是新生的这一事实仍然要记下来（血脉门控靠它区分「变异」与「神的手」）。
                if (!known) _subBornAt[sk] = UnityEngine.Time.realtimeSinceStartup;
                if (!_subRound.Add(sk)) return;

                // 只读**稳定的 id 源**，绝不扫全字段：
                //   ① SubspeciesData.saved_traits / saved_actor_birth_traits（存档同款，运行时可能为 null）
                //   ② _actor_birth_traits.getTraitsAsStrings()（出生特质的活数据）
                //   ③ ITraitsOwner.getTraits()
                // 之前用 CollectTraitSig 全字段兜底，会把 `saved_chromosome_data`（染色体）也扫进来，
                // 里面的元素没有资产 id、只能拿 GetHashCode → 每次扫描都不同 → 签名每轮都变，
                // 于是每隔 10 秒就吐一条「神改写 XX 的血脉，去「446」「-1021721970」…」，又长又假，还卡。
                long _subT = System.Diagnostics.Stopwatch.GetTimestamp();
                StringBuilder bsb = _subSigSb;
                bsb.Length = 0;
                bool marked = false;
                AppendIds(GameBridge.Get(ss, "saved_traits") as IEnumerable, "saved", bsb, ref marked);
                AppendIds(GameBridge.Get(ss, "saved_actor_birth_traits") as IEnumerable, "savedbirth", bsb, ref marked);
                object bt = GameBridge.Get(ss, "_actor_birth_traits");
                if (bt != null) AppendIds(GameBridge.Call(bt, "getTraitsAsStrings") as IEnumerable, "birth", bsb, ref marked);
                object liveTr = GameBridge.Call(ss, "getTraits");
                if (liveTr != null) AppendIds(EnumerableOf(liveTr), "live", bsb, ref marked);

                string sig = bsb.ToString();
                _dsSub += MsBetween(_subT, System.Diagnostics.Stopwatch.GetTimestamp());
                string oldSig;
                if (!_subBirth.TryGetValue(sk, out oldSig)) { _subBirth[sk] = sig; return; }
                if (sig == oldSig) return;
                _subBirth[sk] = sig;

                float nowRT = UnityEngine.Time.realtimeSinceStartup;
                List<string> badds = new List<string>(), bdels = new List<string>();
                foreach (string s in SetOf(sig)) if (!SetOf(oldSig).Contains(s)) { int q = s.IndexOf('\u0002'); badds.Add(s.Substring(q + 1)); }
                foreach (string s in SetOf(oldSig)) if (!SetOf(sig).Contains(s)) { int q = s.IndexOf('\u0002'); bdels.Add(s.Substring(q + 1)); }
                badds = Dedup(badds); bdels = Dedup(bdels);

                // 门控：
                //   硬证据 ① 亚种带编辑器标记（圣痕/转基因生体…）
                //          ② 基因编辑器开着或刚关 15 秒
                //   软证据 ③ 这只单位「神在乎」（真名/最爱/附身/跟随）——作者改亚种基本都在盯着的那只身上，
                //           标记 id 万一漏了，靠它兜住「改了没反应」
                //        ④ 一次动了两项以上：自然突变只掷一项，成批变化一定是人手
                //   排除项：刚有新生（25 秒内）+ 只动一项 → 判为自然变异，静默更新基线
                //           （以前第三路无条件放行，于是神盯着的单位自然突变也会记一条「神改写血脉」）
                float born;
                bool justBred = _subBornAt.TryGetValue(sk, out born) && nowRT - born < 25f;
                bool bulkEdit = (badds.Count + bdels.Count) >= 2;
                bool softGate = recordable && !(justBred && !bulkEdit);
                bool geneGate = marked || (nowRT - _geneEditorSeen < 15f) || softGate;
                if (!geneGate)
                {
                    // 「本来会记、但被判成自然变异」也写一行诊断：作者改了亚种却没反应时能直接查到这里
                    string why = (recordable && justBred && !bulkEdit) ? "刚有新生，单特质变化判为自然变异" : "";
                    LogUnmarked("subspecies", "sub:" + sk, why + " +[" + string.Join(",", badds.ToArray()) +
                                "] -[" + string.Join(",", bdels.ToArray()) + "]");
                    return;
                }
                float lastT;
                if (_subLast.TryGetValue(sk, out lastT) && nowRT - lastT < 10f) return;

                // 亚种名（物种名）：出生特质挂的 ActorAsset → getAsset() → name 字段
                object sa = null;
                if (bt != null) sa = GameBridge.Get(bt, "_asset");
                if (sa == null) sa = GameBridge.Call(ss, "getAsset");
                string spName = sa != null ? GameBridge.AssetName(sa) : "";
                if (string.IsNullOrEmpty(spName) || IsDigits(spName)) spName = GameBridge.Str(ss, "name", "");
                if (string.IsNullOrEmpty(spName) || IsDigits(spName)) spName = "某亚种";

                if (!marked && badds.Count > 0)
                    Debug.Log("[ChronicleClaw] 血脉无标记落笔 " + spName + " +[" + string.Join("|", badds.ToArray()) +
                              "] -[" + string.Join("|", bdels.ToArray()) + "]");

                StringBuilder bb = new StringBuilder("神改写 " + spName + " 的血脉");
                if (badds.Count > 0) bb.Append("，赋").Append(Quoted(badds));
                if (bdels.Count > 0) bb.Append("，去").Append(Quoted(bdels));
                bb.Append("之性。");
                _subLast[sk] = nowRT;
                Emit("edit", "blood_change", bb.ToString(), true);
            }
        }

        // ---------- 群体级：宗教/文化/语言/氏族 的出现、消散、更名 ----------
        // 这些是「面对群体」的东西，作者明确要求写入世界史。防御式：在 MapBox 上找类型名
        // 含 Religion/Culture/Language/Clan 的集合字段，逐个 id+name 签名差分。
        static readonly Dictionary<string, string> _groupSig = new Dictionary<string, string>();
        static readonly Dictionary<string, string> GroupFields = new Dictionary<string, string>
        {
            { "religion", "宗教" }, { "culture", "文化" }, { "language", "语言" }, { "clan", "氏族" },
        };

        // 编辑器特有标记（作者指路）：只有带这些特质的对象才是「神改过的」——
        // 圣痕=单位/出生特质编辑器；转基因生体=亚种基因编辑；神圣加密=语言；基因工程血液=氏族；
        // 神圣洞察=宗教；雕琢族裔=文化。
        static readonly HashSet<string> EditorMarkers = new HashSet<string>
        {
            "圣痕", "转基因生体", "神圣加密", "基因工程血液", "神圣洞察", "雕琢族裔",
        };

        // 同一批标记的 **资产 id 片段**（比中文名硬：名字随语言变，id 不变）。
        // 从游戏语言表（`.workbuddy/probe/en_locale.json`）反查到的实测映射：
        //   圣痕   = trait_scar_of_divinity
        //   宗教   = religion_trait_divine_insight
        //   文化   = culture_trait_ethno_sculpted
        //   语言   = language_trait_divine_encryption
        //   氏族   = clan_trait_geb（GEB = Genetic Engineering Blood）
        //   亚种   = 含 transgen（若版本改名，靠扫描到的真实 id 再补）
        static readonly string[] MarkerIdParts =
        {
            "scar_of_divinity", "divine_insight", "ethno_sculpted", "divine_encryption", "_geb", "transgen",
        };

        static bool IsEditorMarker(string id, string name)
        {
            if (!string.IsNullOrEmpty(name))
            {
                // 本地化表里部分特质名是「UTF-8 被当 GBK 读」的乱码，先还原再比对，
                // 否则「神圣洞察」这类标记会认不出来（群体收录门槛与「神之编辑」都靠它）。
                if (EditorMarkers.Contains(name)) return true;
                string fixedName = GameBridge.FixMojibake(name);
                if (!ReferenceEquals(fixedName, name) && EditorMarkers.Contains(fixedName)) return true;
            }
            if (string.IsNullOrEmpty(id)) return false;
            for (int i = 0; i < MarkerIdParts.Length; i++)
                if (id.IndexOf(MarkerIdParts[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        // 群体特质签名（教义/习俗等的差分基线）
        static readonly Dictionary<string, string> _groupTraitSig = new Dictionary<string, string>();
        // 群体第一次被扫到的时刻（新群体填充期宽限）
        static readonly Dictionary<string, float> _groupFirstSeen = new Dictionary<string, float>();
        // 新群体宽限：刚出现的宗教/文化/语言/氏族，60 秒内成员的加入不落笔（出现本身就是新闻）
        static readonly Dictionary<string, float> _groupNewSince = new Dictionary<string, float>();

        /// <summary>像个名字：非空、非纯数字（AssetName 对 MetaObject 常返回 "1" 这种 id）。</summary>
        static bool GoodName(string s)
        {
            return !string.IsNullOrEmpty(s) && s != "null" && !IsDigits(s);
        }

        static string MetaObjName(object o)
        {
            if (o == null) return "";
            string n = GameBridge.AssetName(o);
            if (GoodName(n)) return n;
            // 依次试：metadata.name → 对象 name → getName() → data.name → data.custom_name
            object md = GameBridge.Call(o, "getMetaData");
            if (md != null && GoodName(n = GameBridge.Str(md, "name", ""))) return n;
            if (GoodName(n = GameBridge.Str(o, "name", ""))) return n;
            object nm = GameBridge.Call(o, "getName");
            if (nm != null && GoodName(n = nm.ToString())) return n;
            object data = GameBridge.Get(o, "data");
            if (data != null)
            {
                if (GoodName(n = GameBridge.Str(data, "name", ""))) return n;
                if (GoodName(n = GameBridge.Str(data, "custom_name", ""))) return n;
            }
            string id = GameBridge.AssetId(o);
            return string.IsNullOrEmpty(id) ? "" : id;
        }

        /// <summary>安全取字段表（实现在 GameBridge，全局一份）：遭遇 TypeLoadException 时
        /// 逐基类 DeclaredOnly 兜底，避免「一个字段加载失败 → 整层扫不到 → 静默失效」。</summary>
        static FieldInfo[] SafeFields(Type t) { return GameBridge.SafeFields(t); }

        static bool IsDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (!char.IsDigit(c) && c != '-') return false;
            return true;
        }

        /// <summary>群体在世的成员数（信众/族众）。游戏没有现成计数，
        /// 只能扫单位自己带的 religion/culture/language/clan 四个 id 累加。
        /// 9 秒一次、上限 2000 只：只用于「志」里的峰值，不参与任何判定。</summary>
        static float _groupCountAt = -999f;
        static void CountGroupMembers()
        {
            try
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now - _groupCountAt < 9f) return;
                _groupCountAt = now;
                IList list = GameBridge.GetUnitList();
                if (list == null) return;
                Dictionary<string, int> cnt = new Dictionary<string, int>();
                int cap = Math.Min(2000, list.Count);
                for (int i = 0; i < cap; i++)
                {
                    object u = list[i];
                    if (u == null) continue;
                    object d = GameBridge.Get(u, "data");
                    if (d == null) continue;
                    CountOne(cnt, "religion", GameBridge.Int(d, "religion", -1));
                    CountOne(cnt, "culture", GameBridge.Int(d, "culture", -1));
                    CountOne(cnt, "language", GameBridge.Int(d, "language", -1));
                    CountOne(cnt, "clan", GameBridge.Int(d, "clan", -1));
                }
                foreach (KeyValuePair<string, int> kv in cnt)
                {
                    int p = kv.Key.IndexOf(':');
                    if (p <= 0) continue;
                    Registry.SetGroupMembers(kv.Key.Substring(0, p), kv.Key.Substring(p + 1), kv.Value);
                }
            }
            catch { }
        }

        static void CountOne(Dictionary<string, int> cnt, string kind, int id)
        {
            if (id < 0) return;
            string k = kind + ":" + id;
            int n;
            cnt.TryGetValue(k, out n);
            cnt[k] = n + 1;
        }

        static Type _groupBoxType;
        static FieldInfo[] _groupBoxFields;
        static string[] _groupBoxKinds;
        static readonly Dictionary<Type, FieldInfo> _mgrListFieldCache = new Dictionary<Type, FieldInfo>();

        static void EnsureGroupBoxFields(Type bt)
        {
            if (ReferenceEquals(_groupBoxType, bt) && _groupBoxFields != null) return;
            _groupBoxType = bt;
            List<FieldInfo> fs = new List<FieldInfo>();
            List<string> ks = new List<string>();
            foreach (FieldInfo f in SafeFields(bt))
            {
                string ft = f.FieldType.Name.ToLowerInvariant();
                string kind = "";
                foreach (string k in GroupFields.Keys)
                    if (ft.Contains(k)) { kind = k; break; }
                if (kind.Length == 0) continue;
                fs.Add(f); ks.Add(kind);
            }
            _groupBoxFields = fs.ToArray();
            _groupBoxKinds = ks.ToArray();
        }

        static void DiffGroups()
        {
            object box = GameBridge.MapBox();
            if (box == null) return;
            try
            {
                Type bt = box.GetType();
                EnsureGroupBoxFields(bt);
                for (int bi = 0; bi < _groupBoxFields.Length; bi++)
                {
                    FieldInfo f = _groupBoxFields[bi];
                    string kind = _groupBoxKinds[bi];
                    // 字段值是 XxxManager 包装（ReligionManager 等），真正的列表在它的 .list 字段里
                    object mgr = f.GetValue(box);
                    if (mgr == null) continue;
                    IEnumerable coll = null;
                    try
                    {
                        Type mt = mgr.GetType();
                        if (mt.Name.EndsWith("Manager"))
                        {
                            FieldInfo lf;
                            if (!_mgrListFieldCache.TryGetValue(mt, out lf))
                            {
                                lf = mt.GetField("list", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                                _mgrListFieldCache[mt] = lf;
                            }
                            if (lf != null) coll = lf.GetValue(mgr) as IEnumerable;
                        }
                        if (coll == null) coll = mgr as IEnumerable;
                    }
                    catch { continue; }
                    if (coll == null) continue;

                    Dictionary<string, string> now = new Dictionary<string, string>();
                    Dictionary<string, object> nowObjs = new Dictionary<string, object>();
                    int guard = 0;
                    foreach (object item in coll)
                    {
                        if (item == null || guard++ > 500) break;
                        string id = GameBridge.AssetId(item);
                        if (string.IsNullOrEmpty(id)) id = item.GetHashCode().ToString();
                        now[id] = MetaObjName(item);
                        nowObjs[id] = item;
                        // 活档案：每轮都刷新（不止变化轮），否则 last 会停在出现的年份
                        int gx, gy;
                        PosOf(item, out gx, out gy);
                        Registry.TouchGroup(kind, id, now[id], -1, gx, gy);
                        TouchGroupExtra(kind, id, item);
                        DiffGroupTraitsOf(kind, item);
                        ScanGroupContent(kind, id, item);
                    }
                    string fld = f.Name;
                    string oldSig;
                    _groupSig.TryGetValue(fld, out oldSig);
                    StringBuilder gsb = new StringBuilder();
                    foreach (KeyValuePair<string, string> kv in now)
                    {
                        if (gsb.Length > 0) gsb.Append('\u0001');
                        gsb.Append(kv.Key).Append('\u0002').Append(kv.Value);
                    }
                    string newSig = gsb.ToString();
                    if (oldSig == null) { _groupSig[fld] = newSig; continue; }
                    if (oldSig == newSig) { _groupSig[fld] = newSig; continue; }
                    _groupSig[fld] = newSig;

                    Dictionary<string, string> oldMap = new Dictionary<string, string>();
                    foreach (string s in SetOf(oldSig)) { int p = s.IndexOf('\u0002'); if (p > 0) oldMap[s.Substring(0, p)] = s.Substring(p + 1); }
                    string label = GroupFields[kind];
                    string prefix = kind == "religion" ? "R:" : kind == "culture" ? "Cu:" :
                                    kind == "language" ? "L:" : "Cl:";
                    foreach (KeyValuePair<string, string> kv in now)
                        if (!oldMap.ContainsKey(kv.Key))
                        {
                            _groupNewSince[kind + ":" + kv.Key] = UnityEngine.Time.realtimeSinceStartup;
                            object gi = nowObjs.ContainsKey(kv.Key) ? nowObjs[kv.Key] : null;
                            EmitObj("group", kind + "_new", label + "「" + kv.Value + "」现于世间。", true,
                                    prefix + kv.Key, kv.Value, gi, kind + "_new");
                        }
                        else if (oldMap[kv.Key] != kv.Value && kv.Value.Length > 0)
                        {
                            object gi = nowObjs.ContainsKey(kv.Key) ? nowObjs[kv.Key] : null;
                            EmitObj("group", kind + "_rename", label + "「" + oldMap[kv.Key] + "」更名「" + kv.Value + "」。", true,
                                    prefix + kv.Key, kv.Value, gi, kind + "_rename");
                        }
                    foreach (KeyValuePair<string, string> kv in oldMap)
                        if (!now.ContainsKey(kv.Key))
                        {
                            EmitObj("group", kind + "_gone", label + "「" + kv.Value + "」就此消散。", true,
                                    prefix + kv.Key, kv.Value, null, kind + "_gone");
                            Registry.MarkGone(prefix + kv.Key, GameBridge.Year, false);
                        }
                }
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] DiffGroups: " + e.Message); }
        }

        /// <summary>王国编辑器（特质/国策容器）差分。王国特质会自然增减，
        /// 所以只在王国编辑器打开前后短窗口内记录，避免把模拟事件误记为神的编辑。</summary>
        static void DiffKingdomEdits()
        {
            if (!CatEnabled("edit")) return;
            ScanOpenEditors();
            bool active = EditorRecentlyOpen("kingdom", 20f);
            IList list = GameBridge.GetList("kingdoms", "Kingdom");
            if (list == null) return;
            int guard = 0;
            foreach (object item in list)
            {
                if (item == null || guard++ > 1000) break;
                try
                {
                    if (!GameBridge.IsRealm(item)) continue;
                    DiffGroupTraitsOf("kingdom", item, true, active, "edit", "kingdom_traits");
                }
                catch (Exception e) { Debug.LogWarning("[ChronicleClaw] DiffKingdomEdits: " + e.Message); }
            }
        }

        /// <summary>群体（宗教/文化/语言/氏族）自身内容的差分。
        /// 读口优先级：`ITraitsOwner.getTraits()`（活数据）→ 对象与 `data` 上的内容字段
        /// （`saved_traits` / `*traits*` / `decisions_assets` / `spells` / `rites`）。
        /// 内容字段不会再因成员流动自然变化，所以不强制要求编辑器标记；
        /// 成员（cities/kingdoms）与命名数据不扫，避免刷屏与遍历大列表。
        /// 新群体出现后 8 秒内「从无到有」当基线（游戏在建它），之后一律按神的手术记账。
        /// </summary>
        static void DiffGroupTraitsOf(string kind, object item,
            bool editorGated = false, bool editorActive = false,
            string emitCat = "group", string emitId = null)
        {
            try
            {
                string gid = GameBridge.AssetId(item);
                if (string.IsNullOrEmpty(gid)) gid = item.GetHashCode().ToString();
                // 首次见到这个群体的时刻（用于「刚建好时的自然填充」宽限）
                if (!_groupFirstSeen.ContainsKey(kind + ":" + gid))
                    _groupFirstSeen[kind + ":" + gid] = UnityEngine.Time.realtimeSinceStartup;

                // 扫**所有**候选源：包装对象 + 它身上每个类型名含 "Data" 的字段（`data` / `_data` / …）
                // + getMetaData()。以前只认 `data` 这一个字段名；0.51.2 里取不到它就整层漏扫，
                // 于是 `saved_traits`（宗教/文化/语言/氏族的特质 id 列表）永远看不到 ——
                // 这就是作者「改宗教/文化/语言/氏族全都没反应」的根因。
                List<object> srcs = new List<object>();
                srcs.Add(item);
                Type ot = item.GetType();
                while (ot != null && ot != typeof(object))
                {
                    foreach (FieldInfo df in CandidateSourceFields(ot, item))
                    {
                        // 按**运行时类型**认（运行时判据与原实现完全一致，仅预筛候选字段并缓存 IL 读取器）：
                        object dv;
                        try { dv = FastReflect.FieldAccessor(df)(item); } catch { continue; }
                        if (dv == null || ReferenceEquals(dv, item)) continue;
                        string dn;
                        try { dn = dv.GetType().Name; } catch { continue; }
                        bool interestingSource =
                            dn.IndexOf("Data", StringComparison.Ordinal) >= 0 ||
                            dn.IndexOf("TraitsContainer", StringComparison.Ordinal) >= 0 ||
                            dn.IndexOf("DecisionContainer", StringComparison.Ordinal) >= 0 ||
                            dn.IndexOf("SpellContainer", StringComparison.Ordinal) >= 0;
                        if (!interestingSource) continue;
                        bool dup = false;
                        for (int i = 0; i < srcs.Count; i++) if (ReferenceEquals(srcs[i], dv)) { dup = true; break; }
                        if (!dup) srcs.Add(dv);
                    }
                    ot = ot.BaseType;
                }
                object meta = GameBridge.Call(item, "getMetaData");
                if (meta != null && !ReferenceEquals(meta, item))
                {
                    bool dup = false;
                    for (int i = 0; i < srcs.Count; i++) if (ReferenceEquals(srcs[i], meta)) { dup = true; break; }
                    if (!dup) srcs.Add(meta);
                }

                DumpGroupOnce(kind, item, srcs);

                // 正路：群体自己就是 ITraitsOwner，`getTraits()` 返回**活着的**特质集合。
                // 字段里的 `saved_traits` 只在存档序列化时才是实时数据，运行时常常是 null ——
                // 这就是「宗教能记（借 spells 顺带）、氏族/文化/语言记不到」的真正原因。
                object live = GameBridge.Call(item, "getTraits");
                IEnumerable liveEnum = live == null ? null : EnumerableOf(live);
                // 一次编辑的变化先全部收集，扫完再合成一句（见 EmitGroupEdit）
                List<GroupDelta> deltas = new List<GroupDelta>();
                if (liveEnum != null)
                {
                    GroupDelta d0 = DiffOneGroupList(kind, gid, item, null, kind + ":" + gid + ":@traits", "@traits", liveEnum,
                        editorGated, editorActive);
                    if (d0 != null) deltas.Add(d0);
                }

                for (int layer = 0; layer < srcs.Count; layer++)
                {
                    object src = srcs[layer];
                    if (src == null) continue;
                    Type st = src.GetType();
                    string stName = st.Name;
                    foreach (FieldInfo tf in ContentFieldsOf(st))
                    {
                        // getTraits() 已经覆盖了持久化特质列表，别重复记一遍
                        if (liveEnum != null && tf.Name.StartsWith("saved_traits", StringComparison.Ordinal)) continue;
                        object raw;
                        try { raw = FastReflect.FieldAccessor(tf)(src); } catch { continue; }
                        IEnumerable tc = EnumerableOf(raw);
                        if (tc == null) continue;
                        string key = kind + ":" + gid + ":" + stName + ":" + tf.Name;
                        GroupDelta d = DiffOneGroupList(kind, gid, item, null, key, tf.Name, tc,
                            editorGated, editorActive);
                        if (d != null) deltas.Add(d);
                    }
                }
                bool statsChanged = false;
                // BaseStats（编辑器改成员加成会动它）：先用缓存的取值委托做数值快照比对，完全一致时直接跳过拼串；
                // 只有值真正变了才按原格式拼 oldSig/sig 字符串，输出与日志文案逐字不变。
                foreach (FieldInfo tf in BaseStatFieldsOf(item.GetType(), item))
                {
                    object v;
                    try { v = FastReflect.FieldAccessor(tf)(item); } catch { continue; }
                    if (v == null || !v.GetType().Name.Contains("BaseStats")) continue;
                    string key = kind + ":" + gid + ":bs_" + tf.Name;
                    BsInnerSpec bspec = BsInnerOf(v.GetType());
                    object[] vals = new object[bspec.Fields.Length];
                    for (int k = 0; k < bspec.Fields.Length; k++)
                    {
                        try { vals[k] = bspec.Getters[k](v); } catch { vals[k] = null; }
                    }
                    object[] prevVals;
                    if (!_groupBsVals.TryGetValue(key, out prevVals) || prevVals == null || prevVals.Length != vals.Length)
                    {
                        _groupBsVals[key] = vals;
                        _groupTraitSig[key] = BuildBsSig(bspec.Fields, vals);
                        continue;
                    }
                    bool eq = true;
                    for (int k = 0; k < vals.Length; k++)
                        if (!object.Equals(prevVals[k], vals[k])) { eq = false; break; }
                    if (eq) continue;
                    string oldSig = BuildBsSig(bspec.Fields, prevVals);
                    string sig = BuildBsSig(bspec.Fields, vals);
                    _groupBsVals[key] = vals;
                    string oldSigRef;
                    if (!_groupTraitSig.TryGetValue(key, out oldSigRef) || oldSigRef != oldSig) _groupTraitSig[key] = sig;
                    else _groupTraitSig[key] = sig;
                    // BaseStats 变化只在群体带标记、或对应编辑器刚操作过时入史；其余只记日志
                    if (!GroupMarked(kind, item) && !(editorGated && editorActive))
                    {
                        LogUnmarked(kind, key, "BaseStats 变化 old=" + oldSig.Substring(0, Math.Min(120, oldSig.Length)));
                        continue;
                    }
                    statsChanged = true;
                }

                if (deltas.Count == 0 && !statsChanged) return;
                string gname = MetaObjName(item);
                EmitGroupEdit(kind, gname, deltas, statsChanged, emitCat, emitId);
            }
            catch (Exception e) { LogUnmarked(kind, "grp-ex:" + e.GetType().Name, e.Message); }
        }

        sealed class BsInnerSpec
        {
            internal FieldInfo[] Fields;
            internal FastReflect.GetDel[] Getters;
        }
        static readonly Dictionary<Type, BsInnerSpec> _bsInnerCache = new Dictionary<Type, BsInnerSpec>();
        static readonly Dictionary<string, object[]> _groupBsVals = new Dictionary<string, object[]>();

        static BsInnerSpec BsInnerOf(Type bt)
        {
            BsInnerSpec sp;
            if (_bsInnerCache.TryGetValue(bt, out sp)) return sp;
            FieldInfo[] all = SafeFields(bt);
            List<FieldInfo> fs = new List<FieldInfo>();
            List<FastReflect.GetDel> gs = new List<FastReflect.GetDel>();
            for (int i = 0; i < all.Length; i++)
            {
                FieldInfo bf = all[i];
                // 与原过滤条件对齐：字符串/原始数值/枚举型字段
                if (!(bf.FieldType == typeof(string) || bf.FieldType.IsPrimitive || bf.FieldType.IsEnum)) continue;
                fs.Add(bf);
                gs.Add(FastReflect.FieldAccessor(bf));
            }
            sp = new BsInnerSpec { Fields = fs.ToArray(), Getters = gs.ToArray() };
            _bsInnerCache[bt] = sp;
            return sp;
        }

        // 按与原循环逐字一致的规则拼签名字符串（仅在首次基线或值变化时调用）
        static string BuildBsSig(FieldInfo[] fields, object[] vals)
        {
            StringBuilder tsb = new StringBuilder();
            for (int k = 0; k < fields.Length; k++)
            {
                object bv = vals[k];
                if (bv == null || !(bv is string || bv.GetType().IsPrimitive || bv.GetType().IsEnum)) continue;
                if (tsb.Length > 0) tsb.Append('\u0001');
                tsb.Append(fields[k].Name).Append('\u0002').Append(bv);
            }
            return tsb.ToString();
        }

        // ---- 群体扫描候选字段缓存（按 Type 一次构建，消除每轮数百次 GetValue 与字符串分配）----
        static readonly Dictionary<Type, FieldInfo[]> _srcFieldCandCache = new Dictionary<Type, FieldInfo[]>();
        static readonly Dictionary<Type, FieldInfo[]> _contentFieldsCache = new Dictionary<Type, FieldInfo[]>();
        static readonly Dictionary<Type, FieldInfo[]> _bsFieldsCache = new Dictionary<Type, FieldInfo[]>();

        static FieldInfo[] CandidateSourceFields(Type t, object sample)
        {
            FieldInfo[] arr;
            if (_srcFieldCandCache.TryGetValue(t, out arr)) return arr;
            HashSet<FieldInfo> set = new HashSet<FieldInfo>();
            FieldInfo[] all = SafeFields(t);
            for (int i = 0; i < all.Length; i++)
            {
                FieldInfo df = all[i];
                string fn = df.Name;
                string dtn = df.FieldType.Name;
                if (fn == "data" || fn == "_data" || df.FieldType.IsGenericParameter || df.FieldType == typeof(object) ||
                    dtn.IndexOf("Data", StringComparison.Ordinal) >= 0 ||
                    dtn.IndexOf("Container", StringComparison.Ordinal) >= 0)
                    set.Add(df);
            }
            // 首次遇到该类型时用运行时类型全量核对一遍，把元数据命名没覆盖到的字段也并进来
            if (sample != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    FieldInfo df = all[i];
                    if (set.Contains(df)) continue;
                    object dv;
                    try { dv = df.GetValue(sample); } catch { continue; }
                    if (dv == null) continue;
                    string dn = dv.GetType().Name;
                    if (dn.IndexOf("Data", StringComparison.Ordinal) >= 0 ||
                        dn.IndexOf("TraitsContainer", StringComparison.Ordinal) >= 0 ||
                        dn.IndexOf("DecisionContainer", StringComparison.Ordinal) >= 0 ||
                        dn.IndexOf("SpellContainer", StringComparison.Ordinal) >= 0)
                        set.Add(df);
                }
            }
            List<FieldInfo> list = new List<FieldInfo>();
            for (int i = 0; i < all.Length; i++) if (set.Contains(all[i])) list.Add(all[i]);
            arr = list.ToArray();
            _srcFieldCandCache[t] = arr;
            return arr;
        }

        static FieldInfo[] ContentFieldsOf(Type srcType)
        {
            FieldInfo[] arr;
            if (_contentFieldsCache.TryGetValue(srcType, out arr)) return arr;
            List<FieldInfo> list = new List<FieldInfo>();
            foreach (FieldInfo tf in SafeFields(srcType))
                if (IsGroupContentField(tf.Name)) list.Add(tf);
            arr = list.ToArray();
            _contentFieldsCache[srcType] = arr;
            return arr;
        }

        static FieldInfo[] BaseStatFieldsOf(Type t, object sample)
        {
            FieldInfo[] arr;
            if (_bsFieldsCache.TryGetValue(t, out arr)) return arr;
            HashSet<FieldInfo> set = new HashSet<FieldInfo>();
            FieldInfo[] all = SafeFields(t);
            for (int i = 0; i < all.Length; i++)
            {
                FieldInfo tf = all[i];
                if (tf.FieldType.Name.IndexOf("BaseStats", StringComparison.Ordinal) >= 0) { set.Add(tf); continue; }
                if (sample != null)
                {
                    object v;
                    try { v = tf.GetValue(sample); } catch { continue; }
                    if (v != null && v.GetType().Name.Contains("BaseStats")) set.Add(tf);
                }
            }
            List<FieldInfo> list = new List<FieldInfo>();
            for (int i = 0; i < all.Length; i++) if (set.Contains(all[i])) list.Add(all[i]);
            arr = list.ToArray();
            _bsFieldsCache[t] = arr;
            return arr;
        }

        /// <summary>群体上值得入史的「内容字段」：特质 / 教义 / 法术 / 仪式。
        /// 成员（cities/kingdoms）、命名数据、题材列表都不算——那些会自然增长。</summary>
        static bool IsGroupContentField(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            if (n == "traits" || n == "saved_traits" || n == "saved_actor_birth_traits") return true;
            // 所有 `saved_*` 都是持久化层（saved_traits / saved_actor_birth_traits / saved_chromosome_data…），
            // 编辑器的写入最终都落在这里。
            if (n.StartsWith("saved_")) return true;
            // clan_traits / culture_traits / religion_traits 这类带前缀的也要认；
            // 但 `_traits_town_plan_zones`（城镇规划区域）会自然变动，排除掉。
            if (n.IndexOf("trait", StringComparison.Ordinal) >= 0 && n.IndexOf("town_plan", StringComparison.Ordinal) < 0) return true;
            if (n.IndexOf("decisions", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("spells", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("rites", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // 群体结构诊断导出：每 kind 每 45 秒一行，最多 8 行。
        // **列出全部字段（含 null）**——之前只列「可枚举且非空」的字段，结果 `saved_traits` 为 null 时
        // 连字段名都看不到，误判成「没有这个字段」。改成这样能直接看出：字段在不在、是不是 null。
        static readonly Dictionary<string, float> _groupDumpAt = new Dictionary<string, float>();
        static readonly Dictionary<string, int> _groupDumpN = new Dictionary<string, int>();
        static bool _diagOn;
        static float _diagCheckedAt = -999f;
        /// <summary>`_diag.on` 开关（5 秒缓存，别每次扫描都发一次文件系统调用）。</summary>
        internal static bool DiagOn()
        {
            float t = UnityEngine.Time.realtimeSinceStartup;
            if (t - _diagCheckedAt < 5f) return _diagOn;
            _diagCheckedAt = t;
            try
            {
                _diagOn = !string.IsNullOrEmpty(RootDir) && File.Exists(Path.Combine(RootDir, "_diag.on"));
            }
            catch { _diagOn = false; }
            return _diagOn;
        }

        static void DumpGroupOnce(string kind, object item, List<object> srcs)
        {
            try
            {
                if (!DiagOn() && !CfgBool("debug_log")) return;
                float now = UnityEngine.Time.realtimeSinceStartup;
                float last;
                int n;
                _groupDumpN.TryGetValue(kind, out n);
                if (n >= 8) return;
                if (_groupDumpAt.TryGetValue(kind, out last) && now - last < 45f) return;
                _groupDumpAt[kind] = now;
                _groupDumpN[kind] = n + 1;

                StringBuilder b = new StringBuilder("[ChronicleClaw] dump#" + (n + 1) + " " + kind +
                                                    " item=" + item.GetType().Name);
                // getTraits() 是群体特质的正路读口，单独报一下：null / 元素数 / 类型
                try
                {
                    object lt = GameBridge.Call(item, "getTraits");
                    if (lt == null) b.Append(" | getTraits=null");
                    else
                    {
                        IEnumerable le = lt as IEnumerable;
                        int lc = -1;
                        if (le != null)
                        {
                            lc = 0;
                            foreach (object o in le) { if (o == null || lc > 200) break; lc++; }
                        }
                        b.Append(" | getTraits=").Append(lt.GetType().Name).Append(':').Append(lc);
                    }
                }
                catch (Exception ex) { b.Append(" | getTraits=EX:").Append(ex.GetType().Name); }
                for (int i = 0; i < srcs.Count; i++)
                {
                    object s = srcs[i];
                    b.Append(" | src").Append(i).Append('=').Append(s.GetType().Name).Append(':');
                    int guard = 0;
                    foreach (FieldInfo f in SafeFields(s.GetType()))
                    {
                        if (guard++ > 120) break;
                        string tn;
                        try { tn = f.FieldType.Name; } catch { tn = "?"; }
                        object v = null;
                        try { v = f.GetValue(s); } catch { }
                        string val;
                        if (v == null) val = "null";
                        else if (v is string) val = "str";
                        else
                        {
                            IEnumerable ie = v as IEnumerable;
                            if (ie != null)
                            {
                                int c = 0;
                                try { foreach (object o in ie) { if (o == null || c > 40) break; c++; } } catch { }
                                val = c.ToString();
                            }
                            else val = tn;
                        }
                        b.Append(' ').Append(f.Name).Append('<').Append(tn).Append(">=").Append(val);
                    }
                }
                Debug.Log(b.ToString());
            }
            catch { }
        }

        /// <summary>把一串 id（string 或资产对象）追进签名。哈希 id（既没有真名、id 又是数字）直接丢掉——
        /// 那些是染色体/容器里的无 id 元素，每次扫描都不一样，留着会让签名永远"在变"。</summary>
        static bool AppendIds(IEnumerable src, string tag, StringBuilder sb, ref bool marked)
        {
            if (src == null || src is string) return false;
            bool any = false;
            int guard = 0;
            foreach (object el in src)
            {
                if (el == null || guard++ > 400) break;
                string id, n;
                string s = el as string;
                if (s != null) { id = s; n = GameBridge.TraitNameById(s); }
                else
                {
                    id = GameBridge.AssetId(el);
                    n = GameBridge.AssetName(el);
                    if (string.IsNullOrEmpty(n) || IsDigits(n))
                    {
                        object md = GameBridge.Call(el, "getMetaData");
                        if (md != null) n = GameBridge.Str(md, "name", n);
                    }
                }
                // 既没有真名、id 又是纯数字 = 拿 GetHashCode 顶上的哈希 id，丢
                if (IsDigits(id) && (string.IsNullOrEmpty(n) || IsDigits(n))) continue;
                any = true;
                if (string.IsNullOrEmpty(n) || IsDigits(n)) n = id;
                if (IsEditorMarker(id, n)) marked = true;
                if (sb.Length > 0) sb.Append('\u0001');
                sb.Append(tag).Append('\u0003').Append(id).Append('\u0002').Append(n);
            }
            return any;
        }

        /// <summary>把一个字段值解成集合：本身是 IEnumerable 就用；否则往里找一层（SpellHolder 这类容器）。</summary>
        static readonly Dictionary<Type, FastReflect.GetDel[]> _enumInnerGettersCache = new Dictionary<Type, FastReflect.GetDel[]>();

        static IEnumerable EnumerableOf(object v)
        {
            if (v == null || v is string) return null;
            IEnumerable direct = v as IEnumerable;
            if (direct != null) return direct;
            try
            {
                Type vt = v.GetType();
                FastReflect.GetDel[] gs;
                if (!_enumInnerGettersCache.TryGetValue(vt, out gs))
                {
                    List<FastReflect.GetDel> list = new List<FastReflect.GetDel>();
                    foreach (FieldInfo f in SafeFields(vt))
                    {
                        string fn = f.FieldType.Name;
                        if (f.FieldType == typeof(string) || (!fn.Contains("Enumerable")
                            && !(fn.StartsWith("List") || fn.StartsWith("HashSet") || fn.StartsWith("Dictionary")))) continue;
                        try { list.Add(FastReflect.FieldAccessor(f)); } catch { }
                    }
                    gs = list.ToArray();
                    _enumInnerGettersCache[vt] = gs;
                }
                for (int i = 0; i < gs.Length; i++)
                {
                    object inner;
                    try { inner = gs[i](v); } catch { continue; }
                    IEnumerable ie = inner as IEnumerable;
                    if (ie != null && !(ie is string)) return ie;
                }
            }
            catch { }
            return null;
        }

        /// <summary>群体刚出现后的 8 秒内是「填充期」：字段从无到有是游戏在建它，不是神的手术。
        /// 实测填充发生在建组后 1~2 个 tick（≤3 秒），给太长会把作者刚进世界就做的编辑吞掉。</summary>
        static bool IsGroupInGrace(string kind, string gid)
        {
            float seen;
            if (!_groupFirstSeen.TryGetValue(kind + ":" + gid, out seen)) return false;
            return UnityEngine.Time.realtimeSinceStartup - seen < 8f;
        }

        /// <summary>一次群体差分里的「一条变化」：哪个字段、加了什么、去了什么。
        /// 不直接落笔 —— 同一个群体一次编辑常常同时动教义/法术/特质，
        /// 收集起来最后合成一句话（见 `EmitGroupEdit`），否则一次编辑会拆成 2~3 行。</summary>
        class GroupDelta
        {
            public string Field;
            public List<string> Adds = new List<string>();
            public List<string> Dels = new List<string>();
            public GroupDelta(string f) { Field = f; }
        }

        sealed class GrpElSeg { internal string seg; internal bool marked; }
        sealed class RefEqObjComparer : IEqualityComparer<object>
        {
            public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
            public int GetHashCode(object obj) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj); }
        }
        static readonly Dictionary<string, GrpElSeg> _grpElStrCache = new Dictionary<string, GrpElSeg>(StringComparer.Ordinal);
        static readonly Dictionary<object, GrpElSeg> _grpElObjCache = new Dictionary<object, GrpElSeg>(new RefEqObjComparer());
        static int _grpElLocVer = -1;

        static GrpElSeg BuildGrpElSeg(string id, string n)
        {
            if (string.IsNullOrEmpty(n)) n = id;
            return new GrpElSeg { seg = id + "\u0002" + n, marked = IsEditorMarker(id, n) };
        }

        static GroupDelta DiffOneGroupList(string kind, string gid, object item, string gname, string key, string fieldName, IEnumerable tc,
            bool editorGated = false, bool editorActive = false)
        {
            try
            {
                // 「内容字段」= 特质/教义/法术/性状——这些是编辑器改出来的，
                // 靠成员流动、命名数据变化不会自然产生，所以不做标记门控。
                // （成员 cities/kingdoms、_onomastics_data 这类仍走诊断，避免刷屏）
                bool contentField =
                    fieldName.IndexOf("saved_traits", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fieldName.IndexOf("traits", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fieldName.IndexOf("decisions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fieldName.IndexOf("spells", StringComparison.OrdinalIgnoreCase) >= 0;

                int lvNow = GameBridge.LocCacheVersion;
                if (lvNow != _grpElLocVer)
                {
                    _grpElStrCache.Clear();
                    _grpElObjCache.Clear();
                    _grpElLocVer = lvNow;
                }

                StringBuilder tsb = new StringBuilder();
                bool marked = false;
                int guard = 0;
                foreach (object el in tc)
                {
                    if (el == null || guard++ > 300) break;

                    GrpElSeg info = null;
                    string sid = el as string;
                    if (sid != null)
                    {
                        if (!_grpElStrCache.TryGetValue(sid, out info))
                        {
                            info = BuildGrpElSeg(sid, GameBridge.TraitNameById(sid));
                            _grpElStrCache[sid] = info;
                        }
                    }
                    else
                    {
                        bool staticAsset = false;
                        try { staticAsset = GameBridge.Call(el, "getMetaData") == null; } catch { staticAsset = false; }
                        if (staticAsset) _grpElObjCache.TryGetValue(el, out info);
                        if (info == null)
                        {
                            string id = GameBridge.AssetId(el);
                            if (string.IsNullOrEmpty(id)) id = el.GetHashCode().ToString();
                            string n = GameBridge.AssetName(el);
                            try { if (string.IsNullOrEmpty(n) || IsDigits(n)) { object md = GameBridge.Call(el, "getMetaData"); if (md != null) n = GameBridge.Str(md, "name", n); } } catch { }
                            info = BuildGrpElSeg(id, n);
                            if (staticAsset) _grpElObjCache[el] = info;
                        }
                    }
                    if (info.marked) marked = true;
                    if (tsb.Length > 0) tsb.Append('\u0001');
                    tsb.Append(info.seg);
                }
                string sig = tsb.ToString();
                string oldSig;
                bool fresh = !_groupTraitSig.TryGetValue(key, out oldSig);
                if (fresh) oldSig = "";
                if (sig == oldSig) { _groupTraitSig[key] = sig; return null; }
                bool inGrace = IsGroupInGrace(kind, gid);
                _groupTraitSig[key] = sig;

                // 三种情况都不记，当作「基线」：
                // ① 这一轮第一次见到这个字段（新建群体正在被游戏填充）
                // ② 宽限期内、且是从「空」被填成有内容（同上，只是字段晚一步出现）
                if (fresh && inGrace) return null;
                if (inGrace && string.IsNullOrEmpty(oldSig)) return null;

                // 王国特质会随游戏内事件自然增减；只有王国编辑器窗口刚操作过，或带编辑器标记时才落笔。
                if (editorGated && !editorActive && !marked)
                {
                    LogUnmarked(kind, key, fieldName + " 非编辑器窗口变化 +[" + DiffBrief(oldSig, sig, true) + "] -[" + DiffBrief(oldSig, sig, false) + "]");
                    return null;
                }

                if (!marked && !contentField)
                {
                    LogUnmarked(kind, key, fieldName + " 变化 +[" + DiffBrief(oldSig, sig, true) + "] -[" + DiffBrief(oldSig, sig, false) + "]");
                    return null;
                }
                List<string> adds = new List<string>(), dels = new List<string>();
                foreach (string s in SetOf(sig)) if (!SetOf(oldSig).Contains(s)) { int q = s.IndexOf('\u0002'); adds.Add(s.Substring(q + 1)); }
                foreach (string s in SetOf(oldSig)) if (!SetOf(sig).Contains(s)) { int q = s.IndexOf('\u0002'); dels.Add(s.Substring(q + 1)); }
                adds = Dedup(adds); dels = Dedup(dels);
                if (adds.Count == 0 && dels.Count == 0) return null;

                // 这里**不落笔**：把变化交回 DiffGroupTraitsOf，等这轮扫完再合成一句
                // （同一次编辑常常同时动教义/法术/特质，各发一条会拆成 2~3 行）。
                GroupDelta d = new GroupDelta(fieldName);
                d.Adds = adds; d.Dels = dels;
                return d;
            }
            catch { }
            return null;
        }

        /// <summary>把一次群体差分收集到的所有变化合成**一句**：
        /// 「神改写 宗教「Naism」，定「施肥中」为教义，授「spawn_vegetation」之术，赋「神圣洞察」之性。」
        /// 按类别排序（教义→法术→仪式→特质），跨字段同名去重，每类最多列 8 项。</summary>
        static void EmitGroupEdit(string kind, string gname, List<GroupDelta> deltas, bool stats,
            string emitCat = "group", string emitId = null)
        {
            if ((deltas == null || deltas.Count == 0) && !stats) return;
            string label = GroupLabel(kind);
            StringBuilder sb = new StringBuilder("神改写 ").Append(label).Append("「").Append(gname).Append("」");
            AppendCat(sb, deltas, 0, "，定", "，废", "为教义");
            AppendCat(sb, deltas, 1, "，授", "，收", "之术");
            AppendCat(sb, deltas, 2, "，立", "，废", "为仪");
            AppendCat(sb, deltas, 3, "，赋", "，去", "之性");
            if (stats) sb.Append("，改其性分");
            sb.Append("。");
            Emit(string.IsNullOrEmpty(emitCat) ? "group" : emitCat,
                 string.IsNullOrEmpty(emitId) ? kind + "_traits" : emitId,
                 sb.ToString(), true);
        }

        static string GroupLabel(string kind)
        {
            if (kind == "kingdom") return "王国";
            return GroupFields.ContainsKey(kind) ? GroupFields[kind] : kind;
        }

        /// <summary>字段 → 类别：0 教义（decisions）1 法术（spells）2 仪式（rites）3 特质/其余。</summary>
        static int FieldCat(string field)
        {
            if (string.IsNullOrEmpty(field)) return 3;
            string n = field.ToLowerInvariant();
            if (n.IndexOf("decisions", StringComparison.Ordinal) >= 0) return 0;
            if (n.IndexOf("spells", StringComparison.Ordinal) >= 0) return 1;
            if (n.IndexOf("rites", StringComparison.Ordinal) >= 0) return 2;
            return 3;
        }

        /// <summary>把某一类别的「增/减」合并成一个分句。跨字段按名字去重
        /// （`getTraits()` 与 `saved_traits` 常常给同一批特质）。</summary>
        static void AppendCat(StringBuilder sb, List<GroupDelta> ds, int cat, string addVerb, string delVerb, string tail)
        {
            if (ds == null || ds.Count == 0) return;
            List<string> adds = new List<string>(), dels = new List<string>();
            HashSet<string> seenA = new HashSet<string>(), seenD = new HashSet<string>();
            for (int i = 0; i < ds.Count; i++)
            {
                if (FieldCat(ds[i].Field) != cat) continue;
                for (int j = 0; j < ds[i].Adds.Count; j++) if (seenA.Add(ds[i].Adds[j])) adds.Add(ds[i].Adds[j]);
                for (int j = 0; j < ds[i].Dels.Count; j++) if (seenD.Add(ds[i].Dels[j])) dels.Add(ds[i].Dels[j]);
            }
            if (adds.Count > 0) sb.Append(addVerb).Append(Quoted(adds)).Append(tail);
            if (dels.Count > 0) sb.Append(delVerb).Append(Quoted(dels));
        }

        /// <summary>把名字表排成「「a」「b」…等 N 项」。一次编辑动几十项时别把整页塞满。</summary>
        static string Quoted(List<string> xs, int max = 8)
        {
            if (xs == null || xs.Count == 0) return "";
            StringBuilder b = new StringBuilder();
            int n = xs.Count < max ? xs.Count : max;
            for (int i = 0; i < n; i++) b.Append("「").Append(xs[i]).Append("」");
            if (xs.Count > max) b.Append("…等 ").Append(xs.Count).Append(" 项");
            return b.ToString();
        }

        static List<string> Dedup(List<string> xs)
        {
            if (xs == null || xs.Count <= 1) return xs;
            HashSet<string> seen = new HashSet<string>();
            List<string> r = new List<string>();
            for (int i = 0; i < xs.Count; i++)
                if (!string.IsNullOrEmpty(xs[i]) && seen.Add(xs[i])) r.Add(xs[i]);
            return r;
        }

        static string DiffBrief(string oldSig, string sig, bool adds)
        {
            List<string> r = new List<string>();
            foreach (string s in SetOf(sig)) if (!SetOf(oldSig).Contains(s) && adds) { int q = s.IndexOf('\u0002'); r.Add(s.Substring(q + 1)); }
            foreach (string s in SetOf(oldSig)) if (!SetOf(sig).Contains(s) && !adds) { int q = s.IndexOf('\u0002'); r.Add(s.Substring(q + 1)); }
            return string.Join(",", r.ToArray());
        }

        static Dictionary<string, float> _unmarkedLog = new Dictionary<string, float>();
        static void LogUnmarked(string kind, string key, string what)
        {
            // 只有放了 `ChronicleClaws\_diag.on` 才写：这些是「看见了但没入史」的排查信息，
            // 平时留着只会把 Player.log 刷满（改稿前实测一次运行几百行）。
            if (!DiagOn() && !CfgBool("debug_log")) return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            float last;
            if (_unmarkedLog.TryGetValue(key, out last) && now - last < 30f) return;
            _unmarkedLog[key] = now;
            Debug.Log("[ChronicleClaw] 诊断 " + kind + " 无标记变化 " + key + " " + what);
        }

        // 群体内容抽样：教义/习俗清单要列进「志」，同时用它判「被神改过」。
        // 每群 10 秒一次即可——内容不会逐帧变，扫太勤纯烧反射。
        static readonly Dictionary<string, float> _groupContentAt = new Dictionary<string, float>();

        static void ScanGroupContent(string kind, string gid, object item)
        {
            try
            {
                string k = kind + ":" + gid;
                float now = UnityEngine.Time.realtimeSinceStartup;
                float last;
                if (_groupContentAt.TryGetValue(k, out last) && now - last < 10f) return;
                _groupContentAt[k] = now;

                List<string> names = new List<string>();
                bool marked = false;
                // 正路：getTraits()（活数据）
                IEnumerable live = EnumerableOf(GameBridge.Call(item, "getTraits"));
                CollectTraitNames(live, names, ref marked);
                // 持久化层：data.saved_traits 是 id 列表，要反查名字
                object d = GameBridge.DataOf(item);
                if (d != null && !ReferenceEquals(d, item))
                {
                    IEnumerable saved = EnumerableOf(GameBridge.Get(d, "saved_traits"));
                    CollectTraitNames(saved, names, ref marked);
                }
                if (names.Count > 0)
                {
                    if (names.Count > 10) names.RemoveRange(10, names.Count - 10);
                    Registry.SetGroupTraits(kind, gid, string.Join("、", names.ToArray()));
                }
                if (marked) Registry.MarkKept(kind, gid);
            }
            catch { }
        }

        static void CollectTraitNames(IEnumerable src, List<string> into, ref bool marked)
        {
            if (src == null) return;
            int guard = 0;
            foreach (object el in src)
            {
                if (el == null || guard++ > 60) break;
                string id, n;
                if (el is string)
                {
                    id = (string)el;
                    n = GameBridge.TraitNameById(id);
                }
                else
                {
                    id = GameBridge.AssetId(el);
                    n = GameBridge.AssetName(el);
                    try { if (string.IsNullOrEmpty(n) || IsDigits(n)) { object md = GameBridge.Call(el, "getMetaData"); if (md != null) n = GameBridge.Str(md, "name", n); } } catch { }
                }
                if (IsEditorMarker(id, n)) marked = true;
                if (string.IsNullOrEmpty(n) || IsDigits(n)) n = id;
                n = GameBridge.FixMojibake(n);
                if (GameBridge.IsGarbled(n)) continue;   // 还原不回来的乱码不往书里写
                if (!string.IsNullOrEmpty(n) && !into.Contains(n)) into.Add(n);
            }
        }

        /// <summary>群体是否带编辑器标记：扫它全部集合字段的元素名。</summary>
        static bool GroupMarked(string kind, object item)        {
            try
            {
                foreach (FieldInfo tf in SafeFields(item.GetType()))
                {
                    IEnumerable tc = EnumerableOf(tf.GetValue(item));
                    if (tc == null) continue;
                    int guard = 0;
                    foreach (object el in tc)
                    {
                        if (el == null || guard++ > 300) break;
                        string n = GameBridge.AssetName(el);
                        try { if (string.IsNullOrEmpty(n) || IsDigits(n)) { object md = GameBridge.Call(el, "getMetaData"); if (md != null) n = GameBridge.Str(md, "name", n); } } catch { }
                        string eid = el as string;
                        if (eid == null) eid = GameBridge.AssetId(el);
                        if (IsEditorMarker(eid, n)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        // ---------- 神鉴：把游戏里现成的文字/数据读进来 ----------
        // 王国/城市/氏族/宗教/文化/语言在游戏窗口里都有一大堆字段（格言、描述句、创立者、性格…）。
        // 这里只做只读反射，读不到就留空，界面自动不显示那一行。

        static readonly Dictionary<string, string> SpeciesCn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"human","人类"},{"elf","精灵"},{"orc","兽人"},{"dwarf","矮人"},{"bandit","强盗"},
            {"zombie","僵尸"},{"skeleton","骷髅"},{"crab","螃蟹"},{"crabzilla","蟹斯拉"},
            {"cat","猫"},{"dog","狗"},{"wolf","狼"},{"sheep","绵羊"},{"chicken","鸡"},{"chicken_big","大鸡"},
            {"bear","熊"},{"fox","狐狸"},{"rabbit","兔子"},{"deer","鹿"},{"penguin","企鹅"},
            {"piranha","食人鱼"},{"rhino","犀牛"},{"frog","青蛙"},{"snake","蛇"},{"monkey","猴子"},
            {"dragon","龙"},{"fairy","仙灵"},{"demon","恶魔"},{"angel","天使"},{"cow","牛"},{"goat","山羊"}
        };

        static string PrettySpecies(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Trim();
            string cn;
            if (SpeciesCn.TryGetValue(t, out cn)) return cn;
            return t;
        }

        static string SafeCallStr(object o, string method)
        {
            try { object v = GameBridge.Call(o, method); return v == null ? "" : v.ToString().Trim(); } catch { return ""; }
        }

        static string SafeCallInt(object o, string method)
        {
            try { object v = GameBridge.Call(o, method); if (v == null) return ""; return Convert.ToInt64(v).ToString(); } catch { return ""; }
        }

        /// <summary>一座城所占的「区」数（区 = 8×8 格）。CityData.zones 是区 id 列表，只数个数。
        /// 2026-12-21 加：国史「疆域」一栏要写格数。</summary>
        static int ZonesOfCity(object city)
        {
            if (city == null) return 0;
            try
            {
                object d = GameBridge.DataOf(city);
                if (d == null) d = city;
                IList zl = GameBridge.Get(d, "zones") as IList;
                return zl == null ? 0 : zl.Count;
            }
            catch { return 0; }
        }

        static void TouchKingdomExtra(object o, long kid)
        {
            if (o == null) return;
            string id = "K:" + kid;
            Registry.SetIf(id, "fd", SafeCallStr(o, "getFoundedDate"));
            Registry.SetIf(id, "age", SafeCallInt(o, "getAge"));
            string sp = SafeCallStr(o, "getSpecies");
            if (sp.Length == 0) sp = GameBridge.DeepStr(o, "original_actor_asset", "");
            Registry.SetIf(id, "sp", PrettySpecies(sp));
            string orig = GameBridge.DeepStr(o, "original_actor_asset", "");
            if (orig.Length > 0) Registry.SetIf(id, "orig", PrettySpecies(orig));
            Registry.SetIf(id, "traits", SafeCallStr(o, "getTraitsAsLocalizedString"));
            Registry.SetIf(id, "ren", SafeCallInt(o, "getRenown"));
            Registry.SetIf(id, "popnow", SafeCallInt(o, "getPopulationTotal"));
            // 疆域：辖城所占区数之和（×64 = 格数）
            try
            {
                IList cl = GameBridge.Get(o, "cities") as IList;
                if (cl != null)
                {
                    int zs = 0;
                    for (int i = 0; i < cl.Count && i < 400; i++) zs += ZonesOfCity(cl[i]);
                    Registry.SetAttr(id, "zones", zs.ToString());
                }
            }
            catch { }
            MetaText.Refresh(id, o, 4f);
        }

        static void TouchCityExtra(object o, long cid)
        {
            if (o == null) return;
            string id = "C:" + cid;
            Registry.SetIf(id, "fd", SafeCallStr(o, "getFoundedDate"));
            Registry.SetIf(id, "age", SafeCallInt(o, "getAge"));
            string sp = SafeCallStr(o, "getSpecies");
            if (sp.Length == 0) sp = GameBridge.DeepStr(o, "original_actor_asset", "");
            Registry.SetIf(id, "sp", PrettySpecies(sp));
            Registry.SetIf(id, "traits", SafeCallStr(o, "getTraitsAsLocalizedString"));
            Registry.SetIf(id, "loy", SafeCallInt(o, "getCachedLoyalty"));
            Registry.SetIf(id, "food", SafeCallInt(o, "getTotalFood"));
            Registry.SetIf(id, "maxpop", SafeCallInt(o, "getPopulationMaximum"));
            Registry.SetIf(id, "ren", SafeCallInt(o, "getRenown"));
            int zc = ZonesOfCity(o);
            if (zc > 0) Registry.SetIf(id, "zones", zc.ToString());
            MetaText.Refresh(id, o, 4f);
        }

        static void TouchGroupExtra(string kind, string gid, object item)
        {
            if (item == null) return;
            string prefix = kind == "religion" ? "R:" : kind == "culture" ? "Cu:" :
                            kind == "language" ? "L:" : "Cl:";
            string id = prefix + gid;

            Registry.SetIf(id, "motto", SafeCallStr(item, "getMotto"));
            Registry.SetIf(id, "fd", SafeCallStr(item, "getFoundedDate"));
            Registry.SetIf(id, "age", SafeCallInt(item, "getAge"));
            string sp = SafeCallStr(item, "getSpecies");
            if (sp.Length == 0) sp = GameBridge.DeepStr(item, "original_actor_asset", "");
            Registry.SetIf(id, "sp", PrettySpecies(sp));
            Registry.SetIf(id, "ren", SafeCallInt(item, "getRenown"));

            string cn = GameBridge.DeepStr(item, "creator_name", "");
            if (cn.Length == 0) cn = GameBridge.DeepStr(item, "founder_actor_name", "");
            Registry.SetIf(id, "creator", cn);
            string cc = GameBridge.DeepStr(item, "creator_city_name", "");
            if (cc.Length == 0) cc = GameBridge.DeepStr(item, "founder_city_name", "");
            Registry.SetIf(id, "ccity", cc);
            string ck = GameBridge.DeepStr(item, "creator_kingdom_name", "");
            if (ck.Length == 0) ck = GameBridge.DeepStr(item, "founder_kingdom_name", "");
            Registry.SetIf(id, "ckingdom", ck);
            Registry.SetIf(id, "cclan", GameBridge.DeepStr(item, "creator_clan_name", ""));

            int books = GameBridge.DeepInt(item, "books_written", -1);
            if (books >= 0) Registry.SetIf(id, "books", books.ToString());
            if (kind == "language")
            {
                // 2026-12-21：言者数改走「设值 + 刷峰值」（pky_speakers），群体纪略写「极盛时言者 N 人（第 Y 年）」用
                int spk;
                if (int.TryParse(SafeCallInt(item, "getSpeakersNew"), out spk) && spk >= 0)
                    Registry.SetAttrBump(id, "speakers", spk);
            }

            Registry.Row r = Registry.Find(id);
            if (r != null && r.Keep) MetaText.Refresh(id, item, 8f);
        }

        // ---------- 战争起止 ----------
        // 参考 mod「Chronicle」用的是 World.world.wars + war.main_attacker/main_defender（返回 Kingdom），
        // 但我们这版游戏（probe 实测）里没有 War 包装类，只有 WarData：
        //   WarData.main_attacker / main_defender 是 **Int64（王国 id）**
        //   WarData.war_type                     是战争类型 id（spite = 向全世界宣战）
        //   WarData.winner                       结束方：Nobody(0) 表示还在打
        // 所以先把 id 映射回 Kingdom，再走 IsRealm 判定。取不到就退回老的字段扫描。

        static Dictionary<string, string> _wars = new Dictionary<string, string>();
        // 2026-12-21 修：旧代码用 `_wars.Count == 0` 当「第一次调用 → 记基线」。
        // 世界开局没有战事时 _wars 始终是空的 → 世上头一场战争也被当成「开局基线」吞掉，
        // war_start 永远不落条（line_26 实测：Lore 对 Axe Of Zek Ren 开战，只留下 war_end）。
        // 改成显式的「已做过基线」标记。
        static bool _warsInit;

        /// <summary>按 id 找王国对象（战争里存的是 id，不是引用）。</summary>
        static object KingdomById(long id)
        {
            IList ks = GameBridge.GetList("kingdoms", "Kingdom");
            if (ks == null) return null;
            int guard = 0;
            for (int i = 0; i < ks.Count && guard < 500; i++, guard++)
            {
                object k = null;
                try { k = ks[i]; } catch { }
                if (k == null) continue;
                if (IdOf(k, i) == id) return k;
            }
            return null;
        }

        /// <summary>人物指标采样：门槛（击杀/等级）要用，历史上从未采过。
        /// 只采有真名的单位（无名的野怪进不了列传，采了也是噪音）。</summary>
        static void SampleActors()
        {
            IList list = GameBridge.GetUnitList();
            if (list == null) return;
            // 旧逻辑只看死亡表前 300 个（cap=unit_cap），国王/名人常排在 300 名之后 → 永远采不到。
            // 现在先按 id 判断「是否上过史」（便宜），命中才做重活；整张表上限 6000 防超大世界卡顿。
            if (_knownUids.Count == 0)
            {
                // 读档续写同线 / 基线时单位表尚未就绪 → 都没登记上时在这里补种，每 8 秒试一次
                float nowS = UnityEngine.Time.realtimeSinceStartup;
                if (nowS - _seedTryAt > 8f) { _seedTryAt = nowS; SeedNotableActors(); }
                if (_knownUids.Count == 0) return;
            }
            int total = Math.Min(list.Count, 6000);
            int sampled = 0;
            for (int i = 0; i < total; i++)
            {
                object u = null;
                try { u = list[i]; } catch { }
                if (u == null) continue;
                long ak = ActorKey(u);
                string uid = ak.ToString();
                if (!_knownUids.Contains(uid)) continue;
                string nm = ActorRealName(u);
                if (string.IsNullOrEmpty(nm)) continue;
                object d = GameBridge.Get(u, "data");
                int kills = d == null ? -1 : GameBridge.Int(d, "kills", -1);
                if (kills < 0) kills = GameBridge.Int(u, "kills", -1);
                // ActorData 里确实有 `level`（设计定稿 §10.4 的 notable_level 之前一直没用上）
                int level = d == null ? -1 : GameBridge.Int(d, "level", -1);
                int px, py;
                PosOf(u, out px, out py);
                string role = ActorRoleOf(u, d);
                Registry.TouchActor(uid, nm, role, kills, level, px, py);
                TouchActorExtra(uid, u, d, role);
                if (_actorProbed.Add(uid))
                    Debug.Log("[ChronicleClaw] actor probe U:" + uid + " " + nm + " · " + role +
                              " · age=" + SafeCallInt(u, "getAge") + " · sex=" + (CallBool(u, "isSexFemale") ? "F" : "M") +
                              " · quote=" + (MetaText.UnitQuote(u).Length > 0 ? "有" : "无"));
                sampled++;
            }
        }

        static readonly HashSet<string> _actorProbed = new HashSet<string>();
        static float _seedTryAt = -999f;

        /// <summary>基线时把「当世的贵人」先登记进神鉴：在位的国王、城主、军团长。
        /// 没有这一步，世界载入后要到第一次 king_new 才有 U: 档案（此前神鉴人物永远空着）。</summary>
        static void SeedNotableActors()
        {
            IList list = GameBridge.GetUnitList();
            if (list == null) { Debug.Log("[ChronicleClaw] seed scan · 单位表为空"); return; }
            int total = Math.Min(list.Count, 6000);
            int seeded = 0;
            int kings = 0, leaders = 0;
            for (int i = 0; i < total && seeded < 80; i++)
            {
                object u = null;
                try { u = list[i]; } catch { }
                if (u == null) continue;
                object d = GameBridge.Get(u, "data");
                string role = ActorRoleOf(u, d);
                if (role != "国王" && role != "城主" && role != "军团长") continue;
                string nm = ActorRealName(u);
                if (string.IsNullOrEmpty(nm)) continue;
                string uid = ActorKey(u).ToString();
                if (!_knownUids.Add(uid)) continue;
                int kills = d == null ? -1 : GameBridge.Int(d, "kills", -1);
                int level = d == null ? -1 : GameBridge.Int(d, "level", -1);
                int px, py;
                PosOf(u, out px, out py);
                Registry.TouchActor(uid, nm, role, kills, level, px, py);
                TouchActorExtra(uid, u, d, role);
                _actorProbed.Add(uid);
                if (DiagOn()) Debug.Log("[ChronicleClaw] seed actor U:" + uid + " " + nm + " · " + role);
                if (role == "国王") kings++; else if (role == "城主") leaders++;
                seeded++;
            }
            // 只在诊断开关下写：没有王国的世界每 8 秒重试一次，以前这行会把 Player.log 刷满（2026-12-21）
            if (DiagOn())
                Debug.Log("[ChronicleClaw] seed scan · 单位 " + total + " · 贵人 " + seeded + "（王 " + kings + " / 城主 " + leaders + "）");
            if (seeded > 0) Registry.Save();
        }

        static readonly Dictionary<string, float> _quoteAt = new Dictionary<string, float>();

        static bool CallBool(object o, string method)
        {
            try { object v = GameBridge.Call(o, method); return v is bool && (bool)v; } catch { return false; }
        }

        static string ActorRoleOf(object u, object d)
        {
            try
            {
                if (CallBool(u, "isKing")) return "国王";
                if (CallBool(u, "isCityLeader")) return "城主";
                if (CallBool(u, "get_is_army_captain")) return "军团长";
            }
            catch { }
            string prof = d == null ? "" : GameBridge.Str(d, "profession", "");
            switch (prof)
            {
                case "King": return "国王";
                case "Leader": return "城主";
                case "Warrior": return "战士";
                case "Citizen": return "市民";
                case "Nothing": return "无业者";
                case "Unit": return "平民";
                default: return prof.Length > 0 ? prof : "平民";
            }
        }

        static string RowName(string key)
        {
            Registry.Row r = Registry.Find(key);
            return r == null ? "" : r.name;
        }

        /// <summary>人物档案扩写：身份、年龄、性别、族类、所属（国/城/氏族/信仰/文化/语言）、
        /// 特质、名望、心境、语录——全部来自游戏现成字段，只读。</summary>
        static void TouchActorExtra(string uid, object u, object d, string role)
        {
            string id = "U:" + uid;
            Registry.SetIf(id, "role", role);
            string age = SafeCallInt(u, "getAge");
            if (age.Length == 0) age = SafeCallInt(u, "get_age");
            Registry.SetIf(id, "age", age);
            string sex = CallBool(u, "isSexFemale") ? "女" : (CallBool(u, "isSexMale") ? "男" : "");
            Registry.SetIf(id, "sex", sex);
            object asset = GameBridge.Get(u, "asset");
            string sid = asset == null ? "" : GameBridge.AssetId(asset);
            string sp = sid.Length > 0 ? SpeciesName(asset, sid) : "";
            if (string.IsNullOrEmpty(sp) || sp == sid) sp = PrettySpecies(sid);
            Registry.SetIf(id, "sp", PrettySpecies(sp));
            if (d != null)
            {
                int kid = GameBridge.Int(d, "civ_kingdom_id", -1);
                if (kid >= 0) { string v = RowName("K:" + kid); if (v.Length > 0) Registry.SetAttr(id, "kingdom", v); }
                int cid = GameBridge.Int(d, "cityID", -1);
                if (cid >= 0) { string v = RowName("C:" + cid); if (v.Length > 0) Registry.SetAttr(id, "city", v); }
                int clid = GameBridge.Int(d, "clan", -1);
                if (clid >= 0) { string v = RowName("Cl:" + clid); if (v.Length > 0) Registry.SetAttr(id, "clan", v); }
                int rid = GameBridge.Int(d, "religion", -1);
                if (rid >= 0) { string v = RowName("R:" + rid); if (v.Length > 0) Registry.SetAttr(id, "religion", v); }
                int cud = GameBridge.Int(d, "culture", -1);
                if (cud >= 0) { string v = RowName("Cu:" + cud); if (v.Length > 0) Registry.SetAttr(id, "culture", v); }
                int lang = GameBridge.Int(d, "language", -1);
                if (lang >= 0) { string v = RowName("L:" + lang); if (v.Length > 0) Registry.SetAttr(id, "language", v); }
                int ren = GameBridge.Int(d, "renown", -1);
                if (ren >= 0) Registry.SetAttr(id, "renown", ren.ToString());
            }
            Registry.SetIf(id, "traits", SafeCallStr(u, "getTraitsAsLocalizedString"));
            Registry.SetIf(id, "happy", SafeCallInt(u, "getHappiness"));
            // 「有趣的生物」指标 + 本族寿命（名人栏目门槛用）
            string ch = SafeCallInt(u, "get_current_children_count");
            if (ch.Length == 0) ch = SafeCallInt(u, "_current_children");
            if (ch.Length > 0) Registry.SetAttr(id, "children", ch);
            if (d != null)
            {
                int money = GameBridge.Int(d, "money", -1);
                if (money >= 0) Registry.SetAttr(id, "money", money.ToString());
            }
            int ageInt = 0;
            int.TryParse(age, out ageInt);
            int life = ActorLifespan(asset, sid, u, ageInt);
            if (life > 0) Registry.SetIf(id, "life", life.ToString());
            // 语录：游戏运行时给单位生成的那句（「……」）——隔一会儿才重抽，别每轮刷版本号
            float now = UnityEngine.Time.realtimeSinceStartup;
            float at;
            if (!_quoteAt.TryGetValue(uid, out at) || now - at > 12f)
            {
                _quoteAt[uid] = now;
                string q = MetaText.UnitQuote(u);
                if (q.Length > 0) Registry.SetAttr(id, "quote", q);
            }
        }

        static readonly Dictionary<string, int> _speciesLife = new Dictionary<string, int>();
        static bool _lifeDiag;

        /// <summary>本族寿命（年）：StatTool.getSecondsLife 的 IL 实证 = asset.base_stats["lifespan"] × 60。</summary>
        static int ActorLifespan(object asset, string sid, object actor, int age)
        {
            if (asset == null) return -1;
            string key = string.IsNullOrEmpty(sid) ? asset.GetHashCode().ToString() : sid;
            int cached;
            if (_speciesLife.TryGetValue(key, out cached) && cached > 0) return cached;
            int life = -1;
            try
            {
                // base_stats 声明在 BaseUnlockableAsset 上（基类是 private/protected 时
                // Type.GetField 找不到继承字段，必须逐基类 DeclaredOnly 找）
                object bs = null;
                Type at = asset.GetType();
                while (at != null && bs == null)
                {
                    FieldInfo bf = at.GetField("base_stats", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (bf != null) bs = bf.GetValue(asset);
                    at = at.BaseType;
                }
                if (bs != null)
                {
                    MethodInfo m = bs.GetType().GetMethod("get", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                        null, new[] { typeof(string) }, null);
                    if (m == null)
                        m = bs.GetType().GetMethod("get_Item", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                            null, new[] { typeof(string) }, null);
                    if (m != null)
                    {
                        object v = m.Invoke(bs, new object[] { "lifespan" });
                        float f = 0f;
                        if (v != null) { try { f = Convert.ToSingle(v); } catch { } }
                        if (f <= 0f)
                        {
                            // 字典可能尚未装配：退回 _stats_list 逐项找 id == "lifespan"
                            FieldInfo lbf = bs.GetType().GetField("_stats_list", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            IEnumerable sl = lbf == null ? null : lbf.GetValue(bs) as IEnumerable;
                            if (sl != null)
                                foreach (object c in sl)
                                {
                                    if (c == null) continue;
                                    string cid = GameBridge.Str(c, "id", "");
                                    if (cid != "lifespan") continue;
                                    object cv = GameBridge.Get(c, "value");
                                    if (cv != null) f = Convert.ToSingle(cv);
                                    break;
                                }
                        }
                        if (f > 0f) life = Math.Max(1, (int)Math.Round(f));
                        if (life <= 0)
                        {
                            // 备选键（本地化表里有 lifespan_male / lifespan_female）
                            string[] alt = { "lifespan_male", "lifespan_female", "max_lifespan", "max_age" };
                            for (int ai = 0; ai < alt.Length && life <= 0; ai++)
                            {
                                try
                                {
                                    object av = m.Invoke(bs, new object[] { alt[ai] });
                                    float af = av == null ? 0f : Convert.ToSingle(av);
                                    if (af > 0f) life = Math.Max(1, (int)Math.Round(af));
                                }
                                catch { }
                            }
                        }
                    }
                }
                // 兜底：游戏自己的 age/lifespan 比例（Actor.getAgeRatio）→ 寿命 = 年龄 / 比例
                if (life <= 0 && actor != null && age > 0)
                {
                    try
                    {
                        object rv = GameBridge.Call(actor, "getAgeRatio");
                        float r = rv == null ? 0f : Convert.ToSingle(rv);
                        if (r > 0.002f)
                        {
                            int est = (int)Math.Round(age / r);
                            if (est >= 1 && est <= 5000) life = est;
                        }
                    }
                    catch { }
                }
                if (!_lifeDiag)
                {
                    _lifeDiag = true;
                    Debug.Log("[ChronicleClaw] lifespan probe · " + key + " · bs=" + (bs != null) + " · life=" + life + " · age=" + age);
                    if (life <= 0 && bs != null)
                    {
                        try
                        {
                            FieldInfo lbf2 = bs.GetType().GetField("_stats_list", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            IEnumerable sl2 = lbf2 == null ? null : lbf2.GetValue(bs) as IEnumerable;
                            string ids = "";
                            if (sl2 != null) foreach (object c in sl2) ids += GameBridge.Str(c, "id", "?") + ",";
                            Debug.Log("[ChronicleClaw] lifespan probe stats: " + ids);
                        }
                        catch (Exception ex2) { Debug.Log("[ChronicleClaw] lifespan probe ex2: " + ex2.Message); }
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_lifeDiag) { _lifeDiag = true; Debug.Log("[ChronicleClaw] lifespan probe 异常: " + ex.Message); }
            }
            if (life > 0) _speciesLife[key] = life;
            return life;
        }

        static long ObjId(object o)
        {
            object v = GameBridge.Get(o, "id");
            if (v != null) { try { return Convert.ToInt64(v); } catch { } }
            v = GameBridge.Call(o, "getID");
            if (v != null) { try { return Convert.ToInt64(v); } catch { } }
            return o.GetHashCode();
        }

        /// <summary>把 main_attacker/main_defender 读出来的东西（Kingdom 引用或 Int64 id）统一成对象。</summary>
        static object AsKingdom(object v)
        {
            if (v == null) return null;
            if (v is int || v is long || v is short) { try { return KingdomById(Convert.ToInt64(v)); } catch { return null; } }
            return v;
        }

        /// <summary>老兜底：按字段类型扫 War 上的 Kingdom 字段拼双方名。</summary>
        static string WarPair(object w, out string key)
        {
            key = null;
            if (w == null) return null;
            List<string> names = new List<string>();
            Type t = w.GetType();
            while (t != null)
            {
                foreach (FieldInfo f in SafeFields(t))
                {
                    if (f.FieldType.Name.IndexOf("Kingdom", StringComparison.Ordinal) < 0) continue;
                    object k = null;
                    try { k = f.GetValue(w); } catch { }
                    if (k == null) continue;
                    if (!GameBridge.IsRealm(k)) continue;
                    object md = GameBridge.Call(k, "getMetaData");
                    string n = md == null ? "" : GameBridge.Str(md, "name", "");
                    if (string.IsNullOrEmpty(n)) continue;
                    names.Add(n);
                }
                t = t.BaseType;
            }
            if (names.Count == 0) return null;
            key = string.Join("|", names.ToArray());
            return names.Count >= 2 ? names[0] + " 与 " + names[1] : null;
        }

        /// <summary>战争是否还在进行。WarData 没有 isAlive/hasEnded，靠 winner（Nobody=0）。</summary>
        static bool WarOngoing(object w)
        {
            if (!GameBridge.Bool(w, "isAlive", true)) return false;
            if (GameBridge.Bool(w, "hasEnded", false)) return false;
            object win = GameBridge.Get(w, "winner");
            if (win != null)
            {
                try
                {
                    if (Convert.ToInt32(win) == 0) return true;    // Nobody
                    return false;                                  // 已分胜负 = 已结束
                }
                catch { }
            }
            return true;
        }

        /// <summary>战争双方的显示句；取不到返回 null（该战争不入史）。</summary>
        static string WarLabel(object w, out string key)
        {
            key = null;
            if (w == null) return null;

            object a = AsKingdom(GameBridge.Get(w, "main_attacker"));
            object d = AsKingdom(GameBridge.Get(w, "main_defender"));
            if (a != null)
            {
                if (!GameBridge.IsRealm(a)) return null;
                string wt = GameBridge.Str(w, "war_type", "");
                bool totalWar = wt.IndexOf("spite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                wt.IndexOf("total", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!totalWar && d != null && !GameBridge.IsRealm(d)) return null;

                string an = NameOf(a), dn = d == null ? "" : NameOf(d);
                key = ObjId(w) + "|" + an + "|" + (totalWar ? "*" : dn);
                if (totalWar || string.IsNullOrEmpty(dn)) return an + " 向世间宣战";
                return an + " 与 " + dn;
            }

            return WarPair(w, out key);
        }

        static void DiffWars()
        {
            IList list = GameBridge.GetList("wars");
            if (list == null) return;

            Dictionary<string, string> now = new Dictionary<string, string>();
            int guard = 0;
            for (int i = 0; i < list.Count && guard < 200; i++, guard++)
            {
                object w = null;
                try { w = list[i]; } catch { }
                if (w == null) continue;
                if (!WarOngoing(w)) continue;

                string key, pair;
                try { pair = WarLabel(w, out key); } catch { continue; }
                if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(pair) && !now.ContainsKey(key))
                    now[key] = pair;
            }

            if (!_warsInit) { _warsInit = true; _wars = now; return; }   // 开局基线（只做一次）

            // 战争双方是 WarData 上的 kingdom id（Int64），拼成 K: 前缀写进 eid；
            // 名字快照按「A 与 B」拆开写进 name，供检索/列传用。
            Dictionary<string, string> warEid = new Dictionary<string, string>();
            Dictionary<string, string> warName = new Dictionary<string, string>();
            for (int i = 0; i < list.Count && i < 200; i++)
            {
                object w = null;
                try { w = list[i]; } catch { }
                if (w == null) continue;
                string key, pair;
                try { pair = WarLabel(w, out key); } catch { continue; }
                if (string.IsNullOrEmpty(key)) continue;
                // 2026-12-21 修：main_attacker 实测是 Kingdom 包装对象而不是 Int64（旧代码 Convert.ToInt64
                // 直接抛异常被吞 → eid 永远为空 → 战争条从不挂王国 → 王国志「战事/编年」看不到战事）。
                // 先按对象取 id（AsKingdom 会把裸 id 也归一成对象），取不到再退回旧数值路。
                object ak = AsKingdom(GameBridge.Get(w, "main_attacker")), dk = AsKingdom(GameBridge.Get(w, "main_defender"));
                long aid = -1, did = -1;
                if (ak != null) { try { aid = IdOf(ak, -1); } catch { } }
                if (dk != null) { try { did = IdOf(dk, -1); } catch { } }
                if (aid <= 0) { try { aid = Convert.ToInt64(GameBridge.Get(w, "main_attacker")); } catch { } }
                if (did <= 0) { try { did = Convert.ToInt64(GameBridge.Get(w, "main_defender")); } catch { } }
                string eid = (aid > 0 ? "K:" + aid : "") + (did > 0 ? "|K:" + did : "");
                if (!string.IsNullOrEmpty(eid)) warEid[key] = eid;
                string[] parts = pair == null ? new string[0] : pair.Split(new[] { " 与 " }, StringSplitOptions.None);
                warName[key] = pair == null ? "" : string.Join("|", parts);
            }
            foreach (KeyValuePair<string, string> kv in now)
                if (!_wars.ContainsKey(kv.Key))
                    EmitObj("war", "war_start", kv.Value + " 开战。", true,
                            warEid.ContainsKey(kv.Key) ? warEid[kv.Key] : "",
                            warName.ContainsKey(kv.Key) ? warName[kv.Key] : kv.Value, null, "war_start");
            foreach (KeyValuePair<string, string> kv in _wars)
                if (!now.ContainsKey(kv.Key))
                    EmitObj("war", "war_end", kv.Value + " 罢兵言和。", true,
                            warEid.ContainsKey(kv.Key) ? warEid[kv.Key] : "",
                            warName.ContainsKey(kv.Key) ? warName[kv.Key] : kv.Value, null, "war_end");
            _wars = now;
        }

        // ---------- 联盟（alliances） ----------
        // MapBox.alliances 是 AllianceManager（真列表在 .list）。
        // AllianceData 的字段：motto / kingdoms(List<Int64>) / founder_* / alliance_type。
        // 只记三件事：新盟、成员进出、解体；开局已有的盟做基线（不倾倒）。

        static Dictionary<string, string> _allianceSig = new Dictionary<string, string>();   // aid → sig(name\1motto\1members)
        static readonly Dictionary<long, string> _kingAlliance = new Dictionary<long, string>();      // 王国 id → 盟名
        static Dictionary<string, string> _allianceNames = new Dictionary<string, string>(); // aid → 盟名
        static bool _allianceInit;

        static List<long> ReadLongIds(object raw)
        {
            List<long> ids = new List<long>();
            if (raw == null || raw is string) return ids;
            IEnumerable e = raw as IEnumerable;
            if (e == null) return ids;
            foreach (object o in e)
            {
                if (o == null) continue;
                try { ids.Add(Convert.ToInt64(o)); } catch { }
            }
            return ids;
        }

        static string RealmNameOf(long id)
        {
            if (id < 0) return "";
            Registry.Row r = Registry.Find("K:" + id);
            if (r != null && !string.IsNullOrEmpty(r.name)) return r.name;
            IList ks = GameBridge.GetList("kingdoms", "Kingdom");
            if (ks != null)
                for (int i = 0; i < ks.Count && i < 2000; i++)
                {
                    object k = null;
                    try { k = ks[i]; } catch { }
                    if (k != null && ObjId(k) == id) { string n = NameOf(k); if (!string.IsNullOrEmpty(n)) return n; }
                }
            return "";
        }

        static string CityNameOf(long id)
        {
            if (id < 0) return "";
            Registry.Row r = Registry.Find("C:" + id);
            return r == null ? "" : r.name;
        }

        static string ActorNameOf(long id)
        {
            if (id < 0) return "";
            Registry.Row r = Registry.Find("U:" + id);
            if (r != null && !string.IsNullOrEmpty(r.name)) return r.name;
            IList ul = GameBridge.GetUnitList();
            if (ul != null)
                for (int i = 0; i < ul.Count && i < 4000; i++)
                {
                    object u = null;
                    try { u = ul[i]; } catch { }
                    if (u != null && ActorKey(u) == id) { string n = ActorMetaName(u); if (!string.IsNullOrEmpty(n)) return n; }
                }
            return "";
        }

        static string AllianceNameOf(long id)
        {
            if (id < 0) return "";
            string n;
            if (_allianceNames.TryGetValue(id.ToString(), out n)) return n;
            return "";
        }

        static string WarNameOf(long id)
        {
            if (id < 0) return "";
            IList ws = GameBridge.GetList("wars");
            if (ws == null) return "";
            for (int i = 0; i < ws.Count && i < 200; i++)
            {
                object w = null;
                try { w = ws[i]; } catch { }
                if (w == null || ObjId(w) != id) continue;
                try { string key; return WarLabel(w, out key) ?? ""; } catch { return ""; }
            }
            return "";
        }

        static void SetKingdomAlliance(long kid, string aname)
        {
            string prev;
            bool had = _kingAlliance.TryGetValue(kid, out prev);
            if (string.IsNullOrEmpty(aname))
            {
                if (!had) return;
                _kingAlliance.Remove(kid);
                Registry.SetAttr("K:" + kid, "alliance", "");
            }
            else
            {
                if (had && prev == aname) return;
                _kingAlliance[kid] = aname;
                Registry.SetAttr("K:" + kid, "alliance", aname);
            }
        }

        static void DiffAlliances()
        {
            IList list = GameBridge.GetList("alliances");
            if (list == null) return;

            Dictionary<string, string> sigs = new Dictionary<string, string>();
            Dictionary<string, string> names = new Dictionary<string, string>();
            Dictionary<string, string> mottos = new Dictionary<string, string>();
            Dictionary<string, List<long>> memberIds = new Dictionary<string, List<long>>();
            Dictionary<string, List<string>> memberNames = new Dictionary<string, List<string>>();
            Dictionary<string, string> eids = new Dictionary<string, string>();

            int guard = 0;
            for (int i = 0; i < list.Count && guard < 200; i++, guard++)
            {
                object a = null;
                try { a = list[i]; } catch { }
                if (a == null) continue;
                string aid = ObjId(a).ToString();
                string nm = MetaObjName(a);
                if (string.IsNullOrEmpty(nm)) nm = "第 " + aid + " 盟";
                string motto = GameBridge.DeepStr(a, "motto", "");
                List<long> kids = ReadLongIds(GameBridge.Deep(a, "kingdoms"));
                List<string> kn = new List<string>();
                StringBuilder eid = new StringBuilder("A:" + aid);
                for (int j = 0; j < kids.Count; j++)
                {
                    string k = RealmNameOf(kids[j]);
                    if (string.IsNullOrEmpty(k)) k = "#" + kids[j];
                    kn.Add(k);
                    if (kids[j] >= 0) eid.Append("|K:").Append(kids[j]);
                }
                List<string> sorted = new List<string>(kn);
                sorted.Sort(StringComparer.Ordinal);
                sigs[aid] = nm + "\u0001" + motto + "\u0001" + string.Join("、", sorted.ToArray());
                names[aid] = nm; mottos[aid] = motto; memberIds[aid] = kids; memberNames[aid] = kn;
                eids[aid] = eid.ToString();
            }

            // 王国 → 盟名（神鉴王国志用；也是 plots 找目标联盟名的缓存）
            Dictionary<long, string> kingNow = new Dictionary<long, string>();
            foreach (KeyValuePair<string, List<long>> kv in memberIds)
                foreach (long kid in kv.Value)
                    if (kid >= 0) kingNow[kid] = names[kv.Key];
            _allianceNames = new Dictionary<string, string>(names);

            // 活档案：联盟入神鉴「群体 · 联盟」。每轮刷新；解体时标亡（见下方 dissolved 分支）。
            foreach (KeyValuePair<string, List<long>> kv0 in memberIds)
            {
                string aid0 = kv0.Key;
                string nm0 = names.ContainsKey(aid0) ? names[aid0] : "";
                if (string.IsNullOrEmpty(nm0)) nm0 = "第 " + aid0 + " 盟";
                Registry.TouchGroup("alliance", aid0, nm0, -1, -1, -1);
                string rid = Registry.PrefixOf("alliance") + aid0;
                Registry.SetIf(rid, "motto", mottos[aid0]);
                Registry.SetAttr(rid, "mem", string.Join("、", memberNames[aid0].ToArray()));
                Registry.SetAttr(rid, "members", memberNames[aid0].Count.ToString());
            }

            if (!_allianceInit)
            {
                _allianceInit = true;
                _allianceSig = sigs;
                foreach (KeyValuePair<long, string> kv in kingNow) SetKingdomAlliance(kv.Key, kv.Value);
                return;   // 开局基线：已有联盟不倾倒
            }

            foreach (KeyValuePair<string, string> kv in sigs)
            {
                string aid = kv.Key;
                string prevSig;
                if (!_allianceSig.TryGetValue(aid, out prevSig))
                {
                    // 新盟刚立时成员表可能还是空的（游戏先建盟、诸国随后才入盟）——不能写成「 结盟，号「X」」空主语
                    string memStr = string.Join("、", memberNames[aid].ToArray());
                    string mottoPart = string.IsNullOrEmpty(mottos[aid]) ? "" : "，盟约：「" + mottos[aid] + "」";
                    string body = memStr.Length > 0
                        ? memStr + " 结盟，号「" + names[aid] + "」" + mottoPart + "。"
                        : "新盟立，号「" + names[aid] + "」" + mottoPart + "。";
                    EmitObj("war", "alliance_new", body, true, eids[aid],
                            names[aid] + "|" + string.Join("|", memberNames[aid].ToArray()), null, "alliance_new");
                    continue;
                }
                if (prevSig == kv.Value) continue;

                string[] oldParts = prevSig.Split('\u0001');
                HashSet<string> oldMem = new HashSet<string>(oldParts.Length > 2 && oldParts[2].Length > 0 ? oldParts[2].Split('、') : new string[0]);
                HashSet<string> newMem = new HashSet<string>(memberNames[aid]);
                foreach (string m in newMem)
                    if (m.Length > 0 && !oldMem.Contains(m))
                        EmitObj("war", "alliance_join", m + " 入盟「" + names[aid] + "」。", true, eids[aid],
                                names[aid] + "|" + m, null, "alliance_join");
                foreach (string m in oldMem)
                    if (m.Length > 0 && !newMem.Contains(m))
                        EmitObj("war", "alliance_leave", m + " 退出「" + names[aid] + "」。", true, eids[aid],
                                names[aid] + "|" + m, null, "alliance_leave");
                string oldMotto = oldParts.Length > 1 ? oldParts[1] : "";
                if (oldMotto != mottos[aid] && !string.IsNullOrEmpty(mottos[aid]))
                    EmitObj("war", "alliance_motto", "联盟「" + names[aid] + "」改立盟约：「" + mottos[aid] + "」。", true,
                            eids[aid], names[aid], null, "alliance_motto");
            }
            foreach (KeyValuePair<string, string> kv in _allianceSig)
            {
                if (sigs.ContainsKey(kv.Key)) continue;
                string oldName = kv.Value.Split('\u0001')[0];
                EmitObj("war", "alliance_dissolved", "联盟「" + oldName + "」解体。", true,
                        "A:" + kv.Key, oldName, null, "alliance_dissolved");
                Registry.MarkGone(Registry.PrefixOf("alliance") + kv.Key, GameBridge.Year, false);
            }

            foreach (KeyValuePair<long, string> kv in kingNow) SetKingdomAlliance(kv.Key, kv.Value);
            List<long> stale = new List<long>();
            foreach (KeyValuePair<long, string> kv in _kingAlliance) if (!kingNow.ContainsKey(kv.Key)) stale.Add(kv.Key);
            foreach (long kid in stale) SetKingdomAlliance(kid, null);

            _allianceSig = sigs;
        }

        // ---------- 军队（armies） ----------
        // 0.51.2：ArmyData : MetaObjectData（id_city / id_captain / id_kingdom / past_captains）。
        // MapBox.armies 是管理器，真列表在 .list。入神鉴「群体 · 军队」，起军/易将/解散入史。

        static Dictionary<string, string> _armySig = new Dictionary<string, string>();
        static bool _armyInit;

        // 易将降噪（2026-12-20，作者反馈：打仗时将领阵亡→立刻补人→新将又速亡，易将一句接一句刷屏）。
        // 改为「易将潮」合并：同一支军，相邻两次易将相隔 ≤ 窗口（设置「易将合并年数」，默认 5 年）→ 归入同一潮；
        // 潮水落定（连续超过窗口年不再易将，或该军解散）才落一条：
        //   一次  →「X」易将，以 A 为将。／落笔迟于事发时写「「X」于第 N 年易将，以 A 为将。」
        //   多次  →「X」自第 N 年至第 M 年，两易其将：A、B 相继为将。
        // 战时另算：该军所属王国正在打仗（_wars）→ 潮不因窗口到期而落条，一直挂到战事平息（或挂满
        // ARMY_CAP_WAR_SPAN 年）才一次写全——「战事一起，某军几易其将」；战歇下一轮即刻落条。
        // 落条时间＝潮水落定的那一轮（与「改名延迟确认」同一口径：迟几年落笔，但一句写全）；
        // 「Am:id」的 captain 即时更新、caps（历任将）每次易将都追加，神鉴档案不失真。
        const int ARMY_CAP_WAR_SPAN = 20;   // 年：战时挂账上限（防长年战事把潮越拖越大）
        static int ArmyCapWaveYears()
        {
            int w = CfgInt("army_wave");
            return w < 0 ? 0 : (w > 50 ? 50 : w);
        }
        class ArmyCapWave { public string army = "", kingdom = ""; public int firstYear, lastYear; public bool sawWar; public List<string> caps = new List<string>(); }
        static readonly Dictionary<string, ArmyCapWave> _armyCapPend = new Dictionary<string, ArmyCapWave>();

        /// <summary>该王国是否正在打仗（DiffWars 维护的 _wars：值形如「A 与 B」「A 向世间宣战」）。</summary>
        static bool KingdomAtWar(string kn)
        {
            if (string.IsNullOrEmpty(kn) || _wars.Count == 0) return false;
            string with = kn + " 与 ", dec = kn + " 向世间宣战", suffix = " 与 " + kn;
            foreach (KeyValuePair<string, string> kv in _wars)
            {
                string v = kv.Value;
                if (string.IsNullOrEmpty(v)) continue;
                if (v.StartsWith(with, StringComparison.Ordinal) || v.EndsWith(suffix, StringComparison.Ordinal) ||
                    v.StartsWith(dec, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        static string CityNameById(long id)
        {
            if (id < 0) return "";
            Registry.Row r = Registry.Find("C:" + id);
            if (r != null && !string.IsNullOrEmpty(r.name)) return r.name;
            IList cs = GameBridge.GetList("cities", "City");
            int guard = 0;
            if (cs != null)
                for (int i = 0; i < cs.Count && guard++ < 500; i++)
                {
                    object c = null; try { c = cs[i]; } catch { }
                    if (c == null) continue;
                    if (IdOf(c, i) == id) return NameOf(c);
                }
            return "";
        }

        static string ActorNameById(long id)
        {
            if (id < 0) return "";
            Registry.Row r = Registry.Find("U:" + id);
            if (r != null && !string.IsNullOrEmpty(r.name)) return r.name;
            IList us = GameBridge.GetUnitList();
            int guard = 0;
            if (us != null)
                for (int i = 0; i < us.Count && guard++ < 6000; i++)
                {
                    object u = null; try { u = us[i]; } catch { }
                    if (u == null) continue;
                    if (ActorKey(u) == id)
                    {
                        string n = ActorMetaName(u);
                        if (!string.IsNullOrEmpty(n)) return n;
                    }
                }
            return "";
        }

        static void DiffArmies()
        {
            IList list = null;
            try { list = GameBridge.GetList("armies", "Army"); } catch { }
            if (list == null) return;

            Dictionary<string, string> sigs = new Dictionary<string, string>();
            Dictionary<string, string> names = new Dictionary<string, string>();
            Dictionary<string, string> caps = new Dictionary<string, string>();
            Dictionary<string, string> citys = new Dictionary<string, string>();
            Dictionary<string, string> kings = new Dictionary<string, string>();
            int guard = 0;
            for (int i = 0; i < list.Count && guard < 300; i++, guard++)
            {
                object a = null; try { a = list[i]; } catch { }
                if (a == null) continue;
                string aid = ObjId(a).ToString();
                string nm = MetaObjName(a);
                if (string.IsNullOrEmpty(nm) || IsDigits(nm)) nm = "军团";
                long cid = GameBridge.DeepInt(a, "id_city", -1);
                long kid = GameBridge.DeepInt(a, "id_kingdom", -1);
                long capId = GameBridge.DeepInt(a, "id_captain", -1);
                string cn = CityNameById(cid), kn = RealmNameOf(kid), cap = capId >= 0 ? ActorNameById(capId) : "";
                names[aid] = nm; caps[aid] = cap; citys[aid] = cn; kings[aid] = kn;
                sigs[aid] = nm + "\u0001" + cn + "\u0001" + kn + "\u0001" + capId;

                Registry.TouchGroup("army", aid, nm, -1, -1, -1);
                string rid = Registry.PrefixOf("army") + aid;
                Registry.SetIf(rid, "ccity", cn);
                Registry.SetIf(rid, "kingdom", kn);
                Registry.SetIf(rid, "captain", cap);
                if (capId >= 0) Registry.SetIf(rid, "capid", capId.ToString());
            }

            if (!_armyInit)
            {
                _armyInit = true; _armySig = sigs;
                Debug.Log("[ChronicleClaw] DiffArmies 基线 · " + sigs.Count + " 军");
                return;
            }

            FlushExpiredArmyCapWaves();   // 先结算已落定的易将潮（含战事刚歇的），再处理这一轮的新变化

            foreach (KeyValuePair<string, string> kv in sigs)
            {
                string aid = kv.Key;
                string prev;
                if (!_armySig.TryGetValue(aid, out prev))
                {
                    string cn = citys[aid], kn = kings[aid], cap = caps[aid];
                    StringBuilder sb = new StringBuilder();
                    if (!string.IsNullOrEmpty(cn)) sb.Append(cn).Append(" 编成一军");
                    else if (!string.IsNullOrEmpty(kn)) sb.Append(kn).Append(" 编成一军");
                    else sb.Append("新军编成");
                    sb.Append("（").Append(names[aid]).Append("）");
                    if (!string.IsNullOrEmpty(cap)) sb.Append("，以 ").Append(cap).Append(" 为将");
                    sb.Append("。");
                    EmitObj("group", "army_new", sb.ToString(), true, "Am:" + aid,
                            names[aid] + (cap.Length > 0 ? "|" + cap : ""), null, "army_new");
                    Registry.SetAttr("Am:" + aid, "caps", GameBridge.Year + " " + cap);
                    continue;
                }
                if (prev == kv.Value) continue;

                string[] op = prev.Split('\u0001');
                string oldCap = op.Length > 3 ? op[3] : "", newCapId = kv.Value.Split('\u0001')[3];
                if (op.Length > 3 && oldCap != newCapId && !string.IsNullOrEmpty(caps[aid]))
                {
                    string cap = caps[aid];
                    bool atWar = KingdomAtWar(kings[aid]);
                    ArmyCapWave w;
                    if (!_armyCapPend.TryGetValue(aid, out w) || (!atWar && GameBridge.Year - w.lastYear > ArmyCapWaveYears()))
                    {
                        if (w != null) FlushArmyCapWave(aid);   // 上一潮已断：先把它落条，再起新潮
                        w = new ArmyCapWave();
                        w.firstYear = GameBridge.Year;
                        _armyCapPend[aid] = w;
                    }
                    w.army = names[aid];
                    w.kingdom = kings[aid];
                    w.caps.Add(cap);
                    w.lastYear = GameBridge.Year;
                    if (atWar) w.sawWar = true;   // 战时这一潮不按窗口落条，等战歇再一并写
                    Registry.SetAttr("Am:" + aid, "captain", cap);
                    string hist = Registry.Find("Am:" + aid) != null ? Registry.Find("Am:" + aid).Get("caps") : "";
                    Registry.SetAttr("Am:" + aid, "caps", (hist.Length > 0 ? hist + "、" : "") + GameBridge.Year + " " + cap);
                }
                if (op.Length > 0 && op[0] != names[aid] && names[aid].Length > 0)
                {
                    EmitObj("group", "army_rename", "军队「" + op[0] + "」更名「" + names[aid] + "」。", true,
                            "Am:" + aid, names[aid], null, "army_rename");
                }
            }
            foreach (KeyValuePair<string, string> kv in _armySig)
            {
                if (sigs.ContainsKey(kv.Key)) continue;
                string oldName = kv.Value.Split('\u0001')[0];
                FlushArmyCapWave(kv.Key);   // 军散前先把还没落条的易将潮结算掉，免丢
                EmitObj("group", "army_gone", "「" + oldName + "」一军解散。", true,
                        "Am:" + kv.Key, oldName, null, "army_gone");
                Registry.MarkGone(Registry.PrefixOf("army") + kv.Key, GameBridge.Year, false);
            }
            _armySig = sigs;
        }

        static string ZhNum(int n)
        {
            string[] d = { "零", "一", "两", "三", "四", "五", "六", "七", "八", "九", "十" };
            return (n >= 0 && n < d.Length) ? d[n] : n.ToString();
        }

        /// <summary>把某军的「易将潮」落成一条史文（一潮一条；一次沿用旧句，多次合写）。</summary>
        static void FlushArmyCapWave(string aid)
        {
            ArmyCapWave w;
            if (!_armyCapPend.TryGetValue(aid, out w)) return;
            _armyCapPend.Remove(aid);
            int n = w.caps.Count;
            if (n <= 0) return;
            string body;
            if (n == 1)
            {
                if (w.firstYear != GameBridge.Year)
                    body = "「" + w.army + "」于第 " + w.firstYear.ToString("N0") + " 年易将，以 " + w.caps[0] + " 为将。";
                else
                    body = "「" + w.army + "」易将，以 " + w.caps[0] + " 为将。";
            }
            else
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("「").Append(w.army).Append("」");
                if (w.firstYear != w.lastYear)
                    sb.Append("自第 ").Append(w.firstYear.ToString("N0")).Append(" 年至第 ").Append(w.lastYear.ToString("N0")).Append(" 年，");
                else
                    sb.Append("一年之内，");
                sb.Append(ZhNum(n)).Append("易其将：").Append(string.Join("、", w.caps.ToArray())).Append(" 相继为将。");
                body = sb.ToString();
            }
            EmitObj("group", "army_captain", body, true, "Am:" + aid, w.army + "|" + w.caps[n - 1], null, "army_captain");
        }

        /// <summary>结算已经落定的易将潮：平时＝连续超过窗口年没有再易将；
        /// 战时只在「潮里已有战时换将」（sawWar）时才挂账 —— 挂到战歇或挂满 ARMY_CAP_WAR_SPAN 年才一次写全；
        /// 战前遗留的普通潮不因开战而滞留，照常按窗口落条。</summary>
        static void FlushExpiredArmyCapWaves()
        {
            if (_armyCapPend.Count == 0) return;
            int wave = ArmyCapWaveYears();
            List<string> done = null;
            foreach (KeyValuePair<string, ArmyCapWave> kv in _armyCapPend)
            {
                ArmyCapWave w = kv.Value;
                bool atWar = KingdomAtWar(w.kingdom);
                bool expire;
                if (atWar && w.sawWar) expire = GameBridge.Year - w.firstYear > ARMY_CAP_WAR_SPAN;   // 战时挂账（有上限）
                else expire = GameBridge.Year - w.lastYear > wave || w.sawWar;                     // 窗口过／战事刚歇
                if (expire)
                {
                    if (done == null) done = new List<string>();
                    done.Add(kv.Key);
                }
            }
            if (done == null) return;
            for (int i = 0; i < done.Count; i++) FlushArmyCapWave(done[i]);
        }

        // ---------- 图书（books） ----------
        // 0.51.2：MapBox.books 是 BookManager（真列表在 .list）；BookData 带
        // author_* / kingdom / city / clan / language / culture / religion / book_type / times_read。
        // 记两件事：新书著成、书籍亡佚；首轮基线静默。

        static Dictionary<string, string> _bookSig = new Dictionary<string, string>();
        static bool _bookInit;
        static Dictionary<string, string> _bookTypeName;
        static bool _bookTypeTried;

        static string BookTypeName(string typeId)
        {
            if (string.IsNullOrEmpty(typeId)) return "";
            if (!_bookTypeTried)
            {
                _bookTypeTried = true;
                _bookTypeName = new Dictionary<string, string>();
                try
                {
                    object am = GameBridge.StaticField("AssetManager", "_instance");
                    object lib = am != null ? GameBridge.Get(am, "book_types") : null;
                    IEnumerable en = null;
                    if (lib != null)
                    {
                        object l = GameBridge.Call(lib, "getList");
                        if (l == null) l = GameBridge.Get(lib, "list");
                        en = l as IEnumerable;
                    }
                    if (en != null)
                        foreach (object a in en)
                        {
                            if (a == null) continue;
                            string id = GameBridge.AssetId(a);
                            if (string.IsNullOrEmpty(id)) continue;
                            string loc = "";
                            object lid = GameBridge.Call(a, "getLocaleID");
                            if (lid != null)
                            {
                                string key = lid.ToString();
                                loc = GameBridge.LocText(key);
                                if (loc == key) loc = "";
                            }
                            if (string.IsNullOrEmpty(loc)) loc = GameBridge.LocText(id + "_title");
                            if (string.IsNullOrEmpty(loc) || loc == id) loc = GameBridge.LocText(id);
                            if (!string.IsNullOrEmpty(loc) && loc != id) _bookTypeName[id] = loc;
                        }
                }
                catch { }
            }
            string n;
            if (_bookTypeName != null && _bookTypeName.TryGetValue(typeId, out n) && !string.IsNullOrEmpty(n)) return n;
            // 本地化键规范（en_locale 实证）：book_type_<id>
            string l0 = typeId.StartsWith("book_type_", StringComparison.Ordinal) ? typeId : "book_type_" + typeId;
            string l2 = GameBridge.LocText(l0);
            if (!string.IsNullOrEmpty(l2) && l2 != l0) return l2;
            l2 = GameBridge.LocText(typeId);
            return (!string.IsNullOrEmpty(l2) && l2 != typeId) ? l2 : "";
        }

        static void DiffBooks()
        {
            if (!CatEnabled("book")) return;
            IList list = null;
            try { list = GameBridge.GetList("books", "Book"); } catch { }
            if (list == null) return;

            Dictionary<string, string> now = new Dictionary<string, string>();
            Dictionary<string, BookRow> rows = new Dictionary<string, BookRow>();
            int guard = 0;
            for (int i = 0; i < list.Count && guard < 800; i++, guard++)
            {
                object b = null; try { b = list[i]; } catch { }
                if (b == null) continue;
                string bid = ObjId(b).ToString();
                object d = GameBridge.Get(b, "data");
                if (d == null) d = b;
                string nm = MetaObjName(b);
                if (string.IsNullOrEmpty(nm) || IsDigits(nm)) nm = "无名之书";
                BookRow br = new BookRow();
                br.id = bid; br.name = nm;
                br.typeId = GameBridge.DeepStr(d, "book_type", "");
                br.typeName = BookTypeName(br.typeId);
                br.author = GameBridge.DeepStr(d, "author_name", "");
                br.city = GameBridge.DeepStr(d, "author_city_name", "");
                br.kingdom = GameBridge.DeepStr(d, "author_kingdom_name", "");
                br.clan = GameBridge.DeepStr(d, "author_clan_name", "");
                br.culture = GameBridge.DeepStr(d, "culture_name", "");
                br.religion = GameBridge.DeepStr(d, "religion_name", "");
                br.language = GameBridge.DeepStr(d, "language_name", "");
                rows[bid] = br;
                now[bid] = nm + "\u0001" + br.author + "\u0001" + br.typeId + "\u0001" + br.city;
            }

            if (!_bookInit)
            {
                _bookInit = true; _bookSig = now;
                string sample = "";
                foreach (BookRow br0 in rows.Values) { sample = br0.name + "(" + br0.typeId + "→" + br0.typeName + ")"; break; }
                Debug.Log("[ChronicleClaw] DiffBooks 基线 · " + now.Count + " 本 · 类型表 " +
                          (_bookTypeName == null ? -1 : _bookTypeName.Count) + " · " + sample);
                return;
            }

            foreach (KeyValuePair<string, string> kv in now)
            {
                string prev;
                if (_bookSig.TryGetValue(kv.Key, out prev) && prev == kv.Value) continue;
                if (prev != null) continue;   // 同一本书改字段（如更名/归城）不重复记「著成」
                BookRow br = rows[kv.Key];
                StringBuilder sb = new StringBuilder();
                sb.Append(br.author.Length > 0 ? br.author : "无名氏");
                sb.Append(" 著《").Append(br.name).Append("》成");
                if (br.typeName.Length > 0 && br.typeName != br.typeId)
                    sb.Append(br.typeName.EndsWith("书", StringComparison.Ordinal)
                        ? "，为" + br.typeName                 // 兵书 →「为兵书」，不写成「兵书之书」
                        : "，为" + br.typeName + "之书");
                if (br.city.Length > 0) sb.Append("，属 ").Append(br.city);
                else if (br.kingdom.Length > 0) sb.Append("，属 ").Append(br.kingdom);
                sb.Append("。");
                EmitObj("book", "book_written", sb.ToString(), true, "B:" + br.id,
                        br.name + "|" + br.author, null, "book_written");
            }
            foreach (KeyValuePair<string, string> kv in _bookSig)
            {
                if (now.ContainsKey(kv.Key)) continue;
                string oldName = kv.Value.Split('\u0001')[0];
                EmitObj("book", "book_lost", "《" + oldName + "》亡佚。", true, "B:" + kv.Key, oldName, null, "book_lost");
            }
            _bookSig = now;
        }

        class BookRow
        {
            public string id = "", name = "", typeId = "", typeName = "", author = "", city = "", kingdom = "",
                          clan = "", culture = "", religion = "", language = "";
        }

        // ---------- 原版左上角世界提示（WorldLog）实时补录 ----------
        // 游戏自己的 WorldLog 会弹左上角提示：王崩/遇弑/弃都/去位、城市叛乱、王国分裂、
        // 王室氏族立/改/绝、神之所爱遇害……这些差分读口覆盖不到，或覆盖得不及时。
        // db.DBGetter.getWorldLogMessages() 返回最近的 WorldLogMessage（倒序）：
        //   asset_id / timestamp / special1-3 / unit_id / kingdom_id / x / y
        // 用「水位线 + 已处理键」双保险去重；首轮把现有消息全部咽下（不倾倒旧提示）。
        // 已由差分覆盖的 id（立国/亡国/建城/毁城/即位/宣战/停战/结盟/解盟/灾变）跳过，避免同一条记两遍。

        static bool _wlInit;
        static int _wlSeen = -1;
        static HashSet<string> _wlDone = new HashSet<string>();
        static float _wlLast = -999f;

        static readonly HashSet<string> WlLiveIds = new HashSet<string>
        {
            "king_dead", "king_killed", "king_fled_city", "king_fled_capital", "king_left",
            "log_city_revolted", "kingdom_shattered", "kingdom_fractured",
            "kingdom_royal_clan_new", "kingdom_royal_clan_changed", "kingdom_royal_clan_dead",
            "favorite_killed"
        };

        static void ResetWorldLogState()
        {
            _wlInit = false; _wlSeen = -1; _wlDone.Clear(); _wlLast = -999f; ResetWorldLogSlice();
            _bookInit = false; _bookSig.Clear();
            _armyInit = false; _armySig.Clear(); _armyCapPend.Clear();
        }

        static bool _wlSliceActive = false;
        static int _wlSliceMode = 0;       // 1 = 初始基线，2 = 增量收集，3 = 增量落笔
        static object[] _wlSnap = null;
        static int _wlPos = 0;
        static int _wlBaseMaxTs = -1;
        static int _wlScanMaxTs = 0;
        static List<LogRow> _wlNews = null;
        static int _wlEmitIdx = 0;
        static int _wlAddedAcc = 0;

        static void ResetWorldLogSlice()
        {
            _wlSliceActive = false;
            _wlSliceMode = 0;
            _wlSnap = null;
            _wlNews = null;
            _wlPos = 0;
            _wlEmitIdx = 0;
            _wlAddedAcc = 0;
        }

        internal static void DiffWorldLog()
        {
            if (!_wlSliceActive)
            {
                if (!CfgBool("worldlog_live")) return;
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now - _wlLast < 4.5f) return;
                IList logs = GameBridge.GetWorldLogMessages();
                if (logs == null) return;
                _wlLast = now;
                int n = Math.Min(logs.Count, 400);
                _wlSnap = new object[n];
                for (int i = 0; i < n; i++) { try { _wlSnap[i] = logs[i]; } catch { _wlSnap[i] = null; } }
                _wlPos = 0;
                _wlBaseMaxTs = -1;
                _wlScanMaxTs = _wlSeen;
                _wlEmitIdx = 0;
                _wlAddedAcc = 0;
                if (!_wlInit)
                {
                    _wlDone.Clear();
                    _wlSliceMode = 1;
                }
                else
                {
                    _wlNews = new List<LogRow>();
                    _wlSliceMode = 2;
                }
                _wlSliceActive = true;
            }

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            double budget = RemainingFrameSliceMs();
            if (budget < 0.3) budget = 0.3;
            int total = _wlSnap == null ? 0 : _wlSnap.Length;
            int processed = 0;

            while (true)
            {
                if (_wlSliceMode == 1)
                {
                    while (_wlPos < total)
                    {
                        if (processed > 0 && (processed & 7) == 0 && ElapsedSliceMs(t0) >= budget) return;
                        object msg = _wlSnap[_wlPos++];
                        processed++;
                        if (msg == null) continue;
                        LogRow r = WorldLogRow(msg);
                        if (r == null) continue;
                        _wlDone.Add(WorldLogKey(r, msg));
                        if (r.ts > _wlBaseMaxTs) _wlBaseMaxTs = r.ts;
                    }
                    _wlInit = true;
                    _wlSeen = _wlBaseMaxTs;
                    Debug.Log("[ChronicleClaw] WorldLog 基线 · " + total + " 条 · 水位 " + _wlSeen);
                    _wlSliceActive = false;
                    _wlSliceMode = 0;
                    _wlSnap = null;
                    return;
                }
                if (_wlSliceMode == 2)
                {
                    while (_wlPos < total)
                    {
                        if (processed > 0 && (processed & 7) == 0 && ElapsedSliceMs(t0) >= budget) return;
                        object msg = _wlSnap[_wlPos++];
                        processed++;
                        if (msg == null) continue;
                        int ts;
                        try { ts = GameBridge.LogInt(msg, "timestamp"); } catch { continue; }
                        if (ts <= 0) continue;
                        if (ts < _wlSeen - 1) continue;
                        LogRow r = WorldLogRow(msg, ts);
                        if (r == null) continue;
                        if (r.ts > _wlScanMaxTs) _wlScanMaxTs = r.ts;
                        string k = WorldLogKey(r, msg);
                        if (_wlDone.Contains(k)) continue;
                        _wlDone.Add(k);
                        if (!WlLiveIds.Contains(r.id)) continue;
                        RenderLog(r);
                        if (string.IsNullOrEmpty(r.body)) continue;
                        _wlNews.Add(r);
                    }
                    if (_wlScanMaxTs > _wlSeen) _wlSeen = _wlScanMaxTs;
                    _wlNews.Sort(delegate (LogRow a, LogRow b) { return a.ts.CompareTo(b.ts); });
                    _wlSliceMode = 3;
                    _wlEmitIdx = 0;
                }
                if (_wlSliceMode == 3)
                {
                    int added = 0;
                    while (_wlEmitIdx < _wlNews.Count)
                    {
                        if (processed > 0 && (processed & 7) == 0 && ElapsedSliceMs(t0) >= budget)
                        {
                            _wlAddedAcc += added;
                            return;
                        }
                        LogRow r = _wlNews[_wlEmitIdx++];
                        processed++;
                        bool dup = false;
                        for (int j = Math.Max(0, Entries.Count - 40); j < Entries.Count; j++)
                        {
                            Entry e = Entries[j];
                            if (e.year == r.year && e.text == r.body) { dup = true; break; }
                        }
                        if (dup) continue;
                        EmitEx(r.cat, r.id, r.body, true, r.year, r.month, "worldlog", r.tpl, r.eid, r.names, r.sp, r.x, r.y);
                        added++;
                    }
                    _wlAddedAcc += added;
                    if (_wlAddedAcc > 0) Debug.Log("[ChronicleClaw] WorldLog 实时补录 " + _wlAddedAcc + " 条");
                    if (_wlDone.Count > 6000) _wlDone.Clear();
                    _wlAddedAcc = 0;
                    _wlSliceActive = false;
                    _wlSliceMode = 0;
                    _wlSnap = null;
                    _wlNews = null;
                    return;
                }
                return;
            }
        }
        static LogRow WorldLogRow(object msg)
        {
            return WorldLogRow(msg, GameBridge.LogInt(msg, "timestamp"));
        }

        static LogRow WorldLogRow(object msg, int ts)
        {
            try
            {
                LogRow r = new LogRow();
                r.ts = ts;
                if (r.ts <= 0) return null;
                r.year = r.ts / 60 + 1;
                r.month = (r.ts % 60) / 5 + 1;
                if (r.month < 1) r.month = 1;
                if (r.month > 12) r.month = 12;
                r.id = GameBridge.LogStr(msg, "asset_id");
                if (string.IsNullOrEmpty(r.id)) return null;
                r.s1 = GameBridge.LogStr(msg, "special1");
                r.s2 = GameBridge.LogStr(msg, "special2");
                r.s3 = GameBridge.LogStr(msg, "special3");
                r.x = GameBridge.LogInt(msg, "x", -1);
                r.y = GameBridge.LogInt(msg, "y", -1);
                long kid = GameBridge.LogLong(msg, "kingdom_id", -1);
                long uid = GameBridge.LogLong(msg, "unit_id", -1);
                if (kid > 0) r.eid = "K:" + kid;
                else if (uid > 0) r.eid = "U:" + uid;
                r.names = Join3(r.s1, r.s2, r.s3);
                r.sp = r.names;
                return r;
            }
            catch { return null; }
        }

        static string WorldLogKey(LogRow r, object msg)
        {
            return r.ts + "|" + r.id + "|" + r.s1 + "|" + r.s2 + "|" + r.s3 + "|" +
                   GameBridge.LogLong(msg, "unit_id", -1) + "|" + GameBridge.LogLong(msg, "kingdom_id", -1);
        }

        // ---------- 计划与阴谋（plots） ----------
        // MapBox.plots 是 PlotManager（真列表在 .list）。
        // PlotData: plot_type_id / id_initiator_{actor,city,kingdom} / id_target_{actor,city,kingdom,alliance,war} / progress_current。
        // PlotAsset（AssetManager.plots_library）: progress_needed + 本地化名（「正在策划战争」等）。
        // 记两件事：起意（plot_start）、事成/事败（plot_end）。进度不逐条写。

        class PlotTrack
        {
            public string typeId = "", pname = "", initiator = "", target = "", eid = "", names = "";
            public float progress, need = 1f, maxProgress;
        }
        static Dictionary<string, PlotTrack> _plots = new Dictionary<string, PlotTrack>();
        static Dictionary<string, string> _plotAssetName = new Dictionary<string, string>();
        static Dictionary<string, float> _plotAssetNeed = new Dictionary<string, float>();
        static bool _plotAssetLoaded, _plotsInit;

        static List<object> PlotAssetObjects()
        {
            try
            {
                object lib = GameBridge.StaticField("AssetManager", "plots_library");
                if (lib == null)
                {
                    object am = GameBridge.StaticField("AssetManager", "_instance");
                    if (am != null) lib = GameBridge.Get(am, "plots_library");
                }
                if (lib == null) return null;
                object lst = GameBridge.Call(lib, "getList");
                if (lst == null) lst = GameBridge.Get(lib, "list");
                IEnumerable e = lst as IEnumerable;
                if (e == null) return null;
                List<object> xs = new List<object>();
                foreach (object a in e) if (a != null) xs.Add(a);
                return xs;
            }
            catch { return null; }
        }

        static void EnsurePlotAssets()
        {
            if (_plotAssetLoaded) return;
            List<object> assets = PlotAssetObjects();
            if (assets == null || assets.Count == 0) return;
            Dictionary<string, string> nm = new Dictionary<string, string>();
            Dictionary<string, float> nd = new Dictionary<string, float>();
            for (int i = 0; i < assets.Count; i++)
            {
                object a = assets[i];
                string id = GameBridge.AssetId(a);
                if (string.IsNullOrEmpty(id)) continue;
                string name = GameBridge.AssetName(a);
                if (string.IsNullOrEmpty(name) || name == id)
                {
                    string loc = GameBridge.Str(a, "name", "");
                    if (!string.IsNullOrEmpty(loc) && loc != id) name = loc;
                }
                nm[id] = string.IsNullOrEmpty(name) ? id : name;
                float need = GameBridge.Float(a, "progress_needed", 1f);
                if (need <= 0f) need = 1f;
                nd[id] = need;
            }
            if (nm.Count == 0) return;
            _plotAssetName = nm; _plotAssetNeed = nd; _plotAssetLoaded = true;
        }

        static void AppendEid(StringBuilder sb, string prefix, long id)
        {
            if (id < 0) return;
            sb.Append('|').Append(prefix).Append(id);
        }

        static void DiffPlots()
        {
            IList list = GameBridge.GetList("plots");
            if (list == null) return;
            EnsurePlotAssets();

            Dictionary<string, PlotTrack> now = new Dictionary<string, PlotTrack>();
            int guard = 0;
            for (int i = 0; i < list.Count && guard < 300; i++, guard++)
            {
                object p = null;
                try { p = list[i]; } catch { }
                if (p == null) continue;

                string key = ObjId(p).ToString();
                string type = GameBridge.DeepStr(p, "plot_type_id", "");

                long ia = GameBridge.DeepLong(p, "id_initiator_actor", -1);
                long ic = GameBridge.DeepLong(p, "id_initiator_city", -1);
                long ik = GameBridge.DeepLong(p, "id_initiator_kingdom", -1);
                long ta = GameBridge.DeepLong(p, "id_target_actor", -1);
                long tc = GameBridge.DeepLong(p, "id_target_city", -1);
                long tk = GameBridge.DeepLong(p, "id_target_kingdom", -1);
                long tal = GameBridge.DeepLong(p, "id_target_alliance", -1);
                long tw = GameBridge.DeepLong(p, "id_target_war", -1);

                string init = ActorNameOf(ia);
                if (init.Length == 0) init = CityNameOf(ic);
                if (init.Length == 0) init = RealmNameOf(ik);
                if (init.Length == 0) init = GameBridge.DeepStr(p, "founder_name", "");
                if (init.Length == 0) init = "无名者";

                string target = ActorNameOf(ta);
                if (target.Length == 0) target = CityNameOf(tc);
                if (target.Length == 0) target = RealmNameOf(tk);
                if (target.Length == 0) target = AllianceNameOf(tal);
                if (target.Length == 0) target = WarNameOf(tw);

                string pname;
                if (!_plotAssetName.TryGetValue(type, out pname) || string.IsNullOrEmpty(pname)) pname = type;
                if (string.IsNullOrEmpty(pname)) pname = "密谋";
                float need;
                if (!_plotAssetNeed.TryGetValue(type, out need) || need <= 0f) need = 1f;
                float prog = GameBridge.DeepFloat(p, "progress_current", 0f);

                PlotTrack t;
                if (!now.TryGetValue(key, out t))
                {
                    t = new PlotTrack();
                    t.typeId = type; t.pname = pname; t.initiator = init; t.target = target;
                    t.need = need; t.progress = prog; t.maxProgress = prog;
                    StringBuilder eid = new StringBuilder("A:" + key);
                    AppendEid(eid, "U:", ia); AppendEid(eid, "C:", ic); AppendEid(eid, "K:", ik);
                    AppendEid(eid, "U:", ta); AppendEid(eid, "C:", tc); AppendEid(eid, "K:", tk);
                    t.eid = eid.ToString();
                    t.names = target.Length > 0 ? init + "|" + target : init;
                    now[key] = t;
                }
                else
                {
                    t.progress = prog;
                    if (prog > t.maxProgress) t.maxProgress = prog;
                }
            }

            if (!_plotsInit) { _plotsInit = true; _plots = now; return; }   // 开局基线

            foreach (KeyValuePair<string, PlotTrack> kv in now)
            {
                if (_plots.ContainsKey(kv.Key)) continue;
                PlotTrack t = kv.Value;
                string body = t.initiator + " 图谋「" + t.pname + "」" +
                              (t.target.Length > 0 ? "，所图在 " + t.target : "") + "。";
                EmitObj("plot", "plot_start", body, true, t.eid, t.names, null, "plot_start");
            }
            foreach (KeyValuePair<string, PlotTrack> kv in _plots)
            {
                if (now.ContainsKey(kv.Key)) continue;
                PlotTrack t = kv.Value;
                bool ok = t.maxProgress + 0.01f >= t.need;
                string body = t.initiator + " 所谋「" + t.pname + "」" +
                              (t.target.Length > 0 ? "，所图在 " + t.target + "，" : "") +
                              (ok ? "事成。" : "事败。");
                EmitObj("plot", "plot_end", body, true, t.eid, t.names, null, ok ? "plot_end_ok" : "plot_end_fail");
            }
            _plots = now;
        }

        // ---------- 灾变（核弹/天火这类走死亡分项计数器，日志不可达也能记） ----------

        static readonly string[][] DisasterKeys =
        {
            new[] { "deaths_explosion", "天火降世，亡" },
            new[] { "deaths_fire", "火焚，亡" },
            new[] { "deaths_divine", "神罚，亡" },
            new[] { "deaths_gravity", "重压，亡" },
            new[] { "deaths_acid", "酸蚀，亡" },
            new[] { "deaths_plague", "瘟疫，亡" },
            new[] { "deaths_eaten", "被噬，亡" }
        };

        static readonly Dictionary<string, int> _deathBase = new Dictionary<string, int>();

        // 最近一次神力施放（用于把死因增量归到具体神力/坐标，不引 Harmony 依赖）
        static string _lastPowerId = "", _lastPowerName = "";
        static int _lastPowerX = -1, _lastPowerY = -1;
        static float _lastPowerAt = -999f;

        internal static void NotePowerCast(string id, string name, int x, int y)
        {
            _lastPowerId = id ?? "";
            _lastPowerName = string.IsNullOrEmpty(name) ? id : name;
            _lastPowerX = x; _lastPowerY = y;
            _lastPowerAt = Time.realtimeSinceStartup;
        }

        static void DiffDisasters()
        {
            for (int i = 0; i < DisasterKeys.Length; i++)
            {
                string key = DisasterKeys[i][0];
                int now = GameBridge.StatAuto(key);
                int was;
                if (!_deathBase.TryGetValue(key, out was)) { _deathBase[key] = now; continue; }
                int d = now - was;
                _deathBase[key] = now;
                if (d < CfgInt("power_death_threshold")) continue;   // 零星死亡不入史（阈值可设）
                string line = DisasterKeys[i][1] + " " + d.ToString("N0") + " 人。";
                // 十秒内刚施放过神力 → 把这次死因归到它身上（事实关联，不猜凶手）
                bool fresh = Time.realtimeSinceStartup - _lastPowerAt < 10f &&
                             !string.IsNullOrEmpty(_lastPowerName);
                if (fresh)
                {
                    line = line.Substring(0, line.Length - 1) + "（神力「" + _lastPowerName + "」）。";
                    EmitEx("disaster", key, line, true, GameBridge.Year, GameBridge.Month,
                           "poll", "disaster", "P:" + _lastPowerId, _lastPowerName, "",
                           _lastPowerX, _lastPowerY);
                }
                else Emit("disaster", key, line, true);
            }
        }

        // ---------- 掉落物（炸弹/陨石/水雷这类「投下去的东西」） ----------

        static Dictionary<string, int> _drops = new Dictionary<string, int>();
        // 已见过的掉落物：每条世界线每种只记一次「天降」。
        // 没有它，思想之滴等法则反复产出的 lifeseed 会被当成一次次「首次出现」刷屏。
        static HashSet<string> _dropSeen = new HashSet<string>();
        static Dictionary<string, string> _dropName = new Dictionary<string, string>();
        static Dictionary<string, object> _dropObjs = new Dictionary<string, object>();
        static Dictionary<string, string> _powerNames;

        /// <summary>掉落物自己的本地化名常常取不到，退回同 id 神力的中文名（反物质炸弹 → 反物质炸弹）。</summary>
        static string DropDisplayName(string id, object asset)
        {
            string n = asset == null ? "" : GameBridge.AssetName(asset);
            if (!string.IsNullOrEmpty(n) && n != id) return n;
            if (_powerNames == null)
            {
                _powerNames = new Dictionary<string, string>();
                List<object> ps = PowerHook.AllPowers();
                for (int i = 0; i < ps.Count; i++)
                {
                    string pid = GameBridge.AssetId(ps[i]);
                    if (!string.IsNullOrEmpty(pid)) _powerNames[pid] = PowerHook.PowerName(ps[i]);
                }
            }
            string pn;
            if (_powerNames.TryGetValue(id, out pn) && !string.IsNullOrEmpty(pn)) return pn;
            // 掉落物自己的键：drop_x / drops_x / item_x（实测有的取不到，所以还有下面的对照表）
            string[] keys = { "drop_" + id, "drops_" + id, "item_" + id };
            for (int i = 0; i < keys.Length; i++)
            {
                string loc = GameBridge.LocText(keys[i]);
                if (!string.IsNullOrEmpty(loc) && loc != keys[i] && !loc.Contains("MISSING")) return loc;
            }
            if (_dropCn.TryGetValue(id, out pn)) return pn;
            return id;
        }

        // 掉落物 id → 中文。游戏不给这些键做本地化（实测 getLocaleID/LocText 都返回原文），
        // 只能人工对照；只在历史里出现过、且能确认含义的才收，拿不准的不编。
        static readonly Dictionary<string, string> _dropCn = new Dictionary<string, string>
        {
            { "life_seed", "生命种子" }, { "cure", "治愈之光" }, { "crab_bomb_shrapnel", "蟹斯拉碎片" },
            { "snow", "雪" }, { "fire", "火焰" }, { "acid", "酸液" }, { "water", "水" },
            { "lava", "熔岩" }, { "ice", "冰" }, { "lightning", "闪电" },
            { "spell_silence", "沉默咒" }, { "magic_rain", "魔法雨" },
            { "blood_rain", "血雨" }, { "antimatter_bomb", "反物质炸弹" },
            { "seed", "种子" }, { "grass_seed", "草籽" },
        };

        /// <summary>把历史正文里裸露的 id 换成中文（只用于显示，不改写已落盘的历史）。</summary>
        internal static string CnizeIds(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('「') < 0) return s;
            try
            {
                StringBuilder sb = new StringBuilder(s.Length + 16);
                int i = 0;
                while (i < s.Length)
                {
                    int a = s.IndexOf('「', i);
                    if (a < 0) { sb.Append(s, i, s.Length - i); break; }
                    sb.Append(s, i, a - i);
                    int b = s.IndexOf('」', a + 1);
                    if (b < 0) { sb.Append(s, a, s.Length - a); break; }
                    string id = s.Substring(a + 1, b - a - 1);
                    string cn;
                    if (LooksLikeId(id) && _dropCn.TryGetValue(id, out cn))
                    {
                        sb.Append('「').Append(cn).Append('」');
                        i = b + 1;
                        continue;
                    }
                    sb.Append('「').Append(id).Append('」');
                    i = b + 1;
                }
                return sb.ToString();
            }
            catch { return s; }
        }

        /// <summary>像 asset id：小写字母开头，只含小写字母/数字/下划线，长度 ≥3。</summary>
        static bool LooksLikeId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 3) return false;
            if (s[0] < 'a' || s[0] > 'z') return false;
            for (int i = 1; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_') continue;
                return false;
            }
            return true;
        }

        static bool IsAscii(string s)
        {
            foreach (char c in s) if (c > 127) return false;
            return true;
        }

        static void DiffDrops()
        {
            IList list = GameBridge.GetDropList();
            if (list == null) return;

            Dictionary<string, int> now = new Dictionary<string, int>();
            int guard = 0;
            for (int i = 0; i < list.Count && guard < 600; i++, guard++)
            {
                object d = list[i];
                if (d == null) continue;
                // Drop 的资产字段是私有的 _asset（不是 asset）；只读 asset 会退化成
                // 所有掉落物都叫 p_drop(Clone)，于是「首次出现」永远不落条。
                object asset = GameBridge.Get(d, "_asset");
                if (asset == null) asset = GameBridge.Get(d, "asset");
                string id = GameBridge.AssetId(asset != null ? asset : d);
                if (string.IsNullOrEmpty(id)) continue;
                // 闪电/特效这类瞬时效损掉落物解析不出真名，只剩 p_drop(Clone)，别入史
                if (id.IndexOf("Clone", StringComparison.Ordinal) >= 0) continue;
                // 神力自己也产出「掉落物」（油漆/草籽/反物质炸弹…）：神力通道已经记过一条，
                // 这里再记「天降「油漆」」就是同一件事写两遍，还会在按住画笔时不断新建 → 卡。
                if (PowerHook.IsPowerId(id)) continue;
                int c;
                now.TryGetValue(id, out c);
                now[id] = c + 1;
                if (!_dropName.ContainsKey(id))
                    _dropName[id] = DropDisplayName(id, asset);
                _dropObjs[id] = d;
            }

            if (_drops.Count == 0)
            {
                _drops = now;
                foreach (string k in now.Keys) _dropSeen.Add(k);
                return;
            }

            foreach (KeyValuePair<string, int> kv in now)
            {
                if (_dropSeen.Contains(kv.Key)) continue;
                _dropSeen.Add(kv.Key);
                string n;
                if (!_dropName.TryGetValue(kv.Key, out n)) n = kv.Key;
                object dropObj;
                if (!_dropObjs.TryGetValue(kv.Key, out dropObj)) dropObj = null;
                EmitObj("drop", "drop_first", "天降「" + n + "」。", true,
                        "", n, dropObj, "drop_first");
            }

            _drops = now;
        }

        // ---------- 轮询 ----------

        internal static void Poll(float dt)
        {
            long _pollAllT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { PollInner(dt); }
            finally { WarnSlowBlock("Poll.total", _pollAllT0); }
        }

        static void PollInner(float dt)
        {
            long _stT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { SelfTest.Tick(dt); }
            finally { WarnSlowBlock("SelfTest.Tick", _stT0); }

            if (_jsonl == null)
            {
                _retryTimer += dt;
                if (_retryTimer > 1.5f) { _retryTimer = 0f; long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { Init(); } finally { WarnSlowBlock("Init", t0); } }
                return;
            }

            _flushTimer += dt;
            if (_flushTimer >= 1f) { _flushTimer = 0f; if (_dirty) { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { Flush(); } finally { WarnSlowBlock("Flush", t0); } } }

            try
            {
                GameBridge.Refresh();

                // 换世界：世界名变了，另起目录与记录线。
                if (!string.IsNullOrEmpty(_curWorld) && GameBridge.WorldName != _curWorld)
                {
                    Debug.Log("[ChronicleClaw] Restart 换世界 · " + _curWorld + " → " + GameBridge.WorldName);
                    _forceNewLine = true;
                    { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { Restart(); } finally { WarnSlowBlock("Restart", t0); } }
                    return;
                }

                // 同名但 dna 变了：**不能一律另起线**。
                // life_dna 在载入期会抖动，以前这里只要变了就 Restart+另起线，
                // 结果同一个世界重启两三次就被切成 line_01/02/03，史书看着像丢了一半。
                // 现在只有「年份明显回退」（= 同名开了个新世界）才另起线；否则静默更新 dna 继续写。
                if (!string.IsNullOrEmpty(_curDna) && GameBridge.LifeDna != _curDna)
                {
                    bool rewound = _maxYear > 0 && GameBridge.Year >= 0 && _maxYear - GameBridge.Year >= 1;
                    if (rewound)
                    {
                        Debug.Log("[ChronicleClaw] Restart 同名新世界（年份回退 " + _maxYear + "→" + GameBridge.Year + "）· 另起线");
                        _forceNewLine = true;
                        Restart();
                        return;
                    }
                    Debug.Log("[ChronicleClaw] dna 变更但年份连续（" + GameBridge.Year + "）· 续写同线 · dna=" + GameBridge.LifeDna);
                    _curDna = GameBridge.LifeDna;
                    // 同一世界线里换了存档：旧世界的差分状态不能带进新载入的世界，
                    // 否则六国十城全部宗教/文化/氏族会被当成「刚刚出现」再记一遍（神鉴编年里那串重复句子）。
                    { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { RebaselineAfterReload(); } finally { WarnSlowBlock("RebaselineAfterReload", t0); } }
                }

                // 读档回退自证：第一条 Poll 把三个关键值写进日志，分支没触发时看这三者就知道为什么
                if (!_rewindLogged)
                {
                    _rewindLogged = true;
                    Debug.Log("[ChronicleClaw] 首次差分 · max=" + _maxYear + " · year=" + GameBridge.Year +
                              " · era=" + GameBridge.EraId());
                }

                _lastMonth = GameBridge.Month;

                // 启动静默期（见 Init）：期内不差分，期满重做基线（此时列表应已装配完）
                if (_settleUntil > 0f)
                {
                    if (UnityEngine.Time.realtimeSinceStartup < _settleUntil) { _diffTimer = 0f; return; }
                    _settleUntil = -1f;
                    { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { RebaselineAfterReload(); } finally { WarnSlowBlock("RebaselineAfterReload", t0); } }
                    Debug.Log("[ChronicleClaw] 启动静默期结束 · 重做基线 · 王 " + _king.Count + " · 城 " + _city.Count +
                              " · 单位表 " + (GameBridge.GetUnitList() == null ? -1 : GameBridge.GetUnitList().Count));
                    return;
                }

                // 纪元更替：换卷，并在新卷开头记一句
                string era = GameBridge.EraId();
                if (!string.IsNullOrEmpty(era))
                {
                    if (!string.IsNullOrEmpty(_lastEra) && era != _lastEra)
                    {
                        NoteEra(GameBridge.Year, era);
                        Emit("era", "era_changed", "纪元更替，自此入" + GameBridge.EraName() + "。", true);
                    }
                    _lastEra = era;
                }

                // 读档回退：年份倒退（≥1 年）视为另一条世界线，另起一卷。
                // 之前要求「倒退 > 2 年」是为了躲 dna 抖动，但同名新地图通常只从第 2 年回到第 1 年，
                // 结果新世界的历史被追加到旧线上（作者反馈「之前的历史正在覆盖」）。
                if (GameBridge.Year > _maxYear) _maxYear = GameBridge.Year;
                else if (GameBridge.Year >= 0 && _maxYear - GameBridge.Year >= 1)
                {
                    { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { Branch("读档回退"); } finally { WarnSlowBlock("Branch(读档回退)", t0); } }
                    return;
                }

                if (GameBridge.Year != _lastYear)
                {
                    _lastYear = GameBridge.Year;
                    { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { YearEntry(); } finally { WarnSlowBlock("YearEntry", t0); } }
                }

                // 炸弹/陨石这类掉落物可能只存在一瞬间，0.6 秒扫一次能抓到；
                // 早先是 0.25 秒，可油漆/草籽一刷就是成百上千个贴花，每 0.25 秒对每个掉落物做一次反射取值
                // 直接把帧率吃掉（作者：「油漆极其卡」）。0.6 秒 + 上限 600 个足够。
                _dropTimer += dt;
                if (_dropTimer >= 0.6f) { _dropTimer = 0f; DiffDrops(); }

                _diffTimer += dt;
                // 1.5 秒轮次到期时开一轮（单位轮次判定仍在 1.5s tick 边界做，扫描间隔与 unit_scan_interval 语义不变）；
                // 整轮拆成多个阶段跨若干帧执行，每帧差分预算 ≤ 3ms，消除「一帧串行跑完所有扫描」的百毫秒卡顿尖峰。
                if (!_roundActive && _diffTimer >= 1.5f)
                {
                    _diffTimer = 0f;
                    int every = Math.Max(1, CfgInt("unit_scan_interval") / 2);
                    _unitTick++;
                    _roundDoUnits = (_unitTick % every == 0);
                    _roundStage = 0;
                    _roundActive = true;
                }
                if (_roundActive)
                {
                    _pollSliceT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    _pollSliceTiming = true;
                    try { StepDiffRound(); }
                    finally { _pollSliceTiming = false; }
                }
            }
            catch (Exception e)
            {
                LastMessage = "采集异常：" + e.Message;
                Debug.LogError("[ChronicleClaw] Poll: " + e);
            }
        }

        static void Snapshot(Dictionary<long, string> map, string field)
        {
            map.Clear();
            IList list = GameBridge.GetList(field, field == "kingdoms" ? "Kingdom" : "City");
            if (list == null) { _listError = field + " 取不到"; return; }
            for (int i = 0; i < list.Count; i++)
            {
                object o = list[i];
                if (o == null) continue;
                map[IdOf(o, i)] = SigOf(o);
            }
        }

        static long IdOf(object o, int fallback)
        {
            object v = GameBridge.Get(o, "id");
            if (v == null)
            {
                object d = GameBridge.Call(o, "getMetaData");
                if (d != null) v = GameBridge.Get(d, "id");
            }
            if (v == null) return fallback + 1;
            try { return Convert.ToInt64(v); } catch { return fallback + 1; }
        }

        static string NameOf(object o)
        {
            string s = GameBridge.Str(o, "name", "");
            if (!string.IsNullOrEmpty(s)) return s;

            object v = GameBridge.Call(o, "get_name");
            if (v != null)
            {
                s = v.ToString();
                if (!string.IsNullOrEmpty(s) && s != "(null)") return s;
            }

            // 名字实际挂在 getMetaData() 返回的数据对象上（BaseSystemData.name）
            object data = GameBridge.Call(o, "getMetaData");
            if (data != null)
            {
                s = GameBridge.Str(data, "name", "");
                if (!string.IsNullOrEmpty(s)) return s;
                s = GameBridge.Str(data, "custom_name", "");
                if (!string.IsNullOrEmpty(s)) return s;
            }

            object d2 = GameBridge.Get(o, "data");
            if (d2 == null) d2 = GameBridge.Get(o, "_data");
            if (d2 != null)
            {
                s = GameBridge.Str(d2, "name", "");
                if (!string.IsNullOrEmpty(s)) return s;
            }
            return "(无名)";
        }

        /// <summary>王国的签名含国王名，用于检出继位。</summary>
        static string SigOf(object o)
        {
            string name = NameOf(o);
            object king = GameBridge.Get(o, "king");
            if (king == null) return name;
            return name + "|" + NameOf(king);
        }

        static void Diff(Dictionary<long, string> map, string field, bool isKingdom)
        {
            IList list = GameBridge.GetList(field, field == "kingdoms" ? "Kingdom" : "City");
            if (list == null) return;

            Dictionary<long, string> now = new Dictionary<long, string>();
            Dictionary<long, object> objs = new Dictionary<long, object>();
            for (int i = 0; i < list.Count; i++)
            {
                object o = list[i];
                if (o == null) continue;
                // 王国通道只认「真王国」：游戏把无主城市挂在隐藏的中立国下，那些一冒头就被记成
                // 「XX 立国」，是长期存在的假事件来源（见 GameBridge.IsRealm 注释）。
                if (isKingdom && !GameBridge.IsRealm(o)) continue;
                long id = IdOf(o, i);
                now[id] = SigOf(o);
                objs[id] = o;
            }

            foreach (KeyValuePair<long, string> kv in now)
            {
                string old;
                if (!map.TryGetValue(kv.Key, out old))
                {
                    string line;
                    if (isKingdom)
                    {
                        line = Split(kv.Value, 0) + " 立国。";
                        _kingSince[kv.Key] = GameBridge.Year;
                        _kingdomFounded[kv.Key] = GameBridge.Year;
                    }
                    else
                    {
                        string owner = "";
                        object co;
                        if (objs.TryGetValue(kv.Key, out co) && co != null)
                        {
                            object kd = GameBridge.Get(co, "kingdom");
                            if (kd != null) owner = NameOf(kd);
                        }
                        line = Split(kv.Value, 0) + " 建城" +
                               (string.IsNullOrEmpty(owner) ? "。" : "，属 " + owner + "。");
                        _cityFounded[kv.Key] = GameBridge.Year;   // 神鉴城市行显示「立于第 N 年」
                    }
                    object focus;
                    if (!objs.TryGetValue(kv.Key, out focus)) focus = null;
                    EmitObj(isKingdom ? "kingdom" : "city",
                         isKingdom ? "kingdom_new" : "city_new", line, true,
                         (isKingdom ? "K:" : "C:") + kv.Key, Split(kv.Value, 0),
                         isKingdom ? KingdomFocus(focus) : focus,
                         isKingdom ? "kingdom_new" : "city_new");
                }
                else if (old != kv.Value)
                {
                    string on = Split(old, 0), nn = Split(kv.Value, 0);
                    string rmode = CfgText("rename_mode");
                    if (on != nn && rmode != "关" && (isKingdom || rmode == "全部"))
                    {
                        object rf;
                        if (!objs.TryGetValue(kv.Key, out rf)) rf = null;
                        if (CfgBool("rename_delay"))
                        {
                            // 延迟一年落条，防手滑；旧条目仍不回改
                            string rk = (isKingdom ? "K:" : "C:") + kv.Key;
                            _pendingRenames[rk] = new PendingRename
                            {
                                body = on + " 改称 " + nn + "。", eid = rk, names = nn, focus = rf
                            };
                        }
                        else
                            EmitObj("rename", "renamed", on + " 改称 " + nn + "。", true,
                                    (isKingdom ? "K:" : "C:") + kv.Key, nn, rf, "renamed");
                    }
                    if (isKingdom)
                    {
                        string ok = Split(old, 1), nk = Split(kv.Value, 1);
                        if (ok != nk && !string.IsNullOrEmpty(nk))
                        {
                            string body;
                            int since;
                            if (_kingSince.TryGetValue(kv.Key, out since) && GameBridge.Year >= since)
                            {
                                string span = "在位 " + (GameBridge.Year - since).ToString("N0") + " 年";
                                // 旧王的名字快照有时取不到（退位/死亡那轮对象已换），别写成「X王  在位 26 年」
                                body = string.IsNullOrEmpty(ok)
                                     ? nn + " 王 易主，前任" + span + "，" + nk + " 继位。"
                                     : nn + " 王 " + ok + " " + span + "，" + nk + " 继位。";
                            }
                            else
                                body = nn + " 王 " + nk + " 即位。";
                            _kingSince[kv.Key] = GameBridge.Year;
                            object ko = null;
                            if (objs.TryGetValue(kv.Key, out ko)) ko = GameBridge.Get(ko, "king");
                            string kingEid = "K:" + kv.Key + (ko == null ? "" : "|U:" + ObjId(ko));
                            EmitObj("crown", "king_new", body, true, kingEid, nn + "|" + nk,
                                    KingdomFocus(objs.ContainsKey(kv.Key) ? objs[kv.Key] : null), "king_new");
                        }
                    }
                }
            }
            foreach (KeyValuePair<long, string> kv in map)
            {
                if (!now.ContainsKey(kv.Key))
                {
                    // 被 IsRealm 过滤掉的中立/非文明“王国”仍在列表里，只是不配入史——
                    // 不能把它们当成亡国（否则升级后的第一轮会冒出一串假灭国）。
                    bool stillListed = false;
                    if (isKingdom)
                        for (int i = 0; i < list.Count; i++)
                        {
                            object o = list[i];
                            if (o != null && IdOf(o, i) == kv.Key) { stillListed = true; break; }
                        }
                    if (stillListed) continue;

                    string dead = Split(kv.Value, 0);
                    object gone = null;
                    for (int i = 0; i < list.Count; i++)
                    {
                        object o = list[i];
                        if (o != null && IdOf(o, i) == kv.Key) { gone = o; break; }
                    }
                    // 设计定稿 §5.3：亡国句要带「历 N 年」（此前只有一句「X 亡。」，太秃）
                    int founded;
                    bool hasFounded = _kingdomFounded.TryGetValue(kv.Key, out founded) && founded >= 0;
                    string deathBody = dead + (isKingdom ? " 亡。" : " 毁。");
                    if (isKingdom && hasFounded && GameBridge.Year >= founded)
                        deathBody = dead + " 亡。历 " + (GameBridge.Year - founded).ToString("N0") + " 年。";
                    EmitObj(isKingdom ? "kingdom" : "city",
                         isKingdom ? "kingdom_destroyed" : "city_destroyed",
                         deathBody, true,
                         (isKingdom ? "K:" : "C:") + kv.Key, dead,
                         isKingdom ? KingdomFocus(gone) : gone,
                         isKingdom ? "kingdom_destroyed" : "city_destroyed");
                    if (isKingdom && !string.IsNullOrEmpty(dead) )
                    {
                        string span = hasFounded
                            ? "，立于第 " + founded.ToString("N0") + " 年 · 亡于第 " + GameBridge.Year.ToString("N0") +
                              " 年，历 " + Math.Max(0, GameBridge.Year - founded).ToString("N0") + " 年"
                            : "，亡于第 " + GameBridge.Year.ToString("N0") + " 年";
                        if (!DeadNames.Contains(dead)) DeadNames.Add(dead + span);
                    }
                    // 活档案只标状态，属性留最后一帧——这一轮对象已不在列表里，现场读只能是空。
                    Registry.MarkGone((isKingdom ? "K:" : "C:") + kv.Key, GameBridge.Year, false);
                }
            }

            // 神鉴用的当前状态
            if (isKingdom)
            {
                KingdomRows.Clear();
                foreach (KeyValuePair<long, string> kv in now)
                {
                    KingdomRow row = new KingdomRow();
                    row.name = Split(kv.Value, 0);
                    row.king = Split(kv.Value, 1);
                    int f0;
                    row.founded = _kingdomFounded.TryGetValue(kv.Key, out f0) ? f0 : -1;
                    object o;
                    if (objs.TryGetValue(kv.Key, out o) && o != null)
                    {
                        IList cl = GameBridge.Get(o, "cities") as IList;
                        row.cities = cl == null ? 0 : cl.Count;
                        object pop = GameBridge.Get(o, "count");
                        if (pop is int) row.population = (int)pop;
                        else { IList ul = GameBridge.Get(o, "units") as IList; if (ul != null) row.population = ul.Count; }

                        // 活档案：国教/文化/语言/氏族在王国数据里是 **id**，不是对象，得转成名字；
                        // 已消散的群体也在档里，所以老国教仍能显示。
                        // 注意：这四组 id 挂在 `data`（KingdomData）上，包装对象上读不到——
                        // 以前用 `GameBridge.Int` 直读，所以神鉴里「国教/文化/语言/氏族」全是空的。
                        int clanId = GameBridge.DeepInt(o, "royal_clan_id", -1);
                        int relId = GameBridge.DeepInt(o, "id_religion", -1);
                        int culId = GameBridge.DeepInt(o, "id_culture", -1);
                        int langId = GameBridge.DeepInt(o, "id_language", -1);
                        int capId = GameBridge.DeepInt(o, "capitalID", -1);
                        string capName = CapitalNameOf(o, capId);
                        string motto = GameBridge.DeepStr(o, "motto", "");
                        int kings = GameBridge.DeepInt(o, "total_kings", -1);
                        int rx, ry;
                        PosOf(KingdomFocus(o, capId), out rx, out ry);
                        Registry.TouchKingdom(kv.Key, row.name, row.king, row.cities, row.population,
                            Registry.GroupName("clan", clanId),
                            Registry.GroupName("religion", relId),
                            Registry.GroupName("culture", culId),
                            Registry.GroupName("language", langId),
                            capName, motto, kings,
                            rx, ry);
                        TouchKingdomExtra(o, kv.Key);
                        // 收录门槛之三：曾任国教 / 王室氏族 / 官方文化 / 官方语言。
                        // 群体的 id 在国亡之后就读不到了，只能趁它还在位时把话记下。
                        Registry.MarkOfficial("clan", clanId.ToString(), row.name);
                        Registry.MarkOfficial("religion", relId.ToString(), row.name);
                        Registry.MarkOfficial("culture", culId.ToString(), row.name);
                        Registry.MarkOfficial("language", langId.ToString(), row.name);
                    }
                    KingdomRows.Add(row);
                }
            }
            else
            {
                CityRows.Clear();
                bool needDump = false;
                object sample = null;
                foreach (KeyValuePair<long, string> kv in now)
                {
                    string n = Split(kv.Value, 0);
                    CityRow cr = new CityRow();
                    cr.name = n;
                    // 建城年：city_new 事件那年记进 _cityFounded
                    int f;
                    cr.founded = _cityFounded.TryGetValue(kv.Key, out f) ? f : -1;
                    object o;
                    if (objs.TryGetValue(kv.Key, out o) && o != null)
                    {
                        // 王国名：city.kingdom → metadata.name
                        object kd = GameBridge.Get(o, "kingdom");
                        if (kd != null)
                        {
                            cr.kingdom = MetaObjName(kd);
                        }
                        // 人口：防御式试 count / population / units 列表
                        object pop = GameBridge.Get(o, "count");
                        if (pop is int) cr.population = (int)pop;
                        else
                        {
                            object pop2 = GameBridge.Get(o, "population");
                            if (pop2 is int) cr.population = (int)pop2;
                            else
                            {
                                IList ul = GameBridge.Get(o, "units") as IList;
                                if (ul != null) cr.population = ul.Count;
                            }
                        }
                        int cx, cy;
                        bool hasPos = PosOf(o, out cx, out cy);
                        Registry.TouchCity(kv.Key, n, cr.kingdom, cr.population,
                            Registry.GroupName("religion", GameBridge.DeepInt(o, "id_religion", -1)),
                            Registry.GroupName("culture", GameBridge.DeepInt(o, "id_culture", -1)),
                            Registry.GroupName("language", GameBridge.DeepInt(o, "id_language", -1)),
                            hasPos ? cx : -1, hasPos ? cy : -1);
                        TouchCityExtra(o, kv.Key);
                        // 2026-12-21：记下城当前属国的 id——《王国志》要按国列「城邑」。
                        int kidNow = GameBridge.DeepInt(o, "kingdomID", -1);
                        if (kidNow >= 0) Registry.SetAttr("C:" + kv.Key, "kid", kidNow.ToString());
                    }
                    CityRows.Add(cr);
                    if (!needDump && n == "(无名)")
                    {
                        needDump = true;
                        if (objs.TryGetValue(kv.Key, out o)) sample = o;
                    }
                }
                if (needDump) DumpNameCandidates(sample);
            }

            map.Clear();
            foreach (KeyValuePair<long, string> kv in now) map[kv.Key] = kv.Value;
            if (!isKingdom)
            {
                _cityObjs.Clear();
                foreach (KeyValuePair<long, object> kv in objs) _cityObjs[kv.Key] = kv.Value;
            }
        }

        static string Split(string sig, int idx)
        {
            string[] p = sig.Split('|');
            return idx < p.Length ? p[idx] : "";
        }

        // 只写一次：把对象的命名相关成员全倒进自检，用来定位取值路径
        static bool _nameDumped;

        static void DumpNameCandidates(object o)
        {
            if (_nameDumped || o == null) return;
            _nameDumped = true;
            try
            {
                Type t = o.GetType();
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("—— 命名诊断 " + t.Name + " ——");
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i].GetParameters().Length == 0 && ms[i].Name.ToLowerInvariant().Contains("name"))
                        sb.AppendLine("M " + ms[i].Name);
                FieldInfo[] fs = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < fs.Length; i++)
                    if (fs[i].Name.ToLowerInvariant().Contains("name"))
                        sb.AppendLine("F " + fs[i].Name + " : " + fs[i].FieldType.Name);
                sb.AppendLine("get_name 结果: [" + GameBridge.Str(o, "name", "<null>") + "]");
                try
                {
                    object gn = GameBridge.Call(o, "get_name");
                    sb.AppendLine("Call get_name: [" + (gn == null ? "null" : gn.ToString()) + "]");
                }
                catch (Exception ex) { sb.AppendLine("Call get_name 抛: " + ex.GetType().Name + " " + ex.Message); }

                object meta = GameBridge.Call(o, "getMetaData");
                sb.AppendLine("getMetaData: " + (meta == null ? "null" : meta.GetType().Name));
                if (meta != null)
                {
                    sb.AppendLine("  data.name = [" + GameBridge.Str(meta, "name", "<null>") + "]");
                    sb.AppendLine("  data.custom_name = [" + GameBridge.Str(meta, "custom_name", "<null>") + "]");
                    sb.AppendLine("  data.id = [" + GameBridge.Str(meta, "id", "<null>") + "]");
                }
                // 2026-12-21：_selfcheck.txt 退役；命名诊断改为只在诊断开关打开时落到 _diag_name.txt
                if (DiagOn()) File.AppendAllText(Path.Combine(RootDir, "_diag_name.txt"), sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ---------- 年度统计 ----------

        static void YearEntry()
        {
            FlushSpeciesDeaths();   // 物种死亡按年合写（螃蟹这类不再每轮刷屏）
            MaybeSnapshot(GameBridge.Year);
            if (GameBridge.Year / 1000 != _millennium) RebuildMillenniumIndex();
            // 去年挂起的改名到今年才落条（定稿 §7 延迟确认）
            if (_pendingRenames.Count > 0)
            {
                foreach (KeyValuePair<string, PendingRename> kv in _pendingRenames)
                    EmitObj("rename", "renamed", kv.Value.body, true,
                            kv.Value.eid, kv.Value.names, kv.Value.focus, "renamed");
                _pendingRenames.Clear();
            }
            FlushExpiredArmyCapWaves();   // 易将潮落定（平时：连续几年不再易将；战时：等战歇）→ 一潮落一条
            List<string> parts = new List<string>();
            AddDelta(parts, "kingdomsCreated", "立国");
            AddDelta(parts, "kingdomsDestroyed", "灭国");
            AddDelta(parts, "citiesCreated", "建城");
            AddDelta(parts, "citiesDestroyed", "毁城");
            AddDelta(parts, "warsStarted", "战起");
            AddDelta(parts, "peacesMade", "和议");
            AddDelta(parts, "religionsCreated", "立教");
            AddDelta(parts, "culturesCreated", "新文化");
            AddDelta(parts, "languagesCreated", "新语");
            AddDelta(parts, "deaths", "亡", 20);

            if (parts.Count == 0) { _yearDetails.Clear(); return; }

            StringBuilder sb = new StringBuilder();
            sb.Append("此年：").Append(string.Join("，", parts.ToArray())).Append("。");
            Emit("stats", "year_summary", sb.ToString(), false);
            _yearDetails.Clear();   // 名单只属于刚被总结的那一年
        }

        // 当年各统计项的主语名单：id → 统计标签；有名单就输出「建城 2：Gos、Xyz」
        static readonly Dictionary<string, string> YearDetailLabels = new Dictionary<string, string>
        {
            { "kingdom_new", "立国" }, { "kingdom_destroyed", "灭国" },
            { "city_new", "建城" }, { "city_destroyed", "毁城" },
            { "war_start", "战起" }, { "war_end", "和议" },
            { "religion_new", "立教" }, { "culture_new", "新文化" }, { "language_new", "新语" },
        };
        static readonly Dictionary<string, List<string>> _yearDetails = new Dictionary<string, List<string>>();

        static void CollectYearDetail(string id, string body)
        {
            string label;
            if (!YearDetailLabels.TryGetValue(id, out label)) return;
            // 主语提取：战争句是「A 与 B 开战。」→ 去尾取整对；其余取第一个空格前的名字
            string s = body;
            int dot = s.IndexOf('。');
            if (dot >= 0) s = s.Substring(0, dot);
            string name;
            // 群体句是「文化「Odod Fon」现于世间。」——直接取「」里的名字，
            // 按空格切会切出「文化「Odod」这种半截（年度总结的乱码就是它）。
            int lq = s.IndexOf('「'), rq = s.IndexOf('」');
            if (lq >= 0 && rq > lq) name = s.Substring(lq + 1, rq - lq - 1);
            else if (id == "war_start" && s.EndsWith("开战")) name = s.Substring(0, s.Length - 2).Trim();
            else if (id == "war_end" && (s.EndsWith("罢兵言和") || s.EndsWith("战火止息")))
                name = s.EndsWith("战火止息") ? "" : s.Substring(0, s.Length - 4).Trim();
            else
            {
                int sp = s.IndexOf(' ');
                name = sp > 0 ? s.Substring(0, sp) : s;
            }
            if (string.IsNullOrEmpty(name)) return;
            List<string> list;
            if (!_yearDetails.TryGetValue(label, out list)) { list = new List<string>(); _yearDetails[label] = list; }
            if (list.Count < 20 && !list.Contains(name)) list.Add(name);
        }

        static void AddDelta(List<string> parts, string key, string label, int min = 0)
        {
            int now = GameBridge.StatInt(key);
            int was;
            _base.TryGetValue(key, out was);
            int d = now - was;
            _base[key] = now;
            if (d > 0 && d >= min)
            {
                List<string> names;
                if (_yearDetails.TryGetValue(label, out names) && names.Count > 0)
                    parts.Add(label + " " + d.ToString("N0") + "：" + string.Join("、", names.ToArray()));
                else
                    parts.Add(label + " " + d.ToString("N0"));
            }
        }

        // ---------- 名人登记簿 / 列传 ----------
        // 榜单是 UI 缓存不能抄；这里从我们自己的事件里自算：
        // 凡「继位 / 神垂青 / 神降身 / 赐名 / 神之编辑」的主语都登记，
        // 但入册要过门槛（§10.4）；无数据者只留不汰。

        /// <summary>eid 字段（"K:12|U:56"）里是否含某一段。</summary>
        internal static bool EidHas(string eidField, string want)
        {
            if (string.IsNullOrEmpty(eidField) || string.IsNullOrEmpty(want)) return false;
            string[] p = eidField.Split('|');
            for (int i = 0; i < p.Length; i++) if (p[i] == want) return true;
            return false;
        }

        /// <summary>某实体（"K:12" / "C:5" / "R:3"）的编年：志的第二段。</summary>
        // 志页每帧都要这一条实体的编年与世系。原先每帧全表扫 3000 条 ×2，开着志页就白烧 CPU。
        // 缓存以「条目数 + 首条引用」为键：历史只追加，这两个不变就是同一份。
        static readonly Dictionary<string, List<Entry>> _ofCache = new Dictionary<string, List<Entry>>();
        static readonly Dictionary<string, List<string>> _kingCache = new Dictionary<string, List<string>>();
        static int _ofCount = -1;
        static object _ofFirst;

        static void TouchOfCache()
        {
            object first = Entries.Count > 0 ? Entries[0] : null;
            if (_ofCount == Entries.Count && ReferenceEquals(first, _ofFirst)) return;
            _ofCount = Entries.Count; _ofFirst = first;
            _ofCache.Clear(); _kingCache.Clear();
        }

        /// <summary>编年排序：年 → 月。Entries 是「读档合并的旧史 + 本线追加的新条」，追加段不保证年份有序，
        /// 志页的编年/战事列表必须按这条比一次才顺（2026-12-21）。</summary>
        static int EntryCmp(Entry a, Entry b)
        {
            if (a.year != b.year) return a.year.CompareTo(b.year);
            if (a.month != b.month) return a.month.CompareTo(b.month);
            return 0;
        }

        internal static List<Entry> EntriesOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return new List<Entry>();
            TouchOfCache();
            List<Entry> hit;
            if (_ofCache.TryGetValue(id, out hit)) return hit;
            List<Entry> r = new List<Entry>();
            HashSet<string> seen = new HashSet<string>();   // 同一条目只列一次（防多线合并后的重影）
            for (int i = 0; i < Entries.Count; i++)
                if (EidHas(Entries[i].eid, id))
                {
                    string k = Entries[i].year + "\u0001" + Entries[i].id + "\u0001" + Entries[i].text;
                    if (!seen.Add(k)) continue;
                    r.Add(Entries[i]);
                }
            r.Sort(EntryCmp);
            _ofCache[id] = r;
            return r;
        }

        internal sealed class ReignSeg
        {
            internal Entry e;
            internal string name = "", uid = "";
            internal int start, end;
        }

        /// <summary>把一个国的 king_new 整理成单条世界线上的连续世系。
        /// LoadHistory 会把同世界多条回放线的条目合并进 Entries，直接按出现顺序取 next.year 会把
        /// 不同回放线的加冕交错排成「198–155」这种时间倒挂。这里优先取当前线（_lineIndex）的加冕；
        /// 当前线没有则取条目最多的那条线，再按 (年,月,seq) 排序、合并相邻同一人 1 年内的重复加冕。</summary>
        static List<ReignSeg> CleanReigns(string kid)
        {
            List<ReignSeg> res = new List<ReignSeg>();
            if (string.IsNullOrEmpty(kid)) return res;
            string want = "K:" + kid;
            Dictionary<int, List<Entry>> byLine = new Dictionary<int, List<Entry>>();
            List<Entry> all = new List<Entry>();
            for (int i = 0; i < Entries.Count; i++)
            {
                Entry e = Entries[i];
                if (e.id != "king_new" || !EidHas(e.eid, want)) continue;
                all.Add(e);
                List<Entry> sub;
                if (!byLine.TryGetValue(e.line, out sub)) { sub = new List<Entry>(); byLine[e.line] = sub; }
                sub.Add(e);
            }
            if (all.Count == 0) return res;

            List<Entry> seq = null;
            List<Entry> curSub;
            if (_lineIndex > 0 && byLine.TryGetValue(_lineIndex, out curSub) && curSub.Count > 0) seq = curSub;
            else
            {
                int bestCount = -1, bestLine = -1;
                foreach (KeyValuePair<int, List<Entry>> kv in byLine)
                {
                    if (kv.Value.Count > bestCount || (kv.Value.Count == bestCount && kv.Key > bestLine))
                    { bestCount = kv.Value.Count; bestLine = kv.Key; seq = kv.Value; }
                }
            }
            if (seq == null) seq = all;

            seq = new List<Entry>(seq);
            seq.Sort(delegate (Entry a, Entry b)
            {
                if (a.year != b.year) return a.year.CompareTo(b.year);
                if (a.month != b.month) return a.month.CompareTo(b.month);
                return a.seq.CompareTo(b.seq);
            });

            for (int i = 0; i < seq.Count; i++)
            {
                string nm = BioName(seq[i]);
                if (string.IsNullOrEmpty(nm)) continue;
                string uid = EidPart(seq[i].eid, "U:");
                int st = seq[i].year;
                if (res.Count > 0)
                {
                    ReignSeg prev = res[res.Count - 1];
                    bool samePerson = (uid.Length > 0 && prev.uid == uid) || prev.name == nm;
                    if (samePerson && st - prev.start <= 1) continue;
                    if (st < prev.start) st = prev.start;
                }
                res.Add(new ReignSeg { e = seq[i], name = nm, uid = uid, start = st, end = st });
            }
            return res;
        }

        /// <summary>王位世系：从这个国的历次 king_new 还原「王名 即位–止年」（单线清理，不倒挂）。
        /// 末任到亡国年为止；国还在则到现在。</summary>
        internal static List<string> KingLine(string kid)
        {
            string want = "K:" + kid;
            TouchOfCache();
            Registry.Row kr0 = Registry.Find(want);
            string lastSig = "";
            if (Entries.Count > 0)
            {
                Entry le = Entries[Entries.Count - 1];
                lastSig = le.year + ":" + le.month + ":" + (le.body == null ? 0 : le.body.GetHashCode());
            }
            string ck = want + "|" + _lineIndex + "|" + Entries.Count + "|" + lastSig + "|" + GameBridge.Year + "|"
                      + (kr0 == null ? -1 : kr0.state) + "|" + (kr0 == null ? -1 : kr0.death);
            List<string> hit;
            if (_kingCache.TryGetValue(ck, out hit)) return hit;

            List<ReignSeg> segs = CleanReigns(kid);
            List<string> outl = new List<string>();
            Registry.Row kr = kr0 != null ? kr0 : Registry.Find(want);
            bool gone = kr != null && kr.state == Registry.StateGone;
            for (int i = 0; i < segs.Count; i++)
            {
                int start = segs[i].start;
                int end = i < segs.Count - 1 ? segs[i + 1].start
                        : (gone && kr.death >= 0 ? kr.death
                        : (GameBridge.Year >= 0 ? GameBridge.Year : start));
                if (end < start) end = start;
                outl.Add(segs[i].name + "　" + start.ToString("N0") + "–" + end.ToString("N0"));
            }
            if (_kingCache.Count > 64) _kingCache.Clear();
            _kingCache[ck] = outl;
            return outl;
        }

        // ---------- 王国志：战事与国别编年（2026-12-21 加） ----------
        // war_start / war_end 的 eid 本轮才修真（main_attacker 实测是 Kingdom 对象不是 Int64，旧路
        // Convert 抛异常被吞，eid 一直为空），所以老条目只能拿「名字快照」认领：
        // ename 运行时是 "A|B"（开战双方）、"A 与 B"（单段）或 "A 向世间宣战"（全面战争）。

        static bool WarNameHas(string ename, string name)
        {
            if (string.IsNullOrEmpty(ename) || string.IsNullOrEmpty(name)) return false;
            string[] ps = ename.Split('|');
            for (int i = 0; i < ps.Length; i++)
            {
                string p = ps[i].Trim();
                if (p.Length == 0) continue;
                if (p == name) return true;
                if (p.EndsWith(" 向世间宣战", StringComparison.Ordinal) &&
                    p.Substring(0, p.Length - 6).Trim() == name) return true;
                int w = p.IndexOf(" 与 ", StringComparison.Ordinal);
                if (w > 0)
                {
                    if (p.Substring(0, w).Trim() == name) return true;
                    if (p.Substring(w + 3).Trim() == name) return true;
                }
            }
            return false;
        }

        /// <summary>某国的战事条目（开战/罢兵）。eid 认领，或按名字快照认领（老档 eid 空）。</summary>
        internal static List<Entry> WarEntriesOf(Registry.Row kr)
        {
            if (kr == null) return new List<Entry>();
            TouchOfCache();
            string ck = kr.id + "|W";
            List<Entry> hit;
            if (_ofCache.TryGetValue(ck, out hit)) return hit;
            List<string> names = new List<string>();
            if (!string.IsNullOrEmpty(kr.name)) names.Add(kr.name);
            for (int i = 0; i < kr.alias.Count; i++)
                if (!string.IsNullOrEmpty(kr.alias[i]) && !names.Contains(kr.alias[i])) names.Add(kr.alias[i]);
            List<Entry> r = new List<Entry>();
            for (int i = 0; i < Entries.Count; i++)
            {
                Entry e = Entries[i];
                if (e.id != "war_start" && e.id != "war_end") continue;
                bool ok = EidHas(e.eid, kr.id);
                if (!ok)
                    for (int k = 0; k < names.Count && !ok; k++) ok = WarNameHas(e.ename, names[k]);
                if (ok) r.Add(e);
            }
            r.Sort(EntryCmp);
            _ofCache[ck] = r;
            return r;
        }

        /// <summary>王国志「编年」用：eid 认领的条目 + 名字认领的战事（老档战事无 eid，否则永不列）。</summary>
        internal static List<Entry> KingdomEntriesOf(Registry.Row kr)
        {
            if (kr == null) return new List<Entry>();
            TouchOfCache();
            string ck = kr.id + "|KE";
            List<Entry> hit;
            if (_ofCache.TryGetValue(ck, out hit)) return hit;
            HashSet<Entry> wars = new HashSet<Entry>(WarEntriesOf(kr));
            List<Entry> r = new List<Entry>();
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < Entries.Count; i++)
            {
                Entry e = Entries[i];
                if (!EidHas(e.eid, kr.id) && !wars.Contains(e)) continue;
                string k = e.year + "\u0001" + e.id + "\u0001" + e.text;
                if (!seen.Add(k)) continue;
                r.Add(e);
            }
            r.Sort(EntryCmp);
            _ofCache[ck] = r;
            return r;
        }

        // ---------- 群体志「编年」（2026-12-21 加） ----------
        // 宗教/文化/语言/氏族/军队的 group 事件 eid 就是档案 id（R: / Cu: / L: / Cl: / Am:）；
        // 联盟例外——事件 eid 是「A:<id>」（后面还挂 |K: 国 id），档案 id 却是「Al:<id>」，
        // 此前直接 EntriesOf("Al:..") 永远对不上，联盟志的编年一直是空的。
        internal static string GroupEidOf(Registry.Row kr)
        {
            if (kr == null || kr.kind != Registry.KindGroup) return "";
            if (kr.sub == "alliance" && kr.id.StartsWith("Al:", StringComparison.Ordinal))
                return "A:" + kr.id.Substring(3);
            return kr.id;
        }

        static bool RoyalClanHit(string text, string name)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(name)) return false;
            return text.IndexOf("王室氏族 " + name + "。", StringComparison.Ordinal) >= 0
                || text.IndexOf("王室氏族 " + name + " 绝", StringComparison.Ordinal) >= 0
                || text.IndexOf("改称 " + name + "。", StringComparison.Ordinal) >= 0;
        }

        /// <summary>群体志「编年」：eid 认领的群体条目；氏族另把原版世界提示里的
        /// 「某国立 / 改称 / 绝王室氏族 X」（eid 挂在王国 K: 上）按名字认领过来。</summary>
        internal static List<Entry> GroupEntriesOf(Registry.Row kr)
        {
            if (kr == null || kr.kind != Registry.KindGroup) return new List<Entry>();
            List<Entry> baseL = EntriesOf(GroupEidOf(kr));
            if (kr.sub != "clan") return baseL;
            TouchOfCache();
            string ck = kr.id + "|KRC";
            List<Entry> hit;
            if (_ofCache.TryGetValue(ck, out hit)) return hit;
            List<string> names = new List<string>();
            if (!string.IsNullOrEmpty(kr.name)) names.Add(kr.name);
            for (int i = 0; i < kr.alias.Count; i++)
                if (!string.IsNullOrEmpty(kr.alias[i]) && !names.Contains(kr.alias[i])) names.Add(kr.alias[i]);
            List<Entry> r = new List<Entry>(baseL);
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < r.Count; i++) seen.Add(r[i].year + "\u0001" + r[i].id + "\u0001" + r[i].text);
            for (int i = 0; i < Entries.Count; i++)
            {
                Entry e = Entries[i];
                if (e.id != "kingdom_royal_clan_new" && e.id != "kingdom_royal_clan_changed" && e.id != "kingdom_royal_clan_dead") continue;
                bool ok = false;
                for (int k = 0; k < names.Count && !ok; k++) ok = RoyalClanHit(e.text, names[k]);
                if (!ok) continue;
                if (seen.Add(e.year + "\u0001" + e.id + "\u0001" + e.text)) r.Add(e);
            }
            r.Sort(EntryCmp);
            _ofCache[ck] = r;
            return r;
        }

        // ---------- 神鉴「谋 战」：计划与阴谋 / 战争 两本账（2026-12-21 加） ----------
        // 数据全在编年条目里（plot_start/plot_end、war_start/war_end），这里把它们配成「一件事」：
        //   阴谋：同一场谋划的起意与了结按 eid 的 A:<key> 归键；同键里按「谋划者+名目」就近配对（后起先了）。
        //   战争：同一对交战国（两名字排序做键）的开战与和议先后配对（后开先和）。
        // 跨线合并会带出同一年同一事的重影：人、名目、年月、结局全同的并成一条。
        // 旧档的 eid / ename 可能残缺（plot eid 曾为空、war ename 是「A 与 B」整串），全部有回退。

        internal class PlotRec
        {
            public string key = "", who = "", pname = "", target = "";
            public int sy = -1, sm = -1, ey = -1, em = -1;
            public int state;                 // 0 未竟 / 1 事成 / 2 事败
            public int times = 1, ok, fail, open;   // 同一人同一名目并成一段后：凡几段、成/败/未竟各几（2026-12-22）
            public List<Entry> evs = new List<Entry>();
            internal string Sig() { return who + "|" + pname + "|" + target + "|" + sy + "|" + sm + "|" + ey + "|" + em + "|" + state + "|" + times; }
        }
        internal class WarRec
        {
            public string key = "", a = "", b = "";
            public int sy = -1, sm = -1, ey = -1, em = -1;
            public bool ended;
            public int line;                  // 瞬态：仅建账时按线配对用
            public List<Entry> evs = new List<Entry>();
            internal string Sig() { return a + "|" + b + "|" + sy + "|" + sm + "|" + ey + "|" + em; }
        }
        static List<PlotRec> _plotRecs;
        static List<WarRec> _warRecs;
        static int _mzCount = -1;
        static object _mzFirst;

        /// <summary>条目表变了（回载合并 / 追加）才重建两本账；只比条目数与首条引用，每帧调用也便宜。</summary>
        static void TouchMouZhan()
        {
            object first = Entries.Count > 0 ? (object)Entries[0] : null;
            if (_mzCount == Entries.Count && ReferenceEquals(first, _mzFirst) && _plotRecs != null && _warRecs != null) return;
            _mzCount = Entries.Count; _mzFirst = first;
            _plotRecs = BuildPlotRecs();
            _warRecs = BuildWarRecs();
        }
        internal static List<PlotRec> PlotRecs { get { TouchMouZhan(); return _plotRecs; } }
        internal static List<WarRec> WarRecs { get { TouchMouZhan(); return _warRecs; } }

        static string CutBetween(string s, string a, string b)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int i = s.IndexOf(a, StringComparison.Ordinal);
            if (i < 0) return "";
            i += a.Length;
            int j = s.IndexOf(b, i, StringComparison.Ordinal);
            if (j < 0) return "";
            return s.Substring(i, j - i).Trim();
        }

        internal static int EntryCmpSeq(Entry a, Entry b)
        {
            int c = EntryCmp(a, b);
            if (c != 0) return c;
            return a.seq.CompareTo(b.seq);
        }

        static bool PlotIsEnd(Entry e)
        {
            if (e.id == "plot_end") return true;
            if (e.id == "plot_start") return false;
            if (!string.IsNullOrEmpty(e.tpl)) return e.tpl.IndexOf("plot_end", StringComparison.Ordinal) >= 0;
            return (e.text ?? "").IndexOf("所谋", StringComparison.Ordinal) >= 0;
        }

        /// <summary>年×12+月，用于比先后（缺月份按 1 月算，缺年份返回 0）。</summary>
        static int PlotYm(int y, int m)
        {
            if (y < 0) return 0;
            if (m < 1) m = 1; else if (m > 12) m = 12;
            return y * 12 + m;
        }
        // 聚类窗口（2026-12-22）：同一人同一名目，下一段起意距上一段了结（或最后记载）在此月数内 → 并作一段。
        // 阴谋三年：跨线重影、连续多年反复施同一法术（Eke 泡泡护盾 256→294 十几条）都并成一条「凡 N 次」。
        // 战争六年：同一对交战国的开战/和议在不同世界线里年份参差，六年内视作同一场战事的反复记载。
        const int PlotMergeGap = 36;
        const int WarMergeGap = 72;

        static List<PlotRec> BuildPlotRecs()
        {
            List<Entry> es = new List<Entry>();
            for (int i = 0; i < Entries.Count; i++)
            {
                Entry e = Entries[i];
                // 只收真阴谋：同 cat 下还有联盟等条目（cat=war 里有 alliance_*），不能按 cat 一锅端
                bool hit = e.id == "plot_start" || e.id == "plot_end" ||
                           (!string.IsNullOrEmpty(e.tpl) && e.tpl.StartsWith("plot_", StringComparison.Ordinal));
                if (hit) es.Add(e);
            }
            es.Sort(EntryCmpSeq);
            // 配对按「线 + A:key」（2026-12-22）：跨线合并后不同世界线的 A: 编号会撞车，
            // 混在一起配对会张冠李戴（一条线的起意配到另一条线的了结）。先按线各配各的，再跨线聚类。
            Dictionary<string, List<PlotRec>> open = new Dictionary<string, List<PlotRec>>();
            List<PlotRec> raw = new List<PlotRec>();
            for (int i = 0; i < es.Count; i++)
            {
                Entry e = es[i];
                string txt = e.text ?? "";
                bool isEnd = PlotIsEnd(e);
                // 归键：eid 里的 A: 段；没有就退到「(年,月,谋划者)」——旧档 plot eid 曾为空
                string key = "";
                if (!string.IsNullOrEmpty(e.eid))
                {
                    string[] tk = e.eid.Split('|');
                    for (int k = 0; k < tk.Length; k++)
                        if (tk[k].StartsWith("A:", StringComparison.Ordinal)) { key = tk[k]; break; }
                }
                // 正文：「第 N 年，X月。谁 图谋「名目」…」「谁 所谋「名目」事成/事败…」
                string who = CutBetween(txt, "。", " 图谋");
                if (who.Length == 0) who = CutBetween(txt, "。", " 所谋");
                if (who.Length == 0 && !string.IsNullOrEmpty(e.ename))
                {
                    string en = e.ename;
                    int bar = en.IndexOf('|');
                    if (bar == 0) en = en.Substring(1);
                    else if (bar > 0) en = en.Substring(0, bar);
                    who = en.Trim();
                }
                if (key.Length == 0) key = "seed:" + e.year + ":" + e.month + ":" + who;
                string pn = CutBetween(txt, "「", "」");
                string tg = CutBetween(txt, "所图在 ", "。");
                int cm = tg.IndexOf('，');
                if (cm >= 0) tg = tg.Substring(0, cm).Trim();
                string okey = e.line + "|" + key;
                List<PlotRec> st;
                if (!open.TryGetValue(okey, out st)) { st = new List<PlotRec>(); open[okey] = st; }
                if (!isEnd)
                {
                    PlotRec r = new PlotRec();
                    r.key = key; r.who = who; r.pname = pn; r.sy = e.year; r.sm = e.month; r.state = 0;
                    r.times = 1; r.open = 1;
                    r.evs.Add(e);
                    raw.Add(r); st.Add(r);
                }
                else
                {
                    int state = !string.IsNullOrEmpty(e.tpl)
                        ? (e.tpl.IndexOf("ok", StringComparison.OrdinalIgnoreCase) >= 0 ? 1
                          : e.tpl.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 0)
                        : 0;
                    if (state == 0) state = txt.IndexOf("事败", StringComparison.Ordinal) >= 0 ? 2 : 1;
                    PlotRec hit = null;
                    for (int k = st.Count - 1; k >= 0; k--)
                        if (st[k].who == who && st[k].pname == pn) { hit = st[k]; break; }
                    if (hit == null && st.Count > 0) hit = st[st.Count - 1];
                    if (hit != null)
                    {
                        st.Remove(hit);
                        hit.ey = e.year; hit.em = e.month; hit.state = state;
                        hit.ok = state == 1 ? 1 : 0; hit.fail = state == 2 ? 1 : 0; hit.open = state == 0 ? 1 : 0;
                        if (tg.Length > 0 && hit.target.Length == 0) hit.target = tg;
                        hit.evs.Add(e);
                    }
                    else
                    {
                        PlotRec r = new PlotRec();
                        r.key = key; r.who = who; r.pname = pn; r.target = tg; r.ey = e.year; r.em = e.month; r.state = state;
                        r.times = 1;
                        r.ok = state == 1 ? 1 : 0; r.fail = state == 2 ? 1 : 0; r.open = state == 0 ? 1 : 0;
                        r.evs.Add(e);
                        raw.Add(r);
                    }
                }
            }

            // 聚类（2026-12-22）：同一谋划者、同一名目，下一段起意 <= 上一段最晚记载 + PlotMergeGap → 并作一段。
            // 结局就高：有过一次事成即「事成」，否则有败即「事败」，全无了结才「未竟」；成/败/未竟各自计数写进 words。
            Dictionary<string, List<PlotRec>> byWho = new Dictionary<string, List<PlotRec>>();
            for (int i = 0; i < raw.Count; i++)
            {
                PlotRec r = raw[i];
                string gk = r.who + "\u0001" + r.pname;
                List<PlotRec> g;
                if (!byWho.TryGetValue(gk, out g)) { g = new List<PlotRec>(); byWho[gk] = g; }
                g.Add(r);
            }
            List<PlotRec> res = new List<PlotRec>();
            foreach (KeyValuePair<string, List<PlotRec>> kv in byWho)
            {
                List<PlotRec> g = kv.Value;
                g.Sort(delegate (PlotRec x, PlotRec y)
                {
                    int xt = x.sy >= 0 ? PlotYm(x.sy, x.sm) : PlotYm(x.ey, x.em);
                    int yt = y.sy >= 0 ? PlotYm(y.sy, y.sm) : PlotYm(y.ey, y.em);
                    if (xt != yt) return xt.CompareTo(yt);
                    int xe = x.ey >= 0 ? PlotYm(x.ey, x.em) : xt, ye = y.ey >= 0 ? PlotYm(y.ey, y.em) : yt;
                    return xe.CompareTo(ye);
                });
                PlotRec cur = null;
                int maxEnd = 0;
                for (int i = 0; i < g.Count; i++)
                {
                    PlotRec r = g[i];
                    int stT = r.sy >= 0 ? PlotYm(r.sy, r.sm) : PlotYm(r.ey, r.em);
                    int enT = r.ey >= 0 ? PlotYm(r.ey, r.em) : stT;
                    int cand = stT > enT ? stT : enT;
                    if (cur == null || stT > maxEnd + PlotMergeGap)
                    {
                        cur = new PlotRec();
                        cur.who = r.who; cur.pname = r.pname; cur.key = r.key;
                        cur.times = 0; cur.ok = 0; cur.fail = 0; cur.open = 0;
                        res.Add(cur);
                        maxEnd = 0;
                    }
                    if (cand > maxEnd) maxEnd = cand;
                    cur.times += r.times;
                    cur.ok += r.ok; cur.fail += r.fail; cur.open += r.open;
                    if (r.sy >= 0 && (cur.sy < 0 || PlotYm(r.sy, r.sm) < PlotYm(cur.sy, cur.sm))) { cur.sy = r.sy; cur.sm = r.sm; }
                    if (r.ey >= 0 && (cur.ey < 0 || PlotYm(r.ey, r.em) > PlotYm(cur.ey, cur.em))) { cur.ey = r.ey; cur.em = r.em; }
                    if (cur.target.Length == 0 && r.target.Length > 0) cur.target = r.target;
                    for (int k = 0; k < r.evs.Count; k++) cur.evs.Add(r.evs[k]);
                }
            }
            for (int i = 0; i < res.Count; i++)
            {
                PlotRec r = res[i];
                r.state = r.ok > 0 ? 1 : (r.fail > 0 ? 2 : 0);
            }
            res.Sort(delegate (PlotRec x, PlotRec y)
            {
                int xy = x.sy >= 0 ? x.sy : x.ey, yy = y.sy >= 0 ? y.sy : y.ey;
                if (xy != yy) return yy.CompareTo(xy);
                int xm = x.sy >= 0 ? x.sm : x.em, ym = y.sy >= 0 ? y.sm : y.em;
                return ym.CompareTo(xm);
            });
            return res;
        }

        /// <summary>战事条目的「双方」：新条 ename 是 "A|B"；旧条是 "A 与 B" 或 "A 向世间宣战" 整串。
        /// 拿不到就退回正文（「…。A 与 B 开战。」）。</summary>
        static void SplitWarSides(Entry e, out string a, out string b)
        {
            a = ""; b = "";
            string en = e.ename ?? "";
            string[] p = en.Split('|');
            if (p.Length >= 2 && p[0].Trim().Length > 0 && p[1].Trim().Length > 0)
            { a = p[0].Trim(); b = p[1].Trim(); return; }
            string txt = e.text ?? "";
            int dot = txt.IndexOf('。');
            string body = dot >= 0 ? txt.Substring(dot + 1).Trim() : txt.Trim();
            string[] sufs = { " 开战。", " 罢兵言和。", " 开战", " 罢兵言和", "。", "." };
            for (int i = 0; i < sufs.Length; i++)
                if (body.EndsWith(sufs[i], StringComparison.Ordinal)) { body = body.Substring(0, body.Length - sufs[i].Length).Trim(); break; }
            for (int pass = 0; pass < 2; pass++)
            {
                string cand = pass == 0 ? (p.Length >= 1 ? p[0].Trim() : "") : body;
                if (cand.Length == 0) continue;
                if (cand.EndsWith("向世间宣战", StringComparison.Ordinal))
                { a = cand.Substring(0, cand.Length - 5).Trim(); b = "世间"; return; }
                int iy = cand.IndexOf(" 与 ", StringComparison.Ordinal);
                if (iy > 0) { a = cand.Substring(0, iy).Trim(); b = cand.Substring(iy + 3).Trim(); return; }
            }
            a = body; b = "";
        }

        static bool WarIsEnd(Entry e)
        {
            if (e.id == "war_end") return true;
            if (e.id == "war_start") return false;
            if (!string.IsNullOrEmpty(e.tpl)) return e.tpl.IndexOf("war_end", StringComparison.Ordinal) >= 0;
            return (e.text ?? "").IndexOf("罢兵言和", StringComparison.Ordinal) >= 0;
        }

        static List<WarRec> BuildWarRecs()
        {
            List<Entry> es = new List<Entry>();
            for (int i = 0; i < Entries.Count; i++)
            {
                Entry e = Entries[i];
                // 只收战事本身（cat=war 里还混着 alliance_new / diplomacy_war_ended 等，不能按 cat 一锅端）；
                // diplomacy_war_started（补录的宣战）tpl 是 war_start，照收。
                bool hit = e.id == "war_start" || e.id == "war_end" || e.tpl == "war_start" || e.tpl == "war_end";
                if (hit) es.Add(e);
            }
            es.Sort(EntryCmpSeq);
            // 按「线 + 交战国对」配对（2026-12-22）：跨线合并后，一条线的开战会配到另一条线的和议（一场战配出两个假和议）。
            Dictionary<string, List<WarRec>> open = new Dictionary<string, List<WarRec>>();
            List<WarRec> raw = new List<WarRec>();
            for (int i = 0; i < es.Count; i++)
            {
                Entry e = es[i];
                string a, b; SplitWarSides(e, out a, out b);
                if (a.Length == 0 && b.Length == 0) continue;
                string key = string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
                bool isEnd = WarIsEnd(e);
                string okey = e.line + "|" + key;
                List<WarRec> st;
                if (!open.TryGetValue(okey, out st)) { st = new List<WarRec>(); open[okey] = st; }
                if (!isEnd)
                {
                    // 同一对、同一年（或相邻一年：补录与现录常差一岁）还在打的 = 同一战的跨线重影，只并条目不另开一本账
                    WarRec same = null;
                    for (int k = 0; k < st.Count; k++)
                        if (st[k].sy == e.year || st[k].sy == e.year - 1) { same = st[k]; break; }
                    if (same != null) { same.evs.Add(e); continue; }
                    WarRec r = new WarRec();
                    r.key = key; r.a = a; r.b = b; r.sy = e.year; r.sm = e.month; r.line = e.line;
                    r.evs.Add(e); raw.Add(r); st.Add(r);
                }
                else
                {
                    // 同一条线里同一年已有和议的同对记录 = 重影
                    WarRec same = null;
                    for (int k = 0; k < raw.Count; k++)
                        if (raw[k].line == e.line && raw[k].key == key && raw[k].ended && raw[k].ey == e.year) { same = raw[k]; break; }
                    if (same != null) { same.evs.Add(e); continue; }
                    if (st.Count > 0)
                    {
                        WarRec r = st[st.Count - 1]; st.RemoveAt(st.Count - 1);
                        r.ey = e.year; r.em = e.month; r.ended = true; r.evs.Add(e);
                        if (r.a.Length == 0) r.a = a;
                        if (r.b.Length == 0) r.b = b;
                    }
                    else
                    {
                        WarRec r = new WarRec();
                        r.key = key; r.a = a; r.b = b; r.ey = e.year; r.em = e.month; r.ended = true; r.line = e.line;
                        r.evs.Add(e); raw.Add(r);
                    }
                }
            }
            // 聚类（2026-12-22）：同一对交战国，下一段起意/和议距上一段了结（或最后记载）不超过 WarMergeGap → 同一场战事。
            // Lore 与 Axe Of No Gek 的 6 条和议（156–165）并成一条；血盟与 Lore 的几轮并成一条 162→204。
            Dictionary<string, List<WarRec>> byPair = new Dictionary<string, List<WarRec>>();
            for (int i = 0; i < raw.Count; i++)
            {
                WarRec r = raw[i];
                List<WarRec> g;
                if (!byPair.TryGetValue(r.key, out g)) { g = new List<WarRec>(); byPair[r.key] = g; }
                g.Add(r);
            }
            List<WarRec> all = new List<WarRec>();
            foreach (KeyValuePair<string, List<WarRec>> kv in byPair)
            {
                List<WarRec> g = kv.Value;
                g.Sort(delegate (WarRec x, WarRec y)
                {
                    int xt = x.sy >= 0 ? PlotYm(x.sy, x.sm) : PlotYm(x.ey, x.em);
                    int yt = y.sy >= 0 ? PlotYm(y.sy, y.sm) : PlotYm(y.ey, y.em);
                    if (xt != yt) return xt.CompareTo(yt);
                    int xe = x.ey >= 0 ? PlotYm(x.ey, x.em) : xt, ye = y.ey >= 0 ? PlotYm(y.ey, y.em) : yt;
                    return xe.CompareTo(ye);
                });
                WarRec cur = null;
                int maxEnd = 0;
                for (int i = 0; i < g.Count; i++)
                {
                    WarRec r = g[i];
                    int stT = r.sy >= 0 ? PlotYm(r.sy, r.sm) : PlotYm(r.ey, r.em);
                    int enT = r.ey >= 0 ? PlotYm(r.ey, r.em) : stT;
                    int cand = stT > enT ? stT : enT;
                    if (cur == null || stT > maxEnd + WarMergeGap)
                    {
                        cur = new WarRec();
                        cur.key = r.key; cur.a = r.a; cur.b = r.b;
                        all.Add(cur);
                        maxEnd = 0;
                    }
                    if (cand > maxEnd) maxEnd = cand;
                    if (r.sy >= 0 && (cur.sy < 0 || PlotYm(r.sy, r.sm) < PlotYm(cur.sy, cur.sm))) { cur.sy = r.sy; cur.sm = r.sm; }
                    if (r.ey >= 0 && (cur.ey < 0 || PlotYm(r.ey, r.em) > PlotYm(cur.ey, cur.em))) { cur.ey = r.ey; cur.em = r.em; cur.ended = true; }
                    if (cur.a.Length == 0) cur.a = r.a;
                    if (cur.b.Length == 0) cur.b = r.b;
                    for (int k = 0; k < r.evs.Count; k++) cur.evs.Add(r.evs[k]);
                }
            }
            all.Sort(delegate (WarRec x, WarRec y)
            {
                int xy = x.sy >= 0 ? x.sy : x.ey, yy = y.sy >= 0 ? y.sy : y.ey;
                if (xy != yy) return yy.CompareTo(xy);
                int xm = x.sy >= 0 ? x.sm : x.em, ym = y.sy >= 0 ? y.sm : y.em;
                return ym.CompareTo(xm);
            });
            return all;
        }

        /// <summary>战事里「对面那一方」的名字：把自己（本名/旧名）从快照里剔掉，剩下的就是对手。</summary>
        internal static string OpponentOf(Entry e, Registry.Row kr)
        {
            if (e == null || kr == null) return "";
            List<string> mine = new List<string>();
            if (!string.IsNullOrEmpty(kr.name)) mine.Add(kr.name);
            for (int i = 0; i < kr.alias.Count; i++)
                if (!string.IsNullOrEmpty(kr.alias[i]) && !mine.Contains(kr.alias[i])) mine.Add(kr.alias[i]);
            string[] ps = (e.ename ?? "").Split('|');
            for (int i = 0; i < ps.Length; i++)
            {
                string p = ps[i].Trim();
                if (p.Length == 0) continue;
                if (p.EndsWith(" 向世间宣战", StringComparison.Ordinal))
                {
                    string who = p.Substring(0, p.Length - 6).Trim();
                    if (mine.Contains(who)) return "世间";
                    continue;
                }
                int w = p.IndexOf(" 与 ", StringComparison.Ordinal);
                if (w > 0)
                {
                    string a = p.Substring(0, w).Trim(), b = p.Substring(w + 3).Trim();
                    if (mine.Contains(a)) return b;
                    if (mine.Contains(b)) return a;
                    continue;
                }
                if (!mine.Contains(p)) return p;
            }
            return "";
        }

        static string BioReason(string id, string body)
        {
            if (id == "king_new") return "继位";
            if (id == "favorite_marked") return "神垂青";
            if (id == "possess_start") return "神降身";
            if (id == "name_given") return "神赐名";
            if (id == "stigma_marked") return "神之圣痕";
            if (id.IndexOf("trait_", StringComparison.Ordinal) == 0 ||
                id.IndexOf("equip_", StringComparison.Ordinal) == 0 ||
                id.IndexOf("mind_", StringComparison.Ordinal) == 0 ||
                id.IndexOf("_join", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("_change", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("_leave", StringComparison.Ordinal) >= 0) return "神之编辑";
            return "见于史";
        }

        /// <summary>从正文取主语：新条目有 name 快照优先；旧条目按成句习惯切。</summary>
        static string BioName(Entry e)
        {
            if (!string.IsNullOrEmpty(e.ename))
            {
                string[] ns = e.ename.Split('|');
                if (ns.Length > 0 && !string.IsNullOrEmpty(ns[ns.Length - 1])) return ns[ns.Length - 1];
            }
            string s = e.body;
            int dot = s.IndexOf('。');
            if (dot >= 0) s = s.Substring(0, dot);
            if (e.id == "king_new")
            {
                int w = s.IndexOf('王');
                int sp = w >= 0 ? s.IndexOf(' ', w) : -1;
                if (sp > 0)
                {
                    string rest = s.Substring(sp + 1);
                    int e2 = rest.IndexOf(' ');
                    return e2 > 0 ? rest.Substring(0, e2) : rest;
                }
                return "";
            }
            if (s.StartsWith("神垂青 ", StringComparison.Ordinal)) return Between(s, 3, "，");
            if (s.StartsWith("神降身于 ", StringComparison.Ordinal)) return Between(s, 4, "，");
            if (s.StartsWith("神赐名 ", StringComparison.Ordinal)) return Between(s, s.IndexOf('「') + 1, "」");
            if (s.StartsWith("神赋 ", StringComparison.Ordinal)) return Between(s, 2, "「");
            if (s.StartsWith("神之圣痕落于 ", StringComparison.Ordinal)) return Between(s, 6, "，");
            if (s.StartsWith("神赐 ", StringComparison.Ordinal)) return Between(s, 2, " 以");
            return "";
        }

        static string Between(string s, int from, string end)
        {
            if (from < 0 || from > s.Length) return "";
            int p = s.IndexOf(end, from, StringComparison.Ordinal);
            return p > from ? s.Substring(from, p - from).Trim() : "";
        }

        /// <summary>
        /// 重建名人册（设计定稿 §10.4「人物三档」）。
        /// 旧实现只按事件 id 白名单入册，设置里的在位/击杀/等级三个门槛一个都没读，
        /// 于是每次继位都立一个新传（实测 68 条事件 → 24 个名人，其中 23 个是继位）。
        /// 现在：王按下限筛、亡国末王必立传、神迹无条件、神之编辑的无名者转「受造者」简表。
        /// </summary>
        internal static void BuildBios()
        {
            Bios.Clear();
            Artifacts.Clear();
            Dictionary<string, BioRow> byKey = new Dictionary<string, BioRow>();
            List<Entry> es = Entries;

            // ---- 第一遍：把每个国的历代王排成序列，算在位年数与末代王 ----
            HashSet<string> kingRealmIds = new HashSet<string>();
            for (int i = 0; i < es.Count; i++)
            {
                if (es[i].id != "king_new") continue;
                string kid = EidPart(es[i].eid, "K:");
                if (kid.Length > 0) kingRealmIds.Add(kid);
            }
            Dictionary<string, bool> lastKingOf = new Dictionary<string, bool>();   // "U:id" → 是否末王
            Dictionary<string, int> reignOf = new Dictionary<string, int>();       // "U:id" → 在位年数
            foreach (string kid in kingRealmIds)
            {
                List<ReignSeg> segs = CleanReigns(kid);
                if (segs.Count == 0) continue;
                bool realmGone = false;
                Registry.Row kr = Registry.Find("K:" + kid);
                if (kr != null) realmGone = kr.state == Registry.StateGone;
                int lastEndBound = (realmGone && kr.death >= 0) ? kr.death
                                 : (GameBridge.Year >= 0 ? GameBridge.Year : segs[segs.Count - 1].start);
                for (int i = 0; i < segs.Count; i++)
                {
                    if (segs[i].uid.Length == 0) continue;
                    int start = segs[i].start;
                    int end = i < segs.Count - 1 ? segs[i + 1].start : lastEndBound;
                    if (end < start) end = start;
                    reignOf["U:" + segs[i].uid] = end - start;
                    if (i == segs.Count - 1 && realmGone) lastKingOf["U:" + segs[i].uid] = true;
                }
            }

            // ---- 第一遍半：统计每个 U:id 在世界史里出现过几次（扩招「屡见于史」的人物用） ----
            Dictionary<string, int> uidCount = new Dictionary<string, int>();
            Dictionary<string, int> uidFirst = new Dictionary<string, int>();
            Dictionary<string, int> uidLast = new Dictionary<string, int>();
            for (int i = 0; i < es.Count; i++)
            {
                string[] eps = string.IsNullOrEmpty(es[i].eid) ? null : es[i].eid.Split('|');
                if (eps == null) continue;
                for (int j = 0; j < eps.Length; j++)
                {
                    if (!eps[j].StartsWith("U:", StringComparison.Ordinal)) continue;
                    string u = eps[j].Substring(2);
                    if (u.Length == 0) continue;
                    int c; uidCount.TryGetValue(u, out c); uidCount[u] = c + 1;
                    int fy;
                    if (es[i].year >= 0 && (!uidFirst.TryGetValue(u, out fy) || es[i].year < fy)) uidFirst[u] = es[i].year;
                    int ly;
                    if (es[i].year >= 0 && (!uidLast.TryGetValue(u, out ly) || es[i].year > ly)) uidLast[u] = es[i].year;
                }
            }

            // ---- 第二遍：全部事件按 eid（无 eid 按名字）合并 ----
            int needTenurePct = CfgInt("notable_tenure");
            if (needTenurePct <= 0) needTenurePct = 60;
            int needKills = CfgInt("notable_kills");
            int needLevel = CfgInt("notable_level");
            if (needKills <= 0) needKills = 50;
            if (needLevel <= 0) needLevel = 10;

            for (int i = 0; i < es.Count; i++)
            {
                Entry e = es[i];
                bool isKing = e.id == "king_new";
                bool isMiracle = e.id == "favorite_marked" || e.id == "possess_start" ||
                                 e.id == "name_given" || e.id == "stigma_marked";
                bool isEdit = !isKing && !isMiracle && BioReason(e.id, e.body) == "神之编辑";
                if (!isKing && !isMiracle && !isEdit) continue;

                string n = BioName(e);
                if (string.IsNullOrEmpty(n)) continue;

                string uid = EidPart(e.eid, "U:");
                string key = uid.Length > 0 ? "U:" + uid : "N:" + n;

                // 神之编辑一律先进「受造者」简表；若此人也是王/神迹，后面会被并入列传
                if (isEdit && !isKing && !isMiracle)
                {
                    AddArtifact(n, e.body, e.year);
                    continue;
                }

                BioRow b;
                if (!byKey.TryGetValue(key, out b))
                {
                    b = new BioRow();
                    b.name = n;
                    b.title = isKing ? "王" : "生灵";
                    b.reason = BioReason(e.id, e.body);
                    b.first = e.year;
                    if (e.ename.IndexOf('|') >= 0) b.kingdom = Split(e.ename, 0);
                    // 击杀/等级只有采样过才有（老名人这两个值是空的，不能因此把他筛掉）
                    if (uid.Length > 0)
                    {
                        Registry.Row ar = Registry.Find("U:" + uid);
                        if (ar != null)
                        {
                            b.kills = ar.Num("kills", -1);
                            b.level = ar.Num("level", -1);
                        }
                    }
                    bool isLast;
                    if (uid.Length > 0 && lastKingOf.TryGetValue("U:" + uid, out isLast)) b.lastKing = isLast;
                    int reign;
                    if (uid.Length > 0 && reignOf.TryGetValue("U:" + uid, out reign)) b.reign = reign;
                    byKey[key] = b;
                }
                if (e.year >= 0)
                {
                    if (b.first < 0 || e.year < b.first) b.first = e.year;
                    if (e.year > b.last) b.last = e.year;
                }
                bool death = e.id == "favorite_death" || e.id == "possess_death" ||
                             e.id == "king_dead" || e.id == "king_killed";
                if (death && b.death < 0) b.death = e.year;
                if (isKing && b.title != "王") b.title = "王";
                if (isMiracle) b.miracle = true;
            }

            // 活档案全体取样：收不收由第三遍的栏目规则决定（国王看「在位占本族寿命比例」，
            // 其余按「有趣的生物」指标入各专栏），这里不再预先扩招。
            foreach (Registry.Row ar in Registry.AllOfKind(Registry.KindActor))
            {
                if (ar.id.Length <= 2 || !ar.id.StartsWith("U:", StringComparison.Ordinal)) continue;
                string uid0 = ar.id.Substring(2);
                string key0 = "U:" + uid0;
                if (byKey.ContainsKey(key0)) continue;
                string nm0 = ar.name ?? "";
                if (nm0.Length == 0) continue;
                string role0 = ar.Get("role");
                int cnt0; uidCount.TryGetValue(uid0, out cnt0);
                BioRow b0 = new BioRow();
                b0.name = nm0;
                b0.title = role0 == "国王" ? "王" : role0 == "城主" ? "城主" : role0 == "军团长" ? "军团长" : "生灵";
                b0.reason = role0 == "城主" ? "城主" : role0 == "国王" ? "旧主" : role0 == "军团长" ? "军团长" : cnt0 >= 3 ? "屡见于史" : "";
                b0.role = role0 == "国王" ? "国王" : role0;
                int f0 = -1, l0 = -1;
                uidFirst.TryGetValue(uid0, out f0); uidLast.TryGetValue(uid0, out l0);
                b0.first = f0 >= 0 ? f0 : ar.first;
                b0.last = l0 >= 0 ? l0 : (ar.last >= 0 ? ar.last : b0.first);
                if (ar.state == Registry.StateDead && ar.death >= 0) b0.death = ar.death;
                bool isLast0;
                if (lastKingOf.TryGetValue(key0, out isLast0)) b0.lastKing = isLast0;
                int reign0;
                if (reignOf.TryGetValue(key0, out reign0)) b0.reign = reign0;
                byKey[key0] = b0;
            }
            foreach (KeyValuePair<string, BioRow> kv in byKey)
            {
                if (!kv.Key.StartsWith("U:", StringComparison.Ordinal)) continue;
                FillBioFromRegistry(kv.Value, kv.Key.Substring(2));
            }

            // ---- 第三遍：按栏目收人 ----
            // 国王：在位 >= 本族寿命的 notable_tenure%（默认 60%），或亡国之君 / 受神眷。
            // 2026-12-22 收紧：① 默认比例 40%→60%；② 寿命未知的王（不在活档案里的历代君主）按百岁计
            //   ——原按 60 岁算，在位 24 年即入册，国王栏一度 27/39；③ 不再凭等级/击杀越级入国王栏，
            //   未达标的王若身负异术/巨富/多子/高名，可经下面各栏（强者/富豪/多子/名望/长寿）入册。
            // 领袖：城主·军团长不再逢录必收，须有可称之处（等级 ≥ 4 / 击杀 ≥ 5 / 名望 ≥ 50）。
            // 其余：受神眷→「神眷」；击杀达标→「勇士」；寿逾七成→「长寿」；
            // 再按原版「有趣的生物」指标各取前若干名（2026-12-22 收紧富豪/多子/名望；人少的强者/长寿保持原标准）。
            List<BioRow> all = new List<BioRow>(byKey.Values);
            List<BioRow> pool = new List<BioRow>();
            for (int i = 0; i < all.Count; i++)
            {
                BioRow b = all[i];
                bool isKing = b.title == "王" || b.role == "国王";
                if (isKing)
                {
                    int life = b.life > 0 ? b.life : 100;
                    int needReign = Math.Max(1, (int)Math.Round(life * needTenurePct / 100.0));
                    if (b.lastKing || b.miracle || b.tenure >= needReign)
                    {
                        b.cats.Add("king");
                        if (b.reason.Length == 0) b.reason = "在位 " + b.tenure.ToString("N0") + " 年";
                        continue;
                    }
                }
                if (b.role == "城主" || b.role == "军团长")
                {
                    bool worthy = b.level >= 4 || b.kills >= 5 || b.renown >= 50;
                    if (worthy) { b.cats.Add("leader"); if (b.reason.Length == 0) b.reason = b.role; }
                }
                if (b.miracle) { b.cats.Add("miracle"); if (b.reason.Length == 0) b.reason = "受神眷顾"; }
                if (b.kills >= 0 && b.kills >= needKills) { b.cats.Add("warrior"); if (b.reason.Length == 0) b.reason = "击杀 " + b.kills; }
                if (b.life > 0 && b.age >= 0 && b.age * 4 >= b.life * 3) { b.cats.Add("longevity"); if (b.reason.Length == 0) b.reason = "寿逾本族之七成"; }
                pool.Add(b);
            }
            TopBioCat(pool, "strong", 12, 5, delegate (BioRow b) { return b.level; });
            TopBioCat(pool, "wealthy", 8, 200, delegate (BioRow b) { return b.money; });
            TopBioCat(pool, "fertile", 8, 4, delegate (BioRow b) { return b.children; });
            TopBioCat(pool, "renowned", 8, 100, delegate (BioRow b) { return b.renown; });

            string[] prio = { "king", "leader", "miracle", "warrior", "strong", "longevity", "wealthy", "fertile", "renowned" };
            for (int i = 0; i < all.Count; i++)
            {
                BioRow b = all[i];
                if (b.cats.Count == 0) continue;
                // 按固定优先级重排栏目，首位作主栏目（卡片抬头用）
                List<string> ordered = new List<string>();
                for (int p = 0; p < prio.Length; p++)
                    if (b.cats.Contains(prio[p])) ordered.Add(prio[p]);
                b.cats.Clear();
                b.cats.AddRange(ordered);
                string pc = b.cats[0];
                if (pc != "king")
                {
                    string t = CatName(pc) == "名望" ? "名士" : CatName(pc);
                    if (pc == "leader" && (b.role == "城主" || b.role == "军团长")) t = b.role;
                    b.title = t;
                    if (b.reason.Length == 0) b.reason = CatName(pc);
                }
                Bios.Add(b);
            }
            Bios.Sort(delegate (BioRow a, BioRow b)
            {
                if (a.first != b.first) return b.first.CompareTo(a.first);
                return string.Compare(a.name, b.name, StringComparison.Ordinal);
            });
            if (Artifacts.Count > 2000) Artifacts.RemoveRange(0, Artifacts.Count - 2000);
        }

        // 按某一指标取前 N 名入栏目（原版「有趣的生物」的榜单做法：天然限量，不靠拍脑袋阈值）
        static void TopBioCat(List<BioRow> pool, string cat, int top, int minVal, Func<BioRow, int> pick)
        {
            List<BioRow> cand = new List<BioRow>();
            for (int i = 0; i < pool.Count; i++)
                if (!pool[i].cats.Contains(cat) && pick(pool[i]) >= minVal) cand.Add(pool[i]);
            if (cand.Count == 0) return;
            cand.Sort(delegate (BioRow a, BioRow b) { return pick(b).CompareTo(pick(a)); });
            int n = Math.Min(top, cand.Count);
            for (int i = 0; i < n; i++)
            {
                BioRow b = cand[i];
                b.cats.Add(cat);
                if (b.reason.Length == 0) b.reason = CatName(cat) + " " + pick(b).ToString("N0");
            }
        }

        /// <summary>把活档案里的人物资料（年龄/性别/族类/籍贯/氏族/信仰/特质/名望/语录/卒因）填进列传。</summary>
        static void FillBioFromRegistry(BioRow b, string uid)
        {
            if (b == null || string.IsNullOrEmpty(uid)) return;
            Registry.Row ar = Registry.Find("U:" + uid);
            if (ar != null)
            {
                int k = ar.Num("kills", -1); if (k >= 0) b.kills = k;
                int lv = ar.Num("level", -1); if (lv >= 0) b.level = lv;
                int ag = ar.Num("age", -1); if (ag >= 0) b.age = ag;
                int da = ar.Num("deathage", -1); if (da >= 0) b.age = da;
                int ren = ar.Num("renown", -1); if (ren >= 0) b.renown = ren;
                int hap = ar.Num("happy", -1); if (hap >= 0) b.happiness = hap;
                int lf = ar.Num("life", -1); if (lf > 0) b.life = lf;
                int ch = ar.Num("children", -1); if (ch >= 0) b.children = ch;
                int mo = ar.Num("money", -1); if (mo >= 0) b.money = mo;
                string v;
                if ((v = ar.Get("role")).Length > 0) b.role = v;
                if ((v = ar.Get("sp")).Length > 0) b.species = v;
                if ((v = ar.Get("sex")).Length > 0) b.sex = v;
                if ((v = ar.Get("kingdom")).Length > 0) b.kingdom = v;
                if ((v = ar.Get("city")).Length > 0) b.city = v;
                if ((v = ar.Get("clan")).Length > 0) b.clan = v;
                if ((v = ar.Get("religion")).Length > 0) b.religion = v;
                if ((v = ar.Get("culture")).Length > 0) b.culture = v;
                if ((v = ar.Get("language")).Length > 0) b.language = v;
                if ((v = ar.Get("traits")).Length > 0) b.traits = v;
                if ((v = ar.Get("quote")).Length > 0) b.quote = v;
                if ((v = ar.Get("cause")).Length > 0) b.cause = v;
                if (ar.state == Registry.StateDead && ar.death >= 0 && b.death < 0) b.death = ar.death;
            }
            if (b.title == "王") b.role = "国王";
            else if (b.role.Length == 0) b.role = b.title;
            if (b.death >= 0 && b.age >= 0) b.birthApprox = b.death - b.age;
            else if (b.age >= 0 && GameBridge.Year >= 0) b.birthApprox = GameBridge.Year - b.age;
            b.summary = BuildBioSummary(b);
        }

        /// <summary>小传：用现成数据拼成一段可读的话（不虚构事实，不确定的写「约」）。</summary>
        static string BuildBioSummary(BioRow b)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(b.name);
            string idt = "";
            if (!string.IsNullOrEmpty(b.role)) idt += b.role;
            if (!string.IsNullOrEmpty(b.species)) idt += (idt.Length > 0 ? "，" : "") + b.species;
            if (!string.IsNullOrEmpty(b.sex)) idt += (idt.Length > 0 ? "，" : "") + b.sex + "性";
            if (idt.Length > 0) sb.Append("，").Append(idt);
            sb.Append("。");
            if (b.birthApprox >= 0) sb.Append("约生于第 ").Append(b.birthApprox.ToString("N0")).Append(" 年。");

            string place = "";
            if (!string.IsNullOrEmpty(b.kingdom)) place += b.kingdom + "国";
            if (!string.IsNullOrEmpty(b.city)) place += (place.Length > 0 ? " " : "") + b.city + "城";
            if (place.Length > 0) sb.Append("籍隶 ").Append(place);
            if (!string.IsNullOrEmpty(b.clan)) sb.Append(place.Length > 0 ? "，" : "籍隶 ").Append("出 ").Append(b.clan).Append(" 氏");
            if (place.Length > 0 || !string.IsNullOrEmpty(b.clan)) sb.Append("。");

            if (b.role == "国王")
            {
                if (b.reign >= 0) sb.Append("在位约 ").Append(b.reign.ToString("N0")).Append(" 年");
                else sb.Append("曾为一国之主");
                if (b.life > 0) sb.Append("（本族寿约 ").Append(b.life.ToString("N0")).Append(" 岁）");
                if (b.lastKing) sb.Append("，为亡国之君");
                sb.Append("。");
            }
            else if (b.role == "城主" || b.role == "军团长") sb.Append("尝领" + (b.role == "城主" ? "一城" : "一军") + "。");
            if (b.kills > 0) sb.Append("平生击杀 ").Append(b.kills.ToString("N0")).Append(" 人。");
            if (b.renown > 0) sb.Append("名望 ").Append(b.renown.ToString("N0")).Append("。");
            if (b.children > 0) sb.Append("育有子女 ").Append(b.children.ToString("N0")).Append(" 人。");
            if (!string.IsNullOrEmpty(b.traits)) sb.Append("性情：").Append(b.traits).Append("。");
            if (!string.IsNullOrEmpty(b.quote)) sb.Append("尝言：").Append(b.quote);
            if (b.dead)
            {
                sb.Append("卒于第 ").Append(b.death.ToString("N0")).Append(" 年");
                if (b.age >= 0) sb.Append("，享年约 ").Append(b.age.ToString("N0")).Append(" 岁");
                if (!string.IsNullOrEmpty(b.cause)) sb.Append("（").Append(b.cause).Append("）");
                sb.Append("。");
            }
            else sb.Append("今尚在世。");
            return sb.ToString();
        }

        static void AddArtifact(string name, string body, int year)
        {
            for (int i = 0; i < Artifacts.Count; i++)
                if (Artifacts[i].name == name && Math.Abs(Artifacts[i].year - year) <= 1) return;
            ArtifactRow a = new ArtifactRow();
            a.name = name;
            a.year = year;
            a.deed = body;
            int dot = a.deed.IndexOf('。');
            if (dot > 0) a.deed = a.deed.Substring(0, dot);
            int sp = a.deed.IndexOf(' ');
            if (sp > 0) a.deed = a.deed.Substring(sp + 1);
            Artifacts.Add(a);
        }

        /// <summary>从 eid（"K:12|U:56"）里取某前缀那一段的值。</summary>
        static string EidPart(string eid, string pre)
        {
            if (string.IsNullOrEmpty(eid)) return "";
            string[] p = eid.Split('|');
            for (int i = 0; i < p.Length; i++)
                if (p[i].StartsWith(pre, StringComparison.Ordinal)) return p[i].Substring(pre.Length);
            return "";
        }

        // ---------- 风味层采样（密度 + 分类上限 + 占比上限） ----------
        // 只采样**环境噪声**（物种现身/绝迹、掉落物、寻常居民的社会归属自然变动）。
        // 玩家亲手做的事——神之编辑（特质/装备/心志/社会关系）、最爱/附身/跟随/赐名、
        // 战争外交（联盟入退）——不是「风味」，一律必录，不进采样。
        // 2026-12-20 修：此前 trait_*/equip_*/mind_*/follow_start/name_given + 任意 *_join/_change/_leave
        // 全被扫进采样，新卷里前几条被占比/分类门槛挡掉 →「改装备不显示历史」「跟随不入史」。
        static int _flavorInChapter, _totalInChapter;
        static readonly Dictionary<string, int> _flavorByCat = new Dictionary<string, int>();
        static readonly HashSet<string> FlavorIds = new HashSet<string>
        {
            "species_first", "species_death", "drop_first"
        };

        static bool IsFlavor(string cat, string id)
        {
            if (FlavorIds.Contains(id)) return true;
            // 社会归属的自然变动（皈依/改宗/改从/入氏族…）：仅限这五个前缀 + 三个后缀。
            // 不能用「任意 _change」兜底——equip_change / blood_change / alliance_change 都被误伤过。
            bool soc = id.StartsWith("relig_", StringComparison.Ordinal) ||
                       id.StartsWith("cult_", StringComparison.Ordinal) ||
                       id.StartsWith("lang_", StringComparison.Ordinal) ||
                       id.StartsWith("clan_", StringComparison.Ordinal) ||
                       id.StartsWith("family_", StringComparison.Ordinal);
            if (!soc) return false;
            return id.EndsWith("_join", StringComparison.Ordinal) ||
                   id.EndsWith("_change", StringComparison.Ordinal) ||
                   id.EndsWith("_leave", StringComparison.Ordinal);
        }

        static void ResetFlavorCounters()
        {
            _flavorInChapter = 0;
            _totalInChapter = 0;
            _flavorByCat.Clear();
        }

        static bool ShouldSampleFlavor(string cat, string id, string src)
        {
            if (src == "backfill" || src == "derive" || src == "worldlog") return true;
            if (!IsFlavor(cat, id)) return true;   // 骨架与血肉层不采样
            string density = CfgText("flavor_density");
            if (density == "关") return false;
            if (id == "species_death" && !CfgBool("flavor_extinctions")) return false;
            int ratio = Math.Max(1, CfgInt("flavor_ratio_cap"));
            if (_totalInChapter > 0 && _flavorInChapter * 100 / _totalInChapter >= ratio) return false;
            int per = density == "低" ? 5 : density == "中" ? 15 : 30;
            int used;
            _flavorByCat.TryGetValue(cat, out used);
            return used * 100 / Math.Max(1, _totalInChapter) < per;
        }

        // ---------- 写入 ----------

        static void Emit(string cat, string id, string body, bool withDate)
        {
            // 年份单一来源：直接用 MapStats 的当前值，_lastYear 只作兜底，避免正文与卷头对不上
            int y = GameBridge.Year;
            if (y < 0) y = _lastYear;
            if (y < 0) y = 0;
            EmitEx(cat, id, body, withDate, y, GameBridge.Month,
                   "poll", "", "", "", "", -1, -1);
        }

        /// <summary>
        /// 写一条事件。Emit 的通用版本：年份/月份/来源由调用方指定，供首次补录写历史年份。
        /// 结构化字段（eid/name/sp/src/tpl/rev/x/y）都写进 jsonl；旧条目读不到时留空，
        /// 不影响正文——兼容优先，绝不回改旧文件。
        /// </summary>
        /// <param name="core">true = 玩家亲手触发（神之编辑等），不走风味采样、必录。</param>
        static void EmitEx(string cat, string id, string body, bool withDate,
                           int y, int m, string src, string tpl,
                           string eid, string names, string spRaw, int px, int py,
                           bool core = false)
        {
            // 记录类别开关：只挡实时采集；补录与缺卷说明永远照写（不丢的承诺优先）。
            if (src == "poll" || src == "hook" || string.IsNullOrEmpty(src))
            {
                string ck = CatKeyOf(cat);
                if (ck.Length > 0 && !CatEnabled(ck)) return;
                if (cat == "power" && CfgText("power_mode") == "关") return;
                if (!core && !ShouldSampleFlavor(cat, id, src)) return;
            }
            string text = withDate ? MonthText(y, m) + body : body;
            Seq++;
            _totalInChapter++;
            if (IsFlavor(cat, id))
            {
                _flavorInChapter++;
                int used;
                _flavorByCat.TryGetValue(cat, out used);
                _flavorByCat[cat] = used + 1;
            }

            // 年度统计的名单只属于当年实时事件；补录的旧事不能混进今年的统计名单
            if (src == "poll" || src == "hook") CollectYearDetail(id, body);

            if (withDate) WriteMd(y, text);

            string line = "{\"seq\":" + Seq +
                          ",\"year\":" + y +
                          ",\"month\":" + m +
                          ",\"cat\":\"" + cat + "\"" +
                          ",\"id\":\"" + id + "\"" +
                          ",\"eid\":" + PairJson(eid) +
                          ",\"name\":" + PairJson(names) +
                          ",\"sp\":" + ArrayJson(null, spRaw) +
                          ",\"x\":" + px + ",\"y\":" + py +
                          ",\"src\":\"" + (string.IsNullOrEmpty(src) ? "poll" : src) + "\"" +
                          ",\"tpl\":\"" + Esc(tpl) + "\"" +
                          ",\"rev\":1" +
                          ",\"text\":\"" + Esc(text) + "\"}";
            lock (_flushLock)
            {
                if (_jsonl != null) _jsonl.WriteLine(line);
                WalWrite(line);
                _dirty = true;
            }

            Recorded++;
            Recent.Add(text);
            if (Recent.Count > 80) Recent.RemoveAt(0);

            Entry en = new Entry();
            en.year = y;
            en.month = m;
            en.hasDate = withDate;
            en.cat = cat;
            en.id = id;
            en.body = body;
            en.text = text;
            en.eid = eid;
            en.ename = names;
            en.sp = spRaw;
            en.src = src;
            en.tpl = tpl;
            en.x = px; en.y = py;
            en.seq = Seq;
            en.line = _lineIndex;
            Entries.Add(en);
            if (Entries.Count > 3000) Entries.RemoveAt(0);
            LastMessage = "记录中 · 已录 " + Recorded + " 条";

            // 不再逐条落盘：成批写入时每条一次同步写盘会掉帧；0.5 秒节流 + 定时 Flush + 退出强写。
            float t = UnityEngine.Time.realtimeSinceStartup;
            if (t - _lastFlushAt >= 0.5f) { _lastFlushAt = t; Flush(); }
        }

        /// <summary>带实体身份/坐标的 Emit：坐标能取到就带上，取不到保持 -1（跳地图功能自然降级）。</summary>
        static void EmitObj(string cat, string id, string body, bool withDate,
                            string eid, string names, object focus, string tpl, bool core = false)
        {
            int px = -1, py = -1;
            PosOf(focus, out px, out py);

            // 人物档案只收「上过史的人」：否则每个有随机名的野怪都会进档，几千条噪音。
            // 事件里带 U: 段就登记，并当场采一次指标（人可能下一轮就死了）。
            if (!string.IsNullOrEmpty(eid))
            {
                string[] ps = eid.Split('|');
                for (int i = 0; i < ps.Length; i++)
                {
                    if (!ps[i].StartsWith("U:", StringComparison.Ordinal)) continue;
                    string uid = ps[i].Substring(2);
                    _knownUids.Add(uid);
                    if (focus == null) break;
                    long fid = ObjId(focus);
                    long want;
                    if (!long.TryParse(uid, out want) || fid != want) break;   // focus 不是本人（如继位事件指向王国）
                    object d = GameBridge.Get(focus, "data");
                    int kills = d == null ? -1 : GameBridge.Int(d, "kills", -1);
                    if (kills < 0) kills = GameBridge.Int(focus, "kills", -1);
                    Registry.TouchActor(uid, ActorMetaName(focus), "生灵", kills, -1, px, py);
                    break;
                }
            }

            EmitEx(cat, id, body, withDate, GameBridge.Year, GameBridge.Month,
                   "poll", tpl ?? "", eid ?? "", names ?? "", "", px, py, core);
        }

        static readonly HashSet<string> _knownUids = new HashSet<string>();

        /// <summary>单位事件的统一入口：id 用 Actor 的真 id，名字用已解析的显示名。</summary>
        static void EmitUnit(string cat, string id, string body, object u, string tpl, bool core = false)
        {
            string uid = u == null ? "" : "U:" + ActorKey(u);
            EmitObj(cat, id, body, true, uid, ActorMetaName(u), u, tpl, core);
        }

        /// <summary>王国没有自己的 x/y，借首都城市对象定位；取不到就返回原对象（坐标留空）。</summary>
        static object KingdomFocus(object kingdom)
        {
            return KingdomFocus(kingdom, -1);
        }

        /// <summary>同上，但调用方可能已经从 data 里读到了 capitalID（包装对象上没有）。</summary>
        static object KingdomFocus(object kingdom, long knownCapitalId)
        {
            if (kingdom == null) return null;
            object cap = GameBridge.Get(kingdom, "capital");
            if (cap == null) cap = GameBridge.Get(kingdom, "capitalID");
            if (cap == null) cap = GameBridge.Get(kingdom, "capital_city");
            if (cap == null) cap = GameBridge.Call(kingdom, "getCapital");
            if (cap == null && knownCapitalId >= 0)
            {
                object found;
                if (_cityObjs.TryGetValue(knownCapitalId, out found)) return found;
                return kingdom;
            }
            if (cap is int || cap is long)
            {
                object found;
                if (_cityObjs.TryGetValue(Convert.ToInt64(cap), out found)) return found;
                return kingdom;
            }
            if (cap != null)
            {
                int x, y;
                if (PosOf(cap, out x, out y)) return cap;
            }
            return kingdom;
        }

        /// <summary>首都城名：先读首都对象，再退回活档案里的城市条目。
        /// 王国的 `capital` 成员在包装对象上不一定有，`capitalID` 更稳（在 data 里）。</summary>
        static string CapitalNameOf(object kingdom, long capitalId)
        {
            try
            {
                object cap = GameBridge.Get(kingdom, "capital");
                if (cap != null && !(cap is int) && !(cap is long))
                {
                    string n = MetaObjName(cap);
                    if (GoodName(n)) return n;
                }
                if (capitalId >= 0)
                {
                    Registry.Row cr = Registry.Find("C:" + capitalId);
                    if (cr != null && !string.IsNullOrEmpty(cr.name)) return cr.name;
                    object co;
                    if (_cityObjs.TryGetValue(capitalId, out co) && co != null)
                    {
                        string n2 = MetaObjName(co);
                        if (GoodName(n2)) return n2;
                    }
                }
            }
            catch { }
            return "";
        }

        /// <summary>坐标尽力而为：字段 x/y → current_tile → zones 首区（×8 格子）。
        /// 任何一步取不到都不抛异常，返回 -1/-1；跳地图看到 -1 就知道这事件没有位置。</summary>
        static bool PosOf(object o, out int px, out int py)
        {
            px = -1; py = -1;
            if (o == null) return false;
            try
            {
                int x = GameBridge.Int(o, "x", -1);
                int y = GameBridge.Int(o, "y", -1);
                if (x >= 0 && y >= 0) { px = x; py = y; return true; }

                object tile = GameBridge.Get(o, "current_tile");
                if (tile == null) tile = GameBridge.Get(o, "tile");
                if (tile == null) tile = GameBridge.Get(o, "currentTile");
                if (tile != null)
                {
                    int tx = GameBridge.Int(tile, "x", -1);
                    int ty = GameBridge.Int(tile, "y", -1);
                    if (tx >= 0 && ty >= 0) { px = tx; py = ty; return true; }
                }

                object zones = GameBridge.Get(o, "zones");
                IList zl = zones as IList;
                if (zl != null && zl.Count > 0 && zl[0] != null)
                {
                    int zx = GameBridge.Int(zl[0], "x", -1);
                    int zy = GameBridge.Int(zl[0], "y", -1);
                    // ZoneData 存的是 8×8 分区坐标；乘回格子坐标才能跳地图
                    if (zx >= 0 && zy >= 0) { px = zx * 8; py = zy * 8; return true; }
                }
            }
            catch { }
            return false;
        }

        // "a|b" → {"a":"...","b":"..."}（没有就是 {}）
        static string PairJson(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "{}";
            string[] p = raw.Split('|');
            StringBuilder sb = new StringBuilder("{");
            bool first = true;
            string[] keys = { "a", "b", "c" };
            for (int i = 0; i < p.Length && i < keys.Length; i++)
            {
                if (string.IsNullOrEmpty(p[i])) continue;
                if (!first) sb.Append(',');
                sb.Append('"').Append(keys[i]).Append("\":\"").Append(Esc(p[i])).Append('"');
                first = false;
            }
            return sb.Append('}').ToString();
        }

        static string ArrayJson(string[] xs, string raw)
        {
            StringBuilder sb = new StringBuilder("[");
            if (xs != null)
            {
                for (int i = 0; i < xs.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('"').Append(Esc(xs[i] ?? "")).Append('"');
                }
            }
            else if (!string.IsNullOrEmpty(raw))
            {
                string[] p = raw.Split('|');
                for (int i = 0; i < p.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('"').Append(Esc(p[i])).Append('"');
                }
            }
            return sb.Append(']').ToString();
        }


        static float _lastFlushAt;

        static string MonthText(int year, int month)
        {
            string s = (year < 0 ? "(年未知)" : "第 " + year.ToString("N0") + " 年");
            string precision = CfgText("month_precision");
            int idx = -1;
            if (month >= 1 && month <= 12) idx = month - 1;   // 游戏里月份是 1–12
            else if (month == 0) idx = 0;

            if (idx >= 0 && precision != "关")
            {
                string name;
                if (precision == "四季")
                {
                    string[] seasons = { "首春", "新夏", "初秋", "早冬" };
                    name = seasons[idx / 3];
                }
                else
                {
                    string[] loc = GameBridge.MonthNames();
                    name = (loc != null && idx < loc.Length) ? loc[idx] : null;
                }
                s += "，" + (string.IsNullOrEmpty(name) ? "第 " + (idx + 1) + " 月" : name);
            }
            return s + "。";
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");
        }

        internal static void Flush() { Flush(false); }

        /// <summary>durable=true：无视 fsync 设置，强制把 jsonl / WAL / 当前卷的内容都推给磁盘。</summary>
        static void Flush(bool durable)
        {
            try
            {
                lock (_flushLock)
                {
                    bool fs = durable || CfgBool("fsync");
                    if (_jsonl != null) { _jsonl.Flush(); ((FileStream)_jsonl.BaseStream).Flush(fs); }
                    if (_wal != null) { _wal.Flush(); ((FileStream)_wal.BaseStream).Flush(fs); }
                    if (_chap != null) { _chap.Flush(); if (durable) ((FileStream)_chap.BaseStream).Flush(true); }
                    _walSince = 0;
                    _dirty = false;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ChronicleClaw] Flush: " + e.Message); }
        }

        // ---------- 「立即刷写」：回执（2026-12-21） ----------
        // 平时 Emit 0.5 秒节流、后台线程每秒 Flush、活档案 20 秒落一次，所以单喊一句 Flush()
        // 等于什么都没发生、界面也无从判断。这里改成「真的把该落的都落一遍 + 回一句人话」。
        static string _flushNote = "";
        internal static string FlushNote { get { return _flushNote ?? ""; } }

        static string FlushTr(string zh, string en, string ru)
        {
            I18n.Lang l = I18n.Current;
            if (l == I18n.Lang.En) return en;
            if (l == I18n.Lang.Ru) return ru;
            return zh;
        }

        internal static string FlushNow()
        {
            string note;
            try
            {
                if (string.IsNullOrEmpty(LineDir) || _jsonl == null)
                {
                    note = FlushTr("尚未进入世界，暂无可刷写的内容。",
                                   "Not in a world yet — nothing to flush.",
                                   "Мир ещё не загружен — записывать нечего.");
                    _flushNote = note;
                    return note;
                }
                string t = DateTime.Now.ToString("HH:mm:ss");
                Flush(true);                       // ① 强制 fsync：jsonl / WAL / 当前卷
                Registry.Save();                   // ② 神鉴活档案（平时 20 秒才落一次）
                bool idx = CfgBool("millennium");
                if (idx) RebuildMillenniumIndex(); // ③ 千年索引是派生文件，平时只在换千年/换线时重造
                SaveSpeciesSeen();                 // ④ 物种名册
                SaveNotable();

                string size = "";
                try
                {
                    string f = Path.Combine(LineDir, "events.jsonl");
                    if (File.Exists(f))
                    {
                        long len = new FileInfo(f).Length;
                        size = len >= 1024 ? (len / 1024.0).ToString("0.0") + " KB" : len + " B";
                    }
                }
                catch { }
                // 「已录 N 条」是整本书（含旧线并进来的）；字节数只是本线 events.jsonl 这个文件，写清楚免得对不上
                string sizeSeg = string.IsNullOrEmpty(size) ? "" : "events.jsonl " + size;
                if (I18n.Current == I18n.Lang.En)
                    note = "✓ Flushed " + t + (sizeSeg.Length > 0 ? " · line " + sizeSeg : "") + " · " + Recorded + " entries" + (idx ? " · index rebuilt" : "");
                else if (I18n.Current == I18n.Lang.Ru)
                    note = "✓ Записано " + t + (sizeSeg.Length > 0 ? " · " + sizeSeg + " линии" : "") + " · записей: " + Recorded + (idx ? " · индекс пересобран" : "");
                else
                    note = "✓ 已刷写 " + t + (sizeSeg.Length > 0 ? " · 本线 " + sizeSeg : "") + " · 已录 " + Recorded + " 条" + (idx ? " · 千年索引已重建" : "");
                Debug.Log("[ChronicleClaw] FlushNow · " + note);
            }
            catch (Exception e)
            {
                note = FlushTr("刷写失败：" + e.Message, "Flush failed: " + e.Message, "Ошибка записи: " + e.Message);
                Debug.LogWarning("[ChronicleClaw] FlushNow: " + e);
            }
            _flushNote = note;
            return note;
        }

        /// <summary>仅供测试/复位：清掉上次刷写回执。</summary>
        internal static void ClearFlushNote() { _flushNote = ""; }

        internal static void Shutdown()
        {
            _stopFlush = true;
            Flush();
            CloseChapter();
            try { if (_jsonl != null) { _jsonl.Dispose(); _jsonl = null; } } catch { }
            try { if (_wal != null) { _wal.Dispose(); _wal = null; } } catch { }
            try
            {
                string run = Path.Combine(RootDir, "_running");
                if (File.Exists(run)) File.Delete(run);
            }
            catch { }
        }

        /// <summary>神力落地：由 PowerHook 调用，记一条「神力降世」。</summary>
        internal static void EmitPower(string name, string id, string where, bool brush)
        {
            if (string.IsNullOrEmpty(name)) name = id;
            string body = "神力「" + name + "」" + (brush ? "施于世间" : "降于世间") + where + "。";
            // where 形如（230,237）——解析成 x/y 写进事件，供点条目跳地图
            int px = -1, py = -1;
            if (!string.IsNullOrEmpty(where))
            {
                int a = where.IndexOf('(');
                if (a < 0) a = where.IndexOf('（');
                if (a >= 0)
                {
                    int comma = where.IndexOf(',', a);
                    int end = where.IndexOf(')', comma > 0 ? comma : a);
                    if (end < 0) end = where.IndexOf('）', comma > 0 ? comma : a);
                    if (comma > a && end > comma)
                    {
                        int.TryParse(where.Substring(a + 1, comma - a - 1), out px);
                        int.TryParse(where.Substring(comma + 1, end - comma - 1), out py);
                    }
                }
            }
            NotePowerCast(id, name, px, py);
            EmitEx("power", "power_" + id, body, true, GameBridge.Year, GameBridge.Month,
                   "hook", "power", "", name, id, px, py);
        }

        // ---------- 值得记录生死的物种（玩家投放过的） ----------
        // 2026-12-21 修（作者：世界内螃蟹写的内容过多）：这里原先默认塞着 "crab"，
        // 于是任何世界从开局起就把野生螃蟹当成「玩家投放过的物种」——没人用过神力，
        // 书里却是「螃蟹 现身于此世。」+ 每年「螃蟹 死 N 只。」（实测 508 年 21 条里占 10 条）。
        // 现在默认表只留神力 Boss 蟹斯拉；其余物种一律等 PowerHook 真的投放（MarkNotable）才入册，
        // 并随本线 notable.txt 落盘（重启/另起一线不再丢）。
        static readonly HashSet<string> _notable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "crabzilla"
        };
        static bool _notableLoaded;
        static string NotablePath { get { return Path.Combine(LineDir, "notable.txt"); } }

        static void LoadNotable()
        {
            _notable.Clear();
            _notable.Add("crabzilla");
            _notableLoaded = true;
            try
            {
                if (!string.IsNullOrEmpty(LineDir) && File.Exists(NotablePath))
                    foreach (string ln in File.ReadAllLines(NotablePath, Encoding.UTF8))
                    {
                        string s = ln.Trim();
                        if (s.Length > 0) _notable.Add(s);
                    }
            }
            catch { }
        }

        static void SaveNotable()
        {
            try
            {
                if (string.IsNullOrEmpty(LineDir)) return;
                List<string> ids = new List<string>(_notable);
                ids.Sort(StringComparer.OrdinalIgnoreCase);
                File.WriteAllLines(NotablePath, ids.ToArray(), Encoding.UTF8);
            }
            catch { }
        }

        // 蟹斯拉这类唯一神造生物：物种计数受 unit_cap、瞬间消失/自爆清尸影响，
        // 额外按 Actor id 跟踪存活，下一轮从存活表消失时必落一条。
        static readonly HashSet<string> _specialDeathSpecies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "crabzilla"
        };
        static readonly Dictionary<long, string> _specialSpecies = new Dictionary<long, string>();
        static readonly Dictionary<long, string> _specialNames = new Dictionary<long, string>();
        static readonly HashSet<long> _specialAlive = new HashSet<long>();
        static readonly HashSet<long> _deathEmitted = new HashSet<long>();

        internal static void MarkNotable(string speciesId)
        {
            if (string.IsNullOrEmpty(speciesId)) return;
            if (!_notableLoaded) LoadNotable();
            if (!_notable.Add(speciesId)) return;
            SaveNotable();
            Debug.Log("[ChronicleClaw] 投放物种登记 · " + speciesId + " → notable.txt");
        }

        internal static int LawCount { get { return _laws.Count; } }
        internal static int SpeciesCount { get { return _species.Count; } }
        internal static Dictionary<string, int> SpeciesSnapshot { get { return _species; } }
        internal static bool IsNotable(string id) { return _notable.Contains(id); }
        internal static string LawNamePublic(object a) { return LawName(a, GameBridge.AssetId(a)); }

        internal static string StatusLine()        {
            string s = string.IsNullOrEmpty(_listError) ? LastMessage : LastMessage + " · " + _listError;
            return string.IsNullOrEmpty(_crashNote) ? s : s + " · " + _crashNote;
        }

        // ---------- 自检专用只读访问器（SelfTest.cs，2026-12-21） ----------
        internal static bool WriterOpen { get { return _jsonl != null; } }
        internal static bool Settling { get { return _settleUntil > 0f && UnityEngine.Time.realtimeSinceStartup < _settleUntil; } }
        internal static string CrashNote { get { return _crashNote ?? ""; } }
        internal static int KingdomCount { get { return _king.Count; } }
        internal static int CityCount { get { return _city.Count; } }
        internal static int WarCount { get { return _wars.Count; } }
        internal static int AllianceCount { get { return _allianceSig.Count; } }
        internal static int ArmyCount { get { return _armySig.Count; } }
        internal static int BookCount { get { return _bookSig.Count; } }
        internal static int PlotCount { get { return _plots.Count; } }
        internal static string LawError { get { return _lawError ?? ""; } }
        internal static string UnitError { get { return _unitError ?? ""; } }

        /// <summary>给面板与自检用的一行体检：三条新建路径到底通不通。</summary>
        internal static string ProbeLine()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("法则=").Append(string.IsNullOrEmpty(_lawError) ? _laws.Count + "条" : _lawError);
            sb.Append(" · 物种=").Append(string.IsNullOrEmpty(_unitError) ? _species.Count + "种" : _unitError);
            sb.Append(" · 爆炸亡累计=").Append(GameBridge.StatAuto("deaths_explosion", -1));
            sb.Append(" · 神力钩=").Append(PowerHook.Hooked);
            if (!string.IsNullOrEmpty(PowerHook.LastError)) sb.Append("（").Append(PowerHook.LastError).Append("）");
            return sb.ToString();
        }
    }
}
