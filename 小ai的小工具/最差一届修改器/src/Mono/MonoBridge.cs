using System;
using System.Collections.Generic;
using System.Text;
using NahTrainer.Core;

namespace NahTrainer.Mono
{
    /// <summary>
    /// 远程驱动游戏进程里的 Mono 运行时（Unity 自带 mono-2.0-bdwgc.dll 导出的嵌入 API）。
    ///
    /// 核心思路：只用 Mono API 做「地址解析」，拿到地址后所有读写都走普通内存操作。
    ///   · 静态字段地址 = mono_vtable_get_static_field_data(mono_class_vtable(domain, klass)) + mono_field_get_offset(field)
    ///   · 实例字段地址 = 对象指针 + mono_field_get_offset(field)
    ///
    /// 为什么不用 mono_field_get_value / mono_field_set_value：
    /// 实测这两个函数会触发 Mono 内部中止（异常码 0xe0000001），直接把游戏带崩；
    /// 而且按地址直读也更快 —— 解析一次之后轮询不再需要任何远程调用。
    /// </summary>
    internal sealed class MonoBridge : IDisposable
    {
        private readonly RemoteProcess _rp;
        private readonly PeExports _exports;
        private readonly IntPtr _moduleBase;

        private readonly Dictionary<string, IntPtr> _fnCache = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        private readonly Dictionary<string, IntPtr> _classCache = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        private readonly Dictionary<string, IntPtr> _fieldCache = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        private readonly Dictionary<string, IntPtr> _methodCache = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        private readonly Dictionary<string, IntPtr> _vtableCache = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _offsetCache = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, IntPtr> _staticAddrCache = new Dictionary<string, IntPtr>(StringComparer.Ordinal);

        public IntPtr Domain { get; private set; }
        public IntPtr Image { get; private set; }
        public string MonoModuleName { get; private set; }
        public RemoteProcess Process => _rp;

        private MonoBridge(RemoteProcess rp, PeExports exports, IntPtr moduleBase, string moduleName)
        {
            _rp = rp;
            _exports = exports;
            _moduleBase = moduleBase;
            MonoModuleName = moduleName;
        }

        public static MonoBridge Attach(RemoteProcess rp, string monoDllPath, string moduleName)
        {
            var exports = PeExports.Load(monoDllPath);
            IntPtr baseAddr = rp.GetModuleBase(moduleName);
            if (baseAddr == IntPtr.Zero)
                throw new InvalidOperationException("目标进程里没找到 " + moduleName + "，请确认游戏已经进入主菜单。");

            return new MonoBridge(rp, exports, baseAddr, moduleName);
        }

        // ---------------- 连接 / 导出解析 ----------------

        /// <summary>查找根域与游戏程序集，成功后即可查询类/字段。</summary>
        public bool Connect(string assemblyName = "Assembly-CSharp")
        {
            Domain = _rp.Call(Fn("mono_get_root_domain"));

            // 每个远程线程在调用 Mono 前必须 attach、调用完必须 detach。
            // 只 attach 不 detach 会在 Mono 里留下「死线程」，残留栈被 GC 扫描时同样会崩。
            IntPtr attach = Resolve("mono_thread_attach");
            IntPtr detach = Resolve("mono_thread_detach");
            if (attach != IntPtr.Zero && Domain != IntPtr.Zero)
            {
                _rp.MonoAttachFn = attach;
                _rp.MonoDetachFn = detach;
                _rp.MonoDomain = Domain;
            }

            IntPtr p = _rp.WriteUtf8String(assemblyName);
            try { Image = _rp.Call(Fn("mono_image_loaded"), p); }
            finally { _rp.FreeRemote(p); }

            return Domain != IntPtr.Zero && Image != IntPtr.Zero;
        }

        public IntPtr Resolve(string exportName)
        {
            if (_fnCache.TryGetValue(exportName, out var cached)) return cached;
            IntPtr addr = IntPtr.Zero;
            if (_exports.TryGet(exportName, out uint rva)) addr = _moduleBase + (int)rva;
            _fnCache[exportName] = addr;
            return addr;
        }

        public bool Has(string exportName) => Resolve(exportName) != IntPtr.Zero;

        private IntPtr Fn(string name)
        {
            IntPtr p = Resolve(name);
            if (p == IntPtr.Zero)
                throw new MissingMethodException("游戏自带的 Mono 没有导出 " + name + "，本修改器不兼容这个版本。");
            return p;
        }

        // ---------------- 类 / 字段 / 方法 ----------------

        public IntPtr GetClass(string ns, string name)
        {
            string key = ns + "|" + name;
            if (_classCache.TryGetValue(key, out var c)) return c;

            IntPtr pns = _rp.WriteUtf8String(ns);
            IntPtr pnm = _rp.WriteUtf8String(name);
            try
            {
                IntPtr klass = _rp.Call(Fn("mono_class_from_name"), Image, pns, pnm);
                _classCache[key] = klass;
                return klass;
            }
            finally
            {
                _rp.FreeRemote(pns);
                _rp.FreeRemote(pnm);
            }
        }

        /// <summary>按 "命名空间.类名" 取类。</summary>
        public IntPtr FindClass(string fullName)
        {
            int dot = fullName.LastIndexOf('.');
            string ns = dot > 0 ? fullName.Substring(0, dot) : "";
            string name = dot > 0 ? fullName.Substring(dot + 1) : fullName;
            return GetClass(ns, name);
        }

        public IntPtr GetField(IntPtr klass, string fieldName)
        {
            if (klass == IntPtr.Zero) return IntPtr.Zero;
            string key = klass.ToInt64().ToString("X") + "|" + fieldName;
            if (_fieldCache.TryGetValue(key, out var f)) return f;

            IntPtr p = _rp.WriteUtf8String(fieldName);
            try
            {
                IntPtr field = _rp.Call(Fn("mono_class_get_field_from_name"), klass, p);
                _fieldCache[key] = field;
                return field;
            }
            finally { _rp.FreeRemote(p); }
        }

        /// <summary>该字段是否静态。</summary>
        public bool IsStatic(IntPtr field)
        {
            if (field == IntPtr.Zero) return false;
            uint flags = (uint)_rp.Call(Fn("mono_field_get_flags"), field).ToInt64();
            return (flags & 0x0010) != 0;   // FieldAttributes.Static
        }

        public string ClassName(IntPtr klass)
        {
            if (klass == IntPtr.Zero) return "<null>";
            return ReadRemoteCString(_rp.Call(Fn("mono_class_get_name"), klass));
        }

        public IntPtr ClassOf(IntPtr obj)
        {
            if (obj == IntPtr.Zero) return IntPtr.Zero;
            return _rp.Call(Fn("mono_object_get_class"), obj);
        }

        /// <summary>取类的 vtable（同时会强制完成字段布局，所以解析偏移前必须先调它）。</summary>
        public IntPtr VTable(IntPtr klass)
        {
            if (klass == IntPtr.Zero) return IntPtr.Zero;
            string key = klass.ToInt64().ToString("X");
            if (_vtableCache.TryGetValue(key, out var v)) return v;

            IntPtr vt = _rp.Call(Fn("mono_class_vtable"), Domain, klass);
            _vtableCache[key] = vt;
            return vt;
        }

        // ---------------- 地址解析（本类最核心的部分） ----------------

        /// <summary>实例字段相对对象指针的偏移。没有这个字段返回 -1。</summary>
        public int FieldOffset(IntPtr klass, string fieldName)
        {
            if (klass == IntPtr.Zero) return -1;
            string key = klass.ToInt64().ToString("X") + "|" + fieldName;
            if (_offsetCache.TryGetValue(key, out int cached)) return cached;

            IntPtr field = GetField(klass, fieldName);
            if (field == IntPtr.Zero) { _offsetCache[key] = -1; return -1; }

            VTable(klass);   // 先确保布局已计算，否则偏移可能是错的
            int off = (int)_rp.Call(Fn("mono_field_get_offset"), field).ToInt64();
            _offsetCache[key] = off;
            return off;
        }

        /// <summary>静态字段在目标进程里的绝对地址。没有这个字段返回 Zero。</summary>
        public IntPtr StaticFieldAddress(IntPtr klass, string fieldName)
        {
            if (klass == IntPtr.Zero) return IntPtr.Zero;
            string key = klass.ToInt64().ToString("X") + "|" + fieldName;
            if (_staticAddrCache.TryGetValue(key, out var cached)) return cached;

            IntPtr field = GetField(klass, fieldName);
            if (field == IntPtr.Zero) { _staticAddrCache[key] = IntPtr.Zero; return IntPtr.Zero; }

            IntPtr vt = VTable(klass);
            if (vt == IntPtr.Zero) return IntPtr.Zero;

            int off = (int)_rp.Call(Fn("mono_field_get_offset"), field).ToInt64();
            IntPtr data = _rp.Call(Fn("mono_vtable_get_static_field_data"), vt);
            if (data == IntPtr.Zero) return IntPtr.Zero;

            IntPtr addr = data + off;
            _staticAddrCache[key] = addr;
            return addr;
        }

        /// <summary>静态对象字段的直接地址（用于按名字找单例）。</summary>
        public IntPtr StaticObject(IntPtr klass, string fieldName)
        {
            IntPtr addr = StaticFieldAddress(klass, fieldName);
            return addr == IntPtr.Zero ? IntPtr.Zero : _rp.ReadPtr(addr);
        }

        /// <summary>清空所有缓存（游戏读档 / 换场景后调用）。</summary>
        public void InvalidateCaches()
        {
            _vtableCache.Clear();
            _offsetCache.Clear();
            _staticAddrCache.Clear();
        }

        // ---------------- 读写（全部按地址，零 Mono 调用） ----------------

        public IntPtr ReadObjectAt(IntPtr addr) => _rp.ReadPtr(addr);
        public int ReadInt32At(IntPtr addr) => _rp.ReadInt32(addr);
        public long ReadInt64At(IntPtr addr) => _rp.ReadInt64(addr);
        public bool ReadBoolAt(IntPtr addr) => _rp.ReadBool(addr);
        public float ReadSingleAt(IntPtr addr) => _rp.ReadSingle(addr);
        public double ReadDoubleAt(IntPtr addr) => _rp.ReadDouble(addr);
        public byte ReadByteAt(IntPtr addr) => _rp.ReadByte(addr);

        public void WriteInt32At(IntPtr addr, int v) => _rp.WriteInt32(addr, v);
        public void WriteInt64At(IntPtr addr, long v) => _rp.WriteInt64(addr, v);
        public void WriteBoolAt(IntPtr addr, bool v) => _rp.WriteBool(addr, v);
        public void WriteSingleAt(IntPtr addr, float v) => _rp.WriteSingle(addr, v);
        public void WriteDoubleAt(IntPtr addr, double v) => _rp.WriteDouble(addr, v);
        public void WriteByteAt(IntPtr addr, byte v) => _rp.WriteByte(addr, v);

        /// <summary>实例字段地址：对象指针 + 偏移。</summary>
        public IntPtr InstanceFieldAddress(IntPtr obj, IntPtr klass, string fieldName, int sizeofField)
        {
            if (obj == IntPtr.Zero) return IntPtr.Zero;
            int off = FieldOffset(klass, fieldName);
            if (off < 0) return IntPtr.Zero;
            return obj + off;
        }

        public bool TryRead(IntPtr addr, byte[] buf, int size) => _rp.TryRead(addr, buf, size);

        public string ReadRemoteCString(IntPtr addr, int max = 512)
        {
            if (addr == IntPtr.Zero) return "";
            var buf = new byte[max];
            if (!_rp.TryRead(addr, buf, max)) return "";
            int len = Array.IndexOf(buf, (byte)0);
            if (len < 0) len = max;
            return Encoding.UTF8.GetString(buf, 0, len);
        }

        /// <summary>读托管字符串字段（MonoString）：长度在 +0x10，UTF-16 字符在 +0x14。</summary>
        public string ReadStringObject(IntPtr strObj)
        {
            if (strObj == IntPtr.Zero) return "";
            var head = new byte[4];
            if (!_rp.TryRead(strObj + 0x10, head, 4)) return "";
            int len = BitConverter.ToInt32(head, 0);
            if (len < 0 || len > 512) return "";
            var buf = new byte[len * 2];
            if (!_rp.TryRead(strObj + 0x14, buf, buf.Length)) return "";
            return Encoding.Unicode.GetString(buf);
        }

        // ---------------- 数组 / List ----------------

        /// <summary>数组第 index 个元素的地址（用 Mono 原生 API 取，不猜托管布局）。</summary>
        public IntPtr ArrayElementAddr(IntPtr arrayObj, int index, int elementSize = 8)
        {
            if (arrayObj == IntPtr.Zero) return IntPtr.Zero;
            return _rp.Call(Fn("mono_array_addr_with_size"), arrayObj, (IntPtr)elementSize, (IntPtr)index);
        }

        public int ArrayLength(IntPtr arrayObj)
        {
            if (arrayObj == IntPtr.Zero) return 0;
            return (int)_rp.Call(Fn("mono_array_length"), arrayObj).ToInt64();
        }

        public IntPtr ArrayElement(IntPtr arrayObj, int index)
        {
            IntPtr addr = ArrayElementAddr(arrayObj, index, 8);
            return addr == IntPtr.Zero ? IntPtr.Zero : _rp.ReadPtr(addr);
        }

        /// <summary>取 List&lt;T&gt; 的内部数组与元素个数。</summary>
        public bool ListParts(IntPtr listObj, out IntPtr items, out int count)
        {
            items = IntPtr.Zero;
            count = 0;
            if (listObj == IntPtr.Zero) return false;

            IntPtr klass = ClassOf(listObj);
            if (klass == IntPtr.Zero) return false;

            int offItems = FieldOffset(klass, "_items");
            int offSize = FieldOffset(klass, "_size");
            if (offItems < 0 || offSize < 0) return false;

            items = _rp.ReadPtr(listObj + offItems);
            count = _rp.ReadInt32(listObj + offSize);
            if (count < 0) count = 0;
            return true;
        }

        public IntPtr ListElement(IntPtr listObj, int index)
        {
            if (!ListParts(listObj, out var items, out int count)) return IntPtr.Zero;
            if (index < 0 || index >= count) return IntPtr.Zero;
            return ArrayElement(items, index);
        }

        public int ListCount(IntPtr listObj) => ListParts(listObj, out _, out int c) ? c : 0;

        // ---------------- 泛型父类 / 远程方法调用 ----------------

        /// <summary>取父类（MonoSingletonT&lt;T&gt; 的 _instance 静态字段挂在父类上）。</summary>
        public IntPtr ClassParent(IntPtr klass)
        {
            if (klass == IntPtr.Zero) return IntPtr.Zero;
            string key = "P" + klass.ToInt64().ToString("X");
            if (_classCache.TryGetValue(key, out var cached)) return cached;
            IntPtr parent = _rp.Call(Fn("mono_class_get_parent"), klass);
            _classCache[key] = parent;
            return parent;
        }

        /// <summary>取 MonoSingletonT&lt;T&gt; / SingletonT&lt;T&gt; 的单例实例指针。</summary>
        public IntPtr SingletonInstance(IntPtr klass)
        {
            if (klass == IntPtr.Zero) return IntPtr.Zero;
            IntPtr parent = ClassParent(klass);
            if (parent == IntPtr.Zero) return IntPtr.Zero;
            IntPtr addr = StaticFieldAddress(parent, "_instance");
            if (addr == IntPtr.Zero) return IntPtr.Zero;
            return _rp.ReadPtr(addr);
        }

        public IntPtr GetMethod(IntPtr klass, string methodName, int paramCount)
        {
            if (klass == IntPtr.Zero) return IntPtr.Zero;
            string key = klass.ToInt64().ToString("X") + "#" + methodName + "/" + paramCount;
            if (_methodCache.TryGetValue(key, out var cached)) return cached;

            IntPtr p = _rp.WriteUtf8String(methodName);
            try
            {
                IntPtr m = _rp.Call(Fn("mono_class_get_method_from_name"), klass, p, (IntPtr)paramCount);
                _methodCache[key] = m;
                return m;
            }
            finally { _rp.FreeRemote(p); }
        }

        /// <summary>
        /// 在游戏进程里真正调用一个托管方法（mono_runtime_invoke）。
        /// obj 传实例指针，静态方法传 Zero；参数支持 int / uint / float / bool / long / IntPtr。
        /// 线程 attach / detach 由 RemoteProcess 跳板负责。
        /// </summary>
        /// <summary>最近一次 Invoke 里游戏抛出的托管异常对象（0 表示没异常）。</summary>
        public IntPtr LastException { get; private set; }

        public IntPtr Invoke(IntPtr method, IntPtr obj, params object[] args)
        {
            if (method == IntPtr.Zero) throw new InvalidOperationException("方法地址为空");

            const int Stride = 32;   // 每个参数一个 32 字节槽，够放 int / float / 指针 / 小结构体
            int n = args?.Length ?? 0;
            IntPtr block = IntPtr.Zero;
            LastException = IntPtr.Zero;
            try
            {
                int ptrBytes = n > 0 ? n * 8 : 8;      // 没有参数时也给 exc 留出对齐空间
                block = _rp.Alloc(ptrBytes + n * Stride + 8);
                for (int i = 0; i < n; i++)
                {
                    IntPtr slot = block + ptrBytes + i * Stride;
                    object a = args[i];
                    if (a is uint u) _rp.WriteBytes(slot, BitConverter.GetBytes(u));
                    else if (a is int i32) _rp.WriteBytes(slot, BitConverter.GetBytes(i32));
                    else if (a is float f) _rp.WriteBytes(slot, BitConverter.GetBytes(f));
                    else if (a is bool b) _rp.WriteBytes(slot, BitConverter.GetBytes(b ? 1 : 0));
                    else if (a is long l) _rp.WriteBytes(slot, BitConverter.GetBytes(l));
                    else if (a is IntPtr p) _rp.WriteBytes(slot, BitConverter.GetBytes(p.ToInt64()));
                    else if (a is byte[] raw)   // 值类型结构体：直接给一段字节
                    {
                        if (raw.Length > Stride) throw new InvalidOperationException("结构体参数超过 " + Stride + " 字节");
                        _rp.WriteBytes(slot, raw);
                    }
                    else throw new InvalidOperationException("不支持的参数类型：" + a.GetType().Name);

                    _rp.WriteBytes(block + i * 8, BitConverter.GetBytes(slot.ToInt64()));
                }

                // 第 4 个参数给一个非空地址接收托管异常：
                // 传 NULL 时，游戏方法内部一旦抛异常会被 Mono 当成未处理异常，直接把进程带走。
                IntPtr excAddr = block + ptrBytes + n * Stride;
                IntPtr ret = _rp.Call(Fn("mono_runtime_invoke"), method, obj, n > 0 ? block : IntPtr.Zero, excAddr);

                try { LastException = _rp.ReadPtr(excAddr); } catch { LastException = IntPtr.Zero; }
                return ret;
            }
            finally
            {
                if (block != IntPtr.Zero) _rp.FreeRemote(block);
            }
        }

        /// <summary>值类型返回值可能是裸值也可能是装箱对象，这里做启发式判断。</summary>
        public bool InvokeBool(IntPtr method, IntPtr obj, params object[] args)
        {
            IntPtr ret = Invoke(method, obj, args);
            if (ret == IntPtr.Zero) return false;
            var b = new byte[8];
            if (!_rp.TryRead(ret, b, 8)) return false;
            bool looksRaw = b[0] <= 1 && b[1] == 0 && b[2] == 0 && b[3] == 0;
            if (looksRaw) return b[0] != 0;
            var boxed = new byte[4];
            if (!_rp.TryRead(ret + 0x10, boxed, 4)) return false;
            return boxed[0] != 0;
        }

        public int InvokeInt(IntPtr method, IntPtr obj, params object[] args)
        {
            IntPtr ret = Invoke(method, obj, args);
            if (ret == IntPtr.Zero) return 0;
            var b = new byte[8];
            if (!_rp.TryRead(ret, b, 8)) return 0;
            int raw = BitConverter.ToInt32(b, 0);
            if (raw > -100000 && raw < 100000) return raw;
            return _rp.ReadInt32(ret + 0x10);
        }

        public void Dispose() { }
    }
}
