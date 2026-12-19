using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace ChronicleClaw
{
    /// <summary>
    /// 引用游戏运行时的「描述句」与「人物语录」：
    ///  - 描述句：AssetManager.meta_text_report_library 里每个 MetaTextReportAsset 带一条
    ///    report_action(IMetaObject) -> bool（当前是否适用），文案本地化键 = meta_report_&lt;id&gt;_&lt;0..amount-1&gt;。
    ///    王国/城市/氏族/宗教/文化/语言/联盟都有各自适用的项（happy / unhappy / food_none ...）。
    ///  - 人物语录：MetaTextReportHelper.addSingleUnitText(actor, addGap, addNameQuote)。
    /// 全部只读反射，失败就静默降级（界面显示空，不报错）。
    /// </summary>
    internal static class MetaText
    {
        class Rep
        {
            public string id = "";
            public int amount = 5;
            public Delegate act;
        }

        static List<Rep> _reps;
        static bool _loadTried;
        static readonly Dictionary<string, HashSet<string>> _allowed = new Dictionary<string, HashSet<string>>();
        static bool _allowedTried;
        static readonly System.Random _rnd = new System.Random(20261219);
        static readonly Dictionary<string, float> _lastAt = new Dictionary<string, float>();
        static readonly HashSet<string> _probed = new HashSet<string>();

        static void Load()
        {
            if (_loadTried) return;
            _loadTried = true;
            try
            {
                object lib = GameBridge.StaticField("AssetManager", "meta_text_report_library");
                if (lib == null) return;
                object lst = GameBridge.Call(lib, "getList");
                if (lst == null) lst = GameBridge.Get(lib, "list");
                IEnumerable e = lst as IEnumerable;
                if (e == null) return;
                List<Rep> xs = new List<Rep>();
                foreach (object a in e)
                {
                    if (a == null) continue;
                    string id = GameBridge.Str(a, "id", "");
                    if (string.IsNullOrEmpty(id)) continue;
                    object actObj = GameBridge.Get(a, "report_action");
                    Delegate d = actObj as Delegate;
                    if (d == null) continue;
                    Rep r = new Rep();
                    r.id = id;
                    int amt = GameBridge.Int(a, "amount", 5);
                    r.amount = amt > 0 ? amt : 5;
                    r.act = d;
                    xs.Add(r);
                }
                if (xs.Count > 0) _reps = xs;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChronicleClaw] MetaText.Load: " + e.Message);
            }
        }

        /// <summary>MetaTypeLibrary 里每类实体「可以报」哪些条目（kingdom: happy/unhappy/...）。
        /// 不筛的话某些 report_action 对别的类型也会返回 true（实测氏族报出 war_long）。</summary>
        static void LoadAllowed()
        {
            if (_allowedTried) return;
            _allowedTried = true;
            try
            {
                Type t = GameBridge.FindTypePublic("MetaTypeLibrary");
                if (t == null) return;
                string[] kinds = { "kingdom", "city", "religion", "culture", "language", "clan", "alliance", "subspecies" };
                for (int i = 0; i < kinds.Length; i++)
                {
                    FieldInfo f = t.GetField(kinds[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    object asset = f == null ? null : f.GetValue(null);
                    if (asset == null) continue;
                    object reps = GameBridge.Get(asset, "reports");
                    if (reps == null || reps is string) continue;
                    IEnumerable e = reps as IEnumerable;
                    if (e == null) continue;
                    HashSet<string> set = new HashSet<string>();
                    foreach (object o in e) if (o != null) set.Add(o.ToString());
                    if (set.Count > 0) _allowed[kinds[i]] = set;
                }
            }
            catch { }
        }

        static string KindOf(string regId)
        {
            int p = regId.IndexOf(':');
            if (p <= 0) return "";
            string pre = regId.Substring(0, p);
            if (pre == "K") return "kingdom";
            if (pre == "C") return "city";
            if (pre == "R") return "religion";
            if (pre == "Cu") return "culture";
            if (pre == "L") return "language";
            if (pre == "Cl") return "clan";
            return "";
        }

        static bool Applies(Rep r, object target)
        {
            if (r == null || r.act == null || target == null) return false;
            try
            {
                object res = r.act.DynamicInvoke(new object[] { target });
                if (res is bool) return (bool)res;
            }
            catch { }
            return false;
        }

        static string ReportText(Rep r)
        {
            if (r == null) return "";
            int start = r.amount > 0 ? _rnd.Next(r.amount) : 0;
            for (int k = 0; k < r.amount; k++)
            {
                string key = "meta_report_" + r.id + "_" + ((start + k) % r.amount);
                string t = GameBridge.LocText(key);
                if (!string.IsNullOrEmpty(t)) return t.Trim();
            }
            return "";
        }

        /// <summary>刷新一条档案（"K:3" 等）的「描述句」attr：desc / descid。
        /// 当前那条仍适用就保持不动（避免每轮换文案把档案版本号刷爆）；不适用了才重抽一条。</summary>
        internal static void Refresh(string regId, object metaObject)
        {
            Refresh(regId, metaObject, 0f);
        }

        /// <summary>minInterval &gt; 0 时节流：同一档案至少隔这么久才重评一次。</summary>
        internal static void Refresh(string regId, object metaObject, float minInterval)
        {
            if (string.IsNullOrEmpty(regId)) return;
            if (metaObject == null) return;
            Registry.Row row = Registry.Find(regId);
            if (row == null) return;

            if (minInterval > 0f)
            {
                float at;
                float now = Time.realtimeSinceStartup;
                if (_lastAt.TryGetValue(regId, out at) && now - at < minInterval) return;
                _lastAt[regId] = now;
            }

            Load();
            if (_reps == null) return;
            LoadAllowed();
            string kind = KindOf(regId);
            HashSet<string> allow = null;
            if (kind.Length > 0) _allowed.TryGetValue(kind, out allow);

            string curId = row.Get("descid");
            object alt = null;
            try { alt = GameBridge.DataOf(metaObject); } catch { }

            List<Rep> ok = null;
            bool curStill = false;
            for (int i = 0; i < _reps.Count; i++)
            {
                Rep r = _reps[i];
                if (allow != null && !allow.Contains(r.id)) continue;
                bool hit = Applies(r, metaObject);
                if (!hit && alt != null && !ReferenceEquals(alt, metaObject)) hit = Applies(r, alt);
                if (!hit) continue;
                if (ok == null) ok = new List<Rep>();
                ok.Add(r);
                if (curId.Length > 0 && r.id == curId) curStill = true;
            }

            string kindKey = regId.Length > 0 ? regId.Substring(0, Math.Min(2, regId.Length)) : "";
            if (_probed.Add(kindKey))
                Debug.Log("[ChronicleClaw] report probe " + regId + " · 适用 " + (ok == null ? 0 : ok.Count) +
                          " 条" + (ok != null && ok.Count > 0 ? "（" + ok[0].id + "）" : "") +
                          (curId.Length > 0 ? " · 当前 " + curId : ""));
            if (ok == null || ok.Count == 0) return;
            if (curStill) return;

            // 优先挑「非 unhappy」的那条：正常状态别一上来全是抱怨
            List<Rep> prefer = new List<Rep>();
            for (int i = 0; i < ok.Count; i++) if (ok[i].id != "unhappy") prefer.Add(ok[i]);
            List<Rep> pool = prefer.Count > 0 ? prefer : ok;
            Rep pick = pool[_rnd.Next(pool.Count)];
            string text = ReportText(pick);
            if (string.IsNullOrEmpty(text)) return;
            Registry.SetAttr(regId, "descid", pick.id);
            Registry.SetAttr(regId, "desc", text);
        }

        /// <summary>人物语录（游戏运行时给单个单位生成的那句「……」）。取不到返回空串。</summary>
        internal static string UnitQuote(object actor)
        {
            if (actor == null) return "";
            try
            {
                Type t = GameBridge.FindTypePublic("MetaTextReportHelper");
                if (t == null) return "";
                MethodInfo m = null;
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "addSingleUnitText") continue;
                    ParameterInfo[] ps0 = ms[i].GetParameters();
                    if (ps0.Length >= 1) { m = ms[i]; break; }
                }
                if (m == null) return "";
                ParameterInfo[] ps = m.GetParameters();
                object[] args = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    Type pt = ps[i].ParameterType;
                    if (i == 0) args[i] = actor;
                    else if (pt == typeof(bool)) args[i] = false;
                    else if (pt == typeof(string)) args[i] = "";
                    else if (pt.IsValueType) args[i] = Activator.CreateInstance(pt);
                    else args[i] = null;
                }
                object res = m.Invoke(null, args);
                string s = res == null ? "" : res.ToString();
                // 游戏原文带富文本与时间尾巴：`<color:#7D7D7D><i>"我以为我们还有更多时间……"</i></color> <color:#7D7D7D>11s ago</color>`
                // 存档里只留那句人话：去标签、去「NNs ago / NN秒前」
                s = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "");
                s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*\d+(\.\d+)?\s*(s|sec|秒|分钟|分|min|m)\s*(ago|前)\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                s = s.Replace("\r", " ").Replace("\n", " ").Trim();
                while (s.IndexOf("  ", StringComparison.Ordinal) >= 0) s = s.Replace("  ", " ");
                // 剩余任何「NNs ago」尾巴再兜一次
                s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*\d+(\.\d+)?\s*(s|sec)\s*ago\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                return s;
            }
            catch { return ""; }
        }
    }
}