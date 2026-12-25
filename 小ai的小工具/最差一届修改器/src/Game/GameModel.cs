using System;
using System.Collections.Generic;
using System.Text;
using NahTrainer.Core;
using NahTrainer.Mono;

namespace WceTrainer
{
    internal struct Vec3
    {
        public float X, Y, Z;
        public float DistanceTo(Vec3 o)
        {
            float dx = X - o.X, dy = Y - o.Y, dz = Z - o.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        public override string ToString() { return string.Format("({0:F1},{1:F1},{2:F1})", X, Y, Z); }
    }

    internal sealed class UnitRef
    {
        public ulong UID;
        public IntPtr Ptr;
        public bool IsLocal;
        public bool IsTeacher;
        public bool IsStudent;
        public Vec3 Pos;
        public override string ToString()
        {
            return string.Format("UID={0} {1}{2}", UID, IsTeacher ? "老师" : (IsStudent ? "学生" : "?"), IsLocal ? "(我)" : "");
        }
    }

    internal sealed class StatusSnapshot
    {
        public bool Attached;
        public bool InGame;
        public string Role = "未进入游戏";
        public bool IsTeacher;
        public bool IsStudent;
        public string StateText = "-";
        public float TimeLeft;
        public float Trick;
        public float Target;
        public int MechanismUses;
        public int Caught;
        public int Students;
        public float Energy = -1f;
        public bool Classing;
        public bool Held;
        public bool FullVersion;
    }

    /// <summary>
    /// 游戏内部对象模型（适配正式版 1.0：UID 变 ulong、配置搬到 cfg.GameSetting / ConfigManager、
    /// 移动速度改成 InputComponent.speedFac；旧的 Demo 结构保留兼容分支）。
    /// </summary>
    internal sealed class GameModel : IDisposable
    {
        private readonly MonoBridge _mb;

        private IntPtr _clsUnitMgr, _clsClsMgr, _clsUnit, _clsSkill, _clsAttrs, _clsRole,
                       _clsUnitTbl, _clsSetting, _clsGameRoot, _clsTransform,
                       _clsTeacherStun, _clsStudentStun, _clsNetMgr,
                       _clsBeCatched, _clsFsm, _clsSkillHandler, _clsRoomMgr,
                       _clsInput, _clsExhaust, _clsConfigMgr, _clsGameSetting, _clsUnitDataNet;

        private int _offLocalPlayer, _offPlayerList;
        private int _offUnitUID, _offUnitIsLocal, _offUnitComps, _offUnitDatas;
        private int _offTrick, _offClassing, _offClassTime, _offCurState, _offMechUses, _offCaught;
        private int _offFreezeCountdown, _offFreezeTrick;
        private int _offEnergy, _offCoolDown, _offInfEnergy, _offPauseEnergy, _offSkillIdx, _offSkillTarget, _offRightNoCd;
        private int _offCurStamina, _offMaxStamina, _offCurWax, _offMaxWax;
        private int _offUnitTable, _offSubType;
        private int _offPos;
        private int _offStuSpeed, _offTeaSpeed, _offJump, _offArrest, _offFocus, _offCall;
        private int _offTStunRemain, _offTStunSlip, _offSStunTime, _offSStunFlag, _offSStunRecover;
        private int _offSettingRef;
        private int _offCatcher, _offCapturingUid;
        private int _offSpeedFac, _offJumpFac, _offExhausted;
        private int _offGsArrestDistance;
        private int _offRoleNetData;
        private int _offNdInvisible, _offNdInvisEndsAt, _offNdSpeedPotion, _offNdShrinkEndsAt;
        private int _offSpdIncrease, _offSpdEndsAt;

        private IntPtr _mAddTrick, _mClassEnd, _mArrest, _mCall, _mFocus, _mIsHost;
        private IntPtr _mClearMounting, _mForceExitState, _mGetSkillHandler, _mReleaseRequest;
        private IntPtr _mGetGameSetting;
        private IntPtr _gameSettingPtr;

        /// <summary>正式版：UID 是 ulong，消息体也变长了。</summary>
        public bool FullVersion { get; private set; }

        public bool Ready { get; private set; }
        public string LastError { get; private set; } = "";

        public GameModel(RemoteProcess rp, string monoDllPath)
        {
            _mb = MonoBridge.Attach(rp, monoDllPath, "mono-2.0-bdwgc.dll");
            if (!_mb.Connect("Assembly-CSharp"))
                throw new InvalidOperationException("进程里找不到 Assembly-CSharp（游戏可能还没进主菜单）。");

            FullVersion = _mb.GetClass("cfg", "Tables") != IntPtr.Zero;

            _clsUnitMgr = _mb.GetClass("", "UnitManager");
            _clsClsMgr = _mb.GetClass("", "ClassroomManager");
            _clsUnit = _mb.GetClass("", "Unit");
            _clsSkill = _mb.GetClass("", "SkillComponent");
            _clsAttrs = _mb.GetClass("", "PlayerAttributesData");
            _clsRole = _mb.GetClass("", "RoleData");
            _clsUnitTbl = _mb.GetClass("cfg", "Unit");
            _clsSetting = _mb.GetClass("", "PlayerSetting");
            _clsGameRoot = _mb.GetClass("", "GameRoot");
            _clsTransform = _mb.GetClass("", "TransformData");
            _clsTeacherStun = _mb.GetClass("", "TeacherStunComponent");
            _clsStudentStun = _mb.GetClass("", "StudentStunComponent");
            _clsNetMgr = _mb.GetClass("", "NetManager");
            _clsBeCatched = _mb.GetClass("", "BeCatchedComponent");
            _clsFsm = _mb.GetClass("", "FsmComponent");
            _clsSkillHandler = _mb.GetClass("", "SkillMessageHandler");
            _clsRoomMgr = _mb.GetClass("", "RoomManager");
            _clsInput = _mb.GetClass("", "InputComponent");
            _clsExhaust = _mb.GetClass("", "TeacherExhaustionComponent");
            _clsConfigMgr = _mb.GetClass("", "ConfigManager");
            _clsGameSetting = _mb.GetClass("cfg", "GameSetting");
            _clsUnitDataNet = _mb.GetClass("", "UnitDataNet");

            _offLocalPlayer = _mb.FieldOffset(_clsUnitMgr, "<localPlayer>k__BackingField");
            _offPlayerList = _mb.FieldOffset(_clsUnitMgr, "playerList");

            _offUnitUID = _mb.FieldOffset(_clsUnit, "<UID>k__BackingField");
            _offUnitIsLocal = _mb.FieldOffset(_clsUnit, "<isLocalPlayer>k__BackingField");
            _offUnitComps = _mb.FieldOffset(_clsUnit, "mCompList");
            _offUnitDatas = _mb.FieldOffset(_clsUnit, "mDataList");

            _offTrick = _mb.FieldOffset(_clsClsMgr, "currentTrickCount");
            _offClassing = _mb.FieldOffset(_clsClsMgr, "classing");
            _offClassTime = _mb.FieldOffset(_clsClsMgr, "classTimeCount");
            _offCurState = _mb.FieldOffset(_clsClsMgr, "curState");
            _offMechUses = _mb.FieldOffset(_clsClsMgr, "<MechanismUses>k__BackingField");
            _offCaught = _mb.FieldOffset(_clsClsMgr, "catchedPlayerList");
            _offFreezeCountdown = _mb.FieldOffset(_clsClsMgr, "<DebugPauseCountdown>k__BackingField");
            _offFreezeTrick = _mb.FieldOffset(_clsClsMgr, "<DebugFreezeTrickCount>k__BackingField");

            _offEnergy = _mb.FieldOffset(_clsSkill, "currentSkillEnergy");
            _offCoolDown = _mb.FieldOffset(_clsSkill, "skillCoolDown");
            _offInfEnergy = _mb.FieldOffset(_clsSkill, "<DebugInfiniteEnergy>k__BackingField");
            _offPauseEnergy = _mb.FieldOffset(_clsSkill, "<PauseAutoEnergyConsume>k__BackingField");
            _offSkillIdx = _mb.FieldOffset(_clsSkill, "_currentSelectSkillIndex");
            _offSkillTarget = _mb.FieldOffset(_clsSkill, "_skillTargetUnit");
            _offRightNoCd = _mb.FieldOffset(_clsSkill, "debugRightSkillNoCooldown");
            if (_offRightNoCd < 0) _offRightNoCd = _mb.FieldOffset(_clsSkill, "<DebugRightSkillNoCooldown>k__BackingField");

            _offCurStamina = _mb.FieldOffset(_clsAttrs, "currentStamina");
            _offMaxStamina = _mb.FieldOffset(_clsAttrs, "maxStamina");
            _offCurWax = _mb.FieldOffset(_clsAttrs, "currentCandleWax");
            _offMaxWax = _mb.FieldOffset(_clsAttrs, "maxCandleWax");

            _offUnitTable = _mb.FieldOffset(_clsRole, "UnitTable");
            _offSubType = _mb.FieldOffset(_clsUnitTbl, "SubType");
            _offRoleNetData = _mb.FieldOffset(_clsRole, "NetData");

            _offPos = _mb.FieldOffset(_clsTransform, "Position");

            _offCatcher = _mb.FieldOffset(_clsBeCatched, "catcher");
            _offCapturingUid = _mb.FieldOffset(_clsBeCatched, "<CapturingTeacherUID>k__BackingField");

            _offStuSpeed = _mb.FieldOffset(_clsSetting, "studentMoveSpeed");
            _offTeaSpeed = _mb.FieldOffset(_clsSetting, "teacherMoveSpeed");
            _offJump = _mb.FieldOffset(_clsSetting, "jumpSpeed");
            _offArrest = _mb.FieldOffset(_clsSetting, "arrestDistance");
            _offFocus = _mb.FieldOffset(_clsSetting, "focusDistance");
            _offCall = _mb.FieldOffset(_clsSetting, "callDistance");

            _offTStunRemain = _mb.FieldOffset(_clsTeacherStun, "remaining");
            _offTStunSlip = _mb.FieldOffset(_clsTeacherStun, "slipping");
            _offSStunTime = _mb.FieldOffset(_clsStudentStun, "stunTime");
            _offSStunFlag = _mb.FieldOffset(_clsStudentStun, "isStuned");
            _offSStunRecover = _mb.FieldOffset(_clsStudentStun, "isRecovery");

            _offSettingRef = _mb.FieldOffset(_clsGameRoot, "playerSetting");

            _offSpeedFac = _mb.FieldOffset(_clsInput, "speedFac");
            _offJumpFac = _mb.FieldOffset(_clsInput, "jumpForceFac");
            _offExhausted = _mb.FieldOffset(_clsExhaust, "exhausted");

            _offGsArrestDistance = _mb.FieldOffset(_clsGameSetting, "TeacherArrestDistance");

            _offNdInvisible = _mb.FieldOffset(_clsUnitDataNet, "IsInvisible");
            _offNdInvisEndsAt = _mb.FieldOffset(_clsUnitDataNet, "InvisibilityPotionEndsAt");
            _offNdSpeedPotion = _mb.FieldOffset(_clsUnitDataNet, "SpeedPotion");
            _offNdShrinkEndsAt = _mb.FieldOffset(_clsUnitDataNet, "ShrinkPotionEndsAt");

            var clsSpeedPotion = _mb.GetClass("", "SpeedPotionState");
            _offSpdIncrease = _mb.FieldOffset(clsSpeedPotion, "SpeedIncrease");
            _offSpdEndsAt = _mb.FieldOffset(clsSpeedPotion, "EndsAt");

            _mAddTrick = _mb.GetMethod(_clsClsMgr, "AddTrickCount", 3);
            if (_mAddTrick == IntPtr.Zero) _mAddTrick = _mb.GetMethod(_clsClsMgr, "AddTrickCount", 2);

            _mClassEnd = _mb.GetMethod(_clsClsMgr, "ClassEnd", 1);
            _mArrest = _mb.GetMethod(_clsSkill, "DealArrestEffect", 0);
            _mCall = _mb.GetMethod(_clsSkill, "DealCallEffect", 0);
            _mFocus = _mb.GetMethod(_clsSkill, "DealFocusEffect", 0);
            _mIsHost = _mb.GetMethod(_clsNetMgr, "IsHost", 0);
            _mClearMounting = _mb.GetMethod(_clsUnit, "ClearMountingPos", 2);
            _mForceExitState = _mb.GetMethod(_clsFsm, "ForceExitState", 0);
            _mGetSkillHandler = _mb.GetMethod(_clsRoomMgr, "GetSkillMessageHandler", 0);
            _mReleaseRequest = _mb.GetMethod(_clsSkillHandler, "OnStudentReleaseMessageRequest", 2);
            _mGetGameSetting = _mb.GetMethod(_clsConfigMgr, "get_GameSetting", 0);

            if (_mGetGameSetting != IntPtr.Zero)
            {
                try
                {
                    _gameSettingPtr = _mb.Invoke(_mGetGameSetting, IntPtr.Zero);
                    if (_mb.LastException != IntPtr.Zero) _gameSettingPtr = IntPtr.Zero;
                }
                catch { _gameSettingPtr = IntPtr.Zero; }
            }

            var missing = new List<string>();
            if (_offLocalPlayer < 0) missing.Add("UnitManager.localPlayer");
            if (_offTrick < 0) missing.Add("ClassroomManager.currentTrickCount");
            if (_offEnergy < 0) missing.Add("SkillComponent.currentSkillEnergy");
            if (_offUnitUID < 0) missing.Add("Unit.UID");
            if (missing.Count > 0)
                throw new InvalidOperationException("字段解析失败：" + string.Join(", ", missing) + "（游戏版本可能变了）");

            Ready = true;
        }

        // ---------------- 基础读写 ----------------

        private bool SameClass(IntPtr obj, IntPtr klass)
        {
            if (obj == IntPtr.Zero) return false;
            try { return _mb.ClassOf(obj) == klass; } catch { return false; }
        }

        private IntPtr ReadPtrAt(IntPtr addr) { try { return _mb.ReadObjectAt(addr); } catch { return IntPtr.Zero; } }
        private float ReadF(IntPtr addr) { try { return _mb.ReadSingleAt(addr); } catch { return 0f; } }
        private double ReadD(IntPtr addr) { try { return _mb.ReadDoubleAt(addr); } catch { return 0; } }
        private int ReadI(IntPtr addr) { try { return _mb.ReadInt32At(addr); } catch { return 0; } }
        private bool ReadB(IntPtr addr) { try { return _mb.ReadBoolAt(addr); } catch { return false; } }

        private ulong ReadU64(IntPtr addr)
        {
            try
            {
                return FullVersion ? (ulong)_mb.ReadInt64At(addr) : (ulong)(uint)_mb.ReadInt32At(addr);
            }
            catch { return 0; }
        }

        private void WriteF(IntPtr addr, float v) { try { _mb.WriteSingleAt(addr, v); } catch { } }
        private void WriteD(IntPtr addr, double v) { try { _mb.WriteDoubleAt(addr, v); } catch { } }
        private void WriteI(IntPtr addr, int v) { try { _mb.WriteInt32At(addr, v); } catch { } }
        private void WriteB(IntPtr addr, bool v) { try { _mb.WriteBoolAt(addr, v); } catch { } }
        private void WritePtrAt(IntPtr addr, IntPtr v) { try { _mb.WriteInt64At(addr, v.ToInt64()); } catch { } }

        private void WriteU64(IntPtr addr, ulong v)
        {
            try
            {
                if (FullVersion) _mb.WriteInt64At(addr, (long)v);
                else _mb.WriteInt32At(addr, (int)v);
            }
            catch { }
        }

        // ---------------- 单例 / 本地玩家 ----------------

        public IntPtr Classroom { get { return _mb.SingletonInstance(_clsClsMgr); } }
        public IntPtr UnitManager { get { return _mb.SingletonInstance(_clsUnitMgr); } }

        public IntPtr LocalUnit
        {
            get
            {
                var um = UnitManager;
                if (um == IntPtr.Zero) return IntPtr.Zero;
                var p = ReadPtrAt(um + _offLocalPlayer);
                return SameClass(p, _clsUnit) ? p : IntPtr.Zero;
            }
        }

        public bool IsHost
        {
            get
            {
                try
                {
                    var nm = _mb.SingletonInstance(_clsNetMgr);
                    if (nm == IntPtr.Zero || _mIsHost == IntPtr.Zero) return false;
                    return _mb.InvokeBool(_mIsHost, nm);
                }
                catch { return false; }
            }
        }

        // ---------------- 类内查找 ----------------

        private IntPtr FindInList(IntPtr unit, int listOffset, IntPtr wantClass, string wantName)
        {
            if (unit == IntPtr.Zero || listOffset < 0) return IntPtr.Zero;
            var list = ReadPtrAt(unit + listOffset);
            if (list == IntPtr.Zero) return IntPtr.Zero;
            int n = _mb.ListCount(list);
            for (int i = 0; i < n && i < 160; i++)
            {
                var el = _mb.ListElement(list, i);
                if (el == IntPtr.Zero) continue;
                if (wantClass != IntPtr.Zero && SameClass(el, wantClass)) return el;
                if (wantName != null)
                {
                    try { if (_mb.ClassName(_mb.ClassOf(el)) == wantName) return el; } catch { }
                }
            }
            return IntPtr.Zero;
        }

        public IntPtr FindData(IntPtr unit, string className) { return FindInList(unit, _offUnitDatas, IntPtr.Zero, className); }
        public IntPtr FindComponent(IntPtr unit, IntPtr klass) { return FindInList(unit, _offUnitComps, klass, null); }

        private int SubTypeOf(IntPtr unit)
        {
            var role = FindData(unit, "RoleData");
            if (role == IntPtr.Zero) return 0;
            var tbl = ReadPtrAt(role + _offUnitTable);
            if (tbl == IntPtr.Zero) return 0;
            return ReadI(tbl + _offSubType);
        }

        private Vec3 PosOf(IntPtr unit)
        {
            var td = FindData(unit, "TransformData");
            if (td == IntPtr.Zero) return default;
            return new Vec3
            {
                X = ReadF(td + _offPos),
                Y = ReadF(td + _offPos + 4),
                Z = ReadF(td + _offPos + 8)
            };
        }

        public UnitRef Describe(IntPtr unit)
        {
            if (!SameClass(unit, _clsUnit)) return null;
            int sub = SubTypeOf(unit);
            return new UnitRef
            {
                Ptr = unit,
                UID = ReadU64(unit + _offUnitUID),
                IsLocal = ReadB(unit + _offUnitIsLocal),
                IsTeacher = sub == 101,
                IsStudent = sub == 201 || sub == 202,
                Pos = PosOf(unit)
            };
        }

        public UnitRef LocalRef
        {
            get { var p = LocalUnit; return p == IntPtr.Zero ? null : Describe(p); }
        }

        public List<UnitRef> Players()
        {
            var res = new List<UnitRef>();
            var um = UnitManager;
            if (um == IntPtr.Zero) return res;
            var list = ReadPtrAt(um + _offPlayerList);
            if (list == IntPtr.Zero) return res;
            int n = _mb.ListCount(list);
            for (int i = 0; i < n && i < 64; i++)
            {
                var r = Describe(_mb.ListElement(list, i));
                if (r != null) res.Add(r);
            }
            return res;
        }

        public List<UnitRef> Students()
        {
            var res = new List<UnitRef>();
            foreach (var p in Players()) if (p.IsStudent) res.Add(p);
            return res;
        }

        public UnitRef Teacher()
        {
            var me = LocalRef;
            if (me != null && me.IsTeacher) return me;
            foreach (var p in Players()) if (p.IsTeacher) return p;
            return null;
        }

        public UnitRef NearestCatchableStudent()
        {
            var t = Teacher();
            if (t == null) return null;
            UnitRef best = null;
            float bestD = float.MaxValue;
            foreach (var s in Students())
            {
                float d = s.Pos.DistanceTo(t.Pos);
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        // ---------------- 状态快照 ----------------

        public StatusSnapshot Snapshot()
        {
            var s = new StatusSnapshot { Attached = Ready, FullVersion = FullVersion };
            var me = LocalRef;
            var cls = Classroom;
            s.InGame = me != null && cls != IntPtr.Zero;
            if (me != null)
            {
                s.IsTeacher = me.IsTeacher;
                s.IsStudent = me.IsStudent;
                s.Role = me.IsTeacher ? "老师" : (me.IsStudent ? "学生" : "旁观者");
            }
            if (cls != IntPtr.Zero)
            {
                s.TimeLeft = ReadF(cls + _offClassTime);
                s.Trick = ReadF(cls + _offTrick);
                s.Classing = ReadB(cls + _offClassing);
                s.MechanismUses = _offMechUses >= 0 ? ReadI(cls + _offMechUses) : 0;
                int st = ReadI(cls + _offCurState);
                s.StateText = st == 0 ? "课前" : st == 1 ? "准备中" : st == 2 ? "上课中" : st == 3 ? "结算中" : "?";
                var caught = ReadPtrAt(cls + _offCaught);
                s.Caught = caught != IntPtr.Zero ? _mb.ListCount(caught) : 0;
                s.Students = 0;
                foreach (var p in Players()) if (p.IsStudent) s.Students++;
                s.Target = StudentTargetScore(cls, s.Students);
            }
            var sk = FindComponent(LocalUnit, _clsSkill);
            if (sk != IntPtr.Zero) s.Energy = ReadF(sk + _offEnergy);
            s.Held = IsHeldByTeacher();
            return s;
        }

        private float StudentTargetScore(IntPtr cls, int students)
        {
            try
            {
                var m = _mb.GetMethod(_clsClsMgr, "get_StudentTargetScore", 0);
                if (m == IntPtr.Zero) return 0f;
                var ret = _mb.Invoke(m, cls);
                if (ret == IntPtr.Zero) return 0f;
                float v = _mb.ReadSingleAt(ret);
                if (v > 0f && v < 100000f) return v;
                v = _mb.ReadSingleAt(ret + 0x10);
                if (v > 0f && v < 100000f) return v;
            }
            catch { }
            if (students <= 1) return 10f;
            if (students == 2) return 25f;
            if (students == 3) return 50f;
            if (students == 4) return 80f;
            return 120f;
        }

        // ---------------- 作弊：技能 ----------------

        public void ApplyEnergyAndCooldown(bool infiniteEnergy, bool noCooldown)
        {
            var sk = FindComponent(LocalUnit, _clsSkill);
            if (sk == IntPtr.Zero) return;

            if (infiniteEnergy)
            {
                WriteF(sk + _offEnergy, 100f);
                if (_offInfEnergy >= 0) WriteB(sk + _offInfEnergy, true);
                if (_offPauseEnergy >= 0) WriteB(sk + _offPauseEnergy, true);
            }
            else
            {
                if (_offInfEnergy >= 0) WriteB(sk + _offInfEnergy, false);
                if (_offPauseEnergy >= 0) WriteB(sk + _offPauseEnergy, false);
            }

            if (noCooldown) WriteF(sk + _offCoolDown, 0f);
        }

        /// <summary>正式版新增：右键技能（橡皮擦 / 老师武器）无冷却。</summary>
        public void SetRightSkillNoCooldown(bool on)
        {
            var sk = FindComponent(LocalUnit, _clsSkill);
            if (sk == IntPtr.Zero || _offRightNoCd < 0) return;
            WriteB(sk + _offRightNoCd, on);
        }

        // ---------------- 作弊：移动 / 距离 ----------------

        private float _baseStu, _baseTea, _baseJump, _baseArrest;
        private bool _baseCaptured;

        public IntPtr PlayerSettingObject()
        {
            IntPtr addr = _mb.StaticFieldAddress(_clsGameRoot, "Inst");
            if (addr == IntPtr.Zero) return IntPtr.Zero;
            var root = ReadPtrAt(addr);
            if (root == IntPtr.Zero) return IntPtr.Zero;
            return ReadPtrAt(root + _offSettingRef);
        }

        public void ApplyMovement(float moveMul, float jumpMul, bool longReach)
        {
            // 正式版：InputComponent.speedFac / jumpForceFac 就是本地角色的速度/跳跃乘数
            var input = FindComponent(LocalUnit, _clsInput);
            if (input != IntPtr.Zero && _offSpeedFac >= 0)
            {
                WriteF(input + _offSpeedFac, moveMul);
                if (_offJumpFac >= 0) WriteF(input + _offJumpFac, jumpMul);
            }
            else
            {
                var ps = PlayerSettingObject();
                if (ps != IntPtr.Zero)
                {
                    if (!_baseCaptured)
                    {
                        _baseStu = ReadF(ps + _offStuSpeed);
                        _baseTea = ReadF(ps + _offTeaSpeed);
                        _baseJump = ReadF(ps + _offJump);
                        _baseArrest = ReadF(ps + _offArrest);
                        if (_baseStu <= 0f) _baseStu = 5.4f;
                        if (_baseTea <= 0f) _baseTea = 5.4f;
                        if (_baseJump <= 0f) _baseJump = 7f;
                        _baseCaptured = true;
                    }
                    WriteF(ps + _offStuSpeed, _baseStu * moveMul);
                    WriteF(ps + _offTeaSpeed, _baseTea * moveMul);
                    WriteF(ps + _offJump, _baseJump * jumpMul);
                }
            }

            // 抓人距离：正式版读 cfg.GameSetting.TeacherArrestDistance
            if (longReach)
            {
                if (_gameSettingPtr != IntPtr.Zero && _offGsArrestDistance >= 0)
                    WriteF(_gameSettingPtr + _offGsArrestDistance, 999f);

                var ps = PlayerSettingObject();
                if (ps != IntPtr.Zero)
                {
                    if (_offArrest >= 0) WriteF(ps + _offArrest, 999f);
                    if (_offFocus >= 0) WriteF(ps + _offFocus, 999f);
                    if (_offCall >= 0) WriteF(ps + _offCall, 999f);
                }
            }
        }

        // ---------------- 作弊：老师其它 ----------------

        /// <summary>课堂倒计时冻结：正式版直接用官方 DebugPauseCountdown 开关。</summary>
        public void SetFreezeCountdown(bool on)
        {
            var cls = Classroom;
            if (cls == IntPtr.Zero) return;
            if (_offFreezeCountdown >= 0) WriteB(cls + _offFreezeCountdown, on);
            if (on && ReadB(cls + _offClassing)) WriteF(cls + _offClassTime, 600f);
        }

        /// <summary>捣乱值冻结：老师用，学生永远攒不满。</summary>
        public void SetFreezeTrick(bool on)
        {
            var cls = Classroom;
            if (cls == IntPtr.Zero || _offFreezeTrick < 0) return;
            WriteB(cls + _offFreezeTrick, on);
        }

        public void SetNoFatigue(bool on)
        {
            var ex = FindComponent(LocalUnit, _clsExhaust);
            if (ex == IntPtr.Zero || _offExhausted < 0) return;
            if (on) WriteB(ex + _offExhausted, false);
        }

        public void RefillAttributes()
        {
            var unit = LocalUnit;
            if (unit == IntPtr.Zero) return;
            var pa = FindData(unit, "PlayerAttributesData");
            if (pa == IntPtr.Zero) return;
            WriteF(pa + _offCurStamina, ReadF(pa + _offMaxStamina));
            WriteF(pa + _offCurWax, ReadF(pa + _offMaxWax));
        }

        public void SetMechanismUses(int uses)
        {
            var cls = Classroom;
            if (cls == IntPtr.Zero || _offMechUses < 0) return;
            WriteI(cls + _offMechUses, uses);
        }

        public void ClearStun()
        {
            var unit = LocalUnit;
            if (unit == IntPtr.Zero) return;

            var ts = FindComponent(unit, _clsTeacherStun);
            if (ts != IntPtr.Zero)
            {
                WriteF(ts + _offTStunRemain, 0f);
                WriteB(ts + _offTStunSlip, false);
            }

            var ss = FindComponent(unit, _clsStudentStun);
            if (ss != IntPtr.Zero)
            {
                WriteF(ss + _offSStunTime, 0f);
                WriteB(ss + _offSStunFlag, false);
                WriteB(ss + _offSStunRecover, false);
            }
        }

        // ---------------- 作弊：药水常驻 ----------------

        /// <summary>隐身 / 加速 / 缩小药水钉住（写 RoleData.NetData 里的状态到期时间）。</summary>
        public void ApplyPotions(bool invisibility, bool speed, bool shrink)
        {
            var unit = LocalUnit;
            if (unit == IntPtr.Zero) return;
            var role = FindData(unit, "RoleData");
            if (role == IntPtr.Zero || _offRoleNetData < 0) return;

            IntPtr nd = role + _offRoleNetData;
            const double far = 1e9;

            if (invisibility && _offNdInvisEndsAt >= 0)
            {
                WriteB(nd + _offNdInvisible, true);
                WriteD(nd + _offNdInvisEndsAt, far);
            }

            if (shrink && _offNdShrinkEndsAt >= 0) WriteD(nd + _offNdShrinkEndsAt, far);

            if (speed && _offNdSpeedPotion >= 0 && _offSpdIncrease >= 0)
            {
                IntPtr sp = nd + _offNdSpeedPotion;
                WriteF(sp + _offSpdIncrease, 1f);
                if (_offSpdEndsAt >= 0) WriteD(sp + _offSpdEndsAt, far);
            }
        }

        // ---------------- 作弊：动作（远程调用游戏方法） ----------------

        public bool AddTrick(ulong uid, float amount)
        {
            var cls = Classroom;
            if (cls == IntPtr.Zero || _mAddTrick == IntPtr.Zero) return false;
            try
            {
                if (FullVersion) _mb.Invoke(_mAddTrick, cls, uid, amount, false);
                else _mb.Invoke(_mAddTrick, cls, uid, amount);

                return _mb.LastException == IntPtr.Zero;
            }
            catch (Exception e) { LastError = e.Message; return false; }
        }

        public bool EndClass(bool teacherWin)
        {
            var cls = Classroom;
            if (cls == IntPtr.Zero || _mClassEnd == IntPtr.Zero) return false;
            try { _mb.Invoke(_mClassEnd, cls, teacherWin); return _mb.LastException == IntPtr.Zero; }
            catch (Exception e) { LastError = e.Message; return false; }
        }

        public bool CatchTarget(UnitRef target)
        {
            var sk = FindComponent(LocalUnit, _clsSkill);
            if (sk == IntPtr.Zero || target == null || _mArrest == IntPtr.Zero) return false;
            try
            {
                WritePtrAt(sk + _offSkillTarget, target.Ptr);
                WriteI(sk + _offSkillIdx, 3);
                _mb.Invoke(_mArrest, sk);
                return _mb.LastException == IntPtr.Zero;
            }
            catch (Exception e) { LastError = e.Message; return false; }
        }

        public bool CallOrFocus(UnitRef target, bool focus)
        {
            var sk = FindComponent(LocalUnit, _clsSkill);
            var m = focus ? _mFocus : _mCall;
            if (sk == IntPtr.Zero || target == null || m == IntPtr.Zero) return false;
            try
            {
                WritePtrAt(sk + _offSkillTarget, target.Ptr);
                WriteI(sk + _offSkillIdx, focus ? 2 : 1);
                _mb.Invoke(m, sk);
                return _mb.LastException == IntPtr.Zero;
            }
            catch (Exception e) { LastError = e.Message; return false; }
        }

        // ---------------- 作弊：学生脱困 ----------------

        public string EscapeCapture()
        {
            var me = LocalUnit;
            if (me == IntPtr.Zero) return "还没进游戏。";

            var bc = FindComponent(me, _clsBeCatched);
            if (bc == IntPtr.Zero) return "你不是学生（没有 BeCatchedComponent）。";

            var catcher = ReadPtrAt(bc + _offCatcher);
            if (catcher == IntPtr.Zero) return "现在没被抓住。";

            ulong teacherUid = ReadU64(catcher + _offUnitUID);
            ulong myUid = ReadU64(me + _offUnitUID);

            try
            {
                var rm = _mb.SingletonInstance(_clsRoomMgr);
                if (rm != IntPtr.Zero && _mGetSkillHandler != IntPtr.Zero && _mReleaseRequest != IntPtr.Zero)
                {
                    var handler = _mb.Invoke(_mGetSkillHandler, rm);
                    if (handler != IntPtr.Zero && _mb.LastException == IntPtr.Zero)
                    {
                        // 正式版结构：teacherUID/studentUID/pillarUID/pliersUID (u64×4) + pillarBindingVersion (u32)
                        int size = FullVersion ? 40 : 12;
                        var msg = new byte[size];
                        if (FullVersion)
                        {
                            BitConverter.GetBytes(teacherUid).CopyTo(msg, 0);
                            BitConverter.GetBytes(myUid).CopyTo(msg, 8);
                        }
                        else
                        {
                            BitConverter.GetBytes((uint)teacherUid).CopyTo(msg, 0);
                            BitConverter.GetBytes((uint)myUid).CopyTo(msg, 4);
                        }

                        _mb.Invoke(_mReleaseRequest, handler, IntPtr.Zero, msg);
                        if (ReadPtrAt(bc + _offCatcher) == IntPtr.Zero)
                            return "已松脱（走游戏正规释放流程）。";
                    }
                }
            }
            catch (Exception e) { LastError = e.Message; }

            // 兜底：本地硬解
            WritePtrAt(bc + _offCatcher, IntPtr.Zero);
            if (_offCapturingUid >= 0) WriteU64(bc + _offCapturingUid, 0);

            if (_mClearMounting != IntPtr.Zero)
            {
                try { _mb.Invoke(_mClearMounting, me, true, false); } catch { }
            }

            var fsm = FindComponent(me, _clsFsm);
            if (fsm != IntPtr.Zero && _mForceExitState != IntPtr.Zero)
            {
                try { _mb.Invoke(_mForceExitState, fsm); } catch { }
            }

            return ReadPtrAt(bc + _offCatcher) == IntPtr.Zero
                ? "已强制松脱（本地解锁，抓紧跑）。"
                : string.Format("松脱失败：可能被钉在惩戒柱上（老师 UID={0}）。", teacherUid);
        }

        public bool IsHeldByTeacher()
        {
            var me = LocalUnit;
            if (me == IntPtr.Zero) return false;
            var bc = FindComponent(me, _clsBeCatched);
            if (bc == IntPtr.Zero) return false;
            return ReadPtrAt(bc + _offCatcher) != IntPtr.Zero;
        }

        public void Dispose() { try { _mb.Dispose(); } catch { } }

        // ---------------- 自检（给命令行探针用） ----------------

        public string Diagnostics()
        {
            var sb = new StringBuilder();
            sb.AppendLine("版本：" + (FullVersion ? "正式版（UID=ulong）" : "Demo（UID=uint）"));
            sb.AppendLine("类解析：");
            sb.AppendLine("  UnitManager=" + Hex(_clsUnitMgr) + "  ClassroomManager=" + Hex(_clsClsMgr) + "  Unit=" + Hex(_clsUnit));
            sb.AppendLine("  SkillComponent=" + Hex(_clsSkill) + "  RoleData=" + Hex(_clsRole) + "  cfg.Unit=" + Hex(_clsUnitTbl));
            sb.AppendLine("  cfg.GameSetting=" + Hex(_clsGameSetting) + "  InputComponent=" + Hex(_clsInput)
                          + "  TeacherExhaustion=" + Hex(_clsExhaust));
            sb.AppendLine("  BeCatchedComponent=" + Hex(_clsBeCatched) + "  RoomManager=" + Hex(_clsRoomMgr)
                          + "  UnitDataNet=" + Hex(_clsUnitDataNet));
            sb.AppendLine("方法解析：");
            sb.AppendLine("  AddTrickCount=" + Hex(_mAddTrick) + "  ClassEnd=" + Hex(_mClassEnd) + "  DealArrest=" + Hex(_mArrest)
                          + "  DealCall=" + Hex(_mCall) + "  IsHost=" + Hex(_mIsHost));
            sb.AppendLine("  ClearMountingPos=" + Hex(_mClearMounting) + "  ForceExitState=" + Hex(_mForceExitState)
                          + "  GetSkillHandler=" + Hex(_mGetSkillHandler) + "  OnStudentReleaseRequest=" + Hex(_mReleaseRequest)
                          + "  get_GameSetting=" + Hex(_mGetGameSetting));
            sb.AppendLine("偏移：");
            sb.AppendLine("  localPlayer=" + _offLocalPlayer + "  UID=" + _offUnitUID + "  comps=" + _offUnitComps + "  datas=" + _offUnitDatas);
            sb.AppendLine("  trick=" + _offTrick + "  classTime=" + _offClassTime + "  mech=" + _offMechUses
                          + "  freezeCountdown=" + _offFreezeCountdown + "  freezeTrick=" + _offFreezeTrick);
            sb.AppendLine("  energy=" + _offEnergy + "  rightNoCd=" + _offRightNoCd + "  skillTarget=" + _offSkillTarget);
            sb.AppendLine("  speedFac=" + _offSpeedFac + "  jumpFac=" + _offJumpFac + "  exhausted=" + _offExhausted
                          + "  arrestDistance(gs)=" + _offGsArrestDistance);
            sb.AppendLine("  roleNetData=" + _offRoleNetData + "  invis=" + _offNdInvisible + "/" + _offNdInvisEndsAt
                          + "  speedPotion=" + _offNdSpeedPotion + "(" + _offSpdIncrease + "/" + _offSpdEndsAt + ")"
                          + "  shrink=" + _offNdShrinkEndsAt);
            sb.AppendLine("实例：");
            sb.AppendLine("  UnitManager=" + Hex(UnitManager) + "  ClassroomManager=" + Hex(Classroom)
                          + "  GameSetting=" + Hex(_gameSettingPtr));
            var me = LocalRef;
            sb.AppendLine("  本地玩家=" + (me == null ? "<无>" : me.ToString() + " 位置" + me.Pos.ToString()));
            var players = Players();
            sb.AppendLine("  玩家数=" + players.Count);
            foreach (var p in players) sb.AppendLine("    " + p + " 位置" + p.Pos);
            return sb.ToString();
        }

        /// <summary>安全验证 mono_runtime_invoke：技能目标清空后调 DealArrestEffect（只会打印「无目标」）。</summary>
        public string SafeInvokeTest()
        {
            var sk = FindComponent(LocalUnit, _clsSkill);
            if (sk == IntPtr.Zero) return "跳过：本地玩家没有 SkillComponent";
            if (_mArrest == IntPtr.Zero) return "跳过：没有 DealArrestEffect";
            try
            {
                WritePtrAt(sk + _offSkillTarget, IntPtr.Zero);
                _mb.Invoke(_mArrest, sk);
                return _mb.LastException == IntPtr.Zero
                    ? "成功：DealArrestEffect() 已远程调用（游戏日志应出现「无目标」）"
                    : "调用返回异常对象：" + Hex(_mb.LastException);
            }
            catch (Exception e)
            {
                return "失败：" + e.GetType().Name + " " + e.Message;
            }
        }

        private static string Hex(IntPtr p) { return p == IntPtr.Zero ? "0" : "0x" + p.ToInt64().ToString("X"); }

        /// <summary>写入-读回自检：改一个值、读回来、再改回原值，验证每个新锚点真的落在玩家身上。</summary>
        public string SelfTestWrites()
        {
            var sb = new StringBuilder();
            var me = LocalUnit;
            if (me == IntPtr.Zero) return "跳过：本地玩家还没创建（不在房间里）。";

            var input = FindComponent(me, _clsInput);
            if (input == IntPtr.Zero) sb.AppendLine("InputComponent：<无>");
            else
            {
                float oldSpeed = ReadF(input + _offSpeedFac);
                float oldJump = ReadF(input + _offJumpFac);
                WriteF(input + _offSpeedFac, 1.75f);
                WriteF(input + _offJumpFac, 1.5f);
                sb.AppendLine(string.Format("speedFac：{0:F2} → 写 1.75 → 读回 {1:F2}", oldSpeed, ReadF(input + _offSpeedFac)));
                sb.AppendLine(string.Format("jumpForceFac：{0:F2} → 写 1.50 → 读回 {1:F2}", oldJump, ReadF(input + _offJumpFac)));
                WriteF(input + _offSpeedFac, oldSpeed);
                WriteF(input + _offJumpFac, oldJump);
            }

            var cls = Classroom;
            if (cls == IntPtr.Zero) sb.AppendLine("ClassroomManager：<无>");
            else
            {
                if (_offFreezeCountdown >= 0)
                {
                    bool old = ReadB(cls + _offFreezeCountdown);
                    WriteB(cls + _offFreezeCountdown, true);
                    sb.AppendLine("DebugPauseCountdown：写 true → 读回 " + ReadB(cls + _offFreezeCountdown));
                    WriteB(cls + _offFreezeCountdown, old);
                }
                if (_offFreezeTrick >= 0)
                {
                    bool old = ReadB(cls + _offFreezeTrick);
                    WriteB(cls + _offFreezeTrick, true);
                    sb.AppendLine("DebugFreezeTrickCount：写 true → 读回 " + ReadB(cls + _offFreezeTrick));
                    WriteB(cls + _offFreezeTrick, old);
                }
            }

            if (_gameSettingPtr == IntPtr.Zero || _offGsArrestDistance < 0) sb.AppendLine("cfg.GameSetting：<无>");
            else
            {
                float old = ReadF(_gameSettingPtr + _offGsArrestDistance);
                WriteF(_gameSettingPtr + _offGsArrestDistance, 123f);
                sb.AppendLine(string.Format("TeacherArrestDistance：{0:F1} → 写 123 → 读回 {1:F1}", old,
                    ReadF(_gameSettingPtr + _offGsArrestDistance)));
                WriteF(_gameSettingPtr + _offGsArrestDistance, old);
            }

            var role = FindData(me, "RoleData");
            if (role == IntPtr.Zero || _offRoleNetData < 0) sb.AppendLine("RoleData.NetData：<无>");
            else
            {
                IntPtr nd = role + _offRoleNetData;
                sb.AppendLine(string.Format("NetData 只读检查：IsInvisible={0} InvisEndsAt={1:F1} ShrinkEndsAt={2:F1} SpeedPotion.EndsAt={3:F1}",
                    ReadB(nd + _offNdInvisible),
                    ReadD(nd + _offNdInvisEndsAt),
                    ReadD(nd + _offNdShrinkEndsAt),
                    ReadD(nd + _offNdSpeedPotion + _offSpdEndsAt)));
            }

            var sk = FindComponent(me, _clsSkill);
            if (sk != IntPtr.Zero)
                sb.AppendLine(string.Format("SkillComponent：energy={0:F0} rightNoCd={1}（只读）",
                    ReadF(sk + _offEnergy), _offRightNoCd >= 0 ? ReadB(sk + _offRightNoCd).ToString() : "?"));

            return sb.ToString();
        }
    }
}
