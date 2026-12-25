using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

namespace ChronicleClaw
{
    /// <summary>
    /// 宿主：常驻对象，负责轮询、左侧入口按钮与书页界面。
    /// 界面四栏：世界史（按卷/年）、神鉴（王国/城市/群体/人物）、谋 战（计划与阴谋/战争专题）、设置。
    /// 按钮与面板可拖动，位置存 ChronicleClaws\ui.json。
    /// </summary>
    internal class ChronicleClawHost : MonoBehaviour
    {
        internal static ChronicleClawHost Instance;

        bool _show;
        bool _autoShown;
        bool _loaded;
        Font _font;
        GUIStyle _btnStyle, _tabOn, _tabOff, _h1;

        // ---- 观感：底色纹理与面板样式（IMGUI 只有自绘才好看） ----
        // 1×1 纯色纹理做底，border=0，Unity 会直接拉伸填满；不用外部素材，避免路径依赖。
        Texture2D _texOn, _texOff, _texHover, _texCard, _texCardOn, _texSubOn, _texSep, _texPanel, _texDim;
        Texture2D _texClawOff, _texClawOffHi, _texClawOn, _texClawOnHi, _texClawMedal;   // 入口按钮专用底 + 铜印徽章（2026-12-22 美化）
        GUIStyle _navOn, _navOff, _subOn, _subOff, _chip, _card, _cardDim, _sep, _h2, _meta, _kvKey, _kvVal, _title, _field;
        GUIStyle _setBtn, _toggle, _clawText, _langBtn, _closeBtn, _scLine;
        Texture2D _crab;               // 执笔蟹（Mods/ChronicleClaw/crab.png），缺失就退回 icon.png
        Texture2D _crabSmall;          // 小尺寸剪影版（crab_small.png）
        int _fs = 14;                  // 当前字号（EnsureStyles 每帧刷新，行高都按它算）

        int _tab;              // 0 世界史 1 神鉴 2 谋战 3 设置（2026-12-22 谋战升为顶层页签）
        int _century = -1;     // -1 全部
        int _cfgGroup = 0;     // 设置页左分类
        int _gaze = 0;         // 0 王国 1 城市 2 群体 3 人物
        int _gsub = 0;         // 群体的子标签：氏族/宗教/文化/语言/军队/联盟
        bool _gsubOpen = true; // 群体子标签是否展开（点「群 体」可收起）
        int _wuTab;            // 「谋 战」子栏：0 计划与阴谋 1 战争（2026-12-21 加）
        string _wuSel = "";    // 「谋 战」选中的记录签名（"" = 看列表）
        int _wuCat;            // 阴谋类别（2026-12-22 加）：0 全部 1 权谋 2 法术 3 文事 4 其他
        int _wuEnd;            // 阴谋结局：0 全部 1 事成 2 事败 3 未竟
        int _wuWSt;            // 战争状态：0 全部 1 已和 2 未和 3 失载（和议在册、开战失载）
        int _wuWKind;          // 战争对象：0 全部 1 两国之战 2 世间之战
        int _wuCentury = -1;   // 谋战左栏百年：-1 全部，其余为百年起点（0 / 100 / …，2026-12-22 加）
        string _bioCat = "";   // 人物志栏目："" 全部 / king / leader / warrior / strong / longevity / wealthy / fertile / renowned / miracle
        bool _cfgResetArm;     // 「恢复初始设置」二次确认中（防误点清空配置）

        // ---- 设置槽位小窗 ----
        bool _showProfiles;
        Rect _profileRect = new Rect(-1f, -1f, 520f, 330f);
        string _profileMsg = "";
        string _dlgMode = "";   // "" / load / overwrite / rename / delete
        int _dlgSlot = -1;
        string _dlgInput = "";
        string _dlgMsg = "";
        // ---- 自检结果小窗（2026-12-21：设置页「自检」按钮弹出，内容来自 SelfTest.Last） ----
        bool _showSelfCheck;
        Rect _selfCheckRect = new Rect(-1f, -1f, 640f, 560f);
        Vector2 _selfCheckScroll;
        bool _scRerun;          // 「再检一次」：推迟到下一帧 Update 执行（同帧改布局会错位）
        bool _diagSelfCheck;    // 诊断：世界载入后自动跑一次自检并弹窗（无人值守截图用）
        bool _diagSelfDone;
        float _diagSelfAt;

        int _filter = -1;      // -1 全部 0 存续 1 已亡
        string _sel = "";      // 神鉴里选中的条目 id（打开「志」）
        bool _showArtifacts;   // 人物页底部「受神触碰者」是否展开
        string _listKey = "";  // 神鉴列表文本缓存键
        readonly List<string> _listText = new List<string>();
        readonly List<bool> _listAlive = new List<bool>();
        bool _diagTab;         // 诊断模式下已切到神鉴（只切一次）
        bool _diagSel;         // 诊断模式下自动打开第一条（渲染自测用，只一次）
        int _diagGaze = -1;    // 诊断：进哪一大类（-1 不指定）
        int _diagGsub = -1;    // 诊断：群体子标签
        string _diagBioCat = "";   // 诊断：人物栏目
        int _diagTabIdx = -1;  // 诊断：进哪一页（-1 不指定）
        int _diagFont;         // 诊断：覆盖字号（0 不覆盖）
        int _diagWuTab = -1;   // 诊断：谋战子栏（-1 不指定）
        int _diagWuCat = -1;   // 诊断：阴谋类别 / 结局 / 战争状态 / 对象（-1 不指定）
        int _diagWuEnd = -1;
        int _diagWuSt = -1;
        int _diagWuKind = -1;
        int _diagWuCen = -1;   // 诊断：谋战百年筛选（-1 不指定）
        bool _diagWuOpen;      // 诊断：谋战自动打开第一条
        bool _diagWuDone;
        bool _diagList;        // 诊断：只列目录、不自动打开条目
        static readonly string[] GazeGroupNames = { "氏 族", "宗 教", "文 化", "语 言", "军 队", "联 盟" };
        static readonly string[] GazeGroupKinds = { "clan", "religion", "culture", "language", "army", "alliance" };
        int _bio = -1;         // 当前选中的列传
        List<Chronicler.BioRow> _biosDrawSnap;   // 本次 Layout/Repaint 共用的人物快照（防 Poll/重建在两次事件间改列表）
        bool _bioRebuildReq = false;             // DrawGaze 只置请求，真正 BuildBios 放到 Update 执行（勿在 OnGUI 内重建列表）
        bool _bioKeepSel = false;
        int _pendBioToggle = -2;                 // -2 无；其余为快照下标（点击卡片切换选中，延后到 Update 改 _bio）
        string _pendBioCat = null;               // 待切换栏目（延后到 Update）
        bool _pendArtToggle = false;             // 「受神触碰者」展开/收起延后到 Update
        bool _pendLineChipFlip = false;          // 世界史「本线」筛选切换延后到 Update

        List<Chronicler.BioRow> BiosForDraw()
        {
            Event ev = Event.current;
            if (_biosDrawSnap == null || (ev != null && ev.type == EventType.Layout))
                _biosDrawSnap = new List<Chronicler.BioRow>(Chronicler.Bios);
            return _biosDrawSnap;
        }

        static int CountBioCatIn(List<Chronicler.BioRow> src, string catKey)
        {
            if (src == null) return 0;
            if (string.IsNullOrEmpty(catKey)) return src.Count;
            int n = 0;
            for (int i = 0; i < src.Count; i++) if (src[i].HasCat(catKey)) n++;
            return n;
        }

        void ApplyDeferredUiState()
        {
            if (_bioRebuildReq)
            {
                _bioRebuildReq = false;
                string keepName = _bioKeepSel && _bio >= 0 && _bio < Chronicler.Bios.Count ? Chronicler.Bios[_bio].name : null;
                _bioKeepSel = false;
                Chronicler.BuildBios();
                if (keepName != null)
                {
                    int nb = -1;
                    for (int i = 0; i < Chronicler.Bios.Count; i++) if (Chronicler.Bios[i].name == keepName) { nb = i; break; }
                    _bio = nb;
                }
                else if (_bio >= Chronicler.Bios.Count) _bio = -1;
            }
            if (_pendBioCat != null)
            {
                _bioCat = _pendBioCat;
                _bio = -1;
                _pendBioCat = null;
                _scrollBody = Vector2.zero;
            }
            if (_pendBioToggle != -2)
            {
                int w = _pendBioToggle;
                _pendBioToggle = -2;
                _bio = (_bio == w ? -1 : w);
            }
            if (_pendArtToggle) { _showArtifacts = !_showArtifacts; _pendArtToggle = false; }
            if (_pendLineChipFlip) { _onlyThisLine = !_onlyThisLine; _pendLineChipFlip = false; }
        }
        string _bioStamp = "";
        int _bioVer = -1;      // 实时刷新：上次建人物志时的档案版本
        float _bioBuildAt;     // 上次建人物志的时刻
        Vector2 _scrollBody, _scrollLeft, _wuScrollCen;

        // ---- 检索 / 跳地图 ----
        string _search = "";
        Vector2 _scrollSearch;
        string _searchLast = null;
        int _searchCount = -1;
        readonly List<int> _searchHits = new List<int>();
        int _pendingJump = -1;   // 点搜索结果后，下一次 Layout 把正文滚到这条
        GUIStyle _lineBtn;       // 正文条目按钮（外观像标签，点一下跳地图）

        // 窗口默认/最小宽度：三语统一，切语言不再跳尺寸（以前中文 600、外文 770）
        const float WinW = 840f;
        const float WinH = 710f;
        Rect _btn = new Rect(-1f, -1f, 86f, 116f);
        Rect _rect = new Rect(-1f, -1f, WinW, WinH);

        bool _dragBtn, _moved;
        Vector2 _grab;

        Texture2D _icon;               // 史钳图标（96x96，来自 Mods/ChronicleClaw/icon.png）
        float _iconLastTry;

        // ---- 滚轮缩放锁定（v3） ----
        // 游戏侧事实（probe 反汇编所得）：
        //   zoomInWheel  → _target_zoom = _target_zoom - orthographicSize * 0.2   ← 基数是“旧目标值”，滚轮因此指数累积
        //   zoomOutWheel → _target_zoom = _target_zoom + orthographicSize * 0.2
        //   zoomToBounds → orthographicSize += size*dt*speed*(|size-target|+5)     ← 差得越多滚得越快
        // 所以只钉 _target_zoom 不够：滚轮每格仍会在 Update 阶段挤出一小步位移，且目标值越滚越远。
        // 做法：检测到滚轮落在史钳窗口上 → 记锚点，窗口期内把 _target_zoom 与 orthographicSize 一起锚回。
        Type _mcType;
        FieldInfo _mcInstFi, _mcCamFi, _mcTargetFi;
        float _zoomLockUntil = -1f;    // 锁定窗口结束时刻（unscaledTime）
        float _zoomAnchor = -1f;       // 锚定的相机尺寸
        float _zoomPinLog;             // 诊断日志节流
        int _wheelEvents;              // 本窗口拦下的滚轮次数（诊断用）

        void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            try { _font = Font.CreateDynamicFontFromOSFont(new string[] { "Microsoft YaHei", "SimHei", "Noto Sans SC" }, 14); }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[ChronicleClaw] font: " + e.Message); }

            Chronicler.Init();
            // 语言在采集器之后立即初始化：RootDir 此时已确定，书页首帧按正确语言渲染
            I18n.Init(Chronicler.RootDir);
            LoadIcon();
            LoadUi();
            _loaded = true;
        }

        void LoadIcon()
        {
            string dir = "";
            try { dir = Path.Combine(Path.GetDirectoryName(Application.dataPath.TrimEnd('\\', '/')), "Mods", "ChronicleClaw"); }
            catch { return; }
            _icon = LoadTex(Path.Combine(dir, "icon.png"));
            if (_icon == null) UnityEngine.Debug.LogWarning("[ChronicleClaw] icon: 找不到 " + Path.Combine(dir, "icon.png"));
            // 执笔蟹：界面内的形象（窗口页眉、卷首落款）。缺图不算错，按 icon 兜底。
            _crab = LoadTex(Path.Combine(dir, "crab.png"));
            if (_crab == null) _crab = _icon;
            // 20~30 像素下细节会糊成一团，小尺寸用「闭运算压平细节」的剪影版。
            _crabSmall = LoadTex(Path.Combine(dir, "crab_small.png"));
            if (_crabSmall == null) _crabSmall = _crab;
        }

        static Texture2D LoadTex(string p)
        {
            try
            {
                if (!File.Exists(p)) return null;
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                return tex.LoadImage(File.ReadAllBytes(p)) ? tex : null;
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[ChronicleClaw] tex " + p + ": " + e.Message); return null; }
        }

        void Update()
        {
            try
            {
                ApplyDeferredUiState();
                long _spT0 = System.Diagnostics.Stopwatch.GetTimestamp(); try { SyncGamePointerBlock(); } finally { Chronicler.WarnSlowBlock("Host.SyncGamePointerBlock", _spT0); }
                Chronicler.Poll(Time.unscaledDeltaTime);
                // F9 只由 OnGUI 的 Event 分支处理：两处都写会同一帧切两次，正反抵消，
                // 表现就是「按 F9 没反应」（2026-12-08 实测踩到）。
                try { if (Input.GetKeyDown(KeyCode.F8)) TestHarness.Run(); } catch { }

                // 滚轮检测走原生输入，**不要**依赖 OnGUI 的 Event：
                // IMGUI 的 ScrollView 会把 ScrollWheel 事件 Use() 掉（type 变 Used），
                // 放在 GUILayout.Window 之后判断永远收不到 —— v3 第一次改就是这样白修的。
                try
                {
                    if (_show)
                    {
                        Vector2 sd = Input.mouseScrollDelta;
                        if (Mathf.Abs(sd.y) > 0.01f || Mathf.Abs(sd.x) > 0.01f)
                        {
                            Vector3 m = Input.mousePosition;
                            Vector2 p = new Vector2(m.x, Screen.height - m.y);
                            if (IsPointOverBlockingUi(p)) MarkWheel("input");
                        }
                    }
                }
                catch { }

                // 自检小窗的「再检一次」：推迟到本帧 Update 执行（避免点击当帧改动 ScrollView 布局）
                if (_scRerun)
                {
                    _scRerun = false;
                    ReCheck();
                }

                // 诊断：_diag.on 里写 selfcheck → 世界就绪 8 秒后自动按一次「自检」并弹窗（无人值守截图用）
                if (_diagSelfCheck && !_diagSelfDone && _diagTab)
                {
                    if (string.IsNullOrEmpty(Chronicler.LineDir) || GameBridge.Year < 0) _diagSelfAt = 0f;
                    else if (_diagSelfAt <= 0f) _diagSelfAt = Time.unscaledTime;
                    else if (Time.unscaledTime - _diagSelfAt > 8f)
                    {
                        _diagSelfDone = true;
                        _show = true;
                        _tab = 3;
                        ReCheck();
                    }
                }

                if (!_autoShown && !string.IsNullOrEmpty(Chronicler.LineDir)) _autoShown = true;
            }
            catch (Exception e) { UnityEngine.Debug.LogError("[ChronicleClaw] Update: " + e); }
        }

        void OnApplicationQuit() { SaveUi(); Chronicler.Shutdown(); }
        void OnDestroy() { Chronicler.Flush(); }

        void LateUpdate()
        {
            // 光标压在我们的面板上时，告诉游戏「指针在 UI 上」——见 SyncGamePointerBlock。
            SyncGamePointerBlock();
            // 滚轮穿透修复 v3：见字段区注释。
            // 关键两点：① 检测在 Update 用 Input.mouseScrollDelta（IMGUI 事件会被 ScrollView 吃掉）；
            //          ② 锁定窗内**不管鼠标在哪**都锚定 —— 作者说的「移出弹窗突然缩放」正是
            //             移出瞬间不再锚定、累积的 _target_zoom 一次性生效造成的。
            try
            {
                if (Time.unscaledTime >= _zoomLockUntil)
                {
                    if (_zoomAnchor >= 0f) _zoomAnchor = -1f;
                    return;
                }
                if (_zoomAnchor < 0f) _zoomAnchor = CameraZoomNow();
                if (_zoomAnchor < 0f) return;

                float size = CameraZoomNow();
                if (size < 0f) return;

                if (Mathf.Abs(size - _zoomAnchor) > _zoomAnchor * 0.002f) CameraZoomSet(_zoomAnchor);
                CameraZoomPinTarget(_zoomAnchor);
            }
            catch { }
        }

        /// <summary>所有需要屏蔽游戏地图点击的 IMGUI 区域。设置槽位窗可能居中浮在主窗口外，必须单独算。</summary>
        bool IsPointOverBlockingUi(Vector2 guiPoint)
        {
            if (_btn.Contains(guiPoint)) return true;
            if (_show && _rect.Contains(guiPoint)) return true;
            if (_showProfiles && _profileRect.width > 1f && _profileRect.Contains(guiPoint)) return true;
            if (_showSelfCheck && _selfCheckRect.width > 1f && _selfCheckRect.Contains(guiPoint)) return true;
            return false;
        }

        /// <summary>悬停判定：IMGUI 不进 uGUI 的 EventSystem，游戏自己不知道我们盖住了地图。</summary>
        bool PointerOverOurUi()
        {
            try
            {
                Vector3 m = Input.mousePosition;
                Vector2 p = new Vector2(m.x, Screen.height - m.y);   // Input 坐标系 y 朝上，GUI 朝下
                return IsPointOverBlockingUi(p);
            }
            catch { return false; }
        }

        // ---------- 点击穿透修复 ----------
        // 现象：弹窗上点一下就同时作用于背后的世界（施放神力、选中单位、拖动镜头）。
        // 根因：IMGUI 完全不进 uGUI 的 EventSystem，`EventSystem.current.IsPointerOverGameObject()`
        // 对我们的面板返回 false，游戏的 PlayerControl 认定「指针在地图上」。
        //
        // 读游戏侧事实（probe 反汇编）：PlayerControl.updateControls 每帧调 isOverUI(false)，
        // 为 true 时把 `_over_ui_timeout = 0.05`，之后所有 isOverUI(true) 的调用都视为在 UI 上。
        // 而 isOverUI(false) → isPointerOverUIObject() → **静态字段** `_is_pointer_over_ui_object`
        // （Nullable<bool>，有值就直接返回），没值才走 EventSystem 射线。
        // 所以：光标压在我们的面板/入口按钮上时把那个静态量置 true，离开时清回 null，
        // 余下的拦截由游戏自己的计时器完成——不用改它的任何方法。
        Type _pcType;
        FieldInfo _pcOverUiFi;
        FieldInfo _pcTimeoutFi;
        MethodInfo _pcIsOverUi;
        bool _uiOverLast;
        float _uiDiagAt;

        void SyncGamePointerBlock()
        {
            try
            {
                if (_pcOverUiFi == null)
                {
                    _pcType = GameBridge.FindTypePublic("PlayerControl");
                    if (_pcType == null) return;
                    _pcOverUiFi = _pcType.GetField("_is_pointer_over_ui_object",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    _pcTimeoutFi = _pcType.GetField("_over_ui_timeout",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    _pcIsOverUi = _pcType.GetMethod("isOverUI",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                        new Type[] { typeof(bool) }, null);
                    if (_pcOverUiFi == null)
                    {
                        UnityEngine.Debug.LogWarning("[ChronicleClaw] 输入拦截：PlayerControl 上没有 _is_pointer_over_ui_object，点击仍会穿透。");
                        return;
                    }
                }
                bool over = PointerOverOurUi();
                if (over) _pcOverUiFi.SetValue(null, (object)true);      // Nullable<bool> 有值 = 强制「在 UI 上」
                else if (_uiOverLast) _pcOverUiFi.SetValue(null, null);  // 交回游戏自己判定

                // 双保险：它的 updateControls 用 isOverUI(false) 的返回值去刷新 _over_ui_timeout，
                // 而点击判定走 isOverUI(true)（先看这个计时器）。直接把计时器顶住，
                // 即使静态量被别处覆盖，本帧的点击也不会落到地图上。
                if (over && _pcTimeoutFi != null)
                {
                    try
                    {
                        object pc = GameBridge.Get(GameBridge.MapBox(), "player_control");
                        if (pc != null) _pcTimeoutFi.SetValue(pc, 0.2f);
                    }
                    catch { }
                }

                if (Chronicler.DiagOn() && Time.unscaledTime - _uiDiagAt > 1f)
                {
                    _uiDiagAt = Time.unscaledTime;
                    try
                    {
                        object pc = GameBridge.Get(GameBridge.MapBox(), "player_control");
                        object r = (pc != null && _pcIsOverUi != null)
                            ? _pcIsOverUi.Invoke(pc, new object[] { true }) : null;
                        Vector3 mm = Input.mousePosition;
                        UnityEngine.Debug.Log("[ChronicleClaw] ui-block over=" + over +
                                              " gameIsOverUI=" + (r == null ? "?" : r.ToString()) +
                                              " input=(" + mm.x.ToString("0") + "," + mm.y.ToString("0") +
                                              ") rect=" + _rect);
                    }
                    catch (Exception ex) { UnityEngine.Debug.LogWarning("[ChronicleClaw] ui-block probe: " + ex.Message); }
                }
                _uiOverLast = over;
            }
            catch { }
        }

        // ---------- 镜头缩放锁定：反射到 MoveCamera ----------

        bool ResolveZoomApi()
        {
            if (_mcTargetFi != null) return true;
            if (_mcType == null)
            {
                _mcType = GameBridge.FindTypePublic("MoveCamera");
                if (_mcType == null) return false;
                const BindingFlags st = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                const BindingFlags in_ = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                _mcInstFi = _mcType.GetField("instance", st);
                _mcCamFi = _mcType.GetField("main_camera", in_);
                _mcTargetFi = _mcType.GetField("_target_zoom", in_);
                if (_mcTargetFi == null)
                {
                    // 极少数版本会碰不到这个字段，留一行日志便于排查，别再静默失败。
                    UnityEngine.Debug.LogWarning("[ChronicleClaw] 缩放锁定：MoveCamera 上没有 _target_zoom，滚轮锁定降级。");
                }
            }
            return _mcInstFi != null && _mcCamFi != null && _mcTargetFi != null;
        }

        object MoveCam()
        {
            try { return _mcInstFi != null ? _mcInstFi.GetValue(null) : null; }
            catch { return null; }
        }

        Camera MoveCamCamera()
        {
            try
            {
                object mc = MoveCam();
                if (mc != null && _mcCamFi != null)
                {
                    Camera c = _mcCamFi.GetValue(mc) as Camera;
                    if (c != null) return c;
                }
            }
            catch { }
            return Camera.main;
        }

        float CameraZoomNow()
        {
            if (!ResolveZoomApi()) return -1f;
            Camera c = MoveCamCamera();
            return c != null ? c.orthographicSize : -1f;
        }

        void CameraZoomSet(float v)
        {
            try
            {
                if (!ResolveZoomApi()) return;
                Camera c = MoveCamCamera();
                if (c != null) c.orthographicSize = v;
            }
            catch { }
        }

        void CameraZoomPinTarget(float v)
        {
            try
            {
                if (!ResolveZoomApi()) return;
                object mc = MoveCam();
                if (mc != null) _mcTargetFi.SetValue(mc, v);
            }
            catch { }
        }

        /// <summary>开启（或延长）滚轮缩放锁定窗。窗内相机尺寸与目标一起锚回滚轮前的值。</summary>
        void MarkWheel(string via)
        {
            try
            {
                if (Time.unscaledTime < _zoomLockUntil) return;   // 已在窗内：保持原锚点，别把被推走的尺寸记成新锚
                float z = CameraZoomNow();
                if (z < 0f) return;
                _zoomAnchor = z;
                _zoomLockUntil = Time.unscaledTime + 0.35f;
                _wheelEvents++;

                if (!string.IsNullOrEmpty(Chronicler.RootDir) &&
                    File.Exists(Path.Combine(Chronicler.RootDir, "_diag.on")) &&
                    Time.unscaledTime - _zoomPinLog > 1f)
                {
                    _zoomPinLog = Time.unscaledTime;
                    UnityEngine.Debug.Log("[ChronicleClaw] wheel-lock(" + via + ") · events=" + _wheelEvents +
                                          " anchor=" + _zoomAnchor.ToString("0.##"));
                }
            }
            catch { }
        }

        void OnGUI()
        {
            if (!_loaded) { LoadIcon(); LoadUi(); _loaded = true; }
            // 诊断模式（ChronicleClaws\_diag.on）默认停在神鉴：无人值守看界面时不用点鼠标。
            // 主菜单那次 OnGUI 里 RootDir 还是空的，所以这里每次检查、只生效一次。
            if (!_diagTab && Chronicler.DiagOn())
            {
                _tab = 1; _diagTab = true; ReadDiagOptions();
                if (_diagGaze >= 0) _gaze = _diagGaze;
                if (_diagGsub >= 0) _gsub = Mathf.Clamp(_diagGsub, 0, GazeGroupKinds.Length - 1);
                if (!string.IsNullOrEmpty(_diagBioCat)) _bioCat = _diagBioCat;
                if (_diagTabIdx >= 0) _tab = _diagTabIdx;
                if (_diagWuTab >= 0) _wuTab = _diagWuTab;
                if (_diagWuCat >= 0) _wuCat = _diagWuCat;
                if (_diagWuEnd >= 0) _wuEnd = _diagWuEnd;
                if (_diagWuSt >= 0) _wuWSt = _diagWuSt;
                if (_diagWuKind >= 0) _wuWKind = _diagWuKind;
                if (_diagWuCen >= 0) _wuCentury = _diagWuCen;
            }
            if (_icon == null && Time.unscaledTime - _iconLastTry > 5f)
            {
                _iconLastTry = Time.unscaledTime;
                LoadIcon();   // 图标懒加载重试：Awake 里加载失败/文件后到都能补上
            }
            EnsureRects();

            try
            {
                Event e0 = Event.current;
                if (e0 != null && e0.type == EventType.KeyDown && e0.keyCode == KeyCode.F9)
                {
                    _show = !_show;
                    e0.Use();
                }
            }
            catch { }

            HandleButtonDrag();
            DrawLauncher();

            if (!_show) return;
            try
            {
                Font prev = GUI.skin.font;
                if (_font != null) GUI.skin.font = _font;
                // 标题留空：标题栏由 DrawWindow 自绘（配色统一 + 右上角 X），见 §21
                _rect = GUILayout.Window(0x0C1A, _rect, DrawWindow, "");

                if (_showProfiles)
                {
                    EnsureProfileRects();
                    // 确认层必须画在同一个模态窗口内：再开第二层 GUI.ModalWindow 会让
                    // 第一层窗口的按钮/输入在部分 Unity IMGUI 事件序列下收不到点击。
                    _profileRect = GUI.ModalWindow(0x0C1B, _profileRect, DrawProfilesWindow, "");
                }

                if (_showSelfCheck)
                {
                    EnsureSelfCheckRect();
                    _selfCheckRect = GUI.ModalWindow(0x0C1C, _selfCheckRect, DrawSelfCheckWindow, "");
                }

                GUI.skin.font = prev;

                // 兜底：OnGUI 的 ScrollWheel 事件（有些输入路径下 Input.mouseScrollDelta 会滞后一帧）
                Event ew = Event.current;
                if (ew != null && ew.type == EventType.ScrollWheel &&
                    IsPointOverBlockingUi(ew.mousePosition))
                    MarkWheel("gui");

                Event e1 = Event.current;
                if (e1 != null && e1.type == EventType.MouseUp) SaveUi();

                // IMGUI 的事件跑在 Update 之后：这里再同步一次，本帧的点击就不会落到游戏那边。
                SyncGamePointerBlock();
            }
            catch (Exception ex) { UnityEngine.Debug.LogError("[ChronicleClaw] OnGUI: " + ex); }
        }

        // ---------- 位置 ----------

        void EnsureRects()
        {
            if (_btn.x < 0f || _btn.y < 0f)
                _btn = new Rect(22f, Screen.height * 0.5f - 58f, 86f, 116f);

            // 窗口尺寸三语统一：切语言不再跳大小；外文靠自适应栏宽 + 折行防溢出
            if (_rect.x < 0f || _rect.y < 0f)
                _rect = new Rect(Screen.width - WinW - 20f, 72f, WinW, WinH);
            if (_rect.width < WinW) _rect.width = WinW;   // 旧 ui.json 的窄窗口自动撑到新默认宽

            // 旧 ui.json 存的是 54×68，升级后自动撑到能放下蟹+字
            _btn.width = Mathf.Max(_btn.width, 86f);
            _btn.height = Mathf.Max(_btn.height, 116f);
            _btn.x = Mathf.Clamp(_btn.x, 0f, Mathf.Max(0f, Screen.width - _btn.width));
            _btn.y = Mathf.Clamp(_btn.y, 0f, Mathf.Max(0f, Screen.height - _btn.height));

            float maxW = Mathf.Max(560f, Screen.width - 20f);
            _rect.width = Mathf.Clamp(_rect.width, Mathf.Min(WinW, maxW), maxW);
            _rect.height = Mathf.Clamp(_rect.height, 560f, Mathf.Max(560f, Screen.height - 20f));
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
        }

        // 诊断开关除了「在不在」还可以带参数（无人值守看界面用）：
        //   gaze=0..3 指定神鉴大类；tab=0..3 指定顶层页签（2=谋战 3=设置）；font=10..24 临时覆盖字号；list 只列目录、不自动打开条目。
        void ReadDiagOptions()
        {
            try
            {
                string p = Path.Combine(Chronicler.RootDir ?? "", "_diag.on");
                if (!File.Exists(p)) return;
                string t = File.ReadAllText(p);
                Match m = Regex.Match(t, "gaze\\s*=\\s*(\\d)");
                if (m.Success) _diagGaze = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 3);
                m = Regex.Match(t, "gsub\\s*=\\s*(\\d)");
                if (m.Success) _diagGsub = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 5);
                m = Regex.Match(t, "biocat\\s*=\\s*([a-z]+)");
                if (m.Success) _diagBioCat = m.Groups[1].Value;
                Match mt = Regex.Match(t, "tab\\s*=\\s*(\\d)");
                if (mt.Success) _diagTabIdx = Mathf.Clamp(int.Parse(mt.Groups[1].Value), 0, 3);
                m = Regex.Match(t, "font\\s*=\\s*(\\d+)");
                if (m.Success) _diagFont = Mathf.Clamp(int.Parse(m.Groups[1].Value), 10, 24);
                _diagList = t.IndexOf("list", StringComparison.OrdinalIgnoreCase) >= 0;
                _diagSelfCheck = t.IndexOf("selfcheck", StringComparison.OrdinalIgnoreCase) >= 0;
                m = Regex.Match(t, "wutab\\s*=\\s*(\\d)");
                if (m.Success) _diagWuTab = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 1);
                m = Regex.Match(t, "wucat\\s*=\\s*(\\d)");
                if (m.Success) _diagWuCat = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 4);
                m = Regex.Match(t, "wuend\\s*=\\s*(\\d)");
                if (m.Success) _diagWuEnd = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 3);
                m = Regex.Match(t, "wust\\s*=\\s*(\\d)");
                if (m.Success) _diagWuSt = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 3);
                m = Regex.Match(t, "wukind\\s*=\\s*(\\d)");
                if (m.Success) _diagWuKind = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 2);
                m = Regex.Match(t, "wucen\\s*=\\s*(\\d+)");
                if (m.Success) _diagWuCen = Mathf.Clamp(int.Parse(m.Groups[1].Value), 0, 999999);
                _diagWuOpen = t.IndexOf("wuopen", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { }
        }

        string UiPath()
        {
            string root = Chronicler.RootDir;
            if (string.IsNullOrEmpty(root))
            {
                try { root = Path.Combine(Path.GetDirectoryName(Application.dataPath.TrimEnd('\\', '/')), "ChronicleClaws"); }
                catch { return null; }
            }
            Directory.CreateDirectory(root);
            return Path.Combine(root, "ui.json");
        }

        void LoadUi()
        {
            try
            {
                string p = UiPath();
                if (p == null || !File.Exists(p)) return;
                string s = File.ReadAllText(p);
                _btn.x = GetI(s, "bx", _btn.x); _btn.y = GetI(s, "by", _btn.y);
                _btn.width = GetI(s, "bw", _btn.width); _btn.height = GetI(s, "bh", _btn.height);
                _rect.x = GetI(s, "wx", _rect.x); _rect.y = GetI(s, "wy", _rect.y);
                _rect.width = GetI(s, "ww", _rect.width); _rect.height = GetI(s, "wh", _rect.height);
                _show = GetI(s, "shown", 0) == 1;
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[ChronicleClaw] LoadUi: " + e.Message); }
        }

        static float GetI(string s, string key, float fallback)
        {
            Match m = Regex.Match(s, "\"" + key + "\"\\s*:\\s*(-?\\d+)");
            if (!m.Success) return fallback;
            int v;
            return int.TryParse(m.Groups[1].Value, out v) ? (float)v : fallback;
        }

        void SaveUi()
        {
            try
            {
                string p = UiPath();
                if (p == null) return;
                File.WriteAllText(p,
                    "{\"bx\":" + (int)_btn.x + ",\"by\":" + (int)_btn.y +
                    ",\"bw\":" + (int)_btn.width + ",\"bh\":" + (int)_btn.height +
                    ",\"wx\":" + (int)_rect.x + ",\"wy\":" + (int)_rect.y +
                    ",\"ww\":" + (int)_rect.width + ",\"wh\":" + (int)_rect.height +
                    ",\"shown\":" + (_show ? 1 : 0) + "}");
            }
            catch { }
        }

        // ---------- 入口按钮 ----------

        void HandleButtonDrag()
        {
            Event e = Event.current;
            if (e == null) return;

            if (e.type == EventType.MouseDown && _btn.Contains(e.mousePosition))
            {
                _dragBtn = true; _moved = false;
                _grab = e.mousePosition - new Vector2(_btn.x, _btn.y);
                e.Use();
            }
            else if (_dragBtn && e.type == EventType.MouseDrag)
            {
                Vector2 p = e.mousePosition - _grab;
                _btn.x = Mathf.Clamp(p.x, 0f, Mathf.Max(0f, Screen.width - _btn.width));
                _btn.y = Mathf.Clamp(p.y, 0f, Mathf.Max(0f, Screen.height - _btn.height));
                _moved = true;
                e.Use();
            }
            else if (_dragBtn && e.type == EventType.MouseUp)
            {
                _dragBtn = false;
                if (!_moved) _show = !_show; else SaveUi();
                e.Use();
            }
        }

        // ---- 入口按钮美化：「铜印徽章」（2026-12-22，作者全权委托）----
        // 黑/白描边在这块棕底上都不讨好：蟹与字都是米色，描边只会把轮廓糊成一团。
        // 现在改成——深色圆徽（暗盘 + 青铜圈 + 细内环）垫在蟹后面，底色由徽章统一提供，
        // 蟹只留极细的墨线勾边 + 两层柔影；「史 钳」去掉八邻位描边改单层墨影（不再发胖）。
        // 徽章与渐变底都是运行时按像素算出来的，不引入外部素材；想回退见 backup/2026-12-22_pre-launcher。
        static readonly Color ClawInk = new Color(0.16f, 0.09f, 0.05f, 1f);
        static readonly Color ClawTextFill = new Color(0.965f, 0.925f, 0.845f, 1f);
        static readonly Color ClawTextShadow = new Color(0.07f, 0.045f, 0.025f, 0.88f);
        static readonly Color ClawRimTop = new Color32(232, 197, 126, 255);
        static readonly Color ClawRimBot = new Color32(176, 134, 72, 255);
        const float ClawMedalRFrac = 0.415f;   // 徽章外径占贴图边长的比例（其余留给柔影）——绘制时按它把「可见直径」换算回贴图尺寸

        // 正片叠底用的「src over dst」（直通 alpha）
        static void Over(ref Color dst, Color src)
        {
            float sa = src.a, da = dst.a;
            float oa = sa + da * (1f - sa);
            if (oa <= 0.0001f) { dst = new Color(0, 0, 0, 0); return; }
            dst.r = (src.r * sa + dst.r * da * (1f - sa)) / oa;
            dst.g = (src.g * sa + dst.g * da * (1f - sa)) / oa;
            dst.b = (src.b * sa + dst.b * da * (1f - sa)) / oa;
            dst.a = oa;
        }

        /// <summary>入口按钮专用底：圆角矩形 + 上下渐变 + 1px 暖金细边（9-slice，style.border 取 radius+2）。</summary>
        static Texture2D PlateTex(int n, float radius, Color top, Color bottom, Color edge)
        {
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            float br = 1.1f;
            for (int y = 0; y < n; y++)
            {
                Color row = Color.Lerp(bottom, top, y / (float)(n - 1));   // Unity 纹理 y=0 在下
                for (int x = 0; x < n; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float cx = Mathf.Clamp(px, radius, n - radius), cy = Mathf.Clamp(py, radius, n - radius);
                    float qx = px - cx, qy = py - cy;
                    float d = Mathf.Sqrt(qx * qx + qy * qy) - radius;   // 圆角矩形有向距离（<0 在内）
                    float aa = Mathf.Clamp01(0.5f - d);
                    if (aa <= 0f) { t.SetPixel(x, y, new Color(0, 0, 0, 0)); continue; }
                    float eb = Mathf.Clamp01(d + br + 0.5f);            // 靠边 1px 过渡到边线色
                    Color c = Color.Lerp(new Color(row.r, row.g, row.b, 1f), new Color(edge.r, edge.g, edge.b, 1f), eb);
                    t.SetPixel(x, y, new Color(c.r, c.g, c.b, row.a * aa));
                }
            }
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }

        /// <summary>铜印徽章贴图：柔影 + 径向渐变暗盘 + 上下渐变青铜圈 + 细内环（逐像素合成，128×128）。</summary>
        static Texture2D MedalTex(int n)
        {
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            float c = n * 0.5f;
            float R = n * ClawMedalRFrac;   // 徽章外径（四周留白给柔影）
            float rimW = n * 0.052f;        // 青铜圈宽
            float ringR = R - rimW - n * 0.052f;
            float ringW = Mathf.Max(0.8f, n * 0.010f);
            float shOff = n * 0.035f, shBlur = n * 0.055f;
            Color discIn = new Color(0.205f, 0.150f, 0.100f, 1f);
            Color discOut = new Color(0.095f, 0.064f, 0.042f, 1f);
            Color ringCol = new Color(ClawRimTop.r, ClawRimTop.g, ClawRimTop.b, 0.40f);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - c, dy = y + 0.5f - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    Color acc = new Color(0, 0, 0, 0);
                    // ① 柔影：向下偏移的椭圆，用平滑衰减模拟高斯
                    float sd = Mathf.Sqrt(dx * dx + (dy + shOff) * (dy + shOff)) - R * 0.985f;
                    float sa = Mathf.Clamp01(-sd / shBlur);
                    sa = sa * sa * (3f - 2f * sa) * 0.50f;
                    if (sa > 0.001f) Over(ref acc, new Color(0f, 0f, 0f, sa));
                    // ② 暗盘：径向渐变（中心略亮，靠边收暗）
                    float discA = Mathf.Clamp01(R - d + 0.5f);
                    if (discA > 0f)
                    {
                        float u = Mathf.Clamp01(d / (R - rimW));
                        Color dc = Color.Lerp(discIn, discOut, u * u);
                        dc.a = discA;
                        Over(ref acc, dc);
                    }
                    // ③ 青铜圈：上亮下暗的金属渐变
                    float rimA = Mathf.Clamp01(d - (R - rimW) + 0.5f) * Mathf.Clamp01(R - d + 0.5f);
                    if (rimA > 0f)
                    {
                        float vy = Mathf.Clamp01(dy / R * 0.5f + 0.5f);
                        Color rc = Color.Lerp(ClawRimBot, ClawRimTop, vy);
                        rc.a = rimA;
                        Over(ref acc, rc);
                    }
                    // ④ 细内环（阴刻线）
                    float rla = Mathf.Clamp01(1f - Mathf.Abs(d - ringR) / ringW);
                    if (rla > 0f && discA > 0f) { Color lc = ringCol; lc.a *= rla * discA; Over(ref acc, lc); }
                    t.SetPixel(x, y, acc);
                }
            }
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }

        /// <summary>入口图标：铜印徽章垫底 → 蟹的柔影（两层错位）→ 极细墨线勾边 → 蟹本体。</summary>
        void DrawClawIcon(Rect iconR)
        {
            float disc = Mathf.Min(Mathf.Min(iconR.width - 8f, iconR.height - 6f), _btn.width - 24f);   // 可见徽章直径（默认 62）
            float texSize = disc / (2f * ClawMedalRFrac);   // 贴图里只有 2×0.415 是徽章本体，其余是柔影留白
            Rect medR = new Rect(iconR.center.x - texSize * 0.5f, iconR.center.y - texSize * 0.5f, texSize, texSize);
            if (_texClawMedal != null) GUI.DrawTexture(medR, _texClawMedal, ScaleMode.StretchToFill, true);
            Texture2D tex = _crab != null ? _crab : _icon;
            if (tex == null) return;
            float cs = disc * 0.78f;   // 蟹略小于徽章内盘，四周留出一圈暗盘与铜圈
            Rect cr = new Rect(medR.center.x - cs * 0.5f, medR.center.y - cs * 0.5f + 0.6f, cs, cs);
            Color prev = GUI.color;
            // 柔影：蟹剪影染黑半透明叠两层（近实远虚）
            GUI.color = new Color(0f, 0f, 0f, 0.30f);
            GUI.DrawTexture(new Rect(cr.x, cr.y + 2.4f, cr.width, cr.height), tex, ScaleMode.ScaleToFit, true);
            GUI.color = new Color(0f, 0f, 0f, 0.34f);
            GUI.DrawTexture(new Rect(cr.x, cr.y + 1.5f, cr.width, cr.height), tex, ScaleMode.ScaleToFit, true);
            // 墨线勾边（8 向，细）：底已是暗盘，只为收净剪影边缘、把腿间缝隙压实
            GUI.color = ClawInk;
            for (int i = 0; i < 8; i++)
            {
                float a = i * (Mathf.PI * 2f / 8f);
                GUI.DrawTexture(new Rect(cr.x + Mathf.Cos(a) * 1.15f, cr.y + Mathf.Sin(a) * 1.15f, cr.width, cr.height),
                                tex, ScaleMode.ScaleToFit, true);
            }
            GUI.color = prev;
            GUI.DrawTexture(cr, tex, ScaleMode.ScaleToFit, true);
        }

        /// <summary>绝对定位文字 + 单层墨影（替代原先的八邻位描边：描边会把 12–18px 的粗字糊成一团）。</summary>
        static void GuiLabelShadowed(Rect r, string text, GUIStyle st, Color fill, Color shadow, float dy)
        {
            Color prev = GUI.contentColor;
            GUI.contentColor = shadow;
            L.GuiLabel(new Rect(r.x, r.y + dy, r.width, r.height), text, st);
            GUI.contentColor = fill;
            L.GuiLabel(r, text, st);
            GUI.contentColor = prev;
        }

        // 入口按钮：上面执笔蟹、下面「史钳」。比原来大一圈，图标才认得出。
        void DrawLauncher()
        {
            if (!Chronicler.CfgBool("show_claw")) return;
            try
            {
                BuildTex();
                if (_btnStyle == null)
                {
                    _btnStyle = MakeBtn(_texClawOff, _texClawOffHi, new Color(0.90f, 0.86f, 0.76f), TextAnchor.MiddleCenter);
                    _btnStyle.margin = new RectOffset(0, 0, 0, 0);
                    _btnStyle.border = new RectOffset(10, 10, 10, 10);   // 48px 底图、圆角 8 → 9-slice 切角 10
                }
                _btnStyle.normal.background = _show ? _texClawOn : _texClawOff;
                _btnStyle.hover.background = _show ? _texClawOnHi : _texClawOffHi;
                _btnStyle.active.background = _show ? _texClawOnHi : _texClawOffHi;
                _btnStyle.focused.background = _show ? _texClawOn : _texClawOff;

                GUI.Box(_btn, GUIContent.none, _btnStyle);

                float pad = 8f;
                // 题字：起点给到比正文大一号（中文「史 钳」两字吃得下 20px，比原先 12px 的小字更镇得住按钮）；
                // 外文（ChronicleClaw / Хроноклешня）由下面的自适配循环缩到放得下为止。
                string cap = I18n.T("史 钳");
                int capFs = Mathf.Clamp(_fs + 2, 12, 22);   // 与页眉同大（16px）：再大这款像素字体的「史」会糊成「虫」
                if (_clawText != null)
                {
                    float maxW = _btn.width - 12f;
                    _clawText.fontSize = capFs;
                    while (capFs > 8 && TextW(_clawText, cap) > maxW) { capFs--; _clawText.fontSize = capFs; }
                }
                float textH = Mathf.Clamp(capFs + 6f, 18f, 30f);
                Rect iconR = new Rect(_btn.x + pad, _btn.y + pad, _btn.width - pad * 2f, _btn.height - textH - pad * 1.5f);
                DrawClawIcon(iconR);   // 铜印徽章 + 蟹（柔影/墨线勾边），2026-12-22 美化

                Color prev = GUI.contentColor;
                Rect labR = new Rect(_btn.x, _btn.y + _btn.height - textH - 2f, _btn.width, textH);
                GuiLabelShadowed(labR, cap, _clawText, ClawTextFill, ClawTextShadow, 1.5f);   // 墨影代替描边：字不再发胖
                GUI.contentColor = prev;

                L.GuiLabel(new Rect(_btn.x - 10f, _btn.y - 19f, _btn.width + 20f, 18f),
                          Chronicler.Recorded + " 条", _meta);

                // 语言切换：入口按钮正下方，常驻显眼。用国际通用语言代码 ZH/EN/RU，
                // 任何语言的玩家都能认出这是语言切换（不用认识「中」字）。
                if (_langBtn == null)
                {
                    EnsureStyles();   // 复用书页按钮配色，视觉统一（木色圆角）
                    _langBtn = new GUIStyle(_setBtn);
                    _langBtn.fontSize = Mathf.Max(11, _fs - 2);
                    _langBtn.fontStyle = FontStyle.Bold;
                    _langBtn.wordWrap = true;                     // 俄文 «Language: RU» 过长时换行
                    _langBtn.alignment = TextAnchor.MiddleCenter;
                    _langBtn.padding = new RectOffset(4, 4, 4, 4);
                    if (_font != null) _langBtn.font = _font;
                }
                // 加高按钮，让换行后的第二行也放得下
                Rect langR = new Rect(_btn.x - 4f, _btn.y + _btn.height + 8f, _btn.width + 8f, 46f);
                if (GUI.Button(langR, I18n.ToggleLabel, _langBtn))
                    SwitchLang();
            }
            catch { }
        }

        /// <summary>切语言 + 作废所有「按内容缓存」的译文。以前切完语言只有窗口外壳（即时翻译）变了，
        /// 书页正文 _cLine、神鉴列表 _listText、人物志都还停在旧语（作者截图：中文外壳 + 俄文正文）。</summary>
        void SwitchLang()
        {
            I18n.Toggle();
            _cLine.Clear();
            _cWidth = -1f;
            _cFirst = null;
            _visCount = -1;         // 下个 Layout 重建可视索引（行高也随译文长度变）
            _visFirst = null;
            _visBuiltAt = -999f;    // 绕过 0.4s 节流，立刻重建
            _listKey = "";
            _bioStamp = "";         // 下次进人物页重建人物志
        }

        // ---------- 面板 ----------

        void DrawWindow(int id)
        {
            EnsureStyles();

            // 面板底色：从 y=0 铺满，连标题栏一起盖掉，让弹窗最上方配色也统一（原来是引擎蓝灰标题栏）
            try
            {
                GUI.DrawTexture(new Rect(0f, 0f, _rect.width, _rect.height),
                                _texPanel, ScaleMode.StretchToFill);
            }
            catch { }

            // 自绘标题栏（引擎标题栏已留空并盖住）：品牌名 + 右上角 X
            float tbH = 22f;
            try
            {
                // 标题文字
                Rect titleR = new Rect(10f, 0f, _rect.width - 120f, tbH);
                GUI.Label(titleR, I18n.T("ChronicleClaw 史钳 · 世界编年史"), _h2);
                // 右上角 X 关闭（绝对定位，压在最上层）
                Rect xR = new Rect(_rect.width - 30f, 2f, 26f, tbH - 4f);
                if (GUI.Button(xR, "✕", _closeBtn)) _show = false;
            }
            catch { }

            GUILayout.Space(tbH);   // 给自绘标题栏留出垂直空间
            GUILayout.BeginVertical();

            // 页眉（替代引擎标题栏）：执笔蟹 + 书名/卷名 + 语言按钮 + X 关闭
            GUILayout.BeginHorizontal(GUILayout.Height(RowH(18)));
            if (_crabSmall != null)
            {
                float s = RowH(18);
                Rect ir = GUILayoutUtility.GetRect(s, s, GUILayout.Width(s), GUILayout.Height(s));
                GUI.DrawTexture(ir, _crabSmall, ScaleMode.ScaleToFit, true);
                GUILayout.Space(5);
            }
            L.Label("史 钳", _h2, GUILayout.ExpandWidth(false));
            L.Label("· " + (string.IsNullOrEmpty(GameBridge.WorldName) ? "未开卷" : GameBridge.WorldName),
                            _meta, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            // 语言切换：三语循环，显示 "Language: XX"
            if (L.Button(I18n.ToggleLabel, _setBtn,
                         GUILayout.Height(RowH(10)), GUILayout.Width(RowH(80))))
                SwitchLang();
            GUILayout.EndHorizontal();

            L.Label("", _sep, GUILayout.Height(1));

            // 标签栏
            GUILayout.BeginHorizontal();
            if (L.Button("世 界 史", _tab == 0 ? _tabOn : _tabOff, GUILayout.Height(RowH(12)))) _tab = 0;
            if (L.Button("神 鉴", _tab == 1 ? _tabOn : _tabOff, GUILayout.Height(RowH(12)))) _tab = 1;
            if (L.Button("谋 战", _tab == 2 ? _tabOn : _tabOff, GUILayout.Height(RowH(12)))) _tab = 2;
            if (L.Button("设 置", _tab == 3 ? _tabOn : _tabOff, GUILayout.Height(RowH(12)))) _tab = 3;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);

            if (_tab == 0) DrawBook();
            else if (_tab == 1) DrawGaze();
            else if (_tab == 2) DrawWuPage();
            else DrawSettings();

            GUILayout.Space(2);
            L.Label(Chronicler.StatusLine(), _meta);

            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0, 0, 10000, 22));
        }

        // 行高一律按字号算：写死 19/24 时把设置里的字号调大就会把字裁掉一半。
        float RowH(float extra) { return _fs + extra; }

        /// <summary>实测文字宽度：外文比中文长 2–3 倍，写死宽度会把按钮字撑出框
        /// （俄文设置页的选项按钮、底部按钮都曾溢出/互相压字）。</summary>
        float TextW(GUIStyle st, string s)
        {
            if (st == null || string.IsNullOrEmpty(s)) return 0f;
            return st.CalcSize(new GUIContent(s)).x;
        }

        static Texture2D SolidTex(Color c)
        {
            Texture2D t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        // 圆角纯色纹理：IMGUI 的默认按钮是 Unity 蓝灰，跟古卷配色打架；
        // 用 9-slice（border=radius）套上去，既有圆角又不用外部素材。
        const int RoundPx = 16;
        static Texture2D RoundTex(Color fill)
        {
            int n = RoundPx;
            float r = 6f;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Max(r - x, x - (n - 1 - r), 0f);
                    float dy = Mathf.Max(r - y, y - (n - 1 - r), 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(r - d + 0.5f);
                    t.SetPixel(x, y, new Color(fill.r, fill.g, fill.b, fill.a * a));
                }
            }
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        void BuildTex()
        {
            if (_texPanel != null) return;
            _texPanel = SolidTex(new Color(0.12f, 0.10f, 0.08f, 0.94f));
            if (_texDim == null) _texDim = SolidTex(new Color(0f, 0f, 0f, 0.58f));
            _texOn = RoundTex(new Color(0.82f, 0.70f, 0.45f, 1f));
            _texOff = RoundTex(new Color(0.21f, 0.18f, 0.14f, 0.92f));
            _texHover = RoundTex(new Color(0.36f, 0.31f, 0.23f, 0.98f));
            _texCard = RoundTex(new Color(0.24f, 0.21f, 0.16f, 0.90f));
            _texCardOn = RoundTex(new Color(0.38f, 0.32f, 0.23f, 1f));
            _texSubOn = RoundTex(new Color(0.46f, 0.39f, 0.27f, 1f));
            _texSep = SolidTex(new Color(0.80f, 0.70f, 0.48f, 0.30f));
            // 入口按钮专用：关窗=深咖、开窗=橄榄棕，悬停各提亮一档；圆角 8 + 1px 暖金细边（9-slice border=10）
            _texClawOff = PlateTex(48, 8f, new Color(0.255f, 0.215f, 0.165f, 0.97f), new Color(0.175f, 0.148f, 0.115f, 0.97f), new Color(0.80f, 0.66f, 0.40f, 1f));
            _texClawOffHi = PlateTex(48, 8f, new Color(0.335f, 0.285f, 0.215f, 0.99f), new Color(0.245f, 0.208f, 0.158f, 0.99f), new Color(0.88f, 0.74f, 0.46f, 1f));
            _texClawOn = PlateTex(48, 8f, new Color(0.500f, 0.425f, 0.295f, 1f), new Color(0.405f, 0.345f, 0.240f, 1f), new Color(0.86f, 0.72f, 0.45f, 1f));
            _texClawOnHi = PlateTex(48, 8f, new Color(0.550f, 0.470f, 0.330f, 1f), new Color(0.455f, 0.390f, 0.270f, 1f), new Color(0.93f, 0.79f, 0.51f, 1f));
            _texClawMedal = MedalTex(128);
        }

        // 古卷配色：底=深褐，字=米色，选中=暖金
        GUIStyle MakeBtn(Texture2D bg, Texture2D hover, Color text, TextAnchor align)
        {
            GUIStyle s = new GUIStyle();
            s.alignment = align;
            s.wordWrap = false;
            s.padding = new RectOffset(8, 8, 3, 3);
            s.margin = new RectOffset(0, 0, 0, 3);
            s.border = new RectOffset(6, 6, 6, 6);
            s.normal.background = bg;
            s.normal.textColor = text;
            s.hover.background = hover;
            s.hover.textColor = text;
            s.active.background = hover;
            s.active.textColor = text;
            s.focused.background = bg;
            s.focused.textColor = text;
            if (_font != null) s.font = _font;
            return s;
        }

        void EnsureStyles()
        {
            BuildTex();
            int fs = Mathf.Clamp(Chronicler.CfgInt("font_size"), 10, 24);
            if (_diagFont > 0) fs = _diagFont;   // 诊断：临时覆盖字号，验证大字不被裁
            _fs = fs;

            if (_tabOn == null)
            {
                _tabOn = MakeBtn(_texOn, _texOn, new Color(0.16f, 0.12f, 0.07f), TextAnchor.MiddleCenter);
                _tabOn.fontStyle = FontStyle.Bold;

                _tabOff = MakeBtn(_texOff, _texHover, new Color(0.90f, 0.86f, 0.76f), TextAnchor.MiddleCenter);

                _h1 = new GUIStyle(GUI.skin.label);
                _h1.fontStyle = FontStyle.Bold;
                _h1.wordWrap = true;
                if (_font != null) _h1.font = _font;

                // 正文条目做成「看起来像文字」的按钮：点得到、能跳地图，但不改变排版观感。
                _lineBtn = new GUIStyle(GUI.skin.label);
                _lineBtn.wordWrap = true;
                _lineBtn.alignment = TextAnchor.UpperLeft;
                _lineBtn.padding = new RectOffset(2, 2, 0, 0);
                if (_font != null) _lineBtn.font = _font;

                _navOn = MakeBtn(_texOn, _texOn, new Color(0.16f, 0.12f, 0.07f), TextAnchor.MiddleLeft);
                _navOn.fontStyle = FontStyle.Bold;
                _navOff = MakeBtn(_texOff, _texHover, new Color(0.90f, 0.86f, 0.76f), TextAnchor.MiddleLeft);
                _subOn = MakeBtn(_texSubOn, _texSubOn, new Color(0.13f, 0.10f, 0.06f), TextAnchor.MiddleLeft);
                _subOff = MakeBtn(_texCard, _texHover, new Color(0.78f, 0.73f, 0.62f), TextAnchor.MiddleLeft);
                _chip = MakeBtn(_texOff, _texHover, new Color(0.90f, 0.86f, 0.76f), TextAnchor.MiddleCenter);
                _card = MakeBtn(_texCard, _texCardOn, new Color(0.93f, 0.90f, 0.82f), TextAnchor.MiddleLeft);
                _card.wordWrap = true;
                _card.padding = new RectOffset(8, 8, 4, 4);
                _cardDim = MakeBtn(_texCard, _texCardOn, new Color(0.62f, 0.58f, 0.50f), TextAnchor.MiddleLeft);
                _cardDim.wordWrap = true;
                _cardDim.padding = new RectOffset(8, 8, 4, 4);
                _cardDim.fontStyle = FontStyle.Italic;

                // 标题一律单行：wordWrap=true 的样式交给 GUI.Label 时，IMGUI 按一行行高算文本区并把底部裁掉
                // （作者截图：自绘标题栏「…世界编年史」的「史」底下一画被切）。不折行 + 允许溢出即可完整显示。
                _h2 = new GUIStyle(GUI.skin.label);
                _h2.fontStyle = FontStyle.Bold;
                _h2.wordWrap = false;
                _h2.clipping = TextClipping.Overflow;
                if (_font != null) _h2.font = _font;

                _meta = new GUIStyle(GUI.skin.label);
                _meta.wordWrap = true;
                if (_font != null) _meta.font = _font;

                // 自检报告行：rich text（✓/!/✗ 与读数上色），折行
                _scLine = new GUIStyle(GUI.skin.label);
                _scLine.wordWrap = true;
                _scLine.richText = true;
                if (_font != null) _scLine.font = _font;

                _kvKey = new GUIStyle(GUI.skin.label);
                if (_font != null) _kvKey.font = _font;
                _kvVal = new GUIStyle(GUI.skin.label);
                _kvVal.wordWrap = true;
                if (_font != null) _kvVal.font = _font;

                _title = new GUIStyle(_h1);
                _title.fontStyle = FontStyle.Bold;
                _title.alignment = TextAnchor.MiddleLeft;
                if (_font != null) _title.font = _font;

                _setBtn = MakeBtn(_texOff, _texHover, new Color(0.90f, 0.86f, 0.76f), TextAnchor.MiddleCenter);
                _setBtn.padding = new RectOffset(6, 6, 3, 3);
                // X 关闭：与按钮同配色，但悬停偏红，一眼看出是关闭
                _closeBtn = MakeBtn(_texOff, _texHover, new Color(0.95f, 0.91f, 0.82f), TextAnchor.MiddleCenter);
                _closeBtn.fontStyle = FontStyle.Bold;
                _closeBtn.padding = new RectOffset(0, 0, 0, 0);
                _toggle = new GUIStyle(GUI.skin.toggle);
                _toggle.normal.textColor = new Color(0.90f, 0.86f, 0.76f);
                _toggle.hover.textColor = new Color(0.98f, 0.95f, 0.88f);
                _toggle.active.textColor = new Color(0.98f, 0.95f, 0.88f);
                _toggle.focused.textColor = new Color(0.98f, 0.95f, 0.88f);
                if (_font != null) _toggle.font = _font;
                _clawText = new GUIStyle(GUI.skin.label);
                _clawText.alignment = TextAnchor.MiddleCenter;
                _clawText.fontStyle = FontStyle.Bold;
                // 像素字体在 16px 时「史」的底下一捺会压到行框外，Clip 会把它切掉（看着像「虫」）→ 允许溢出
                _clawText.clipping = TextClipping.Overflow;
                if (_font != null) _clawText.font = _font;

                _field = new GUIStyle(GUI.skin.textField);
                _field.normal.background = _texCard;
                _field.hover.background = _texCardOn;
                _field.focused.background = _texCardOn;
                _field.normal.textColor = new Color(0.94f, 0.91f, 0.83f);
                _field.hover.textColor = new Color(0.97f, 0.95f, 0.90f);
                _field.focused.textColor = new Color(0.97f, 0.95f, 0.90f);
                _field.padding = new RectOffset(8, 8, 3, 3);
                _field.border = new RectOffset(6, 6, 6, 6);
                if (_font != null) _field.font = _font;

                _sep = new GUIStyle();
                _sep.normal.background = _texSep;
                _sep.fixedHeight = 1f;
                _sep.margin = new RectOffset(0, 0, 4, 4);
            }

            _tabOn.fontSize = fs;
            _tabOff.fontSize = Math.Max(10, fs - 1);
            _h1.fontSize = fs + 1;
            _h2.fontSize = fs + 2;
            _title.fontSize = fs + 3;
            _field.fontSize = fs;
            _setBtn.fontSize = Math.Max(10, fs - 1);
            _toggle.fontSize = fs;
            _clawText.fontSize = Mathf.Clamp(fs - 2, 11, 22);
            _meta.fontSize = Math.Max(10, fs - 2);
            if (_scLine != null) _scLine.fontSize = Math.Max(11, fs - 1);
            _kvKey.fontSize = fs;
            _kvVal.fontSize = fs;
            _navOn.fontSize = fs;
            _navOff.fontSize = fs;
            _subOn.fontSize = Math.Max(10, fs - 1);
            _subOff.fontSize = Math.Max(10, fs - 1);
            _chip.fontSize = Math.Max(10, fs - 1);
            _card.fontSize = fs;
            _cardDim.fontSize = fs;
            if (_lineBtn != null) _lineBtn.fontSize = fs;
            if (_langBtn != null) _langBtn.fontSize = Mathf.Max(11, fs - 2);
            if (_closeBtn != null) _closeBtn.fontSize = Mathf.Max(11, fs);
            // 自绘标题栏用的是 _h2，要保证有字号
            _h2.fontSize = fs + 2;
        }

        // ---- 书页正文的渲染缓存（虚拟滚动） ----
        // 以前每帧都把整本 Entries 从尾到头扫一遍、再给最近 400 条各建一个 Label，
        // 条目上千时开窗明显卡。现在：行文本按条缓存、可视区按像素算，只画屏幕里的十几条。
        List<string> _cLine = new List<string>();   // 与 Chronicler.Entries 逐条对齐的行文本
        float _cWidth = -1f;
        object _cFirst;                             // 缓存首条（Entries 从头裁剪时用来判断失效）
        List<int> _visIdx = new List<int>();        // 当前卷的条目下标（新 → 旧）
        List<float> _visOff = new List<float>();    // 每条在内容坐标系里的顶部偏移
        List<float> _visH = new List<float>();      // 每条高度（含年份标题）
        float _visTotal;
        int _drawFrom = -1, _drawTo = -1;           // 本帧要画的区间：只在 Layout 事件里算
        int _visCount = -1, _visCentury = -2;
        bool _onlyThisLine = false, _visOnlyLine = false;
        int _visLineNo = -1;
        float _visWidth = -1f, _visBuiltAt = -999f;
        object _visFirst;
        List<int> _cents = new List<int>();
        int _centsCount = -1, _centsYear = int.MinValue;

        // 世界史：左目录（卷） + 右正文（条目）
        void DrawBook()
        {
            List<int> cents = Centuries();

            // 检索栏：「按名查」=匹配名字快照与正文。结果区固定 6 行（没有结果就画空按钮），
            // 这样 Layout 与 Repaint 的控件序列永远一致，不会触发 IMGUI 的 control 计数错误。
            GUILayout.BeginHorizontal(GUILayout.Height(RowH(8)));
            // 外语模式标签更长，宽度随语言给，避免挤掉输入框（英文下「查/Clear」曾把输入框挤没）
            float findW = I18n.Current == I18n.Lang.Zh ? 16f : _fs * 3.4f;
            float clearW = I18n.Current == I18n.Lang.Zh ? _fs * 2.4f : _fs * 4.2f;
            L.Label("查", GUILayout.Width(findW));
            string typed = GUILayout.TextField(_search, _field,
                               GUILayout.MinWidth(_fs * 8f), GUILayout.Height(RowH(6)));
            if (typed != _search)
            {
                _search = typed;
                _visCount = -1;           // 下次 Layout 重建正文索引；不清 _drawFrom（同帧一致性）
            }
            if (L.Button("清", _chip, GUILayout.Width(clearW), GUILayout.Height(RowH(6))))
            {
                _search = "";
                _visCount = -1;
            }
            string lineChipTxt = _onlyThisLine ? "本线" : "全部线";
            float lineChipW = Mathf.Max(_fs * 4.6f, TextW(_chip, I18n.T(lineChipTxt)) + 22f);
            if (L.Button(lineChipTxt, _onlyThisLine ? _subOn : _chip, GUILayout.Width(lineChipW), GUILayout.Height(RowH(6))))
                _pendLineChipFlip = true;   // 延后到 Update 改筛选；索引在下一个 Layout 事件重建
            float histDirW = Mathf.Max(_fs * 4.6f, TextW(_chip, I18n.T("历史目录")) + 12f);
            if (L.Button("历史目录", _chip, GUILayout.Width(histDirW), GUILayout.Height(RowH(6))))
                Chronicler.OpenHistoryFolder();
            GUILayout.EndHorizontal();

            RefreshSearchHits();
            // 固定 6 行、高度锁死，滚动条只是多余的竖条，藏掉
            _scrollSearch = GUILayout.BeginScrollView(_scrollSearch, false, false,
                GUIStyle.none, GUIStyle.none, GUIStyle.none, GUILayout.Height(RowH(1) * 6f));
            for (int r = 0; r < 6; r++)
            {
                string label = r < _searchHits.Count ? SearchHitLabel(_searchHits[r]) : "　";
                if (L.Button(label, _lineBtn, GUILayout.Height(RowH(1))))
                {
                    // 必须先判数量再取下标：Layout/Repaint 之间命中表可能被清空，
                    // 否则空结果行被点中会抛 ArgumentOutOfRangeException（踩过）。
                    if (r < _searchHits.Count)
                    {
                        int idx = _searchHits[r];
                        if (idx >= 0 && idx < Chronicler.Entries.Count)
                        {
                            _pendingJump = idx;
                            _search = "";
                            _century = -1;
                            _visCount = -1;
                            _scrollBody = Vector2.zero;
                        }
                    }
                }
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();

            float volW = CenturyColW(cents, 132f);
            GUILayout.BeginVertical(GUILayout.Width(volW));
            _scrollLeft = GUILayout.BeginScrollView(_scrollLeft, GUILayout.ExpandHeight(true));
            if (L.Button(_century < 0 ? "▸ 全 部" : "全 部",
                                 _century < 0 ? _navOn : _navOff,
                                 GUILayout.Height(RowH(10)), GUILayout.Width(volW - 18f)))
                SetCentury(-1);
            for (int i = 0; i < cents.Count; i++)
            {
                int b = cents[i];
                string label = "第 " + b.ToString("N0") + "–" + (b + 99).ToString("N0") + " 年";
                bool on = _century == b;
                if (L.Button((on ? "▸ " : "") + label, on ? _navOn : _navOff,
                                     GUILayout.Height(RowH(10)), GUILayout.Width(volW - 18f)))
                    SetCentury(b);
            }
            if (cents.Count == 0) L.Label("尚无卷", _meta);
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.BeginVertical();
            _scrollBody = GUILayout.BeginScrollView(_scrollBody, GUILayout.ExpandHeight(true));
            try { DrawBookBody(); }
            catch (Exception e) { L.Label("书页渲染异常：" + e.Message); }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        void SetCentury(int c)
        {
            if (_century == c) return;
            _century = c;
            _visCount = -1;            // 换卷 → 下次 Layout 重建可视索引
            // 注意：**不要**在这里清 _drawFrom —— 换卷的点击发生在非 Layout 事件里，
            // 若当场清空会逼 DrawBookBody 在本次事件重算区间，控件数与刚才的 Layout 不符，
            // 又会抛 "Getting control N's position…"。让它在下一个 Layout 自然重算即可。
            _scrollBody = Vector2.zero;
        }

        /// <summary>只画视口里的条目：先算好每条的偏移，二分定位起点，上下用 Space 占位，
        /// 内容总高仍然是全卷高度，滚动条行为不变。</summary>
        void DrawBookBody()
        {
            List<Chronicler.Entry> es = Chronicler.Entries;
            if (es.Count == 0) { L.Label("此卷尚无记载。"); return; }

            // IMGUI 硬性要求：同一帧的 Layout 与 Repaint，**控件序列必须完全一致**。
            // 虚拟列表「画哪几条」依赖滚动位置与缓存重建，若两次事件各算一遍，
            // 条数一旦不同就会抛
            //   ArgumentException: Getting control N's position in a group with only M controls
            // 并连带 "pushing more GUIClips than popping"。
            // 所以只在 Layout 事件里决策，其余事件照抄（_drawFrom/_drawTo）。
            Event ev = Event.current;
            if (ev == null || ev.type == EventType.Layout || _drawFrom < 0)
            {
                float w = Math.Max(220f, _rect.width - 175f);
                BuildBodyIndex(es, w);
                ComputeDrawRange();
            }
            if (_visIdx.Count == 0 || _drawFrom < 0) { L.Label("此卷尚无记载。"); return; }

            int start = _drawFrom, end = _drawTo;
            if (start > 0) GUILayout.Space(_visOff[start]);

            int lastYear = start > 0 ? es[_visIdx[start - 1]].year : int.MinValue;
            for (int i = start; i < end; i++)
            {
                Chronicler.Entry en = es[_visIdx[i]];
                if (en.year != lastYear)
                {
                    lastYear = en.year;
                    GUILayout.Space(6);
                    L.Label("第 " + en.year.ToString("N0") + " 年", _h1);
                }
                Chronicler.Entry hit = es[_visIdx[i]];
                if (L.Button(_cLine[_visIdx[i]], _lineBtn))
                {
                    if (Chronicler.CfgBool("jump_map"))
                    {
                        int jx, jy;
                        if (ResolveEntryPos(hit, out jx, out jy))
                        {
                            if (!GameBridge.JumpMap(jx, jy)) NoCoord();
                        }
                        else NoCoord();
                    }
                }
            }

            if (end < _visIdx.Count)
                GUILayout.Space(Math.Max(0f, _visTotal - _visOff[end]));
        }

        /// <summary>算「这一帧画哪几条」。只在 Layout 事件调用一次（见 DrawBookBody 的注释）。
        /// 上面多带一条、窗口很矮时至少一条，避免边界露出空白。</summary>
        void ComputeDrawRange()
        {
            _drawFrom = -1; _drawTo = -1;
            if (_visIdx.Count == 0) return;

            // 视口高度：标签栏 + 状态栏 + 边距之外都是正文
            float viewH = Math.Max(60f, _rect.height - 96f);
            float top = Math.Max(0f, _scrollBody.y);
            float bottom = top + viewH;

            // 二分找第一条「底边越过视口顶部」的记录
            int lo = 0, hi = _visIdx.Count - 1, start = _visIdx.Count;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (_visOff[mid] + _visH[mid] > top) { start = mid; hi = mid - 1; }
                else lo = mid + 1;
            }
            if (start >= _visIdx.Count) start = _visIdx.Count - 1;
            if (start > 0) start--;    // 多带一条，滚到边界时不会露出空白

            int end = start;
            for (; end < _visIdx.Count; end++)
            {
                if (end > start && _visOff[end] > bottom) break;
            }
            _drawFrom = start; _drawTo = end;
        }

        /// <summary>重建可视索引。失效判据：条目数/首条/卷/宽度变了；
        /// 重建有 0.4 秒节流 —— 建国潮时条目暴涨，宁可显示落后半秒也别每帧重建。</summary>
        void BuildBodyIndex(List<Chronicler.Entry> es, float w)
        {
            bool stale = _visCount != es.Count || _visCentury != _century ||
                         _visOnlyLine != _onlyThisLine || (_onlyThisLine && _visLineNo != Chronicler.CurrentLineIndex) ||
                         Math.Abs(_visWidth - w) >= 2f || !ReferenceEquals(_visFirst, es[0]);
            if (!stale) return;
            float now = Time.realtimeSinceStartup;
            if (_pendingJump < 0 && _visOnlyLine == _onlyThisLine && now - _visBuiltAt < 0.4f && _visIdx.Count > 0) return;
            _visBuiltAt = now;
            _visCount = es.Count; _visCentury = _century; _visWidth = w; _visFirst = es[0];
            _visOnlyLine = _onlyThisLine; _visLineNo = Chronicler.CurrentLineIndex;

            // 行文本缓存：与 Entries 逐条对齐，条目数或宽度变了才重建
            if (_cLine.Count != es.Count || Math.Abs(_cWidth - w) >= 2f || !ReferenceEquals(_cFirst, es[0]))
            {
                _cLine.Clear(); _cWidth = w; _cFirst = es[0];
                for (int i = 0; i < es.Count; i++) _cLine.Add(EntryLine(es[i]));
            }

            _visIdx.Clear(); _visOff.Clear(); _visH.Clear();
            float off = 0f;
            int lastYear = int.MinValue;
            // 新 → 旧：保持原来的显示顺序（最新的在最上面）
            for (int i = es.Count - 1; i >= 0; i--)
            {
                Chronicler.Entry en = es[i];
                if (_century >= 0 && (en.year < _century || en.year > _century + 99)) continue;
                if (_onlyThisLine && en.line != Chronicler.CurrentLineIndex) continue;
                float h = BodyLineHeight(_cLine[i], w);
                if (en.year != lastYear) { lastYear = en.year; h += 26f; }
                _visIdx.Add(i); _visOff.Add(off); _visH.Add(h);
                off += h;
            }
            _visTotal = off;

            // 点搜索结果后：正文索引重建时把视口滚到那条（只在 Layout 里做，控件序列稳定）
            if (_pendingJump >= 0)
            {
                for (int k = 0; k < _visIdx.Count; k++)
                {
                    if (_visIdx[k] != _pendingJump) continue;
                    _scrollBody.y = Mathf.Max(0f, _visOff[k] - 24f);
                    break;
                }
                _pendingJump = -1;
            }
        }

        /// <summary>估算一条正文的高度，只用于「该画哪几条」。**刻意低估**：
        /// 估少了顶多多画几条（滚出视口的部分本来就会被裁掉），估多了会在底部留空白。
        /// 所以 Label 不强制高度，文字永远不会被裁。</summary>
        static float BodyLineHeight(string s, float w)
        {
            if (string.IsNullOrEmpty(s)) return 20f;
            float per = Math.Max(8f, (w - 16f) / 12f);   // 每行能放几个全角字（故意放宽 = 少算行数）
            float len = 0f;
            for (int i = 0; i < s.Length; i++) len += s[i] < 128 ? 0.55f : 1f;
            int lines = (int)Math.Ceiling(len / per);
            if (lines < 1) lines = 1;
            if (lines > 12) lines = 12;
            return 15f * lines + 3f;
        }

        static string EntryLine(Chronicler.Entry en)
        {
            if (!en.hasDate) return I18n.T(Chronicler.CnizeIds(en.body));
            string m = "";
            string precision = Chronicler.CfgText("month_precision");
            if (en.month >= 1 && precision != "关")
            {
                if (precision == "四季")
                {
                    string[] seasons = { "首春", "新夏", "初秋", "早冬" };
                    m = seasons[(en.month - 1) / 3];
                }
                else
                {
                    string[] loc = GameBridge.MonthNames();
                    m = (loc != null && en.month - 1 < loc.Length && !string.IsNullOrEmpty(loc[en.month - 1]))
                        ? loc[en.month - 1]
                        : "第 " + en.month + " 月";
                }
                m += "。";
            }
            return I18n.T(Chronicler.CnizeIds(m + en.body));
        }

        /// <summary>卷目录（按百年）。缓存：条目数与末条年份不变就直接复用，
        /// 以前每帧都全表扫一遍 + List.Contains。</summary>
        List<int> Centuries()
        {
            List<Chronicler.Entry> es = Chronicler.Entries;
            int cnt = es.Count;
            int lastY = cnt > 0 ? es[cnt - 1].year : int.MinValue;
            if (cnt == _centsCount && lastY == _centsYear && (_cents.Count > 0 || cnt == 0)) return _cents;
            _centsCount = cnt; _centsYear = lastY;
            _cents.Clear();
            for (int i = 0; i < cnt; i++)
            {
                int b = es[i].year <= 0 ? 0 : (es[i].year / 100) * 100;
                if (!_cents.Contains(b)) _cents.Add(b);
            }
            _cents.Sort();
            return _cents;
        }

        // ---------- 检索 ----------
        void RefreshSearchHits()
        {
            List<Chronicler.Entry> es = Chronicler.Entries;
            if (_searchLast == _search && _searchCount == es.Count) return;
            _searchLast = _search; _searchCount = es.Count;
            _searchHits.Clear();
            if (string.IsNullOrEmpty(_search)) return;
            string q = _search.Trim();
            if (q.Length == 0) return;
            for (int i = es.Count - 1; i >= 0 && _searchHits.Count < 200; i--)
            {
                Chronicler.Entry e = es[i];
                if (e.text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    e.ename.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    e.eid.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    _searchHits.Add(i);
            }
        }

        /// <summary>条目自身坐标缺失时，按 eid 里的实体（优先王国/城市，其次其他实体）回退查活档案坐标。</summary>
        static bool ResolveEntryPos(Chronicler.Entry hit, out int jx, out int jy)
        {
            jx = -1; jy = -1;
            if (hit == null) return false;
            if (hit.x >= 0 && hit.y >= 0) { jx = hit.x; jy = hit.y; return true; }
            if (string.IsNullOrEmpty(hit.eid)) return false;
            string[] ps = hit.eid.Split('|');
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < ps.Length; i++)
                {
                    string p = ps[i];
                    bool mainEnt = p.StartsWith("K:", StringComparison.Ordinal) || p.StartsWith("C:", StringComparison.Ordinal);
                    if ((pass == 0) != mainEnt) continue;
                    Registry.Row r = Registry.Find(p);
                    if (r == null) continue;
                    int x = r.Num("x", -1), y = r.Num("y", -1);
                    if (x >= 0 && y >= 0) { jx = x; jy = y; return true; }
                }
            }
            return false;
        }

        static void NoCoord()
        {
            Chronicler.LastMessage = "此条无坐标，未跳地图。";
        }

        static string SearchHitLabel(int idx)
        {
            Chronicler.Entry e = Chronicler.Entries[idx];
            string s = I18n.T(Chronicler.CnizeIds(e.text));
            if (s.Length > 42) s = s.Substring(0, 42) + "…";
            return I18n.T("第 " + e.year.ToString("N0") + " 年 · ") + s;
        }

        // 神鉴：四类（王国/城市/群体/人物）+ 三态筛选 + 志
        // 条目来自活档案（Registry）：亡国灭城之后仍留在名册里，点开就是它这一世的记录。
        void DrawGaze()
        {
            List<Chronicler.Entry> es = Chronicler.Entries;
            string stamp = es.Count + "/" + (es.Count > 0 ? es[0].seq : 0);
            if (stamp != _bioStamp)
            {
                _bioStamp = stamp;
                _bioVer = Registry.Version;
                _bioBuildAt = Time.realtimeSinceStartup;
                if (!_bioRebuildReq) { _bioKeepSel = false; _bioRebuildReq = true; }
            }
            else if (_gaze == 3 && Registry.Version != _bioVer && Time.realtimeSinceStartup - _bioBuildAt > 3f)
            {
                // 实时：活档案有新采样（年龄/身份/语录/卒年…）时隔几秒重建一次人物志（放到 Update 中做，绝不在 OnGUI 内清空重建列表）
                _bioVer = Registry.Version;
                _bioBuildAt = Time.realtimeSinceStartup;
                if (!_bioRebuildReq) { _bioKeepSel = _bio >= 0; _bioRebuildReq = true; }
            }

            GUILayout.BeginHorizontal();

            // ---- 左：目录 ----
            // 目录栏宽按实际译文测量（俄文 Королевства/Религии 比中文长），避免按钮字被裁
            float navW = _fs * 9.6f;
            string[] navLbls = { "王 国", "城 市", "群 体", "人 物" };
            for (int i = 0; i < navLbls.Length; i++)
                navW = Mathf.Max(navW, TextW(_navOn, "▸ " + I18n.T(navLbls[i] + "　0000")) + 30f);
            for (int i = 0; i < GazeGroupNames.Length; i++)
                navW = Mathf.Max(navW, TextW(_subOff, "▸ " + I18n.T(GazeGroupNames[i] + "　0000")) + _fs * 1.1f + 30f);

            // 三个筛选片：按文字定宽，放不下就把目录栏撑宽（俄文长词曾压到隔壁「Пали」上）
            string[] chipLbls = _gaze == 3 ? new[] { "全部", "在世", "已亡" } : new[] { "全部", "存续", "已亡" };
            float[] chipW = new float[chipLbls.Length];
            float chipsNeed = 8f;
            for (int i = 0; i < chipLbls.Length; i++)
            {
                chipW[i] = Mathf.Max((navW - 8f) / 3f, TextW(_chip, I18n.T(chipLbls[i])) + 22f);
                chipsNeed += chipW[i];
            }
            if (chipsNeed > navW) navW = chipsNeed;
            navW = Mathf.Min(navW, _rect.width * 0.42f);   // 极端情况下别让目录栏挤掉正文区

            GUILayout.BeginVertical(GUILayout.Width(navW));

            GazeNav("王 国", Registry.CountOf(Registry.KindKingdom, -1), 0, navW);
            GazeNav("城 市", Registry.CountOf(Registry.KindCity, -1), 1, navW);

            // 群体：点一下展开四个子标签，**再点一下收起**（此前只能在王国/人物之间切换时才收起，
            // 作者反馈「展开后缩不回去」）。标记 ▾/▸ 表示当前是展开还是收起。
            {
                bool on = _gaze == 2;
                string mark = on ? (_gsubOpen ? " ▾" : " ▸") : "";
                if (L.Button((on ? "▸ " : "") + "群 体" + mark + "　" +
                                     Registry.CountOf(Registry.KindGroup, -1),
                                     on ? _navOn : _navOff, GUILayout.Height(RowH(11)),
                                     GUILayout.Width(navW - 2f)))
                {
                    if (_gaze == 2) _gsubOpen = !_gsubOpen;
                    else { _gaze = 2; _gsubOpen = true; _sel = ""; _scrollBody = Vector2.zero; }
                }
            }

            // 子标签缩进画在「群体」正下方。此前放在「人物」之后，看着像人物的下级。
            if (_gaze == 2 && _gsubOpen)
            {
                for (int i = 0; i < GazeGroupNames.Length; i++)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(_fs * 1.1f);
                    int n = Registry.CountOfSub(GazeGroupKinds[i]);
                    string lbl = (_gsub == i ? "▸ " : "") + GazeGroupNames[i] + "　" + n;
                    if (L.Button(lbl, _gsub == i ? _subOn : _subOff, GUILayout.Height(RowH(6)),
                                         GUILayout.Width(navW - _fs * 1.1f - 2f)))
                    { _gsub = i; _sel = ""; _scrollBody = Vector2.zero; }
                    GUILayout.EndHorizontal();
                }
            }

            GazeNav("人 物", Chronicler.Bios.Count, 3, navW);
            // 谋 战 已于 2026-12-22 升为顶层页签（DrawWuPage），神鉴只留四类实体

            GUILayout.Space(8);
            // 三个状态并排，比一个「循环切换」的按钮直观（人物页：在世 / 已亡）
            GUILayout.BeginHorizontal();
            GazeChip("全部", -1, chipW[0]);
            GUILayout.Space(4f);
            GazeChip(chipLbls[1], 0, chipW[1]);
            GUILayout.Space(4f);
            GazeChip("已亡", 1, chipW[2]);
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            L.Label("第 " + Chronicler.LineTag + " 线　" + Chronicler.Recorded + " 条", _meta);

            GUILayout.EndVertical();

            // 诊断渲染自测：首次进神鉴时自动打开第一条，省得用手点（合成鼠标在本机被拦）
            if (_diagTab && !_diagSel && !_diagList && _gaze == 3 && Chronicler.Bios.Count > 0)
            { _pendBioToggle = 0; _diagSel = true; }

            if (_diagTab && !_diagSel && !_diagList && _gaze != 3)
            {
                string k0 = _gaze == 0 ? Registry.KindKingdom
                          : _gaze == 1 ? Registry.KindCity : Registry.KindGroup;
                string s0 = _gaze == 2 ? GazeGroupKinds[_gsub] : "";
                List<Registry.Row> r0 = Registry.Rows(k0, s0, _filter);
                if (r0.Count > 0) { _sel = r0[0].id; _diagSel = true; }
            }

            GUILayout.Space(6);
            // 内宽留 28px 余量（窗口左右边距 ~11px/边）：定宽不得超过真实内宽，否则 GUILayout.Window 会把窗口越撑越大
            float gazeRightW = Mathf.Max(240f, Mathf.Max(300f, _rect.width - 28f) - navW - 6f);
            GUILayout.BeginVertical(GUILayout.Width(gazeRightW));

            {
                // 纵向滚动条常显：滚动条出现/消失不再改变可用宽度，折行标签在 Layout 与 Repaint 高度一致（否则会叠字）
                _scrollBody = GUILayout.BeginScrollView(_scrollBody, false, true,
                    GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));

                if (_gaze == 3) DrawBios();
                else if (!string.IsNullOrEmpty(_sel)) DrawChronicle(_sel);
                else DrawGazeList();

                GUILayout.EndScrollView();
            }
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        void GazeNav(string label, int n, int idx, float w)
        {
            bool on = _gaze == idx;
            if (L.Button((on ? "▸ " : "") + label + "　" + n,
                                 on ? _navOn : _navOff, GUILayout.Height(RowH(11)),
                                 GUILayout.Width(w - 2f)))
            {
                _gaze = idx; _sel = ""; _scrollBody = Vector2.zero;
                if (idx == 3) _bio = -1;
            }
        }

        void GazeChip(string label, int val, float w)
        {
            bool on = _filter == val;
            if (L.Button(label, on ? _subOn : _chip,
                                 GUILayout.Height(RowH(7)), GUILayout.Width(w)))
            {
                _filter = val; _sel = ""; _scrollBody = Vector2.zero;
            }
        }

        // 分节：细分隔线 + 标题（志页与列传共用）
        void GazeSection(string title)
        {
            GUILayout.Space(9);
            L.Label("", _sep, GUILayout.Height(1));
            GUILayout.Space(2);
            L.Label(title, _h1);
            GUILayout.Space(1);
        }

        // 属性两列：左标签定宽、右值折行。之前全挤在一行里，长名字会把后半截推出窗口。
        void GazeKV(string k, string v)
        {
            GUILayout.BeginHorizontal();
            L.Label(k, _kvKey, GUILayout.Width(KvKeyW()));
            L.Label(v, _kvVal);
            GUILayout.EndHorizontal();
        }

        void GazeKVRaw(string k, string v)
        {
            GUILayout.BeginHorizontal();
            L.Label(k, _kvKey, GUILayout.Width(KvKeyW()));
            L.RawLabel(v, _kvVal);
            GUILayout.EndHorizontal();
        }

        void GazeSectionRaw(string title)
        {
            GUILayout.Space(9);
            L.Label("", _sep, GUILayout.Height(1));
            GUILayout.Space(2);
            L.RawLabel(title, _h1);
            GUILayout.Space(1);
        }

        // 属性名左列按全部可能用到的名字实测最宽者（外文名更长；固定 4.8 字宽会把英文/俄文属性名裁掉）
        static readonly string[] KvKeyNames = {
            "都邑", "今王", "末王", "辖城", "人口", "历代王", "王室氏族", "国教", "文化", "语言", "格言",
            "所属", "归属变迁", "类别", "众", "内容", "地望", "身份", "登记缘由", "见于史", "在位", "击杀", "结局",
            "描述", "立国", "立城", "始立", "始祖物种", "主要物种", "物种", "性格", "名望", "联盟",
            "忠诚", "储粮", "民力", "创立者", "创始之地", "创始之国", "创始氏族", "典籍", "言者",
            "年龄", "性别", "族类", "籍贯", "城邑", "氏族", "信仰", "职业", "特质", "欢乐", "语录", "生平", "小传",
            "名望", "心境", "寿命", "子女", "财富", "栏目", "将", "属城", "成员", "盟约", "历任将", "疆域", "次数"
        };
        float KvKeyW()
        {
            float w = _fs * 4.8f;
            for (int i = 0; i < KvKeyNames.Length; i++)
                w = Mathf.Max(w, TextW(_kvKey, I18n.T(KvKeyNames[i])) + 10f);
            return Mathf.Min(w, _fs * 14f);
        }

        void DrawGazeList()
        {
            string kind = _gaze == 0 ? Registry.KindKingdom
                        : _gaze == 1 ? Registry.KindCity : Registry.KindGroup;
            string sub = _gaze == 2 ? GazeGroupKinds[_gsub] : "";
            List<Registry.Row> rows = Registry.Rows(kind, sub, _filter);
            // 群体子标签收起时，标题行得说清现在看的是哪一类
            if (_gaze == 2 && !_gsubOpen)
                L.Label("当前：" + GroupLabel(sub) + "（点「群 体」可展开分类）", _meta);
            // 老世界（有 events.jsonl、没有 registry.tsv）不能因为改版就「名录清空」：
            // 退回旧的亡国名录，至少名字与起止年还在。
            if (rows.Count == 0 && kind == Registry.KindKingdom && _filter != 0 &&
                Chronicler.DeadNames.Count > 0)
            {
                L.Label("（旧档：早于活档案，只存亡国名录）", _meta);
                for (int i = 0; i < Chronicler.DeadNames.Count; i++)
                    L.Label("· " + Chronicler.DeadNames[i], _meta);
                return;
            }
            if (rows.Count == 0)
            {
                // 群体页按 §10.4 门槛收人：没当过国教/氏族、没被神改过、也没消散的小群体不入册。
                // 空页时把这条说明白，免得看着像坏了。
                int all = kind == Registry.KindGroup ? Registry.CountAll(Registry.KindGroup) : 0;
                if (all > 0)
                L.Label("此档未收录小群体（共 " + all +
                        " 个；只收曾为国教/氏族、被神改过或已消散的）。", _meta);
                else
                    L.Label(_filter == 0 ? "此世尚无存续的条目。"
                                  : _filter == 1 ? "尚无故去的条目。"
                                  : "此世尚无记录。", _meta);
                return;
            }
            // 列表文本按 (类|子类|筛选|档案版本) 缓存：条目上千时每帧拼几百条字符串没有必要
            string lk = kind + "|" + sub + "|" + _filter + "|" + Registry.Version + "|" + rows.Count;
            if (lk != _listKey)
            {
                _listKey = lk;
                _listText.Clear();
                _listAlive.Clear();
                for (int i = 0; i < rows.Count; i++)
                {
                    Registry.Row rr = rows[i];
                    string nm = string.IsNullOrEmpty(rr.name) ? "(无名)" : rr.name;
                    string tl = Registry.StateText(rr);
                    if (rr.kind == Registry.KindKingdom)
                    {
                        tl += "　城 " + rr.Num("cities", 0);
                        int p = rr.Num("pop", 0);
                        if (p > 0) tl += "　民 " + p.ToString("N0");
                        string k = rr.Get("king");
                        if (!string.IsNullOrEmpty(k)) tl += "　王 " + k;
                    }
                    else if (rr.kind == Registry.KindCity)
                    {
                        string owner = rr.Get("owner");
                        if (!string.IsNullOrEmpty(owner)) tl += "　属 " + owner;
                        int p = rr.Num("pop", 0);
                        if (p > 0) tl += "　民 " + p.ToString("N0");
                    }
                    else
                    {
                        if (rr.sub == "alliance")
                        {
                            string mem = rr.Get("mem");
                            if (!string.IsNullOrEmpty(mem)) tl += "　盟 " + mem;
                        }
                        else if (rr.sub == "army")
                        {
                            string cap = rr.Get("captain");
                            if (!string.IsNullOrEmpty(cap)) tl += "　将 " + cap;
                            string ok2 = rr.Get("kingdom");
                            if (!string.IsNullOrEmpty(ok2)) tl += "　属 " + ok2;
                        }
                        else
                        {
                            int m2 = rr.Num("members", 0);
                            if (m2 > 0) tl += "　众 " + m2.ToString("N0");
                            string ok = rr.Get("kingdom");
                            if (!string.IsNullOrEmpty(ok)) tl += "　属 " + ok;
                        }
                    }
                    _listText.Add(nm + "　　" + tl);
                    _listAlive.Add(rr.state == Registry.StateAlive);
                }
            }

            for (int i = 0; i < rows.Count && i < _listText.Count; i++)
            {
                if (L.Button(_listText[i], _listAlive[i] ? _card : _cardDim))
                {
                    _sel = rows[i].id; _scrollBody = Vector2.zero;
                }
            }
        }

        void DrawChronicle(string id)
        {
            Registry.Row r = Registry.Find(id);
            if (r == null) { _sel = ""; return; }

            // 标题行：返回 + 执笔蟹 + 《志》 + 状态
            GUILayout.BeginHorizontal();
            if (L.Button("← 目录", _chip, GUILayout.Height(RowH(8)),
                                 GUILayout.Width(Mathf.Max(_fs * 4.4f, TextW(_chip, I18n.T("← 目录")) + 22f))))
            { _sel = ""; _scrollBody = Vector2.zero; return; }
            GUILayout.Space(4);
            if (_crabSmall != null)
            {
                float s = RowH(22);
                Rect ir = GUILayoutUtility.GetRect(s, s, GUILayout.Width(s), GUILayout.Height(s));
                GUI.DrawTexture(ir, _crabSmall, ScaleMode.ScaleToFit, true);
                GUILayout.Space(6);
            }
            L.Label("《" + (string.IsNullOrEmpty(r.name) ? "(无名)" : r.name) + "志》", _title, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            string kindName = r.kind == Registry.KindKingdom ? "王国"
                            : r.kind == Registry.KindCity ? "城市" : GroupLabel(r.sub);
            string head = kindName + " · " + Registry.StateText(r);
            if (r.first >= 0) head += " · 第 " + r.first.ToString("N0") + " 年起";
            if (r.death >= 0) head += "，至第 " + r.death.ToString("N0") + " 年";
            head += " · 历 " + Registry.Span(r).ToString("N0") + " 年";
            L.Label(head, _meta);
            if (r.alias.Count > 0) L.Label("旧名：" + string.Join("、", r.alias.ToArray()), _meta);

            // 「纪略」提要（2026-12-21）：群体六类（氏族/宗教/文化/语言/军队/联盟）与王国「国史」同一个路子——
            // 只写活档案里真有的：始立与创者 / 教义·习俗·文法·血脉 / 盛衰峰值与年份 / 奉行之国 / 历任将 / 盟约列国。
            if (r.kind == Registry.KindGroup)
            {
                GazeSection("纪略");
                List<string> gdig = GroupDigest(r);
                if (gdig.Count == 0) L.Label("（档中未记其事）", _meta);
                for (int i = 0; i < gdig.Count; i++) L.RawLabel(gdig[i], _meta);
            }

            // 「国史」提要（2026-12-21）：照王国史大纲拣可考者成句——族属与立国 / 国祚 / 极盛 / 政俗文教 / 邦交。
            // 大纲里不可考的（继承法、官制、律法、阶层、物价、传说、史料考辨）不编。
            if (r.kind == Registry.KindKingdom)
            {
                GazeSection("国史");
                List<string> dig = KingdomDigest(r);
                for (int i = 0; i < dig.Count; i++) L.RawLabel(dig[i], _meta);
            }

            GazeSection("属性");
            if (r.kind == Registry.KindKingdom)
            {
                // 都邑/历王/格言：以前没读（王国数据在 `data` 里，包装对象上取不到），
                // 只显示末王与两个「峰值」——而峰值其实读的是当前值，标签是假的。
                GazeKV("都邑", Or(r.Get("capital"), "—"));
                GazeKV(r.state == Registry.StateAlive ? "今王" : "末王", Or(r.Get("king"), "—"));
                GazeKV("辖城", NowPeak(r, "cities"));
                GazeKV("人口", NowPeak(r, "pop"));
                int zones = r.Num("zones", -1);
                if (zones > 0) GazeKV("疆域", (zones * 64L).ToString("N0") + " 格（" + zones + " 区）");
                int kings = r.Num("kings", -1);
                if (kings > 0) GazeKV("历代王", kings.ToString("N0") + " 任");
                GazeKV("王室氏族", Or(r.Get("clan"), "—"));
                GazeKV("国教", Or(r.Get("religion"), "—"));
                GazeKV("文化", Or(r.Get("culture"), "—"));
                GazeKV("语言", Or(r.Get("language"), "—"));
                string motto = r.Get("motto");
                if (!string.IsNullOrEmpty(motto)) GazeKV("格言", motto);
                string desc = r.Get("desc");
                if (!string.IsNullOrEmpty(desc)) GazeKV("描述", desc);
                string fd = r.Get("fd"), age = r.Get("age");
                if (fd.Length > 0 || age.Length > 0)
                    GazeKV("立国", (fd.Length > 0 ? fd : "—") + (age.Length > 0 ? "（国龄 " + age + " 年）" : ""));
                string orig = r.Get("orig"), sp = r.Get("sp");
                if (orig.Length > 0) GazeKV("始祖物种", orig);
                else if (sp.Length > 0) GazeKV("物种", sp);
                if (orig.Length > 0 && sp.Length > 0 && sp != orig) GazeKV("主要物种", sp);
                string tr = r.Get("traits");
                if (tr.Length > 0) GazeKVRaw("性格", tr);
                string ren = r.Get("ren");
                if (ren.Length > 0) GazeKV("名望", ren);
                string al = r.Get("alliance");
                if (al.Length > 0) GazeKV("联盟", al);
            }
            else if (r.kind == Registry.KindCity)
            {
                GazeKV("所属", Or(r.Get("owner"), "—"));
                GazeKV("人口", NowPeak(r, "pop"));
                GazeKV("国教", Or(r.Get("religion"), "—"));
                GazeKV("文化", Or(r.Get("culture"), "—"));
                GazeKV("语言", Or(r.Get("language"), "—"));
                string desc = r.Get("desc");
                if (!string.IsNullOrEmpty(desc)) GazeKV("描述", desc);
                string fd = r.Get("fd"), age = r.Get("age");
                if (fd.Length > 0 || age.Length > 0)
                    GazeKV("立城", (fd.Length > 0 ? fd : "—") + (age.Length > 0 ? "（城龄 " + age + " 年）" : ""));
                string sp = r.Get("sp");
                if (sp.Length > 0) GazeKV("物种", sp);
                string tr = r.Get("traits");
                if (tr.Length > 0) GazeKVRaw("性格", tr);
                string loy = r.Get("loy");
                if (loy.Length > 0) GazeKV("忠诚", loy);
                string food = r.Get("food");
                if (food.Length > 0) GazeKV("储粮", food);
                string maxpop = r.Get("maxpop");
                if (maxpop.Length > 0) GazeKV("民力", maxpop);
                string ren = r.Get("ren");
                if (ren.Length > 0) GazeKV("名望", ren);
                string owners = r.Get("owners");
                if (!string.IsNullOrEmpty(owners)) GazeKV("归属变迁", owners);
            }
            else
            {
                GazeKV("类别", GroupLabel(r.sub));
                if (r.sub == "army")
                {
                    string cap = r.Get("captain");
                    if (!string.IsNullOrEmpty(cap)) GazeKV("将", cap);
                    string ac = r.Get("ccity");
                    if (!string.IsNullOrEmpty(ac)) GazeKV("属城", ac);
                    string ak = r.Get("kingdom");
                    if (!string.IsNullOrEmpty(ak)) GazeKV("所属", ak);
                    string caps = r.Get("caps");
                    if (!string.IsNullOrEmpty(caps)) GazeKV("历任将", caps);
                }
                else if (r.sub == "alliance")
                {
                    string mem = r.Get("mem");
                    if (!string.IsNullOrEmpty(mem)) GazeKV("成员", mem);
                    string motto0 = r.Get("motto");
                    if (!string.IsNullOrEmpty(motto0)) GazeKV("盟约", motto0);
                }
                else
                {
                    GazeKV("众", NowPeak(r, "members"));
                }
                if (r.sub != "army")
                {
                    string ok = r.Get("kingdom");
                    if (!string.IsNullOrEmpty(ok)) GazeKV("所属", ok);
                }
                string desc = r.Get("desc");
                if (!string.IsNullOrEmpty(desc)) GazeKV("描述", desc);
                string motto = r.Get("motto");
                if (!string.IsNullOrEmpty(motto) && r.sub != "alliance") GazeKV("格言", motto);
                string creator = r.Get("creator"), ccity = r.Get("ccity");
                string ckingdom = r.Get("ckingdom"), cclan = r.Get("cclan");
                if (creator.Length > 0) GazeKV("创立者", creator);
                if (ccity.Length > 0) GazeKV("创始之地", ccity);
                if (ckingdom.Length > 0) GazeKV("创始之国", ckingdom);
                if (cclan.Length > 0) GazeKV("创始氏族", cclan);
                string fd = r.Get("fd"), age = r.Get("age");
                if (fd.Length > 0 || age.Length > 0)
                    GazeKV("始立", (fd.Length > 0 ? fd : "—") + (age.Length > 0 ? "（历 " + age + " 年）" : ""));
                string sp = r.Get("sp");
                if (sp.Length > 0) GazeKV("物种", sp);
                string ren = r.Get("ren");
                if (ren.Length > 0) GazeKV("名望", ren);
                string books = r.Get("books");
                if (books.Length > 0) GazeKV("典籍", books + " 部");
                string speakers = r.Get("speakers");
                if (speakers.Length > 0 && speakers != "0") GazeKV("言者", speakers);
                string tr = r.Get("traits");
                if (!string.IsNullOrEmpty(tr)) GazeKV("内容", tr);
            }
            int px = r.Num("x", -1), py = r.Num("y", -1);
            if (px >= 0 && py >= 0) GazeKV("地望", "(" + px + "," + py + ")");

            // 群体志的分节（2026-12-21）：军队列「历任将」；宗教/文化/语言/氏族列「奉行之国」（由王国快照反查）。
            if (r.kind == Registry.KindGroup)
            {
                if (r.sub == "army")
                {
                    List<string> capLines = ArmyCaptainLines(r);
                    if (capLines.Count > 0)
                    {
                        GazeSection("历任将（" + capLines.Count + " 任）");
                        for (int i = 0; i < capLines.Count; i++) L.Label("　" + capLines[i], _meta);
                    }
                }
                else if (r.sub == "religion" || r.sub == "culture" || r.sub == "language" || r.sub == "clan")
                {
                    List<Registry.Row> patrons = GroupPatrons(r);
                    if (patrons.Count > 0)
                    {
                        GazeSection(PatronTitle(r.sub) + "（" + patrons.Count + "）");
                        for (int i = 0; i < patrons.Count; i++)
                        {
                            Registry.Row k = patrons[i];
                            string sep = I18n.Tr("　", "  ", "  ");
                            string s = "· " + Or(k.name, I18n.Tr("(无名)", "(nameless)", "(безымянный)")) + sep + I18n.T(Registry.StateText(k));
                            string kk = k.Get("king");
                            if (k.state == Registry.StateAlive && kk.Length > 0) s += sep + I18n.Tr("今王 ", "King: ", "Король: ") + kk;
                            L.RawLabel(s, _meta);
                        }
                    }
                }
            }

            if (r.kind == Registry.KindKingdom)
            {
                GazeSection("王位世系");
                string kid = r.id.Substring(2);
                List<string> line = Chronicler.KingLine(kid);
                if (line.Count == 0)
                    L.Label("（无世系记录：此国在位者未曾更换，或史条早于本档）", _meta);
                else
                    for (int i = 0; i < line.Count; i++)
                        L.RawLabel((I18n.Current == I18n.Lang.Zh ? "　" : "  ") + line[i], _meta);

                // 城邑（2026-12-21）：按 city 档案里记的属国 id 列；旧档没 kid 就按归属名认。
                List<Registry.Row> cities = KingdomCities(r);
                GazeSection("城邑（" + cities.Count + "）");
                if (cities.Count == 0)
                    L.Label("（档中未记城邑）", _meta);
                else
                    for (int i = 0; i < cities.Count && i < 60; i++)
                    {
                        Registry.Row c = cities[i];
                        string s = "· " + Or(c.name, "(无名)");
                        int fy = FdYear(c.Get("fd"));
                        if (fy >= 0) s += "　第 " + fy.ToString("N0") + " 年立";
                        int cp = c.PeakNum("pop", -1);
                        if (cp > 0) s += "　民 " + cp.ToString("N0");
                        s += "　" + Registry.StateText(c);
                        L.Label(s, _meta);
                    }
                if (cities.Count > 60) L.Label("……另有 " + (cities.Count - 60) + " 座。", _meta);

                // 邦交与战事（2026-12-21）：战争条 eid 本轮才修真，老档按名字快照认领，见 Chronicler.WarEntriesOf。
                List<Chronicler.Entry> wars = Chronicler.WarEntriesOf(r);
                List<string> wlines = new List<string>();
                HashSet<string> wseen = new HashSet<string>();
                for (int i = 0; i < wars.Count; i++)
                {
                    Chronicler.Entry e = wars[i];
                    string opp = Chronicler.OpponentOf(e, r);
                    string l;
                    if (opp.Length == 0) l = I18n.Current == I18n.Lang.Zh ? e.text : I18n.T(Chronicler.CnizeIds(e.text));
                    else l = I18n.Tr(
                        "第 " + e.year.ToString("N0") + " 年　与 " + opp + (e.id == "war_start" ? " 开战" : " 罢兵言和"),
                        "Year " + e.year.ToString("N0") + "  · vs " + opp + (e.id == "war_start" ? " (war declared)" : " (peace)"),
                        "Год " + e.year.ToString("N0") + "  · с " + opp + (e.id == "war_start" ? " (война)" : " (мир)"));
                    if (!wseen.Add(e.year + "|" + e.id + "|" + opp)) continue;
                    wlines.Add(l);
                }
                GazeSection("邦交与战事（" + wlines.Count + "）");
                if (wlines.Count == 0)
                    L.Label("（史册未载战事）", _meta);
                else
                {
                    for (int i = 0; i < wlines.Count && i < 40; i++) L.RawLabel(I18n.Tr("　", "  ", "  ") + wlines[i], _meta);
                    if (wlines.Count > 40) L.Label("……另有 " + (wlines.Count - 40) + " 条，见世界史。", _meta);
                }
            }

            // 王国用「王国编年」：eid 认领的条目 + 名字认领的战事（否则老档战事永不列）。
            List<Chronicler.Entry> chron = r.kind == Registry.KindKingdom
                ? Chronicler.KingdomEntriesOf(r)
                : r.kind == Registry.KindGroup ? Chronicler.GroupEntriesOf(r)
                : Chronicler.EntriesOf(r.id);
            GazeSection("编年（" + chron.Count + " 条）");
            if (chron.Count == 0)
                L.Label("（无条目：相关事迹只见于正文）", _meta);
            int show = Math.Min(chron.Count, 80);
            for (int i = 0; i < show; i++)
            {
                Chronicler.Entry e = chron[i];
                // 正文自带的「第 N 年，X月。」已经点了年份，别再在外面套一层「第 N 年　」（旧显示会出现
                // 「第 1 年　第 1 年，首春月。…」这种重复）。
                string t = e.text ?? "";
                if (e.year >= 0 && !t.StartsWith("第 ", StringComparison.Ordinal))
                    t = "第 " + e.year.ToString("N0") + " 年　" + t;
                L.Label(Chronicler.CnizeIds(t), _meta);
            }
            if (chron.Count > show) L.Label("……另有 " + (chron.Count - show) + " 条，见世界史。", _meta);

            // 亡国之后的一小段（设计定稿 §10.4「志」的收尾）：亡年、享国、历王、末王。
            // 数据全部来自活档案最后一帧——亡国那轮对象已经不在列表里，现场读不到。
            if (r.kind == Registry.KindKingdom && r.state == Registry.StateGone && r.death >= 0)
            {
                GUILayout.Space(8);
                L.Label("", _sep, GUILayout.Height(1));
                string tail = "此国亡于第 " + r.death.ToString("N0") + " 年，享国 " +
                              Registry.Span(r).ToString("N0") + " 年";
                int kc = r.Num("kings", -1);
                if (kc > 0) tail += "，历 " + kc.ToString("N0") + " 王";
                string lk = r.Get("king");
                if (!string.IsNullOrEmpty(lk)) tail += "，末王 " + lk;
                tail += "。";
                L.Label(tail, _meta);
            }
        }

        // ---------- 谋 战（2026-12-21 加；2026-12-22 升为顶层页签） ----------
        // 把世界史里散落的「计划与阴谋」（plot_start / plot_end）与「战争」（war_start / war_end）
        // 配成一件件完整的事，可翻可点。数据全部取自编年条目本身（见 Chronicler.PlotRecs / WarRecs），不另立档案。
        static string WuYm(int y, int m)
        {
            if (y < 0) return "";
            string s = "第 " + y.ToString("N0") + " 年";
            if (m >= 1)
            {
                string[] loc = GameBridge.MonthNames();
                if (loc != null && m - 1 < loc.Length && !string.IsNullOrEmpty(loc[m - 1])) s += " " + loc[m - 1];
                else s += " " + m + " 月";
            }
            return s;
        }
        static string WuPlotState(Chronicler.PlotRec r)
        {
            return r.state == 1 ? "事成" : r.state == 2 ? "事败" : "未竟";
        }
        static string WuPlotTitle(Chronicler.PlotRec r)
        {
            string s = Or(r.who, "(无名)") + "　「" + Or(r.pname, "未载名目") + "」";
            if (!string.IsNullOrEmpty(r.target)) s += " → " + r.target;
            return s;
        }
        /// <summary>并作一段的阴谋（凡 N 次）：成/败/未竟明细（2026-12-22）。
        /// detail=false 时只有「清一色同结局」（如全败）就不重复列明细——结局栏已写过「事败」，再写（败 2）啰嗦；
        /// 混合结局（成 1 · 败 6）才列出来。</summary>
        static string WuPlotTally(Chronicler.PlotRec r, bool detail)
        {
            if (r.times <= 1) return "";
            string s = "凡 " + r.times.ToString("N0") + " 次";
            int kinds = (r.ok > 0 ? 1 : 0) + (r.fail > 0 ? 1 : 0) + (r.open > 0 ? 1 : 0);
            if (!detail && kinds <= 1) return s;
            s += "（";
            bool first = true;
            if (r.ok > 0) { s += "成 " + r.ok.ToString("N0"); first = false; }
            if (r.fail > 0) { s += (first ? "" : " · ") + "败 " + r.fail.ToString("N0"); first = false; }
            if (r.open > 0) { s += (first ? "" : " · ") + "未竟 " + r.open.ToString("N0"); }
            return s + "）";
        }
        static string WuPlotSpan(Chronicler.PlotRec r)
        {
            string st = WuYm(r.sy, r.sm), en = WuYm(r.ey, r.em);
            string state = WuPlotState(r);
            string main;
            if (st.Length == 0) main = (en.Length > 0 ? en : "?") + "　" + state + "（起意失载）";
            else if (en.Length == 0) main = st + " — …　" + state;
            else main = st + " — " + en + "　" + state;
            string extra = WuPlotTally(r, false);
            if (extra.Length > 0) main += "　" + extra;
            return main;
        }
        static string WuWarTitle(Chronicler.WarRec r)
        {
            string a = Or(r.a, "?"), b = r.b ?? "";
            bool zh = I18n.Current == I18n.Lang.Zh;
            if (b == "世间") return a + (zh ? " 向世间宣战" : " " + I18n.T("向世间宣战"));
            if (b.Length == 0) return a;
            return a + (zh ? " 与 " : (I18n.Current == I18n.Lang.Ru ? " против " : " vs ")) + b;
        }
        static string WuWarSpan(Chronicler.WarRec r)
        {
            string st = WuYm(r.sy, r.sm), en = WuYm(r.ey, r.em);
            if (st.Length == 0) return (en.Length > 0 ? en : "?") + "　和议（开战失载）";
            if (!r.ended) return st + " — …　未和";
            return st + " — " + en + "　和议";
        }
        static string WuYears(int a, int b)
        {
            if (a < 0 || b < 0) return "—";
            int n = b - a;
            if (n <= 0) return "不足一年";
            return n.ToString("N0") + " 年";
        }

        // 记录里 eid 的实体段（K:/C:/R:/Cu:/L:/Cl:/Am:/Al:）→ 活档案里对得上的行（去重）
        static void WuEidRows(List<Chronicler.Entry> evs, List<Registry.Row> outRows)
        {
            for (int i = 0; i < evs.Count; i++)
            {
                string[] ps = (evs[i].eid ?? "").Split('|');
                for (int k = 0; k < ps.Length; k++)
                {
                    string p = ps[k].Trim();
                    if (p.Length < 3 || p[1] != ':' || p[0] == 'A') continue;   // A: 是阴谋实例号，不是档案
                    Registry.Row rr = Registry.Find(p);
                    if (rr != null && !outRows.Contains(rr)) outRows.Add(rr);
                }
            }
        }
        static Registry.Row WuFindKingdom(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "世间") return null;
            List<Registry.Row> ks = Registry.Rows(Registry.KindKingdom, "", -1);
            for (int i = 0; i < ks.Count; i++)
            {
                if (ks[i].name == name) return ks[i];
                for (int k = 0; k < ks[i].alias.Count; k++) if (ks[i].alias[k] == name) return ks[i];
            }
            return null;
        }
        bool WuRelButtons(List<Registry.Row> rel)
        {
            for (int i = 0; i < rel.Count; i++)
            {
                Registry.Row rr = rel[i];
                string kd = rr.kind == Registry.KindKingdom ? "王国"
                          : rr.kind == Registry.KindCity ? "城市" : GroupLabel(rr.sub);
                string lbl = "▸ " + Or(rr.name, "(无名)") + " · " + I18n.T(kd);
                if (L.Button(lbl, _card))
                {
                    _filter = -1;
                    if (rr.kind == Registry.KindKingdom) _gaze = 0;
                    else if (rr.kind == Registry.KindCity) _gaze = 1;
                    else
                    {
                        _gaze = 2; _gsubOpen = true;
                        for (int k = 0; k < GazeGroupKinds.Length; k++) if (GazeGroupKinds[k] == rr.sub) { _gsub = k; break; }
                    }
                    _sel = rr.id; _wuSel = ""; _scrollBody = Vector2.zero;
                    return true;
                }
            }
            return false;
        }
        void WuEntryLines(List<Chronicler.Entry> evs)
        {
            List<Chronicler.Entry> se = new List<Chronicler.Entry>(evs);
            se.Sort(Chronicler.EntryCmpSeq);
            for (int i = 0; i < se.Count && i < 60; i++)
            {
                Chronicler.Entry e = se[i];
                string t = e.text ?? "";
                if (e.year >= 0 && !t.StartsWith("第 ", StringComparison.Ordinal))
                    t = "第 " + e.year.ToString("N0") + " 年　" + t;
                L.Label(Chronicler.CnizeIds(t), _meta);
            }
            if (evs.Count > 60) L.Label("……另有 " + (evs.Count - 60) + " 条，见世界史。", _meta);
        }

        // ---------- 「谋 战」顶层页签（2026-12-22 从神鉴栏目升格） ----------
        // 原来挂在神鉴第 5 个栏目里，但它不是实体名册而是「专题账」（计划与阴谋 / 战争），
        // 自带两页签 + 百年栏 + chips 一套独立导航，与神鉴「目录→志」的范式不同，故提为顶层页签。
        void DrawWuPage()
        {
            float w = Mathf.Max(300f, _rect.width - 28f);
            GUILayout.BeginVertical(GUILayout.Width(w));
            DrawWuZhan(w);
            GUILayout.EndVertical();
        }

        // ---- 谋战分类（2026-12-22 加）----
        // 平铺 160+ 条太长：阴谋按「名目」归成 权谋 / 法术 / 文事 / 其他 四大类，另按结局可再筛一遍；
        // 战争按「状态」（已和 / 未和 / 失载）与「对象」（两国之战 / 世间之战）筛。数字随另一维联动（分面计数）。
        static readonly string[] WuPlotCatLbls = { "全部", "权谋", "法术", "文事", "其他" };
        static readonly string[] WuPlotEndLbls = { "全部", "事成", "事败", "未竟" };
        static readonly string[] WuWarStLbls = { "全部", "已和", "未和", "失载" };
        static readonly string[] WuWarKindLbls = { "全部", "两国之战", "世间之战" };

        /// <summary>阴谋名目归大类：1 权谋（叛乱 / 战争 / 联盟 …）2 法术（施法 / 召唤 / 术 …）3 文事（书籍 …）4 其他。</summary>
        static int WuPlotCat(Chronicler.PlotRec r)
        {
            string s = r.pname ?? "";
            if (s.IndexOf("叛乱") >= 0 || s.IndexOf("叛") >= 0 || s.IndexOf("战争") >= 0 || s.IndexOf("联盟") >= 0 ||
                s.IndexOf("篡") >= 0 || s.IndexOf("弑") >= 0 || s.IndexOf("刺杀") >= 0 || s.IndexOf("政变") >= 0 ||
                s.IndexOf("夺") >= 0) return 1;
            if (s.IndexOf("施法") >= 0 || s.IndexOf("法术") >= 0 || s.IndexOf("召唤") >= 0 || s.IndexOf("护盾") >= 0 ||
                s.IndexOf("术") >= 0 || s.IndexOf("咒") >= 0 || s.IndexOf("仪式") >= 0) return 2;
            if (s.IndexOf("书") >= 0 || s.IndexOf("著") >= 0 || s.IndexOf("诗") >= 0 || s.IndexOf("研究") >= 0 ||
                s.IndexOf("学") >= 0) return 3;
            return 4;
        }
        static int WuPlotEnd(Chronicler.PlotRec r) { return r.state == 1 ? 1 : r.state == 2 ? 2 : 3; }
        // 百年分段（2026-12-22）：同世界史，按起年（无起年取讫年）归入 X00–X99；年份全无的返回 -1（不进百年栏，只在「全部」里见）
        static int WuCenturyOf(int y) { return y < 0 ? -1 : (y / 100) * 100; }
        static int WuPlotCentury(Chronicler.PlotRec r) { return WuCenturyOf(r.sy >= 0 ? r.sy : r.ey); }
        static int WuWarCentury(Chronicler.WarRec r) { return WuCenturyOf(r.sy >= 0 ? r.sy : r.ey); }
        static string WuCenturyLabel(int b) { return "第 " + b.ToString("N0") + "–" + (b + 99).ToString("N0") + " 年"; }
        /// <summary>百年栏宽度：中文按老尺寸（132 或字号×9），外语的「Years 600–699 / Годы …」更宽，按最长一条量出来（2026-12-22 修 EN 下被切尾）。</summary>
        float CenturyColW(List<int> cents, float minW)
        {
            float w = Mathf.Max(minW, _fs * 9f);
            float need = TextW(_navOn, I18n.T("▸ 全 部")) + 28f;
            for (int i = 0; i < cents.Count; i++)
            {
                float n = TextW(_navOn, I18n.T("▸ " + WuCenturyLabel(cents[i]))) + 28f;
                if (n > need) need = n;
            }
            return Mathf.Max(w, need);
        }
        static bool WuPlotPass(Chronicler.PlotRec r, int cat, int end, int cen)
        {
            if (cen >= 0 && WuPlotCentury(r) != cen) return false;
            if (cat != 0 && WuPlotCat(r) != cat) return false;
            if (end != 0 && WuPlotEnd(r) != end) return false;
            return true;
        }
        static int WuWarStIdx(Chronicler.WarRec r) { return r.sy < 0 ? 3 : (r.ended ? 1 : 2); }
        static int WuWarKindIdx(Chronicler.WarRec r) { return r.b == "世间" ? 2 : 1; }
        static bool WuWarPass(Chronicler.WarRec r, int st, int kind, int cen)
        {
            if (cen >= 0 && WuWarCentury(r) != cen) return false;
            if (st != 0 && WuWarStIdx(r) != st) return false;
            if (kind != 0 && WuWarKindIdx(r) != kind) return false;
            return true;
        }
        void SetWuCentury(int c)
        {
            if (_wuCentury == c) return;
            _wuCentury = c;
            _wuSel = "";
            _scrollBody = Vector2.zero;
        }

        /// <summary>一行单选 chips（带计数、按可用宽度自动换行，样式同人物志栏目片）。返回被点的下标，没点返回 -1。counts[0] 为「全部」。</summary>
        int WuChips(int cur, string[] labels, int[] counts, float avail)
        {
            int pick = -1;
            GUILayout.BeginHorizontal();
            float hx = 0f;
            for (int i = 0; i < labels.Length; i++)
            {
                if (i > 0 && counts[i] <= 0) continue;   // 空类不外露，免得多出一排没用的片
                string lbl = labels[i] + " " + counts[i].ToString("N0");
                float w = TextW(_chip, I18n.T(lbl)) + 22f;
                if (hx > 0f && hx + w > avail) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); hx = 0f; }
                if (L.Button(lbl, cur == i ? _subOn : _chip, GUILayout.Height(RowH(7)), GUILayout.Width(w))) pick = i;
                GUILayout.Space(4f); hx += w + 4f;
            }
            GUILayout.EndHorizontal();
            return pick;
        }

        void DrawWuZhan(float rightW)
        {
            List<Chronicler.PlotRec> plots = Chronicler.PlotRecs;
            List<Chronicler.WarRec> wars = Chronicler.WarRecs;

            // 两个页签：计划与阴谋 / 战争
            GUILayout.BeginHorizontal();
            string tp = I18n.T("计划与阴谋") + "　" + plots.Count.ToString("N0");
            float wp = Mathf.Max(_fs * 7f, TextW(_subOn, "▸ " + tp) + 26f);
            if (L.Button((_wuTab == 0 ? "▸ " : "") + tp, _wuTab == 0 ? _subOn : _subOff,
                         GUILayout.Height(RowH(8)), GUILayout.Width(wp)))
            { _wuTab = 0; _wuSel = ""; _scrollBody = Vector2.zero; }
            GUILayout.Space(4);
            string tw = I18n.T("战 争") + "　" + wars.Count.ToString("N0");
            float ww = Mathf.Max(_fs * 5f, TextW(_subOn, "▸ " + tw) + 26f);
            if (L.Button((_wuTab == 1 ? "▸ " : "") + tw, _wuTab == 1 ? _subOn : _subOff,
                         GUILayout.Height(RowH(8)), GUILayout.Width(ww)))
            { _wuTab = 1; _wuSel = ""; _scrollBody = Vector2.zero; }
            GUILayout.EndHorizontal();

            // 诊断自测：自动打开第一条（放在开滚动视图之前，免得半路 return 破坏 IMGUI 的 Begin/End 配对）
            if (_diagTab && _diagWuOpen && !_diagWuDone && _wuSel == "")
            {
                if (_wuTab == 0)
                {
                    for (int i = 0; i < plots.Count; i++)
                        if (WuPlotPass(plots[i], _wuCat, _wuEnd, _wuCentury)) { _wuSel = plots[i].Sig(); _diagWuDone = true; return; }
                }
                else
                {
                    for (int i = 0; i < wars.Count; i++)
                        if (WuWarPass(wars[i], _wuWSt, _wuWKind, _wuCentury)) { _wuSel = wars[i].Sig(); _diagWuDone = true; return; }
                }
            }

            // 详情：整栏一个滚动视图（不带百年栏；返回后筛选还在）
            if (_wuSel.Length > 0)
            {
                if (_wuTab == 0)
                {
                    Chronicler.PlotRec cur = null;
                    for (int i = 0; i < plots.Count; i++) if (plots[i].Sig() == _wuSel) { cur = plots[i]; break; }
                    if (cur != null)
                    {
                        _scrollBody = GUILayout.BeginScrollView(_scrollBody, false, true,
                            GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));
                        GUILayout.Space(4);
                        DrawPlotRec(cur);
                        GUILayout.EndScrollView();
                        return;
                    }
                }
                else
                {
                    Chronicler.WarRec cur = null;
                    for (int i = 0; i < wars.Count; i++) if (wars[i].Sig() == _wuSel) { cur = wars[i]; break; }
                    if (cur != null)
                    {
                        _scrollBody = GUILayout.BeginScrollView(_scrollBody, false, true,
                            GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));
                        GUILayout.Space(4);
                        DrawWarRec(cur);
                        GUILayout.EndScrollView();
                        return;
                    }
                }
                _wuSel = "";
            }

            if (_wuTab == 0 && plots.Count == 0) { GUILayout.Space(6); L.Label("此档尚无计划与阴谋的记录。", _meta); return; }
            if (_wuTab == 1 && wars.Count == 0) { GUILayout.Space(6); L.Label("此档尚无战争的记录。", _meta); return; }

            // 百年栏（2026-12-22）：照世界史左栏的样式与宽高——「全部」+ 当前页签里有记录的百年
            List<int> cents = new List<int>();
            if (_wuTab == 0)
            {
                for (int i = 0; i < plots.Count; i++) { int b = WuPlotCentury(plots[i]); if (b >= 0 && !cents.Contains(b)) cents.Add(b); }
            }
            else
            {
                for (int i = 0; i < wars.Count; i++) { int b = WuWarCentury(wars[i]); if (b >= 0 && !cents.Contains(b)) cents.Add(b); }
            }
            cents.Sort();
            if (_wuCentury >= 0 && !cents.Contains(_wuCentury)) _wuCentury = -1;

            float cenW = CenturyColW(cents, 132f);
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();

            GUILayout.BeginVertical(GUILayout.Width(cenW));
            _wuScrollCen = GUILayout.BeginScrollView(_wuScrollCen, GUILayout.ExpandHeight(true));
            if (L.Button(_wuCentury < 0 ? "▸ 全 部" : "全 部", _wuCentury < 0 ? _navOn : _navOff,
                         GUILayout.Height(RowH(10)), GUILayout.Width(cenW - 18f)))
                SetWuCentury(-1);
            for (int i = 0; i < cents.Count; i++)
            {
                int b = cents[i];
                bool on = _wuCentury == b;
                if (L.Button((on ? "▸ " : "") + WuCenturyLabel(b), on ? _navOn : _navOff,
                             GUILayout.Height(RowH(10)), GUILayout.Width(cenW - 18f)))
                    SetWuCentury(b);
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // 右栏：筛选片固定在上、列表自己滚动；百年筛选与 chips 取交集（计数在百年筛后的子集上算）
            float colW = Mathf.Max(180f, rightW - cenW - 4f);
            float avail = Mathf.Max(160f, colW - 26f);
            GUILayout.BeginVertical(GUILayout.Width(colW));
            GUILayout.Space(6);

            if (_wuTab == 0)
            {
                int[] catAll = new int[5], endAll = new int[4];
                for (int i = 0; i < plots.Count; i++)
                {
                    if (_wuCentury >= 0 && WuPlotCentury(plots[i]) != _wuCentury) continue;
                    catAll[WuPlotCat(plots[i])]++; endAll[WuPlotEnd(plots[i])]++;
                }
                if (_wuCat != 0 && catAll[_wuCat] == 0) _wuCat = 0;
                if (_wuEnd != 0 && endAll[_wuEnd] == 0) _wuEnd = 0;
                int[] catCnt = new int[5], endCnt = new int[4];
                for (int i = 0; i < plots.Count; i++)
                {
                    if (_wuCentury >= 0 && WuPlotCentury(plots[i]) != _wuCentury) continue;
                    int c = WuPlotCat(plots[i]), e = WuPlotEnd(plots[i]);
                    if (_wuEnd == 0 || e == _wuEnd) catCnt[c]++;
                    if (_wuCat == 0 || c == _wuCat) endCnt[e]++;
                }
                catCnt[0] = 0; endCnt[0] = 0;
                for (int k = 1; k < 5; k++) catCnt[0] += catCnt[k];
                for (int k = 1; k < 4; k++) endCnt[0] += endCnt[k];

                int pc = WuChips(_wuCat, WuPlotCatLbls, catCnt, avail);
                if (pc >= 0) { _wuCat = pc; _wuSel = ""; _scrollBody = Vector2.zero; }
                GUILayout.Space(3);
                int pe = WuChips(_wuEnd, WuPlotEndLbls, endCnt, avail);
                if (pe >= 0) { _wuEnd = pe; _wuSel = ""; _scrollBody = Vector2.zero; }
                GUILayout.Space(4);

                _scrollBody = GUILayout.BeginScrollView(_scrollBody, false, true,
                    GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));
                int shown = 0;
                for (int i = 0; i < plots.Count; i++)
                {
                    Chronicler.PlotRec r = plots[i];
                    if (!WuPlotPass(r, _wuCat, _wuEnd, _wuCentury)) continue;
                    shown++;
                    string txt = WuPlotTitle(r) + "　　" + WuPlotSpan(r);
                    if (L.Button(txt, r.state == 2 ? _cardDim : _card))
                    { _wuSel = r.Sig(); _scrollBody = Vector2.zero; break; }
                }
                if (shown == 0) L.Label("此分类下暂无记录。", _meta);
                GUILayout.EndScrollView();
            }
            else
            {
                int[] stAll = new int[4], kdAll = new int[3];
                for (int i = 0; i < wars.Count; i++)
                {
                    if (_wuCentury >= 0 && WuWarCentury(wars[i]) != _wuCentury) continue;
                    stAll[WuWarStIdx(wars[i])]++; kdAll[WuWarKindIdx(wars[i])]++;
                }
                if (_wuWSt != 0 && stAll[_wuWSt] == 0) _wuWSt = 0;
                if (_wuWKind != 0 && kdAll[_wuWKind] == 0) _wuWKind = 0;
                int[] stCnt = new int[4], kdCnt = new int[3];
                for (int i = 0; i < wars.Count; i++)
                {
                    if (_wuCentury >= 0 && WuWarCentury(wars[i]) != _wuCentury) continue;
                    int s = WuWarStIdx(wars[i]), k = WuWarKindIdx(wars[i]);
                    if (_wuWKind == 0 || k == _wuWKind) stCnt[s]++;
                    if (_wuWSt == 0 || s == _wuWSt) kdCnt[k]++;
                }
                stCnt[0] = 0; kdCnt[0] = 0;
                for (int k = 1; k < 4; k++) stCnt[0] += stCnt[k];
                for (int k = 1; k < 3; k++) kdCnt[0] += kdCnt[k];

                int ps = WuChips(_wuWSt, WuWarStLbls, stCnt, avail);
                if (ps >= 0) { _wuWSt = ps; _wuSel = ""; _scrollBody = Vector2.zero; }
                GUILayout.Space(3);
                int pk = WuChips(_wuWKind, WuWarKindLbls, kdCnt, avail);
                if (pk >= 0) { _wuWKind = pk; _wuSel = ""; _scrollBody = Vector2.zero; }
                GUILayout.Space(4);

                _scrollBody = GUILayout.BeginScrollView(_scrollBody, false, true,
                    GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));
                int shown = 0;
                for (int i = 0; i < wars.Count; i++)
                {
                    Chronicler.WarRec r = wars[i];
                    if (!WuWarPass(r, _wuWSt, _wuWKind, _wuCentury)) continue;
                    shown++;
                    string txt = WuWarTitle(r) + "　　" + WuWarSpan(r);
                    if (L.Button(txt, _card))
                    { _wuSel = r.Sig(); _scrollBody = Vector2.zero; break; }
                }
                if (shown == 0) L.Label("此分类下暂无记录。", _meta);
                GUILayout.EndScrollView();
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        void DrawPlotRec(Chronicler.PlotRec r)
        {
            GUILayout.BeginHorizontal();
            if (L.Button("← 目录", _chip, GUILayout.Height(RowH(8)), GUILayout.Width(Mathf.Max(_fs * 4.4f, TextW(_chip, I18n.T("← 目录")) + 22f))))
            { _wuSel = ""; _scrollBody = Vector2.zero; return; }
            GUILayout.Space(4);
            L.Label("《谋 略》", _title, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            string head = "阴谋 · " + WuPlotState(r);
            int a0 = r.sy >= 0 ? r.sy : r.ey, a1 = r.ey >= 0 ? r.ey : r.sy;
            if (a0 >= 0 && a1 >= 0)
                head += a0 == a1 ? " · 第 " + a0.ToString("N0") + " 年" : " · 第 " + a0.ToString("N0") + "–" + a1.ToString("N0") + " 年";
            L.Label(head, _meta);
            L.Label("「" + Or(r.pname, "未载名目") + "」" + (string.IsNullOrEmpty(r.target) ? "" : "　所图在 " + r.target), _h2);

            GazeSection("始末");
            GazeKV("谋划者", Or(r.who, "—"));
            GazeKV("所图", Or(r.pname, "—"));
            if (!string.IsNullOrEmpty(r.target)) GazeKV("目标", r.target);
            GazeKV("起意", r.sy >= 0 ? WuYm(r.sy, r.sm) : "史册未载");
            GazeKV("了结", r.ey >= 0 ? WuYm(r.ey, r.em) : "未竟（未见了结）");
            GazeKV("结局", WuPlotState(r));
            GazeKV("历时", WuYears(r.sy, r.ey));
            if (r.times > 1) GazeKV("次数", WuPlotTally(r, true));

            List<Registry.Row> rel = new List<Registry.Row>();
            WuEidRows(r.evs, rel);
            if (rel.Count > 0)
            {
                GazeSection("相关");
                if (WuRelButtons(rel)) return;
            }

            GazeSection("纪事（" + r.evs.Count + " 条）");
            WuEntryLines(r.evs);
        }

        void DrawWarRec(Chronicler.WarRec r)
        {
            GUILayout.BeginHorizontal();
            if (L.Button("← 目录", _chip, GUILayout.Height(RowH(8)), GUILayout.Width(Mathf.Max(_fs * 4.4f, TextW(_chip, I18n.T("← 目录")) + 22f))))
            { _wuSel = ""; _scrollBody = Vector2.zero; return; }
            GUILayout.Space(4);
            L.Label("《战 事》", _title, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            string head = "战争 · " + (r.ended ? "和议" : "未和");
            int a0 = r.sy >= 0 ? r.sy : r.ey, a1 = r.ey >= 0 ? r.ey : r.sy;
            if (a0 >= 0 && a1 >= 0)
                head += a0 == a1 ? " · 第 " + a0.ToString("N0") + " 年" : " · 第 " + a0.ToString("N0") + "–" + a1.ToString("N0") + " 年";
            L.Label(head, _meta);
            L.Label(WuWarTitle(r), _h2);

            GazeSection("始末");
            bool zh = I18n.Current == I18n.Lang.Zh;
            string duel = r.b == "世间" ? (zh ? "　向世间宣战" : " — " + I18n.T("向世间宣战"))
                        : string.IsNullOrEmpty(r.b) ? ""
                        : (zh ? "　与　" + r.b : (I18n.Current == I18n.Lang.Ru ? " против " : " vs ") + r.b);
            GazeKV("双方", Or(r.a, "—") + duel);
            GazeKV("战起", r.sy >= 0 ? WuYm(r.sy, r.sm) : "史册未载");
            GazeKV("和议", r.ended ? WuYm(r.ey, r.em) : "未和（史册未载）");
            GazeKV("历时", r.ended ? WuYears(r.sy, r.ey) : "—");

            List<Registry.Row> rel = new List<Registry.Row>();
            WuEidRows(r.evs, rel);
            Registry.Row ka = WuFindKingdom(r.a);
            if (ka != null && !rel.Contains(ka)) rel.Add(ka);
            Registry.Row kb = WuFindKingdom(r.b);
            if (kb != null && !rel.Contains(kb)) rel.Add(kb);
            if (rel.Count > 0)
            {
                GazeSection("相关");
                if (WuRelButtons(rel)) return;
            }

            GazeSection("纪事（" + r.evs.Count + " 条）");
            WuEntryLines(r.evs);
        }

        // ---------- 王国志 · 国史提要（2026-12-21 加） ----------
        // 另一方 AI 给的「王国史大纲」里，WorldBox 跑得出来、本档抄得到的只有这几样：
        //   一 地理与起源 → 始祖物种 / 主要物种、立国日期、都邑
        //   二 建国 → 开国君主（新档才记得到）、国号、王室氏族
        //   六 兴衰 → 极盛（城/民峰值与年份）、疆域格数、亡年/末王（页尾）、战事与和议
        //   五 信仰文化 → 国教/文化/语言 及各自的教义/习俗（群体档案 traits）
        // 大纲里「继承法、官制、律法、赋税细则、社会阶层、物价、传说与史料考辨」游戏没有数据，不编。
        static readonly Regex RxFd = new Regex("(-?\\d+)\\s*年\\s*(\\d+)\\s*月\\s*(\\d+)\\s*日");
        static readonly Regex RxFdY = new Regex("(-?\\d+)\\s*年");

        static string FdYearText(string fd)
        {
            if (string.IsNullOrEmpty(fd)) return "";
            Match m = RxFd.Match(fd);
            if (m.Success) return "第 " + m.Groups[1].Value + " 年 " + m.Groups[2].Value + " 月 " + m.Groups[3].Value + " 日";
            return fd;
        }

        static int FdYear(string fd)
        {
            if (string.IsNullOrEmpty(fd)) return -1;
            Match m = RxFdY.Match(fd);
            int y;
            return m.Success && int.TryParse(m.Groups[1].Value.Replace(",", ""), out y) ? y : -1;
        }

        static string JoinFirst(List<string> xs, int max)
        {
            if (xs == null || xs.Count == 0) return "";
            int n = Math.Min(xs.Count, max);
            string s = "";
            for (int i = 0; i < n; i++) { if (i > 0) s += "、"; s += xs[i]; }
            if (xs.Count > n) s += " 等";
            return s;
        }

        static string TrimTraits(string tr)
        {
            return tr == null ? "" : tr.TrimEnd('，', ',', '、', ' ', ';', '；');
        }

        // 群体档案里的一串内容（教义/血脉/习俗）接到「国教 X」后面：有则「：A、B。」无则「。」
        static string WithTraits(string tr)
        {
            tr = TrimTraits(tr);
            return tr.Length > 0 ? "：" + tr + "。" : "。";
        }

        // 王国的国教/文化 名字 → 群体档案里的「内容」（教义/习俗）。找不到返回空。
        static string GroupTraitsByName(string sub, string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            List<Registry.Row> gs = Registry.Rows(Registry.KindGroup, sub, -1);
            for (int i = 0; i < gs.Count; i++)
                if (gs[i].name == name) return gs[i].Get("traits");
            return "";
        }

        // 此国的城邑：城档案里 `kid`（属国 id，新档）或 `owner`/`owners`（归属名，旧档）对得上的。
        static List<Registry.Row> KingdomCities(Registry.Row r)
        {
            List<Registry.Row> res = new List<Registry.Row>();
            if (r == null) return res;
            string kid = r.id.StartsWith("K:", StringComparison.Ordinal) ? r.id.Substring(2) : "";
            List<Registry.Row> all = Registry.Rows(Registry.KindCity, "", -1);
            for (int i = 0; i < all.Count; i++)
            {
                Registry.Row c = all[i];
                if (kid.Length > 0 && c.Get("kid") == kid) { res.Add(c); continue; }
                string ow = c.Get("owner");
                if (ow.Length == 0) continue;
                if (ow == r.name || r.alias.Contains(ow)) { res.Add(c); continue; }
                string ows = c.Get("owners");
                if (ows.Length > 0 && !string.IsNullOrEmpty(r.name) && ows.IndexOf(r.name, StringComparison.Ordinal) >= 0) res.Add(c);
            }
            return res;
        }

        List<string> KingdomDigest(Registry.Row r)
        {
            if (I18n.Current != I18n.Lang.Zh) return KingdomDigestForeign(r);
            List<string> lines = new List<string>();
            bool gone = r.state == Registry.StateGone;
            string name = Or(r.name, "(无名)");
            string race = r.Get("orig"); if (race.Length == 0) race = r.Get("sp");
            string sp2 = r.Get("sp");
            string cap = r.Get("capital");
            string fd = r.Get("fd");
            string founder = r.Get("founder");
            if (founder.Length == 0)
            {
                // 旧档建行时没记开国之君：退而用世系里见载的第一位王，并说明是「见载首王」。
                List<string> kl = Chronicler.KingLine(r.id.StartsWith("K:", StringComparison.Ordinal) ? r.id.Substring(2) : "");
                if (kl.Count > 0)
                {
                    string f0 = kl[0];
                    int sp0 = f0.IndexOf('　');
                    founder = (sp0 > 0 ? f0.Substring(0, sp0) : f0) + "（见载首王）";
                }
            }

            // 一、族属与立国
            string s1 = name + "者，" + (race.Length > 0 ? race + "之邦" : "一方之邦");
            if (fd.Length > 0) s1 += "，" + FdYearText(fd) + "立国";
            if (founder.Length > 0) s1 += "，开国君主 " + founder;
            if (cap.Length > 0) s1 += "，定都 " + cap;
            if (race.Length > 0 && sp2.Length > 0 && sp2 != race) s1 += "；今其民多 " + sp2;
            s1 += "。";
            lines.Add(s1);

            // 二、国祚（存续者写在这里；已亡者页尾自有收尾段，不重说）
            if (!gone)
            {
                List<string> ks = new List<string>();
                int fy = FdYear(fd), age = r.Num("age", -1);
                int span = fy >= 0 && GameBridge.Year >= fy ? GameBridge.Year - fy : (age >= 0 ? age : Registry.Span(r));
                if (span > 0) ks.Add("立国至今 " + span.ToString("N0") + " 年");
                int kings = r.Num("kings", -1);
                if (kings > 0) ks.Add("历 " + kings.ToString("N0") + " 王");
                string k = r.Get("king");
                if (k.Length > 0) ks.Add("今王 " + k);
                if (ks.Count > 0) lines.Add(string.Join("，", ks.ToArray()) + "。");
            }

            // 六、极盛：峰值与年份（pky_* 本轮起记；旧档只有峰值无年份）
            int pc = r.PeakNum("cities", -1), pp = r.PeakNum("pop", -1);
            int pcy = r.Num("pky_cities", -1), ppy = r.Num("pky_pop", -1);
            if (pc > 0 || pp > 0)
            {
                List<string> pk = new List<string>();
                if (pc > 0) pk.Add("辖城 " + pc.ToString("N0") + " 座" + (pcy >= 0 ? "（第 " + pcy.ToString("N0") + " 年）" : ""));
                if (pp > 0) pk.Add("民 " + pp.ToString("N0") + " 口" + (ppy >= 0 ? "（第 " + ppy.ToString("N0") + " 年）" : ""));
                string s3 = "极盛时" + string.Join("、", pk.ToArray());
                int pz = r.Num("zones", -1);
                if (pz > 0) s3 += "；" + (gone ? "亡时" : "今") + "疆域 " + (pz * 64L).ToString("N0") + " 格";
                lines.Add(s3 + "。");
            }

            // 三、军旅：该国名下的军队（军队档案记了属国与将/历任将）
            List<Registry.Row> armys = Registry.Rows(Registry.KindGroup, "army", -1);
            List<string> aNames = new List<string>();
            for (int i = 0; i < armys.Count; i++)
            {
                string ak = armys[i].Get("kingdom");
                if (ak.Length == 0) continue;
                if (ak == r.name || r.alias.Contains(ak)) aNames.Add(armys[i].name);
            }
            if (aNames.Count > 0)
                lines.Add("兵制：尝见 " + aNames.Count.ToString("N0") + " 军（" + JoinFirst(aNames, 4) + "）。");

            // 五、政俗·文教：王国性格（税制等）+ 王室氏族/国教/文化/语言 及各自档里的内容（血脉/教义/习俗/文风）
            string tr = r.Get("traits");
            string clan = r.Get("clan"), rel = r.Get("religion"), cul = r.Get("culture"), lang = r.Get("language");
            if (tr.Length > 0) lines.Add("治国之俗：" + TrimTraits(tr) + "。");
            if (clan.Length > 0) lines.Add("王室 " + clan + " 氏" + WithTraits(GroupTraitsByName("clan", clan)));
            if (rel.Length > 0) lines.Add("国教 " + rel + WithTraits(GroupTraitsByName("religion", rel)));
            if (cul.Length > 0) lines.Add("文教 " + cul + WithTraits(GroupTraitsByName("culture", cul)));
            if (lang.Length > 0) lines.Add("语言 " + lang + WithTraits(GroupTraitsByName("language", lang)));

            // 四、邦交：战事与和议（eid 认领或名字快照认领，见 WarEntriesOf）
            List<Chronicler.Entry> wars = Chronicler.WarEntriesOf(r);
            if (wars.Count > 0)
            {
                int ws = 0, we = 0;
                List<string> foes = new List<string>();
                for (int i = 0; i < wars.Count; i++)
                {
                    Chronicler.Entry e = wars[i];
                    if (e.id == "war_start") ws++; else we++;
                    string opp = Chronicler.OpponentOf(e, r);
                    if (opp.Length > 0 && opp != "世间" && !foes.Contains(opp)) foes.Add(opp);
                }
                string s4 = "史载战事 " + ws + " 起、和议 " + we + " 次";
                if (foes.Count > 0) s4 += "，曾与 " + JoinFirst(foes, 8) + " 交兵";
                lines.Add(s4 + "。");
            }
            return lines;
        }

        static string FdTextTr(string fd)
        {
            if (string.IsNullOrEmpty(fd)) return "";
            Match m = RxFd.Match(fd);
            if (m.Success)
                return I18n.Tr(fd,
                    "Year " + m.Groups[1].Value + ", month " + m.Groups[2].Value + ", day " + m.Groups[3].Value,
                    "год " + m.Groups[1].Value + ", месяц " + m.Groups[2].Value + ", день " + m.Groups[3].Value);
            return I18n.T(fd);
        }

        static string JoinFirstTr(List<string> xs, int max, bool en)
        {
            if (xs == null || xs.Count == 0) return "";
            int n = Math.Min(xs.Count, max);
            string s = string.Join(", ", xs.GetRange(0, n).ToArray());
            if (xs.Count > n) s += en ? ", etc." : " и др.";
            return s;
        }

        static string TraitTail(string tr, bool en)
        {
            tr = TrimTraits(tr);
            return tr.Length > 0 ? (en ? ": " : ": ") + tr + "." : ".";
        }

        List<string> KingdomDigestForeign(Registry.Row r)
        {
            List<string> lines = new List<string>();
            bool en = I18n.Current == I18n.Lang.En;
            bool gone = r.state == Registry.StateGone;
            string name = Or(r.name, en ? "(nameless)" : "(безымянный)");
            string race = r.Get("orig"); if (race.Length == 0) race = r.Get("sp");
            string sp2 = r.Get("sp");
            string cap = r.Get("capital");
            string fd = r.Get("fd");
            string founder = r.Get("founder");
            if (founder.Length == 0)
            {
                List<string> kl = Chronicler.KingLine(r.id.StartsWith("K:", StringComparison.Ordinal) ? r.id.Substring(2) : "");
                if (kl.Count > 0)
                {
                    string f0 = kl[0];
                    int sp0 = f0.IndexOf('　');
                    string fn = sp0 > 0 ? f0.Substring(0, sp0) : f0;
                    founder = fn + (en ? " (first recorded)" : " (первый известный)");
                }
            }

            // 一、族属与立国
            string s1;
            if (en)
            {
                s1 = name + (race.Length > 0 ? " is a realm of the " + race : " is a realm");
                if (fd.Length > 0) s1 += ", founded in " + FdTextTr(fd);
                if (founder.Length > 0) s1 += ", first ruler " + founder;
                if (cap.Length > 0) s1 += ", capital " + cap;
                if (race.Length > 0 && sp2.Length > 0 && sp2 != race) s1 += "; most of its people are now " + sp2;
            }
            else
            {
                s1 = name + (race.Length > 0 ? " — государство, народ-основатель: " + race : " — государство");
                if (fd.Length > 0) s1 += ", основано: " + FdTextTr(fd);
                if (founder.Length > 0) s1 += ", первый правитель: " + founder;
                if (cap.Length > 0) s1 += ", столица: " + cap;
                if (race.Length > 0 && sp2.Length > 0 && sp2 != race) s1 += "; ныне большинство населения: " + sp2;
            }
            lines.Add(s1 + ".");

            // 二、国祚（存续者）
            if (!gone)
            {
                List<string> ks = new List<string>();
                int fy = FdYear(fd), age = r.Num("age", -1);
                int span = fy >= 0 && GameBridge.Year >= fy ? GameBridge.Year - fy : (age >= 0 ? age : Registry.Span(r));
                if (span > 0) ks.Add(en ? "standing for " + span.ToString("N0") + " years" : "существует " + span.ToString("N0") + " лет");
                int kings = r.Num("kings", -1);
                if (kings > 0) ks.Add(en ? kings.ToString("N0") + " rulers in succession" : "сменилось правителей: " + kings.ToString("N0"));
                string k = r.Get("king");
                if (k.Length > 0) ks.Add(en ? "current ruler: " + k : "нынешний правитель: " + k);
                if (ks.Count > 0) lines.Add((en ? "The realm has been " : "Государство: ") + string.Join(en ? ", " : "; ", ks.ToArray()) + ".");
            }

            // 极盛
            int pc = r.PeakNum("cities", -1), pp = r.PeakNum("pop", -1);
            int pcy = r.Num("pky_cities", -1), ppy = r.Num("pky_pop", -1);
            if (pc > 0 || pp > 0)
            {
                List<string> pk = new List<string>();
                if (pc > 0) pk.Add(en ? (pc.ToString("N0") + " cities") + (pcy >= 0 ? " (Year " + pcy.ToString("N0") + ")" : "")
                                     : (pc.ToString("N0") + " городов") + (pcy >= 0 ? " (год " + pcy.ToString("N0") + ")" : ""));
                if (pp > 0) pk.Add(en ? ("population " + pp.ToString("N0")) + (ppy >= 0 ? " (Year " + ppy.ToString("N0") + ")" : "")
                                     : ("население " + pp.ToString("N0")) + (ppy >= 0 ? " (год " + ppy.ToString("N0") + ")" : ""));
                string s3 = (en ? "At its height: " : "На пике: ") + string.Join(", ", pk.ToArray());
                int pz = r.Num("zones", -1);
                if (pz > 0) s3 += en ? ("; territory " + (gone ? "at its fall: " : "now: ") + (pz * 64L).ToString("N0") + " tiles")
                                     : ("; территория " + (gone ? "на момент падения: " : "сейчас: ") + (pz * 64L).ToString("N0") + " клеток");
                lines.Add(s3 + ".");
            }

            // 军旅
            List<Registry.Row> armys = Registry.Rows(Registry.KindGroup, "army", -1);
            List<string> aNames = new List<string>();
            for (int i = 0; i < armys.Count; i++)
            {
                string ak = armys[i].Get("kingdom");
                if (ak.Length == 0) continue;
                if (ak == r.name || r.alias.Contains(ak)) aNames.Add(armys[i].name);
            }
            if (aNames.Count > 0)
                lines.Add(en ? "Armies recorded: " + aNames.Count.ToString("N0") + " (" + JoinFirstTr(aNames, 4, true) + ")."
                            : "Упомянуто армий: " + aNames.Count.ToString("N0") + " (" + JoinFirstTr(aNames, 4, false) + ").");

            // 政俗文教
            string tr = r.Get("traits");
            string clan = r.Get("clan"), rel = r.Get("religion"), cul = r.Get("culture"), lang = r.Get("language");
            if (tr.Length > 0) lines.Add((en ? "Customs of rule: " : "Обычаи правления: ") + TrimTraits(tr) + ".");
            if (clan.Length > 0) lines.Add((en ? "Royal clan: " : "Королевский клан: ") + clan + TraitTail(GroupTraitsByName("clan", clan), en));
            if (rel.Length > 0) lines.Add((en ? "State religion: " : "Государственная религия: ") + rel + TraitTail(GroupTraitsByName("religion", rel), en));
            if (cul.Length > 0) lines.Add((en ? "Culture: " : "Культура: ") + cul + TraitTail(GroupTraitsByName("culture", cul), en));
            if (lang.Length > 0) lines.Add((en ? "Language: " : "Язык: ") + lang + TraitTail(GroupTraitsByName("language", lang), en));

            // 邦交战事
            List<Chronicler.Entry> wars = Chronicler.WarEntriesOf(r);
            if (wars.Count > 0)
            {
                int ws = 0, we = 0;
                List<string> foes = new List<string>();
                for (int i = 0; i < wars.Count; i++)
                {
                    Chronicler.Entry e = wars[i];
                    if (e.id == "war_start") ws++; else we++;
                    string opp = Chronicler.OpponentOf(e, r);
                    if (opp.Length > 0 && opp != "世间" && !foes.Contains(opp)) foes.Add(opp);
                }
                string s4 = en ? "Recorded wars: " + ws + "; peaces: " + we : "Войн в летописи: " + ws + "; мирных соглашений: " + we;
                if (foes.Count > 0) s4 += en ? "; fought against " + JoinFirstTr(foes, 8, true) : "; воевало с: " + JoinFirstTr(foes, 8, false);
                lines.Add(s4 + ".");
            }
            return lines;
        }
        // ---------- 群体志 · 纪略 与分节（2026-12-21 加） ----------
        // 王国志照大纲补齐之后，群体六类（氏族/宗教/文化/语言/军队/联盟）相应补：
        //   纪略 GroupDigest —— 始立与创者 / 教义·习俗·文法·血脉 / 盛衰（峰值带年份）/ 典籍 / 奉行之国 / 历任将 / 盟约列国
        //   分节 —— 军队「历任将」（caps 逐任）；宗教/文化/语言/氏族「奉行之国」（由王国快照反查，含已亡国）
        // 不编没有的东西：教派冲突、教会权力、祭司阶层之类游戏里无数据。
        static string PatronTitle(string sub)
        {
            if (sub == "religion") return "奉为国教之国";
            if (sub == "culture") return "奉行此文化之国";
            if (sub == "language") return "通行此语之国";
            if (sub == "clan") return "以此为王室之国";
            return "相关王国";
        }

        // 哪些王国把它当国教 / 官方文化 / 官方语言 / 王室氏族：扫王国快照（含已亡，亡国留的是末帧）。
        static List<Registry.Row> GroupPatrons(Registry.Row r)
        {
            List<Registry.Row> res = new List<Registry.Row>();
            if (r == null || r.kind != Registry.KindGroup) return res;
            string field = r.sub == "religion" ? "religion" : r.sub == "culture" ? "culture" :
                           r.sub == "language" ? "language" : r.sub == "clan" ? "clan" : "";
            if (field.Length == 0) return res;
            List<Registry.Row> ks = Registry.Rows(Registry.KindKingdom, "", -1);
            for (int i = 0; i < ks.Count; i++)
            {
                Registry.Row k = ks[i];
                string v = k.Get(field);
                if (v.Length == 0) continue;
                if (v == r.name || r.alias.Contains(v)) res.Add(k);
            }
            return res;
        }

        // 军队档案的 caps：「155 Fona、158 Eshil、…」（年份 + 将名，按任次先后）→ 「第 155 年　Fona」。
        static List<string> ArmyCaptainLines(Registry.Row r)
        {
            List<string> res = new List<string>();
            if (r == null) return res;
            string caps = r.Get("caps");
            if (string.IsNullOrEmpty(caps)) return res;
            string[] parts = caps.Split('、');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;
                int sp = p.IndexOf(' ');
                if (sp <= 0) continue;
                string y = p.Substring(0, sp).Trim(), nm = p.Substring(sp + 1).Trim();
                if (nm.Length == 0) continue;
                int yy;
                res.Add(int.TryParse(y, out yy) ? "第 " + yy.ToString("N0") + " 年　" + nm : nm);
            }
            return res;
        }

        static string PeakYearNote(Registry.Row r, string key)
        {
            int y = r.Num("pky_" + key, -1);
            return y >= 0 ? "（第 " + y.ToString("N0") + " 年）" : "";
        }

        List<string> GroupDigest(Registry.Row r)
        {
            if (I18n.Current != I18n.Lang.Zh) return GroupDigestForeign(r);
            List<string> lines = new List<string>();
            if (r == null || r.kind != Registry.KindGroup) return lines;
            string name = Or(r.name, "(无名)");
            bool gone = r.state == Registry.StateGone;
            string sub = r.sub ?? "";
            string sp = r.Get("sp");
            string fd = r.Get("fd");
            string creator = r.Get("creator"), ccity = r.Get("ccity"), ckingdom = r.Get("ckingdom");
            string tr = TrimTraits(r.Get("traits"));

            if (sub == "religion" || sub == "culture" || sub == "language" || sub == "clan")
            {
                // 一、立世：名 + 族属 + 立年 + 创者 + 创地
                string unit = sub == "religion" ? "教" : sub == "culture" ? "文化" : sub == "language" ? "语" : "氏";
                string s = name + " " + unit;
                if (sp.Length > 0) s += sub == "culture" ? "，源出" + sp : "，" + sp + "之" + unit;
                string place = ccity.Length > 0 && ckingdom.Length > 0 && ccity != ckingdom ? ccity + "（" + ckingdom + "）"
                             : ccity.Length > 0 ? ccity : ckingdom;
                if (sub == "clan")
                {
                    if (fd.Length > 0) s += "，立于" + FdYearText(fd);
                    if (creator.Length > 0) s += "，始祖 " + creator;
                    if (place.Length > 0) s += "，出于 " + place;
                }
                else
                {
                    if (fd.Length > 0) s += "，肇于" + FdYearText(fd);
                    if (creator.Length > 0) s += "，" + creator + (sub == "language" ? " 造之" : " 创之");
                    if (place.Length > 0)
                        s += (sub == "religion" ? "，始传于 " : sub == "language" ? "，始用于 " : "，始行于 ") + place;
                }
                lines.Add(s + "。");

                // 二、内容：教义 / 习俗 / 文法 / 血脉
                if (tr.Length > 0)
                    lines.Add((sub == "religion" ? "教义" : sub == "culture" ? "习俗" : sub == "language" ? "文法" : "血脉") + "：" + tr + "。");

                // 三、盛衰：峰值带年份 + 末态人数（语言取游戏自己的「言者」数 speakers，其余取 sampled members）
                string who = sub == "religion" ? "信众" : sub == "culture" ? "族众" : sub == "language" ? "言者" : "人丁";
                string mkey = sub == "language" && (r.PeakNum("speakers", -1) >= 0 || r.Num("speakers", -1) >= 0) ? "speakers" : "members";
                int peak = r.PeakNum(mkey, -1), cur = r.Num(mkey, -1);
                if (peak > 0 || cur >= 0)
                {
                    string s3 = "";
                    if (peak > 0) s3 = "极盛时" + who + " " + peak.ToString("N0") + " 人" + PeakYearNote(r, mkey);
                    if (cur >= 0 && (cur != peak || gone || s3.Length == 0))
                        s3 += (s3.Length > 0 ? "；" : "") + (gone ? "至消散时 " : "今存 ") + cur.ToString("N0") + " 人";
                    if (s3.Length > 0) lines.Add(s3 + "。");
                }

                // 四、典籍
                int books = r.Num("books", -1);
                if (books > 0) lines.Add("典籍 " + books.ToString("N0") + " 部。");

                // 五、奉行之国（王国快照反查）
                List<Registry.Row> patrons = GroupPatrons(r);
                if (patrons.Count > 0)
                {
                    List<string> pn = new List<string>();
                    for (int i = 0; i < patrons.Count; i++) pn.Add(Or(patrons[i].name, "(无名)"));
                    string verb = sub == "religion" ? "史载奉为国教之国：" : sub == "culture" ? "史载奉行此文化之国：" :
                                  sub == "language" ? "史载通行此语之国：" : "史载以此为王室之国：";
                    lines.Add(verb + JoinFirst(pn, 8) + "。");
                }
            }
            else if (sub == "army")
            {
                string kd = r.Get("kingdom"), cy = r.Get("ccity");
                string s = name + " 军";
                if (kd.Length > 0) s += "，属 " + kd;
                if (cy.Length > 0) s += "，驻 " + cy;
                lines.Add(s + "。");

                List<string> cs = ArmyCaptainLines(r);
                if (cs.Count > 0)
                {
                    string first = cs[0];
                    int sp0 = first.IndexOf('　');
                    if (sp0 > 0) first = first.Substring(sp0 + 1);
                    string last = cs[cs.Count - 1];
                    int sp1 = last.IndexOf('　');
                    if (sp1 > 0) last = last.Substring(sp1 + 1);
                    string s2 = "历任将 " + cs.Count.ToString("N0") + " 任，首任 " + first;
                    if (last != first) s2 += "，末任 " + last;
                    lines.Add(s2 + "。");
                }

                List<Chronicler.Entry> ge = Chronicler.GroupEntriesOf(r);
                int fy = -1;
                for (int i = 0; i < ge.Count; i++) if (ge[i].id == "army_new") { fy = ge[i].year; break; }
                if (fy >= 0) lines.Add("编于第 " + fy.ToString("N0") + " 年。");
            }
            else if (sub == "alliance")
            {
                string motto = TrimTraits(r.Get("motto"));
                List<Chronicler.Entry> ge = Chronicler.GroupEntriesOf(r);
                int fy = -1, joins = 0, leaves = 0, mott = 0;
                for (int i = 0; i < ge.Count; i++)
                {
                    Chronicler.Entry e = ge[i];
                    if (e.id == "alliance_new") { if (fy < 0) fy = e.year; }
                    else if (e.id == "alliance_join") joins++;
                    else if (e.id == "alliance_leave") leaves++;
                    else if (e.id == "alliance_motto") mott++;
                }
                string s = name + " 盟";
                if (fy >= 0) s += "，第 " + fy.ToString("N0") + " 年立盟";
                if (motto.Length > 0) s += "，盟约：「" + motto + "」";
                lines.Add(s + "。");

                string mem = r.Get("mem");
                if (mem.Length > 0)
                {
                    List<string> ml = new List<string>();
                    string[] ms = mem.Split('、');
                    for (int i = 0; i < ms.Length; i++) if (ms[i].Trim().Length > 0) ml.Add(ms[i].Trim());
                    if (ml.Count > 0) lines.Add("列国 " + ml.Count.ToString("N0") + "：" + JoinFirst(ml, 12) + "。");
                }
                List<string> ev = new List<string>();
                if (joins > 0) ev.Add("入盟 " + joins.ToString("N0") + " 次");
                if (leaves > 0) ev.Add("退盟 " + leaves.ToString("N0") + " 次");
                if (mott > 0) ev.Add("改约 " + mott.ToString("N0") + " 次");
                if (ev.Count > 0) lines.Add("史载" + string.Join("、", ev.ToArray()) + "。");
            }
            return lines;
        }

        void DrawBios()
{
            List<Chronicler.BioRow> bios = BiosForDraw();
            if (I18n.Current != I18n.Lang.Zh) { DrawBiosForeign(); return; }
            // 栏目片：全部 / 国王 / 领袖 / 勇士 / 强者 / 长寿 / 富豪 / 多子 / 名望 / 神眷（按可用宽度换行）
            float avail = Mathf.Max(220f, Mathf.Max(300f, _rect.width - 28f) - _fs * 9.6f - 26f);
            GUILayout.BeginHorizontal();
            float hx = 0f;
            for (int i = 0; i < BioCatKeys.Length; i++)
            {
                string key = BioCatKeys[i];
                int cnt = CountBioCatIn(bios, key);
                if (key.Length > 0 && cnt == 0) continue;
                string lbl = BioCatName(key) + " " + cnt;
                float w = TextW(_chip, I18n.T(lbl)) + 22f;
                if (hx > 0f && hx + w > avail) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); hx = 0f; }
                if (L.Button(lbl, _bioCat == key ? _subOn : _chip, GUILayout.Height(RowH(7)), GUILayout.Width(w)))
                { _pendBioCat = key; }
                GUILayout.Space(4f); hx += w + 4f;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(3);

            if (_bio >= 0 && _bio < bios.Count)
            {
                Chronicler.BioRow b = bios[_bio];
                GazeSection(b.name + " 传");
                if (!string.IsNullOrEmpty(b.summary)) GazeKV("小传", b.summary);
                if (!string.IsNullOrEmpty(b.quote)) GazeKV("语录", b.quote);
                GazeKV("身份", !string.IsNullOrEmpty(b.role) ? b.role : (b.title == "王" ? "君主" : b.title));
                GazeKV("栏目", b.CatText());
                GazeKV("登记缘由", b.reason);
                if (!string.IsNullOrEmpty(b.species)) GazeKV("族类", b.species);
                if (!string.IsNullOrEmpty(b.sex)) GazeKV("性别", b.sex);
                if (b.age >= 0) GazeKV("年龄", (b.dead ? "享年约 " : "年约 ") + b.age.ToString("N0") + " 岁");
                if (b.life > 0) GazeKV("寿命", "约 " + b.life.ToString("N0") + " 岁");
                if (!string.IsNullOrEmpty(b.kingdom)) GazeKV("所属", b.kingdom);
                if (!string.IsNullOrEmpty(b.city)) GazeKV("城邑", b.city);
                if (!string.IsNullOrEmpty(b.clan)) GazeKV("氏族", b.clan);
                if (!string.IsNullOrEmpty(b.religion)) GazeKV("信仰", b.religion);
                if (!string.IsNullOrEmpty(b.culture)) GazeKV("文化", b.culture);
                if (!string.IsNullOrEmpty(b.language)) GazeKV("语言", b.language);
                if (!string.IsNullOrEmpty(b.traits)) GazeKV("特质", b.traits);
                GazeKV("见于史", b.first >= 0
                    ? "第 " + b.first.ToString("N0") + "–" +
                      (b.last >= 0 ? b.last : b.first).ToString("N0") + " 年，历 " +
                      b.tenure.ToString("N0") + " 年"
                    : "年份不详");
                if (b.title == "王")
                    GazeKV("在位", b.lastKing ? "亡国之主" : "约 " + b.tenure.ToString("N0") + " 年" +
                           (b.life > 0 ? "（占寿约 " + Math.Min(999, b.tenure * 100 / b.life) + "%）" : ""));
                if (b.kills >= 0) GazeKV("击杀", b.kills.ToString("N0"));
                if (b.renown > 0) GazeKV("名望", b.renown.ToString("N0"));
                if (b.children >= 0) GazeKV("子女", b.children.ToString("N0"));
                if (b.money >= 0) GazeKV("财富", b.money.ToString("N0"));
                if (b.happiness >= 0) GazeKV("心境", b.happiness >= 70 ? "欢乐（" + b.happiness + "）"
                                           : b.happiness >= 40 ? "平淡（" + b.happiness + "）"
                                           : "愁苦（" + b.happiness + "）");
                GazeKV("结局", b.dead
                    ? "卒于第 " + b.death.ToString("N0") + " 年" + (string.IsNullOrEmpty(b.cause) ? "" : "（" + b.cause + "）")
                    : "今尚在世");
            }

            int shown = 0;
            for (int i = 0; i < bios.Count; i++)
            {
                Chronicler.BioRow b = bios[i];
                if (_filter == 0 && b.dead) continue;
                if (_filter == 1 && !b.dead) continue;
                if (!b.HasCat(_bioCat)) continue;
                shown++;
                string main = (b.dead ? "† " : "· ") + b.name + "　" + b.title;
                string sub = b.title == "王"
                    ? (b.dead ? "卒于第 " + b.death.ToString("N0") + " 年"
                              : "在位 " + b.tenure.ToString("N0") + " 年")
                    : (b.dead ? "卒于第 " + b.death.ToString("N0") + " 年"
                              : "见于史 " + b.tenure.ToString("N0") + " 年");
                sub += "　缘：" + b.reason;
                if (!string.IsNullOrEmpty(b.role) && b.role != "国王" && b.role != b.title) sub += "　" + b.role;
                if (b.age >= 0) sub += "　" + (b.dead ? "享年约 " : "年约 ") + b.age.ToString("N0") + " 岁";
                if (!string.IsNullOrEmpty(b.kingdom)) sub += "　" + b.kingdom;
                if (b.kills >= 0) sub += "　击杀 " + b.kills;
                if (L.Button(main + "\n" + sub, _bio == i ? _subOn : (b.dead ? _cardDim : _card))) _pendBioToggle = i;
            }
            if (shown == 0) L.Label(_bioCat.Length > 0 ? "此栏暂无人物。" : "尚无可立传之人。", _meta);


            if (Chronicler.Artifacts.Count > 0)
            {
                GazeSection("受神触碰者");
                if (L.Button("另有受神触碰者 " + Chronicler.Artifacts.Count + " 人" +
                                     (_showArtifacts ? "（收起）" : "（展开）"), _card))
                    _pendArtToggle = true;
                if (_showArtifacts)
                {
                    for (int i = 0; i < Chronicler.Artifacts.Count && i < 300; i++)
                    {
                        Chronicler.ArtifactRow a = Chronicler.Artifacts[i];
                        L.Label("· 第 " + a.year.ToString("N0") + " 年　" + a.name + "　" + a.deed, _meta);
                    }
                    if (Chronicler.Artifacts.Count > 300)
                        L.Label("……另有 " + (Chronicler.Artifacts.Count - 300) + " 人。", _meta);
                }
            }
        }

        List<string> GroupDigestForeign(Registry.Row r)
        {
            List<string> lines = new List<string>();
            bool en = I18n.Current == I18n.Lang.En;
            if (r == null || r.kind != Registry.KindGroup) return lines;
            string name = Or(r.name, en ? "(nameless)" : "(безымянный)");
            bool gone = r.state == Registry.StateGone;
            string sub = r.sub ?? "";
            string sp = r.Get("sp");
            string fd = r.Get("fd");
            string creator = r.Get("creator"), ccity = r.Get("ccity"), ckingdom = r.Get("ckingdom");
            string tr = TrimTraits(r.Get("traits"));
            string place = ccity.Length > 0 && ckingdom.Length > 0 && ccity != ckingdom ? ccity + " (" + ckingdom + ")"
                         : ccity.Length > 0 ? ccity : ckingdom;

            if (sub == "religion" || sub == "culture" || sub == "language" || sub == "clan")
            {
                string s;
                if (en)
                {
                    string kindWord = sub == "religion" ? "faith" : sub == "culture" ? "culture" : sub == "language" ? "language" : "clan";
                    s = name + " " + kindWord;
                    if (sp.Length > 0) s += ", of " + sp;
                    if (fd.Length > 0) s += (sub == "clan" ? ", founded in " : ", began in ") + FdTextTr(fd);
                    if (creator.Length > 0) s += (sub == "language" ? ", devised by " : ", founded by ") + creator;
                    if (place.Length > 0)
                        s += (sub == "clan" ? ", origin " : sub == "religion" ? ", first preached in " : sub == "language" ? ", first spoken in " : ", first practiced in ") + place;
                }
                else
                {
                    string kindWord = sub == "religion" ? "религия" : sub == "culture" ? "культура" : sub == "language" ? "язык" : "клан";
                    s = name + " — " + kindWord;
                    if (sp.Length > 0) s += ", вид: " + sp;
                    if (fd.Length > 0) s += ", основан: " + FdTextTr(fd);
                    if (creator.Length > 0) s += ", основатель: " + creator;
                    if (place.Length > 0) s += (sub == "clan" ? ", происхождение: " : ", место зарождения: ") + place;
                }
                lines.Add(s + ".");

                if (tr.Length > 0)
                {
                    string lbl = en ? (sub == "religion" ? "Tenets" : sub == "culture" ? "Customs" : sub == "language" ? "Grammar" : "Bloodline")
                                    : (sub == "religion" ? "Учение" : sub == "culture" ? "Обычаи" : sub == "language" ? "Грамматика" : "Наследственность");
                    lines.Add(lbl + ": " + tr + ".");
                }

                string who = en ? (sub == "religion" ? "followers" : sub == "culture" ? "adherents" : sub == "language" ? "speakers" : "members")
                                : (sub == "religion" ? "последователей" : sub == "culture" ? "носителей" : sub == "language" ? "носителей языка" : "членов");
                string mkey = sub == "language" && (r.PeakNum("speakers", -1) >= 0 || r.Num("speakers", -1) >= 0) ? "speakers" : "members";
                int peak = r.PeakNum(mkey, -1), cur = r.Num(mkey, -1);
                if (peak > 0 || cur >= 0)
                {
                    string s3 = "";
                    if (peak > 0) s3 = (en ? "At peak, " : "На пике: ") + who + " " + peak.ToString("N0") +
                        (en ? (r.Num("pky_" + mkey, -1) >= 0 ? " (Year " + r.Num("pky_" + mkey, -1).ToString("N0") + ")" : "")
                            : (r.Num("pky_" + mkey, -1) >= 0 ? " (год " + r.Num("pky_" + mkey, -1).ToString("N0") + ")" : ""));
                    if (cur >= 0 && (cur != peak || gone || s3.Length == 0))
                        s3 += (s3.Length > 0 ? "; " : "") + (en ? (gone ? "at dissolution: " : "now: ") : (gone ? "на момент исчезновения: " : "сейчас: ")) + cur.ToString("N0");
                    if (s3.Length > 0) lines.Add(s3 + ".");
                }

                int books = r.Num("books", -1);
                if (books > 0) lines.Add(en ? "Books written: " + books.ToString("N0") + "." : "Написано книг: " + books.ToString("N0") + ".");

                List<Registry.Row> patrons = GroupPatrons(r);
                if (patrons.Count > 0)
                {
                    List<string> pn = new List<string>();
                    for (int i = 0; i < patrons.Count; i++) pn.Add(Or(patrons[i].name, en ? "(nameless)" : "(безымянный)"));
                    lines.Add(I18n.T(PatronTitle(r.sub)) + ": " + JoinFirstTr(pn, 8, en) + ".");
                }
            }
            else if (sub == "army")
            {
                string kd = r.Get("kingdom"), cy = r.Get("ccity");
                string s = name + (en ? " army" : " — армия");
                if (kd.Length > 0) s += en ? ", serving " + kd : ", принадлежит: " + kd;
                if (cy.Length > 0) s += en ? ", based in " + cy : ", гарнизон: " + cy;
                lines.Add(s + ".");

                List<string> cs = ArmyCaptainLines(r);
                if (cs.Count > 0)
                {
                    string first = cs[0];
                    int sp0 = first.IndexOf('　');
                    if (sp0 > 0) first = first.Substring(sp0 + 1);
                    string last = cs[cs.Count - 1];
                    int sp1 = last.IndexOf('　');
                    if (sp1 > 0) last = last.Substring(sp1 + 1);
                    string s2 = en ? "Commanders: " + cs.Count.ToString("N0") + " total; first " + first
                                   : "Командиры: всего " + cs.Count.ToString("N0") + "; первый: " + first;
                    if (last != first) s2 += en ? "; last " + last : "; последний: " + last;
                    lines.Add(s2 + ".");
                }

                List<Chronicler.Entry> ge = Chronicler.GroupEntriesOf(r);
                int fy = -1;
                for (int i = 0; i < ge.Count; i++) if (ge[i].id == "army_new") { fy = ge[i].year; break; }
                if (fy >= 0) lines.Add(en ? "Raised in Year " + fy.ToString("N0") + "." : "Сформирована в году " + fy.ToString("N0") + ".");
            }
            else if (sub == "alliance")
            {
                string motto = TrimTraits(r.Get("motto"));
                List<Chronicler.Entry> ge = Chronicler.GroupEntriesOf(r);
                int fy = -1, joins = 0, leaves = 0, mott = 0;
                for (int i = 0; i < ge.Count; i++)
                {
                    Chronicler.Entry e = ge[i];
                    if (e.id == "alliance_new") { if (fy < 0) fy = e.year; }
                    else if (e.id == "alliance_join") joins++;
                    else if (e.id == "alliance_leave") leaves++;
                    else if (e.id == "alliance_motto") mott++;
                }
                string s = name + (en ? " alliance" : " — союз");
                if (fy >= 0) s += en ? ", founded in Year " + fy.ToString("N0") : ", основан в году " + fy.ToString("N0");
                if (motto.Length > 0) s += en ? ", motto: \"" + motto + "\"" : ", девиз: «" + motto + "»";
                lines.Add(s + ".");

                string mem = r.Get("mem");
                if (mem.Length > 0)
                {
                    List<string> ml = new List<string>();
                    string[] ms = mem.Split('、');
                    for (int i = 0; i < ms.Length; i++) if (ms[i].Trim().Length > 0) ml.Add(ms[i].Trim());
                    if (ml.Count > 0) lines.Add(en ? "Member states (" + ml.Count.ToString("N0") + "): " + JoinFirstTr(ml, 12, true) + "."
                                                   : "Государства-участники (" + ml.Count.ToString("N0") + "): " + JoinFirstTr(ml, 12, false) + ".");
                }
                List<string> ev = new List<string>();
                if (joins > 0) ev.Add(en ? joins.ToString("N0") + " joined" : "вступлений: " + joins.ToString("N0"));
                if (leaves > 0) ev.Add(en ? leaves.ToString("N0") + " left" : "выходов: " + leaves.ToString("N0"));
                if (mott > 0) ev.Add(en ? mott.ToString("N0") + " motto changes" : "смен девиза: " + mott.ToString("N0"));
                if (ev.Count > 0) lines.Add((en ? "Recorded: " : "В летописи: ") + string.Join(", ", ev.ToArray()) + ".");
            }
            return lines;
        }

        static string BioCatNameTr(string key)
        {
            switch (key)
            {
                case "king": return I18n.Tr("国王", "Kings", "Короли");
                case "leader": return I18n.Tr("领袖", "Leaders", "Лидеры");
                case "warrior": return I18n.Tr("勇士", "Warriors", "Воины");
                case "strong": return I18n.Tr("强者", "Champions", "Силачи");
                case "longevity": return I18n.Tr("长寿", "Long-lived", "Долгожители");
                case "wealthy": return I18n.Tr("富豪", "Wealthy", "Богачи");
                case "fertile": return I18n.Tr("多子", "Prolific", "Многодетные");
                case "renowned": return I18n.Tr("名望", "Renowned", "Знаменитые");
                case "miracle": return I18n.Tr("神眷", "God-favored", "Любимцы бога");
                default: return I18n.Tr("人物", "People", "Личности");
            }
        }

        static string RoleTr(string s)
        {
            switch (s)
            {
                case "王": return I18n.Tr("王", "King", "Король");
                case "国王": return I18n.Tr("国王", "King", "Король");
                case "君主": return I18n.Tr("君主", "Monarch", "Монарх");
                case "城主": return I18n.Tr("城主", "Mayor", "Глава города");
                case "军团长": return I18n.Tr("军团长", "Commander", "Командир");
                case "领袖": return I18n.Tr("领袖", "Leader", "Лидер");
                case "勇士": return I18n.Tr("勇士", "Warrior", "Воин");
                case "强者": return I18n.Tr("强者", "Champion", "Силач");
                case "长寿": return I18n.Tr("长寿", "Elder", "Долгожитель");
                case "富豪": return I18n.Tr("富豪", "Magnate", "Богач");
                case "多子": return I18n.Tr("多子", "Parent", "Родитель");
                case "名望": return I18n.Tr("名望", "Notable", "Знаменитый");
                case "神眷": return I18n.Tr("神眷", "God-favored", "Любимец бога");
                case "名士": return I18n.Tr("名士", "Notable", "Знатный");
                case "先贤": return I18n.Tr("先贤", "Forebear", "Предок");
                case "生灵": return I18n.Tr("生灵", "Mortal", "Смертный");
                case "人物": return I18n.Tr("人物", "Person", "Персонаж");
                default: return s;
            }
        }

        // 外文模式下若头衔是未收录的中文自由称谓，退回其所属栏目名或通用身份，不留半截中文头衔
        static string RoleTrClean(string s, List<string> cats)
        {
            string r = RoleTr(s);
            for (int i = 0; i < r.Length; i++)
                if (r[i] >= 0x4e00 && r[i] <= 0x9fff)
                    return (cats != null && cats.Count > 0) ? BioCatNameTr(cats[0]) : I18n.Tr("人物", "Person", "Личность");
            return r;
        }

        static string BioReasonTr(string r)
        {
            switch (r)
            {
                case "继位": return I18n.Tr("继位", "Succession", "Наследование");
                case "神垂青": return I18n.Tr("神垂青", "God's favor", "Милость бога");
                case "神降身": return I18n.Tr("神降身", "Possession", "Вселение бога");
                case "神赐名": return I18n.Tr("神赐名", "Named by god", "Имя от бога");
                case "神之圣痕": return I18n.Tr("神之圣痕", "Divine stigma", "Божественная стигма");
                case "神之编辑": return I18n.Tr("神之编辑", "Divine edit", "Изменение богом");
                case "见于史": return I18n.Tr("见于史", "In the chronicle", "В хронике");
                case "旧主": return I18n.Tr("旧主", "Former ruler", "Бывший правитель");
                case "城主": return I18n.Tr("城主", "Mayor", "Глава города");
                case "军团长": return I18n.Tr("军团长", "Commander", "Командир");
                default: return I18n.T(r);
            }
        }

        static string BioSexTr(string s)
        {
            if (s == "男") return I18n.Tr("男", "Male", "Мужской");
            if (s == "女") return I18n.Tr("女", "Female", "Женский");
            return s;
        }

        static string BioCatTextTr(Chronicler.BioRow b)
        {
            string s = "";
            for (int i = 0; i < b.cats.Count; i++)
                s += (s.Length > 0 ? ", " : "") + BioCatNameTr(b.cats[i]);
            return s;
        }

        static string BioSummaryTr(Chronicler.BioRow b)
        {
            bool en = I18n.Current == I18n.Lang.En;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            string role = RoleTr(string.IsNullOrEmpty(b.role) ? b.title : b.role);
            sb.Append(b.name);
            List<string> idt = new List<string>();
            if (role.Length > 0) idt.Add(role);
            if (b.species.Length > 0) idt.Add(b.species);
            if (b.sex.Length > 0) idt.Add(BioSexTr(b.sex));
            if (idt.Count > 0) sb.Append(en ? ", " : ": ").Append(string.Join(", ", idt.ToArray()));
            sb.Append(".");

            if (b.birthApprox >= 0)
                sb.Append(en ? " Born around Year " + b.birthApprox.ToString("N0") + "." : " Примерно родился(ась) в году " + b.birthApprox.ToString("N0") + ".");

            List<string> orig = new List<string>();
            if (b.kingdom.Length > 0) orig.Add(b.kingdom);
            if (b.city.Length > 0) orig.Add(b.city);
            if (orig.Count > 0)
                sb.Append(en ? " Of " + string.Join(", ", orig.ToArray()) : " Происхождение: " + string.Join(", ", orig.ToArray())).Append(".");
            if (b.clan.Length > 0)
                sb.Append(en ? " Of the " + b.clan + " clan." : " Клан: " + b.clan + ".");

            if (b.role == "国王")
            {
                if (b.reign >= 0) sb.Append(en ? " Reigned for about " + b.reign.ToString("N0") + " years" : " Правил(а) около " + b.reign.ToString("N0") + " лет");
                else sb.Append(en ? " Once ruled a kingdom" : " Был(а) правителем государства");
                if (b.life > 0) sb.Append(en ? " (species lifespan ~" + b.life.ToString("N0") + " yrs)" : " (срок жизни вида ~" + b.life.ToString("N0") + " лет)");
                if (b.lastKing) sb.Append(en ? ", last ruler before the fall" : ", последний правитель перед падением");
                sb.Append(".");
            }
            else if (b.role == "城主" || b.role == "军团长")
                sb.Append(en ? (b.role == "城主" ? " Once governed a city." : " Once commanded an army.") : (b.role == "城主" ? " Управлял(а) городом." : " Командовал(а) армией."));
            if (b.kills > 0) sb.Append(en ? " Killed " + b.kills.ToString("N0") + " in life." : " Убил(а) за жизнь: " + b.kills.ToString("N0") + ".");
            if (b.renown > 0) sb.Append(en ? " Renown " + b.renown.ToString("N0") + "." : " Известность " + b.renown.ToString("N0") + ".");
            if (b.children > 0) sb.Append(en ? " Had " + b.children.ToString("N0") + " children." : " Детей: " + b.children.ToString("N0") + ".");
            if (b.traits.Length > 0) sb.Append(en ? " Traits: " : " Черты: ").Append(b.traits).Append(".");
            if (b.quote.Length > 0) sb.Append(en ? " Once said: " : " Слова: ").Append(b.quote);
            if (b.dead)
            {
                sb.Append(en ? " Died in Year " + b.death.ToString("N0") : " Умер(ла) в году " + b.death.ToString("N0"));
                if (b.age >= 0) sb.Append(en ? ", aged ~" + b.age.ToString("N0") : ", возраст ~" + b.age.ToString("N0"));
                if (b.cause.Length > 0) sb.Append(" (" + I18n.T(b.cause) + ")");
                sb.Append(".");
            }
            else sb.Append(en ? " Still alive." : " Ныне жив(а).");
            return sb.ToString();
        }

        void DrawBiosForeign()
        {
            List<Chronicler.BioRow> bios = BiosForDraw();
            bool en = I18n.Current == I18n.Lang.En;
            float avail = Mathf.Max(220f, Mathf.Max(300f, _rect.width - 28f) - _fs * 9.6f - 26f);
            GUILayout.BeginHorizontal();
            float hx = 0f;
            for (int i = 0; i < BioCatKeys.Length; i++)
            {
                string key = BioCatKeys[i];
                int cnt = CountBioCatIn(bios, key);
                if (key.Length > 0 && cnt == 0) continue;
                string lbl = (key.Length == 0 ? (en ? "All" : "Все") : BioCatNameTr(key)) + " " + cnt;
                float w = TextW(_chip, lbl) + 22f;
                if (hx > 0f && hx + w > avail) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); hx = 0f; }
                if (L.RawButton(lbl, _bioCat == key ? _subOn : _chip, GUILayout.Height(RowH(7)), GUILayout.Width(w)))
                { _pendBioCat = key; }
                GUILayout.Space(4f); hx += w + 4f;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(3);

            if (_bio >= 0 && _bio < bios.Count)
            {
                Chronicler.BioRow b = bios[_bio];
                GazeSectionRaw(b.name + (en ? " — Biography" : " — биография"));
                if (b.summary.Length > 0) GazeKVRaw("小传", BioSummaryTr(b));
                if (b.quote.Length > 0) GazeKVRaw("语录", b.quote);
                GazeKVRaw("身份", RoleTrClean(!string.IsNullOrEmpty(b.role) ? b.role : (b.title == "王" ? "君主" : b.title), b.cats));
                GazeKVRaw("栏目", BioCatTextTr(b));
                GazeKVRaw("登记缘由", BioReasonTr(b.reason));
                if (b.species.Length > 0) GazeKVRaw("族类", b.species);
                if (b.sex.Length > 0) GazeKVRaw("性别", BioSexTr(b.sex));
                if (b.age >= 0) GazeKVRaw("年龄", en ? (b.dead ? "Aged ~" : "About ") + b.age.ToString("N0") + " yrs"
                                                      : (b.dead ? "Прожил(а) около " : "Около ") + b.age.ToString("N0") + " лет");
                if (b.life > 0) GazeKVRaw("寿命", en ? "~" + b.life.ToString("N0") + " yrs" : "~" + b.life.ToString("N0") + " лет");
                if (b.kingdom.Length > 0) GazeKVRaw("所属", b.kingdom);
                if (b.city.Length > 0) GazeKVRaw("城邑", b.city);
                if (b.clan.Length > 0) GazeKVRaw("氏族", b.clan);
                if (b.religion.Length > 0) GazeKVRaw("信仰", b.religion);
                if (b.culture.Length > 0) GazeKVRaw("文化", b.culture);
                if (b.language.Length > 0) GazeKVRaw("语言", b.language);
                if (b.traits.Length > 0) GazeKVRaw("特质", b.traits);
                GazeKVRaw("见于史", b.first >= 0
                    ? (en ? "Years " + b.first.ToString("N0") + "–" + (b.last >= 0 ? b.last : b.first).ToString("N0") + " (" + b.tenure.ToString("N0") + " yrs)"
                          : "Годы " + b.first.ToString("N0") + "–" + (b.last >= 0 ? b.last : b.first).ToString("N0") + " (" + b.tenure.ToString("N0") + " лет)")
                    : I18n.Tr("年份不详", "Years unknown", "Годы неизвестны"));
                if (b.title == "王")
                    GazeKVRaw("在位", b.lastKing ? I18n.Tr("亡国之主", "Last king before fall", "Последний король перед падением")
                        : (en ? "~" + b.tenure.ToString("N0") + " yrs" : "~" + b.tenure.ToString("N0") + " лет") +
                          (b.life > 0 ? (en ? " (" + Math.Min(999, b.tenure * 100 / b.life) + "% of lifespan)" : " (" + Math.Min(999, b.tenure * 100 / b.life) + "% жизни)") : ""));
                if (b.kills >= 0) GazeKVRaw("击杀", b.kills.ToString("N0"));
                if (b.renown > 0) GazeKVRaw("名望", b.renown.ToString("N0"));
                if (b.children >= 0) GazeKVRaw("子女", b.children.ToString("N0"));
                if (b.money >= 0) GazeKVRaw("财富", b.money.ToString("N0"));
                if (b.happiness >= 0)
                {
                    string hl = b.happiness >= 70 ? (en ? "Joyful" : "Радость") : b.happiness >= 40 ? (en ? "Content" : "Спокойствие") : (en ? "Sorrowful" : "Печаль");
                    GazeKVRaw("心境", hl + " (" + b.happiness + ")");
                }
                GazeKVRaw("结局", b.dead
                    ? (en ? "Died in Year " + b.death.ToString("N0") : "Умер в году " + b.death.ToString("N0")) + (b.cause.Length > 0 ? " (" + I18n.T(b.cause) + ")" : "")
                    : I18n.Tr("今尚在世", "still alive", "ещё жив"));
            }

            int shown = 0;
            for (int i = 0; i < bios.Count; i++)
            {
                Chronicler.BioRow b = bios[i];
                if (_filter == 0 && b.dead) continue;
                if (_filter == 1 && !b.dead) continue;
                if (!b.HasCat(_bioCat)) continue;
                shown++;
                string bt = RoleTrClean(b.title == "王" ? "王" : b.title, b.cats);
                string main = (b.dead ? "† " : "· ") + b.name + "  " + bt;
                string sub = b.dead
                    ? (en ? "Died in Year " + b.death.ToString("N0") : "Умер в году " + b.death.ToString("N0"))
                    : (b.title == "王" ? (en ? "Reign " + b.tenure.ToString("N0") + " yrs" : "Правление " + b.tenure.ToString("N0") + " лет")
                                       : (en ? "In chronicle " + b.tenure.ToString("N0") + " yrs" : "В хронике " + b.tenure.ToString("N0") + " лет"));
                string rsTr = BioReasonTr(b.reason);
                sub += (en ? "  · Reason: " : "  · Причина: ") + rsTr;
                string rl = RoleTrClean(!string.IsNullOrEmpty(b.role) ? b.role : b.title, b.cats);
                if (rl.Length > 0 && rl != bt && rl != rsTr && b.role != "国王") sub += "  · " + rl;
                if (b.age >= 0) sub += en ? (b.dead ? "  · aged ~" : "  · age ~") + b.age.ToString("N0") + " yrs"
                                          : "  · возраст ~" + b.age.ToString("N0") + " лет";
                if (b.kingdom.Length > 0) sub += "  · " + b.kingdom;
                if (b.kills >= 0) sub += (en ? "  · kills " : "  · убийств ") + b.kills.ToString("N0");
                if (L.RawButton(main + "\n" + sub, _bio == i ? _subOn : (b.dead ? _cardDim : _card))) _pendBioToggle = i;
            }
            if (shown == 0) L.RawLabel(_bioCat.Length > 0
                ? I18n.Tr("此栏暂无人物。", "No one in this category yet.", "В этой рубрике пока никого.")
                : I18n.Tr("尚无可立传之人。", "No one worthy of a biography yet.", "Пока никого достойного биографии."), _meta);


            if (Chronicler.Artifacts.Count > 0)
            {
                GazeSection("受神触碰者");
                string lbl = (en ? "Also touched by god: " + Chronicler.Artifacts.Count : "Ещё отмечены богом: " + Chronicler.Artifacts.Count) +
                             (_showArtifacts ? (en ? " (collapse)" : " (свернуть)") : (en ? " (expand)" : " (развернуть)"));
                if (L.RawButton(lbl, _card)) _pendArtToggle = true;
                if (_showArtifacts)
                {
                    for (int i = 0; i < Chronicler.Artifacts.Count && i < 300; i++)
                    {
                        Chronicler.ArtifactRow a = Chronicler.Artifacts[i];
                        string t = a.deed ?? "";
                        L.RawLabel("· " + (en ? "Year " : "Год ") + a.year.ToString("N0") + "  " + a.name + "  " + I18n.T(t), _meta);
                    }
                    if (Chronicler.Artifacts.Count > 300)
                        L.RawLabel(en ? "... and " + (Chronicler.Artifacts.Count - 300) + " more." : "... и ещё " + (Chronicler.Artifacts.Count - 300) + ".", _meta);
                }
            }
        }
        static string Or(string s, string fallback) { return string.IsNullOrEmpty(s) ? fallback : s; }

        /// <summary>「当前值（峰 N）」：attr 是当前、peak 是历史最高，两张表别混。
        /// 旧代码把当前值当峰值显示（标签写着「峰值」，数字却随人口回落而掉）。</summary>
        static string NowPeak(Registry.Row r, string key)
        {
            int now = r.Num(key, -1);
            int peak = r.PeakNum(key, -1);
            if (now < 0 && peak < 0) return "—";
            string s = now >= 0 ? now.ToString("N0") : "—";
            if (peak > now) s += "（峰 " + peak.ToString("N0") + "）";
            return s;
        }

        static string GroupLabel(string sub)
        {
            if (sub == "clan") return "氏族";
            if (sub == "religion") return "宗教";
            if (sub == "culture") return "文化";
            if (sub == "language") return "语言";
            if (sub == "army") return "军队";
            if (sub == "alliance") return "联盟";
            return "群体";
        }

        // 人物志的栏目（参照原版「有趣的生物」指标 + 史书体例裁成几类）
        static readonly string[] BioCatKeys = { "", "king", "leader", "warrior", "strong", "longevity", "wealthy", "fertile", "renowned", "miracle" };
        static readonly string[] BioCatLabels = { "全 部", "国 王", "领 袖", "勇 士", "强 者", "长 寿", "富 豪", "多 子", "名 望", "神 眷" };
        static string BioCatName(string key)
        {
            for (int i = 0; i < BioCatKeys.Length; i++) if (BioCatKeys[i] == key) return BioCatLabels[i].Replace(" ", "");
            return "人物";
        }

        // 设置：左分类 + 右内容（设计定稿 §11）
        // 2026-12-18：左栏/按钮宽度全部按译文实测，右栏定宽 + 滚动条常显，修外文溢出与折行叠字。
        void DrawSettings()
        {
            GUILayout.BeginHorizontal();

            // 左栏宽度按分组名实测（俄文 «Дополнительно и совместимость» 曾超出写死的 182px 被截断）
            float cfgW = Mathf.Max(104f, _fs * 7.4f);
            for (int i = 0; i < Chronicler.CfgGroupNames.Length; i++)
                cfgW = Mathf.Max(cfgW, TextW(_navOn, "▸ " + I18n.T(Chronicler.CfgGroupNames[i])) + _fs * 1.2f + 8f);
            cfgW = Mathf.Clamp(cfgW, 104f, 280f);

            // 右栏定宽（扣掉左栏与间隔；内宽按窗口宽减 28px 余量，避免把 GUILayout.Window 撑大）
            float rightColW = Mathf.Max(240f, Mathf.Max(300f, _rect.width - 28f) - cfgW - 8f);
            float colW = Mathf.Max(200f, rightColW - 20f);
            // 中文显示完整词；英/俄文用简称，宽度按当前语言三态最大值实测，避免俄文长词溢出。
            float scopeW = ScopeButtonWidth();

            GUILayout.BeginVertical(GUILayout.Width(cfgW));
            for (int i = 0; i < Chronicler.CfgGroupNames.Length; i++)
            {
                bool on = _cfgGroup == i;
                if (L.Button((on ? "▸ " : "") + Chronicler.CfgGroupNames[i],
                                     on ? _navOn : _navOff,
                                     GUILayout.Height(RowH(11)), GUILayout.Width(cfgW - 2f)))
                    _cfgGroup = i;
            }
            GUILayout.EndVertical();
            GUILayout.Space(8f);   // 左右栏间隔，避免外文长标签压到右栏

            GUILayout.BeginVertical(GUILayout.Width(rightColW));
            // 纵向滚动条常显：宽度不再随条目多少变化，折行标签在 Layout / Repaint 高度一致（否则会叠字）
            _scrollBody = GUILayout.BeginScrollView(_scrollBody, false, true,
                GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));
            L.Label("世界：" + (string.IsNullOrEmpty(GameBridge.WorldName) ? "—" : GameBridge.WorldName), _meta, GUILayout.Width(colW));
            L.Label("时间：" + (GameBridge.Year < 0 ? "—" : "第 " + GameBridge.Year + " 年 ") +
                            (GameBridge.Month >= 1 ? "第 " + GameBridge.Month + " 月" : ""), _meta, GUILayout.Width(colW));
            L.Label("状态：" + Chronicler.StatusLine() + " · 已录 " + Chronicler.Recorded + " 条", _meta, GUILayout.Width(colW));
            GUILayout.Space(6);

            GUILayout.BeginHorizontal();
            float profileW = Mathf.Max(150f, TextW(_setBtn, I18n.T("读取／保存设置")) + 24f);
            if (L.Button("读取／保存设置", _setBtn, GUILayout.Width(profileW), GUILayout.Height(RowH(9))))
                OpenProfiles();
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            L.Label(ScopeHelpText(), _meta, GUILayout.Width(colW));
            GUILayout.Space(6);

            if (_cfgGroup == 0)
            {
                L.Label("记录类别（只影响新条目，旧书不改）", _h1, GUILayout.Width(colW));
                // 类别开关两列排：每项 = 开关（图标+文字，实测宽）+ 作用域按钮；本行放不下就换行
                int j = 0, nCat = Chronicler.CatKeys.Length;
                while (j < nCat)
                {
                    GUILayout.BeginHorizontal();
                    float used = 0f;
                    for (int col = 0; col < 2 && j < nCat; )
                    {
                        string key = Chronicler.CatKeys[j];
                        string label = Chronicler.CatLabels[j];
                        float tw = Mathf.Max(_fs * 5f, TextW(_toggle, I18n.T(" " + label)) + 26f);
                        tw = Mathf.Min(tw, Mathf.Max(_fs * 5f, colW - scopeW - 10f));
                        float need = tw + scopeW + 4f;
                        if (used > 0f && used + need > colW - 4f) break;
                        bool on = Chronicler.CatEnabled(key);
                        bool now = L.Toggle(on, " " + label, _toggle, GUILayout.Width(tw), GUILayout.Height(RowH(6)));
                        if (now != on) Chronicler.SetCatEnabled(key, now);
                        if (L.Button(ScopeMark(key), _setBtn, GUILayout.Width(scopeW), GUILayout.Height(RowH(6))))
                            Chronicler.ToggleCfgScope(key);
                        used += need;
                        j++;
                        col++;
                    }
                    GUILayout.EndHorizontal();
                }
                float allW = Mathf.Max(72f, TextW(_setBtn, I18n.T("全部开启")) + 20f);
                if (L.Button("全部开启", _setBtn, GUILayout.Width(allW), GUILayout.Height(RowH(8))))
                    for (int i = 0; i < Chronicler.CatKeys.Length; i++)
                        Chronicler.SetCatEnabled(Chronicler.CatKeys[i], true);
            }

            for (int i = 0; i < Chronicler.Defs.Length; i++)
            {
                Chronicler.SettingDef d = Chronicler.Defs[i];
                if (d.Group != _cfgGroup) continue;
                GUILayout.BeginHorizontal();
                if (d.Kind == Chronicler.CfgKind.Bool)
                {
                    string bt = " " + d.Label;
                    float tw = Mathf.Max(_fs * 5f, TextW(_toggle, I18n.T(bt)) + 26f);
                    tw = Mathf.Min(tw, Mathf.Max(_fs * 5f, colW - scopeW - 12f));
                    bool on = Chronicler.CfgBool(d.Key);
                    bool now = L.Toggle(on, bt, _toggle, GUILayout.Width(tw), GUILayout.Height(RowH(6)));
                    if (now != on) Chronicler.SetCfg(d.Key, now ? "true" : "false", false);
                }
                else if (d.Kind == Chronicler.CfgKind.Int)
                {
                    string it = d.Label + "：" + Chronicler.CfgInt(d.Key);
                    float lw = Mathf.Min(TextW(_meta, I18n.T(it)) + 8f, Mathf.Max(_fs * 6f, colW - 2f * 30f - scopeW - 24f));
                    L.Label(it, _meta, GUILayout.Width(lw));
                    if (L.Button("−", _setBtn, GUILayout.Width(30), GUILayout.Height(RowH(6))))
                        Chronicler.SetCfg(d.Key, (Chronicler.CfgInt(d.Key) - 1).ToString(), false);
                    if (L.Button("＋", _setBtn, GUILayout.Width(30), GUILayout.Height(RowH(6))))
                        Chronicler.SetCfg(d.Key, (Chronicler.CfgInt(d.Key) + 1).ToString(), false);
                }
                else if (d.Key == "archive_manage")
                {
                    string dB = I18n.T("导出"), aB = I18n.T("归档"), dH = Chronicler.DiscardHint();
                    float bwE = Mathf.Max(56f, TextW(_setBtn, dB) + 18f);
                    float bwA = Mathf.Max(56f, TextW(_setBtn, aB) + 18f);
                    float bwD = Mathf.Max(88f, TextW(_setBtn, I18n.T(dH)) + 18f);
                    float mw = Mathf.Clamp(TextW(_meta, I18n.T("编年史管理：")) + 8f, 60f,
                                           Mathf.Max(60f, colW - bwE - bwA - bwD - scopeW - 24f));
                    L.Label("编年史管理：", _meta, GUILayout.Width(mw));
                    if (L.Button("导出", _setBtn, GUILayout.Width(bwE), GUILayout.Height(RowH(8)))) Chronicler.ExportCurrent();
                    if (L.Button("归档", _setBtn, GUILayout.Width(bwA), GUILayout.Height(RowH(8)))) Chronicler.ArchiveCurrent();
                    if (L.Button(dH, _setBtn, GUILayout.Width(bwD), GUILayout.Height(RowH(8)))) Chronicler.DiscardCurrent();
                }
                else if (d.Options != null && d.Options.Length > 0)
                {
                    string ot = d.Label + "：" + Chronicler.CfgText(d.Key) + "（点一下换）";
                    float bw = Mathf.Min(colW - scopeW - 12f, Mathf.Max(_fs * 8f, TextW(_setBtn, I18n.T(ot)) + 22f));
                    if (L.Button(ot, _setBtn, GUILayout.Width(bw), GUILayout.Height(RowH(8))))
                    {
                        string scope;
                        Chronicler.CfgOptionNext(d.Key, out scope);
                    }
                }
                else
                {
                    string pt = d.Label + "：" + Chronicler.CfgText(d.Key);
                    float lw = Mathf.Min(TextW(_meta, I18n.T(pt)) + 8f, Mathf.Max(_fs * 6f, colW - scopeW - 14f));
                    L.Label(pt, _meta, GUILayout.Width(lw));
                }
                if (L.Button(ScopeMark(d.Key), _setBtn, GUILayout.Width(scopeW), GUILayout.Height(RowH(6)))) Chronicler.ToggleCfgScope(d.Key);
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(8);
            L.Label("体检：" + Chronicler.ProbeLine(), _meta, GUILayout.Width(colW));
            // 上次自检结论（文案已是当前语言：直接用 GUILayout.Label，不要再过 I18n.T）
            if (SelfTest.Last != null)
                GUILayout.Label(SelfTest.LastLine(SelfTest.Last), _meta, GUILayout.Width(colW));
            // 「立即刷写」的回执（已是当前语言，直接用 GUILayout.Label，不要再过 I18n.T）。
            // 放在按钮行**上面**：滚动条本来停在底部，回执若加在按钮下面会被挤到视口外看不见。
            string flushNote = Chronicler.FlushNote;
            if (!string.IsNullOrEmpty(flushNote))
                GUILayout.Label(flushNote, _meta, GUILayout.Width(colW));
            // 底部按钮：宽度按译文实测，放不下就换行（俄文长按钮曾互相压字）
            string[] actLbls = { "立即刷写", "打开目录", "自检", "复位", "导出清单",
                                 _cfgResetArm ? "恢复初始设置（再点一次确认）" : "恢复初始设置" };
            GUILayout.BeginHorizontal();
            float usedW = 0f;
            for (int i = 0; i < actLbls.Length; i++)
            {
                // 宽度实测；「再点一次确认」时变长也不得超过右栏（俄文译文长）
                float bw = Mathf.Min(colW, Mathf.Max(52f, TextW(_setBtn, I18n.T(actLbls[i])) + 18f));
                if (usedW > 0f && usedW + bw > colW) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); usedW = 0f; }
                if (L.Button(actLbls[i], _setBtn, GUILayout.Width(bw), GUILayout.Height(RowH(8))))
                {
                    if (i == 0) { _cfgResetArm = false; Chronicler.FlushNow(); }
                    else if (i == 1) { _cfgResetArm = false; OpenDir(); }
                    else if (i == 2) { _cfgResetArm = false; ReCheck(); }
                    else if (i == 3) { _cfgResetArm = false; ResetPos(); }
                    else if (i == 4) { _cfgResetArm = false; GameDumper.DumpAll(); }
                    else if (i == 5)
                    {
                        if (!_cfgResetArm) _cfgResetArm = true;
                        else
                        {
                            _cfgResetArm = false;
                            Chronicler.ResetAllCfg();
                        }
                    }
                }
                usedW += bw + 4f;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        static string ScopeMark(string key)
        {
            return ScopeShort(Chronicler.CfgScope(key));
        }

        static string ScopeShort(string scope)
        {
            bool world = scope == "本世界";
            bool global = scope == "全局";
            if (I18n.Current == I18n.Lang.En)
                return world ? "World" : global ? "Global" : "Def";
            if (I18n.Current == I18n.Lang.Ru)
                return world ? "Мир" : global ? "Глоб." : "Умолч.";
            return world ? "本世界" : global ? "全局" : "默认";
        }

        float ScopeButtonWidth()
        {
            string[] all;
            if (I18n.Current == I18n.Lang.En) all = new[] { "World", "Global", "Def" };
            else if (I18n.Current == I18n.Lang.Ru) all = new[] { "Мир", "Глоб.", "Умолч." };
            else all = new[] { "本世界", "全局", "默认" };

            float w = _fs * 3.4f;
            for (int i = 0; i < all.Length; i++)
                w = Mathf.Max(w, TextW(_setBtn, all[i]) + 20f);
            return w;
        }

        static string ScopeHelpText()
        {
            if (I18n.Current == I18n.Lang.En)
                return "Tag = save location: Def is built-in, Global is shared by all worlds, World applies only here. " +
                       "Priority: World > Global > Def. Only one value is active; click the tag to toggle this-world override.";
            if (I18n.Current == I18n.Lang.Ru)
                return "Метка = место сохранения: Умолч. — значение мода, Глоб. — для всех миров, Мир — только для этого мира. " +
                       "Приоритет: Мир > Глоб. > Умолч. Активно одно значение; клик по метке включает/снимает override мира.";
            return "右侧标签是设置的保存位置：默认＝内置值，全局＝所有世界共用，本世界＝只对当前世界生效。" +
                   "优先级：本世界 ＞ 全局 ＞ 默认，每项只取一个生效值。" +
                   "点标签可在本世界覆盖与全局/默认之间切换。";
        }

        // ---------- 设置槽位 ----------

        void OpenProfiles()
        {
            _showProfiles = true;
            _dlgMode = "";
            _dlgSlot = -1;
            _profileMsg = "";
            _dlgMsg = "";
            EnsureProfileRects();
        }

        void EnsureProfileRects()
        {
            float w = Mathf.Clamp(520f, 360f, Mathf.Max(360f, Screen.width - 40f));
            float h = Mathf.Clamp(330f, 260f, Mathf.Max(260f, Screen.height - 40f));
            if (_profileRect.x < 0f || _profileRect.y < 0f)
                _profileRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.42f, w, h);
            _profileRect.width = w;
            _profileRect.height = h;
            _profileRect.x = Mathf.Clamp(_profileRect.x, 0f, Mathf.Max(0f, Screen.width - w));
            _profileRect.y = Mathf.Clamp(_profileRect.y, 0f, Mathf.Max(0f, Screen.height - h));
        }

        void DrawProfilesWindow(int id)
        {
            EnsureStyles();
            try { GUI.DrawTexture(new Rect(0f, 0f, _profileRect.width, _profileRect.height), _texPanel, ScaleMode.StretchToFill); } catch { }

            bool dialogOpen = _dlgMode.Length > 0;
            bool savedEnabled = GUI.enabled;
            // 确认层打开时禁用下层所有控件。不能用全屏透明 Button 拦截点击：
            // 它会先于确认卡片按钮处理鼠标事件，把“确定/取消/删除”全部吃掉。
            GUI.enabled = !dialogOpen;

            float titleH = RowH(16);
            GUI.Label(new Rect(12f, 6f, _profileRect.width - 50f, titleH), I18n.T("读取／保存设置"), _h2);
            Rect xR = new Rect(_profileRect.width - 32f, 5f, 26f, titleH - 4f);
            if (GUI.Button(xR, "✕", _closeBtn))
            {
                _showProfiles = false;
                _dlgMode = "";
            }

            GUILayout.BeginArea(new Rect(12f, titleH + 10f, _profileRect.width - 24f, _profileRect.height - titleH - 22f));
            L.Label("三个槽位各存一份设置（全局＋本世界）；读取会覆盖尚未保存的更改。", _meta);
            GUILayout.Space(8f);

            for (int i = 0; i < Chronicler.SettingSlotCount; i++)
            {
                bool exists = Chronicler.SettingSlotExists(i);
                string nm = exists ? Chronicler.SettingSlotName(i) : "空槽位";
                GUILayout.BeginHorizontal();
                L.Label((i + 1) + ". " + nm, _card, GUILayout.MinWidth(150f), GUILayout.ExpandWidth(true), GUILayout.Height(RowH(10)));

                float bw = Mathf.Max(52f,
                    Mathf.Max(TextW(_setBtn, I18n.T("读取")),
                              Mathf.Max(TextW(_setBtn, I18n.T("保存")), TextW(_setBtn, I18n.T("删除")))) + 16f);
                float renameW = Mathf.Max(52f, TextW(_setBtn, I18n.T("重命名")) + 16f);
                if (L.Button("读取", _setBtn, GUILayout.Width(bw), GUILayout.Height(RowH(9))))
                    AskDialog("load", i, "");
                if (L.Button("保存", _setBtn, GUILayout.Width(bw), GUILayout.Height(RowH(9))))
                {
                    if (exists) AskDialog("overwrite", i, nm);
                    else
                    {
                        bool ok = Chronicler.SaveSettingSlot(i, "方案 " + (i + 1));
                        _profileMsg = ok ? "已保存到槽位 " + (i + 1) : "保存失败";
                    }
                }
                if (L.Button("重命名", _setBtn, GUILayout.Width(renameW), GUILayout.Height(RowH(9))))
                    AskDialog("rename", i, nm);
                if (L.Button("删除", _setBtn, GUILayout.Width(bw), GUILayout.Height(RowH(9))))
                    AskDialog("delete", i, nm);
                GUILayout.EndHorizontal();
                GUILayout.Space(5f);
            }

            GUILayout.FlexibleSpace();
            if (string.IsNullOrEmpty(_dlgMode) && !string.IsNullOrEmpty(_profileMsg))
                L.Label(_profileMsg, _meta);
            GUILayout.EndArea();
            GUI.enabled = savedEnabled;

            if (dialogOpen) DrawProfileDialog();

            if (!dialogOpen)
                GUI.DragWindow(new Rect(0f, 0f, _profileRect.width - 40f, titleH + 4f));
        }

        void AskDialog(string mode, int slot, string input)
        {
            _dlgMode = mode;
            _dlgSlot = slot;
            _dlgInput = input ?? "";
            _dlgMsg = "";
        }

        // 确认/输入层直接画在槽位窗口内。不要在这里再开 GUI.ModalWindow：
        // 嵌套模态窗口会让外层按钮在部分 Unity 版本中看起来“点了没反应”。
        void DrawProfileDialog()
        {
            EnsureStyles();

            float pw = _profileRect.width;
            float ph = _profileRect.height;
            bool needInput = _dlgMode == "rename";
            float w = Mathf.Min(430f, pw - 24f);
            float h = needInput ? 224f : 196f;
            Rect box = new Rect((pw - w) * 0.5f, Mathf.Max(18f, (ph - h) * 0.42f), w, h);

            // 只画暗色遮罩，不放置会吞事件的全屏按钮；下层控件已通过 GUI.enabled=false 禁用。
            GUI.DrawTexture(new Rect(0f, 0f, pw, ph), _texDim, ScaleMode.StretchToFill);
            GUI.DrawTexture(box, _texPanel, ScaleMode.StretchToFill);

            string title = "确认";
            string body = "";
            if (_dlgMode == "load")
            {
                title = "读取设置";
                body = "确定读取槽位「" + Chronicler.SettingSlotName(_dlgSlot) + "」吗？当前未保存的设置会被覆盖。";
            }
            else if (_dlgMode == "overwrite")
            {
                title = "覆盖保存";
                body = "槽位「" + _dlgInput + "」已有设置，确定覆盖吗？";
            }
            else if (_dlgMode == "rename")
            {
                title = "重命名槽位";
                body = "请输入新的槽位名称：";
            }
            else if (_dlgMode == "delete")
            {
                title = "删除槽位";
                body = "确定删除槽位「" + Chronicler.SettingSlotName(_dlgSlot) + "」吗？此操作不可撤销。";
            }

            float titleH = RowH(15);
            GUI.Label(new Rect(box.x + 12f, box.y + 7f, box.width - 50f, titleH), title, _h2);
            if (GUI.Button(new Rect(box.xMax - 32f, box.y + 6f, 26f, titleH - 2f), "✕", _closeBtn))
                CloseDialog();

            float contentH = box.height - titleH - 78f;
            GUILayout.BeginArea(new Rect(box.x + 14f, box.y + titleH + 12f, box.width - 28f, contentH));
            L.Label(body, _meta, GUILayout.Width(box.width - 32f));
            if (needInput)
            {
                GUILayout.Space(8f);
                _dlgInput = GUILayout.TextField(_dlgInput ?? "", _field,
                    GUILayout.Width(box.width - 36f), GUILayout.Height(RowH(9)));
            }
            if (!string.IsNullOrEmpty(_dlgMsg))
            {
                GUILayout.Space(6f);
                L.Label(_dlgMsg, _meta, GUILayout.Width(box.width - 32f));
            }
            GUILayout.EndArea();

            string okText = _dlgMode == "delete" ? "删除" : "确定";
            float btnW = Mathf.Max(76f,
                Mathf.Max(TextW(_setBtn, I18n.T("取消")), TextW(_setBtn, I18n.T(okText))) + 20f);
            float btnH = RowH(11);
            float by = box.yMax - btnH - 14f;
            if (GUI.Button(new Rect(box.xMax - btnW * 2 - 24f, by, btnW, btnH), I18n.T("取消"), _setBtn))
                CloseDialog();

            if (GUI.Button(new Rect(box.xMax - btnW - 12f, by, btnW, btnH), I18n.T(okText), _setBtn))
                ConfirmDialog();
        }

        void CloseDialog()
        {
            _dlgMode = "";
            _dlgSlot = -1;
            _dlgInput = "";
            _dlgMsg = "";
        }

        void ConfirmDialog()
        {
            int i = _dlgSlot;
            bool ok;
            if (_dlgMode == "load")
            {
                string msg;
                ok = Chronicler.LoadSettingSlot(i, out msg);
                _profileMsg = ok ? "已读取槽位 " + (i + 1) + (string.IsNullOrEmpty(msg) ? "" : "（" + msg + "）") : "读取失败：" + msg;
                if (ok) CloseDialog();
                else _dlgMsg = _profileMsg;
            }
            else if (_dlgMode == "overwrite")
            {
                ok = Chronicler.SaveSettingSlot(i, Chronicler.SettingSlotName(i));
                _profileMsg = ok ? "已覆盖槽位 " + (i + 1) : "保存失败";
                if (ok) CloseDialog();
                else _dlgMsg = _profileMsg;
            }
            else if (_dlgMode == "rename")
            {
                if (string.IsNullOrWhiteSpace(_dlgInput))
                {
                    _dlgMsg = "名称不能为空。";
                    return;
                }
                ok = Chronicler.RenameSettingSlot(i, _dlgInput.Trim());
                _profileMsg = ok ? "已重命名槽位 " + (i + 1) : "重命名失败";
                if (ok) CloseDialog();
                else _dlgMsg = _profileMsg;
            }
            else if (_dlgMode == "delete")
            {
                ok = Chronicler.DeleteSettingSlot(i);
                _profileMsg = ok ? "已删除槽位 " + (i + 1) : "删除失败";
                if (ok) CloseDialog();
                else _dlgMsg = _profileMsg;
            }
            else CloseDialog();
        }

        void OpenDir()
        {
            try
            {
                string d = string.IsNullOrEmpty(Chronicler.LineDir) ? Chronicler.RootDir : Chronicler.LineDir;
                if (Directory.Exists(d)) Process.Start("explorer.exe", d);
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[ChronicleClaw] open dir: " + e.Message); }
        }

        // ---------- 自检（2026-12-21 重做：旧版只往 _selfcheck.txt 追加一行、界面没反馈） ----------

        void ReCheck()
        {
            try
            {
                SelfTest.RunManual();
                _showSelfCheck = true;
                EnsureSelfCheckRect();
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[ChronicleClaw] selfcheck: " + e); }
        }

        void EnsureSelfCheckRect()
        {
            float w = Mathf.Clamp(660f, 420f, Mathf.Max(420f, Screen.width - 40f));
            float h = Mathf.Clamp(580f, 320f, Mathf.Max(320f, Screen.height - 40f));
            if (_selfCheckRect.x < 0f || _selfCheckRect.y < 0f)
                _selfCheckRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.45f, w, h);
            _selfCheckRect.width = w;
            _selfCheckRect.height = h;
            _selfCheckRect.x = Mathf.Clamp(_selfCheckRect.x, 0f, Mathf.Max(0f, Screen.width - w));
            _selfCheckRect.y = Mathf.Clamp(_selfCheckRect.y, 0f, Mathf.Max(0f, Screen.height - h));
        }

        void DrawSelfCheckWindow(int id)
        {
            EnsureStyles();
            float w = _selfCheckRect.width, h = _selfCheckRect.height;
            try { GUI.DrawTexture(new Rect(0f, 0f, w, h), _texPanel, ScaleMode.StretchToFill); } catch { }

            float titleH = RowH(16);
            GUI.Label(new Rect(12f, 6f, w - 50f, titleH), I18n.T("自检结果"), _h2);
            if (GUI.Button(new Rect(w - 32f, 5f, 26f, titleH - 4f), "✕", _closeBtn))
            {
                _showSelfCheck = false;
                return;
            }

            SelfTest.Report r = SelfTest.Last;
            float cw = Mathf.Max(200f, w - 62f);
            GUILayout.BeginArea(new Rect(12f, titleH + 10f, w - 24f, h - titleH - 20f));

            if (r == null)
            {
                GUILayout.Label(SelfTest.NoReportLine(), _meta, GUILayout.Width(cw));
            }
            else
            {
                // 自检文案已按当前语言生成（且带 rich text 颜色）：直接 GUILayout.Label，不要过 I18n.T
                GUILayout.Label(SelfTest.RichSummary(r), _scLine, GUILayout.Width(cw));
                GUILayout.Label(SelfTest.HeaderLine(r), _meta, GUILayout.Width(cw));
                GUILayout.Space(4f);
                GUILayout.Label("", _sep, GUILayout.Height(1f));

                _selfCheckScroll = GUILayout.BeginScrollView(_selfCheckScroll, false, true,
                    GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.ExpandHeight(true));
                for (int si = 0; si < r.sections.Count; si++)
                {
                    SelfTest.Section sec = r.sections[si];
                    GUILayout.Space(si == 0 ? 2f : 8f);
                    GUILayout.Label(sec.title, _h2, GUILayout.Width(cw));
                    for (int i = 0; i < sec.rows.Count; i++)
                        GUILayout.Label(SelfTest.RichRow(sec.rows[i]), _scLine, GUILayout.Width(cw));
                }
                GUILayout.EndScrollView();

                GUILayout.Space(2f);
                GUILayout.Label("", _sep, GUILayout.Height(1f));
                GUILayout.Label(SelfTest.FileLine(r), _meta, GUILayout.Width(cw));
            }

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (L.Button("再检一次", _setBtn, GUILayout.Height(RowH(10)), GUILayout.MinWidth(84f))) _scRerun = true;
            if (L.Button("打开目录", _setBtn, GUILayout.Height(RowH(10)), GUILayout.MinWidth(84f))) OpenDir();
            if (L.Button("关闭", _setBtn, GUILayout.Height(RowH(10)), GUILayout.MinWidth(64f))) _showSelfCheck = false;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            GUI.DragWindow(new Rect(0f, 0f, w - 40f, titleH + 4f));
        }

        void ResetPos()
        {
            _btn = new Rect(-1f, -1f, 86f, 116f);
            _rect = new Rect(-1f, -1f, WinW, WinH);
            EnsureRects();
            SaveUi();
        }
    }
}
