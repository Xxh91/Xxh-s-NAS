// 黑神话·像素版 (PC 1.0) 内置修改器
// BepInEx 5.4.x / Unity 2021.3 Mono / 64 位
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace WukongPixelTrainer
{
    [BepInPlugin("dsh.wukong.pixel.trainer", "Wukong Pixel Trainer", "1.0.0")]
    public class TrainerPlugin : BaseUnityPlugin
    {
        public static TrainerPlugin Instance;
        public static ManualLogSource Log;

        // 开关状态（Harmony 补丁读取）
        public static bool GodMode;
        public static bool InfHp;
        public static bool InfMp;
        public static bool InfSp;
        public static bool InfWine;
        public static bool TenXAtk;
        public static bool ThreeOrbs;
        public static bool TenXSpeed;
        public static bool OneHit;
        public static float AtkMult = 1f;
        public static float ExpMult = 1f;
        public static float GameSpeed = 1f;

        void Awake()
        {
            Instance = this;
            Log = Logger;

            var h = new Harmony("dsh.wukong.pixel.trainer");
            Patch(h, typeof(Player_StateData), "_攻击力", MethodType.Getter, "AtkPostfix", null);
            Patch(h, typeof(Player_StateData), "F_增加经验", MethodType.Normal, null, "ExpPrefix");

            SceneManager.sceneLoaded += OnSceneLoaded;
            Log.LogInfo("Wukong Pixel Trainer ready. F1 = 面板");
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (TrainerOverlay.Instance == null) TrainerOverlay.Create();
        }

        void Patch(Harmony h, Type type, string name, MethodType mt, string postfix, string prefix)
        {
            try
            {
                MethodBase target = (mt == MethodType.Getter)
                    ? AccessTools.PropertyGetter(type, name)
                    : AccessTools.Method(type, name);
                if (target == null) { Log.LogWarning("patch target missing: " + type.Name + "." + name); return; }
                HarmonyMethod pre = prefix == null ? null : new HarmonyMethod(typeof(Patches).GetMethod(prefix, BindingFlags.Static | BindingFlags.Public));
                HarmonyMethod post = postfix == null ? null : new HarmonyMethod(typeof(Patches).GetMethod(postfix, BindingFlags.Static | BindingFlags.Public));
                h.Patch(target, pre, post);
            }
            catch (Exception e) { Log.LogError("patch failed " + name + ": " + e.Message); }
        }
    }

    public class TrainerOverlay : MonoBehaviour
    {
        public static TrainerOverlay Instance;

        // ---------- 状态 ----------
        bool _visible = true;
        Rect _win = new Rect(12f, 12f, 386f, 700f);
        bool _dragging;
        Vector2 _dragOffset;
        int _activeSlider = -1;
        float _scale = 1f;
        Vector2 _mouse;
        bool _clicked, _mouseDown, _mouseHeld;
        bool _uiBlockApplied;

        PlayerController _pc;
        float _nextFind;
        float _nextTick;
        float _nextBridge;
        int _errCount;

        Texture2D _tex;
        Font _font;
        GUIStyle _title, _tag, _label, _small, _val, _btn, _footer, _hint, _section;

        static readonly Color C_BG = new Color(0.055f, 0.048f, 0.045f, 0.95f);
        static readonly Color C_HEAD = new Color(0.11f, 0.085f, 0.07f, 0.99f);
        static readonly Color C_ROW = new Color(1f, 1f, 1f, 0.035f);
        static readonly Color C_ROW_HOVER = new Color(1f, 0.82f, 0.45f, 0.10f);
        static readonly Color C_GOLD = new Color(0.96f, 0.75f, 0.34f, 1f);
        static readonly Color C_TEXT = new Color(0.94f, 0.89f, 0.81f, 1f);
        static readonly Color C_DIM = new Color(0.62f, 0.56f, 0.50f, 1f);
        static readonly Color C_LINE = new Color(1f, 1f, 1f, 0.075f);
        static readonly Color C_GREEN = new Color(0.40f, 0.86f, 0.58f, 1f);
        static readonly Color C_RED = new Color(0.95f, 0.36f, 0.30f, 1f);
        static readonly Color C_BLUE = new Color(0.36f, 0.66f, 0.96f, 1f);
        static readonly Color C_TRACK = new Color(0f, 0f, 0f, 0.45f);

        static readonly FieldInfo WineMaxField =
            typeof(Player_StateData).GetField("_mMax酒", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void Create()
        {
            var go = new GameObject("WukongPixelTrainerOverlay");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<TrainerOverlay>();
        }

        void Awake()
        {
            Instance = this;
            try
            {
                _font = Font.CreateDynamicFontFromOSFont(
                    new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" }, 20);
            }
            catch { _font = null; }
            if (_font == null)
            {
                try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
                catch { _font = Resources.GetBuiltinResource<Font>("Arial.ttf"); }
            }

            _tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _tex.SetPixel(0, 0, Color.white);
            _tex.Apply();

            _title = MakeStyle(19, C_GOLD, FontStyle.Bold);
            _tag = MakeStyle(9, C_DIM, FontStyle.Bold);
            _label = MakeStyle(13, C_TEXT, FontStyle.Normal);
            _small = MakeStyle(10, C_DIM, FontStyle.Normal);
            _val = MakeStyle(12, C_TEXT, FontStyle.Bold);
            _btn = MakeStyle(12, C_TEXT, FontStyle.Normal);
            _footer = MakeStyle(10, C_DIM, FontStyle.Normal);
            _hint = MakeStyle(10, new Color(0.85f, 0.65f, 0.35f, 0.9f), FontStyle.Normal);
            _section = MakeStyle(9, C_GOLD, FontStyle.Bold);
            _btn.alignment = TextAnchor.MiddleCenter;
            _footer.alignment = TextAnchor.MiddleCenter;
            _hint.alignment = TextAnchor.MiddleCenter;
        }

        GUIStyle MakeStyle(int size, Color c, FontStyle fs)
        {
            var s = new GUIStyle();
            s.font = _font;
            s.fontSize = size;
            s.fontStyle = fs;
            s.normal.textColor = c;
            s.richText = false;
            s.clipping = TextClipping.Overflow;
            return s;
        }

        void OnDestroy()
        {
            Time.timeScale = 1f;
            RestoreGameUI();
        }

        void RestoreGameUI()
        {
            try
            {
                if (_es != null) _es.enabled = true;
            }
            catch { }
            _uiBlockApplied = false;
        }

        EventSystem _es;

        // ================= 逻辑 =================

        void Update()
        {
            try
            {
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.f1Key.wasPressedThisFrame) _visible = !_visible;
                    if (kb.f2Key.wasPressedThisFrame) { TrainerPlugin.GodMode = !TrainerPlugin.GodMode; GameManager._免疫伤害 = TrainerPlugin.GodMode; }
                    if (kb.f3Key.wasPressedThisFrame) TrainerPlugin.InfHp = !TrainerPlugin.InfHp;
                    if (kb.f4Key.wasPressedThisFrame) { TrainerPlugin.TenXAtk = !TrainerPlugin.TenXAtk; GameManager._10倍攻击 = TrainerPlugin.TenXAtk; }
                    if (kb.f5Key.wasPressedThisFrame) { TrainerPlugin.ThreeOrbs = !TrainerPlugin.ThreeOrbs; GameManager._3豆状态 = TrainerPlugin.ThreeOrbs; }
                    if (kb.f6Key.wasPressedThisFrame) TrainerPlugin.OneHit = !TrainerPlugin.OneHit;
                }

                // 与游戏内置开关保持一致
                TrainerPlugin.GodMode = GameManager._免疫伤害;
                TrainerPlugin.TenXAtk = GameManager._10倍攻击;
                TrainerPlugin.ThreeOrbs = GameManager._3豆状态;
                TrainerPlugin.TenXSpeed = GameManager._10倍移速;

                if (!_visible && _uiBlockApplied) RestoreGameUI();

                if (Time.unscaledTime >= _nextFind)
                {
                    _nextFind = Time.unscaledTime + 0.5f;
                    _pc = FindObjectOfType<PlayerController>();
                }

                if (Time.unscaledTime >= _nextTick)
                {
                    _nextTick = Time.unscaledTime + 0.05f;
                    ApplyLocks();
                }

                if (Time.unscaledTime >= _nextBridge)
                {
                    _nextBridge = Time.unscaledTime + 0.15f;
                    Bridge.Tick(_pc);
                }
            }
            catch (Exception e)
            {
                if (_errCount++ < 5) TrainerPlugin.Log.LogError("Update: " + e);
            }
        }

        void ApplyLocks()
        {
            if (GameManager._CanPlay && !GameManager._暂停游戏)
            {
                if (Mathf.Abs(Time.timeScale - TrainerPlugin.GameSpeed) > 0.001f)
                    Time.timeScale = TrainerPlugin.GameSpeed;
            }

            if (_pc == null) return;
            var d = _pc._Data;
            if (d == null) return;

            if (TrainerPlugin.InfHp && d._Curr生命 < d._CurrMax生命 - 0.01f) d._Curr生命 = d._CurrMax生命;
            if (TrainerPlugin.InfMp && d._Curr法力 < d._Max法力 - 0.01f) d._Curr法力 = d._Max法力;
            if (TrainerPlugin.InfSp && d._Curr气力 < d._CurrMax气力 - 0.01f) d._Curr气力 = d._CurrMax气力;
            if (TrainerPlugin.InfWine && WineMaxField != null)
            {
                int max = (int)WineMaxField.GetValue(d);
                if (max > 0 && d._Curr酒 < max) d._Curr酒 = max;
            }
        }

        // ================= 绘制 =================

        int _guiErr;

        void OnGUI()
        {
            if (!_visible) return;
            try { GuiImpl(); }
            catch (Exception e) { if (_guiErr++ < 5) TrainerPlugin.Log.LogError("OnGUI: " + e); }
        }

        void GuiImpl()
        {
            if (Event.current.type != EventType.Repaint) return;

            _scale = Mathf.Clamp(Screen.height / 900f, 0.55f, 2.2f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(_scale, _scale, 1f));

            HandleMouse();
            BlockGameUI();

            float w = _win.width;
            Fill(new Rect(_win.x, _win.y, w, _win.height), C_BG);
            Frame(new Rect(_win.x, _win.y, w, _win.height), C_LINE);

            float x = _win.x;
            float y = _win.y;

            // 标题
            Fill(new Rect(x, y, w, 58f), C_HEAD);
            Fill(new Rect(x, y, 3f, 58f), C_GOLD);
            GUI.Label(new Rect(x + 18f, y + 9f, 250f, 26f), "黑神话 · 像素版", _title);
            GUI.Label(new Rect(x + 19f, y + 36f, 250f, 14f), "PIXEL TRAINER  ·  F1", _tag);
            GUI.Label(new Rect(x + w - 116f, y + 20f, 72f, 16f), _pc == null ? "未进入游戏" : "已连接", _small);

            Rect closeRect = new Rect(x + w - 36f, y + 14f, 22f, 22f);
            Fill(closeRect, closeRect.Contains(_mouse) ? new Color(0.62f, 0.16f, 0.13f, 0.9f) : new Color(1f, 1f, 1f, 0.05f));
            GUI.Label(closeRect, "×", _btn);
            if (_clicked && closeRect.Contains(_mouse)) { _visible = false; RestoreGameUI(); return; }

            // 状态
            y += 58f;
            Fill(new Rect(x, y, w, 92f), new Color(0f, 0f, 0f, 0.22f));
            if (_pc != null && _pc._Data != null)
            {
                var d = _pc._Data;
                Bar(new Rect(x + 16f, y + 14f, w - 32f, 5f), d._Curr生命 / Mathf.Max(1f, d._CurrMax生命), C_RED, "生命", d._Curr生命, d._CurrMax生命);
                Bar(new Rect(x + 16f, y + 40f, w - 32f, 5f), d._Curr法力 / Mathf.Max(1f, d._Max法力), C_BLUE, "法力", d._Curr法力, d._Max法力);
                Bar(new Rect(x + 16f, y + 66f, w - 32f, 5f), d._Curr气力 / Mathf.Max(1f, d._CurrMax气力), C_GREEN, "气力", d._Curr气力, d._CurrMax气力);
            }
            else
            {
                GUI.Label(new Rect(x + 16f, y + 34f, w - 32f, 20f), "进入游戏后自动读取角色数据", _small);
            }

            y += 100f;
            y = Section(x, y, w, "战 斗");
            y = Toggle(x, y, w, "无敌模式", "F2", TrainerPlugin.GodMode, delegate (bool v) { TrainerPlugin.GodMode = v; GameManager._免疫伤害 = v; });
            y = Toggle(x, y, w, "无限生命", "F3", TrainerPlugin.InfHp, delegate (bool v) { TrainerPlugin.InfHp = v; });
            y = Toggle(x, y, w, "一击必杀", "F6", TrainerPlugin.OneHit, delegate (bool v) { TrainerPlugin.OneHit = v; });
            y = Toggle(x, y, w, "十倍攻击（内置）", "F4", TrainerPlugin.TenXAtk, delegate (bool v) { TrainerPlugin.TenXAtk = v; GameManager._10倍攻击 = v; });
            y = Slider(x, y, w, 0, "攻击倍率", TrainerPlugin.AtkMult, 1f, 100f, "x{0:0}", delegate (float v) { TrainerPlugin.AtkMult = v; });

            y = Section(x, y, w, "身 法");
            y = Toggle(x, y, w, "无限法力", "", TrainerPlugin.InfMp, delegate (bool v) { TrainerPlugin.InfMp = v; });
            y = Toggle(x, y, w, "无限气力", "", TrainerPlugin.InfSp, delegate (bool v) { TrainerPlugin.InfSp = v; });
            y = Toggle(x, y, w, "无限葫芦", "", TrainerPlugin.InfWine, delegate (bool v) { TrainerPlugin.InfWine = v; });
            y = Toggle(x, y, w, "三豆满棍势（内置）", "F5", TrainerPlugin.ThreeOrbs, delegate (bool v) { TrainerPlugin.ThreeOrbs = v; GameManager._3豆状态 = v; });
            y = Toggle(x, y, w, "十倍移速（内置）", "", TrainerPlugin.TenXSpeed, delegate (bool v) { TrainerPlugin.TenXSpeed = v; GameManager._10倍移速 = v; });

            y = Section(x, y, w, "成 长 · 世 界");
            y = Slider(x, y, w, 1, "经验倍率", TrainerPlugin.ExpMult, 1f, 50f, "x{0:0}", delegate (float v) { TrainerPlugin.ExpMult = v; });
            y = Slider(x, y, w, 2, "游戏速度", TrainerPlugin.GameSpeed, 0.2f, 2f, "x{0:0.0}", delegate (float v) { TrainerPlugin.GameSpeed = v; });

            float bw = (w - 44f) / 2f;
            if (Button(new Rect(x + 16f, y + 2f, bw, 30f), "回满状态")) HealAll();
            if (Button(new Rect(x + 28f + bw, y + 2f, bw, 30f), "+10000 经验")) AddExp(10000f);
            y += 38f;
            if (Button(new Rect(x + 16f, y + 2f, bw, 30f), "解锁全部技能")) UnlockAll();
            if (Button(new Rect(x + 28f + bw, y + 2f, bw, 30f), "葫芦拉满")) FillWine();
            y += 44f;

            Fill(new Rect(x, y + 4f, w, 34f), new Color(0f, 0f, 0f, 0.28f));
            Fill(new Rect(x, y + 4f, w, 1f), C_LINE);
            GUI.Label(new Rect(x + 10f, y + 12f, w - 20f, 16f), "F1 收起面板 · 建议在游戏内使用 · 设置即时生效", _hint);
            y += 42f;

            _win.height = y - _win.y - 6f;
            ClampWindow();
        }

        float Section(float x, float y, float w, string name)
        {
            GUI.Label(new Rect(x + 16f, y + 6f, w - 32f, 14f), name, _section);
            Fill(new Rect(x + 16f, y + 22f, w - 32f, 1f), C_LINE);
            return y + 28f;
        }

        float Toggle(float x, float y, float w, string name, string key, bool value, Action<bool> onChange)
        {
            Rect r = new Rect(x + 10f, y, w - 20f, 30f);
            bool hover = r.Contains(_mouse);
            Fill(r, hover ? C_ROW_HOVER : C_ROW);

            GUI.Label(new Rect(r.x + 10f, r.y + 7f, r.width - 100f, 18f), name, _label);
            if (!string.IsNullOrEmpty(key))
                GUI.Label(new Rect(r.x + r.width - 82f, r.y + 9f, 26f, 14f), key, _small);

            float sw = 34f, sh = 16f;
            Rect track = new Rect(r.x + r.width - sw - 8f, r.y + 7f, sw, sh);
            Fill(track, value ? new Color(0.95f, 0.72f, 0.30f, 0.85f) : new Color(1f, 1f, 1f, 0.14f));
            float kx = value ? track.x + sw - sh + 1f : track.x + 1f;
            Fill(new Rect(kx, track.y + 1f, sh - 2f, sh - 2f), value ? new Color(0.09f, 0.07f, 0.05f, 1f) : new Color(0.8f, 0.76f, 0.7f, 1f));

            if (_clicked && r.Contains(_mouse)) onChange(!value);
            return y + 31f;
        }

        float Slider(float x, float y, float w, int id, string name, float value, float min, float max, string fmt, Action<float> onChange)
        {
            Rect r = new Rect(x + 10f, y, w - 20f, 42f);
            Fill(r, r.Contains(_mouse) ? C_ROW_HOVER : C_ROW);
            GUI.Label(new Rect(r.x + 10f, r.y + 5f, 200f, 16f), name, _label);
            GUI.Label(new Rect(r.x + r.width - 110f, r.y + 5f, 100f, 16f), string.Format(fmt, value), _val);
            Rect track = new Rect(r.x + 10f, r.y + 28f, r.width - 20f, 4f);
            Fill(track, C_TRACK);
            float t = Mathf.InverseLerp(min, max, value);
            Fill(new Rect(track.x, track.y, track.width * t, track.height), C_GOLD);
            Fill(new Rect(track.x + track.width * t - 2f, track.y - 4f, 4f, 12f), C_TEXT);

            if (_mouseDown && track.Contains(_mouse)) _activeSlider = id;
            if (_activeSlider == id && _mouseHeld)
            {
                float nt = Mathf.Clamp01((_mouse.x - track.x) / track.width);
                onChange(min + (max - min) * nt);
            }
            if (!_mouseHeld) _activeSlider = -1;
            return y + 44f;
        }

        bool Button(Rect r, string text)
        {
            bool hover = r.Contains(_mouse);
            Fill(r, hover ? new Color(0.96f, 0.75f, 0.34f, 0.20f) : new Color(1f, 1f, 1f, 0.055f));
            Frame(r, hover ? new Color(0.96f, 0.75f, 0.34f, 0.55f) : C_LINE);
            GUI.Label(r, text, _btn);
            return _clicked && r.Contains(_mouse);
        }

        void Bar(Rect track, float t, Color col, string label, float cur, float max)
        {
            t = Mathf.Clamp01(t);
            GUI.Label(new Rect(track.x, track.y - 11f, 60f, 14f), label, _small);
            GUI.Label(new Rect(track.x + track.width - 100f, track.y - 12f, 100f, 14f),
                Mathf.RoundToInt(cur) + " / " + Mathf.RoundToInt(max), _small);
            Fill(new Rect(track.x, track.y, track.width, 5f), new Color(0f, 0f, 0f, 0.55f));
            Fill(new Rect(track.x, track.y, track.width * t, 5f), col);
        }

        void Fill(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _tex);
            GUI.color = old;
        }

        void Frame(Rect r, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, 1f), c);
            Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), c);
            Fill(new Rect(r.x, r.y, 1f, r.height), c);
            Fill(new Rect(r.xMax - 1f, r.y, 1f, r.height), c);
        }

        // ================= 鼠标 / 输入拦截 =================

        void HandleMouse()
        {
            _clicked = false; _mouseDown = false; _mouseHeld = false;
            var m = Mouse.current;
            if (m == null) return;
            Vector2 pos = m.position.ReadValue();
            _mouse = new Vector2(pos.x, Screen.height - pos.y) / _scale;
            _mouseDown = m.leftButton.wasPressedThisFrame;
            _mouseHeld = m.leftButton.isPressed;
            _clicked = _mouseDown;

            Rect head = new Rect(_win.x, _win.y, _win.width, 58f);
            if (_mouseDown && head.Contains(_mouse))
            {
                _dragging = true;
                _dragOffset = _mouse - new Vector2(_win.x, _win.y);
            }
            if (_dragging && _mouseHeld)
            {
                _win.x = _mouse.x - _dragOffset.x;
                _win.y = _mouse.y - _dragOffset.y;
            }
            if (!_mouseHeld) _dragging = false;
        }

        void BlockGameUI()
        {
            try
            {
                if (_es == null) _es = EventSystem.current;
                if (_es == null) return;
                bool block = _win.Contains(_mouse);
                if (block != _uiBlockApplied)
                {
                    _es.enabled = !block;
                    _uiBlockApplied = block;
                }
            }
            catch { }
        }

        void ClampWindow()
        {
            float sw = Screen.width / _scale, sh = Screen.height / _scale;
            _win.x = Mathf.Clamp(_win.x, 0f, Mathf.Max(0f, sw - _win.width));
            _win.y = Mathf.Clamp(_win.y, 0f, Mathf.Max(0f, sh - 80f));
        }

        // ================= 动作 =================

        void HealAll()
        {
            if (_pc == null || _pc._Data == null) return;
            var d = _pc._Data;
            d._Curr生命 = d._CurrMax生命;
            d._Curr法力 = d._Max法力;
            d._Curr气力 = d._CurrMax气力;
        }

        void FillWine()
        {
            if (_pc == null || _pc._Data == null) return;
            _pc._Data._Curr酒 = 999;
        }

        void AddExp(float v)
        {
            if (_pc == null || _pc._Data == null) return;
            _pc._Data.F_增加经验(v);
        }

        void UnlockAll()
        {
            if (_pc == null) return;
            try
            {
                var gm = GameManager.Instance;
                gm.F_解锁_定身术();
                gm.F_解锁_聚形散气();
                gm.F_解锁_身外身法();
                for (int i = 2001; i <= 2004; i++) gm.F_解锁技能_化形(i);
                for (int i = 1005; i <= 1013; i++) gm.F_解锁技能_精魄(i);
                TrainerPlugin.Log.LogInfo("已解锁全部技能");
            }
            catch (Exception e) { TrainerPlugin.Log.LogWarning("unlock: " + e.Message); }
        }
    }

    public static class Patches
    {
        public static void AtkPostfix(ref float __result)
        {
            if (TrainerPlugin.OneHit) { __result *= 99999f; return; }
            if (TrainerPlugin.AtkMult > 1.0001f) __result *= TrainerPlugin.AtkMult;
        }

        public static void ExpPrefix(ref float val)
        {
            if (TrainerPlugin.ExpMult > 1.0001f) val *= TrainerPlugin.ExpMult;
        }
    }

    /// <summary>
    /// 与外部修改器 exe 的通信：exe 写 state.txt，插件读并应用；插件写 status.txt，exe 显示。
    /// </summary>
    public static class Bridge
    {
        public static readonly string Dir = Path.Combine(Paths.ConfigPath, "WukongTrainer");
        public static readonly string StatePath = Path.Combine(Dir, "state.txt");
        public static readonly string StatusPath = Path.Combine(Dir, "status.txt");

        static DateTime _stamp;
        static int _lastSeq = -1;
        static float _nextStatus;

        static string ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static void WriteShared(string path, string text)
        {
            Directory.CreateDirectory(Dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, Encoding.UTF8);
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; }
                catch { File.Delete(path); }
            }
            File.Move(tmp, path);
        }

        public static void Tick(PlayerController pc)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                if (File.Exists(StatePath))
                {
                    var t = File.GetLastWriteTimeUtc(StatePath);
                    if (t != _stamp)
                    {
                        _stamp = t;
                        Apply(ReadShared(StatePath), pc);
                    }
                }
                if (Time.unscaledTime >= _nextStatus)
                {
                    _nextStatus = Time.unscaledTime + 0.4f;
                    WriteStatus(pc);
                }
            }
            catch (Exception e)
            {
                if (TrainerPlugin.Log != null) TrainerPlugin.Log.LogDebug("bridge: " + e.Message);
            }
        }

        static bool Flag(string v) { return v == "1" || v == "true"; }

        static float Num(string v, float def)
        {
            float f;
            return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : def;
        }

        static void Apply(string text, PlayerController pc)
        {
            string cmd = null;
            int seq = -1;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "god": TrainerPlugin.GodMode = Flag(v); GameManager._免疫伤害 = TrainerPlugin.GodMode; break;
                    case "tenxatk": TrainerPlugin.TenXAtk = Flag(v); GameManager._10倍攻击 = TrainerPlugin.TenXAtk; break;
                    case "orbs": TrainerPlugin.ThreeOrbs = Flag(v); GameManager._3豆状态 = TrainerPlugin.ThreeOrbs; break;
                    case "tenxspeed": TrainerPlugin.TenXSpeed = Flag(v); GameManager._10倍移速 = TrainerPlugin.TenXSpeed; break;
                    case "infhp": TrainerPlugin.InfHp = Flag(v); break;
                    case "infmp": TrainerPlugin.InfMp = Flag(v); break;
                    case "infsp": TrainerPlugin.InfSp = Flag(v); break;
                    case "infwine": TrainerPlugin.InfWine = Flag(v); break;
                    case "onehit": TrainerPlugin.OneHit = Flag(v); break;
                    case "atkmult": TrainerPlugin.AtkMult = Num(v, 1f); break;
                    case "expmult": TrainerPlugin.ExpMult = Num(v, 1f); break;
                    case "gamespeed": TrainerPlugin.GameSpeed = Num(v, 1f); break;
                    case "cmdseq": seq = (int)Num(v, -1f); break;
                    case "cmd": cmd = v; break;
                }
            }

            if (seq >= 0 && seq != _lastSeq)
            {
                _lastSeq = seq;
                RunCommand(cmd, pc);
            }
        }

        static void RunCommand(string cmd, PlayerController pc)
        {
            if (pc == null || pc._Data == null) return;
            try
            {
                var d = pc._Data;
                if (cmd == "heal")
                {
                    d._Curr生命 = d._CurrMax生命;
                    d._Curr法力 = d._Max法力;
                    d._Curr气力 = d._CurrMax气力;
                }
                else if (cmd == "exp")
                {
                    d.F_增加经验(10000f);
                }
                else if (cmd == "wine")
                {
                    d._Curr酒 = 999;
                }
                else if (cmd == "unlock")
                {
                    var gm = GameManager.Instance;
                    gm.F_解锁_定身术();
                    gm.F_解锁_聚形散气();
                    gm.F_解锁_身外身法();
                    for (int i = 2001; i <= 2004; i++) gm.F_解锁技能_化形(i);
                    for (int i = 1005; i <= 1013; i++) gm.F_解锁技能_精魄(i);
                }
            }
            catch (Exception e) { TrainerPlugin.Log.LogWarning("cmd " + cmd + ": " + e.Message); }
        }

        static void WriteStatus(PlayerController pc)
        {
            var sb = new StringBuilder();
            sb.AppendLine("ver=1");
            sb.AppendLine("t=" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            if (pc != null && pc._Data != null)
            {
                var d = pc._Data;
                sb.AppendLine("player=1");
                sb.AppendLine("hp=" + d._Curr生命.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("maxhp=" + d._CurrMax生命.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("mp=" + d._Curr法力.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("maxmp=" + d._Max法力.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("sp=" + d._Curr气力.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("maxsp=" + d._CurrMax气力.ToString("0.##", CultureInfo.InvariantCulture));
            }
            else
            {
                sb.AppendLine("player=0");
            }
            sb.AppendLine("god=" + (TrainerPlugin.GodMode ? 1 : 0));
            sb.AppendLine("infhp=" + (TrainerPlugin.InfHp ? 1 : 0));
            sb.AppendLine("infmp=" + (TrainerPlugin.InfMp ? 1 : 0));
            sb.AppendLine("infsp=" + (TrainerPlugin.InfSp ? 1 : 0));
            sb.AppendLine("infwine=" + (TrainerPlugin.InfWine ? 1 : 0));
            sb.AppendLine("tenxatk=" + (TrainerPlugin.TenXAtk ? 1 : 0));
            sb.AppendLine("orbs=" + (TrainerPlugin.ThreeOrbs ? 1 : 0));
            sb.AppendLine("tenxspeed=" + (TrainerPlugin.TenXSpeed ? 1 : 0));
            sb.AppendLine("onehit=" + (TrainerPlugin.OneHit ? 1 : 0));
            sb.AppendLine("atkmult=" + TrainerPlugin.AtkMult.ToString("0.##", CultureInfo.InvariantCulture));
            sb.AppendLine("expmult=" + TrainerPlugin.ExpMult.ToString("0.##", CultureInfo.InvariantCulture));
            sb.AppendLine("gamespeed=" + TrainerPlugin.GameSpeed.ToString("0.##", CultureInfo.InvariantCulture));
            WriteShared(StatusPath, sb.ToString());
        }
    }
}












