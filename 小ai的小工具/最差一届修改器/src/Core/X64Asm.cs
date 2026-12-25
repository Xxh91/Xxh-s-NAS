using System;
using System.Collections.Generic;

namespace NahTrainer.Core
{
    internal enum Reg
    {
        Rax = 0, Rcx = 1, Rdx = 2, Rbx = 3, Rsp = 4, Rbp = 5, Rsi = 6, Rdi = 7,
        R8 = 8, R9 = 9, R10 = 10, R11 = 11, R12 = 12, R13 = 13, R14 = 14, R15 = 15
    }

    /// <summary>
    /// 极简 x64 机器码生成器。只需要够写远程跳板的那几条指令，
    /// 但支持标签和短跳转，省得手算偏移出错。
    /// </summary>
    internal sealed class X64Asm
    {
        private struct Fixup
        {
            public int At;          // 占位字节位置
            public string Label;
            public byte Opcode;     // 0xEB / 0x74 / 0x75
        }

        private readonly List<byte> _c = new List<byte>();
        private readonly Dictionary<string, int> _labels = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<Fixup> _fixups = new List<Fixup>();

        public int Here => _c.Count;

        public void Mark(string label) => _labels[label] = _c.Count;

        private void Emit(params byte[] b) => _c.AddRange(b);

        private static byte Rex(bool w, Reg reg, Reg rm)
        {
            int v = 0x40;
            if (w) v |= 0x08;
            if (((int)reg & 8) != 0) v |= 0x04;
            if (((int)rm & 8) != 0) v |= 0x01;
            return (byte)v;
        }

        private void EmitRex(bool w, Reg reg, Reg rm)
        {
            byte rex = Rex(w, reg, rm);
            if (rex != 0x40) Emit(rex);
        }

        private static byte ModRm(int mod, int reg, int rm) => (byte)((mod << 6) | ((reg & 7) << 3) | (rm & 7));

        // ---- 指令 ----

        public void Push(Reg r)
        {
            if (r >= Reg.R8) Emit(0x41);
            Emit((byte)(0x50 + ((int)r & 7)));
        }

        public void Pop(Reg r)
        {
            if (r >= Reg.R8) Emit(0x41);
            Emit((byte)(0x58 + ((int)r & 7)));
        }

        public void Mov(Reg dst, long imm64)
        {
            EmitRex(true, Reg.Rax, dst);       // B8+rd，寄存器在 rm 位
            Emit((byte)(0xB8 + ((int)dst & 7)));
            Emit(BitConverter.GetBytes(imm64));
        }

        /// <summary>mov dst, src（64 位寄存器间搬运）</summary>
        public void MovReg(Reg dst, Reg src)
        {
            EmitRex(true, src, dst);
            Emit(0x89);
            Emit(ModRm(3, (int)src, (int)dst));
        }

        /// <summary>mov dst, [base + disp8]</summary>
        public void MovFromMem(Reg dst, Reg baseReg, int disp8)
        {
            EmitRex(true, dst, baseReg);
            Emit(0x8B);
            Emit(ModRm(1, (int)dst, (int)baseReg));
            Emit((byte)disp8);
        }

        /// <summary>mov [base + disp8], src</summary>
        public void MovToMem(Reg baseReg, int disp8, Reg src)
        {
            EmitRex(true, src, baseReg);
            Emit(0x89);
            Emit(ModRm(1, (int)src, (int)baseReg));
            Emit((byte)disp8);
        }

        /// <summary>mov dword ptr [base], imm32</summary>
        public void MovDwordToMem(Reg baseReg, int imm32)
        {
            EmitRex(false, Reg.Rax, baseReg);
            Emit(0xC7);
            Emit(ModRm(0, 0, (int)baseReg));
            Emit(BitConverter.GetBytes(imm32));
        }

        public void Call(Reg r)
        {
            EmitRex(false, Reg.Rax, r);
            Emit(0xFF);
            Emit(ModRm(3, 2, (int)r));
        }

        public void Test(Reg r, Reg r2)
        {
            EmitRex(true, r, r2);
            Emit(0x85);
            Emit(ModRm(3, (int)r, (int)r2));
        }

        public void CmpEaxImm8(byte imm)
        {
            Emit(0x83, 0xF8, imm);
        }

        public void XorEaxEax() => Emit(0x31, 0xC0);

        public void Xor(Reg a, Reg b)
        {
            EmitRex(true, a, b);
            Emit(0x31);
            Emit(ModRm(3, (int)a, (int)b));
        }

        public void Ret() => Emit(0xC3);

        public void Pause() => Emit(0xF3, 0x90);

        public void Nop() => Emit(0x90);

        public void SubRsp(byte imm8) => Emit(0x48, 0x83, 0xEC, imm8);

        public void AddRsp(byte imm8) => Emit(0x48, 0x83, 0xC4, imm8);

        public void Jmp(string label) => Jump(0xEB, label);
        public void Jz(string label) => Jump(0x74, label);
        public void Jnz(string label) => Jump(0x75, label);

        private void Jump(byte opcode, string label)
        {
            Emit(opcode, 0x00);
            _fixups.Add(new Fixup { At = _c.Count - 1, Label = label, Opcode = opcode });
        }

        /// <summary>把所有跳转的偏移回填，返回最终机器码。</summary>
        public byte[] Build()
        {
            foreach (var fx in _fixups)
            {
                if (!_labels.TryGetValue(fx.Label, out int target))
                    throw new InvalidOperationException("未定义的标签: " + fx.Label);

                int rel = target - (fx.At + 1);
                if (rel < -128 || rel > 127)
                    throw new InvalidOperationException("短跳转超出范围: " + fx.Label + " (" + rel + ")");

                _c[fx.At] = unchecked((byte)(sbyte)rel);
            }
            return _c.ToArray();
        }
    }
}
