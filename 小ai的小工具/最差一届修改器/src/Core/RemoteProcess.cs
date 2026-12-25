using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace NahTrainer.Core
{
    /// <summary>
    /// 目标进程的内存读写 + 远程函数调用。
    /// 远程调用用一个通用 x64 跳板(trampoline)：把 [函数地址, 最多4个参数, 返回值] 写进远程参数块，
    /// 再让远程线程执行跳板，跳板读参数、call、写回返回值。
    /// </summary>
    internal sealed class RemoteProcess : IDisposable
    {
        private const int BlockSize = 128;
        private const int OffFn = 0;
        private const int OffArg = 8;    // arg0..arg3 -> +8,+16,+24,+32
        private const int OffRet = 40;
        private const int OffAttachFn = 48;
        private const int OffDomain = 56;
        private const int OffDetachFn = 64;
        private const int MaxArgs = 4;

        /// <summary>
        /// 生成远程跳板。流程：
        ///   1) 可选 mono_thread_attach(domain)  —— 让这个外部线程被 Mono 登记
        ///   2) ret = fn(a0,a1,a2,a3)            —— Microsoft x64 约定：rcx/rdx/r8/r9
        ///   3) 可选 mono_thread_detach(thread)  —— 关键！线程退出前必须注销，
        ///      否则残留的死线程会在下一次 GC 扫描线程栈时把整个游戏带崩。
        /// </summary>
        private static byte[] BuildTrampoline()
        {
            var a = new X64Asm();

            a.Push(Reg.Rbx);
            a.Push(Reg.R12);
            a.SubRsp(0x28);                        // 影子空间 32 + 对齐 8 → call 时 RSP 16 字节对齐

            // rbx = 参数块指针（CreateRemoteThread 的 lpParameter 落在 rcx）
            a.MovReg(Reg.Rbx, Reg.Rcx);

            // 默认「没有 Mono 线程」
            a.Xor(Reg.R12, Reg.R12);

            // if (attachFn != 0) r12 = attachFn(domain);
            a.MovFromMem(Reg.Rax, Reg.Rbx, OffAttachFn);
            a.Test(Reg.Rax, Reg.Rax);
            a.Jz("no_attach");
            a.MovFromMem(Reg.Rcx, Reg.Rbx, OffDomain);
            a.Call(Reg.Rax);
            a.MovReg(Reg.R12, Reg.Rax);
            a.Mark("no_attach");

            // ret = fn(a0, a1, a2, a3)
            a.MovFromMem(Reg.Rax, Reg.Rbx, OffFn);
            a.MovFromMem(Reg.Rcx, Reg.Rbx, OffArg + 0);
            a.MovFromMem(Reg.Rdx, Reg.Rbx, OffArg + 8);
            a.MovFromMem(Reg.R8, Reg.Rbx, OffArg + 16);
            a.MovFromMem(Reg.R9, Reg.Rbx, OffArg + 24);
            a.Call(Reg.Rax);
            a.MovToMem(Reg.Rbx, OffRet, Reg.Rax);

            // if (detachFn != 0 && thread != 0) detachFn(thread);
            a.MovFromMem(Reg.Rax, Reg.Rbx, OffDetachFn);
            a.Test(Reg.Rax, Reg.Rax);
            a.Jz("done");
            a.Test(Reg.R12, Reg.R12);
            a.Jz("done");
            a.MovReg(Reg.Rcx, Reg.R12);
            a.Call(Reg.Rax);

            a.Mark("done");
            a.AddRsp(0x28);
            a.Pop(Reg.R12);
            a.Pop(Reg.Rbx);
            a.Ret();

            return a.Build();
        }

        private readonly object _lock = new object();

        public IntPtr Handle { get; private set; }
        public Process Process { get; private set; }
        public int Pid => Process.Id;

        private IntPtr _stubAddr;
        private IntPtr _blockAddr;
        private readonly Dictionary<string, IntPtr> _moduleCache =
            new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
        private readonly byte[] _buf = new byte[BlockSize];

        public static RemoteProcess Attach(Process p)
        {
            int access = Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE | Native.PROCESS_VM_OPERATION
                         | Native.PROCESS_CREATE_THREAD | Native.PROCESS_QUERY_INFORMATION;

            IntPtr h = Native.OpenProcess(access, false, p.Id);
            if (h == IntPtr.Zero)
                throw new InvalidOperationException(
                    "无法打开游戏进程 (错误码 " + Marshal.GetLastWin32Error() + ")。请以管理员身份运行本修改器。");

            var rp = new RemoteProcess { Handle = h, Process = p };
            rp.Init();
            return rp;
        }

        private void Init()
        {
            Native.IsWow64Process(Handle, out bool wow64);
            if (wow64) throw new InvalidOperationException("目标进程是 32 位，本修改器仅支持 64 位版本。");

            Native.IsWow64Process(Native.GetCurrentProcess(), out bool selfWow64);
            if (selfWow64) throw new InvalidOperationException("本修改器必须以 64 位运行。");

            var stub = BuildTrampoline();
            _stubAddr = Native.VirtualAllocEx(Handle, IntPtr.Zero, (IntPtr)stub.Length,
                Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_EXECUTE_READWRITE);
            if (_stubAddr == IntPtr.Zero) throw new InvalidOperationException("远程分配跳板内存失败。");

            _blockAddr = Native.VirtualAllocEx(Handle, IntPtr.Zero, (IntPtr)BlockSize,
                Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (_blockAddr == IntPtr.Zero) throw new InvalidOperationException("远程分配参数块失败。");

            WriteBytes(_stubAddr, stub);
        }

        /// <summary>枚举目标进程已加载模块，取基址（用于把 DLL 的 RVA 换成目标里的绝对地址）。</summary>
        public IntPtr GetModuleBase(string moduleName)
        {
            if (_moduleCache.TryGetValue(moduleName, out var cached)) return cached;

            IntPtr snap = Native.CreateToolhelp32Snapshot(
                Native.TH32CS_SNAPMODULE | Native.TH32CS_SNAPMODULE32, Pid);
            if (snap == (IntPtr)(-1)) return IntPtr.Zero;

            try
            {
                var me = new Native.MODULEENTRY32W();
                me.dwSize = (uint)Marshal.SizeOf(typeof(Native.MODULEENTRY32W));
                if (!Native.Module32FirstW(snap, ref me)) return IntPtr.Zero;

                do
                {
                    if (string.Equals(me.szModule, moduleName, StringComparison.OrdinalIgnoreCase))
                    {
                        _moduleCache[moduleName] = me.modBaseAddr;
                        return me.modBaseAddr;
                    }
                } while (Native.Module32NextW(snap, ref me));
            }
            finally
            {
                Native.CloseHandle(snap);
            }

            return IntPtr.Zero;
        }

        public byte[] Read(IntPtr addr, int size)
        {
            var b = new byte[size];
            if (!Native.ReadProcessMemory(Handle, addr, b, size, out var read) || read.ToInt64() != size)
                throw new InvalidOperationException("读取远程内存失败 @0x" + addr.ToInt64().ToString("X"));
            return b;
        }

        public bool TryRead(IntPtr addr, byte[] buf, int size)
        {
            if (addr == IntPtr.Zero) return false;
            return Native.ReadProcessMemory(Handle, addr, buf, size, out var read) && read.ToInt64() == size;
        }

        public void WriteBytes(IntPtr addr, byte[] data)
        {
            if (!Native.WriteProcessMemory(Handle, addr, data, data.Length, out var written)
                || written.ToInt64() != data.Length)
                throw new InvalidOperationException("写入远程内存失败 @0x" + addr.ToInt64().ToString("X"));
        }

        public T ReadStruct<T>(IntPtr addr) where T : struct
        {
            int size = Marshal.SizeOf(typeof(T));
            var b = Read(addr, size);
            var h = GCHandle.Alloc(b, GCHandleType.Pinned);
            try { return (T)Marshal.PtrToStructure(h.AddrOfPinnedObject(), typeof(T)); }
            finally { h.Free(); }
        }

        public void WriteStruct<T>(IntPtr addr, T value) where T : struct
        {
            int size = Marshal.SizeOf(typeof(T));
            var b = new byte[size];
            var h = GCHandle.Alloc(b, GCHandleType.Pinned);
            try { Marshal.StructureToPtr(value, h.AddrOfPinnedObject(), false); }
            finally { h.Free(); }
            WriteBytes(addr, b);
        }

        public IntPtr ReadPtr(IntPtr addr)
        {
            var b = Read(addr, 8);
            return (IntPtr)BitConverter.ToInt64(b, 0);
        }

        public void WritePtr(IntPtr addr, IntPtr value)
        {
            WriteBytes(addr, BitConverter.GetBytes(value.ToInt64()));
        }

        public int ReadInt32(IntPtr addr) => BitConverter.ToInt32(Read(addr, 4), 0);
        public long ReadInt64(IntPtr addr) => BitConverter.ToInt64(Read(addr, 8), 0);
        public float ReadSingle(IntPtr addr) => BitConverter.ToSingle(Read(addr, 4), 0);
        public double ReadDouble(IntPtr addr) => BitConverter.ToDouble(Read(addr, 8), 0);
        public byte ReadByte(IntPtr addr) => Read(addr, 1)[0];
        public bool ReadBool(IntPtr addr) => Read(addr, 1)[0] != 0;

        public void WriteInt32(IntPtr addr, int v) => WriteBytes(addr, BitConverter.GetBytes(v));
        public void WriteInt64(IntPtr addr, long v) => WriteBytes(addr, BitConverter.GetBytes(v));
        public void WriteSingle(IntPtr addr, float v) => WriteBytes(addr, BitConverter.GetBytes(v));
        public void WriteDouble(IntPtr addr, double v) => WriteBytes(addr, BitConverter.GetBytes(v));
        public void WriteByte(IntPtr addr, byte v) => WriteBytes(addr, new[] { v });
        public void WriteBool(IntPtr addr, bool v) => WriteByte(addr, (byte)(v ? 1 : 0));

        /// <summary>
        /// Mono 线程登记用。设置后，每次远程调用都会先 attach、调用完再 detach，
        /// 避免外部线程在 Mono 里留下「死线程」，否则下一次 GC 会把游戏带崩。
        /// </summary>
        public IntPtr MonoAttachFn { get; set; }
        public IntPtr MonoDetachFn { get; set; }
        public IntPtr MonoDomain { get; set; }

        /// <summary>在目标进程里调用 fn(a0..a3)，返回其返回值（当作 IntPtr）。</summary>
        public IntPtr Call(IntPtr fn, params IntPtr[] args)
        {
            if (fn == IntPtr.Zero) throw new ArgumentException("远程函数地址为空");
            if (args.Length > MaxArgs) throw new ArgumentException("远程调用最多支持 " + MaxArgs + " 个参数");

            lock (_lock)
            {
                Array.Clear(_buf, 0, _buf.Length);
                BitConverter.GetBytes(fn.ToInt64()).CopyTo(_buf, OffFn);
                BitConverter.GetBytes(MonoAttachFn.ToInt64()).CopyTo(_buf, OffAttachFn);
                BitConverter.GetBytes(MonoDomain.ToInt64()).CopyTo(_buf, OffDomain);
                BitConverter.GetBytes(MonoDetachFn.ToInt64()).CopyTo(_buf, OffDetachFn);
                for (int i = 0; i < args.Length; i++)
                    BitConverter.GetBytes(args[i].ToInt64()).CopyTo(_buf, OffArg + i * 8);

                WriteBytes(_blockAddr, _buf);

                IntPtr th = Native.CreateRemoteThread(Handle, IntPtr.Zero, IntPtr.Zero,
                    _stubAddr, _blockAddr, 0, out int tid);
                if (th == IntPtr.Zero)
                    throw new InvalidOperationException("创建远程线程失败 (错误码 " + Marshal.GetLastWin32Error() + ")。游戏可能已经退出。");

                try
                {
                    uint wait = Native.WaitForSingleObject(th, 10000);
                    if (wait != 0) throw new InvalidOperationException("远程调用超时。");
                }
                finally
                {
                    Native.CloseHandle(th);
                }

                var ret = Read(_blockAddr, BlockSize);
                return (IntPtr)BitConverter.ToInt64(ret, OffRet);
            }
        }

        /// <summary>把托管字符串写入目标进程（UTF-8 + NUL），返回远程地址。用完需 FreeRemote。</summary>
        public IntPtr WriteUtf8String(string s)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(s);
            var withNul = new byte[bytes.Length + 1];
            Array.Copy(bytes, withNul, bytes.Length);

            IntPtr mem = Native.VirtualAllocEx(Handle, IntPtr.Zero, (IntPtr)withNul.Length,
                Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (mem == IntPtr.Zero) throw new InvalidOperationException("远程分配字符串失败。");
            WriteBytes(mem, withNul);
            return mem;
        }

        public void FreeRemote(IntPtr mem)
        {
            if (mem != IntPtr.Zero) Native.VirtualFreeEx(Handle, mem, IntPtr.Zero, Native.MEM_RELEASE);
        }

        /// <summary>在目标进程里连续分配一小块可写内存（用于拼参数结构）。</summary>
        public IntPtr Alloc(int size)
        {
            IntPtr mem = Native.VirtualAllocEx(Handle, IntPtr.Zero, (IntPtr)size,
                Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (mem == IntPtr.Zero) throw new InvalidOperationException("远程分配 " + size + " 字节失败。");
            return mem;
        }

        public bool IsAlive
        {
            get
            {
                try { return !Process.HasExited; }
                catch { return false; }
            }
        }

        public void Dispose()
        {
            if (_stubAddr != IntPtr.Zero) Native.VirtualFreeEx(Handle, _stubAddr, IntPtr.Zero, Native.MEM_RELEASE);
            if (_blockAddr != IntPtr.Zero) Native.VirtualFreeEx(Handle, _blockAddr, IntPtr.Zero, Native.MEM_RELEASE);
            if (Handle != IntPtr.Zero) Native.CloseHandle(Handle);
            _stubAddr = _blockAddr = IntPtr.Zero;
            Handle = IntPtr.Zero;
        }
    }
}
