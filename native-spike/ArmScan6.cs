using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;

// Spike v4: AArch64 -> C/x86_64 con flags, ramas, llamadas, bucles, mul/div, bitfields, literales (spike)
class ArmScan6
{
    class Sec { public string Name; public ulong Addr, Off, Size, EntSize; public uint Link; }
    class Fn { public string Name; public ulong Addr, Size; }
    class Ins
    {
        public string op; public int rd = -1, rn = -1, rm = -1, rt2 = -1, w = 64, ty = 0, amt = 0, bytes = 0, sh = 0, cc = 0, opc = 0, bit = 0;
        public ulong imm = 0, addr = 0; public long off = 0;
        public bool sub = false, invert = false, sign = false, dest64 = true, setFlags = false;
        public int target = -1; public bool tail = false;
    }
    class Tr { public List<Ins> ins; public Fn fn; public ulong addr; public bool hasBranches; }
    static bool RealMode = false;
    static bool SplitChunkMode = false;
    static bool OutDirMode = false;
    static string OutDir = "";
    static int SplitTake = 0, SplitSkip = 0, SplitCount = -1;
    static string CallArm(string addr) { return RealMode ? "call_arm(" + addr + ",x0,x1,x2,x3,x4,x5,x6,x7,x8,v0l,v0h,v1l,v1h,v2l,v2h,v3l,v3h,v4l,v4h,v5l,v5h,v6l,v6h,v7l,v7h)" : "ext_call(" + addr + "," + Args8() + ")"; }
    static string VecArgsDecl() { StringBuilder b = new StringBuilder(", uint64_t vl0, uint64_t vh0"); for (int i = 1; i < 8; i++) b.Append(", uint64_t vl" + i + ", uint64_t vh" + i); return b.ToString(); }
    static string VecArgs8() { StringBuilder b = new StringBuilder(); for (int i = 0; i < 8; i++) for (int k = 0; k < 2; k++) b.Append("," + (k == 0 ? "vl" : "vh") + i); return b.ToString(); }

    static byte[] data;
    static Sec textSec;
    static int OffOf(ulong va) { return (int)(va - textSec.Addr + textSec.Off); }
    static ulong U64(int o) { return BitConverter.ToUInt64(data, o); }
    static uint U32(int o) { return BitConverter.ToUInt32(data, o); }
    static ushort U16(int o) { return BitConverter.ToUInt16(data, o); }
    static string CStr(int off) { int e = off; while (data[e] != 0) e++; return Encoding.ASCII.GetString(data, off, e - off); }
    static ulong Ones(uint n) { return n >= 64 ? ulong.MaxValue : ((1UL << (int)n) - 1); }
    static ulong Ror(ulong v, uint r, int esize) { ulong mask = Ones((uint)esize); r %= (uint)esize; v &= mask; return ((v >> (int)r) | (v << (esize - (int)r))) & mask; }
    static long SignExt(ulong v, int bits) { ulong m = 1UL << (bits - 1); return (long)((v ^ m) - m); }

    static bool BitMask(uint w, int width, out ulong wmask)
    {
        wmask = 0;
        uint N = (w >> 22) & 1, immr = (w >> 16) & 0x3F, imms = (w >> 10) & 0x3F;
        uint v = ((N & 1) << 6) | ((~imms) & 0x3F);
        int len = -1;
        for (int b = 6; b >= 0; b--) if (((v >> b) & 1) != 0) { len = b; break; }
        if (len < 1) return false;
        int esize = 1 << len;
        if (esize > width) return false;
        uint S = imms & (uint)(esize - 1), R = immr & (uint)(esize - 1);
        ulong welem = (S == (uint)(esize - 1)) ? Ones((uint)esize) : Ones(S + 1);
        welem = Ror(welem, R, esize);
        for (int i = 0; i < width; i += esize) wmask |= welem << i;
        return true;
    }

    static bool Decode(uint w, out Ins ins)
    {
        ins = null;
        if (w == 0xD65F03C0u) { ins = new Ins(); ins.op = "ret"; return true; }
        uint top9 = w & 0xFF800000u;
        int width = ((w >> 31) & 1) != 0 ? 64 : 32;

        // Hints / BTI / PAC / barreras: no-op
        if ((w & 0xFFFFF000u) == 0xD5032000u || (w & 0xFFFFF000u) == 0xD5033000u) { ins = new Ins(); ins.op = "skip"; return true; }
        if (w == 0xD65F0BFFu || w == 0xD65F0FFFu) { ins = new Ins(); ins.op = "ret"; return true; }
        // BRK (trap): se modela como retorno determinista
        if ((w & 0xFFE00000u) == 0xD4200000u) { ins = new Ins(); ins.op = "ret"; return true; }
        // MRS / MSR (sistema): TPIDR_EL0 usa base TLS; resto constante determinista; MSR no-op
        if ((w & 0xFFFFFFE0u) == 0xD53BD040u)
        {
            ins = new Ins(); ins.op = "mrs_tp"; ins.rd = (int)(w & 31); ins.w = 64; return true;
        }
        if ((w & 0xFFF00000u) == 0xD5300000u)
        {
            ins = new Ins(); ins.op = "mrs"; ins.rd = (int)(w & 31); ins.w = 64;
            ins.imm = 0x7F0000000000UL | (ulong)((w >> 5) & 0x7FFFu); return true;
        }
        if ((w & 0xFFF00000u) == 0xD5100000u) { ins = new Ins(); ins.op = "skip"; return true; }

        // MOVZ / MOVN / MOVK
        if (top9 == 0x52800000u || top9 == 0xD2800000u || top9 == 0x12800000u || top9 == 0x92800000u || top9 == 0x72800000u || top9 == 0xF2800000u)
        {
            int rd = (int)(w & 0x1F), hw = (int)((w >> 21) & 3);
            if (width == 32 && hw > 1) return false;
            ulong imm = (ulong)((w >> 5) & 0xFFFF) << (hw * 16);
            ins = new Ins(); ins.rd = rd; ins.w = width; ins.imm = imm; ins.sh = hw * 16;
            ins.op = (top9 == 0x52800000u || top9 == 0xD2800000u) ? "movz" : ((top9 == 0x12800000u || top9 == 0x92800000u) ? "movn" : "movk");
            return true;
        }
        // AND/ORR/EOR/ANDS inmediato
        {
            string op = null;
            if (top9 == 0x12000000u || top9 == 0x92000000u) op = "andimm";
            else if (top9 == 0x32000000u || top9 == 0xB2000000u) op = "orrimm";
            else if (top9 == 0x52000000u || top9 == 0xD2000000u) op = "eorimm";
            else if (top9 == 0x72000000u || top9 == 0xF2000000u) op = "andsimm";
            if (op != null)
            {
                ulong mask; if (!BitMask(w, width, out mask)) return false;
                ins = new Ins(); ins.op = op; ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.w = width; ins.imm = mask;
                ins.setFlags = op == "andsimm";
                return true;
            }
        }
        // ADD/SUB inmediato (+S)
        {
            uint t = top9;
            if (t == 0x11000000u || t == 0x31000000u || t == 0x51000000u || t == 0x71000000u || t == 0x91000000u || t == 0xB1000000u || t == 0xD1000000u || t == 0xF1000000u)
            {
                bool S = ((w >> 29) & 1) != 0, sub = ((w >> 30) & 1) != 0;
                int rd = (int)(w & 31), rn = (int)((w >> 5) & 31);
                uint sh = (w >> 22) & 3; if (sh > 1) return false;
                ulong imm = (ulong)(((w >> 10) & 0xFFF) << (int)(sh * 12));
                // rn/rd 31: SP leido como 0 (toy) y escritura a SP ignorada; flags en S
                ins = new Ins(); ins.op = S ? (sub ? "subsimm" : "addsimm") : (sub ? "subimm" : "addimm");
                ins.sub = sub; ins.setFlags = S; ins.rd = rd; ins.rn = rn; ins.w = width; ins.imm = imm;
                return true;
            }
        }
        // ADD/SUB registros desplazados (+S)
        {
            uint m = w & 0xFF200000u;
            if (m == 0x0B000000u || m == 0x2B000000u || m == 0x4B000000u || m == 0x6B000000u ||
                m == 0x8B000000u || m == 0xAB000000u || m == 0xCB000000u || m == 0xEB000000u)
            {
                int shift = (int)((w >> 22) & 3); if (shift > 2) return false;
                int amt = (int)((w >> 10) & 63); if (amt >= width) return false;
                bool S = ((w >> 29) & 1) != 0, sub = ((w >> 30) & 1) != 0;
                ins = new Ins(); ins.op = S ? (sub ? "subsreg" : "addsreg") : (sub ? "subreg" : "addreg");
                ins.sub = sub; ins.setFlags = S;
                ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31);
                ins.w = width; ins.ty = shift; ins.amt = amt;
                return true;
            }
        }
        // AND/ORR/EOR/BIC/ORN/EON/ANDS/BICS registros desplazados
        if ((w & 0x1F000000u) == 0x0A000000u)
        {
            int shift = (int)((w >> 22) & 3);
            int amt = (int)((w >> 10) & 63); if (amt >= width) return false;
            ins = new Ins(); ins.op = "logreg";
            ins.opc = (int)((w >> 29) & 3); ins.invert = ((w >> 21) & 1) != 0; ins.setFlags = ins.opc == 3;
            ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31);
            ins.w = width; ins.ty = shift; ins.amt = amt;
            return true;
        }
        // LSL/LSR/ASR inmediato via UBFM/SBFM + bitfield generico (BFM)
        if (top9 == 0x53000000u || top9 == 0x13000000u || top9 == 0xD3000000u || top9 == 0x93000000u || top9 == 0x33000000u || top9 == 0xB3000000u)
        {
            bool x = top9 == 0xD3000000u || top9 == 0x93000000u || top9 == 0xB3000000u;
            bool sbfm = top9 == 0x13000000u || top9 == 0x93000000u;
            bool bfm = top9 == 0x33000000u || top9 == 0xB3000000u;
            if (x && ((w >> 22) & 1) == 0) return false;
            if (!x && ((w >> 22) & 1) != 0) return false;
            int immr = (int)((w >> 16) & 63), imms = (int)((w >> 10) & 63), size = x ? 64 : 32;
            if (immr >= size || imms >= size) return false;
            int S = imms, R = immr, amt = -1, ty = -1;
            if (!bfm)
            {
                if (S == size - 1 && R == 0) { ty = 0; amt = 0; }
                else if (!sbfm)
                {
                    if (S < size - 1 && R == ((S + 1) & (size - 1))) { ty = 0; amt = size - 1 - S; }
                    else if (R == size - 1 - S) { ty = 1; amt = size - 1 - S; }
                }
                else if (S < size - 1 && R == size - 1 - S) { ty = 2; amt = size - 1 - S; }
            }
            if (amt < 0)
            {
                ins = new Ins(); ins.op = bfm ? "bfm" : (sbfm ? "sbfm" : "ubfm"); ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.w = size; ins.amt = immr; ins.bit = imms;
                return true;
            }
            ins = new Ins(); ins.op = "shiftimm"; ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.w = size; ins.ty = ty; ins.amt = amt;
            return true;
        }
        // EXTR (extraer de Rn:Rm, tambien ROR inmediato si Rn==Rm)
        if ((w & 0x7FA00000u) == 0x13800000u)
        {
            if (((w >> 22) & 1) != (uint)((w >> 31) & 1)) return false;
            int imm = (int)((w >> 10) & 63); if (imm >= width) return false;
            ins = new Ins(); ins.op = "extr"; ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31); ins.w = width; ins.amt = imm;
            return true;
        }
        // ADR / ADRP
        if ((w & 0x9F000000u) == 0x10000000u || (w & 0x9F000000u) == 0x90000000u)
        {
            bool pg = ((w >> 31) & 1) != 0;
            long imm = SignExt((ulong)((((w >> 5) & 0x7FFFF) << 2) | ((w >> 29) & 3)), 21);
            ins = new Ins(); ins.op = pg ? "adrp" : "adr"; ins.rd = (int)(w & 31); ins.w = 64; ins.off = imm;
            return true;
        }
        // ADD/SUB registro extendido (+S) - tambien con SP(31)
        if ((w & 0x7FE00000u) == 0x0B200000u || (w & 0x7FE00000u) == 0x2B200000u || (w & 0x7FE00000u) == 0x4B200000u || (w & 0x7FE00000u) == 0x6B200000u)
        {
            bool S = ((w >> 29) & 1) != 0, sub = ((w >> 30) & 1) != 0;
            int imm3 = (int)((w >> 10) & 7); if (imm3 > 4) return false;
            int opt = (int)((w >> 13) & 7);
            ins = new Ins(); ins.op = "addext"; ins.sub = sub; ins.setFlags = S; ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31); ins.ty = opt; ins.amt = imm3; ins.w = width;
            return true;
        }
        // MADD / MSUB (MUL = MADD con Ra=31)
        if ((w & 0x7FE00000u) == 0x1B000000u)
        {
            ins = new Ins(); ins.op = "madd"; ins.sub = ((w >> 15) & 1) != 0;
            ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31); ins.rt2 = (int)((w >> 10) & 31); ins.w = width;
            return true;
        }
        // Data-processing 2 fuente: UDIV/SDIV/LSLV/LSRV/ASRV/RORV
        {
            uint m = w & 0x7FE00000u;
            if (m == 0x1AC00000u)
            {
                int op2 = (int)((w >> 10) & 0x3F); string no = null;
                if (op2 == 0x02) no = "udiv"; else if (op2 == 0x03) no = "sdiv";
                else if (op2 == 0x08) no = "lslv"; else if (op2 == 0x09) no = "lsrv"; else if (op2 == 0x0A) no = "asrv"; else if (op2 == 0x0B) no = "rorv";
                if (no != null)
                {
                    ins = new Ins(); ins.op = no; ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31); ins.w = width;
                    return true;
                }
            }
        }
        // DP 1 fuente: RBIT/REV16/REV32/REV/CLZ/CLS
        {
            uint mm = w & 0xFFFFFC00u; string no = null;
            if (mm == 0x5AC00000u) no = "rbit"; else if (mm == 0x5AC00400u) no = "rev16"; else if (mm == 0x5AC00800u) no = "rev"; else if (mm == 0x5AC01000u) no = "clz"; else if (mm == 0x5AC01400u) no = "cls";
            else if (mm == 0xDAC00000u) no = "rbit"; else if (mm == 0xDAC00400u) no = "rev16"; else if (mm == 0xDAC00800u) no = "rev32"; else if (mm == 0xDAC00C00u) no = "rev"; else if (mm == 0xDAC01000u) no = "clz"; else if (mm == 0xDAC01400u) no = "cls";
            if (no != null) { ins = new Ins(); ins.op = no; ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.w = ((w >> 31) & 1) != 0 ? 64 : 32; return true; }
        }
        // LDR/STR (registro con extension y escala): opc 00 store, 01 load zero, 10 load sign->64, 11 load sign->32
        if ((w & 0x3F200C00u) == 0x38200800u)
        {
            int size = (int)((w >> 30) & 3), opc = (int)((w >> 22) & 3);
            if (size == 3 && opc >= 2) return false;
            bool store = opc == 0, sign = opc >= 2, d64 = opc != 3;
            ins = new Ins(); ins.op = store ? "storereg" : "loadreg"; ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31); ins.rd = (int)(w & 31);
            ins.bytes = 1 << size; ins.sign = sign; ins.dest64 = d64; ins.ty = (int)((w >> 13) & 7); ins.amt = (int)((w >> 12) & 1); ins.w = 64;
            return true;
        }
        // LDR literal (W/X/SW); PRFM -> skip
        if ((w & 0x3F000000u) == 0x18000000u)
        {
            int opc = (int)((w >> 30) & 3);
            if (opc == 3) { ins = new Ins(); ins.op = "skip"; return true; }
            ins = new Ins(); ins.op = "ldlit"; ins.rd = (int)(w & 31); ins.bytes = opc == 1 ? 8 : 4; ins.sign = opc == 2; ins.dest64 = true; ins.off = SignExt((w >> 5) & 0x7FFFFu, 19) * 4; ins.w = 64;
            return true;
        }
        // LDR literal SIMD&FP (S/D/Q): bit26 (V)=1
        if ((w & 0x3F000000u) == 0x1C000000u)
        {
            int opc = (int)((w >> 30) & 3);
            if (opc == 3) return false;
            ins = new Ins(); ins.op = "vldlit"; ins.rd = (int)(w & 31); ins.bytes = opc == 0 ? 4 : opc == 1 ? 8 : 16;
            ins.off = SignExt((w >> 5) & 0x7FFFFu, 19) * 4;
            return true;
        }
        // ADC/ADCS/SBC/SBCS (registro)
        if ((w & 0x1FE0FC00u) == 0x1A000000u)
        {
            ins = new Ins(); ins.op = "adcsub"; ins.sub = ((w >> 30) & 1) != 0; ins.setFlags = ((w >> 29) & 1) != 0;
            ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31); ins.w = width;
            return true;
        }
        // CSEL / CSINC / CSINV / CSNEG
        if ((w & 0x3FE00800u) == 0x1A800000u)
        {
            ins = new Ins(); ins.op = "csel";
            ins.ty = (int)((((w >> 30) & 1) << 1) | ((w >> 10) & 1)); // 0 Rm, 1 Rm+1, 2 ~Rm, 3 -Rm
            ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31);
            ins.cc = (int)((w >> 12) & 15); ins.w = width;
            return true;
        }
        // B / BL
        if ((w & 0xFC000000u) == 0x14000000u || (w & 0xFC000000u) == 0x94000000u)
        {
            ins = new Ins(); ins.op = (w & 0xFC000000u) == 0x14000000u ? "b" : "bl";
            ins.off = SignExt(w & 0x03FFFFFFu, 26) * 4;
            return true;
        }
        // B.cond
        if ((w & 0xFF000010u) == 0x54000000u)
        {
            int cc = (int)(w & 15); if (cc == 15) return false;
            ins = new Ins(); ins.op = "bcond"; ins.cc = cc; ins.off = SignExt((w >> 5) & 0x7FFFFu, 19) * 4;
            return true;
        }
        // CBZ / CBNZ
        if ((w & 0x7E000000u) == 0x34000000u)
        {
            ins = new Ins(); ins.op = ((w >> 24) & 1) != 0 ? "cbnz" : "cbz"; ins.w = ((w >> 31) & 1) != 0 ? 64 : 32;
            ins.rd = (int)(w & 31); ins.off = SignExt((w >> 5) & 0x7FFFFu, 19) * 4;
            return true;
        }
        // TBZ / TBNZ
        if ((w & 0x7E000000u) == 0x36000000u)
        {
            ins = new Ins(); ins.op = ((w >> 24) & 1) != 0 ? "tbnz" : "tbz";
            ins.bit = (int)((((w >> 31) & 1) << 5) | ((w >> 19) & 0x1F));
            ins.rd = (int)(w & 31); ins.off = SignExt((w >> 5) & 0x3FFFu, 14) * 4;
            ins.w = ins.bit >= 32 ? 64 : 32;
            return true;
        }
        // BR / BLR / RET
        if ((w & 0xFFFFFC1Fu) == 0xD61F0000u || (w & 0xFFFFFC1Fu) == 0xD63F0000u || (w & 0xFFFFFC1Fu) == 0xD65F0000u)
        {
            ins = new Ins(); ins.rn = (int)((w >> 5) & 31);
            if ((w & 0xFFFFFC1Fu) == 0xD61F0000u) ins.op = "br";
            else if ((w & 0xFFFFFC1Fu) == 0xD63F0000u) ins.op = "blr";
            else ins.op = "ret";
            return true;
        }
        // Cargas/almacenes con offset sin escalar
        {
            uint m = w & 0xFFC00000u;
            string lk = null; int bytes = 0; bool sign = false, d64 = true;
            if (m == 0x39000000u) { lk = "store"; bytes = 1; }
            else if (m == 0x39400000u) { lk = "load"; bytes = 1; }
            else if (m == 0x39800000u) { lk = "load"; bytes = 1; sign = true; d64 = true; }
            else if (m == 0x39C00000u) { lk = "load"; bytes = 1; sign = true; d64 = false; }
            else if (m == 0x79000000u) { lk = "store"; bytes = 2; }
            else if (m == 0x79400000u) { lk = "load"; bytes = 2; }
            else if (m == 0x79800000u) { lk = "load"; bytes = 2; sign = true; d64 = true; }
            else if (m == 0x79C00000u) { lk = "load"; bytes = 2; sign = true; d64 = false; }
            else if (m == 0xB9000000u) { lk = "store"; bytes = 4; }
            else if (m == 0xB9400000u) { lk = "load"; bytes = 4; }
            else if (m == 0xB9800000u) { lk = "load"; bytes = 4; sign = true; d64 = true; }
            else if (m == 0xF9000000u) { lk = "store"; bytes = 8; }
            else if (m == 0xF9400000u) { lk = "load"; bytes = 8; }
            if (lk != null)
            {
                // rn=31 (SP) se lee como 0 en el juguete
                ins = new Ins(); ins.op = lk; ins.rn = (int)((w >> 5) & 31); ins.rd = (int)(w & 31);
                ins.bytes = bytes; ins.sign = sign; ins.dest64 = d64; ins.imm = (ulong)(((w >> 10) & 0xFFF) * (uint)bytes);
                return true;
            }
        }
        // LDR/STR inmediato sin escalar / pre-index / post-index (LDUR/STUR...)
        if ((w & 0x3F200000u) == 0x38000000u)
        {
            int size = (int)((w >> 30) & 3), opc = (int)((w >> 22) & 3);
            if (size == 3 && opc == 2) { ins = new Ins(); ins.op = "skip"; return true; } // PRFUM
            if (size == 3 && opc >= 2) return false;
            int mode = (int)((w >> 10) & 3); // 0/2 unscaled, 1 post, 3 pre
            int imm9 = (int)SignExt((w >> 12) & 0x1FFu, 9);
            bool sign = opc >= 2, d64 = opc != 3;
            ins = new Ins(); ins.op = opc == 0 ? "stimm" : "ldimm"; ins.rn = (int)((w >> 5) & 31); ins.rd = (int)(w & 31);
            ins.bytes = 1 << size; ins.sign = sign; ins.dest64 = d64; ins.imm = (ulong)(long)imm9; ins.opc = mode; ins.w = 64;
            return true;
        }
        // STP / LDP (offset, pre-index, post-index)
        {
            uint m = w & 0xFFC00000u;
            string lk = null; int bytes = 0, mode = 0; // mode: 0 offset, 1 pre, 2 post
            if (m == 0xA9000000u) { lk = "stp"; bytes = 8; }
            else if (m == 0xA9400000u) { lk = "ldp"; bytes = 8; }
            else if (m == 0xA9800000u) { lk = "stp"; bytes = 8; mode = 1; }
            else if (m == 0xA9C00000u) { lk = "ldp"; bytes = 8; mode = 1; }
            else if (m == 0xA8800000u) { lk = "stp"; bytes = 8; mode = 2; }
            else if (m == 0xA8C00000u) { lk = "ldp"; bytes = 8; mode = 2; }
            else if (m == 0x29000000u) { lk = "stp"; bytes = 4; }
            else if (m == 0x29400000u) { lk = "ldp"; bytes = 4; }
            else if (m == 0x29800000u) { lk = "stp"; bytes = 4; mode = 1; }
            else if (m == 0x29C00000u) { lk = "ldp"; bytes = 4; mode = 1; }
            else if (m == 0x28800000u) { lk = "stp"; bytes = 4; mode = 2; }
            else if (m == 0x28C00000u) { lk = "ldp"; bytes = 4; mode = 2; }
            else if (m == 0x69400000u) { lk = "ldpsw"; bytes = 4; }
            else if (m == 0x69C00000u) { lk = "ldpsw"; bytes = 4; mode = 1; }
            else if (m == 0x68C00000u) { lk = "ldpsw"; bytes = 4; mode = 2; }
            if (lk != null)
            {
                ins = new Ins(); ins.op = lk; ins.rn = (int)((w >> 5) & 31); ins.rd = (int)(w & 31); ins.rt2 = (int)((w >> 10) & 31);
                ins.bytes = bytes; ins.imm = (ulong)(long)((int)SignExt((w >> 15) & 0x7F, 7) * bytes); ins.opc = mode;
                return true;
            }
        }
        // LDR/STR (immediate, SIMD&FP): offset sin escalar / unscaled / pre / post
        if ((w & 0x3E000000u) == 0x3C000000u)
        {
            int size = (int)((w >> 30) & 3), opc = (int)((w >> 22) & 3);
            int bytes; bool load;
            if (opc >= 2) { if (size != 0) return false; bytes = 16; load = opc == 3; }
            else { bytes = 1 << size; load = opc == 1; }
            bool off = ((w >> 24) & 1) != 0;
            ins = new Ins(); ins.op = load ? "vld" : "vst";
            ins.rn = (int)((w >> 5) & 31); ins.rd = (int)(w & 31); ins.bytes = bytes; ins.w = 64;
            if (off) { ins.opc = 0; ins.imm = (ulong)(((w >> 10) & 0xFFF) * (uint)bytes); }
            else { ins.opc = (int)((w >> 10) & 3); ins.imm = (ulong)SignExt((w >> 12) & 0x1FFu, 9); }
            return true;
        }
        // LDP/STP (SIMD&FP)
        if ((w & 0x3E000000u) == 0x2C000000u)
        {
            int size = (int)((w >> 30) & 3);
            if (size == 3) return false;
            int bytes = 4 << size;
            bool load = ((w >> 22) & 1) != 0;
            int b24 = (int)((w >> 24) & 1), b23 = (int)((w >> 23) & 1), mode;
            if (b24 == 1 && b23 == 0) mode = 0; else if (b24 == 1 && b23 == 1) mode = 1; else if (b24 == 0 && b23 == 1) mode = 2; else return false;
            ins = new Ins(); ins.op = load ? "vldp" : "vstp";
            ins.rn = (int)((w >> 5) & 31); ins.rd = (int)(w & 31); ins.rt2 = (int)((w >> 10) & 31);
            ins.bytes = bytes; ins.opc = mode;
            ins.imm = (ulong)(long)((int)SignExt((w >> 15) & 0x7F, 7) * bytes);
            return true;
        }
        // MOVI/MVNI vector cero (cmode 1110, imm8=0)
        if ((w & 0x9FF8FCFFu) == 0x0F00E400u) { ins = new Ins(); ins.op = "vmovi0"; ins.rd = (int)(w & 31); return true; }
        // SMADDL/SMSUBL/UMADDL/UMSUBL
        {
            uint mm = w & 0x7FE00000u;
            if (mm == 0x1B200000u || mm == 0x1BA00000u)
            {
                ins = new Ins(); ins.op = "maddl"; ins.ty = mm == 0x1BA00000u ? 1 : 0; ins.sub = ((w >> 15) & 1) != 0;
                ins.rd = (int)(w & 31); ins.rn = (int)((w >> 5) & 31); ins.rm = (int)((w >> 16) & 31); ins.rt2 = (int)((w >> 10) & 31); ins.w = 64;
                return true;
            }
        }
        if (DecFp(w, out ins)) return true;
        if (DecAtom(w, out ins)) return true;
        if (DecVec(w, out ins)) return true;
        return false;
    }

    static bool DecFp(uint w, out Ins ins)
    {
        ins = null; uint k = w & 0xFFFFFC00u;
        int rd = (int)(w & 31), rn = (int)((w >> 5) & 31), rm = (int)((w >> 16) & 31);
        if ((w & 0xFFC00000u) == 0xF9800000u || (w & 0xFFC00000u) == 0xF8A00000u || (w & 0xFFC00000u) == 0xF8800000u)
        { Ins q0 = new Ins(); q0.op = "skip"; ins = q0; return true; }
        // FMOV (immediate): 1E 0x1000, bit23=0, bit22: 0=double 1=single
        if ((w & 0xFF201FE0u) == 0x1E201000u && ((w >> 23) & 1) == 0)
        {
            bool single = ((w >> 22) & 1) != 0;
            Ins q = new Ins(); q.op = "fmov_imm"; q.ty = single ? 1 : 0; q.rd = rd;
            q.imm = FpImmBits((uint)((w >> 13) & 0xFF), single);
            ins = q; return true;
        }
        if (k == 0x1E220000u || k == 0x1E620000u || k == 0x9E220000u || k == 0x9E620000u ||
            k == 0x1E230000u || k == 0x1E630000u || k == 0x9E230000u || k == 0x9E630000u)
        {
            Ins q = new Ins(); q.op = (k & 0x001F0000u) == 0x00030000u ? "ucvtf" : "scvtf";
            q.rd = rd; q.rn = rn; q.w = (k & 0x80000000u) != 0 ? 64 : 32;
            q.ty = (k & 0x00400000u) != 0 ? 0 : 1; ins = q; return true;
        }
        if (k == 0x9E670000u || k == 0x1E270000u) { Ins q = new Ins(); q.op = "fmov_gf"; q.w = k == 0x9E670000u ? 64 : 32; q.rd = rd; q.rn = rn; ins = q; return true; }
        if (k == 0x9E660000u || k == 0x1E260000u) { Ins q = new Ins(); q.op = "fmov_fg"; q.w = k == 0x9E660000u ? 64 : 32; q.rd = rd; q.rn = rn; ins = q; return true; }
        if (k == 0x1E604000u || k == 0x1E204000u) { Ins q = new Ins(); q.op = "fmov_ff"; q.ty = k == 0x1E604000u ? 0 : 1; q.rd = rd; q.rn = rn; ins = q; return true; }
        if (k == 0x1E22C000u || k == 0x1E624000u) { Ins q = new Ins(); q.op = "fcvt"; q.ty = k == 0x1E22C000u ? 0 : 1; q.rd = rd; q.rn = rn; ins = q; return true; }
        if (k == 0x1E60C000u || k == 0x1E20C000u) { Ins q = new Ins(); q.op = "fabs"; q.ty = k == 0x1E20C000u ? 1 : 0; q.rd = rd; q.rn = rn; ins = q; return true; }
        if (k == 0x1E614000u || k == 0x1E214000u) { Ins q = new Ins(); q.op = "fneg"; q.ty = k == 0x1E214000u ? 1 : 0; q.rd = rd; q.rn = rn; ins = q; return true; }
        if (k == 0x1E61C000u || k == 0x1E21C000u) { Ins q = new Ins(); q.op = "fsqrt"; q.ty = k == 0x1E21C000u ? 1 : 0; q.rd = rd; q.rn = rn; ins = q; return true; }
        {
            uint kb = k & 0xFFBFFFFFu; int mode = -1;
            if (kb == 0x1E244000u) mode = 0; else if (kb == 0x1E254000u) mode = 3; else if (kb == 0x1E24C000u) mode = 2;
            else if (kb == 0x1E25C000u) mode = 4; else if (kb == 0x1E264000u) mode = 1; else if (kb == 0x1E274000u) mode = 0;
            else if (kb == 0x1E27C000u) mode = 0;
            if (mode >= 0) { Ins q = new Ins(); q.op = "frint"; q.opc = mode; q.ty = (k & 0x00400000u) != 0 ? 0 : 1; q.rd = rd; q.rn = rn; ins = q; return true; }
        }
        {
            uint c = k & 0x7FBFFFFFu; int mode = -1; bool uns = false;
            if (c == 0x1E200000u) mode = 0; else if (c == 0x1E210000u) { mode = 0; uns = true; }
            else if (c == 0x1E240000u) mode = 1; else if (c == 0x1E250000u) { mode = 1; uns = true; }
            else if (c == 0x1E280000u) mode = 2; else if (c == 0x1E290000u) { mode = 2; uns = true; }
            else if (c == 0x1E300000u) mode = 3; else if (c == 0x1E310000u) { mode = 3; uns = true; }
            else if (c == 0x1E380000u) mode = 4; else if (c == 0x1E390000u) { mode = 4; uns = true; }
            if (mode >= 0)
            {
                Ins q = new Ins(); q.op = "f2i"; q.opc = mode; q.invert = uns; q.ty = (k & 0x00400000u) != 0 ? 0 : 1;
                q.w = (k & 0x80000000u) != 0 ? 64 : 32; q.rd = rd; q.rn = rn; ins = q; return true;
            }
        }
        {
            uint c = w & 0xFFE0FC00u; string no = null; int ty = 0;
            if (c == 0x1E602800u) { no = "fadd"; ty = 0; } else if (c == 0x1E202800u) { no = "fadd"; ty = 1; }
            else if (c == 0x1E603800u) { no = "fsub"; ty = 0; } else if (c == 0x1E203800u) { no = "fsub"; ty = 1; }
            else if (c == 0x1E600800u) { no = "fmul"; ty = 0; } else if (c == 0x1E200800u) { no = "fmul"; ty = 1; }
            else if (c == 0x1E601800u) { no = "fdiv"; ty = 0; } else if (c == 0x1E201800u) { no = "fdiv"; ty = 1; }
            else if (c == 0x1E604800u) { no = "fmax"; ty = 0; } else if (c == 0x1E204800u) { no = "fmax"; ty = 1; }
            else if (c == 0x1E605800u) { no = "fmin"; ty = 0; } else if (c == 0x1E205800u) { no = "fmin"; ty = 1; }
            else if (c == 0x1E608800u) { no = "fnmul"; ty = 0; } else if (c == 0x1E208800u) { no = "fnmul"; ty = 1; }
            else if (c == 0x1E606800u || c == 0x1E607800u) { no = c == 0x1E606800u ? "fmax" : "fmin"; ty = 0; }
            else if (c == 0x1E206800u || c == 0x1E207800u) { no = c == 0x1E206800u ? "fmax" : "fmin"; ty = 1; }
            else if (c == 0x7EE0D400u) { no = "fabd"; ty = 0; } else if (c == 0x7EA0D400u) { no = "fabd"; ty = 1; }
            if (no != null) { Ins q = new Ins(); q.op = no; q.ty = ty; q.rd = rd; q.rn = rn; q.rm = rm; ins = q; return true; }
        }
        // FCMP/FCMPE (bit4=1 senaliza excepcion; mismo efecto en flags): mascara FC0F ignora bit4
        if ((w & 0xFFE0FC0Fu) == 0x1E602000u || (w & 0xFFE0FC0Fu) == 0x1E202000u)
        { Ins q = new Ins(); q.op = "fcmp"; q.ty = (w & 0xFFE0FC0Fu) == 0x1E602000u ? 0 : 1; q.rn = rn; q.rm = rm; q.bit = 0; q.setFlags = true; ins = q; return true; }
        if ((w & 0xFFFFFC0Fu) == 0x1E602008u || (w & 0xFFFFFC0Fu) == 0x1E202008u)
        { Ins q = new Ins(); q.op = "fcmp"; q.ty = (w & 0xFFFFFC0Fu) == 0x1E602008u ? 0 : 1; q.rn = rn; q.rm = 0; q.bit = 1; q.setFlags = true; ins = q; return true; }
        // FCSEL: base 0x1E200C00 (s) / 0x1E600C00 (d), cond 15:12, Rm 20:16, Rn 9:5
        {
            uint c = w & 0xFFA00C00u;
            if (c == 0x1E200C00u || c == 0x1E600C00u)
            {
                Ins q = new Ins(); q.op = "fcsel"; q.ty = c == 0x1E600C00u ? 0 : 1; q.rd = rd; q.rn = rn; q.rm = (int)((w >> 16) & 31);
                q.cc = (int)((w >> 12) & 15); ins = q; return true;
            }
        }
        // FMADD/FMSUB/FNMADD/FNMSUB: 0x1F000000 | ty(bit22) | N(bit21) | Rm | S(bit15) | Ra(14:10) | Rn | Rd
        if ((w & 0xFF800000u) == 0x1F000000u)
        {
            Ins q = new Ins(); q.op = "fma"; q.ty = ((w >> 22) & 1) != 0 ? 0 : 1;
            q.invert = ((w >> 21) & 1) != 0; q.sub = ((w >> 15) & 1) != 0;
            q.rm = rm; q.rt2 = (int)((w >> 10) & 31); q.rn = rn; q.rd = rd; ins = q; return true;
        }
        // FCCMP: 0x1E200400 (pattern mask 0xFFA00C10), cond 15:12, nzcv 3:0
        if ((w & 0xFFA00C10u) == 0x1E200400u)
        {
            Ins q = new Ins(); q.op = "fccmp"; q.ty = ((w >> 22) & 1) != 0 ? 0 : 1; q.rn = rn; q.rm = rm;
            q.cc = (int)((w >> 12) & 15); q.opc = (int)(w & 15); q.setFlags = true; ins = q; return true;
        }
        // FCVTZS/FCVTZU escalar con punto fijo (fbits en imm6 bits15:10)
        if ((w & 0x7FBE0000u) == 0x1E180000u)
        {
            int imm6 = (int)((w >> 10) & 0x3F);
            Ins q = new Ins(); q.op = "fcvtz_fix"; q.rd = rd; q.rn = rn; q.w = ((w >> 31) & 1) != 0 ? 64 : 32;
            q.ty = ((w >> 22) & 1) != 0 ? 0 : 1; q.invert = ((w >> 16) & 1) != 0; q.amt = 64 - imm6;
            ins = q; return true;
        }
        return false;
    }

    static bool DecAtom(uint w, out Ins ins)
    {
        ins = null;
        int rd = (int)(w & 31), rn = (int)((w >> 5) & 31), rm = (int)((w >> 16) & 31);
        // MOVI/MVNI/ORR/BIC (vector, immediate): bits 28..19 fijos
        if ((w & 0x9FF80C00u) == 0x0F000400u)
        {
            int Q = (int)((w >> 30) & 1), op = (int)((w >> 29) & 1), cmode = (int)((w >> 12) & 15);
            ulong imm8 = (ulong)((((w >> 16) & 7) << 5) | ((w >> 5) & 31));
            int bits = 0, kind = 0; ulong val = 0;
            if ((cmode & 1) == 0 || cmode == 13)
            {
                if (cmode <= 6) { bits = 32; val = imm8 << (8 * (cmode >> 1)); }
                else if (cmode == 8 || cmode == 10) { bits = 16; val = imm8 << (8 * ((cmode - 8) >> 1)); }
                else if (cmode == 12) { bits = 32; val = (imm8 << 8) | 0xFFUL; }
                else if (cmode == 13) { bits = 32; val = (imm8 << 16) | 0xFFFFUL; } // MSL #16 (MOVI/MVNI)
                else if (cmode == 14) { bits = 64; val = 0; for (int i = 0; i < 8; i++) if ((imm8 & (1UL << i)) != 0) val |= 0xFFUL << (8 * i); }
                else return false;
                if (op == 1) val = bits == 64 ? ~val : bits == 32 ? ((~val) & 0xFFFFFFFFUL) : ((~val) & 0xFFFFUL);
                kind = 0;
            }
            else
            {
                if (cmode == 1 || cmode == 3 || cmode == 5 || cmode == 7) { bits = 32; val = imm8 << (8 * ((cmode & 7) >> 1)); }
                else if (cmode == 9 || cmode == 11) { bits = 16; val = imm8 << (8 * ((cmode & 7) >> 1)); }
                else if (cmode == 15)
                {
                    // FMOV (vector, immediate): op=0 -> FP32; op=1 & Q=1 -> FP64
                    if (op == 0) { bits = 32; val = FpImmBits((uint)imm8, true); }
                    else if (Q == 1) { bits = 64; val = FpImmBits((uint)imm8, false); }
                    else return false;
                    Ins qf = new Ins(); qf.op = "vmovi"; qf.rd = rd; qf.opc = 0; qf.w = bits; qf.imm = val; qf.bytes = Q;
                    ins = qf; return true;
                }
                else return false;
                kind = op == 0 ? 2 : 3;
            }
            Ins q = new Ins(); q.op = "vmovi"; q.rd = rd; q.opc = kind; q.w = bits; q.imm = val; q.bytes = Q;
            if (kind != 0) q.rn = rd;
            ins = q; return true;
        }
        // Lógicos three-same: AND/BIC/ORR/ORN/EOR/BSL/BIT/BIF (bit29 U=1: EOR/BSL/BIT/BIF)
        if ((w & 0x9F20FC00u) == 0x0E201C00u)
        {
            int Q = (int)((w >> 30) & 1), U = (int)((w >> 29) & 1), size = (int)((w >> 22) & 3);
            Ins q = new Ins(); q.op = "vlogic"; q.opc = U * 4 + size; q.bytes = Q; q.rm = rm; q.rn = rn; q.rd = rd;
            ins = q; return true;
        }
        // DUP general (desde GPR)
        if ((w & 0xBFE0FC00u) == 0x0E000C00u)
        {
            int imm5 = (int)((w >> 16) & 31); int ty = ImmTy(imm5); if (ty < 0) return false;
            Ins q = new Ins(); q.op = "vdup"; q.rd = rd; q.rn = rn; q.ty = ty; q.bytes = (int)((w >> 30) & 1);
            ins = q; return true;
        }
        // DUP element
        if ((w & 0xBFE0FC00u) == 0x0E000400u)
        {
            int imm5 = (int)((w >> 16) & 31); int ty = ImmTy(imm5); if (ty < 0) return false;
            Ins q = new Ins(); q.op = "vdupe"; q.rd = rd; q.rn = rn; q.ty = ty; q.amt = imm5 >> (ty + 1); q.bytes = (int)((w >> 30) & 1);
            ins = q; return true;
        }
        // DUP scalar from element: mov sD, vN.s[i] / mov dD, vN.d[i]
        if ((w & 0xFFE0FC00u) == 0x5E000400u)
        {
            int imm5 = (int)((w >> 16) & 31); int ty = ImmTy(imm5); if (ty < 0 || ty < 2) return false;
            Ins q = new Ins(); q.op = "vdups"; q.rd = rd; q.rn = rn; q.ty = ty; q.amt = imm5 >> (ty + 1);
            ins = q; return true;
        }
        // INS element (MOV entre elementos)
        if ((w & 0xFFE08400u) == 0x6E000400u)
        {
            int imm5 = (int)((w >> 16) & 31); int ty = ImmTy(imm5); if (ty < 0) return false;
            Ins q = new Ins(); q.op = "vinse"; q.rd = rd; q.rn = rn; q.ty = ty; q.amt = imm5 >> (ty + 1);
            q.off = ((w >> 11) & 15) >> ty;
            ins = q; return true;
        }
        // FMOV Xd, Vn.D[1] (vector element high -> GPR)
        if ((w & 0xFFFFFC00u) == 0x9EAE0000u)
        {
            Ins q = new Ins(); q.op = "vfmovg"; q.rd = rd; q.rn = rn;
            ins = q; return true;
        }
        // FMOV Vd.D[1], Xn (GPR -> elemento alto del vector)
        if ((w & 0xFFFFFC00u) == 0x9EAF0000u)
        {
            Ins q = new Ins(); q.op = "vfmovsg"; q.rd = rd; q.rn = rn;
            ins = q; return true;
        }
        // UMOV / SMOV
        {
            uint k3 = w & 0xBFE0FC00u;
            if (k3 == 0x0E003C00u || k3 == 0x0E002C00u)
            {
                int imm5 = (int)((w >> 16) & 31); int ty = ImmTy(imm5); if (ty < 0) return false;
                Ins q = new Ins(); q.op = k3 == 0x0E003C00u ? "umov" : "smov";
                q.rd = rd; q.rn = rn; q.ty = ty; q.amt = imm5 >> (ty + 1); q.w = ((w >> 30) & 1) != 0 ? 64 : 32;
                ins = q; return true;
            }
        }
        // INS general (desde GPR)
        if ((w & 0xBFE0FC00u) == 0x0E001C00u)
        {
            int imm5 = (int)((w >> 16) & 31); int ty = ImmTy(imm5); if (ty < 0) return false;
            Ins q = new Ins(); q.op = "vins"; q.rd = rd; q.rn = rn; q.ty = ty; q.amt = imm5 >> (ty + 1);
            ins = q; return true;
        }
        // CCMP/CCMN
        if ((w & 0x3FE00410u) == 0x3A400000u)
        {
            Ins q = new Ins(); q.op = "ccmp"; q.invert = ((w >> 30) & 1) == 0;
            q.w = ((w >> 31) & 1) != 0 ? 64 : 32; q.rn = rn; q.rm = rm; q.cc = (int)((w >> 12) & 15);
            q.opc = (int)(w & 15); q.bit = (int)((w >> 11) & 1);
            q.imm = q.bit != 0 ? (ulong)rm : 0UL; q.setFlags = true; ins = q; return true;
        }
        // SMULH/UMULH
        if ((w & 0xFFE0FC00u) == 0x9B407C00u || (w & 0xFFE0FC00u) == 0x9BC07C00u)
        {
            Ins q = new Ins(); q.op = "mulh"; q.sign = (w & 0xFFE0FC00u) == 0x9B407C00u;
            q.rd = rd; q.rn = rn; q.rm = rm; q.w = 64; ins = q; return true;
        }
        // LDXR/LDAXR/LDAR/STXR/STLXR/STLR
        {
            uint m = w & 0x3FE0FC00u; int size = (int)((w >> 30) & 3); int bytes = 1 << size;
            if (m == 0x08407C00u || m == 0x0840FC00u || m == 0x08C0FC00u ||
                m == 0x08007C00u || m == 0x0800FC00u || m == 0x0880FC00u)
            {
                Ins q = new Ins(); q.rn = rn; q.bytes = bytes; q.dest64 = bytes == 8; q.w = bytes == 8 ? 64 : 32;
                if (m == 0x08407C00u || m == 0x0840FC00u) { q.op = "ldxr"; q.rd = rd; }
                else if (m == 0x08C0FC00u) { q.op = "ldar"; q.rd = rd; }
                else if (m == 0x08007C00u || m == 0x0800FC00u) { q.op = "stxr"; q.rd = rd; q.rt2 = rm; }
                else { q.op = "stlr"; q.rd = rd; }
                ins = q; return true;
            }
        }
        // ===== Lote 5: single-structure con varios registros (LD2-4R, LD1-4/ST1-4 single lane, regs>1) =====
        if ((w & 0xBF000000u) == 0x0D000000u)
        {
            int post = (int)((w >> 23) & 1), load = (int)((w >> 22) & 1), Qv = (int)((w >> 30) & 1);
            int regs = 1 + (int)((w >> 21) & 1) + (((int)((w >> 13) & 1)) << 1);
            int sizeCode = (int)((w >> 14) & 3), b1210 = (int)((w >> 10) & 7);
            if (load != 0 && sizeCode == 3)
            {
                // LD1R/LD2R/LD3R/LD4R (replicate): size en bits 11:10
                int sz0 = b1210 & 3;
                if (regs == 1)
                {
                    Ins q1 = new Ins(); q1.op = "vld1r"; q1.rd = rd; q1.rn = rn; q1.rm = rm; q1.ty = sz0; q1.amt = Qv; q1.bit = post;
                    ins = q1; return true;
                }
                Ins qr = new Ins(); qr.op = "vldnr"; qr.rd = rd; qr.rn = rn; qr.rm = rm; qr.ty = sz0; qr.amt = Qv; qr.bytes = regs; qr.bit = post;
                ins = qr; return true;
            }
            if (regs > 1)
            {
                int sz = -1, lane = 0;
                if (sizeCode == 0) { sz = 0; lane = (Qv << 3) | b1210; }
                else if (sizeCode == 1) { if ((b1210 & 1) != 0) return false; sz = 1; lane = (Qv << 2) | (b1210 >> 1); }
                else if (sizeCode == 2)
                {
                    if ((b1210 & 1) != 0) { if ((b1210 & 6) != 0) return false; sz = 3; lane = Qv; }
                    else { if ((b1210 & 3) != 0) return false; sz = 2; lane = (Qv << 1) | ((b1210 >> 2) & 1); }
                }
                else return false;
                Ins qm = new Ins(); qm.op = load != 0 ? "vldne" : "vstne"; qm.rd = rd; qm.rn = rn; qm.rm = rm;
                qm.ty = sz; qm.amt = lane; qm.bytes = regs; qm.bit = post;
                ins = qm; return true;
            }
        }
        // SIMD load/store structures: LD1-4/ST1-4, LD1R y LD1/ST1 de un elemento
        if ((w & 0xBE200000u) == 0x0C000000u)
        {
            int b24 = (int)((w >> 24) & 1), Q = (int)((w >> 30) & 1);
            int post = (int)((w >> 23) & 1), load = (int)((w >> 22) & 1);
            if (b24 == 0)
            {
                int opc = (int)((w >> 12) & 15); int regs = 0, mult = 1;
                if (opc == 0) { regs = 4; mult = 4; }
                else if (opc == 2) { regs = 4; }
                else if (opc == 4) { regs = 3; mult = 3; }
                else if (opc == 6) { regs = 3; }
                else if (opc == 7) { regs = 1; }
                else if (opc == 8) { regs = 2; mult = 2; }
                else if (opc == 10) { regs = 2; }
                else return false;
                Ins q = new Ins(); q.op = load != 0 ? "vldm" : "vstm"; q.rd = rd; q.rn = rn; q.rm = rm;
                q.ty = (int)((w >> 10) & 3); q.amt = Q; q.bytes = regs; q.opc = mult > 1 ? mult : 0; q.bit = post;
                ins = q; return true;
            }
            if (((w >> 12) & 15) == 12)
            {
                if (load == 0) return false;
                Ins q = new Ins(); q.op = "vld1r"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = (int)((w >> 10) & 3); q.amt = Q; q.bit = post;
                ins = q; return true;
            }
            int t3 = (int)((w >> 13) & 7); int sz = -1, lane = 0;
            if (t3 == 0) { sz = 0; lane = ((int)((w >> 30) & 1) << 3) | (int)((w >> 10) & 7); }
            else if (t3 == 2)
            {
                if ((w & 0x0400u) != 0) return false;
                sz = 1; lane = ((int)((w >> 30) & 1) << 2) | (int)((w >> 11) & 3);
            }
            else if (t3 == 4)
            {
                if ((w & 0x0400u) != 0)
                {
                    if ((w & 0x7C00u) != 0x0400u) return false;
                    sz = 3; lane = (int)((w >> 30) & 1);
                }
                else
                {
                    if ((w & 0x0C00u) != 0) return false;
                    sz = 2; lane = ((int)((w >> 30) & 1) << 1) | (int)((w >> 12) & 1);
                }
            }
            else return false;
            Ins q2 = new Ins(); q2.op = load != 0 ? "vld1e" : "vst1e"; q2.rd = rd; q2.rn = rn; q2.rm = rm;
            q2.ty = sz; q2.amt = lane; q2.bit = post; ins = q2; return true;
        }
        return false;
    }

    static bool DecVec(uint w, out Ins ins)
    {
        ins = null;
        int rd = (int)(w & 31), rn = (int)((w >> 5) & 31), rm = (int)((w >> 16) & 31);
        int Q = (int)((w >> 30) & 1), U = (int)((w >> 29) & 1), size = (int)((w >> 22) & 3);
        uint c = w & 0xBF20FC00u;
        // Tres-same: bit23=0/1 y bit22=0/1 libres (size / op / sz); bit29 (U) fijado en patron
        // Enteros/FP: ADD/SUB, MUL, FADD/FSUB, FMUL/FDIV, FMAX/FMIN, FMAXNM/FMINNM, FMLA/FMLS, CMEQ/CMTST
        if (c == 0x0E208400u || c == 0x2E208400u || c == 0x0E209C00u || c == 0x0E20D400u ||
            c == 0x2E20DC00u || c == 0x2E20FC00u || c == 0x0E20F400u || c == 0x0E20C400u ||
            c == 0x0E20CC00u || c == 0x2E208C00u || c == 0x0E208C00u)
        {
            Ins q = new Ins(); q.rd = rd; q.rn = rn; q.rm = rm; q.bytes = (int)((w >> 30) & 1);
            q.ty = (int)((w >> 22) & 1); q.bit = (int)((w >> 23) & 1);
            q.sh = (int)((w >> 22) & 3);
            if (c == 0x0E208400u || c == 0x2E208400u) { q.op = "vaddsub"; q.sub = c == 0x2E208400u; }
            else if (c == 0x0E209C00u) q.op = "vmul";
            else if (c == 0x0E20D400u) q.op = "vfaddsub";
            else if (c == 0x2E20DC00u) q.op = "vfmul";
            else if (c == 0x2E20FC00u) q.op = "vfdiv";
            else if (c == 0x0E20F400u) q.op = "vfmaxmin";
            else if (c == 0x0E20C400u) q.op = "vfmaxminnm";
            else if (c == 0x0E20CC00u) q.op = "vfma";
            else if (c == 0x2E208C00u) q.op = "vcmeq";
            else q.op = "vcmtst";
            ins = q; return true;
        }

        // ===== Lote 4: three-same enteros =====
        if (c == 0x0E209400u || c == 0x2E209400u)
        {
            Ins q = new Ins(); q.op = "vmla"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q; q.sub = c == 0x2E209400u;
            ins = q; return true;
        }
        if (c == 0x0E200400u || c == 0x2E200400u || c == 0x0E202400u || c == 0x2E202400u)
        {
            if (size == 3) return false; // SHADD/UHADD/SHSUB/UHSUB no soportan 2D
            Ins q = new Ins(); q.op = "vhadd"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q;
            q.sub = c == 0x0E202400u || c == 0x2E202400u; q.opc = (c == 0x2E200400u || c == 0x2E202400u) ? 1 : 0;
            ins = q; return true;
        }
        if (c == 0x0E200C00u || c == 0x2E200C00u || c == 0x0E202C00u || c == 0x2E202C00u)
        {
            Ins q = new Ins(); q.op = "vsat"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q;
            q.sub = c == 0x0E202C00u || c == 0x2E202C00u; q.opc = (c == 0x2E200C00u || c == 0x2E202C00u) ? 1 : 0;
            ins = q; return true;
        }
        if (c == 0x0E20C000u || c == 0x2E20C000u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vmull0"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bit = Q; q.opc = c == 0x2E20C000u ? 1 : 0;
            ins = q; return true;
        }
        if (c == 0x0E207000u || c == 0x2E207000u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vabdl"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bit = Q; q.opc = c == 0x2E207000u ? 1 : 0;
            ins = q; return true;
        }
        if (c == 0x0E206400u || c == 0x2E206400u || c == 0x0E206C00u || c == 0x2E206C00u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vminmax"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q;
            q.opc = (c == 0x2E206400u || c == 0x2E206C00u) ? 1 : 0; q.sub = c == 0x0E206C00u || c == 0x2E206C00u;
            ins = q; return true;
        }
        if (c == 0x0E207400u || c == 0x2E207400u)
        {
            Ins q = new Ins(); q.op = "vabd"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q; q.opc = c == 0x2E207400u ? 1 : 0;
            ins = q; return true;
        }
        if (c == 0x0E203400u || c == 0x2E203400u || c == 0x0E203C00u || c == 0x2E203C00u)
        {
            Ins q = new Ins(); q.op = "vcmpint"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q;
            q.bit = (c == 0x2E203400u || c == 0x2E203C00u) ? 1 : 0; q.opc = (c == 0x0E203C00u || c == 0x2E203C00u) ? 1 : 0;
            ins = q; return true;
        }

        // FRECPS/FRSQRTS vector (three-same U=0, opcode FC)
        if (c == 0x0E20FC00u)
        {
            Ins q = new Ins(); q.op = "vfrecstep"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size & 1; q.bit = size >> 1; q.bytes = Q;
            ins = q; return true;
        }
        // FMAXP/FMINP vector (pairwise FP)
        if (c == 0x2E20F400u)
        {
            Ins q = new Ins(); q.op = "vfmaxminp"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size & 1; q.bit = size >> 1; q.bytes = Q;
            ins = q; return true;
        }
        // ADDHN/RADDHN/SUBHN/RSUBHN
        if (c == 0x0E204000u || c == 0x2E204000u || c == 0x0E206000u || c == 0x2E206000u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vaddhn"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q;
            q.sub = c == 0x0E206000u || c == 0x2E206000u; q.opc = (c == 0x2E204000u || c == 0x2E206000u) ? 1 : 0;
            ins = q; return true;
        }

        // ===== Lote 2: NEON =====
        // FABS/FNEG (vector): size 2=32-bit, 3=64-bit; U=0 fabs, U=1 fneg
        uint m9 = w & 0x9F3FFC00u;
        if (m9 == 0x0E20F800u)
        {
            if (size < 2) return false;
            Ins q = new Ins(); q.op = "vfabc"; q.rd = rd; q.rn = rn; q.ty = size == 2 ? 0 : 1; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // CNT / NOT
        if (m9 == 0x0E205800u)
        {
            if (size != 0) return false;
            Ins q = new Ins(); q.op = "vcntnot"; q.rd = rd; q.rn = rn; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // ABS / NEG entero
        if (m9 == 0x0E20B800u)
        {
            Ins q = new Ins(); q.op = "vabsneg"; q.rd = rd; q.rn = rn; q.ty = size; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // Compare against zero: cmeq/cmle, cmgt/cmge, cmlt
        if (m9 == 0x0E209800u || m9 == 0x0E208800u || m9 == 0x0E20A800u)
        {
            int opc;
            if (m9 == 0x0E209800u) opc = U == 0 ? 0 : 3;
            else if (m9 == 0x0E208800u) opc = U == 0 ? 1 : 2;
            else { if (U != 0) return false; opc = 4; }
            Ins q = new Ins(); q.op = "vcmp0"; q.rd = rd; q.rn = rn; q.opc = opc; q.ty = size; q.bytes = Q;
            ins = q; return true;
        }
        // REV64 / REV32 / REV16
        {
            uint rc = w & 0xBF3FFC00u; int opc = -1;
            if (rc == 0x0E200800u) opc = 0; else if (rc == 0x2E200800u) opc = 1; else if (rc == 0x0E201800u) opc = 2;
            if (opc >= 0)
            {
                Ins q = new Ins(); q.op = "vrev"; q.rd = rd; q.rn = rn; q.opc = opc; q.bytes = Q;
                ins = q; return true;
            }
        }
        // Shifts vectoriales por inmediato + SSHLL/USHLL/SXTL/UXTL
        if ((w & 0x9F800400u) == 0x0F000400u)
        {
            int opcode = (int)((w >> 11) & 0x1F);
            int immh = (int)((w >> 19) & 0xF), imm7 = (int)((w >> 16) & 0x7F);
            if (immh == 0) return false;
            int esz = immh >= 8 ? 64 : immh >= 4 ? 32 : immh >= 2 ? 16 : 8;
            if (opcode == 0x14)
            {
                if (immh >= 8) return false;
                int shift = imm7 - esz; if (shift < 0 || shift >= esz) return false;
                Ins q = new Ins(); q.op = "vextl"; q.rd = rd; q.rn = rn; q.ty = esz / 8; q.opc = U; q.amt = shift; q.bytes = Q;
                ins = q; return true;
            }
            if (opcode == 0x10 || opcode == 0x11)
            {
                if (immh >= 8) return false;
                int shn = 2 * esz - imm7; if (shn < 1 || shn > esz) return false;
                Ins qn = new Ins(); qn.op = "vshrn"; qn.rd = rd; qn.rn = rn; qn.ty = esz / 8; qn.opc = opcode == 0x11 ? 1 : 0; qn.bit = Q; qn.amt = shn;
                ins = qn; return true;
            }
            int mode = -1, sh;
            if (opcode == 0x00) { mode = U == 0 ? 0 : 1; sh = 2 * esz - imm7; }
            else if (opcode == 0x02) { mode = U == 0 ? 2 : 3; sh = 2 * esz - imm7; }
            else if (opcode == 0x04) { mode = U == 0 ? 4 : 5; sh = 2 * esz - imm7; }
            else if (opcode == 0x06) { mode = U == 0 ? 6 : 7; sh = 2 * esz - imm7; }
            else if (opcode == 0x08) { if (U == 0) return false; mode = 8; sh = 2 * esz - imm7; }
            else if (opcode == 0x0A) { mode = U == 0 ? 9 : 10; sh = imm7 - esz; }
            else return false;
            if (opcode == 0x0A) { if (sh < 0 || sh >= esz) return false; } else { if (sh < 1 || sh > esz) return false; }
            Ins q2 = new Ins(); q2.op = "vshift"; q2.rd = rd; q2.rn = rn; q2.opc = mode; q2.ty = esz; q2.amt = sh; q2.bytes = Q;
            ins = q2; return true;
        }
        // XTN/XTN2
        if ((w & 0xBF3FFC00u) == 0x0E212800u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vxtn"; q.rd = rd; q.rn = rn; q.ty = size; q.bit = Q; ins = q; return true;
        }
        // SQXTN/SQXTN2 (signed saturating narrow)
        if ((w & 0xBF3FFC00u) == 0x0E214800u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vsqxtn"; q.rd = rd; q.rn = rn; q.ty = size; q.bit = Q; ins = q; return true;
        }
        // SADDL/UADDL/SADDW/UADDW + SSUBL/USUBL/SSUBW/USUBW (+2)
        {
            uint c9 = w & 0x9F20FC00u;
            if (c9 == 0x0E200000u || c9 == 0x0E201000u || c9 == 0x0E202000u || c9 == 0x0E203000u)
            {
                if (size == 3) return false;
                bool sub = c9 == 0x0E202000u || c9 == 0x0E203000u;
                bool wide = c9 == 0x0E201000u || c9 == 0x0E203000u;
                Ins q = new Ins(); q.op = "vaddlong"; q.rd = rd; q.rn = rn; q.rm = rm;
                q.opc = (wide ? 2 : 0) + U; q.sub = sub; q.ty = size; q.bit = Q;
                ins = q; return true;
            }
        }
        // ZIP/UZP/TRN
        {
            int mode = -1;
            if (c == 0x0E003800u) mode = 0; else if (c == 0x0E007800u) mode = 1;
            else if (c == 0x0E001800u) mode = 2; else if (c == 0x0E005800u) mode = 3;
            else if (c == 0x0E002800u) mode = 4; else if (c == 0x0E006800u) mode = 5;
            if (mode >= 0)
            {
                Ins q = new Ins(); q.op = "vperm"; q.rd = rd; q.rn = rn; q.rm = rm; q.opc = mode; q.sh = size; q.bytes = Q;
                ins = q; return true;
            }
        }
        // EXT
        if ((w & 0xBFE08400u) == 0x2E000000u)
        {
            Ins q = new Ins(); q.op = "vext"; q.rd = rd; q.rn = rn; q.rm = rm; q.amt = (int)((w >> 11) & 15); q.bytes = Q;
            ins = q; return true;
        }
        // TBL/TBX
        if ((w & 0xBFE08C00u) == 0x0E000000u)
        {
            Ins q = new Ins(); q.op = "vtbl"; q.rd = rd; q.rn = rn; q.rm = rm; q.amt = (int)((w >> 13) & 3) + 1; q.bit = (int)((w >> 12) & 1); q.bytes = Q;
            ins = q; return true;
        }
        // FRECPE/FRSQRTE vector (bit23=1; SCVTF/UCVTF tienen bit23=0)
        if (m9 == 0x0E21D800u && size >= 2)
        {
            Ins q = new Ins(); q.op = "vfrecpe"; q.rd = rd; q.rn = rn; q.bit = U; q.ty = size == 3 ? 1 : 0; q.bytes = Q;
            ins = q; return true;
        }
        // FRECPE/FRSQRTE escalar
        if ((w & 0xDFBFFC00u) == 0x5EA1D800u)
        {
            Ins q = new Ins(); q.op = "vfrecpe_s"; q.rd = rd; q.rn = rn; q.bit = U; q.ty = (int)((w >> 22) & 1);
            ins = q; return true;
        }
        // SCVTF/UCVTF vector
        if (m9 == 0x0E21D800u)
        {
            if (size > 1) return false;
            Ins q = new Ins(); q.op = "vcvtfv"; q.rd = rd; q.rn = rn; q.ty = size; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // SCVTF/UCVTF scalar desde vector
        if ((w & 0xDF21FC00u) == 0x5E21D800u)
        {
            Ins q = new Ins(); q.op = "vcvtf_sv"; q.rd = rd; q.rn = rn; q.ty = (int)((w >> 22) & 1); q.bit = U;
            ins = q; return true;
        }
        // FMUL/FMLA/FMLS vector y escalar por elemento
        {
            uint fe = w & 0xBF803400u;
            if (fe == 0x0F801000u || fe == 0x1F801000u)
            {
                int sz = (int)((w >> 22) & 1);
                int idx = sz == 0 ? (((int)((w >> 11) & 1) << 1) | (int)((w >> 21) & 1)) : (int)((w >> 11) & 1);
                Ins q = new Ins(); q.rd = rd; q.rn = rn; q.rm = rm; q.ty = sz; q.amt = idx; q.bytes = Q;
                q.sign = fe == 0x1F801000u; // scalar
                bool isMul = ((w >> 15) & 1) != 0, isSub = ((w >> 14) & 1) != 0;
                q.opc = isMul ? 0 : (isSub ? 2 : 1);
                q.op = "vfmule";
                ins = q; return true;
            }
        }
        // CMGT/CMHI/CMGE/CMHS/CMEQ/CMTST escalares (D)
        uint m9c = w & 0x9F20FC00u; // ignora Rm bits20:16
        if (m9c == 0x1E203400u || m9c == 0x1E203C00u || m9c == 0x1E208C00u)
        {
            if (size != 3) return false;
            int opc;
            if (m9c == 0x1E203400u) opc = U == 0 ? 0 : 1;
            else if (m9c == 0x1E203C00u) opc = U == 0 ? 2 : 3;
            else opc = U == 0 ? 5 : 4; // 5=cmtst, 4=cmeq
            Ins q = new Ins(); q.op = "vsccmp"; q.rd = rd; q.rn = rn; q.rm = rm; q.opc = opc;
            ins = q; return true;
        }
        // ===== Lote 3 =====
        // FADDP vector (pairwise FP): c == 0x2E20D400
        if (c == 0x2E20D400u)
        {
            Ins q = new Ins(); q.op = "vfaddpv"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = (int)((w >> 22) & 1); q.bytes = Q;
            ins = q; return true;
        }
        // FCMP vector registro: FCMEQ/FCMGE/FCMGT
        if ((w & 0x9F20FC00u) == 0x0E20E400u)
        {
            int gtop = (int)((w >> 23) & 1), sz = (int)((w >> 22) & 1), opc;
            if (U == 0 && gtop == 0) opc = 0; else if (U == 1 && gtop == 0) opc = 1; else if (U == 1 && gtop == 1) opc = 2; else return false;
            Ins q = new Ins(); q.op = "vfcmp"; q.rd = rd; q.rn = rn; q.rm = rm; q.opc = opc; q.ty = sz; q.bytes = Q;
            ins = q; return true;
        }
        // FCMP contra cero: FCMGT/FCMGE/FCMEQ/FCMLE/FCMLT #0
        if (m9 == 0x0E20C800u || m9 == 0x0E20D800u || m9 == 0x0E20E800u)
        {
            if (size < 2) return false;
            int opc;
            if (m9 == 0x0E20C800u) opc = U == 0 ? 2 : 1;
            else if (m9 == 0x0E20D800u) opc = U == 0 ? 0 : 3;
            else { if (U != 0) return false; opc = 4; }
            Ins q = new Ins(); q.op = "vfcmp0"; q.rd = rd; q.rn = rn; q.opc = opc; q.ty = size == 2 ? 0 : 1; q.bytes = Q;
            ins = q; return true;
        }
        // ADDV/SADDLV/UADDLV/SMAXV/UMAXV/SMINV/UMINV (across lanes)
        if ((w & 0x9F3E0000u) == 0x0E300000u)
        {
            int low = (int)((w >> 10) & 0x3F), b16 = (int)((w >> 16) & 1), opc = -1;
            if (b16 == 0 && low == 0x0E) opc = U == 0 ? 1 : 2;
            else if (b16 == 1 && low == 0x2E && U == 0) opc = 0;
            else if (low == 0x2A) opc = (b16 == 0 ? 3 : 5) + U; // 3=SMAXV 4=UMAXV 5=SMINV 6=UMINV
            if (opc >= 0)
            {
                if (size == 3) return false;
                Ins q = new Ins(); q.op = "vaddlv"; q.rd = rd; q.rn = rn; q.opc = opc; q.ty = size; q.bytes = Q;
                ins = q; return true;
            }
        }
        // SADDLP/UADDLP (pairwise long add)
        if (m9 == 0x0E202800u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vpaddlp"; q.rd = rd; q.rn = rn; q.ty = size; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // ADDP vector (integer)
        if ((w & 0x9F20FC00u) == 0x0E20BC00u)
        {
            Ins q = new Ins(); q.op = "vaddp"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bytes = Q;
            ins = q; return true;
        }
        // FADDP scalar
        if ((w & 0xFF3FFC00u) == 0x7E30D800u)
        {
            Ins q = new Ins(); q.op = "vfaddp_s"; q.rd = rd; q.rn = rn; q.ty = (int)((w >> 22) & 1);
            ins = q; return true;
        }
        // FCVTMS/FCVTMU vector (m9 0x0E21B800, size 0=single 1=double)
        if (m9 == 0x0E21B800u && size <= 1)
        {
            Ins q = new Ins(); q.op = "vfcvtm"; q.rd = rd; q.rn = rn; q.ty = size; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // FCVTPS/FCVTPU vector (m9 0x0E21A800, size 2=single 3=double)
        if (m9 == 0x0E21A800u && size >= 2)
        {
            Ins q = new Ins(); q.op = "vfcvtp"; q.rd = rd; q.rn = rn; q.ty = size == 2 ? 0 : 1; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // FCVTZS/FCVTZU vector
        if (m9 == 0x0E21B800u)
        {
            if (size < 2) return false;
            Ins q = new Ins(); q.op = "vfcvtz"; q.rd = rd; q.rn = rn; q.ty = size == 2 ? 0 : 1; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // FRINTN/FRINTA/FRINTP/FRINTM/FRINTZ/FRINTX vector
        if (m9 == 0x0E218800u || m9 == 0x0E219800u)
        {
            int opbit = (int)((w >> 23) & 1), mode;
            if (m9 == 0x0E218800u)
            {
                if (opbit == 0 && U == 0) mode = 0; else if (opbit == 0 && U == 1) mode = 1;
                else if (opbit == 1 && U == 0) mode = 2; else return false;
            }
            else
            {
                if (opbit == 0 && U == 0) mode = 3; else if (opbit == 1 && U == 0) mode = 4;
                else if (opbit == 0 && U == 1) mode = 0; else return false;
            }
            Ins q = new Ins(); q.op = "vfrint"; q.rd = rd; q.rn = rn; q.opc = mode; q.ty = (int)((w >> 22) & 1); q.bytes = Q;
            ins = q; return true;
        }
        // SSHL/USHL vector (variable shift)
        if ((w & 0x9F20FC00u) == 0x0E204400u)
        {
            Ins q = new Ins(); q.op = "vshlv"; q.rd = rd; q.rn = rn; q.rm = rm; q.opc = U; q.ty = size; q.bytes = Q;
            ins = q; return true;
        }
        // SMLAL/UMLAL/SMLSL/UMLSL
        if ((w & 0x9F20FC00u) == 0x0E208000u || (w & 0x9F20FC00u) == 0x0E20A000u)
        {
            if (size == 3) return false;
            Ins q = new Ins(); q.op = "vmull"; q.rd = rd; q.rn = rn; q.rm = rm; q.opc = U; q.ty = size; q.bit = Q;
            q.sub = (w & 0x9F20FC00u) == 0x0E20A000u;
            ins = q; return true;
        }
        // ===== Lote 4: FP narrow, addp escalar, indexing entero, crypto =====
        // FCVTN/FCVTN2/FCVTXN/FCVTXN2 (2D -> 2S)
        if (c == 0x0E206800u || c == 0x2E206800u)
        {
            Ins q = new Ins(); q.op = "vfcvtn"; q.rd = rd; q.rn = rn; q.bit = U; q.bytes = Q;
            ins = q; return true;
        }
        // ADDP scalar (D): 5EF1B800
        if ((w & 0xFFFFFC00u) == 0x5EF1B800u)
        {
            Ins q = new Ins(); q.op = "vaddp_d"; q.rd = rd; q.rn = rn;
            ins = q; return true;
        }
        // MUL/MLA/MLS vector por elemento (entero, size 1=H 2=S)
        if ((w & 0xBF001400u) == 0x0F000000u)
        {
            if (size != 1 && size != 2) return false;
            int opc4 = (int)((w >> 12) & 15);
            if (opc4 != 0 && opc4 != 4 && opc4 != 8) return false;
            int H = (int)((w >> 11) & 1), L = (int)((w >> 21) & 1), M = (int)((w >> 20) & 1);
            int idx = size == 1 ? ((H << 2) | (L << 1) | M) : ((H << 1) | L);
            Ins q = new Ins(); q.op = "vmule"; q.rd = rd; q.rn = rn; q.rm = ((int)((w >> 16) & 15)) | (M << 4);
            q.ty = size; q.amt = idx; q.bytes = Q;
            q.opc = opc4 == 8 ? 0 : opc4 == 0 ? 1 : 2;
            ins = q; return true;
        }
        // PMULL/PMULL2
        if (c == 0x0E20E000u)
        {
            if (U != 0 || (size != 0 && size != 3)) return false;
            Ins q = new Ins(); q.op = "vpmull"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = size; q.bit = Q;
            ins = q; return true;
        }
        // SHA1H
        if ((w & 0xFFFFFC00u) == 0x5E280800u)
        {
            Ins q = new Ins(); q.op = "sha1h"; q.rd = rd; q.rn = rn;
            ins = q; return true;
        }
        // Vector CLZ (two-register misc integer, U=1, base 0x0E204800)
        if (m9 == 0x0E204800u && U == 1)
        {
            Ins q = new Ins(); q.op = "vclz"; q.rd = rd; q.rn = rn; q.ty = size; q.bytes = Q;
            ins = q; return true;
        }
        // SHLL/SHLL2 (alias USHLL con shift = tamano de elemento) -> usar vextl existente
        if (c == 0x2E203800u)
        {
            if (size > 2) return false;
            int srcb = 1 << size;
            Ins q = new Ins(); q.op = "vextl"; q.rd = rd; q.rn = rn; q.ty = srcb; q.opc = 1; q.amt = srcb * 8; q.bytes = Q;
            ins = q; return true;
        }
        // FSQRT vector (two-register misc FP, U=1)
        if (m9 == 0x0E21F800u)
        {
            if (U != 1 || size < 2) return false;
            Ins q = new Ins(); q.op = "vfsqrt"; q.rd = rd; q.rn = rn; q.ty = size == 3 ? 1 : 0; q.bytes = Q;
            ins = q; return true;
        }
        // FCVTL/FCVTL2 (2S -> 2D)
        if (c == 0x0E207800u)
        {
            Ins q = new Ins(); q.op = "vfcvtl"; q.rd = rd; q.rn = rn; q.bytes = Q;
            ins = q; return true;
        }
        // SQSHL/UQSHL (registro) y SRSHL/URSHL (registro)
        if ((w & 0x9F20FC00u) == 0x0E204C00u)
        {
            Ins q = new Ins(); q.op = "vsqshl"; q.rd = rd; q.rn = rn; q.rm = rm; q.opc = U; q.ty = size; q.bytes = Q;
            ins = q; return true;
        }
        if ((w & 0x9F20FC00u) == 0x0E205400u)
        {
            Ins q = new Ins(); q.op = "vrshl"; q.rd = rd; q.rn = rn; q.rm = rm; q.opc = U; q.ty = size; q.bytes = Q;
            ins = q; return true;
        }
        // FMAXNMV/FMINNMV/FMAXV/FMINV (across lanes FP)
        if (Q == 1 && (c == 0x2E20C800u || c == 0x2E20F800u))
        {
            Ins q = new Ins(); q.op = "vfmaxminv"; q.rd = rd; q.rn = rn;
            q.opc = c == 0x2E20C800u ? 0 : 1; q.bit = (int)((w >> 23) & 1);
            ins = q; return true;
        }
        // FCMEQ/FCMGE/FCMGT escalares FP (S/D)
        if (Q == 1 && (c == 0x1E20E400u || c == 0x3E20E400u))
        {
            int prec = (int)((w >> 22) & 1);
            int fop = c == 0x1E20E400u ? 0 : (((w >> 23) & 1) != 0 ? 2 : 1);
            Ins q = new Ins(); q.op = "vfscmp"; q.rd = rd; q.rn = rn; q.rm = rm; q.ty = prec; q.opc = fop;
            ins = q; return true;
        }
        // SHA256SU0 / SHA512SU0 (schedule update 0)
        if ((w & 0xFFFFFC00u) == 0x5E282800u)
        {
            Ins q = new Ins(); q.op = "vsha256su0"; q.rd = rd; q.rn = rn;
            ins = q; return true;
        }
        if ((w & 0xFFFFFC00u) == 0xCEC08000u)
        {
            Ins q = new Ins(); q.op = "vsha512su0"; q.rd = rd; q.rn = rn;
            ins = q; return true;
        }
        // AES: AESE/AESD/AESMC/AESIMC (Q=1, U=0)
        if (Q == 1 && U == 0 && (m9 == 0x0E284800u || m9 == 0x0E285800u || m9 == 0x0E286800u || m9 == 0x0E287800u))
        {
            int aop = m9 == 0x0E284800u ? 0 : m9 == 0x0E285800u ? 1 : m9 == 0x0E286800u ? 2 : 3;
            Ins q = new Ins(); q.op = "vaes"; q.rd = rd; q.rn = rn; q.opc = aop;
            ins = q; return true;
        }
        // Scalar shift by immediate -> vshift con 1 lane de 64 bits
        if ((w & 0x9F800400u) == 0x1F000400u)
        {
            int opcode = (int)((w >> 11) & 0x1F);
            int immh = (int)((w >> 19) & 0xF), imm7 = (int)((w >> 16) & 0x7F);
            if (immh < 8) return false; // solo D (64 bits)
            int mode = -1, sh = 0, esz = 64;
            if (opcode == 0x00) { mode = U == 0 ? 0 : 1; sh = 2 * esz - imm7; }
            else if (opcode == 0x02) { mode = U == 0 ? 2 : 3; sh = 2 * esz - imm7; }
            else if (opcode == 0x04) { mode = U == 0 ? 4 : 5; sh = 2 * esz - imm7; }
            else if (opcode == 0x06) { mode = U == 0 ? 6 : 7; sh = 2 * esz - imm7; }
            else if (opcode == 0x08) { if (U == 0) return false; mode = 8; sh = 2 * esz - imm7; }
            else if (opcode == 0x0A) { mode = U == 0 ? 9 : 10; sh = imm7 - esz; }
            else return false;
            if (opcode == 0x0A) { if (sh < 0 || sh >= esz) return false; } else { if (sh < 1 || sh > esz) return false; }
            Ins q2 = new Ins(); q2.op = "vshift"; q2.rd = rd; q2.rn = rn; q2.opc = mode; q2.ty = 64; q2.amt = sh; q2.bytes = 0;
            ins = q2; return true;
        }
        return false;
    }

    const uint FLAG = 0x80000000u, ALL = 0xFFFFFFFFu, CALLEE = 0x7FF80000u;
    static bool Def(uint D, int r) { return r == 31 || (r >= 0 && r <= 30 && ((D >> r) & 1) != 0); }
    static bool RegBad(int r) { return r != 31 && (r < 0 || r > 30); }

    static Dictionary<string, int> diagUnsup = new Dictionary<string, int>();
    static Dictionary<string, string> diagUnsupEx = new Dictionary<string, string>();
    static Dictionary<string, int> diagNoRet = new Dictionary<string, int>();
    static Dictionary<string, string> diagNoRetEx = new Dictionary<string, string>();
    static Dictionary<string, string> diagUnsupFn = new Dictionary<string, string>();
    static Dictionary<string, string> diagNoRetFn = new Dictionary<string, string>();
    static Dictionary<string, int> diagLee = new Dictionary<string, int>();
    static Dictionary<string, string> diagLeeEx = new Dictionary<string, string>();
    static Dictionary<string, string> diagLeeCtx = new Dictionary<string, string>();
    static string Grp(uint w) { return (((w >> 21) & 0x7FF) | (((w >> 31) & 1) << 11)).ToString("x3"); }
    static void Bump(Dictionary<string, int> d, Dictionary<string, string> ex, uint w)
    {
        string k = Grp(w);
        if (!d.ContainsKey(k)) { d[k] = 0; ex[k] = w.ToString("x8"); }
        d[k]++;
    }

    // Devuelve la funcion analizada o null si no es traducible. Razon en why.
    static Tr Analyze(Fn f, out string why)
    {
        why = "";
        if (f.Size < 4 || f.Size > 262144 || (f.Size % 4) != 0) { why = "tam"; return null; }
        int N = (int)(f.Size / 4);
        Ins[] code = new Ins[N];
        bool[] seen = new bool[N];
        Queue<int> work = new Queue<int>();
        work.Enqueue(0); seen[0] = true;
        bool hasBr = false;
        while (work.Count > 0)
        {
            int i = work.Dequeue();
            uint word = BitConverter.ToUInt32(data, OffOf(f.Addr + (ulong)(i * 4)));
            Ins it;
            if (!Decode(word, out it)) { Bump(diagUnsup, diagUnsupEx, word); string kk = Grp(word); if (!diagUnsupFn.ContainsKey(kk)) diagUnsupFn[kk] = f.Name + "@" + f.Addr.ToString("x") + "/" + f.Size + " i=" + i; why = "unsup"; return null; }
            code[i] = it;
            long ia = (long)f.Addr + i * 4;
            it.addr = (ulong)ia;
            if (it.op == "adr") it.imm = (ulong)(ia + it.off);
            else if (it.op == "adrp") it.imm = (ulong)((ia & ~0xFFFL) + (it.off << 12));
            else if (it.op == "ldlit") it.imm = (ulong)(ia + it.off);
            int[] next;
            if (it.op == "b" || it.op == "bl")
            {
                if (it.off % 4 != 0) { why = "off"; return null; }
                long ti = i + it.off / 4;
                if (it.op == "b")
                {
                    if (ti >= 0 && ti < N) { it.target = (int)ti; next = new int[] { (int)ti }; }
                    else { it.tail = true; it.imm = (ulong)(ia + it.off); it.target = -2; next = new int[0]; }
                }
                else
                {
                    it.imm = (ulong)(ia + it.off);
                    if (i + 1 >= N) { it.tail = true; next = new int[0]; } // BL al final: noreturn / thunk
                    else next = new int[] { i + 1 };
                }
            }
            else if (it.op == "bcond" || it.op == "cbz" || it.op == "cbnz" || it.op == "tbz" || it.op == "tbnz")
            {
                hasBr = true;
                if (it.off % 4 != 0) { why = "off"; return null; }
                long ti = i + it.off / 4;
                if (ti < 0 || ti >= N)
                {
                    // rama condicional fuera de la funcion = tail-call condicional
                    it.tail = true; it.imm = (ulong)(ia + it.off); it.target = -2; next = new int[] { i + 1 };
                }
                else { it.target = (int)ti; next = new int[] { (int)ti, i + 1 }; }
            }
            else if (it.op == "ret" || it.op == "br") { hasBr = true; next = new int[0]; }
            else if (it.op == "blr") { hasBr = true; next = new int[] { i + 1 }; }
            else next = new int[] { i + 1 };
            foreach (int s in next)
            {
                if (s < 0 || s >= N) { Bump(diagNoRet, diagNoRetEx, word); string kk = Grp(word); if (!diagNoRetFn.ContainsKey(kk)) diagNoRetFn[kk] = f.Name + "@" + f.Addr.ToString("x") + "/" + f.Size + " i=" + i; why = "no-ret"; return null; }
                if (!seen[s]) { seen[s] = true; work.Enqueue(s); }
            }
        }
        // Si hay br xN (saltos por tabla dentro de la funcion), incluir todas las palabras
        // de la funcion para que los destinos dinamicos tengan etiqueta en el C emitido.
        bool hasComputedBr = false;
        for (int i = 0; i < N; i++) if (seen[i] && code[i] != null && code[i].op == "br") { hasComputedBr = true; break; }
        if (hasComputedBr)
        {
            for (int i = 0; i < N; i++)
            {
                if (seen[i]) continue;
                uint word = BitConverter.ToUInt32(data, OffOf(f.Addr + (ulong)(i * 4)));
                Ins it;
                if (!Decode(word, out it)) { it = new Ins(); it.op = "skip"; }
                code[i] = it;
                it.addr = (ulong)((long)f.Addr + i * 4);
                long ia2 = (long)f.Addr + i * 4;
                if (it.op == "adr") it.imm = (ulong)(ia2 + it.off);
                else if (it.op == "adrp") it.imm = (ulong)((ia2 & ~0xFFFL) + (it.off << 12));
                else if (it.op == "ldlit") it.imm = (ulong)(ia2 + it.off);
                if (it.op == "b" || it.op == "bl")
                {
                    if (it.off % 4 != 0) { it = new Ins(); it.op = "skip"; it.addr = (ulong)ia2; code[i] = it; seen[i] = true; continue; }
                    long ti = i + it.off / 4;
                    if (it.op == "b")
                    {
                        if (ti >= 0 && ti < N) it.target = (int)ti;
                        else { it.tail = true; it.imm = (ulong)(ia2 + it.off); it.target = -2; }
                    }
                    else
                    {
                        it.imm = (ulong)(ia2 + it.off);
                        if (i + 1 >= N) it.tail = true;
                    }
                }
                else if (it.op == "bcond" || it.op == "cbz" || it.op == "cbnz" || it.op == "tbz" || it.op == "tbnz")
                {
                    if (it.off % 4 != 0) { it = new Ins(); it.op = "skip"; it.addr = (ulong)ia2; code[i] = it; seen[i] = true; continue; }
                    long ti = i + it.off / 4;
                    if (ti < 0 || ti >= N) { it.tail = true; it.imm = (ulong)(ia2 + it.off); it.target = -2; }
                    else it.target = (int)ti;
                }
                seen[i] = true;
            }
        }
        // compactar solo lo alcanzable en orden de direccion y reindexar destinos
        int[] map = new int[N];
        for (int i = 0; i < N; i++) map[i] = -1;
        List<Ins> ilist = new List<Ins>();
        for (int i = 0; i < N; i++) if (seen[i]) { map[i] = ilist.Count; ilist.Add(code[i]); }
        foreach (Ins it in ilist) if (it.target >= 0) it.target = map[it.target];
        List<Ins> ins = ilist;
        N = ilist.Count;

        uint[] D = new uint[N];
        for (int i = 0; i < N; i++) D[i] = ALL;
        D[0] = 0xFFFFFFFFu; // emisor e interprete inicializan x9..x30 y flags a 0: todo definido al entrar
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < N; i++)
            {
                if (D[i] == ALL) continue; // no alcanzada
                Ins q = ins[i];
                int[] srcs; int[] dsts;
                bool needFlag = false, setFlag = false, call = false;
                switch (q.op)
                {
                    case "movz": case "movn": srcs = new int[0]; dsts = new int[] { q.rd }; break;
                    case "movk": srcs = new int[] { q.rd }; dsts = new int[] { q.rd }; break;
                    case "andimm": case "orrimm": case "eorimm": case "andsimm": case "addimm": case "subimm": case "addsimm": case "subsimm": case "shiftimm":
                    case "ubfm": case "sbfm": case "rbit": case "rev16": case "rev32": case "rev": case "clz": case "cls":
                        srcs = new int[] { q.rn }; dsts = new int[] { q.rd }; break;
                    case "adr": case "adrp": case "ldlit": case "mrs": case "mrs_tp": srcs = new int[0]; dsts = new int[] { q.rd }; break;
                    case "bfm": srcs = new int[] { q.rn, q.rd }; dsts = new int[] { q.rd }; break;
                    case "addreg": case "subreg": case "addsreg": case "subsreg": case "logreg":
                    case "addext": case "udiv": case "sdiv": case "lslv": case "lsrv": case "asrv": case "rorv": case "extr":
                        srcs = new int[] { q.rn, q.rm }; dsts = new int[] { q.rd }; break;
                    case "madd": srcs = new int[] { q.rn, q.rm, q.rt2 }; dsts = new int[] { q.rd }; break;
                    case "maddl": srcs = new int[] { q.rn, q.rm, q.rt2 }; dsts = new int[] { q.rd }; break;
                    case "vmovi0": srcs = new int[0]; dsts = new int[0]; break;
                    case "vld": case "vst": srcs = new int[] { q.rn }; dsts = (q.opc == 1 || q.opc == 3) ? new int[] { q.rn } : new int[0]; break;
                    case "vldp": case "vstp": srcs = new int[] { q.rn }; dsts = q.opc != 0 ? new int[] { q.rn } : new int[0]; break;
                    case "loadreg": srcs = new int[] { q.rn, q.rm }; dsts = new int[] { q.rd }; break;
                    case "storereg": srcs = new int[] { q.rn, q.rm, q.rd }; dsts = new int[0]; break;
                    case "ldimm": srcs = new int[] { q.rn }; dsts = (q.opc == 1 || q.opc == 3) ? new int[] { q.rd, q.rn } : new int[] { q.rd }; break;
                    case "stimm": srcs = new int[] { q.rn, q.rd }; dsts = (q.opc == 1 || q.opc == 3) ? new int[] { q.rn } : new int[0]; break;
                    case "csel": srcs = new int[] { q.rn, q.rm }; dsts = new int[] { q.rd }; needFlag = true; break;
                    case "load": srcs = new int[] { q.rn }; dsts = new int[] { q.rd }; break;
                    case "store": srcs = new int[] { q.rn, q.rd }; dsts = new int[0]; break;
                    case "ldp": case "ldpsw": srcs = new int[] { q.rn }; dsts = q.opc != 0 ? new int[] { q.rd, q.rt2, q.rn } : new int[] { q.rd, q.rt2 }; break;
                    case "adcsub": srcs = new int[] { q.rn, q.rm }; dsts = new int[] { q.rd }; needFlag = true; break;
                    case "stp": srcs = new int[] { q.rn, q.rd, q.rt2 }; dsts = q.opc != 0 ? new int[] { q.rn } : new int[0]; break;
                    case "cbz": case "cbnz": case "tbz": case "tbnz": srcs = new int[] { q.rd }; dsts = new int[0]; break;
                    case "bcond": srcs = new int[0]; dsts = new int[0]; needFlag = true; break;
                    case "bl": srcs = new int[0]; dsts = new int[0]; call = true; break;
                    case "blr": srcs = new int[] { q.rn }; dsts = new int[0]; call = true; break;
                    case "br": srcs = new int[] { q.rn }; dsts = new int[0]; break;
                    case "ret": case "skip": srcs = new int[0]; dsts = new int[0]; break;
                    case "b": srcs = new int[0]; dsts = new int[0]; break;
                    case "vmovi": case "vlogic": case "vdupe": case "vinse": case "fmov_ff": case "fcvt": case "fmov_imm": case "vldlit":
                    case "fabs": case "fneg": case "fsqrt": case "frint": case "fadd": case "fsub": case "fmul":
                    case "fdiv": case "fmax": case "fmin": case "fma": case "fcmp": case "fnmul": case "fabd":
                    case "vaddsub": case "vmul": case "vfaddsub": case "vfmul": case "vfdiv":
                    case "vfmaxmin": case "vfmaxminnm": case "vfma": case "vcmeq": case "vcmtst":
                    case "vdups": case "vfabc": case "vcntnot": case "vabsneg": case "vrev": case "vcmp0":
                    case "vshift": case "vextl": case "vxtn": case "vsqxtn": case "vaddlong": case "vperm":
                    case "vext": case "vtbl": case "vcvtfv": case "vcvtf_sv": case "vfmule": case "vsccmp":
                    case "vfcmp": case "vfcmp0": case "vaddlv": case "vpaddlp": case "vaddp": case "vfaddpv":
                    case "vfaddp_s": case "vfcvtz": case "vfrint": case "vshlv": case "vmull": case "vshrn":
                    case "vmla": case "vhadd": case "vsat": case "vmull0": case "vabdl": case "vminmax":
                    case "vabd": case "vcmpint": case "vfcvtn": case "vaddp_d": case "vmule": case "vpmull":
                    case "sha1h": case "vfrecpe": case "vfrecpe_s": case "vfrecstep": case "vfmaxminp":
                    case "vaddhn": case "vclz": case "vfsqrt": case "vfcvtl": case "vaes":
                    case "vsha256su0": case "vsha512su0": case "vsqshl": case "vrshl": case "vfmaxminv":
                    case "vfscmp": case "vfcvtm": case "vfcvtp":
                        srcs = new int[0]; dsts = new int[0]; break;
                    case "fcsel": case "fccmp":
                        srcs = new int[0]; dsts = new int[0]; needFlag = true; break;
                    case "vdup": case "vins": case "fmov_gf": case "scvtf": case "ucvtf": case "vfmovsg":
                        srcs = new int[] { q.rn }; dsts = new int[0]; break;
                    case "umov": case "smov": case "fmov_fg": case "f2i": case "fcvtz_fix": case "vfmovg":
                        srcs = new int[0]; dsts = new int[] { q.rd }; break;
                    case "ccmp":
                        srcs = q.bit != 0 ? new int[] { q.rn } : new int[] { q.rn, q.rm }; dsts = new int[0]; needFlag = true; break;
                    case "mulh": srcs = new int[] { q.rn, q.rm }; dsts = new int[] { q.rd }; break;
                    case "ldar": case "ldxr": srcs = new int[] { q.rn }; dsts = new int[] { q.rd }; break;
                    case "stlr": srcs = new int[] { q.rn, q.rd }; dsts = new int[0]; break;
                    case "stxr": srcs = new int[] { q.rn, q.rd }; dsts = new int[] { q.rt2 }; break;
                    case "vldm": case "vstm": case "vld1r": case "vld1e": case "vst1e": case "vldnr": case "vldne": case "vstne":
                        if (q.bit != 0 && q.rm != 31) { srcs = new int[] { q.rn, q.rm }; dsts = new int[] { q.rn }; }
                        else { srcs = new int[] { q.rn }; dsts = q.bit != 0 ? new int[] { q.rn } : new int[0]; }
                        break;
                    default: why = "op?"; return null;
                }
                foreach (int r in srcs)
                {
                    if (RegBad(r)) { why = "reg-malo"; return null; }
                    if (!Def(D[i], r))
                    {
                        string lkk = q.op + ":r" + r;
                        if (!diagLee.ContainsKey(lkk)) { diagLee[lkk] = 0; diagLeeEx[lkk] = q.op + " " + BitConverter.ToUInt32(data, OffOf(f.Addr + (ulong)(i * 4))).ToString("x8"); diagLeeCtx[lkk] = f.Name + "@" + f.Addr.ToString("x") + "/" + f.Size + " i=" + i; }
                        diagLee[lkk]++; why = "lee-no-def"; return null;
                    }
                }
                foreach (int r in dsts) if (RegBad(r)) { why = "dest-malo"; return null; }
                if (needFlag && (D[i] & FLAG) == 0) { why = "flags-no-def"; return null; }
                uint o;
                if (call)
                {
                    // Emisor e interprete clarean x1..x17=0 y fl=0 tras la llamada; x0=retorno; x18..x30 se conservan
                    o = (D[i] & (CALLEE | (1u << 18))) | 0x0003FFFFu | FLAG;
                }
                else
                {
                    o = D[i];
                    foreach (int r in dsts) if (r != 31) o |= (1u << r);
                    bool sf = q.setFlags || q.op == "addsimm" || q.op == "subsimm" || q.op == "addsreg" || q.op == "subsreg" || q.op == "andsimm" || (q.op == "logreg" && q.opc == 3);
                    if (sf) o |= FLAG;
                    if (q.op == "csel") { } // flags se conservan
                }
                int[] succ;
                if (q.op == "ret" || q.op == "br" || (q.op == "b" && q.tail) || (q.op == "bl" && q.tail)) succ = new int[0];
                else if (q.op == "b") succ = new int[] { q.target };
                else if (q.op == "bcond" || q.op == "cbz" || q.op == "cbnz" || q.op == "tbz" || q.op == "tbnz")
                    succ = q.tail ? new int[] { i + 1 } : new int[] { q.target, i + 1 };
                else succ = new int[] { i + 1 };
                foreach (int s in succ)
                {
                    uint nd = o & D[s];
                    if (nd != D[s]) { D[s] = nd; changed = true; }
                }
            }
        }
        Tr t = new Tr(); t.ins = ins; t.fn = f; t.addr = f.Addr; t.hasBranches = hasBr;
        return t;
    }
    static ulong MaskV(ulong v, int w) { return w == 32 ? (ulong)(uint)v : v; }
    static uint FlAdd(ulong a, ulong b, ulong r, int w)
    {
        unchecked
        {
            uint N, Z, C, V;
            if (w == 32)
            {
                uint au = (uint)a, bu = (uint)b, ru = (uint)r;
                N = ru >> 31; Z = ru == 0 ? 1u : 0u; C = (uint)((((ulong)au + bu) >> 32) & 1); V = (uint)(((~(au ^ bu) & (au ^ ru)) >> 31) & 1);
            }
            else
            {
                N = (uint)((r >> 63) & 1); Z = r == 0 ? 1u : 0u; C = r < a ? 1u : 0u; V = (uint)(((~(a ^ b) & (a ^ r)) >> 63) & 1);
            }
            return (N << 3) | (Z << 2) | (C << 1) | V;
        }
    }
    static uint FlSub(ulong a, ulong b, ulong r, int w)
    {
        unchecked
        {
            uint N, Z, C, V;
            if (w == 32)
            {
                uint au = (uint)a, bu = (uint)b, ru = (uint)r;
                N = ru >> 31; Z = ru == 0 ? 1u : 0u; C = au >= bu ? 1u : 0u; V = (uint)((((au ^ bu) & (au ^ ru)) >> 31) & 1);
            }
            else
            {
                N = (uint)((r >> 63) & 1); Z = r == 0 ? 1u : 0u; C = a >= b ? 1u : 0u; V = (uint)((((a ^ b) & (a ^ r)) >> 63) & 1);
            }
            return (N << 3) | (Z << 2) | (C << 1) | V;
        }
    }
    static uint FlLog(ulong r, int w)
    {
        ulong v = MaskV(r, w);
        uint N = (uint)((v >> (w - 1)) & 1), Z = v == 0 ? 1u : 0u;
        return (N << 3) | (Z << 2);
    }
    static bool Cond(int c, uint f)
    {
        uint N = (f >> 3) & 1, Z = (f >> 2) & 1, C = (f >> 1) & 1, V = f & 1;
        switch (c)
        {
            case 0: return Z == 1; case 1: return Z == 0; case 2: return C == 1; case 3: return C == 0;
            case 4: return N == 1; case 5: return N == 0; case 6: return V == 1; case 7: return V == 0;
            case 8: return C == 1 && Z == 0; case 9: return !(C == 1 && Z == 0);
            case 10: return N == V; case 11: return N != V;
            case 12: return Z == 0 && N == V; case 13: return !(Z == 0 && N == V);
            default: return true;
        }
    }
    [StructLayout(LayoutKind.Explicit)]
    struct FB { [FieldOffset(0)] public ulong U; [FieldOffset(0)] public double D; [FieldOffset(0)] public uint U32; [FieldOffset(0)] public float F; }
    static ulong DBits(double d) { FB b = new FB(); b.D = d; return b.U; }
    static double BitsD(ulong u) { FB b = new FB(); b.U = u; return b.D; }
    static ulong FBits(float f) { FB b = new FB(); b.F = f; return (ulong)b.U32; }
    static float BitsF(ulong u) { FB b = new FB(); b.U32 = (uint)u; return b.F; }
    static ulong FpImmBits(uint imm8, bool single)
    {
        uint b7 = (imm8 >> 7) & 1, b6 = (imm8 >> 6) & 1, b5 = (imm8 >> 5) & 1, b4 = (imm8 >> 4) & 1;
        ulong frac = (ulong)(imm8 & 0xF);
        if (single)
        {
            uint exp = (((~b6) & 1u) << 7) | (b6 * 0x7Cu) | (b5 << 1) | b4;
            return ((ulong)b7 << 31) | ((ulong)exp << 23) | (frac << 19);
        }
        uint dexp = (((~b6) & 1u) << 10) | (b6 * 0x3FCu) | (b5 << 1) | b4;
        return ((ulong)b7 << 63) | ((ulong)dexp << 52) | (frac << 48);
    }
    static uint FlAdc(ulong a, ulong b, uint c, ulong r, int w)
    {
        unchecked
        {
            uint N, Z, C, V; c &= 1u;
            if (w == 32)
            {
                uint au = (uint)a, bu = (uint)b, ru = (uint)r;
                N = ru >> 31; Z = ru == 0 ? 1u : 0u;
                ulong s = (ulong)au + bu + c;
                C = (uint)((s >> 32) & 1); V = (uint)(((~(au ^ bu) & (au ^ ru)) >> 31) & 1);
            }
            else
            {
                N = (uint)((r >> 63) & 1); Z = r == 0 ? 1u : 0u;
                ulong s = a + b, s2 = s + c;
                C = (uint)(((s < a ? 1UL : 0UL) | (s2 < s ? 1UL : 0UL)) & 1);
                V = (uint)(((~(a ^ b) & (a ^ r)) >> 63) & 1);
            }
            return (N << 3) | (Z << 2) | (C << 1) | V;
        }
    }
    static double RoundM(double v, int mode)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return v;
        if (mode == 4) return v < 0 ? Math.Ceiling(v) : Math.Floor(v);
        if (mode == 3) return Math.Floor(v);
        if (mode == 2) return Math.Ceiling(v);
        double s = v < 0 ? -1.0 : 1.0, a = Math.Abs(v), f = Math.Floor(a), d = a - f;
        if (mode == 1) { if (d >= 0.5) f += 1.0; }
        else { if (d > 0.5) f += 1.0; else if (d == 0.5 && (((long)f & 1L) != 0)) f += 1.0; }
        return s * f;
    }
    static ulong F2I(double v, int mode, bool uns, int w)
    {
        double r = RoundM(v, mode);
        if (double.IsNaN(r)) return 0;
        if (uns)
        {
            if (r <= 0) return 0;
            if (w == 32) { if (r >= 4294967296.0) return 0xFFFFFFFFUL; return (ulong)(uint)r; }
            if (r >= 18446744073709551616.0) return ulong.MaxValue;
            return (ulong)r;
        }
        if (w == 32)
        {
            if (r >= 2147483648.0) return 0x7FFFFFFFUL;
            if (r < -2147483648.0) return 0x80000000UL;
            return (ulong)(uint)(int)r;
        }
        if (r >= 9223372036854775808.0) return 0x7FFFFFFFFFFFFFFFUL;
        if (r < -9223372036854775808.0) return 0x8000000000000000UL;
        return (ulong)(long)r;
    }
    static uint FcmpFlags(double a, double b)
    {
        if (a != a || b != b) return 3;
        if (a == b) return 6;
        return a < b ? 8u : 2u;
    }
    static double FMaxD(double a, double b) { if (a != a) return b; if (b != b) return a; return a > b ? a : b; }
    static double FMinD(double a, double b) { if (a != a) return b; if (b != b) return a; return a < b ? a : b; }
    static ulong MulHi(ulong a, ulong b, bool signed)
    {
        unchecked
        {
            ulong alo = (uint)a, ahi = a >> 32, blo = (uint)b, bhi = b >> 32;
            ulong p0 = alo * blo, p1 = alo * bhi, p2 = ahi * blo, p3 = ahi * bhi;
            ulong mid = (p0 >> 32) + (uint)p1 + (uint)p2;
            ulong hi = p3 + (p1 >> 32) + (p2 >> 32) + (mid >> 32);
            if (signed)
            {
                bool na = (a >> 63) != 0, nb = (b >> 63) != 0;
                if (na) hi -= b;
                if (nb) hi -= a;
            }
            return hi;
        }
    }
    static ulong VRep(ulong v, int bytes)
    {
        ulong mask = bytes >= 8 ? ulong.MaxValue : ((1UL << (8 * bytes)) - 1);
        v &= mask; ulong r = 0;
        for (int i = 0; i < 8; i += bytes) r |= v << (8 * i);
        return r;
    }
    static ulong VGet(ulong lo, ulong hi, int off, int n)
    {
        ulong v = 0;
        for (int i = 0; i < n; i++)
        {
            int b = off + i; ulong by = b < 8 ? (lo >> (8 * b)) : (hi >> (8 * (b - 8)));
            v |= (by & 0xFFUL) << (8 * i);
        }
        return v;
    }
    static void VSet(ref ulong lo, ref ulong hi, int off, int n, ulong v)
    {
        for (int i = 0; i < n; i++)
        {
            int b = off + i; ulong mask = 0xFFUL << (8 * (b < 8 ? b : b - 8));
            if (b < 8) lo = (lo & ~mask) | (((v >> (8 * i)) & 0xFFUL) << (8 * b));
            else hi = (hi & ~mask) | (((v >> (8 * i)) & 0xFFUL) << (8 * (b - 8)));
        }
    }
    static int ImmTy(int imm5)
    {
        if ((imm5 & 1) != 0) return 0;
        if ((imm5 & 2) != 0) return 1;
        if ((imm5 & 4) != 0) return 2;
        if ((imm5 & 8) != 0) return 3;
        return -1;
    }
    static ulong Sh(ulong v, int w, int ty, int amt)
    {
        unchecked
        {
            if (w == 32)
            {
                uint u = (uint)v, r;
                if (ty == 0) r = u << amt; else if (ty == 1) r = u >> amt; else if (ty == 2) r = (uint)((int)u >> amt); else r = amt == 0 ? u : ((u >> amt) | (u << (32 - amt)));
                return (ulong)r;
            }
            else
            {
                ulong r;
                if (ty == 0) r = v << amt; else if (ty == 1) r = v >> amt; else if (ty == 2) r = (ulong)((long)v >> amt); else r = amt == 0 ? v : ((v >> amt) | (v << (64 - amt)));
                return r;
            }
        }
    }
    static ulong ExtCall(ulong addr, ulong[] a)
    {
        unchecked
        {
            ulong h = 0x9E3779B97F4A7C15UL;
            h = (h ^ addr) * 0xBF58476D1CE4E5B9UL;
            for (int i = 0; i < 8; i++) h = (h ^ (a[i] + 0x9E3779B97F4A7C15UL * (ulong)(i + 1))) * 0x94D049BB133111EBUL;
            return h;
        }
    }
    static byte Dflt(ulong a)
    {
        unchecked
        {
            ulong z = a + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z = z ^ (z >> 31);
            return (byte)z;
        }
    }

    class Interp
    {
        public ulong[] x = new ulong[32];
        public ulong sp = 0;
        public ulong tp = 0;
        public ulong[] vl = new ulong[32], vh = new ulong[32];
        public uint fl = 0;
        public static bool Trace = false;
        public List<KeyValuePair<ulong, byte>> writes = new List<KeyValuePair<ulong, byte>>();
        public ulong digest = 0;
        byte RByte(ulong a) { for (int i = writes.Count - 1; i >= 0; i--) if (writes[i].Key == a) return writes[i].Value; return Dflt(a); }
        void WByte(ulong a, byte v) { writes.Add(new KeyValuePair<ulong, byte>(a, v)); unchecked { digest = digest * 1099511628211UL ^ a ^ ((ulong)v << 56); } }
        ulong Ld(ulong a, int n, bool sign, bool to64)
        {
            ulong v = 0; for (int i = 0; i < n; i++) v |= (ulong)RByte(a + (ulong)i) << (8 * i);
            if (sign && n < 8) { ulong m = 1UL << (n * 8 - 1); if ((v & m) != 0) v |= ~((1UL << (n * 8)) - 1); }
            if (!to64) v &= 0xFFFFFFFFUL; return v;
        }
        void St(ulong a, ulong v, int n) { for (int i = 0; i < n; i++) WByte(a + (ulong)i, (byte)(v >> (8 * i))); }
        ulong Get(int r) { return r == 31 ? 0 : (r < 0 || r >= 32 ? 0 : x[r]); }
        void Set(int r, ulong v, int w) { if (r != 31 && r >= 0 && r < 32) x[r] = MaskV(v, w); }
        ulong GetSp(int r) { return r == 31 ? sp : Get(r); }
        void SetSp(int r, ulong v, int w) { if (r == 31) sp = MaskV(v, 64); else Set(r, v, w); }

        static ulong Ext(ulong v, int opt)
        {
            unchecked
            {
                switch (opt)
                {
                    case 0: return v & 0xFF;
                    case 1: return v & 0xFFFF;
                    case 2: return v & 0xFFFFFFFFUL;
                    case 3: return v;
                    case 4: return (ulong)(long)(sbyte)(byte)v;
                    case 5: return (ulong)(long)(short)(ushort)v;
                    case 6: return (ulong)(long)(int)(uint)v;
                    default: return v;
                }
            }
        }
        static ulong MaskN(int n) { return n >= 64 ? ulong.MaxValue : ((1UL << n) - 1); }
        static ulong Ubfm(ulong src, int w, int immr, int imms)
        {
            unchecked
            {
                ulong v = w == 32 ? (uint)src : src;
                if (imms >= immr) return (v >> immr) & MaskN(imms - immr + 1);
                return (v & MaskN(imms + 1)) << (w - immr);
            }
        }
        static ulong Sbfm(ulong src, int w, int immr, int imms)
        {
            unchecked
            {
                ulong v = w == 32 ? (uint)src : src;
                ulong field; int k;
                if (imms >= immr) { k = imms - immr + 1; field = (v >> immr) & MaskN(k); }
                else { k = imms + 1; field = v & MaskN(k); }
                if ((field & (1UL << (k - 1))) != 0) field |= ~MaskN(k);
                if (imms < immr) field = field << (w - immr);
                return field;
            }
        }
        static ulong Bfm(ulong dst, ulong src, int w, int immr, int imms)
        {
            unchecked
            {
                ulong d = w == 32 ? (uint)dst : dst;
                ulong s = w == 32 ? (uint)src : src;
                if (imms >= immr) { int k = imms - immr + 1; ulong f = (s >> immr) & MaskN(k); return (d & ~MaskN(k)) | f; }
                else { int k = imms + 1, sh = w - immr; ulong f = (s & MaskN(k)) << sh; return (d & ~(MaskN(k) << sh)) | f; }
            }
        }
        static ulong RevBytes(ulong v, int n) { ulong r = 0; for (int i = 0; i < n; i++) r = (r << 8) | ((v >> (8 * i)) & 0xFF); return r; }
        static ulong RbitV(ulong v, int w) { ulong r = 0; for (int i = 0; i < w; i++) { r = (r << 1) | (v & 1); v >>= 1; } return r; }
        static int ClzV(ulong v, int w) { int n = 0; for (int i = w - 1; i >= 0; i--) { if (((v >> i) & 1) != 0) break; n++; } return n; }
        static int ClsV(ulong v, int w) { ulong s = (v >> (w - 1)) & 1; int n = 0; for (int i = w - 2; i >= 0; i--) { if (((v >> i) & 1) != s) break; n++; } return n; }
        static long SxV(ulong v, int bits) { ulong m = 1UL << (bits - 1); return (long)((v & MaskN(bits)) ^ m) - (long)m; }
        static ulong LowMask(int n) { return n >= 64 ? ulong.MaxValue : (n <= 0 ? 0UL : ((1UL << n) - 1)); }
        static ulong ShlV(ulong v, int bits, int sh) { ulong m = MaskN(bits); v &= m; if (sh == 0) return v; if (sh >= bits) return 0; return (v << sh) & m; }
        static ulong ShrV(ulong v, int bits, int sh) { ulong m = MaskN(bits); v &= m; if (sh == 0) return v; if (sh >= bits) return 0; return v >> sh; }
        static ulong SarV(ulong v, int bits, int sh) { long s = SxV(v, bits); ulong m = MaskN(bits); if (sh == 0) return (ulong)s & m; if (sh >= bits) return s < 0 ? m : 0; return ((ulong)(s >> sh)) & m; }
        static ulong RshrS(ulong v, int bits, int sh)
        {
            ulong m = MaskN(bits); v &= m; if (sh == 0) return v; long q; ulong rem;
            if (sh >= bits) { q = SxV(v, bits) < 0 ? -1 : 0; rem = v; if (rem >= (1UL << (bits - 1))) q++; }
            else { q = SxV(v, bits) >> sh; rem = v & ((1UL << sh) - 1); if (rem >= (1UL << (sh - 1))) q++; }
            return ((ulong)q) & m;
        }
        static ulong RshrU(ulong v, int bits, int sh)
        {
            ulong m = MaskN(bits); v &= m; if (sh == 0) return v; ulong q, rem;
            if (sh >= bits) { q = 0; rem = v; if (rem >= (1UL << (bits - 1))) q = 1; }
            else { q = v >> sh; rem = v & ((1UL << sh) - 1); if (rem >= (1UL << (sh - 1))) q++; }
            return q & m;
        }

        public double FD(int r) { return BitsD(vl[r]); }
        public float FS(int r) { return BitsF(vl[r]); }
        public void PD(int r, double v) { vl[r] = DBits(v); vh[r] = 0; }
        public void PS(int r, float v) { vl[r] = (ulong)FBits(v); vh[r] = 0; }
        public void PDc(int r, double v) { vl[r] = double.IsNaN(v) ? 0x7FF8000000000000UL : DBits(v); vh[r] = 0; }
        public void PSc(int r, float v) { vl[r] = float.IsNaN(v) ? 0x7FC00000UL : FBits(v); vh[r] = 0; }
        static byte AesGfmul(byte a, byte b)
    {
        byte p = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((b & 1) != 0) p ^= a;
            bool hi = (a & 0x80) != 0;
            a = (byte)(a << 1);
            if (hi) a ^= 0x1B;
            b >>= 1;
        }
        return p;
    }
    static byte AesInv(byte x)
    {
        if (x == 0) return 0;
        byte b = x, r = 1; int e = 254;
        while (e > 0) { if ((e & 1) != 0) r = AesGfmul(r, b); b = AesGfmul(b, b); e >>= 1; }
        return r;
    }
    static byte AesSbox(byte x)
    {
        byte v = AesInv(x);
        return (byte)((v ^ ((v << 1) | (v >> 7)) ^ ((v << 2) | (v >> 6)) ^ ((v << 3) | (v >> 5)) ^ ((v << 4) | (v >> 4)) ^ 0x63) & 0xFF);
    }
    static byte AesInvSbox(byte x)
    {
        for (int i = 0; i < 256; i++) if (AesSbox((byte)i) == x) return (byte)i;
        return 0;
    }
    static byte[] AesShiftRows(byte[] s)
    {
        byte[] r = new byte[16];
        for (int c = 0; c < 4; c++) for (int row = 0; row < 4; row++) r[row + 4 * c] = s[row + 4 * ((c + row) & 3)];
        return r;
    }
    static byte[] AesInvShiftRows(byte[] s)
    {
        byte[] r = new byte[16];
        for (int c = 0; c < 4; c++) for (int row = 0; row < 4; row++) r[row + 4 * ((c + row) & 3)] = s[row + 4 * c];
        return r;
    }
    static byte[] AesMixCols(byte[] s, bool inv)
    {
        byte[] r = new byte[16];
        for (int c = 0; c < 4; c++)
        {
            byte a0 = s[4 * c], a1 = s[4 * c + 1], a2 = s[4 * c + 2], a3 = s[4 * c + 3];
            if (!inv)
            {
                r[4 * c] = (byte)(AesGfmul(2, a0) ^ AesGfmul(3, a1) ^ a2 ^ a3);
                r[4 * c + 1] = (byte)(a0 ^ AesGfmul(2, a1) ^ AesGfmul(3, a2) ^ a3);
                r[4 * c + 2] = (byte)(a0 ^ a1 ^ AesGfmul(2, a2) ^ AesGfmul(3, a3));
                r[4 * c + 3] = (byte)(AesGfmul(3, a0) ^ a1 ^ a2 ^ AesGfmul(2, a3));
            }
            else
            {
                r[4 * c] = (byte)(AesGfmul(0x0E, a0) ^ AesGfmul(0x0B, a1) ^ AesGfmul(0x0D, a2) ^ AesGfmul(0x09, a3));
                r[4 * c + 1] = (byte)(AesGfmul(0x09, a0) ^ AesGfmul(0x0E, a1) ^ AesGfmul(0x0B, a2) ^ AesGfmul(0x0D, a3));
                r[4 * c + 2] = (byte)(AesGfmul(0x0D, a0) ^ AesGfmul(0x09, a1) ^ AesGfmul(0x0E, a2) ^ AesGfmul(0x0B, a3));
                r[4 * c + 3] = (byte)(AesGfmul(0x0B, a0) ^ AesGfmul(0x0D, a1) ^ AesGfmul(0x09, a2) ^ AesGfmul(0x0E, a3));
            }
        }
        return r;
    }
    static ulong PolyMul(ulong a, ulong b, int bits, out ulong hi)
    {
        ulong lo = 0; hi = 0;
        for (int i = 0; i < bits; i++)
            if (((a >> i) & 1) != 0)
                for (int j = 0; j < bits; j++)
                    if (((b >> j) & 1) != 0)
                    { int t = i + j; if (t < 64) lo ^= 1UL << t; else hi ^= 1UL << (t - 64); }
        return lo;
    }
    static ulong FCan(float f) { return float.IsNaN(f) ? 0x7FC00000UL : FBits(f); }
        static ulong DCan(double d) { return double.IsNaN(d) ? 0x7FF8000000000000UL : DBits(d); }
        public ulong Run(List<Ins> ins, out bool broke)
        {
            broke = false; int pc = 0, steps = 0;
            Dictionary<ulong, int> amap = null;
            while (pc >= 0 && pc < ins.Count)
            {
                if (++steps > 5000) { broke = true; return 0; }
                Ins q = ins[pc]; int nx = pc + 1;
                switch (q.op)
                {
                    case "movz": Set(q.rd, q.imm, q.w); break;
                    case "movn": Set(q.rd, ~q.imm, q.w); break;
                    case "movk": { ulong cur = Get(q.rd), m = 0xFFFFUL << q.sh; Set(q.rd, (cur & ~m) | q.imm, q.w); break; }
                    case "andimm": Set(q.rd, Get(q.rn) & q.imm, q.w); break;
                    case "orrimm": Set(q.rd, Get(q.rn) | q.imm, q.w); break;
                    case "eorimm": Set(q.rd, Get(q.rn) ^ q.imm, q.w); break;
                    case "andsimm": { ulong r = MaskV(Get(q.rn) & q.imm, q.w); Set(q.rd, r, q.w); fl = FlLog(r, q.w); break; }
                    case "addimm": SetSp(q.rd, GetSp(q.rn) + q.imm, q.w); break;
                    case "subimm": SetSp(q.rd, GetSp(q.rn) - q.imm, q.w); break;
                    case "addsimm": { ulong a = GetSp(q.rn); ulong r = MaskV(a + q.imm, q.w); Set(q.rd, r, q.w); fl = FlAdd(a, q.imm, r, q.w); break; }
                    case "subsimm": { ulong a = GetSp(q.rn); ulong r = MaskV(a - q.imm, q.w); Set(q.rd, r, q.w); fl = FlSub(a, q.imm, r, q.w); break; }
                    case "addreg": Set(q.rd, Get(q.rn) + Sh(Get(q.rm), q.w, q.ty, q.amt), q.w); break;
                    case "subreg": Set(q.rd, Get(q.rn) - Sh(Get(q.rm), q.w, q.ty, q.amt), q.w); break;
                    case "addsreg": { ulong b = Sh(Get(q.rm), q.w, q.ty, q.amt), r = MaskV(Get(q.rn) + b, q.w); Set(q.rd, r, q.w); fl = FlAdd(Get(q.rn), b, r, q.w); break; }
                    case "subsreg": { ulong b = Sh(Get(q.rm), q.w, q.ty, q.amt), r = MaskV(Get(q.rn) - b, q.w); Set(q.rd, r, q.w); fl = FlSub(Get(q.rn), b, r, q.w); break; }
                    case "logreg":
                        {
                            ulong a = Get(q.rn), b = Sh(Get(q.rm), q.w, q.ty, q.amt); if (q.invert) b = ~b;
                            ulong r = q.opc == 0 ? (a & b) : q.opc == 1 ? (a | b) : q.opc == 2 ? (a ^ b) : (a & b);
                            r = MaskV(r, q.w); Set(q.rd, r, q.w); if (q.opc == 3) fl = FlLog(r, q.w); break;
                        }
                    case "adcsub":
                        {
                            ulong bv = q.sub ? MaskV(~Get(q.rm), q.w) : MaskV(Get(q.rm), q.w);
                            uint cin = (fl >> 1) & 1; ulong r = MaskV(Get(q.rn) + bv + cin, q.w);
                            Set(q.rd, r, q.w); if (q.setFlags) fl = FlAdc(Get(q.rn), bv, cin, r, q.w); break;
                        }
                    case "shiftimm": Set(q.rd, Sh(Get(q.rn), q.w, q.ty, q.amt), q.w); break;
                    case "ubfm": Set(q.rd, Ubfm(Get(q.rn), q.w, q.amt, q.bit), q.w); break;
                    case "sbfm": Set(q.rd, Sbfm(Get(q.rn), q.w, q.amt, q.bit), q.w); break;
                    case "bfm": Set(q.rd, Bfm(Get(q.rd), Get(q.rn), q.w, q.amt, q.bit), q.w); break;
                    case "extr":
                        {
                            ulong a = Get(q.rn), b = Get(q.rm), r;
                            if (q.amt == 0) r = b;
                            else if (q.w == 32) r = (((uint)a << (32 - q.amt)) | ((uint)b >> q.amt));
                            else r = (a << (64 - q.amt)) | (b >> q.amt);
                            Set(q.rd, r, q.w); break;
                        }
                    case "adr": case "adrp": Set(q.rd, q.imm, 64); break;
                    case "addext":
                        {
                            ulong a = GetSp(q.rn);
                            ulong b = Ext(Get(q.rm), q.ty) << q.amt;
                            ulong r = MaskV(q.sub ? a - b : a + b, q.w);
                            if (q.setFlags) Set(q.rd, r, q.w); else SetSp(q.rd, r, q.w);
                            if (q.setFlags) fl = q.sub ? FlSub(a, b, r, q.w) : FlAdd(a, b, r, q.w);
                            break;
                        }
                    case "madd":
                        {
                            ulong p = MaskV(Get(q.rn) * Get(q.rm), q.w);
                            ulong r = q.sub ? Get(q.rt2) - p : Get(q.rt2) + p;
                            Set(q.rd, r, q.w); break;
                        }
                    case "udiv":
                        {
                            ulong a = Get(q.rn), b = Get(q.rm), r = 0;
                            if (q.w == 32) { uint x = (uint)a, y = (uint)b; r = y == 0 ? 0 : (ulong)(x / y); }
                            else r = b == 0 ? 0 : a / b;
                            Set(q.rd, r, q.w); break;
                        }
                    case "sdiv":
                        {
                            long a = q.w == 32 ? (long)(int)(uint)Get(q.rn) : (long)Get(q.rn);
                            long b = q.w == 32 ? (long)(int)(uint)Get(q.rm) : (long)Get(q.rm);
                            long r;
                            if (q.w == 32)
                            {
                                if (b == 0) r = 0;
                                else if ((int)a == int.MinValue && (int)b == -1) r = int.MinValue;
                                else r = (int)a / (int)b;
                            }
                            else
                            {
                                if (b == 0) r = 0;
                                else if (a == long.MinValue && b == -1) r = long.MinValue;
                                else r = a / b;
                            }
                            Set(q.rd, (ulong)r, q.w); break;
                        }
                    case "lslv": Set(q.rd, Sh(Get(q.rn), q.w, 0, (int)(Get(q.rm) & (ulong)(q.w - 1))), q.w); break;
                    case "lsrv": Set(q.rd, Sh(Get(q.rn), q.w, 1, (int)(Get(q.rm) & (ulong)(q.w - 1))), q.w); break;
                    case "asrv": Set(q.rd, Sh(Get(q.rn), q.w, 2, (int)(Get(q.rm) & (ulong)(q.w - 1))), q.w); break;
                    case "rorv": Set(q.rd, Sh(Get(q.rn), q.w, 3, (int)(Get(q.rm) & (ulong)(q.w - 1))), q.w); break;
                    case "loadreg":
                        {
                            ulong off = Ext(Get(q.rm), q.ty);
                            if (q.amt != 0) off <<= (q.bytes == 1 ? 0 : q.bytes == 2 ? 1 : q.bytes == 4 ? 2 : 3);
                            ulong v = Ld(Get(q.rn) + off, q.bytes, q.sign, q.dest64);
                            Set(q.rd, v, q.dest64 ? 64 : 32); break;
                        }
                    case "storereg":
                        {
                            ulong off = Ext(Get(q.rm), q.ty);
                            if (q.amt != 0) off <<= (q.bytes == 1 ? 0 : q.bytes == 2 ? 1 : q.bytes == 4 ? 2 : 3);
                            St(Get(q.rn) + off, Get(q.rd), q.bytes); break;
                        }
                    case "ldlit": Set(q.rd, Ld(q.imm, q.bytes, q.sign, q.dest64), 64); break;
                    case "vldlit":
                        if (q.bytes == 16) { vl[q.rd] = Ld(q.imm, 8, false, true); vh[q.rd] = Ld(q.imm + 8, 8, false, true); }
                        else { vl[q.rd] = Ld(q.imm, q.bytes, false, q.bytes == 8); vh[q.rd] = 0; }
                        break;
                    case "mrs": Set(q.rd, q.imm, 64); break;
                    case "mrs_tp": Set(q.rd, tp, 64); break;
                    case "ldimm":
                        {
                            ulong basev = GetSp(q.rn);
                            ulong a = q.opc == 1 ? basev : basev + q.imm;
                            if (q.opc == 1 || q.opc == 3) SetSp(q.rn, basev + q.imm, 64);
                            ulong v = Ld(a, q.bytes, q.sign, q.dest64);
                            Set(q.rd, v, q.dest64 ? 64 : 32); break;
                        }
                    case "stimm":
                        {
                            ulong basev = GetSp(q.rn);
                            ulong a = q.opc == 1 ? basev : basev + q.imm;
                            if (q.opc == 1 || q.opc == 3) SetSp(q.rn, basev + q.imm, 64);
                            St(a, Get(q.rd), q.bytes); break;
                        }
                    case "rbit": Set(q.rd, RbitV(Get(q.rn), q.w), q.w); break;
                    case "rev16":
                        if (q.w == 32) { uint u = (uint)Get(q.rn); Set(q.rd, (uint)(((u & 0x00FF00FFu) << 8) | ((u >> 8) & 0x00FF00FFu)), q.w); }
                        else { ulong u = Get(q.rn); Set(q.rd, ((u & 0x00FF00FF00FF00FFUL) << 8) | ((u >> 8) & 0x00FF00FF00FF00FFUL), q.w); }
                        break;
                    case "rev32": { ulong u = Get(q.rn); Set(q.rd, RevBytes(u & 0xFFFFFFFFUL, 4) | (RevBytes(u >> 32, 4) << 32), q.w); break; }
                    case "rev": Set(q.rd, RevBytes(Get(q.rn), q.w / 8), q.w); break;
                    case "clz": Set(q.rd, (ulong)ClzV(MaskV(Get(q.rn), q.w), q.w), q.w); break;
                    case "cls": Set(q.rd, (ulong)ClsV(MaskV(Get(q.rn), q.w), q.w), q.w); break;
                    case "csel":
                        {
                            ulong v;
                            if (Cond(q.cc, fl)) v = Get(q.rn);
                            else { v = Get(q.rm); if (q.ty == 1) v = v + 1; else if (q.ty == 2) v = ~v; else if (q.ty == 3) v = 0 - v; }
                            Set(q.rd, v, q.w); break;
                        }
                    case "load": { ulong v = Ld(GetSp(q.rn) + q.imm, q.bytes, q.sign, q.dest64); Set(q.rd, v, q.dest64 ? 64 : 32); break; }
                    case "store": St(GetSp(q.rn) + q.imm, Get(q.rd), q.bytes); break;
                    case "ldp":
                        {
                            ulong a, basev = GetSp(q.rn);
                            if (q.opc == 0) a = basev + q.imm;
                            else if (q.opc == 1) { a = basev + q.imm; SetSp(q.rn, a, 64); }
                            else { a = basev; SetSp(q.rn, basev + q.imm, 64); }
                            ulong v1 = Ld(a, q.bytes, false, q.bytes == 8), v2 = Ld(a + (ulong)q.bytes, q.bytes, false, q.bytes == 8);
                            Set(q.rd, v1, q.bytes * 8); Set(q.rt2, v2, q.bytes * 8); break;
                        }
                    case "stp":
                        {
                            ulong a, basev = GetSp(q.rn);
                            if (q.opc == 0) a = basev + q.imm;
                            else if (q.opc == 1) { a = basev + q.imm; SetSp(q.rn, a, 64); }
                            else { a = basev; SetSp(q.rn, basev + q.imm, 64); }
                            St(a, Get(q.rd), q.bytes); St(a + (ulong)q.bytes, Get(q.rt2), q.bytes); break;
                        }
                    case "ldpsw":
                        {
                            ulong a, basev = GetSp(q.rn);
                            if (q.opc == 0) a = basev + q.imm;
                            else if (q.opc == 1) { a = basev + q.imm; SetSp(q.rn, a, 64); }
                            else { a = basev; SetSp(q.rn, basev + q.imm, 64); }
                            ulong v1 = Ld(a, 4, true, true), v2 = Ld(a + 4, 4, true, true);
                            Set(q.rd, v1, 64); Set(q.rt2, v2, 64); break;
                        }
                    case "vmovi0": vl[q.rd] = 0; vh[q.rd] = 0; break;
                    case "vld":
                        {
                            ulong basev = GetSp(q.rn), a;
                            if (q.opc == 1) { a = basev; SetSp(q.rn, basev + q.imm, 64); }
                            else if (q.opc == 3) { a = basev + q.imm; SetSp(q.rn, a, 64); }
                            else a = basev + q.imm;
                            if (q.bytes == 16) { vl[q.rd] = Ld(a, 8, false, true); vh[q.rd] = Ld(a + 8, 8, false, true); }
                            else { vl[q.rd] = Ld(a, q.bytes, false, q.bytes == 8); vh[q.rd] = 0; }
                            break;
                        }
                    case "vst":
                        {
                            ulong basev = GetSp(q.rn), a;
                            if (q.opc == 1) { a = basev; SetSp(q.rn, basev + q.imm, 64); }
                            else if (q.opc == 3) { a = basev + q.imm; SetSp(q.rn, a, 64); }
                            else a = basev + q.imm;
                            if (q.bytes == 16) { St(a, vl[q.rd], 8); St(a + 8, vh[q.rd], 8); }
                            else St(a, vl[q.rd], q.bytes);
                            break;
                        }
                    case "vldp":
                        {
                            ulong a, basev = GetSp(q.rn);
                            if (q.opc == 0) a = basev + q.imm;
                            else if (q.opc == 1) { a = basev + q.imm; SetSp(q.rn, a, 64); }
                            else { a = basev; SetSp(q.rn, basev + q.imm, 64); }
                            int[] rr = new int[] { q.rd, q.rt2 };
                            for (int k = 0; k < 2; k++)
                            {
                                ulong aa = a + (ulong)(q.bytes * k);
                                if (q.bytes == 16) { vl[rr[k]] = Ld(aa, 8, false, true); vh[rr[k]] = Ld(aa + 8, 8, false, true); }
                                else { vl[rr[k]] = Ld(aa, q.bytes, false, q.bytes == 8); vh[rr[k]] = 0; }
                            }
                            break;
                        }
                    case "vstp":
                        {
                            ulong a, basev = GetSp(q.rn);
                            if (q.opc == 0) a = basev + q.imm;
                            else if (q.opc == 1) { a = basev + q.imm; SetSp(q.rn, a, 64); }
                            else { a = basev; SetSp(q.rn, basev + q.imm, 64); }
                            int[] rr = new int[] { q.rd, q.rt2 };
                            for (int k = 0; k < 2; k++)
                            {
                                ulong aa = a + (ulong)(q.bytes * k);
                                if (q.bytes == 16) { St(aa, vl[rr[k]], 8); St(aa + 8, vh[rr[k]], 8); }
                                else St(aa, vl[rr[k]], q.bytes);
                            }
                            break;
                        }
                    case "maddl":
                        {
                            unchecked
                            {
                                ulong a = Get(q.rn), b = Get(q.rm), p;
                                if (q.ty == 1) p = (ulong)((long)(int)(uint)a * (long)(int)(uint)b);
                                else p = (ulong)(uint)a * (ulong)(uint)b;
                                ulong r = q.sub ? Get(q.rt2) - p : Get(q.rt2) + p;
                                Set(q.rd, r, 64);
                            }
                            break;
                        }
                    case "vmovi":
                        {
                            ulong pat = VRep(q.imm, q.w / 8);
                            if (q.opc == 0) { vl[q.rd] = pat; vh[q.rd] = q.bytes != 0 ? pat : 0; }
                            else if (q.opc == 2) { vl[q.rd] = vl[q.rd] | pat; vh[q.rd] = q.bytes != 0 ? (vh[q.rd] | pat) : 0; }
                            else { ulong nm = ~pat; vl[q.rd] = vl[q.rd] & nm; vh[q.rd] = q.bytes != 0 ? (vh[q.rd] & nm) : 0; }
                            break;
                        }
                    case "vlogic":
                        {
                            ulong a0 = vl[q.rn], a1 = vh[q.rn], b0 = vl[q.rm], b1 = vh[q.rm], d0 = vl[q.rd], d1 = vh[q.rd], r0, r1;
                            int op = q.opc;
                            if (op == 0) { r0 = a0 & b0; r1 = a1 & b1; }
                            else if (op == 1) { r0 = a0 & ~b0; r1 = a1 & ~b1; }
                            else if (op == 2) { r0 = a0 | b0; r1 = a1 | b1; }
                            else if (op == 3) { r0 = a0 | ~b0; r1 = a1 | ~b1; }
                            else if (op == 4) { r0 = a0 ^ b0; r1 = a1 ^ b1; }
                            else if (op == 5) { r0 = (d0 & a0) | (~d0 & b0); r1 = (d1 & a1) | (~d1 & b1); }
                            else if (op == 6) { r0 = (d0 & ~b0) | (a0 & b0); r1 = (d1 & ~b1) | (a1 & b1); }
                            else { r0 = (d0 & b0) | (a0 & ~b0); r1 = (d1 & b1) | (a1 & ~b1); }
                            vl[q.rd] = r0; vh[q.rd] = q.bytes != 0 ? r1 : 0; break;
                        }
                    case "vdup":
                        {
                            int eb = 1 << q.ty; ulong v = Get(q.rn);
                            if (eb < 8) v &= (1UL << (8 * eb)) - 1;
                            ulong pat = VRep(v, eb); vl[q.rd] = pat; vh[q.rd] = q.bytes != 0 ? pat : 0; break;
                        }
                    case "vdupe":
                        {
                            int eb = 1 << q.ty; ulong v = VGet(vl[q.rn], vh[q.rn], q.amt * eb, eb);
                            ulong pat = VRep(v, eb); vl[q.rd] = pat; vh[q.rd] = q.bytes != 0 ? pat : 0; break;
                        }
                    case "vinse":
                        {
                            int eb = 1 << q.ty; ulong v = VGet(vl[q.rn], vh[q.rn], (int)q.off * eb, eb);
                            ulong lo = vl[q.rd], hi = vh[q.rd]; VSet(ref lo, ref hi, q.amt * eb, eb, v); vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vins":
                        {
                            int eb = 1 << q.ty; ulong v = Get(q.rn); if (eb < 8) v &= (1UL << (8 * eb)) - 1;
                            ulong lo = vl[q.rd], hi = vh[q.rd]; VSet(ref lo, ref hi, q.amt * eb, eb, v); vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "umov":
                        {
                            int eb = 1 << q.ty; ulong v = VGet(vl[q.rn], vh[q.rn], q.amt * eb, eb); Set(q.rd, v, q.w); break;
                        }
                    case "smov":
                        {
                            int eb = 1 << q.ty; ulong v = VGet(vl[q.rn], vh[q.rn], q.amt * eb, eb); int bits = eb * 8;
                            if (bits < 64 && ((v >> (bits - 1)) & 1) != 0) v |= ~Ones((uint)bits);
                            Set(q.rd, v, q.w); break;
                        }
                    case "ccmp":
                        {
                            if (Cond(q.cc, fl))
                            {
                                ulong a = MaskV(Get(q.rn), q.w), b = MaskV(q.bit != 0 ? q.imm : Get(q.rm), q.w);
                                ulong r = MaskV(q.invert ? a + b : a - b, q.w);
                                fl = q.invert ? FlAdd(a, b, r, q.w) : FlSub(a, b, r, q.w);
                            }
                            else fl = (uint)q.opc;
                            break;
                        }
                    case "mulh": Set(q.rd, MulHi(Get(q.rn), Get(q.rm), q.sign), 64); break;
                    case "ldar": case "ldxr": Set(q.rd, Ld(Get(q.rn), q.bytes, false, q.dest64), q.w); break;
                    case "stlr": St(Get(q.rn), Get(q.rd), q.bytes); break;
                    case "stxr": St(Get(q.rn), Get(q.rd), q.bytes); Set(q.rt2, 0, 32); break;
                    case "vldm":
                        {
                            ulong a = GetSp(q.rn); int regs = q.bytes, regb = 8 << q.amt, eb = 1 << q.ty, lanes = regb / eb;
                            if (q.opc == 0)
                            {
                                for (int k = 0; k < regs; k++)
                                {
                                    int r = (q.rd + k) & 31; ulong off = (ulong)(k * regb);
                                    if (regb == 16) { vl[r] = Ld(a + off, 8, false, true); vh[r] = Ld(a + off + 8, 8, false, true); }
                                    else { vl[r] = Ld(a + off, 8, false, true); vh[r] = 0; }
                                }
                            }
                            else
                            {
                                int mult = q.opc;
                                if (q.amt == 0) for (int k = 0; k < mult; k++) vh[(q.rd + k) & 31] = 0;
                                for (int i = 0; i < lanes; i++)
                                    for (int k = 0; k < mult; k++)
                                    {
                                        int r = (q.rd + k) & 31;
                                        ulong v = Ld(a + (ulong)((i * mult + k) * eb), eb, false, eb == 8);
                                        ulong lo = vl[r], hi = vh[r]; VSet(ref lo, ref hi, i * eb, eb, v); vl[r] = lo; vh[r] = hi;
                                    }
                            }
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)(regs * regb) : Get(q.rm)), 64);
                            break;
                        }
                    case "vstm":
                        {
                            ulong a = GetSp(q.rn); int regs = q.bytes, regb = 8 << q.amt, eb = 1 << q.ty, lanes = regb / eb;
                            if (q.opc == 0)
                            {
                                for (int k = 0; k < regs; k++)
                                {
                                    int r = (q.rd + k) & 31; ulong off = (ulong)(k * regb);
                                    if (regb == 16) { St(a + off, vl[r], 8); St(a + off + 8, vh[r], 8); }
                                    else St(a + off, vl[r], 8);
                                }
                            }
                            else
                            {
                                int mult = q.opc;
                                for (int i = 0; i < lanes; i++)
                                    for (int k = 0; k < mult; k++)
                                    {
                                        int r = (q.rd + k) & 31;
                                        St(a + (ulong)((i * mult + k) * eb), VGet(vl[r], vh[r], i * eb, eb), eb);
                                    }
                            }
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)(regs * regb) : Get(q.rm)), 64);
                            break;
                        }
                    case "vld1r":
                        {
                            ulong a = GetSp(q.rn); int eb = 1 << q.ty; ulong v = Ld(a, eb, false, eb == 8);
                            ulong pat = VRep(v, eb); vl[q.rd] = pat; vh[q.rd] = q.amt != 0 ? pat : 0;
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)eb : Get(q.rm)), 64);
                            break;
                        }
                    case "vld1e":
                        {
                            ulong a = GetSp(q.rn); int eb = 1 << q.ty; ulong v = Ld(a, eb, false, eb == 8);
                            ulong lo = vl[q.rd], hi = vh[q.rd]; VSet(ref lo, ref hi, q.amt * eb, eb, v); vl[q.rd] = lo; vh[q.rd] = hi;
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)eb : Get(q.rm)), 64);
                            break;
                        }
                    case "vldnr":
                        {
                            ulong a = GetSp(q.rn); int eb = 1 << q.ty; ulong v = Ld(a, eb, false, eb == 8); ulong pat = VRep(v, eb);
                            for (int k = 0; k < q.bytes; k++) { int r = (q.rd + k) & 31; vl[r] = pat; vh[r] = q.amt != 0 ? pat : 0; }
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)(q.bytes * eb) : Get(q.rm)), 64);
                            break;
                        }
                    case "vldne":
                        {
                            ulong a = GetSp(q.rn); int eb = 1 << q.ty, off = q.amt * eb;
                            for (int k = 0; k < q.bytes; k++)
                            {
                                int r = (q.rd + k) & 31; ulong v = Ld(a + (ulong)(k * eb), eb, false, eb == 8);
                                ulong lo = vl[r], hi = vh[r]; VSet(ref lo, ref hi, off, eb, v); vl[r] = lo; vh[r] = hi;
                            }
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)(q.bytes * eb) : Get(q.rm)), 64);
                            break;
                        }
                    case "vstne":
                        {
                            ulong a = GetSp(q.rn); int eb = 1 << q.ty, off = q.amt * eb;
                            for (int k = 0; k < q.bytes; k++)
                            {
                                int r = (q.rd + k) & 31; St(a + (ulong)(k * eb), VGet(vl[r], vh[r], off, eb), eb);
                            }
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)(q.bytes * eb) : Get(q.rm)), 64);
                            break;
                        }
                    case "vst1e":
                        {
                            ulong a = GetSp(q.rn); int eb = 1 << q.ty; ulong v = VGet(vl[q.rd], vh[q.rd], q.amt * eb, eb);
                            St(a, v, eb);
                            if (q.bit != 0) SetSp(q.rn, a + (q.rm == 31 ? (ulong)eb : Get(q.rm)), 64);
                            break;
                        }
                    case "fmov_gf":
                        { ulong v = Get(q.rn); if (q.w == 32) v &= 0xFFFFFFFFUL; vl[q.rd] = v; vh[q.rd] = 0; break; }
                    case "fmov_fg":
                        { ulong v = q.w == 32 ? (vl[q.rn] & 0xFFFFFFFFUL) : vl[q.rn]; Set(q.rd, v, q.w); break; }
                    case "fmov_ff":
                        { vl[q.rd] = q.ty == 0 ? vl[q.rn] : (vl[q.rn] & 0xFFFFFFFFUL); vh[q.rd] = 0; break; }
                    case "fmov_imm":
                        { vl[q.rd] = q.imm; vh[q.rd] = 0; break; }
                    case "scvtf": case "ucvtf":
                        {
                            bool sg = q.op == "scvtf";
                            if (q.w == 32)
                            {
                                uint u = (uint)Get(q.rn);
                                if (q.ty == 0) { if (sg) PD(q.rd, (double)(int)u); else PD(q.rd, (double)u); }
                                else { if (sg) PS(q.rd, (float)(int)u); else PS(q.rd, (float)u); }
                            }
                            else
                            {
                                ulong u = Get(q.rn);
                                if (q.ty == 0) { if (sg) PD(q.rd, (double)(long)u); else PD(q.rd, (double)u); }
                                else { if (sg) PS(q.rd, (float)(long)u); else PS(q.rd, (float)u); }
                            }
                            break;
                        }
                    case "fcvt":
                        if (q.ty == 0) PDc(q.rd, (double)FS(q.rn)); else PSc(q.rd, (float)FD(q.rn)); break;
                    case "fabs":
                        if (q.ty == 0) { vl[q.rd] = vl[q.rn] & 0x7FFFFFFFFFFFFFFFUL; vh[q.rd] = 0; }
                        else { vl[q.rd] = vl[q.rn] & 0x7FFFFFFFUL; vh[q.rd] = 0; }
                        break;
                    case "fneg":
                        if (q.ty == 0) { vl[q.rd] = vl[q.rn] ^ 0x8000000000000000UL; vh[q.rd] = 0; }
                        else { vl[q.rd] = (vl[q.rn] ^ 0x80000000UL) & 0xFFFFFFFFUL; vh[q.rd] = 0; }
                        break;
                    case "fsqrt":
                        if (q.ty == 0) PDc(q.rd, Math.Sqrt(FD(q.rn))); else PSc(q.rd, (float)Math.Sqrt((double)FS(q.rn)));
                        break;
                    case "frint":
                        if (q.ty == 0) PDc(q.rd, RoundM(FD(q.rn), q.opc)); else PSc(q.rd, (float)RoundM((double)FS(q.rn), q.opc));
                        break;
                    case "f2i":
                        { double v = q.ty == 0 ? FD(q.rn) : (double)FS(q.rn); Set(q.rd, F2I(v, q.opc, q.invert, q.w), q.w); break; }
                    case "fcvtz_fix":
                        {
                            double v = q.ty == 0 ? FD(q.rn) : (double)FS(q.rn);
                            double scale = q.amt >= 64 ? 18446744073709551616.0 : (double)(1UL << q.amt);
                            Set(q.rd, F2I(v * scale, 4, q.invert, q.w), q.w); break;
                        }
                    case "fadd": case "fsub": case "fmul": case "fdiv": case "fmax": case "fmin":
                        {
                            if (q.ty == 0)
                            {
                                double a = FD(q.rn), b = FD(q.rm), r;
                                if (q.op == "fadd") r = a + b; else if (q.op == "fsub") r = a - b; else if (q.op == "fmul") r = a * b;
                                else if (q.op == "fdiv") r = a / b; else if (q.op == "fmax") r = FMaxD(a, b); else r = FMinD(a, b);
                                PDc(q.rd, r);
                            }
                            else
                            {
                                float a = FS(q.rn), b = FS(q.rm), r;
                                if (q.op == "fadd") r = a + b; else if (q.op == "fsub") r = a - b; else if (q.op == "fmul") r = a * b;
                                else if (q.op == "fdiv") r = a / b; else if (q.op == "fmax") r = (float)FMaxD((double)a, (double)b); else r = (float)FMinD((double)a, (double)b);
                                PSc(q.rd, r);
                            }
                            break;
                        }
                    case "fma":
                        {
                            if (q.ty == 0)
                            {
                                double a = FD(q.rn), b = FD(q.rm), c = FD(q.rt2), prod = a * b;
                                double r = q.sub ? c - prod : c + prod; if (q.invert) r = -r; PDc(q.rd, r);
                            }
                            else
                            {
                                float a = FS(q.rn), b = FS(q.rm), c = FS(q.rt2), prod = a * b;
                                float r = q.sub ? c - prod : c + prod; if (q.invert) r = -r; PSc(q.rd, r);
                            }
                            break;
                        }
                    case "fnmul":
                        if (q.ty == 0) PDc(q.rd, -(FD(q.rn) * FD(q.rm)));
                        else PSc(q.rd, -(FS(q.rn) * FS(q.rm)));
                        break;
                    case "fabd":
                        if (q.ty == 0) PDc(q.rd, Math.Abs(FD(q.rn) - FD(q.rm)));
                        else PSc(q.rd, Math.Abs(FS(q.rn) - FS(q.rm)));
                        break;
                    case "fcmp":
                        {
                            double a = q.ty == 0 ? FD(q.rn) : (double)FS(q.rn);
                            double b = q.bit != 0 ? 0.0 : (q.ty == 0 ? FD(q.rm) : (double)FS(q.rm));
                            fl = FcmpFlags(a, b); break;
                        }
                    case "fcsel":
                        {
                            bool tt = Cond(q.cc, fl);
                            if (q.ty == 0) PD(q.rd, tt ? FD(q.rn) : FD(q.rm)); else PS(q.rd, tt ? FS(q.rn) : FS(q.rm));
                            break;
                        }
                    case "fccmp":
                        {
                            if (Cond(q.cc, fl))
                            {
                                double a = q.ty == 0 ? FD(q.rn) : (double)FS(q.rn);
                                double b = q.ty == 0 ? FD(q.rm) : (double)FS(q.rm);
                                fl = FcmpFlags(a, b);
                            }
                            else fl = (uint)q.opc;
                            break;
                        }
                    case "vaddsub": case "vmul": case "vcmeq": case "vcmtst":
                        {
                            int eb = 1 << q.sh, lanes = (q.bytes != 0 ? 16 : 8) >> q.sh;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb;
                                ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), r;
                                if (q.op == "vaddsub") r = q.sub ? a - b : a + b;
                                else if (q.op == "vmul") r = a * b;
                                else if (q.op == "vcmeq") r = a == b ? ulong.MaxValue : 0;
                                else r = (a & b) != 0 ? ulong.MaxValue : 0;
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0;
                            break;
                        }
                    case "vfaddsub": case "vfmul": case "vfdiv": case "vfmaxmin": case "vfmaxminnm":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb;
                                ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), r;
                                if (eb == 4)
                                {
                                    float fa = BitsF(a), fb = BitsF(b), fr;
                                    if (q.op == "vfaddsub") fr = q.bit != 0 ? fa - fb : fa + fb;
                                    else if (q.op == "vfmul") fr = fa * fb;
                                    else if (q.op == "vfdiv") fr = fa / fb;
                                    else if (q.op == "vfmaxmin") fr = (float)(q.bit != 0 ? FMinD(fa, fb) : FMaxD(fa, fb));
                                    else fr = (float)(q.bit != 0 ? FMinD(fa, fb) : FMaxD(fa, fb));
                                    r = FCan(fr);
                                }
                                else
                                {
                                    double da = BitsD(a), db = BitsD(b), dr;
                                    if (q.op == "vfaddsub") dr = q.bit != 0 ? da - db : da + db;
                                    else if (q.op == "vfmul") dr = da * db;
                                    else if (q.op == "vfdiv") dr = da / db;
                                    else if (q.op == "vfmaxmin") dr = q.bit != 0 ? FMinD(da, db) : FMaxD(da, db);
                                    else dr = q.bit != 0 ? FMinD(da, db) : FMaxD(da, db);
                                    r = DCan(dr);
                                }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0;
                            break;
                        }
                    case "vfma":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb;
                                ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), c = VGet(vl[q.rd], vh[q.rd], off, eb), r;
                                if (eb == 4)
                                {
                                    float fa = BitsF(a), fb = BitsF(b), fc = BitsF(c), fr = q.bit != 0 ? fc - fa * fb : fc + fa * fb;
                                    r = FCan(fr);
                                }
                                else
                                {
                                    double da = BitsD(a), db = BitsD(b), dc = BitsD(c), dr = q.bit != 0 ? dc - da * db : dc + da * db;
                                    r = DCan(dr);
                                }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0;
                            break;
                        }
                    case "vdups":
                        { int eb = 1 << q.ty; vl[q.rd] = VGet(vl[q.rn], vh[q.rn], q.amt * eb, eb); vh[q.rd] = 0; break; }
                    case "vfabc":
                        {
                            if (q.ty == 0)
                            {
                                ulong ml = q.bit != 0 ? 0x8000000080000000UL : 0x7FFFFFFF7FFFFFFFUL;
                                if (q.bit != 0) { vl[q.rd] = vl[q.rn] ^ ml; vh[q.rd] = q.bytes != 0 ? (vh[q.rn] ^ ml) : 0; }
                                else { vl[q.rd] = vl[q.rn] & ml; vh[q.rd] = q.bytes != 0 ? (vh[q.rn] & ml) : 0; }
                            }
                            else
                            {
                                ulong m = q.bit != 0 ? 0x8000000000000000UL : 0x7FFFFFFFFFFFFFFFUL;
                                if (q.bit != 0) { vl[q.rd] = vl[q.rn] ^ m; vh[q.rd] = q.bytes != 0 ? (vh[q.rn] ^ m) : 0; }
                                else { vl[q.rd] = vl[q.rn] & m; vh[q.rd] = q.bytes != 0 ? (vh[q.rn] & m) : 0; }
                            }
                            break;
                        }
                    case "vcntnot":
                        {
                            ulong a0 = vl[q.rn], a1 = vh[q.rn], r0, r1;
                            if (q.bit != 0) { r0 = ~a0; r1 = ~a1; }
                            else
                            {
                                r0 = 0; r1 = 0;
                                for (int i = 0; i < 8; i++)
                                {
                                    int c0 = 0, c1 = 0;
                                    for (int j = 0; j < 8; j++) { c0 += (int)((a0 >> (8 * i + j)) & 1); c1 += (int)((a1 >> (8 * i + j)) & 1); }
                                    r0 |= (ulong)c0 << (8 * i); r1 |= (ulong)c1 << (8 * i);
                                }
                            }
                            vl[q.rd] = r0; vh[q.rd] = q.bytes != 0 ? r1 : 0; break;
                        }
                    case "vabsneg":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), r;
                                unchecked
                                {
                                    if (q.bit != 0) r = (ulong)(-(long)SxV(a, bits));
                                    else { long s = SxV(a, bits); r = (ulong)(s < 0 ? -s : s); }
                                }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vrev":
                        {
                            ulong a0 = vl[q.rn], a1 = vh[q.rn], r0, r1;
                            if (q.opc == 0) { r0 = RevBytes(a0, 8); r1 = RevBytes(a1, 8); }
                            else if (q.opc == 1) { r0 = RevBytes(a0 & 0xFFFFFFFFUL, 4) | (RevBytes(a0 >> 32, 4) << 32); r1 = RevBytes(a1 & 0xFFFFFFFFUL, 4) | (RevBytes(a1 >> 32, 4) << 32); }
                            else { ulong m = 0x00FF00FF00FF00FFUL; r0 = ((a0 & m) << 8) | ((a0 >> 8) & m); r1 = ((a1 & m) << 8) | ((a1 >> 8) & m); }
                            vl[q.rd] = r0; vh[q.rd] = q.bytes != 0 ? r1 : 0; break;
                        }
                    case "vcmp0":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb); bool t;
                                long s = SxV(a, bits);
                                if (q.opc == 0) t = a == 0; else if (q.opc == 1) t = s > 0; else if (q.opc == 2) t = s >= 0; else if (q.opc == 3) t = s <= 0; else t = s < 0;
                                VSet(ref lo, ref hi, off, eb, t ? ulong.MaxValue : 0UL);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vshift":
                        {
                            int bits = q.ty, eb = bits / 8, lanes = (q.bytes != 0 ? 16 : 8) / eb, sh = q.amt;
                            ulong lo = 0, hi = 0, m = MaskN(bits);
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), d = VGet(vl[q.rd], vh[q.rd], off, eb), r;
                                if (q.opc == 0) r = SarV(a, bits, sh);
                                else if (q.opc == 1) r = ShrV(a, bits, sh);
                                else if (q.opc == 2) r = d + SarV(a, bits, sh);
                                else if (q.opc == 3) r = d + ShrV(a, bits, sh);
                                else if (q.opc == 4) r = RshrS(a, bits, sh);
                                else if (q.opc == 5) r = RshrU(a, bits, sh);
                                else if (q.opc == 6) r = d + RshrS(a, bits, sh);
                                else if (q.opc == 7) r = d + RshrU(a, bits, sh);
                                else if (q.opc == 8) r = (ShrV(a, bits, sh) & LowMask(bits - sh)) | (d & (m & ~LowMask(bits - sh)));
                                else if (q.opc == 9) r = ShlV(a, bits, sh);
                                else { ulong low = LowMask(sh); r = (ShlV(a, bits, sh) & ~low) | (d & low); }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vextl":
                        {
                            int srcb = q.ty, srcbits = srcb * 8, dstb = srcb * 2, dstbits = srcbits * 2;
                            int lanes = 64 / srcbits, baseOff = q.bytes != 0 ? 8 : 0;
                            ulong lo = 0, hi = 0, dm = MaskN(dstbits);
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], baseOff + i * srcb, srcb);
                                ulong v = q.opc == 0 ? (ulong)SxV(a, srcbits) : a;
                                v = (v << q.amt) & dm;
                                VSet(ref lo, ref hi, i * dstb, dstb, v);
                            }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vxtn":
                        {
                            int srcb = 2 << q.ty, srcbits = srcb * 8, dstb = 1 << q.ty, lanes = 16 / srcb;
                            ulong lo = q.bytes != 0 ? vl[q.rd] : 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], i * srcb, srcb);
                                VSet(ref lo, ref hi, (q.bytes != 0 ? 8 : 0) + i * dstb, dstb, a);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vsqxtn":
                        {
                            int srcb = 2 << q.ty, srcbits = srcb * 8, dstb = 1 << q.ty, dstbits = dstb * 8, lanes = 16 / srcb;
                            long maxv = (1L << (dstbits - 1)) - 1, minv = -(1L << (dstbits - 1));
                            ulong lo = q.bytes != 0 ? vl[q.rd] : 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                long s = SxV(VGet(vl[q.rn], vh[q.rn], i * srcb, srcb), srcbits);
                                long v = s > maxv ? maxv : (s < minv ? minv : s);
                                VSet(ref lo, ref hi, (q.bytes != 0 ? 8 : 0) + i * dstb, dstb, (ulong)v);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vaddlong":
                        {
                            int srcb = 1 << q.ty, srcbits = srcb * 8, dstb = srcb * 2, dstbits = srcbits * 2, lanes = 64 / srcbits;
                            int baseOff = q.bit != 0 ? 8 : 0; bool uns = (q.opc & 1) != 0, wide = q.opc >= 2;
                            ulong lo = 0, hi = 0, dm = MaskN(dstbits);
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a, b;
                                if (wide)
                                {
                                    a = VGet(vl[q.rn], vh[q.rn], i * dstb, dstb);
                                    ulong sb = VGet(vl[q.rm], vh[q.rm], baseOff + i * srcb, srcb);
                                    b = uns ? sb : (ulong)SxV(sb, srcbits);
                                }
                                else
                                {
                                    ulong sa = VGet(vl[q.rn], vh[q.rn], baseOff + i * srcb, srcb), sb = VGet(vl[q.rm], vh[q.rm], baseOff + i * srcb, srcb);
                                    a = uns ? sa : (ulong)SxV(sa, srcbits);
                                    b = uns ? sb : (ulong)SxV(sb, srcbits);
                                }
                                VSet(ref lo, ref hi, i * dstb, dstb, (q.sub ? (a - b) : (a + b)) & dm);
                            }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vperm":
                        {
                            int eb = 1 << q.sh, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb, half = lanes / 2;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                bool fromA = true; int idx = 0;
                                if (q.opc == 0) { fromA = (i % 2) == 0; idx = i / 2; }
                                else if (q.opc == 1) { fromA = (i % 2) == 0; idx = half + i / 2; }
                                else if (q.opc == 2) { if (i < half) { fromA = true; idx = 2 * i; } else { fromA = false; idx = 2 * (i - half); } }
                                else if (q.opc == 3) { if (i < half) { fromA = true; idx = 2 * i + 1; } else { fromA = false; idx = 2 * (i - half) + 1; } }
                                else if (q.opc == 4) { int j = i / 2; if ((i % 2) == 0) { fromA = true; idx = 2 * j; } else { fromA = false; idx = 2 * j; } }
                                else { int j = i / 2; if ((i % 2) == 0) { fromA = true; idx = 2 * j + 1; } else { fromA = false; idx = 2 * j + 1; } }
                                ulong v = VGet(fromA ? vl[q.rn] : vl[q.rm], fromA ? vh[q.rn] : vh[q.rm], idx * eb, eb);
                                VSet(ref lo, ref hi, i * eb, eb, v);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vext":
                        {
                            int nbytes = q.bytes != 0 ? 16 : 8, imm = q.amt; ulong lo = 0, hi = 0;
                            for (int k = 0; k < nbytes; k++)
                            {
                                int si = k + imm; ulong by;
                                if (si < 8) by = (vl[q.rn] >> (8 * si)) & 0xFFUL;
                                else if (si < 16) by = (vh[q.rn] >> (8 * (si - 8))) & 0xFFUL;
                                else if (si < 24) by = (vl[q.rm] >> (8 * (si - 16))) & 0xFFUL;
                                else by = (vh[q.rm] >> (8 * (si - 24))) & 0xFFUL;
                                if (k < 8) lo |= by << (8 * k); else hi |= by << (8 * (k - 8));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vtbl":
                        {
                            int nregs = q.amt, nbytes = q.bytes != 0 ? 16 : 8;
                            ulong lo = 0, hi = 0, d0 = vl[q.rd], d1 = vh[q.rd];
                            for (int k = 0; k < nbytes; k++)
                            {
                                ulong idx = (vl[q.rm] >> (8 * k)) & 0xFFUL, res;
                                if (idx < (ulong)(16 * nregs))
                                {
                                    int reg = (q.rn + (int)(idx / 16)) & 31, bo = (int)(idx % 16) * 8;
                                    res = bo < 64 ? (vl[reg] >> bo) & 0xFFUL : (vh[reg] >> (bo - 64)) & 0xFFUL;
                                }
                                else res = q.bit != 0 ? (((k < 8 ? d0 : d1) >> (8 * (k & 7))) & 0xFFUL) : 0;
                                if (k < 8) lo |= res << (8 * k); else hi |= res << (8 * (k - 8));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vcvtfv":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0; bool uns = q.bit != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), r;
                                if (eb == 4) { uint u = (uint)a; r = FBits(uns ? (float)u : (float)(int)u); }
                                else { r = DBits(uns ? (double)a : (double)(long)a); }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vcvtf_sv":
                        {
                            bool uns = q.bit != 0;
                            if (q.ty == 0) { uint u = (uint)vl[q.rn]; vl[q.rd] = FBits(uns ? (float)u : (float)(int)u); }
                            else { ulong a = vl[q.rn]; vl[q.rd] = DBits(uns ? (double)a : (double)(long)a); }
                            vh[q.rd] = 0; break;
                        }
                    case "vfmule":
                        {
                            int eb = q.ty == 0 ? 4 : 8, idx = q.amt;
                            ulong el = VGet(vl[q.rm], vh[q.rm], idx * eb, eb);
                            if (q.sign)
                            {
                                if (eb == 4) { float a = BitsF(vl[q.rn]), b = BitsF(el), c = BitsF(vl[q.rd]), r; r = q.opc == 0 ? a * b : q.opc == 1 ? c + a * b : c - a * b; vl[q.rd] = FCan(r); }
                                else { double a = BitsD(vl[q.rn]), b = BitsD(el), c = BitsD(vl[q.rd]), r; r = q.opc == 0 ? a * b : q.opc == 1 ? c + a * b : c - a * b; vl[q.rd] = DCan(r); }
                                vh[q.rd] = 0;
                            }
                            else
                            {
                                int lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0;
                                for (int i = 0; i < lanes; i++)
                                {
                                    int off = i * eb;
                                    ulong av = VGet(vl[q.rn], vh[q.rn], off, eb), dv = VGet(vl[q.rd], vh[q.rd], off, eb), rv;
                                    if (eb == 4) { float a = BitsF(av), b = BitsF(el), c = BitsF(dv), r; r = q.opc == 0 ? a * b : q.opc == 1 ? c + a * b : c - a * b; rv = FCan(r); }
                                    else { double a = BitsD(av), b = BitsD(el), c = BitsD(dv), r; r = q.opc == 0 ? a * b : q.opc == 1 ? c + a * b : c - a * b; rv = DCan(r); }
                                    VSet(ref lo, ref hi, off, eb, rv);
                                }
                                vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0;
                            }
                            break;
                        }
                    case "vsccmp":
                        {
                            ulong a = vl[q.rn], b = vl[q.rm]; bool t;
                            if (q.opc == 0) t = (long)a > (long)b; else if (q.opc == 1) t = a > b;
                            else if (q.opc == 2) t = (long)a >= (long)b; else if (q.opc == 3) t = a >= b;
                            else if (q.opc == 4) t = a == b; else t = (a & b) != 0;
                            vl[q.rd] = t ? ulong.MaxValue : 0; vh[q.rd] = 0; break;
                        }
                    case "vfcmp":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb); bool t;
                                if (eb == 4) { float fa = BitsF(a), fb = BitsF(b); t = q.opc == 0 ? fa == fb : q.opc == 1 ? fa >= fb : fa > fb; }
                                else { double da = BitsD(a), db = BitsD(b); t = q.opc == 0 ? da == db : q.opc == 1 ? da >= db : da > db; }
                                VSet(ref lo, ref hi, off, eb, t ? ulong.MaxValue : 0);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfcmp0":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb); bool t;
                                if (eb == 4) { float fa = BitsF(a); t = q.opc == 0 ? fa == 0.0f : q.opc == 1 ? fa >= 0.0f : q.opc == 2 ? fa > 0.0f : q.opc == 3 ? fa <= 0.0f : fa < 0.0f; }
                                else { double da = BitsD(a); t = q.opc == 0 ? da == 0.0 : q.opc == 1 ? da >= 0.0 : q.opc == 2 ? da > 0.0 : q.opc == 3 ? da <= 0.0 : da < 0.0; }
                                VSet(ref lo, ref hi, off, eb, t ? ulong.MaxValue : 0);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vaddlv":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            if (q.opc >= 3)
                            {
                                bool uns2 = (q.opc & 1) != 0, isMin = q.opc >= 5; ulong best = VGet(vl[q.rn], vh[q.rn], 0, eb);
                                for (int i = 1; i < lanes; i++)
                                {
                                    ulong a = VGet(vl[q.rn], vh[q.rn], i * eb, eb); bool take;
                                    if (uns2) take = isMin ? (a < best) : (a > best);
                                    else { long sa = SxV(a, bits), sb = SxV(best, bits); take = isMin ? (sa < sb) : (sa > sb); }
                                    if (take) best = a;
                                }
                                vl[q.rd] = best & MaskN(bits); vh[q.rd] = 0; break;
                            }
                            ulong acc = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], i * eb, eb);
                                acc += q.opc == 1 ? (ulong)SxV(a, bits) : a;
                            }
                            vl[q.rd] = q.opc == 0 ? (acc & MaskN(bits)) : (acc & MaskN(2 * bits)); vh[q.rd] = 0; break;
                        }
                    case "vpaddlp":
                        {
                            int srcb = 1 << q.ty, srcbits = srcb * 8, dstb = srcb * 2, dstbits = srcbits * 2;
                            int lanes = (q.bytes != 0 ? 16 : 8) / (2 * srcb); ulong lo = 0, hi = 0, dm = MaskN(dstbits);
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], (2 * i) * srcb, srcb), b = VGet(vl[q.rn], vh[q.rn], (2 * i + 1) * srcb, srcb);
                                ulong va = q.bit != 0 ? a : (ulong)SxV(a, srcbits), vb = q.bit != 0 ? b : (ulong)SxV(b, srcbits);
                                VSet(ref lo, ref hi, i * dstb, dstb, (va + vb) & dm);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vaddp":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb, half = lanes / 2;
                            ulong lo = 0, hi = 0, m = MaskN(bits);
                            for (int i = 0; i < lanes; i++)
                            {
                                bool fromA = i < half; int j = fromA ? i : i - half;
                                ulong a = VGet(fromA ? vl[q.rn] : vl[q.rm], fromA ? vh[q.rn] : vh[q.rm], (2 * j) * eb, eb);
                                ulong b = VGet(fromA ? vl[q.rn] : vl[q.rm], fromA ? vh[q.rn] : vh[q.rm], (2 * j + 1) * eb, eb);
                                VSet(ref lo, ref hi, i * eb, eb, (a + b) & m);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfaddpv":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb, half = lanes / 2;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                bool fromA = i < half; int j = fromA ? i : i - half;
                                ulong a = VGet(fromA ? vl[q.rn] : vl[q.rm], fromA ? vh[q.rn] : vh[q.rm], (2 * j) * eb, eb);
                                ulong b = VGet(fromA ? vl[q.rn] : vl[q.rm], fromA ? vh[q.rn] : vh[q.rm], (2 * j + 1) * eb, eb);
                                ulong r = eb == 4 ? FCan(BitsF(a) + BitsF(b)) : DCan(BitsD(a) + BitsD(b));
                                VSet(ref lo, ref hi, i * eb, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfaddp_s":
                        {
                            if (q.ty == 0) vl[q.rd] = FCan(BitsF(VGet(vl[q.rn], vh[q.rn], 0, 4)) + BitsF(VGet(vl[q.rn], vh[q.rn], 4, 4)));
                            else vl[q.rd] = DCan(BitsD(VGet(vl[q.rn], vh[q.rn], 0, 8)) + BitsD(VGet(vl[q.rn], vh[q.rn], 8, 8)));
                            vh[q.rd] = 0; break;
                        }
                    case "vfcvtz":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; bool uns = q.bit != 0; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb);
                                double v = eb == 4 ? (double)BitsF(a) : BitsD(a);
                                VSet(ref lo, ref hi, off, eb, F2I(v, 4, uns, eb == 4 ? 32 : 64));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfrint":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), r;
                                if (eb == 4) r = FCan((float)RoundM((double)BitsF(a), q.opc));
                                else r = DCan(RoundM(BitsD(a), q.opc));
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vshlv":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; bool uns = q.opc != 0; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb);
                                long s = SxV(b, bits); ulong r;
                                if (s >= 0) r = s >= bits ? 0 : ShlV(a, bits, (int)s);
                                else if (s <= -bits) r = uns ? 0 : (SxV(a, bits) < 0 ? MaskN(bits) : 0);
                                else r = uns ? ShrV(a, bits, (int)(-s)) : SarV(a, bits, (int)(-s));
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vmull":
                        {
                            int srcb = 1 << q.ty, srcbits = srcb * 8, dstb = srcb * 2, dstbits = srcbits * 2, lanes = 64 / srcbits;
                            int baseOff = q.bit != 0 ? 8 : 0; bool uns = q.opc != 0; ulong lo = 0, hi = 0, dm = MaskN(dstbits);
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], baseOff + i * srcb, srcb), b = VGet(vl[q.rm], vh[q.rm], baseOff + i * srcb, srcb);
                                ulong prod = uns ? (a * b) : unchecked((ulong)(SxV(a, srcbits) * SxV(b, srcbits)));
                                ulong d = VGet(vl[q.rd], vh[q.rd], i * dstb, dstb);
                                VSet(ref lo, ref hi, i * dstb, dstb, (q.sub ? (d - prod) : (d + prod)) & dm);
                            }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vshrn":
                        {
                            int dstb = q.ty, dstbits = dstb * 8, srcb = dstb * 2, srcbits = dstbits * 2, lanes = 16 / srcb;
                            ulong lo = q.bit != 0 ? vl[q.rd] : 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], i * srcb, srcb);
                                ulong r = q.opc == 1 ? RshrU(a, srcbits, q.amt) : ShrV(a, srcbits, q.amt);
                                VSet(ref lo, ref hi, (q.bit != 0 ? 8 : 0) + i * dstb, dstb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bit != 0 ? hi : 0; break;
                        }
                    case "vmla":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0, m = MaskN(bits);
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb;
                                ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), d = VGet(vl[q.rd], vh[q.rd], off, eb);
                                ulong p = (a * b) & m;
                                VSet(ref lo, ref hi, off, eb, q.sub ? (d - p) : (d + p));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vhadd":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0; bool uns = q.opc != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb;
                                ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), r;
                                if (!uns) { long sa = SxV(a, bits), sb = SxV(b, bits); long s = q.sub ? sa - sb : sa + sb; r = (ulong)(s >> 1); }
                                else if (!q.sub) r = (a + b) >> 1;
                                else r = (ulong)(((long)a - (long)b) >> 1);
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vsat":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0, m = MaskN(bits), signbit = 1UL << (bits - 1), maxs = signbit - 1, mins = signbit; bool uns = q.opc != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb;
                                ulong a = VGet(vl[q.rn], vh[q.rn], off, eb) & m, b = VGet(vl[q.rm], vh[q.rm], off, eb) & m, r;
                                if (uns)
                                {
                                    if (!q.sub) { ulong s = a + b; bool ov = bits < 64 ? ((s & ~m) != 0) : (s < a); r = ov ? m : (s & m); }
                                    else r = (a < b) ? 0UL : (a - b);
                                }
                                else
                                {
                                    ulong s = q.sub ? ((a - b) & m) : ((a + b) & m);
                                    int sa = (int)((a >> (bits - 1)) & 1), sb = (int)((b >> (bits - 1)) & 1), ss = (int)((s >> (bits - 1)) & 1);
                                    bool ov = q.sub ? (sa != sb && ss != sa) : (sa == sb && ss != sa);
                                    r = ov ? (sa == 0 ? maxs : mins) : s;
                                }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vmull0":
                        {
                            int srcb = 1 << q.ty, srcbits = srcb * 8, dstb = srcb * 2, dstbits = srcbits * 2, lanes = 64 / srcbits;
                            int baseOff = q.bit != 0 ? 8 : 0; bool uns = q.opc != 0; ulong lo = 0, hi = 0, dm = MaskN(dstbits);
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], baseOff + i * srcb, srcb), b = VGet(vl[q.rm], vh[q.rm], baseOff + i * srcb, srcb);
                                ulong p = uns ? (a * b) : unchecked((ulong)(SxV(a, srcbits) * SxV(b, srcbits)));
                                VSet(ref lo, ref hi, i * dstb, dstb, p & dm);
                            }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vabdl":
                        {
                            int srcb = 1 << q.ty, srcbits = srcb * 8, dstb = srcb * 2, dstbits = srcbits * 2, lanes = 64 / srcbits;
                            int baseOff = q.bit != 0 ? 8 : 0; bool uns = q.opc != 0; ulong lo = 0, hi = 0, dm = MaskN(dstbits);
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], baseOff + i * srcb, srcb), b = VGet(vl[q.rm], vh[q.rm], baseOff + i * srcb, srcb);
                                long d = uns ? ((long)a - (long)b) : (SxV(a, srcbits) - SxV(b, srcbits));
                                ulong r = (ulong)(d < 0 ? -d : d);
                                VSet(ref lo, ref hi, i * dstb, dstb, r & dm);
                            }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vminmax":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0; bool uns = q.opc != 0, isMin = q.sub;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), r;
                                if (uns) r = isMin ? (a < b ? a : b) : (a > b ? a : b);
                                else { long sa = SxV(a, bits), sb = SxV(b, bits); r = isMin ? (sa < sb ? a : b) : (sa > sb ? a : b); }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vabd":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0, sb = 1UL << (bits - 1); bool uns = q.opc != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb);
                                ulong x = uns ? a : (a ^ sb), y = uns ? b : (b ^ sb);
                                VSet(ref lo, ref hi, off, eb, x >= y ? (x - y) : (y - x));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vcmpint":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong lo = 0, hi = 0; bool uns = q.bit != 0, ge = q.opc != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb);
                                bool t;
                                if (uns) t = ge ? (a >= b) : (a > b);
                                else { long sa = SxV(a, bits), sb2 = SxV(b, bits); t = ge ? (sa >= sb2) : (sa > sb2); }
                                VSet(ref lo, ref hi, off, eb, t ? ulong.MaxValue : 0UL);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfcvtn":
                        {
                            int baseOff = q.bytes != 0 ? 8 : 0; ulong lo = q.bytes != 0 ? vl[q.rd] : 0, hi = 0;
                            for (int j = 0; j < 2; j++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], j * 8, 8);
                                float f = (float)BitsD(a);
                                VSet(ref lo, ref hi, baseOff + j * 4, 4, FCan(f));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vaddp_d":
                        {
                            ulong a = VGet(vl[q.rn], vh[q.rn], 0, 8), b = VGet(vl[q.rn], vh[q.rn], 8, 8);
                            vl[q.rd] = a + b; vh[q.rd] = 0; break;
                        }
                    case "vmule":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            ulong el = VGet(vl[q.rm], vh[q.rm], q.amt * eb, eb), lo = 0, hi = 0, m = MaskN(bits);
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb;
                                ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), d = VGet(vl[q.rd], vh[q.rd], off, eb);
                                ulong p = (a * el) & m;
                                ulong r = q.opc == 0 ? p : (q.opc == 1 ? (d + p) : (d - p));
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vpmull":
                        {
                            int srcbits = q.ty == 0 ? 8 : 64, lanes = q.ty == 0 ? 8 : 1, srcb = srcbits / 8, dstb = srcb * 2;
                            int baseOff = q.bit != 0 ? 8 : 0; ulong lo = 0, hi = 0;
                            for (int k = 0; k < lanes; k++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], baseOff + k * srcb, srcb), b = VGet(vl[q.rm], vh[q.rm], baseOff + k * srcb, srcb), phi;
                                ulong plo = PolyMul(a, b, srcbits, out phi);
                                if (lanes == 1) { lo = plo; hi = phi; } else VSet(ref lo, ref hi, k * dstb, dstb, plo);
                            }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "sha1h":
                        {
                            uint u = (uint)vl[q.rn];
                            vl[q.rd] = (uint)((u << 30) | (u >> 2)); vh[q.rd] = 0; break;
                        }
                    case "vfrecpe":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0; bool rsq = q.bit != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), r;
                                if (eb == 4) { float fa = BitsF(a); float fr = rsq ? (float)(1.0 / Math.Sqrt((double)fa)) : 1.0f / fa; r = FCan(fr); }
                                else { double da = BitsD(a); double dr = rsq ? 1.0 / Math.Sqrt(da) : 1.0 / da; r = DCan(dr); }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfrecpe_s":
                        {
                            if (q.ty == 0) { float fa = BitsF(vl[q.rn]); float fr = q.bit != 0 ? (float)(1.0 / Math.Sqrt((double)fa)) : 1.0f / fa; vl[q.rd] = FCan(fr); }
                            else { double da = BitsD(vl[q.rn]); double dr = q.bit != 0 ? 1.0 / Math.Sqrt(da) : 1.0 / da; vl[q.rd] = DCan(dr); }
                            vh[q.rd] = 0; break;
                        }
                    case "vfrecstep":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0; bool rsq = q.bit != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), r;
                                if (eb == 4) { float fa = BitsF(a), fb = BitsF(b); float fr = rsq ? (3.0f - fa * fb) / 2.0f : (2.0f - fa * fb); r = FCan(fr); }
                                else { double da = BitsD(a), db = BitsD(b); double dr = rsq ? (3.0 - da * db) / 2.0 : (2.0 - da * db); r = DCan(dr); }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfmaxminp":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb, half = lanes / 2; ulong lo = 0, hi = 0; bool isMin = q.bit != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                bool fromA = i < half; int j = fromA ? i : i - half;
                                ulong a = VGet(fromA ? vl[q.rn] : vl[q.rm], fromA ? vh[q.rn] : vh[q.rm], (2 * j) * eb, eb);
                                ulong b = VGet(fromA ? vl[q.rn] : vl[q.rm], fromA ? vh[q.rn] : vh[q.rm], (2 * j + 1) * eb, eb);
                                ulong r;
                                if (eb == 4) { float fa = BitsF(a), fb = BitsF(b); r = FCan((float)(isMin ? FMinD((double)fa, (double)fb) : FMaxD((double)fa, (double)fb))); }
                                else { double da = BitsD(a), db = BitsD(b); r = DCan(isMin ? FMinD(da, db) : FMaxD(da, db)); }
                                VSet(ref lo, ref hi, i * eb, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vaddhn":
                        {
                            int dstb = 1 << q.ty, dstbits = dstb * 8, srcb = dstb * 2, srcbits = srcb * 8, lanes = 16 / srcb;
                            ulong lo = q.bytes != 0 ? vl[q.rd] : 0, hi = 0, mask = MaskN(srcbits); bool rounding = q.opc != 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], i * srcb, srcb), b = VGet(vl[q.rm], vh[q.rm], i * srcb, srcb);
                                ulong s = q.sub ? (a - b) : (a + b);
                                if (rounding) s += 1UL << (dstbits - 1);
                                s &= mask;
                                VSet(ref lo, ref hi, (q.bytes != 0 ? 8 : 0) + i * dstb, dstb, s >> dstbits);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vclz":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb);
                                VSet(ref lo, ref hi, off, eb, (ulong)ClzV(a, bits));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfsqrt":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), r;
                                if (eb == 4) r = FCan((float)Math.Sqrt((double)BitsF(a))); else r = DCan(Math.Sqrt(BitsD(a)));
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfcvtl":
                        {
                            int baseOff = q.bytes != 0 ? 8 : 0; ulong lo = 0, hi = 0;
                            for (int j = 0; j < 2; j++)
                            {
                                ulong a = VGet(vl[q.rn], vh[q.rn], baseOff + j * 4, 4);
                                VSet(ref lo, ref hi, j * 8, 8, DCan((double)BitsF(a)));
                            }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vaes":
                        {
                            byte[] st = new byte[16]; ulong s0, s1;
                            if (q.opc <= 1) { s0 = vl[q.rd] ^ vl[q.rn]; s1 = vh[q.rd] ^ vh[q.rn]; }
                            else { s0 = vl[q.rn]; s1 = vh[q.rn]; }
                            for (int i = 0; i < 8; i++) { st[i] = (byte)(s0 >> (8 * i)); st[8 + i] = (byte)(s1 >> (8 * i)); }
                            if (q.opc == 0) { for (int i = 0; i < 16; i++) st[i] = AesSbox(st[i]); st = AesShiftRows(st); }
                            else if (q.opc == 1) { for (int i = 0; i < 16; i++) st[i] = AesInvSbox(st[i]); st = AesInvShiftRows(st); }
                            else st = AesMixCols(st, q.opc == 3);
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < 8; i++) { lo |= (ulong)st[i] << (8 * i); hi |= (ulong)st[8 + i] << (8 * i); }
                            vl[q.rd] = lo; vh[q.rd] = hi; break;
                        }
                    case "vsha256su0":
                        {
                            ulong o1l = vl[q.rd], o1h = vh[q.rd];
                            uint w0 = (uint)o1l, w1 = (uint)(o1l >> 32), w2 = (uint)o1h, w3 = (uint)(o1h >> 32), n0 = (uint)vl[q.rn];
                            uint[] tw = new uint[] { w1, w2, w3, n0 }; uint[] ow = new uint[] { w0, w1, w2, w3 }; uint[] rw = new uint[4];
                            for (int e = 0; e < 4; e++) { uint x = tw[e]; uint s = (uint)Ror(x, 7, 32) ^ (uint)Ror(x, 18, 32) ^ (x >> 3); rw[e] = unchecked(ow[e] + s); }
                            vl[q.rd] = (ulong)rw[0] | ((ulong)rw[1] << 32); vh[q.rd] = (ulong)rw[2] | ((ulong)rw[3] << 32); break;
                        }
                    case "vsha512su0":
                        {
                            ulong wl = vl[q.rd], wh = vh[q.rd], xl = vl[q.rn];
                            ulong s0 = Ror(wh, 1, 64) ^ Ror(wh, 8, 64) ^ (wh >> 7);
                            ulong s1 = Ror(xl, 1, 64) ^ Ror(xl, 8, 64) ^ (xl >> 7);
                            vl[q.rd] = unchecked(wl + s0); vh[q.rd] = unchecked(wh + s1); break;
                        }
                    case "vfmovg":
                        Set(q.rd, vh[q.rn], 64); break;
                    case "vfmovsg":
                        vh[q.rd] = Get(q.rn); break;
                    case "vsqshl":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            bool uns = q.opc != 0; ulong lo = 0, hi = 0, m = MaskN(bits), signbit = 1UL << (bits - 1), maxs = signbit - 1, mins = signbit;
                            long minS = bits >= 64 ? long.MinValue : -(long)signbit;
                            long maxS = bits >= 64 ? long.MaxValue : (long)(signbit - 1);
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb) & m, b = VGet(vl[q.rm], vh[q.rm], off, eb), r;
                                long s = SxV(b, bits);
                                if (s >= 0)
                                {
                                    int sh = s >= bits ? bits : (int)s;
                                    if (uns)
                                    {
                                        if (a == 0) r = 0;
                                        else if (sh >= bits) r = m;
                                        else { ulong w = a << sh; bool ov = bits < 64 ? ((w & ~m) != 0) : (sh > 0 && (w >> sh) != a); r = ov ? m : (w & m); }
                                    }
                                    else
                                    {
                                        long sa = SxV(a, bits);
                                        if (sa == 0) r = 0;
                                        else if (sh >= bits) r = sa < 0 ? mins : maxs;
                                        else
                                        {
                                            long hh = maxS >> sh, ll = minS >> sh;
                                            if (sa > hh) r = maxs;
                                            else if (sa < ll) r = mins;
                                            else r = unchecked((ulong)(sa << sh)) & m;
                                        }
                                    }
                                }
                                else
                                {
                                    long rsh = s == long.MinValue ? (long)bits : -s;
                                    int sh2 = rsh >= bits ? bits : (int)rsh;
                                    r = uns ? ShrV(a, bits, sh2) : SarV(a, bits, sh2);
                                }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vrshl":
                        {
                            int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            bool uns = q.opc != 0; ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb), b = VGet(vl[q.rm], vh[q.rm], off, eb), r;
                                long s = SxV(b, bits);
                                if (s >= 0) r = s >= bits ? 0 : ShlV(a, bits, (int)s);
                                else
                                {
                                    long rsh = s == long.MinValue ? (long)bits : -s;
                                    int sh = rsh >= bits ? bits : (int)rsh;
                                    r = uns ? RshrU(a, bits, sh) : RshrS(a, bits, sh);
                                }
                                VSet(ref lo, ref hi, off, eb, r);
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "vfmaxminv":
                        {
                            bool isMin = q.bit != 0;
                            float best = BitsF(VGet(vl[q.rn], vh[q.rn], 0, 4));
                            for (int i = 1; i < 4; i++)
                            {
                                float f = BitsF(VGet(vl[q.rn], vh[q.rn], i * 4, 4));
                                best = (float)(isMin ? FMinD((double)best, (double)f) : FMaxD((double)best, (double)f));
                            }
                            vl[q.rd] = FCan(best); vh[q.rd] = 0; break;
                        }
                    case "vfscmp":
                        {
                            bool t;
                            if (q.ty == 0) { float fa = BitsF(vl[q.rn]), fb = BitsF(vl[q.rm]); t = q.opc == 0 ? fa == fb : q.opc == 1 ? fa >= fb : fa > fb; vl[q.rd] = t ? 0xFFFFFFFFUL : 0; }
                            else { double da = BitsD(vl[q.rn]), db = BitsD(vl[q.rm]); t = q.opc == 0 ? da == db : q.opc == 1 ? da >= db : da > db; vl[q.rd] = t ? ulong.MaxValue : 0; }
                            vh[q.rd] = 0; break;
                        }
                    case "vfcvtm": case "vfcvtp":
                        {
                            int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb; bool uns = q.bit != 0; int mode = q.op == "vfcvtm" ? 3 : 2;
                            ulong lo = 0, hi = 0;
                            for (int i = 0; i < lanes; i++)
                            {
                                int off = i * eb; ulong a = VGet(vl[q.rn], vh[q.rn], off, eb);
                                double v = eb == 4 ? (double)BitsF(a) : BitsD(a);
                                VSet(ref lo, ref hi, off, eb, F2I(v, mode, uns, eb == 4 ? 32 : 64));
                            }
                            vl[q.rd] = lo; vh[q.rd] = q.bytes != 0 ? hi : 0; break;
                        }
                    case "b": if (q.tail) return ExtCall(q.imm, Args()); nx = q.target; break;
                    case "bl": { if (q.tail) return ExtCall(q.imm, Args()); x[0] = ExtCall(q.imm, Args()); Clobber(); nx = pc + 1; break; }
                    case "blr": { ulong tg = Get(q.rn); x[0] = ExtCall(tg, Args()); Clobber(); nx = pc + 1; break; }
                    case "br":
                        {
                            ulong tg = Get(q.rn);
                            if (amap == null) { amap = new Dictionary<ulong, int>(); for (int z = 0; z < ins.Count; z++) if (ins[z].addr != 0) amap[ins[z].addr] = z; }
                            int bi;
                            if (amap.TryGetValue(tg, out bi)) { nx = bi; break; }
                            return ExtCall(tg, Args());
                        }
                    case "bcond": if (Cond(q.cc, fl)) { if (q.tail) return ExtCall(q.imm, Args()); nx = q.target; } break;
                    case "cbz": case "cbnz":
                        { ulong v = Get(q.rd); if (q.w == 32) v = (uint)v; bool z = v == 0; if ((q.op == "cbz") == z) { if (q.tail) return ExtCall(q.imm, Args()); nx = q.target; } break; }
                    case "tbz": case "tbnz":
                        { ulong v = Get(q.rd); bool z = ((v >> q.bit) & 1) == 0; if ((q.op == "tbz") == z) { if (q.tail) return ExtCall(q.imm, Args()); nx = q.target; } break; }
                    case "ret": return Get(0);
                    case "skip": break;
                }
                if (Trace)
                {
                    StringBuilder tb = new StringBuilder();
                    tb.Append("TR pc=" + pc + " op=" + q.op + " fl=" + fl.ToString("x"));
                    for (int xi = 0; xi < 32; xi++) tb.Append(" x" + xi + "=" + x[xi].ToString("x"));
                    for (int vi = 0; vi < 8; vi++) tb.Append(" v" + vi + "=" + vl[vi].ToString("x") + ":" + vh[vi].ToString("x"));
                    File.AppendAllText(@"C:\Users\Nixer\AppData\Local\Temp\opencode\spike\trace_interp2.txt", tb.ToString() + "\n");
                }
                pc = nx;
            }
            return Get(0);
        }
        ulong[] Args() { ulong[] a = new ulong[8]; for (int i = 0; i < 8; i++) a[i] = x[i]; return a; }
        void Clobber() { for (int i = 1; i <= 17; i++) x[i] = 0; fl = 0; }
    }
    static string Reg(int r) { return r == 31 ? "0ull" : "x" + r; }
    static string RegSp(int r) { return r == 31 ? "g_sp" : "x" + r; }
    static string SetSpLine(int r, string expr) { return r == 31 ? "  g_sp = " + expr + ";" : "  x" + r + " = " + expr + ";"; }
    static string Cast(string e, int w) { return w == 32 ? "(uint32_t)(" + e + ")" : "(" + e + ")"; }
    static string Hex(ulong v) { return "0x" + v.ToString("x") + "ull"; }
    static string Args8() { return "x0,x1,x2,x3,x4,x5,x6,x7"; }
    static string VDecl() { StringBuilder b = new StringBuilder(); for (int i = 0; i < 32; i++) { if (i < 8) b.Append(" uint64_t v" + i + "l=g_val[" + i + "],v" + i + "h=g_vah[" + i + "];"); else b.Append(" uint64_t v" + i + "l=0,v" + i + "h=0;"); } return b.ToString(); }

    static string ClobberLine()
    {
        if (!RealMode) return "  x1=x2=x3=x4=x5=x6=x7=x8=x9=x10=x11=x12=x13=x14=x15=x16=x17=0; fl=0;";
        return "  x1=g_r1; x2=g_r2; x3=g_r3; x4=g_r4; x5=g_r5; x6=g_r6; x7=g_r7; x8=x9=x10=x11=x12=x13=x14=x15=x16=x17=0;" +
               " v0l=g_v0l; v0h=g_v0h; v1l=g_v1l; v1h=g_v1h; v2l=g_v2l; v2h=g_v2h; v3l=g_v3l; v3h=g_v3h; fl=0;";
    }

    static void EmitOneFunction(StringBuilder sb, Tr tr, int idx)
    {
        string clean = tr.fn.Name.Replace("*/", "");
        sb.AppendLine("/* " + clean + " @0x" + tr.addr.ToString("x") + " size=" + tr.fn.Size + " */");
        sb.AppendLine("static uint64_t f" + idx + "(uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7, uint64_t a8) {");
        sb.AppendLine("  uint64_t x0=a0, x1=a1, x2=a2, x3=a3, x4=a4, x5=a5, x6=a6, x7=a7, x8=a8; uint64_t x9=0,x10=0,x11=0,x12=0,x13=0,x14=0,x15=0,x16=0,x17=0,x18=0,x19=0,x20=0,x21=0,x22=0,x23=0,x24=0,x25=0,x26=0,x27=0,x28=0,x29=0,x30=0; uint64_t t=0,t2=0; uint32_t fl=0;" + VDecl());
        bool hasBr = false;
        foreach (Ins q in tr.ins) if (q.op == "br") { hasBr = true; break; }
        if (hasBr)
        {
            int words = (int)((tr.fn.Size + 3) / 4);
            Dictionary<int, int> rawToLabel = new Dictionary<int, int>();
            for (int i = 0; i < tr.ins.Count; i++) rawToLabel[(int)((tr.ins[i].addr - tr.fn.Addr) / 4)] = i;
            StringBuilder lb = new StringBuilder();
            for (int r = 0; r < words; r++)
            {
                if (r > 0) lb.Append(",");
                int li;
                lb.Append(rawToLabel.TryGetValue(r, out li) ? "&&L" + li : "&&L__brfallback");
            }
            sb.AppendLine("  void *arm_lbls[" + words + "] = {" + lb.ToString() + "};");
        }
        EmitBody(sb, tr);
        if (hasBr)
        {
            sb.AppendLine("L__brfallback: ;");
            sb.AppendLine("  return " + CallArm("t") + ";");
        }
        sb.AppendLine("}");
    }

    static void EmitBody(StringBuilder sb, Tr tr)
    {
        List<Ins> ins = tr.ins;
        for (int idx = 0; idx < ins.Count; idx++)
        {
            Ins q = ins[idx];
            sb.AppendLine("L" + idx + ": ;");
            switch (q.op)
            {
                case "skip": break;
                case "movz": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Hex(MaskV(q.imm, q.w)) + ";"); break;
                case "movn": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Hex((~q.imm) & Ones((uint)q.w)) + ";"); break;
                case "movk": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast("(x" + q.rd + " & ~" + Hex(0xFFFFUL << q.sh) + ") | " + Hex(q.imm), q.w) + ";"); break;
                case "andimm": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast(Reg(q.rn) + " & " + Hex(q.imm), q.w) + ";"); break;
                case "orrimm": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast(Reg(q.rn) + " | " + Hex(q.imm), q.w) + ";"); break;
                case "eorimm": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast(Reg(q.rn) + " ^ " + Hex(q.imm), q.w) + ";"); break;
                case "andsimm": sb.AppendLine("  t = " + Cast(Reg(q.rn) + " & " + Hex(q.imm), q.w) + ";"); if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;"); sb.AppendLine("  fl = fl_log(t," + q.w + ");"); break;
                case "addimm": sb.AppendLine(SetSpLine(q.rd, Cast(RegSp(q.rn) + " + " + Hex(q.imm), q.w))); break;
                case "subimm": sb.AppendLine(SetSpLine(q.rd, Cast(RegSp(q.rn) + " - " + Hex(q.imm), q.w))); break;
                case "addsimm": sb.AppendLine("  t = " + Cast(RegSp(q.rn) + " + " + Hex(q.imm), q.w) + ";"); if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;"); sb.AppendLine("  fl = fl_add(" + RegSp(q.rn) + "," + Hex(q.imm) + ",t," + q.w + ");"); break;
                case "subsimm": sb.AppendLine("  t = " + Cast(RegSp(q.rn) + " - " + Hex(q.imm), q.w) + ";"); if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;"); sb.AppendLine("  fl = fl_sub(" + RegSp(q.rn) + "," + Hex(q.imm) + ",t," + q.w + ");"); break;
                case "addreg": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast(Reg(q.rn) + " + sh(" + Reg(q.rm) + "," + q.w + "," + q.ty + "," + q.amt + ")", q.w) + ";"); break;
                case "subreg": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast(Reg(q.rn) + " - sh(" + Reg(q.rm) + "," + q.w + "," + q.ty + "," + q.amt + ")", q.w) + ";"); break;
                case "addsreg": sb.AppendLine("  t2 = sh(" + Reg(q.rm) + "," + q.w + "," + q.ty + "," + q.amt + "); t = " + Cast(Reg(q.rn) + " + t2", q.w) + ";"); if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;"); sb.AppendLine("  fl = fl_add(" + Reg(q.rn) + ",t2,t," + q.w + ");"); break;
                case "subsreg": sb.AppendLine("  t2 = sh(" + Reg(q.rm) + "," + q.w + "," + q.ty + "," + q.amt + "); t = " + Cast(Reg(q.rn) + " - t2", q.w) + ";"); if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;"); sb.AppendLine("  fl = fl_sub(" + Reg(q.rn) + ",t2,t," + q.w + ");"); break;
                case "logreg":
                    {
                        sb.AppendLine("  t2 = sh(" + Reg(q.rm) + "," + q.w + "," + q.ty + "," + q.amt + ");");
                        if (q.invert) sb.AppendLine("  t2 = ~t2;");
                        string o = q.opc == 1 ? " | " : q.opc == 2 ? " ^ " : " & ";
                        sb.AppendLine("  t = " + Cast(Reg(q.rn) + o + "t2", q.w) + ";");
                        if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;");
                        if (q.opc == 3) sb.AppendLine("  fl = fl_log(t," + q.w + ");");
                        break;
                    }
                case "adcsub":
                    {
                        string bv = q.sub ? "~" + Reg(q.rm) : Reg(q.rm);
                        sb.AppendLine("  t2 = " + Cast(bv, q.w) + "; t = " + Cast(Reg(q.rn) + " + t2 + ((fl>>1)&1u)", q.w) + ";");
                        if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;");
                        if (q.setFlags) sb.AppendLine("  fl = fl_adc(" + Reg(q.rn) + ",t2,(fl>>1)&1u,t," + q.w + ");");
                        break;
                    }
                case "shiftimm": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast("sh(" + Reg(q.rn) + "," + q.w + "," + q.ty + "," + q.amt + ")", q.w) + ";"); break;
                case "ubfm": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast("ubfm(" + Reg(q.rn) + "," + q.w + "," + q.amt + "," + q.bit + ")", q.w) + ";"); break;
                case "sbfm": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast("sbfm(" + Reg(q.rn) + "," + q.w + "," + q.amt + "," + q.bit + ")", q.w) + ";"); break;
                case "bfm": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast("bfm(" + Reg(q.rd) + "," + Reg(q.rn) + "," + q.w + "," + q.amt + "," + q.bit + ")", q.w) + ";"); break;
                case "extr": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast("extr(" + Reg(q.rn) + "," + Reg(q.rm) + "," + q.w + "," + q.amt + ")", q.w) + ";"); break;
                case "adr": case "adrp": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Hex(q.imm) + ";"); break;
                case "mrs": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Hex(q.imm) + ";"); break;
                case "mrs_tp": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = g_tp;"); break;
                case "addext":
                    {
                        sb.AppendLine("  t2 = ext(" + Reg(q.rm) + "," + q.ty + ") << " + q.amt + ";");
                        sb.AppendLine("  t = " + Cast(RegSp(q.rn) + (q.sub ? " - " : " + ") + "t2", q.w) + ";");
                        if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = t;");
                        else if (!q.setFlags) sb.AppendLine("  g_sp = " + Cast("t", q.w) + ";");
                        if (q.setFlags) sb.AppendLine("  fl = " + (q.sub ? "fl_sub(" : "fl_add(") + RegSp(q.rn) + ",t2,t," + q.w + ");");
                        break;
                    }
                case "madd": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast(Reg(q.rt2) + (q.sub ? " - " : " + ") + Reg(q.rn) + " * " + Reg(q.rm), q.w) + ";"); break;
                case "udiv": case "sdiv": if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + q.op + "(" + Reg(q.rn) + "," + Reg(q.rm) + "," + q.w + ");"); break;
                case "lslv": case "lsrv": case "asrv": case "rorv":
                    {
                        int k = q.op == "lslv" ? 0 : q.op == "lsrv" ? 1 : q.op == "asrv" ? 2 : 3;
                        if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Cast("sh(" + Reg(q.rn) + "," + q.w + "," + k + ",(int)(" + Reg(q.rm) + " & " + (q.w - 1) + "))", q.w) + ";");
                        break;
                    }
                case "loadreg":
                    {
                        int lg = q.bytes == 1 ? 0 : q.bytes == 2 ? 1 : q.bytes == 4 ? 2 : 3;
                        string call = "ld(" + Reg(q.rn) + " + (ext(" + Reg(q.rm) + "," + q.ty + ") << " + (q.amt != 0 ? lg : 0) + ")," + q.bytes + "," + (q.sign ? "1" : "0") + "," + (q.dest64 ? "1" : "0") + ")";
                        if (q.rd == 31) sb.AppendLine("  (void)" + call + ";"); else sb.AppendLine("  x" + q.rd + " = " + call + ";");
                        break;
                    }
                case "storereg":
                    {
                        int lg = q.bytes == 1 ? 0 : q.bytes == 2 ? 1 : q.bytes == 4 ? 2 : 3;
                        sb.AppendLine("  st(" + Reg(q.rn) + " + (ext(" + Reg(q.rm) + "," + q.ty + ") << " + (q.amt != 0 ? lg : 0) + "), " + Reg(q.rd) + "," + q.bytes + ");");
                        break;
                    }
                case "ldlit":
                    {
                        string call = "ld(" + Hex(q.imm) + "," + q.bytes + "," + (q.sign ? "1" : "0") + ",1)";
                        if (q.rd == 31) sb.AppendLine("  (void)" + call + ";"); else sb.AppendLine("  x" + q.rd + " = " + call + ";");
                        break;
                    }
                case "vldlit":
                    if (q.bytes == 16) sb.AppendLine("  v" + q.rd + "l = ld(" + Hex(q.imm) + ",8,0,1); v" + q.rd + "h = ld(" + Hex(q.imm + 8) + ",8,0,1);");
                    else sb.AppendLine("  v" + q.rd + "l = ld(" + Hex(q.imm) + "," + q.bytes + ",0," + (q.bytes == 8 ? "1" : "0") + "); v" + q.rd + "h = 0;");
                    break;
                case "ldimm":
                    {
                        if (q.opc == 1)
                        {
                            sb.AppendLine("  t2 = " + RegSp(q.rn) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t2 + " + Hex(q.imm)));
                        }
                        else
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + "; t2 = t;");
                            if (q.opc == 3) sb.AppendLine(SetSpLine(q.rn, "t"));
                        }
                        string call = "ld(t2," + q.bytes + "," + (q.sign ? "1" : "0") + "," + (q.dest64 ? "1" : "0") + ")";
                        if (q.rd == 31) sb.AppendLine("  (void)" + call + ";"); else sb.AppendLine("  x" + q.rd + " = " + call + ";");
                        break;
                    }
                case "stimm":
                    {
                        if (q.opc == 1)
                        {
                            sb.AppendLine("  t2 = " + RegSp(q.rn) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t2 + " + Hex(q.imm)));
                        }
                        else
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + "; t2 = t;");
                            if (q.opc == 3) sb.AppendLine(SetSpLine(q.rn, "t"));
                        }
                        sb.AppendLine("  st(t2," + Reg(q.rd) + "," + q.bytes + ");");
                        break;
                    }
                case "rbit": case "rev16": case "rev32": case "rev": case "clz": case "cls":
                    {
                        if (q.rd == 31) break;
                        string e;
                        if (q.op == "rbit") e = "rbitv(" + Reg(q.rn) + "," + q.w + ")";
                        else if (q.op == "rev16") e = "rev16v(" + Reg(q.rn) + "," + q.w + ")";
                        else if (q.op == "rev32") e = "rev32v(" + Reg(q.rn) + ")";
                        else if (q.op == "rev") e = "revb(" + Reg(q.rn) + "," + (q.w / 8) + ")";
                        else if (q.op == "clz") e = "clzv(" + Cast(Reg(q.rn), q.w) + "," + q.w + ")";
                        else e = "clsv(" + Cast(Reg(q.rn), q.w) + "," + q.w + ")";
                        sb.AppendLine("  x" + q.rd + " = " + Cast(e, q.w) + ";");
                        break;
                    }
                case "csel":
                    {
                        if (q.rd == 31) break;
                        string e = q.ty == 0 ? Reg(q.rm) : q.ty == 1 ? "(" + Reg(q.rm) + " + 1ull)" : q.ty == 2 ? "(~" + Reg(q.rm) + ")" : "(0ull - " + Reg(q.rm) + ")";
                        sb.AppendLine("  x" + q.rd + " = " + Cast("cond(" + q.cc + ",fl) ? " + Reg(q.rn) + " : " + e, q.w) + ";");
                        break;
                    }
                case "load":
                    {
                        string call = "ld(" + RegSp(q.rn) + " + " + Hex(q.imm) + "," + q.bytes + "," + (q.sign ? "1" : "0") + "," + (q.dest64 ? "1" : "0") + ")";
                        if (q.rd == 31) sb.AppendLine("  (void)" + call + ";"); else sb.AppendLine("  x" + q.rd + " = " + call + ";");
                        break;
                    }
                case "store": sb.AppendLine("  st(" + RegSp(q.rn) + " + " + Hex(q.imm) + "," + Reg(q.rd) + "," + q.bytes + ");"); break;
                case "ldp":
                    {
                        if (q.opc == 0) sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                        else if (q.opc == 1)
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t"));
                        }
                        else
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t + " + Hex(q.imm)));
                        }
                        string c1 = "ld(t," + q.bytes + ",0," + (q.bytes == 8 ? 1 : 0) + ")", c2 = "ld(t + " + q.bytes + "ull," + q.bytes + ",0," + (q.bytes == 8 ? 1 : 0) + ")";
                        if (q.rd == 31) sb.AppendLine("  (void)" + c1 + ";"); else sb.AppendLine("  x" + q.rd + " = " + c1 + ";");
                        if (q.rt2 == 31) sb.AppendLine("  (void)" + c2 + ";"); else sb.AppendLine("  x" + q.rt2 + " = " + c2 + ";");
                        break;
                    }
                case "stp":
                    {
                        if (q.opc == 0) sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                        else if (q.opc == 1)
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t"));
                        }
                        else
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t + " + Hex(q.imm)));
                        }
                        sb.AppendLine("  st(t," + Reg(q.rd) + "," + q.bytes + "); st(t + " + q.bytes + "ull," + Reg(q.rt2) + "," + q.bytes + ");");
                        break;
                    }
                case "ldpsw":
                    {
                        if (q.opc == 0) sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                        else if (q.opc == 1)
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t"));
                        }
                        else
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t + " + Hex(q.imm)));
                        }
                        if (q.rd == 31) sb.AppendLine("  (void)ld(t,4,1,1);"); else sb.AppendLine("  x" + q.rd + " = ld(t,4,1,1);");
                        if (q.rt2 == 31) sb.AppendLine("  (void)ld(t + 4ull,4,1,1);"); else sb.AppendLine("  x" + q.rt2 + " = ld(t + 4ull,4,1,1);");
                        break;
                    }
                case "b":
                    if (q.tail) sb.AppendLine("  return " + CallArm(Hex(q.imm)) + ";");
                    else sb.AppendLine("  goto L" + q.target + ";");
                    break;
                case "bl":
                    if (q.tail) sb.AppendLine("  return " + CallArm(Hex(q.imm)) + ";");
                    else sb.AppendLine("  t = " + CallArm(Hex(q.imm)) + "; x0 = t;" + ClobberLine());
                    break;
                case "blr": sb.AppendLine("  t = " + CallArm(Reg(q.rn)) + "; x0 = t;" + ClobberLine()); break;
                case "br":
                    {
                        ulong fa = tr.fn.Addr, fe = tr.fn.Addr + tr.fn.Size;
                        sb.AppendLine("  t = " + Reg(q.rn) + ";");
                        sb.AppendLine("  if (t >= " + Hex(fa) + " && t < " + Hex(fe) + " && ((t - " + Hex(fa) + ") & 3ull) == 0) goto *arm_lbls[(t - " + Hex(fa) + ") >> 2];");
                        sb.AppendLine("  return " + CallArm("t") + ";");
                        break;
                    }
                case "bcond":
                    if (q.tail) sb.AppendLine("  if (cond(" + q.cc + ",fl)) return " + CallArm(Hex(q.imm)) + ";");
                    else sb.AppendLine("  if (cond(" + q.cc + ",fl)) goto L" + q.target + ";");
                    break;
                case "cbz": case "cbnz":
                    {
                        string z = q.w == 32 ? "((uint32_t)" + Reg(q.rd) + " == 0)" : "(" + Reg(q.rd) + " == 0)";
                        string c = q.op == "cbz" ? z : "!" + z;
                        if (q.tail) sb.AppendLine("  if (" + c + ") return " + CallArm(Hex(q.imm)) + ";");
                        else sb.AppendLine("  if (" + c + ") goto L" + q.target + ";");
                        break;
                    }
                case "tbz": case "tbnz":
                    {
                        string z = "((" + Reg(q.rd) + " >> " + q.bit + ") & 1) == " + (q.op == "tbz" ? "0" : "1");
                        if (q.tail) sb.AppendLine("  if (" + z + ") return " + CallArm(Hex(q.imm)) + ";");
                        else sb.AppendLine("  if (" + z + ") goto L" + q.target + ";");
                        break;
                    }
                case "vmovi0": sb.AppendLine("  v" + q.rd + "l = 0; v" + q.rd + "h = 0;"); break;
                case "vld": case "vst":
                    {
                        if (q.opc == 1)
                        {
                            sb.AppendLine("  t2 = " + RegSp(q.rn) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t2 + " + Hex(q.imm)));
                        }
                        else if (q.opc == 3)
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + "; t2 = t;");
                            sb.AppendLine(SetSpLine(q.rn, "t"));
                        }
                        else sb.AppendLine("  t2 = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                        if (q.op == "vld")
                        {
                            if (q.bytes == 16) sb.AppendLine("  v" + q.rd + "l = ld(t2,8,0,1); v" + q.rd + "h = ld(t2 + 8ull,8,0,1);");
                            else sb.AppendLine("  v" + q.rd + "l = ld(t2," + q.bytes + ",0," + (q.bytes == 8 ? 1 : 0) + "); v" + q.rd + "h = 0;");
                        }
                        else
                        {
                            if (q.bytes == 16) sb.AppendLine("  st(t2,v" + q.rd + "l,8); st(t2 + 8ull,v" + q.rd + "h,8);");
                            else sb.AppendLine("  st(t2,v" + q.rd + "l," + q.bytes + ");");
                        }
                        break;
                    }
                case "vldp": case "vstp":
                    {
                        if (q.opc == 0) sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                        else if (q.opc == 1)
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + " + " + Hex(q.imm) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t"));
                        }
                        else
                        {
                            sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                            sb.AppendLine(SetSpLine(q.rn, "t + " + Hex(q.imm)));
                        }
                        int[] rr = new int[] { q.rd, q.rt2 };
                        for (int k = 0; k < 2; k++)
                        {
                            string off = k == 0 ? "t" : "t + " + q.bytes + "ull";
                            if (q.op == "vldp")
                            {
                                if (q.bytes == 16) sb.AppendLine("  v" + rr[k] + "l = ld(" + off + ",8,0,1); v" + rr[k] + "h = ld(" + off + " + 8ull,8,0,1);");
                                else sb.AppendLine("  v" + rr[k] + "l = ld(" + off + "," + q.bytes + ",0," + (q.bytes == 8 ? 1 : 0) + "); v" + rr[k] + "h = 0;");
                            }
                            else
                            {
                                if (q.bytes == 16) sb.AppendLine("  st(" + off + ",v" + rr[k] + "l,8); st(" + off + " + 8ull,v" + rr[k] + "h,8);");
                                else sb.AppendLine("  st(" + off + ",v" + rr[k] + "l," + q.bytes + ");");
                            }
                        }
                        break;
                    }
                case "maddl":
                    if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + Reg(q.rt2) + (q.sub ? " - " : " + ") + (q.ty == 1 ? "smull32" : "umull32") + "(" + Reg(q.rn) + "," + Reg(q.rm) + ");");
                    break;
                case "vmovi":
                    {
                        int bs = q.w / 8;
                        sb.AppendLine("  t = vrep(" + Hex(q.imm) + "," + bs + ");");
                        if (q.opc == 0) sb.AppendLine("  v" + q.rd + "l = t; v" + q.rd + "h = " + (q.bytes != 0 ? "t" : "0") + ";");
                        else if (q.opc == 2) sb.AppendLine("  v" + q.rd + "l |= t; v" + q.rd + "h = " + (q.bytes != 0 ? "(v" + q.rd + "h | t)" : "0") + ";");
                        else sb.AppendLine("  v" + q.rd + "l &= ~t; v" + q.rd + "h = " + (q.bytes != 0 ? "(v" + q.rd + "h & ~t)" : "0") + ";");
                        break;
                    }
                case "vlogic":
                    sb.AppendLine("  vlogic(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h,v" + q.rd + "l,v" + q.rd + "h," + q.opc + "," + q.bytes + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vdup":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  t = vrep(" + Reg(q.rn) + "," + eb + ");");
                        sb.AppendLine("  v" + q.rd + "l = t; v" + q.rd + "h = " + (q.bytes != 0 ? "t" : "0") + ";");
                        break;
                    }
                case "vdupe":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  t = vget(v" + q.rn + "l,v" + q.rn + "h," + (q.amt * eb) + "," + eb + ");");
                        sb.AppendLine("  t = vrep(t," + eb + ");");
                        sb.AppendLine("  v" + q.rd + "l = t; v" + q.rd + "h = " + (q.bytes != 0 ? "t" : "0") + ";");
                        break;
                    }
                case "vinse":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  t = vget(v" + q.rn + "l,v" + q.rn + "h," + ((int)q.off * eb) + "," + eb + ");");
                        sb.AppendLine("  vset(&v" + q.rd + "l,&v" + q.rd + "h," + (q.amt * eb) + "," + eb + ",t);");
                        break;
                    }
                case "vins":
                    sb.AppendLine("  vset(&v" + q.rd + "l,&v" + q.rd + "h," + (q.amt << q.ty) + "," + (1 << q.ty) + "," + Reg(q.rn) + ");");
                    break;
                case "umov":
                    if (q.rd != 31)
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  x" + q.rd + " = " + Cast("vget(v" + q.rn + "l,v" + q.rn + "h," + (q.amt * eb) + "," + eb + ")", q.w) + ";");
                    }
                    break;
                case "smov":
                    if (q.rd != 31)
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  x" + q.rd + " = " + Cast("smovv(v" + q.rn + "l,v" + q.rn + "h," + (q.amt * eb) + "," + eb + ")", q.w) + ";");
                    }
                    break;
                case "ccmp":
                    {
                        string ar = q.w == 32 ? Cast(Reg(q.rn), 32) : Reg(q.rn);
                        string br = q.bit != 0 ? Hex(q.imm) : (q.w == 32 ? Cast(Reg(q.rm), 32) : Reg(q.rm));
                        string op = q.invert ? "fl_add(t,t2," + Cast("t + t2", q.w) : "fl_sub(t,t2," + Cast("t - t2", q.w);
                        sb.AppendLine("  if(cond(" + q.cc + ",fl)){ t = " + ar + "; t2 = " + br + "; fl = " + op + "," + q.w + "); } else fl = " + q.opc + "u;");
                        break;
                    }
                case "mulh":
                    if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = mulhi(" + Reg(q.rn) + "," + Reg(q.rm) + "," + (q.sign ? "1" : "0") + ");");
                    break;
                case "ldar": case "ldxr":
                    {
                        string call = "ld(" + Reg(q.rn) + "," + q.bytes + ",0," + (q.dest64 ? "1" : "0") + ")";
                        if (q.rd == 31) sb.AppendLine("  (void)" + call + ";"); else sb.AppendLine("  x" + q.rd + " = " + call + ";");
                        break;
                    }
                case "stlr":
                    sb.AppendLine("  st(" + Reg(q.rn) + "," + Reg(q.rd) + "," + q.bytes + ");");
                    break;
                case "stxr":
                    sb.AppendLine("  st(" + Reg(q.rn) + "," + Reg(q.rd) + "," + q.bytes + ");");
                    if (q.rt2 != 31) sb.AppendLine("  x" + q.rt2 + " = 0;");
                    break;
                case "vldm":
                    {
                        int regs = q.bytes, regb = 8 << q.amt, eb = 1 << q.ty, lanes = regb / eb, mult = q.opc;
                        sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                        if (mult == 0)
                        {
                            for (int k = 0; k < regs; k++)
                            {
                                int r = (q.rd + k) & 31; string off = k == 0 ? "t" : "t + " + (k * regb) + "ull";
                                if (regb == 16) sb.AppendLine("  v" + r + "l = ld(" + off + ",8,0,1); v" + r + "h = ld(" + off + " + 8ull,8,0,1);");
                                else sb.AppendLine("  v" + r + "l = ld(" + off + ",8,0,1); v" + r + "h = 0;");
                            }
                        }
                        else
                        {
                            for (int k = 0; k < mult; k++)
                            {
                                int r = (q.rd + k) & 31;
                                sb.AppendLine("  v" + r + "l = 0; v" + r + "h = 0;");
                                sb.AppendLine("  for(int vi=0;vi<" + lanes + ";vi++){ t2 = ld(t + (uint64_t)((vi*" + mult + "+" + k + ")*" + eb + ")," + eb + ",0," + (eb == 8 ? "1" : "0") + "); vset(&v" + r + "l,&v" + r + "h,vi*" + eb + "," + eb + ",t2); }");
                            }
                        }
                        if (q.bit != 0)
                            sb.AppendLine(SetSpLine(q.rn, "t + " + (q.rm == 31 ? Hex((ulong)(regs * regb)) : Reg(q.rm))));
                        break;
                    }
                case "vstm":
                    {
                        int regs = q.bytes, regb = 8 << q.amt, eb = 1 << q.ty, lanes = regb / eb, mult = q.opc;
                        sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                        if (mult == 0)
                        {
                            for (int k = 0; k < regs; k++)
                            {
                                int r = (q.rd + k) & 31; string off = k == 0 ? "t" : "t + " + (k * regb) + "ull";
                                if (regb == 16) sb.AppendLine("  st(" + off + ",v" + r + "l,8); st(" + off + " + 8ull,v" + r + "h,8);");
                                else sb.AppendLine("  st(" + off + ",v" + r + "l,8);");
                            }
                        }
                        else
                        {
                            StringBuilder body = new StringBuilder();
                            for (int k = 0; k < mult; k++)
                            {
                                int r = (q.rd + k) & 31;
                                body.Append(" st(t + (uint64_t)((vi*" + mult + "+" + k + ")*" + eb + "), vget(v" + r + "l,v" + r + "h,vi*" + eb + "," + eb + "), " + eb + ");");
                            }
                            sb.AppendLine("  for(int vi=0;vi<" + lanes + ";vi++){" + body.ToString() + " }");
                        }
                        if (q.bit != 0)
                            sb.AppendLine(SetSpLine(q.rn, "t + " + (q.rm == 31 ? Hex((ulong)(regs * regb)) : Reg(q.rm))));
                        break;
                    }
                case "vld1r":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                        sb.AppendLine("  t2 = ld(t," + eb + ",0," + (eb == 8 ? "1" : "0") + ");");
                        sb.AppendLine("  t2 = vrep(t2," + eb + ");");
                        sb.AppendLine("  v" + q.rd + "l = t2; v" + q.rd + "h = " + (q.amt != 0 ? "t2" : "0") + ";");
                        if (q.bit != 0) sb.AppendLine(SetSpLine(q.rn, "t + " + (q.rm == 31 ? Hex((ulong)eb) : Reg(q.rm))));
                        break;
                    }
                case "vld1e":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                        sb.AppendLine("  t2 = ld(t," + eb + ",0," + (eb == 8 ? "1" : "0") + ");");
                        sb.AppendLine("  vset(&v" + q.rd + "l,&v" + q.rd + "h," + (q.amt * eb) + "," + eb + ",t2);");
                        if (q.bit != 0) sb.AppendLine(SetSpLine(q.rn, "t + " + (q.rm == 31 ? Hex((ulong)eb) : Reg(q.rm))));
                        break;
                    }
                case "vst1e":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  t = " + RegSp(q.rn) + ";");
                        sb.AppendLine("  t2 = vget(v" + q.rd + "l,v" + q.rd + "h," + (q.amt * eb) + "," + eb + ");");
                        sb.AppendLine("  st(t,t2," + eb + ");");
                        if (q.bit != 0) sb.AppendLine(SetSpLine(q.rn, "t + " + (q.rm == 31 ? Hex((ulong)eb) : Reg(q.rm))));
                        break;
                    }
                case "fmov_gf":
                    sb.AppendLine("  v" + q.rd + "l = " + (q.w == 32 ? Cast(Reg(q.rn), 32) : Reg(q.rn)) + "; v" + q.rd + "h = 0;");
                    break;
                case "fmov_fg":
                    if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = " + (q.w == 32 ? "(uint64_t)(uint32_t)(v" + q.rn + "l)" : "v" + q.rn + "l") + ";");
                    break;
                case "fmov_ff":
                    sb.AppendLine("  v" + q.rd + "l = " + (q.ty == 0 ? "v" + q.rn + "l" : "((uint64_t)(uint32_t)v" + q.rn + "l)") + "; v" + q.rd + "h = 0;");
                    break;
                case "fmov_imm":
                    sb.AppendLine("  v" + q.rd + "l = " + Hex(q.imm) + "; v" + q.rd + "h = 0;");
                    break;
                case "scvtf": case "ucvtf":
                    {
                        bool sg = q.op == "scvtf"; string x = Reg(q.rn);
                        string src = q.w == 32 ? (sg ? "(int32_t)(uint32_t)(" + x + ")" : "(uint32_t)(" + x + ")") : (sg ? "(int64_t)(" + x + ")" : "(uint64_t)(" + x + ")");
                        if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = d2u((double)(" + src + ")); v" + q.rd + "h = 0;");
                        else sb.AppendLine("  v" + q.rd + "l = (uint64_t)f2u((float)(" + src + ")); v" + q.rd + "h = 0;");
                        break;
                    }
                case "fcvt":
                    if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = nd((double)u2f(v" + q.rn + "l)); v" + q.rd + "h = 0;");
                    else sb.AppendLine("  v" + q.rd + "l = nf((float)u2d(v" + q.rn + "l)); v" + q.rd + "h = 0;");
                    break;
                case "fabs":
                    if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = v" + q.rn + "l & 0x7FFFFFFFFFFFFFFFull; v" + q.rd + "h = 0;");
                    else sb.AppendLine("  v" + q.rd + "l = v" + q.rn + "l & 0x7FFFFFFFull; v" + q.rd + "h = 0;");
                    break;
                case "fneg":
                    if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = v" + q.rn + "l ^ 0x8000000000000000ull; v" + q.rd + "h = 0;");
                    else sb.AppendLine("  v" + q.rd + "l = (v" + q.rn + "l ^ 0x80000000ull) & 0xFFFFFFFFull; v" + q.rd + "h = 0;");
                    break;
                case "fsqrt":
                    if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = nd(sqrt(u2d(v" + q.rn + "l))); v" + q.rd + "h = 0;");
                    else sb.AppendLine("  v" + q.rd + "l = nf((float)sqrt((double)u2f(v" + q.rn + "l))); v" + q.rd + "h = 0;");
                    break;
                case "frint":
                    if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = nd(rndm(u2d(v" + q.rn + "l)," + q.opc + ")); v" + q.rd + "h = 0;");
                    else sb.AppendLine("  v" + q.rd + "l = nf((float)rndm((double)u2f(v" + q.rn + "l)," + q.opc + ")); v" + q.rd + "h = 0;");
                    break;
                case "f2i":
                    if (q.rd != 31)
                    {
                        string src = q.ty == 0 ? "u2d(v" + q.rn + "l)" : "(double)u2f(v" + q.rn + "l)";
                        sb.AppendLine("  x" + q.rd + " = f2i(" + src + "," + q.opc + "," + (q.invert ? "1" : "0") + "," + q.w + ");");
                    }
                    break;
                case "fadd": case "fsub": case "fmul": case "fdiv": case "fmax": case "fmin":
                    {
                        string a = q.ty == 0 ? "u2d(v" + q.rn + "l)" : "u2f(v" + q.rn + "l)";
                        string b = q.ty == 0 ? "u2d(v" + q.rm + "l)" : "u2f(v" + q.rm + "l)";
                        string e;
                        if (q.ty == 0)
                        {
                            if (q.op == "fadd") e = "nd(" + a + " + " + b + ")";
                            else if (q.op == "fsub") e = "nd(" + a + " - " + b + ")";
                            else if (q.op == "fmul") e = "nd(" + a + " * " + b + ")";
                            else if (q.op == "fdiv") e = "nd(" + a + " / " + b + ")";
                            else if (q.op == "fmax") e = "nd(fmaxd(" + a + "," + b + "))";
                            else e = "nd(fmind(" + a + "," + b + "))";
                        }
                        else
                        {
                            if (q.op == "fadd") e = "nf(" + a + " + " + b + ")";
                            else if (q.op == "fsub") e = "nf(" + a + " - " + b + ")";
                            else if (q.op == "fmul") e = "nf(" + a + " * " + b + ")";
                            else if (q.op == "fdiv") e = "nf(" + a + " / " + b + ")";
                            else if (q.op == "fmax") e = "nf((float)fmaxd((double)" + a + ",(double)" + b + "))";
                            else e = "nf((float)fmind((double)" + a + ",(double)" + b + "))";
                        }
                        sb.AppendLine("  v" + q.rd + "l = " + e + "; v" + q.rd + "h = 0;");
                        break;
                    }
                case "fma":
                    {
                        string a = q.ty == 0 ? "u2d(v" + q.rn + "l)" : "u2f(v" + q.rn + "l)";
                        string b = q.ty == 0 ? "u2d(v" + q.rm + "l)" : "u2f(v" + q.rm + "l)";
                        string c = q.ty == 0 ? "u2d(v" + q.rt2 + "l)" : "u2f(v" + q.rt2 + "l)";
                        string core = q.sub ? c + " - " + a + " * " + b : c + " + " + a + " * " + b;
                        if (q.invert) core = "-(" + core + ")";
                        if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = nd(" + core + "); v" + q.rd + "h = 0;");
                        else sb.AppendLine("  v" + q.rd + "l = nf(" + core + "); v" + q.rd + "h = 0;");
                        break;
                    }
                case "fcmp":
                    {
                        string a = q.ty == 0 ? "u2d(v" + q.rn + "l)" : "(double)u2f(v" + q.rn + "l)";
                        string b = q.bit != 0 ? "0.0" : (q.ty == 0 ? "u2d(v" + q.rm + "l)" : "(double)u2f(v" + q.rm + "l)");
                        sb.AppendLine("  fl = fcmpf(" + a + "," + b + ");");
                        break;
                    }
                case "fcsel":
                    if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = cond(" + q.cc + ",fl) ? v" + q.rn + "l : v" + q.rm + "l; v" + q.rd + "h = 0;");
                    else sb.AppendLine("  v" + q.rd + "l = (cond(" + q.cc + ",fl) ? v" + q.rn + "l : v" + q.rm + "l) & 0xFFFFFFFFull; v" + q.rd + "h = 0;");
                    break;
                case "fccmp":
                    {
                        string a = q.ty == 0 ? "u2d(v" + q.rn + "l)" : "(double)u2f(v" + q.rn + "l)";
                        string b = q.ty == 0 ? "u2d(v" + q.rm + "l)" : "(double)u2f(v" + q.rm + "l)";
                        sb.AppendLine("  if(cond(" + q.cc + ",fl)) fl = fcmpf(" + a + "," + b + "); else fl = " + q.opc + "u;");
                        break;
                    }
                case "vaddsub": case "vmul": case "vcmeq": case "vcmtst":
                    {
                        int eb = 1 << q.sh, lanes = (q.bytes != 0 ? 16 : 8) >> q.sh;
                        int op = q.op == "vaddsub" ? (q.sub ? 1 : 0) : q.op == "vmul" ? 2 : q.op == "vcmeq" ? 3 : 4;
                        sb.AppendLine("  vbin(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + op + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfaddsub": case "vfmul": case "vfdiv": case "vfmaxmin": case "vfmaxminnm":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb, op;
                        if (q.op == "vfaddsub") op = q.bit != 0 ? 6 : 5;
                        else if (q.op == "vfmul") op = 7;
                        else if (q.op == "vfdiv") op = 8;
                        else if (q.op == "vfmaxmin") op = q.bit != 0 ? 10 : 9;
                        else op = q.bit != 0 ? 12 : 11;
                        sb.AppendLine("  vbin(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + op + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfma":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfmal(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h,v" + q.rd + "l,v" + q.rd + "h," + eb + "," + lanes + "," + (q.bit != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vdups":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  v" + q.rd + "l = vget(v" + q.rn + "l,v" + q.rn + "h," + (q.amt * eb) + "," + eb + "); v" + q.rd + "h = 0;");
                        break;
                    }
                case "vfabc":
                    {
                        if (q.ty == 0)
                        {
                            string ml = q.bit != 0 ? "0x8000000080000000ull" : "0x7FFFFFFF7FFFFFFFull";
                            sb.AppendLine("  v" + q.rd + "l = v" + q.rn + "l " + (q.bit != 0 ? "^" : "&") + " " + ml + "; v" + q.rd + "h = " + (q.bytes != 0 ? "(v" + q.rn + "h " + (q.bit != 0 ? "^" : "&") + " " + ml + ")" : "0") + ";");
                        }
                        else
                        {
                            string m = q.bit != 0 ? "0x8000000000000000ull" : "0x7FFFFFFFFFFFFFFFull";
                            sb.AppendLine("  v" + q.rd + "l = v" + q.rn + "l " + (q.bit != 0 ? "^" : "&") + " " + m + "; v" + q.rd + "h = " + (q.bytes != 0 ? "(v" + q.rn + "h " + (q.bit != 0 ? "^" : "&") + " " + m + ")" : "0") + ";");
                        }
                        break;
                    }
                case "vcntnot":
                    if (q.bit != 0) sb.AppendLine("  v" + q.rd + "l = ~v" + q.rn + "l; v" + q.rd + "h = " + (q.bytes != 0 ? "~v" + q.rn + "h" : "0") + ";");
                    else sb.AppendLine("  vcntn(v" + q.rn + "l,v" + q.rn + "h," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vabsneg":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vabsnegv(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vrev":
                    {
                        string hiq = q.bytes != 0 ? "1" : "0";
                        if (q.opc == 0) sb.AppendLine("  v" + q.rd + "l = revb(v" + q.rn + "l,8); v" + q.rd + "h = " + (q.bytes != 0 ? "revb(v" + q.rn + "h,8)" : "0") + ";");
                        else if (q.opc == 1) sb.AppendLine("  v" + q.rd + "l = rev32v(v" + q.rn + "l); v" + q.rd + "h = " + (q.bytes != 0 ? "rev32v(v" + q.rn + "h)" : "0") + ";");
                        else sb.AppendLine("  v" + q.rd + "l = rev16v(v" + q.rn + "l,64); v" + q.rd + "h = " + (q.bytes != 0 ? "rev16v(v" + q.rn + "h,64)" : "0") + ";");
                        break;
                    }
                case "vcmp0":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vcmp0v(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vshift":
                    {
                        int eb = q.ty / 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vshiftv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rd + "l,v" + q.rd + "h," + q.ty + "," + lanes + "," + q.amt + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vextl":
                    sb.AppendLine("  vextlv(v" + q.rn + "l,v" + q.rn + "h," + q.ty + "," + q.amt + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vxtn":
                    sb.AppendLine("  vxtnv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rd + "l,v" + q.rd + "h," + (2 << q.ty) + "," + (q.bit != 0 ? "1" : "0") + ",0,&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vsqxtn":
                    sb.AppendLine("  vxtnv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rd + "l,v" + q.rd + "h," + (2 << q.ty) + "," + (q.bit != 0 ? "1" : "0") + ",1,&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vaddlong":
                    {
                        int srcb = 1 << q.ty, lanes = 64 / (srcb * 8);
                        sb.AppendLine("  vaddlongv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + srcb + "," + lanes + "," + q.opc + "," + (q.bit != 0 ? "1" : "0") + "," + (q.sub ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vperm":
                    {
                        int eb = 1 << q.sh, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vpermv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vext":
                    sb.AppendLine("  vextv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + q.amt + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vtbl":
                    {
                        int n = q.amt; StringBuilder tl = new StringBuilder(), th = new StringBuilder();
                        for (int k = 0; k < n; k++) { int r = (q.rn + k) & 31; if (k > 0) { tl.Append(","); th.Append(","); } tl.Append("&v" + r + "l"); th.Append("&v" + r + "h"); }
                        sb.AppendLine("  { uint64_t *tl[" + n + "]={" + tl.ToString() + "}; uint64_t *th[" + n + "]={" + th.ToString() + "}; vtblv(v" + q.rm + "l,v" + q.rm + "h,tl,th," + n + "," + (q.bit != 0 ? "1" : "0") + ",v" + q.rd + "l,v" + q.rd + "h," + (q.bytes != 0 ? "1" : "0") + ",&t,&t2); v" + q.rd + "l=t; v" + q.rd + "h=t2; }");
                        break;
                    }
                case "vcvtfv":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vcvtfvv(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vcvtf_sv":
                    if (q.ty == 0) sb.AppendLine("  { uint32_t u=(uint32_t)v" + q.rn + "l; v" + q.rd + "l=(uint64_t)f2u(" + (q.bit != 0 ? "(float)u" : "(float)(int32_t)u") + "); v" + q.rd + "h=0; }");
                    else sb.AppendLine("  { uint64_t a=v" + q.rn + "l; v" + q.rd + "l=d2u(" + (q.bit != 0 ? "(double)a" : "(double)(int64_t)a") + "); v" + q.rd + "h=0; }");
                    break;
                case "vfmule":
                    {
                        int eb = q.ty == 0 ? 4 : 8;
                        if (q.sign)
                            sb.AppendLine("  { uint64_t el=vget(v" + q.rm + "l,v" + q.rm + "h," + (q.amt * eb) + "," + eb + "), ol, oh; vfmulev(v" + q.rn + "l,0,el,v" + q.rd + "l,0," + eb + ",1," + q.opc + ",0,&ol,&oh); v" + q.rd + "l=ol; v" + q.rd + "h=0; }");
                        else
                        {
                            int lanes = (q.bytes != 0 ? 16 : 8) / eb;
                            sb.AppendLine("  { uint64_t el=vget(v" + q.rm + "l,v" + q.rm + "h," + (q.amt * eb) + "," + eb + "), ol, oh; vfmulev(v" + q.rn + "l,v" + q.rn + "h,el,v" + q.rd + "l,v" + q.rd + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&ol,&oh); v" + q.rd + "l=ol; v" + q.rd + "h=oh; }");
                        }
                        break;
                    }
                case "vsccmp":
                    {
                        string a = "v" + q.rn + "l", b = "v" + q.rm + "l", cond;
                        if (q.opc == 0) cond = "(int64_t)" + a + " > (int64_t)" + b;
                        else if (q.opc == 1) cond = a + " > " + b;
                        else if (q.opc == 2) cond = "(int64_t)" + a + " >= (int64_t)" + b;
                        else if (q.opc == 3) cond = a + " >= " + b;
                        else if (q.opc == 4) cond = a + " == " + b;
                        else cond = "((" + a + " & " + b + ") != 0)";
                        sb.AppendLine("  v" + q.rd + "l = (" + cond + ") ? ~0ull : 0; v" + q.rd + "h = 0;");
                        break;
                    }
                case "fnmul":
                    {
                        string a = q.ty == 0 ? "u2d(v" + q.rn + "l)" : "u2f(v" + q.rn + "l)";
                        string b = q.ty == 0 ? "u2d(v" + q.rm + "l)" : "u2f(v" + q.rm + "l)";
                        if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = nd(-(" + a + " * " + b + ")); v" + q.rd + "h = 0;");
                        else sb.AppendLine("  v" + q.rd + "l = nf(-(" + a + " * " + b + ")); v" + q.rd + "h = 0;");
                        break;
                    }
                case "fabd":
                    {
                        string a = q.ty == 0 ? "u2d(v" + q.rn + "l)" : "u2f(v" + q.rn + "l)";
                        string b = q.ty == 0 ? "u2d(v" + q.rm + "l)" : "u2f(v" + q.rm + "l)";
                        if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = nd(fabs(" + a + " - " + b + ")); v" + q.rd + "h = 0;");
                        else sb.AppendLine("  v" + q.rd + "l = nf((float)fabs((double)(" + a + " - " + b + "))); v" + q.rd + "h = 0;");
                        break;
                    }
                case "vfcmp":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfcmpv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfcmp0":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfcmp0v(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vaddlv":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vaddlvv(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vpaddlp":
                    {
                        int srcb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / (2 * srcb);
                        sb.AppendLine("  vpaddlpv(v" + q.rn + "l,v" + q.rn + "h," + srcb + "," + lanes + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vaddp":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vpairaddv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + ",0," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfaddpv":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vpairaddv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + ",1," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfaddp_s":
                    if (q.ty == 0) sb.AppendLine("  v" + q.rd + "l = nf(u2f(v" + q.rn + "l) + u2f(vget(v" + q.rn + "l,v" + q.rn + "h,4,4))); v" + q.rd + "h = 0;");
                    else sb.AppendLine("  v" + q.rd + "l = nd(u2d(v" + q.rn + "l) + u2d(vget(v" + q.rn + "l,v" + q.rn + "h,8,8))); v" + q.rd + "h = 0;");
                    break;
                case "vfcvtz":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfcvtzev(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfrint":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfrintv(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vshlv":
                    {
                        int eb = 1 << q.ty, bits = eb * 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vshlvv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + bits + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vmull":
                    {
                        int srcb = 1 << q.ty, lanes = 64 / (srcb * 8);
                        sb.AppendLine("  vmullv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + srcb + "," + lanes + "," + q.opc + "," + (q.bit != 0 ? "1" : "0") + "," + (q.sub ? "1" : "0") + ",v" + q.rd + "l,v" + q.rd + "h,&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vshrn":
                    {
                        int dstb = q.ty, srcb = dstb * 2;
                        sb.AppendLine("  vshrnnv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rd + "l,v" + q.rd + "h," + srcb + "," + q.amt + "," + q.opc + "," + (q.bit != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vmla":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vmlav(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h,v" + q.rd + "l,v" + q.rd + "h," + eb + "," + lanes + "," + (q.sub ? "1" : "0") + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vhadd":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vhaddv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + (q.sub ? "1" : "0") + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vsat":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vsatv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + (q.sub ? "1" : "0") + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vmull0":
                    {
                        int srcb = 1 << q.ty, lanes = 64 / (srcb * 8);
                        sb.AppendLine("  vmull0v(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + srcb + "," + lanes + "," + q.opc + "," + (q.bit != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vabdl":
                    {
                        int srcb = 1 << q.ty, lanes = 64 / (srcb * 8);
                        sb.AppendLine("  vabdlv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + srcb + "," + lanes + "," + q.opc + "," + (q.bit != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vminmax":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vminmaxv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + (q.sub ? "1" : "0") + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vabd":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vabdv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vcmpint":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vcmpintv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.opc + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfcvtn":
                    sb.AppendLine("  vfcvtnv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rd + "l,v" + q.rd + "h," + (q.bytes != 0 ? "1" : "0") + "," + q.bit + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vaddp_d":
                    sb.AppendLine("  v" + q.rd + "l = vget(v" + q.rn + "l,v" + q.rn + "h,0,8) + vget(v" + q.rn + "l,v" + q.rn + "h,8,8); v" + q.rd + "h = 0;");
                    break;
                case "vmule":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  { uint64_t el=vget(v" + q.rm + "l,v" + q.rm + "h," + (q.amt * eb) + "," + eb + "), ol, oh; vmulev(v" + q.rn + "l,v" + q.rn + "h,el,v" + q.rd + "l,v" + q.rd + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&ol,&oh); v" + q.rd + "l=ol; v" + q.rd + "h=oh; }");
                        break;
                    }
                case "vpmull":
                    {
                        int srcbits = q.ty == 0 ? 8 : 64, lanes = q.ty == 0 ? 8 : 1;
                        sb.AppendLine("  pmullv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + srcbits + "," + lanes + "," + (q.bit != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "sha1h":
                    sb.AppendLine("  { uint32_t u=(uint32_t)v" + q.rn + "l; v" + q.rd + "l=(uint32_t)((u<<30)|(u>>2)); v" + q.rd + "h=0; }");
                    break;
                case "vfrecpe":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfrecpev(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfrecpe_s":
                    if (q.ty == 0) sb.AppendLine("  { float fa=u2f(v" + q.rn + "l); float fr=" + (q.bit != 0 ? "(float)(1.0/sqrt((double)fa))" : "1.0f/fa") + "; v" + q.rd + "l=nf(fr); v" + q.rd + "h=0; }");
                    else sb.AppendLine("  { double da=u2d(v" + q.rn + "l); double dr=" + (q.bit != 0 ? "1.0/sqrt(da)" : "1.0/da") + "; v" + q.rd + "l=nd(dr); v" + q.rd + "h=0; }");
                    break;
                case "vfrecstep":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfrecstepv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfmaxminp":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfmaxminpv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.bit + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vaddhn":
                    {
                        int dstb = 1 << q.ty, lanes = 8 / dstb;
                        sb.AppendLine("  vaddhnv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h,v" + q.rd + "l,v" + q.rd + "h," + dstb + "," + lanes + "," + q.opc + "," + (q.sub ? "1" : "0") + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vclz":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vclzv(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfsqrt":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfsqrtv(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfcvtl":
                    sb.AppendLine("  vfcvtlv(v" + q.rn + "l,v" + q.rn + "h," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "fcvtz_fix":
                    sb.AppendLine("  x" + q.rd + " = " + Cast("fcvtzfix(v" + q.rn + "l," + q.ty + "," + (q.invert ? "1" : "0") + "," + q.w + "," + q.amt + ")", q.w) + ";");
                    break;
                case "vldnr":
                    {
                        int eb = 1 << q.ty;
                        sb.AppendLine("  { uint64_t base = " + RegSp(q.rn) + ", a = ld(base," + eb + ",0," + (eb == 8 ? "1" : "0") + "), p = vrep(a," + eb + ");");
                        for (int k = 0; k < q.bytes; k++) { int r = (q.rd + k) & 31; sb.AppendLine("    v" + r + "l = p; v" + r + "h = " + (q.amt != 0 ? "p" : "0") + ";"); }
                        if (q.bit != 0) sb.AppendLine("  " + SetSpLine(q.rn, "base + " + (q.rm == 31 ? Hex((ulong)(q.bytes * eb)) : Reg(q.rm))));
                        sb.AppendLine("  }");
                        break;
                    }
                case "vldne":
                    {
                        int eb = 1 << q.ty, off = q.amt * eb;
                        sb.AppendLine("  { uint64_t base = " + RegSp(q.rn) + ";");
                        for (int k = 0; k < q.bytes; k++)
                        {
                            int r = (q.rd + k) & 31;
                            sb.AppendLine("    { uint64_t v = ld(base + " + Hex((ulong)(k * eb)) + ", " + eb + ",0," + (eb == 8 ? "1" : "0") + "); vset(&v" + r + "l,&v" + r + "h," + off + "," + eb + ",v); }");
                        }
                        if (q.bit != 0) sb.AppendLine("  " + SetSpLine(q.rn, "base + " + (q.rm == 31 ? Hex((ulong)(q.bytes * eb)) : Reg(q.rm))));
                        sb.AppendLine("  }");
                        break;
                    }
                case "vstne":
                    {
                        int eb = 1 << q.ty, off = q.amt * eb;
                        sb.AppendLine("  { uint64_t base = " + RegSp(q.rn) + ";");
                        for (int k = 0; k < q.bytes; k++)
                        {
                            int r = (q.rd + k) & 31;
                            sb.AppendLine("    st(base + " + Hex((ulong)(k * eb)) + ", vget(v" + r + "l,v" + r + "h," + off + "," + eb + "), " + eb + ");");
                        }
                        if (q.bit != 0) sb.AppendLine("  " + SetSpLine(q.rn, "base + " + (q.rm == 31 ? Hex((ulong)(q.bytes * eb)) : Reg(q.rm))));
                        sb.AppendLine("  }");
                        break;
                    }
                case "vaes":
                    sb.AppendLine("  { uint64_t ol, oh; vaesv(v" + q.rd + "l,v" + q.rd + "h,v" + q.rn + "l,v" + q.rn + "h," + q.opc + ",&ol,&oh); v" + q.rd + "l=ol; v" + q.rd + "h=oh; }");
                    break;
                case "vsha256su0":
                    sb.AppendLine("  { uint64_t ol, oh; vsha256su0v(v" + q.rd + "l,v" + q.rd + "h,v" + q.rn + "l,&ol,&oh); v" + q.rd + "l=ol; v" + q.rd + "h=oh; }");
                    break;
                case "vsha512su0":
                    sb.AppendLine("  { uint64_t ol, oh; vsha512su0v(v" + q.rd + "l,v" + q.rd + "h,v" + q.rn + "l,&ol,&oh); v" + q.rd + "l=ol; v" + q.rd + "h=oh; }");
                    break;
                case "vfmovg":
                    if (q.rd != 31) sb.AppendLine("  x" + q.rd + " = v" + q.rn + "h;");
                    break;
                case "vfmovsg":
                    sb.AppendLine("  v" + q.rd + "h = " + Reg(q.rn) + ";");
                    break;
                case "vsqshl":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vsqshlv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vrshl":
                    {
                        int eb = 1 << q.ty, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vrshlv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + eb + "," + lanes + "," + q.opc + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "vfmaxminv":
                    sb.AppendLine("  vfmaxminvv(v" + q.rn + "l,v" + q.rn + "h," + q.bit + "," + q.opc + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vfscmp":
                    sb.AppendLine("  vfscmpv(v" + q.rn + "l,v" + q.rn + "h,v" + q.rm + "l,v" + q.rm + "h," + q.ty + "," + q.opc + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                    break;
                case "vfcvtm": case "vfcvtp":
                    {
                        int eb = q.ty == 0 ? 4 : 8, lanes = (q.bytes != 0 ? 16 : 8) / eb;
                        sb.AppendLine("  vfcvtmev(v" + q.rn + "l,v" + q.rn + "h," + eb + "," + lanes + "," + q.bit + "," + (q.op == "vfcvtm" ? "3" : "2") + "," + (q.bytes != 0 ? "1" : "0") + ",&v" + q.rd + "l,&v" + q.rd + "h);");
                        break;
                    }
                case "ret":
                    sb.AppendLine("  g_r1=x1; g_r2=x2; g_r3=x3; g_r4=x4; g_r5=x5; g_r6=x6; g_r7=x7;");
                    sb.AppendLine("  g_v0l=v0l; g_v0h=v0h; g_v1l=v1l; g_v1h=v1h; g_v2l=v2l; g_v2h=v2h; g_v3l=v3l; g_v3h=v3h;");
                    sb.AppendLine("  return x0;");
                    break;
            }
        }
    }
    static void Main(string[] args)
    {
        string path = args[0], outC = args[1];
        RealMode = Environment.GetEnvironmentVariable("REAL") != null;
        string splitEnv = Environment.GetEnvironmentVariable("SPLIT");
        string outdirEnv = Environment.GetEnvironmentVariable("OUTDIR");
        if (RealMode && (!string.IsNullOrEmpty(splitEnv) || !string.IsNullOrEmpty(outdirEnv)))
        {
            SplitChunkMode = true;
            SplitTake = string.IsNullOrEmpty(splitEnv) ? 500 : int.Parse(splitEnv);
            string skipEnv = Environment.GetEnvironmentVariable("SKIP");
            if (!string.IsNullOrEmpty(skipEnv)) SplitSkip = int.Parse(skipEnv);
            string cntEnv = Environment.GetEnvironmentVariable("COUNT");
            if (!string.IsNullOrEmpty(cntEnv)) SplitCount = int.Parse(cntEnv);
            if (!string.IsNullOrEmpty(outdirEnv))
            {
                OutDirMode = true;
                OutDir = outdirEnv;
                if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);
            }
        }
        data = File.ReadAllBytes(path);
        ulong shoff = U64(0x28);
        int shentsize = U16(0x3A), shnum = U16(0x3C), shstrndx = U16(0x3E);
        List<Sec> raw = new List<Sec>();
        for (int i = 0; i < shnum; i++)
        {
            int o = (int)shoff + i * shentsize; Sec s = new Sec();
            s.Name = ((int)U32(o)).ToString(); s.Addr = U64(o + 16); s.Off = U64(o + 24); s.Size = U64(o + 32); s.Link = U32(o + 40); s.EntSize = U64(o + 56);
            raw.Add(s);
        }
        Sec str = raw[shstrndx]; foreach (Sec s in raw) s.Name = CStr((int)str.Off + int.Parse(s.Name));
        Sec text = null, dynsym = null, dynstr = null, ehHdr = null, ehFrame = null;
        foreach (Sec s in raw) { if (s.Name == ".text") text = s; if (s.Name == ".dynsym") dynsym = s; if (s.Name == ".dynstr") dynstr = s; if (s.Name == ".eh_frame_hdr") ehHdr = s; if (s.Name == ".eh_frame") ehFrame = s; }
        textSec = text;
        Console.WriteLine(".text vaddr=0x" + text.Addr.ToString("x") + " fileoff=0x" + text.Off.ToString("x") + " size=" + text.Size);
        List<Fn> funcs = new List<Fn>();
        int n = (int)(dynsym.Size / dynsym.EntSize);
        for (int i = 1; i < n; i++)
        {
            int o = (int)dynsym.Off + i * (int)dynsym.EntSize;
            if (U16(o + 6) == 0 || (data[o + 4] & 0xF) != 2) continue;
            ulong val = U64(o + 8), sz = U64(o + 16);
            if (sz == 0 || val < text.Addr || val + sz > text.Addr + text.Size) continue;
            Fn f = new Fn(); f.Addr = val; f.Size = sz; f.Name = CStr((int)dynstr.Off + (int)U32(o)); funcs.Add(f);
        }
        // Modo FDE=1: enumerar TODAS las funciones internas desde .eh_frame_hdr
        string fdeEnv = Environment.GetEnvironmentVariable("FDE");
        if (!string.IsNullOrEmpty(fdeEnv) && ehHdr != null)
        {
            int hbase = (int)ehHdr.Off;
            int cntF = BitConverter.ToInt32(data, hbase + 8);
            funcs.Clear();
            for (int i = 0; i < cntF; i++)
            {
                int p = hbase + 12 + i * 8;
                long loc = hbase + BitConverter.ToInt32(data, p);
                long fdep = hbase + BitConverter.ToInt32(data, p + 4);
                if (fdep < 0 || fdep + 16 > data.Length) continue;
                uint range = BitConverter.ToUInt32(data, (int)fdep + 12);
                if (range == 0 || loc < (long)text.Addr || loc + range > (long)(text.Addr + text.Size)) continue;
                Fn f = new Fn(); f.Addr = (ulong)loc; f.Size = range; f.Name = ".fde_" + ((ulong)loc).ToString("x"); funcs.Add(f);
            }
            Console.WriteLine("FDE mode: " + funcs.Count + " funciones");
        }
        int MAXEMIT = 6000, accepted = 0, withCalls = 0, withBranches = 0, leafShown = 0;
        bool leafDbg = Environment.GetEnvironmentVariable("LEAF") != null;
        if (args.Length > 2) int.TryParse(args[2], out MAXEMIT);
        HashSet<string> opFilter = null;
        string of = Environment.GetEnvironmentVariable("OPS");
        if (!string.IsNullOrEmpty(of)) { opFilter = new HashSet<string>(); foreach (string s in of.Split(',')) opFilter.Add(s.Trim()); }
        int MINBYTES = 0; string mbs = Environment.GetEnvironmentVariable("MINBYTES");
        if (!string.IsNullOrEmpty(mbs)) int.TryParse(mbs, out MINBYTES);
        Dictionary<string, int> why = new Dictionary<string, int>();
        List<Tr> trs = new List<Tr>();
        string closureEnv = Environment.GetEnvironmentVariable("CLOSURE");
        bool ClosureMode = !string.IsNullOrEmpty(closureEnv);
        int ClosureMax = 128;
        if (ClosureMode) int.TryParse(closureEnv, out ClosureMax);
        Dictionary<ulong, Tr> allMap = ClosureMode ? new Dictionary<ulong, Tr>() : null;
        foreach (Fn f in funcs)
        {
            string reason; Tr t = Analyze(f, out reason);
            if (t == null) { if (!why.ContainsKey(reason)) why[reason] = 0; why[reason]++; continue; }
            accepted++;
            if (ClosureMode) allMap[t.addr] = t;
            if (leafDbg && leafShown < 40 && t.fn.Size <= 160)
            {
                bool bad = false;
                foreach (Ins q in t.ins)
                {
                    if (q.op == "bl" || q.op == "blr" || q.op == "br" || (q.op == "b" && q.tail) ||
                        ((q.op == "bcond" || q.op == "cbz" || q.op == "cbnz" || q.op == "tbz" || q.op == "tbnz") && q.tail)) bad = true;
                    if (q.rn == 31 && (q.op == "addimm" || q.op == "subimm" || q.op == "ldimm" || q.op == "stimm" || q.op == "ldp" || q.op == "stp" || q.op == "ldpsw" || q.op == "load" || q.op == "store" || q.op == "vld" || q.op == "vst")) bad = true;
                    if (q.rd == 31 && (q.op == "addimm" || q.op == "subimm" || q.op == "ldimm" || q.op == "stimm" || q.op == "ldp" || q.op == "stp" || q.op == "ldpsw")) bad = true;
                }
                if (!bad) { leafShown++; Console.WriteLine("LEAF " + t.fn.Addr.ToString("x") + " size=" + t.fn.Size + " " + t.fn.Name); }
            }
            if (t.hasBranches) withBranches++;
            bool c = false; foreach (Ins q in t.ins) if (q.op == "bl" || q.op == "blr" || q.op == "br" || (q.op == "b" && q.tail)) c = true;
            if (c) withCalls++;
            if (MINBYTES > 0 && t.fn.Size < (ulong)MINBYTES) continue;
            if (opFilter != null)
            {
                bool hit = false; foreach (Ins q in t.ins) if (opFilter.Contains(q.op)) { hit = true; break; }
                if (!hit) continue;
            }
            string af = Environment.GetEnvironmentVariable("ADDRF");
            if (!string.IsNullOrEmpty(af))
            {
                bool ok = false; foreach (string s in af.Split(',')) if (t.fn.Addr == Convert.ToUInt64(s.Trim(), 16)) { ok = true; break; }
                if (!ok) continue;
            }
            if (SplitChunkMode || trs.Count < MAXEMIT) trs.Add(t);
        }
        if (ClosureMode)
        {
            HashSet<ulong> seen = new HashSet<ulong>();
            Queue<Tr> cq = new Queue<Tr>();
            foreach (Tr t in trs) { if (seen.Add(t.addr)) cq.Enqueue(t); }
            while (cq.Count > 0 && trs.Count < ClosureMax)
            {
                Tr cur = cq.Dequeue();
                foreach (Ins ci in cur.ins)
                {
                    if (ci.op != "bl" && !(ci.op == "b" && ci.tail)) continue;
                    Tr tgt;
                    if (allMap.TryGetValue(ci.imm, out tgt) && seen.Add(tgt.addr))
                    {
                        trs.Add(tgt); cq.Enqueue(tgt);
                        if (trs.Count >= ClosureMax) break;
                    }
                }
            }
            Console.WriteLine("CLOSURE: " + trs.Count + " funciones (max " + ClosureMax + ")");
        }
        trs.Sort(delegate(Tr a, Tr b) { return a.addr.CompareTo(b.addr); });
        if (SplitChunkMode)
        {
            if (OutDirMode)
            {
                int start = SplitSkip < 0 ? 0 : SplitSkip;
                if (start > trs.Count) start = trs.Count;
                int cnt = SplitCount >= 0 ? SplitCount : (trs.Count - start);
                if (cnt < 0) cnt = 0;
                if (start + cnt > trs.Count) cnt = trs.Count - start;
                trs = trs.GetRange(start, cnt);
            }
            else
            {
                if (SplitSkip > 0) { if (SplitSkip >= trs.Count) trs.Clear(); else trs = trs.GetRange(SplitSkip, trs.Count - SplitSkip); }
                int take = SplitCount >= 0 ? SplitCount : SplitTake;
                if (take > 0 && trs.Count > take) trs = trs.GetRange(0, take);
            }
        }
        int emitted = 0, skippedBroke = 0;

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("/* ArmScan6: ARM64 -> C/x86_64 con flags, ramas, llamadas y ALO/bitfield (spike) */");
        sb.AppendLine("#include <stdint.h>\n#include <stdio.h>\n#include <string.h>\n#include <math.h>\n#include <stdlib.h>");
        sb.AppendLine("static int OK = 0, FAIL = 0;");
        if (SplitChunkMode)
        {
            sb.AppendLine("#include \"rt_host.h\"");
        }
        else
        {
            sb.AppendLine("static uint64_t g_sp, g_tp;");
            sb.AppendLine("static uint64_t g_r1,g_r2,g_r3,g_r4,g_r5,g_r6,g_r7;");
            sb.AppendLine("static uint64_t g_v0l,g_v0h,g_v1l,g_v1h,g_v2l,g_v2h,g_v3l,g_v3h;");
            sb.AppendLine("static uint64_t g_val[8], g_vah[8];");
        }
        if (RealMode)
        {
            sb.AppendLine("extern uint8_t *g_mem; extern uint64_t g_memSize, g_imageSize, g_tlsBase; extern int rt_load(const char *path);");
            sb.AppendLine("extern uint64_t ext_dispatch(uint64_t addr, uint64_t *r, uint64_t *vl, uint64_t *vh);");
            sb.AppendLine("static uint8_t rbyte(uint64_t a){ return a < g_memSize ? g_mem[a] : 0; }");
            sb.AppendLine("static void wbyte(uint64_t a, uint8_t v){ if(a < g_memSize) g_mem[a] = v; }");
            if (!SplitChunkMode) sb.AppendLine("static uint64_t call_arm(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7, uint64_t a8" + VecArgsDecl() + ");");
        }
        else
        {
            sb.AppendLine("static uint64_t gDigest; static int gWN; static uint64_t gWA[1048576]; static uint8_t gWV[1048576];");
            sb.AppendLine("static uint8_t dflt(uint64_t a){ uint64_t z = a + 0x9E3779B97F4A7C15ull; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ull; z = (z ^ (z >> 27)) * 0x94D049BB133111EBull; z = z ^ (z >> 31); return (uint8_t)z; }");
            sb.AppendLine("static uint8_t rbyte(uint64_t a){ for(int i=gWN-1;i>=0;i--) if(gWA[i]==a) return gWV[i]; return dflt(a); }");
            sb.AppendLine("static void wbyte(uint64_t a, uint8_t v){ if(gWN<1048576){ gWA[gWN]=a; gWV[gWN]=v; gWN++; } gDigest = gDigest * 1099511628211ull ^ a ^ ((uint64_t)v << 56); }");
        }
        sb.AppendLine("static uint64_t ld(uint64_t a, int n, int sign, int to64){ uint64_t v=0; for(int i=0;i<n;i++) v |= (uint64_t)rbyte(a+(uint64_t)i) << (8*i); if(sign && n<8){ uint64_t s=1ull<<(n*8-1); if(v&s) v |= ~((1ull<<(n*8))-1); } if(!to64) v &= 0xFFFFFFFFull; return v; }");
        sb.AppendLine("static void st(uint64_t a, uint64_t v, int n){ for(int i=0;i<n;i++) wbyte(a+(uint64_t)i, (uint8_t)(v>>(8*i))); }");
        sb.AppendLine("static uint64_t sh(uint64_t v, int w, int ty, int amt){ if(w==32){ uint32_t u=(uint32_t)v, r; if(ty==0) r=u<<amt; else if(ty==1) r=u>>amt; else if(ty==2) r=(uint32_t)((int32_t)u>>amt); else r=amt?((u>>amt)|(u<<(32-amt))):u; return r; } else { uint64_t r; if(ty==0) r=v<<amt; else if(ty==1) r=v>>amt; else if(ty==2) r=(uint64_t)((int64_t)v>>amt); else r=amt?((v>>amt)|(v<<(64-amt))):v; return r; } }");
        sb.AppendLine("static uint32_t fl_add(uint64_t a,uint64_t b,uint64_t r,int w){ uint32_t N,Z,C,V; if(w==32){ uint32_t au=(uint32_t)a,bu=(uint32_t)b,ru=(uint32_t)r; N=ru>>31; Z=(ru==0); C=(uint32_t)((((uint64_t)au+bu)>>32)&1); V=(uint32_t)(((~(au^bu)&(au^ru))>>31)&1); } else { N=(uint32_t)((r>>63)&1); Z=(r==0); C=(r<a); V=(uint32_t)(((~(a^b)&(a^r))>>63)&1); } return (N<<3)|(Z<<2)|(C<<1)|V; }");
        sb.AppendLine("static uint32_t fl_sub(uint64_t a,uint64_t b,uint64_t r,int w){ uint32_t N,Z,C,V; if(w==32){ uint32_t au=(uint32_t)a,bu=(uint32_t)b,ru=(uint32_t)r; N=ru>>31; Z=(ru==0); C=(au>=bu); V=(uint32_t)((((au^bu)&(au^ru))>>31)&1); } else { N=(uint32_t)((r>>63)&1); Z=(r==0); C=(a>=b); V=(uint32_t)((((a^b)&(a^r))>>63)&1); } return (N<<3)|(Z<<2)|(C<<1)|V; }");
        sb.AppendLine("static uint32_t fl_adc(uint64_t a,uint64_t b,uint32_t c,uint64_t r,int w){ uint32_t N,Z,C,V; c&=1u; if(w==32){ uint32_t au=(uint32_t)a,bu=(uint32_t)b,ru=(uint32_t)r; N=ru>>31; Z=(ru==0); uint64_t s=(uint64_t)au+bu+c; C=(uint32_t)((s>>32)&1); V=(uint32_t)(((~(au^bu)&(au^ru))>>31)&1); } else { N=(uint32_t)((r>>63)&1); Z=(r==0); uint64_t s=a+b, s2=s+c; C=(uint32_t)(((s<a?1ull:0ull)|(s2<s?1ull:0ull))&1); V=(uint32_t)(((~(a^b)&(a^r))>>63)&1); } return (N<<3)|(Z<<2)|(C<<1)|V; }");
        sb.AppendLine("static uint32_t fl_log(uint64_t r,int w){ uint64_t v = w==32 ? (uint32_t)r : r; uint32_t N=(uint32_t)((v>>(w-1))&1), Z=(v==0); return (N<<3)|(Z<<2); }");
        sb.AppendLine("static int cond(int c, uint32_t f){ uint32_t N=(f>>3)&1,Z=(f>>2)&1,C=(f>>1)&1,V=f&1; switch(c){ case 0: return Z==1; case 1: return Z==0; case 2: return C==1; case 3: return C==0; case 4: return N==1; case 5: return N==0; case 6: return V==1; case 7: return V==0; case 8: return C==1&&Z==0; case 9: return !(C==1&&Z==0); case 10: return N==V; case 11: return N!=V; case 12: return Z==0&&N==V; case 13: return !(Z==0&&N==V); default: return 1; } }");
        sb.AppendLine("static uint64_t ext(uint64_t v,int opt){ switch(opt){ case 0: return v&0xFF; case 1: return v&0xFFFF; case 2: return (uint32_t)v; case 3: return v; case 4: return (uint64_t)(int64_t)(int8_t)v; case 5: return (uint64_t)(int64_t)(int16_t)v; case 6: return (uint64_t)(int64_t)(int32_t)v; default: return v; } }");
        sb.AppendLine("static uint64_t mn(int n){ return n>=64 ? ~0ull : ((1ull<<n)-1); }");
        sb.AppendLine("static uint64_t ubfm(uint64_t src,int w,int immr,int imms){ uint64_t v = w==32 ? (uint32_t)src : src; if(imms>=immr) return (v>>immr) & mn(imms-immr+1); return (v & mn(imms+1)) << (w-immr); }");
        sb.AppendLine("static uint64_t sbfm(uint64_t src,int w,int immr,int imms){ uint64_t v = w==32 ? (uint32_t)src : src; int k; uint64_t f; if(imms>=immr){ k=imms-immr+1; f=(v>>immr)&mn(k); } else { k=imms+1; f=v&mn(k); } if(f & (1ull<<(k-1))) f |= ~mn(k); if(imms<immr) f <<= (w-immr); return f; }");
        sb.AppendLine("static uint64_t bfm(uint64_t dst,uint64_t src,int w,int immr,int imms){ uint64_t d = w==32 ? (uint32_t)dst : dst; uint64_t s = w==32 ? (uint32_t)src : src; if(imms>=immr){ int k=imms-immr+1; uint64_t f=(s>>immr)&mn(k); return (d & ~mn(k)) | f; } int k=imms+1, sh=w-immr; uint64_t f=(s & mn(k)) << sh; return (d & ~(mn(k)<<sh)) | f; }");
        sb.AppendLine("static uint64_t udiv(uint64_t a,uint64_t b,int w){ if(w==32){ uint32_t x=(uint32_t)a,y=(uint32_t)b; return y ? (uint64_t)(x/y) : 0; } return b ? a/b : 0; }");
        sb.AppendLine("static uint64_t sdiv(uint64_t a,uint64_t b,int w){ if(w==32){ int32_t x=(int32_t)(uint32_t)a,y=(int32_t)(uint32_t)b; if(!y) return 0; if(x==(-2147483647-1) && y==-1) return (uint32_t)x; return (uint32_t)(x/y); } int64_t x=(int64_t)a,y=(int64_t)b; if(!y) return 0; if(x==(-9223372036854775807LL-1) && y==-1) return (uint64_t)x; return (uint64_t)(x/y); }");
        sb.AppendLine("static uint64_t umull32(uint64_t a,uint64_t b){ return (uint64_t)(uint32_t)a * (uint64_t)(uint32_t)b; }");
        sb.AppendLine("static uint64_t smull32(uint64_t a,uint64_t b){ return (uint64_t)((int64_t)(int32_t)(uint32_t)a * (int64_t)(int32_t)(uint32_t)b); }");
        sb.AppendLine("static uint64_t extr(uint64_t a,uint64_t b,int w,int amt){ if(amt==0) return b; if(w==32) return (uint32_t)(((uint32_t)a<<(32-amt))|((uint32_t)b>>amt)); return (a<<(64-amt))|(b>>amt); }");
        sb.AppendLine("static uint64_t rbitv(uint64_t v,int w){ uint64_t r=0; for(int i=0;i<w;i++){ r=(r<<1)|(v&1); v>>=1; } return r; }");
        sb.AppendLine("static uint64_t revb(uint64_t v,int n){ uint64_t r=0; for(int i=0;i<n;i++) r=(r<<8)|((v>>(8*i))&0xFF); return r; }");
        sb.AppendLine("static uint64_t rev16v(uint64_t v,int w){ uint64_t m = w==32 ? 0x00FF00FFull : 0x00FF00FF00FF00FFull; return ((v&m)<<8)|((v>>8)&m); }");
        sb.AppendLine("static uint64_t rev32v(uint64_t v){ return revb(v&0xFFFFFFFFull,4) | (revb(v>>32,4)<<32); }");
        sb.AppendLine("static uint64_t clzv(uint64_t v,int w){ int n=0; for(int i=w-1;i>=0;i--){ if((v>>i)&1) break; n++; } return (uint64_t)n; }");
        sb.AppendLine("static uint64_t clsv(uint64_t v,int w){ uint64_t s=(v>>(w-1))&1; int n=0; for(int i=w-2;i>=0;i--){ if(((v>>i)&1)!=s) break; n++; } return (uint64_t)n; }");
        sb.AppendLine("static uint64_t ext_call(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7){ uint64_t a[8]={a0,a1,a2,a3,a4,a5,a6,a7}; uint64_t h=0x9E3779B97F4A7C15ull; h=(h^addr)*0xBF58476D1CE4E5B9ull; for(int i=0;i<8;i++) h=(h^(a[i]+0x9E3779B97F4A7C15ull*(uint64_t)(i+1)))*0x94D049BB133111EBull; return h; }");

        sb.AppendLine("static uint64_t d2u(double d){ uint64_t u; memcpy(&u,&d,8); return u; }");
        sb.AppendLine("static double u2d(uint64_t u){ double d; memcpy(&d,&u,8); return d; }");
        sb.AppendLine("static uint64_t f2u(float f){ uint32_t u; memcpy(&u,&f,4); return (uint64_t)u; }");
        sb.AppendLine("static float u2f(uint64_t u){ uint32_t v=(uint32_t)u; float f; memcpy(&f,&v,4); return f; }");
        sb.AppendLine("static uint64_t nf(float f){ return f!=f ? 0x7FC00000ull : (uint64_t)f2u(f); }");
        sb.AppendLine("static uint64_t nd(double d){ return d!=d ? 0x7FF8000000000000ull : d2u(d); }");
        sb.AppendLine("static double rndm(double v,int mode){ if(v!=v) return v; if(mode==4) return v<0?ceil(v):floor(v); if(mode==3) return floor(v); if(mode==2) return ceil(v); double s=v<0?-1.0:1.0, a=fabs(v), f=floor(a), d=a-f; if(mode==1){ if(d>=0.5) f+=1.0; } else { if(d>0.5) f+=1.0; else if(d==0.5 && (((long long)f)&1LL)!=0) f+=1.0; } return s*f; }");
        sb.AppendLine("static uint64_t f2i(double v,int mode,int uns,int w){ double r=rndm(v,mode); if(r!=r) return 0; if(uns){ if(r<=0) return 0; if(w==32){ if(r>=4294967296.0) return 0xFFFFFFFFull; return (uint32_t)r; } if(r>=18446744073709551616.0) return ~0ull; return (uint64_t)r; } if(w==32){ if(r>=2147483648.0) return 0x7FFFFFFFull; if(r<-2147483648.0) return 0x80000000ull; return (uint64_t)(uint32_t)(int32_t)r; } if(r>=9223372036854775808.0) return 0x7FFFFFFFFFFFFFFFull; if(r<-9223372036854775808.0) return 0x8000000000000000ull; return (uint64_t)(int64_t)r; }");
        sb.AppendLine("static uint32_t fcmpf(double a,double b){ if(a!=a||b!=b) return 3; if(a==b) return 6; return a<b?8u:2u; }");
        sb.AppendLine("static uint64_t fcvtzfix(uint64_t a,int ty,int uns,int w,int fbits){ double v = ty==0 ? u2d(a) : (double)u2f(a); double scale = fbits>=64 ? 18446744073709551616.0 : (double)(1ull<<fbits); return f2i(v*scale,4,uns,w); }");
        sb.AppendLine("static double fmaxd(double a,double b){ if(a!=a) return b; if(b!=b) return a; return a>b?a:b; }");
        sb.AppendLine("static double fmind(double a,double b){ if(a!=a) return b; if(b!=b) return a; return a<b?a:b; }");
        sb.AppendLine("static uint64_t mulhi(uint64_t a,uint64_t b,int sg){ uint64_t alo=(uint32_t)a, ahi=a>>32, blo=(uint32_t)b, bhi=b>>32; uint64_t p0=alo*blo, p1=alo*bhi, p2=ahi*blo, p3=ahi*bhi; uint64_t mid=(p0>>32)+(uint64_t)(uint32_t)p1+(uint64_t)(uint32_t)p2; uint64_t hi=p3+(p1>>32)+(p2>>32)+(mid>>32); if(sg){ if(a>>63) hi-=b; if(b>>63) hi-=a; } return hi; }");
        sb.AppendLine("static uint64_t vget(uint64_t lo,uint64_t hi,int off,int n){ uint64_t v=0; for(int i=0;i<n;i++){ int b=off+i; uint64_t by = b<8 ? ((lo>>(8*b))&0xFFull) : ((hi>>(8*(b-8)))&0xFFull); v |= by<<(8*i); } return v; }");
        sb.AppendLine("static void vset(uint64_t *lo,uint64_t *hi,int off,int n,uint64_t v){ for(int i=0;i<n;i++){ int b=off+i; uint64_t by=(v>>(8*i))&0xFFull; if(b<8){ *lo = (*lo & ~(0xFFull<<(8*b))) | (by<<(8*b)); } else { int k=b-8; *hi = (*hi & ~(0xFFull<<(8*k))) | (by<<(8*k)); } } }");
        sb.AppendLine("static uint64_t vrep(uint64_t v,int bytes){ uint64_t m = bytes>=8 ? ~0ull : ((1ull<<(8*bytes))-1); v&=m; uint64_t r=0; for(int i=0;i<8;i+=bytes) r|=v<<(8*i); return r; }");
        sb.AppendLine("static void vlogic(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,uint64_t dl,uint64_t dh,int op,int hiq,uint64_t *ol,uint64_t *oh){ uint64_t r0,r1; if(op==0){ r0=al&bl; r1=ah&bh; } else if(op==1){ r0=al&~bl; r1=ah&~bh; } else if(op==2){ r0=al|bl; r1=ah|bh; } else if(op==3){ r0=al|~bl; r1=ah|~bh; } else if(op==4){ r0=al^bl; r1=ah^bh; } else if(op==5){ r0=(dl&al)|(~dl&bl); r1=(dh&ah)|(~dh&bh); } else if(op==6){ r0=(dl&~bl)|(al&bl); r1=(dh&~bh)|(ah&bh); } else { r0=(dl&bl)|(al&~bl); r1=(dh&bh)|(ah&~bh); } *ol=r0; *oh=hiq?r1:0; }");
        sb.AppendLine("static void vbin(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int op,uint64_t *ol,uint64_t *oh){ uint64_t rl=0,rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), r; if(op==0) r=a+b; else if(op==1) r=a-b; else if(op==2) r=a*b; else if(op==3) r=(a==b)?~0ull:0; else if(op==4) r=((a&b)!=0)?~0ull:0; else if(eb==4){ float fa=u2f(a), fb=u2f(b), fr; if(op==5) fr=fa+fb; else if(op==6) fr=fa-fb; else if(op==7) fr=fa*fb; else if(op==8) fr=fa/fb; else if(op==9||op==11) fr=(float)fmaxd((double)fa,(double)fb); else fr=(float)fmind((double)fa,(double)fb); r=nf(fr); } else { double da=u2d(a), db=u2d(b), dr; if(op==5) dr=da+db; else if(op==6) dr=da-db; else if(op==7) dr=da*db; else if(op==8) dr=da/db; else if(op==9||op==11) dr=fmaxd(da,db); else dr=fmind(da,db); r=nd(dr); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vfmal(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,uint64_t cl,uint64_t ch,int eb,int lanes,int sub,uint64_t *ol,uint64_t *oh){ uint64_t rl=0,rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), c=vget(cl,ch,off,eb), r; if(eb==4){ float fa=u2f(a), fb=u2f(b), fc=u2f(c); r=nf(sub ? fc-fa*fb : fc+fa*fb); } else { double da=u2d(a), db=u2d(b), dc=u2d(c); r=nd(sub ? dc-da*db : dc+da*db); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static uint64_t smovv(uint64_t lo,uint64_t hi,int off,int eb){ uint64_t v=vget(lo,hi,off,eb); int bits=eb*8; if(bits<64 && ((v>>(bits-1))&1)) v |= ~mn(bits); return v; }");
        sb.AppendLine("static int64_t sxv(uint64_t v,int bits){ if(bits>=64) return (int64_t)v; uint64_t m=1ull<<bits; v&=(m-1); if(v&(m>>1)) v|=~(m-1); return (int64_t)v; }");
        sb.AppendLine("static uint64_t shl_v(uint64_t v,int bits,int sh){ uint64_t m=mn(bits); v&=m; if(sh==0) return v; if(sh>=bits) return 0; return (v<<sh)&m; }");
        sb.AppendLine("static uint64_t shr_v(uint64_t v,int bits,int sh){ uint64_t m=mn(bits); v&=m; if(sh==0) return v; if(sh>=bits) return 0; return v>>sh; }");
        sb.AppendLine("static uint64_t sar_v(uint64_t v,int bits,int sh){ uint64_t m=mn(bits); int64_t s=sxv(v,bits); if(sh==0) return ((uint64_t)s)&m; if(sh>=bits) return s<0?m:0; return ((uint64_t)(s>>sh))&m; }");
        sb.AppendLine("static uint64_t rshr_s(uint64_t v,int bits,int sh){ uint64_t m=mn(bits); v&=m; if(sh==0) return v; int64_t q; uint64_t rem, half; if(sh>=bits){ q = sxv(v,bits)<0 ? -1 : 0; rem=v; half=1ull<<(bits-1); if(rem>=half) q++; } else { q = sxv(v,bits) >> sh; rem = v & ((1ull<<sh)-1); half=1ull<<(sh-1); if(rem>=half) q++; } return ((uint64_t)q)&m; }");
        sb.AppendLine("static uint64_t rshr_u(uint64_t v,int bits,int sh){ uint64_t m=mn(bits); v&=m; if(sh==0) return v; uint64_t q, rem, half; if(sh>=bits){ q=0; rem=v; half=1ull<<(bits-1); if(rem>=half) q=1; } else { q=v>>sh; rem=v&((1ull<<sh)-1); half=1ull<<(sh-1); if(rem>=half) q++; } return q&m; }");
        sb.AppendLine("static void vshiftv(uint64_t al,uint64_t ah,uint64_t dl,uint64_t dh,int bits,int lanes,int sh,int mode,int hiq,uint64_t*ol,uint64_t*oh){ int eb=bits/8; uint64_t m=mn(bits), rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), d=vget(dl,dh,off,eb), r; if(mode==0) r=sar_v(a,bits,sh); else if(mode==1) r=shr_v(a,bits,sh); else if(mode==2) r=d+sar_v(a,bits,sh); else if(mode==3) r=d+shr_v(a,bits,sh); else if(mode==4) r=rshr_s(a,bits,sh); else if(mode==5) r=rshr_u(a,bits,sh); else if(mode==6) r=d+rshr_s(a,bits,sh); else if(mode==7) r=d+rshr_u(a,bits,sh); else if(mode==8) r=(shr_v(a,bits,sh)&mn(bits-sh))|(d&(m&~mn(bits-sh))); else if(mode==9) r=shl_v(a,bits,sh); else { uint64_t low=mn(sh); r=(shl_v(a,bits,sh)&~low)|(d&low); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vcntn(uint64_t al,uint64_t ah,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<8;i++){ int c0=0, c1=0; for(int j=0;j<8;j++){ c0+=(int)((al>>(8*i+j))&1); c1+=(int)((ah>>(8*i+j))&1); } rl|=(uint64_t)c0<<(8*i); rh|=(uint64_t)c1<<(8*i); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vabsnegv(uint64_t al,uint64_t ah,int eb,int lanes,int neg,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; int bits=eb*8; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb); int64_t s=sxv(a,bits); uint64_t r = neg ? (0ull - a) : (s < 0 ? (0ull - a) : a); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vcmp0v(uint64_t al,uint64_t ah,int eb,int lanes,int opc,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; int bits=eb*8; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb); int64_t s=sxv(a,bits); int t; if(opc==0) t=(a==0); else if(opc==1) t=s>0; else if(opc==2) t=s>=0; else if(opc==3) t=s<=0; else t=s<0; vset(&rl,&rh,off,eb,t?~0ull:0); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vextlv(uint64_t al,uint64_t ah,int srcb,int shift,int uns,int half,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb*2, dstbits=srcbits*2, lanes=64/srcbits; uint64_t dm=mn(dstbits), rl=0, rh=0; int base=half?8:0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,base+i*srcb,srcb); uint64_t v=uns?a:(uint64_t)sxv(a,srcbits); v=(v<<shift)&dm; vset(&rl,&rh,i*dstb,dstb,v); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vxtnv(uint64_t al,uint64_t ah,uint64_t dl,uint64_t dh,int srcb,int hi,int isqsat,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb/2, dstbits=dstb*8, lanes=16/srcb; int64_t maxv=(1ll<<(dstbits-1))-1, minv=-(1ll<<(dstbits-1)); uint64_t rl=hi?dl:0, rh=0; for(int i=0;i<lanes;i++){ uint64_t raw=vget(al,ah,i*srcb,srcb), r; if(isqsat){ int64_t s=sxv(raw,srcbits); r=(uint64_t)(s>maxv?maxv:(s<minv?minv:s)); } else r=raw; vset(&rl,&rh,(hi?8:0)+i*dstb,dstb,r); } *ol=rl; *oh=hi?rh:0; }");
        sb.AppendLine("static void vaddlongv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int srcb,int lanes,int mode,int half,int sub,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb*2, dstbits=srcbits*2; uint64_t dm=mn(dstbits), rl=0, rh=0; int base=half?8:0, uns=mode&1, wide=mode>=2; for(int i=0;i<lanes;i++){ uint64_t a, b; if(wide){ a=vget(al,ah,i*dstb,dstb); uint64_t sb=vget(bl,bh,base+i*srcb,srcb); b=uns?sb:(uint64_t)sxv(sb,srcbits); } else { uint64_t sa=vget(al,ah,base+i*srcb,srcb), sb=vget(bl,bh,base+i*srcb,srcb); a=uns?sa:(uint64_t)sxv(sa,srcbits); b=uns?sb:(uint64_t)sxv(sb,srcbits); } vset(&rl,&rh,i*dstb,dstb,(sub ? (a-b) : (a+b))&dm); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vpermv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int mode,int hiq,uint64_t*ol,uint64_t*oh){ int half=lanes/2; uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int fromA=1, idx=0; if(mode==0){ fromA=(i%2)==0; idx=i/2; } else if(mode==1){ fromA=(i%2)==0; idx=half+i/2; } else if(mode==2){ if(i<half){ fromA=1; idx=2*i; } else { fromA=0; idx=2*(i-half); } } else if(mode==3){ if(i<half){ fromA=1; idx=2*i+1; } else { fromA=0; idx=2*(i-half)+1; } } else if(mode==4){ int j=i/2; if((i%2)==0){ fromA=1; idx=2*j; } else { fromA=0; idx=2*j; } } else { int j=i/2; if((i%2)==0){ fromA=1; idx=2*j+1; } else { fromA=0; idx=2*j+1; } } uint64_t v=fromA?vget(al,ah,idx*eb,eb):vget(bl,bh,idx*eb,eb); vset(&rl,&rh,i*eb,eb,v); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vextv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int imm,int hiq,uint64_t*ol,uint64_t*oh){ int nbytes=hiq?16:8; uint64_t rl=0, rh=0; for(int k=0;k<nbytes;k++){ int si=k+imm; uint64_t by; if(si<8) by=(al>>(8*si))&0xFFull; else if(si<16) by=(ah>>(8*(si-8)))&0xFFull; else if(si<24) by=(bl>>(8*(si-16)))&0xFFull; else by=(bh>>(8*(si-24)))&0xFFull; if(k<8) rl|=by<<(8*k); else rh|=by<<(8*(k-8)); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vtblv(uint64_t bl,uint64_t bh,uint64_t **tl,uint64_t **th,int nregs,int tbx,uint64_t dl,uint64_t dh,int hiq,uint64_t*ol,uint64_t*oh){ int nbytes=hiq?16:8; uint64_t rl=0, rh=0; for(int k=0;k<nbytes;k++){ uint64_t idx=(bl>>(8*k))&0xFFull; uint64_t res; if(idx<(uint64_t)(16*nregs)){ int reg=(int)(idx/16), bo=(int)(idx%16)*8; uint64_t rl2=*tl[reg], rh2=*th[reg]; res= bo<64 ? (rl2>>bo)&0xFFull : (rh2>>(bo-64))&0xFFull; } else res= tbx ? ((k<8?dl:dh)>>(8*(k&7)))&0xFFull : 0; if(k<8) rl|=res<<(8*k); else rh|=res<<(8*(k-8)); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vcvtfvv(uint64_t al,uint64_t ah,int eb,int lanes,int uns,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), r; if(eb==4){ uint32_t u=(uint32_t)a; float f= uns ? (float)u : (float)(int32_t)u; r=(uint64_t)f2u(f); } else { double d= uns ? (double)a : (double)(int64_t)a; r=d2u(d); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfmulev(uint64_t al,uint64_t ah,uint64_t el,uint64_t dl,uint64_t dh,int eb,int lanes,int opc,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t av=vget(al,ah,off,eb), dv=vget(dl,dh,off,eb), rv; if(eb==4){ float a=u2f(av), b=u2f(el), c=u2f(dv), r; r = opc==0 ? a*b : (opc==1 ? c+a*b : c-a*b); rv=nf(r); } else { double a=u2d(av), b=u2d(el), c=u2d(dv), r; r = opc==0 ? a*b : (opc==1 ? c+a*b : c-a*b); rv=nd(r); } vset(&rl,&rh,off,eb,rv); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfcmpv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int opc,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb); int t; if(eb==4){ float fa=u2f(a), fb=u2f(b); t = opc==0 ? fa==fb : (opc==1 ? fa>=fb : fa>fb); } else { double da=u2d(a), db=u2d(b); t = opc==0 ? da==db : (opc==1 ? da>=db : da>db); } vset(&rl,&rh,off,eb,t?~0ull:0); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfcmp0v(uint64_t al,uint64_t ah,int eb,int lanes,int opc,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb); int t; if(eb==4){ float fa=u2f(a); t = opc==0 ? fa==0.0f : (opc==1 ? fa>=0.0f : (opc==2 ? fa>0.0f : (opc==3 ? fa<=0.0f : fa<0.0f))); } else { double da=u2d(a); t = opc==0 ? da==0.0 : (opc==1 ? da>=0.0 : (opc==2 ? da>0.0 : (opc==3 ? da<=0.0 : da<0.0))); } vset(&rl,&rh,off,eb,t?~0ull:0); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vaddlvv(uint64_t al,uint64_t ah,int eb,int lanes,int opc,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; if(opc>=3){ int uns=opc&1, isMin=opc>=5; uint64_t best=vget(al,ah,0,eb); for(int i=1;i<lanes;i++){ uint64_t a=vget(al,ah,i*eb,eb); int take; if(uns) take=isMin?(a<best):(a>best); else { int64_t sa=sxv(a,bits), sb=sxv(best,bits); take=isMin?(sa<sb):(sa>sb); } if(take) best=a; } *ol=best&mn(bits); *oh=0; return; } uint64_t acc=0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,i*eb,eb); acc += opc==1 ? (uint64_t)sxv(a,bits) : a; } *ol = opc==0 ? (acc & mn(bits)) : (acc & mn(2*bits)); *oh=0; }");
        sb.AppendLine("static void vpaddlpv(uint64_t al,uint64_t ah,int srcb,int lanes,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb*2, dstbits=srcbits*2; uint64_t dm=mn(dstbits), rl=0, rh=0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,(2*i)*srcb,srcb), b=vget(al,ah,(2*i+1)*srcb,srcb); uint64_t va=uns?a:(uint64_t)sxv(a,srcbits), vb=uns?b:(uint64_t)sxv(b,srcbits); vset(&rl,&rh,i*dstb,dstb,(va+vb)&dm); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vpairaddv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int fp,int hiq,uint64_t*ol,uint64_t*oh){ int half=lanes/2; uint64_t m=mn(eb*8), rl=0, rh=0; for(int i=0;i<lanes;i++){ int fromA=i<half, j=fromA?i:i-half; uint64_t a=fromA?vget(al,ah,(2*j)*eb,eb):vget(bl,bh,(2*j)*eb,eb); uint64_t b=fromA?vget(al,ah,(2*j+1)*eb,eb):vget(bl,bh,(2*j+1)*eb,eb); uint64_t r; if(fp){ r = eb==4 ? nf(u2f(a)+u2f(b)) : nd(u2d(a)+u2d(b)); } else r=(a+b)&m; vset(&rl,&rh,i*eb,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfcvtzev(uint64_t al,uint64_t ah,int eb,int lanes,int uns,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb); double v = eb==4 ? (double)u2f(a) : u2d(a); uint64_t r=f2i(v,4,uns,eb==4?32:64); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfrintv(uint64_t al,uint64_t ah,int eb,int lanes,int mode,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), r; if(eb==4) r=nf((float)rndm((double)u2f(a),mode)); else r=nd(rndm(u2d(a),mode)); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vshlvv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int bits,int lanes,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int eb=bits/8; uint64_t m=mn(bits), rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), r; int64_t s=sxv(b,bits); if(s>=0) r = s>=bits ? 0 : shl_v(a,bits,(int)s); else if(s<=-bits) r = uns ? 0 : (sxv(a,bits)<0 ? m : 0); else r = uns ? shr_v(a,bits,(int)(-s)) : sar_v(a,bits,(int)(-s)); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vmullv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int srcb,int lanes,int uns,int half,int sub,uint64_t dl,uint64_t dh,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb*2, dstbits=srcbits*2; uint64_t dm=mn(dstbits), rl=0, rh=0; int base=half?8:0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,base+i*srcb,srcb), b=vget(bl,bh,base+i*srcb,srcb); uint64_t p = uns ? (a*b) : ((uint64_t)(sxv(a,srcbits)*sxv(b,srcbits))); uint64_t d=vget(dl,dh,i*dstb,dstb); vset(&rl,&rh,i*dstb,dstb,(sub?(d-p):(d+p))&dm); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vshrnnv(uint64_t al,uint64_t ah,uint64_t dl,uint64_t dh,int srcb,int sh,int round,int hi,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb/2, lanes=16/srcb; uint64_t rl=hi?dl:0, rh=0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,i*srcb,srcb); uint64_t r = round ? rshr_u(a,srcbits,sh) : shr_v(a,srcbits,sh); vset(&rl,&rh,(hi?8:0)+i*dstb,dstb,r); } *ol=rl; *oh=hi?rh:0; }");
        sb.AppendLine("static void vmlav(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,uint64_t dl,uint64_t dh,int eb,int lanes,int sub,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t m=mn(bits), rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), d=vget(dl,dh,off,eb); uint64_t p=(a*b)&m; uint64_t r=sub?(d-p):(d+p); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vhaddv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int sub,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), r; if(!uns){ int64_t sa=sxv(a,bits), sb=sxv(b,bits); int64_t s=sub?(sa-sb):(sa+sb); r=(uint64_t)(s>>1); } else if(!sub) r=(a+b)>>1; else r=(uint64_t)(((int64_t)a-(int64_t)b)>>1); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vsatv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int sub,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t m=mn(bits), signbit=1ull<<(bits-1), maxs=signbit-1, mins=signbit, rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb)&m, b=vget(bl,bh,off,eb)&m, r; if(uns){ if(!sub){ uint64_t s=a+b; int ov=(bits<64)?((s&~m)!=0):(s<a); r=ov?m:(s&m); } else { r=(a<b)?0:(a-b); } } else { uint64_t s=sub?((a-b)&m):((a+b)&m); int sa=(int)((a>>(bits-1))&1), sb=(int)((b>>(bits-1))&1), ss=(int)((s>>(bits-1))&1); int ov=sub?(sa!=sb && ss!=sa):(sa==sb && ss!=sa); r=ov?(sa==0?maxs:mins):s; } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vmull0v(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int srcb,int lanes,int uns,int half,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb*2, dstbits=srcbits*2; uint64_t dm=mn(dstbits), rl=0, rh=0; int base=half?8:0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,base+i*srcb,srcb), b=vget(bl,bh,base+i*srcb,srcb); uint64_t p=uns?(a*b):(uint64_t)(sxv(a,srcbits)*sxv(b,srcbits)); vset(&rl,&rh,i*dstb,dstb,p&dm); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vabdlv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int srcb,int lanes,int uns,int half,uint64_t*ol,uint64_t*oh){ int srcbits=srcb*8, dstb=srcb*2, dstbits=srcbits*2; uint64_t dm=mn(dstbits), rl=0, rh=0; int base=half?8:0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,base+i*srcb,srcb), b=vget(bl,bh,base+i*srcb,srcb); int64_t d=uns?((int64_t)a-(int64_t)b):(sxv(a,srcbits)-sxv(b,srcbits)); uint64_t r=(uint64_t)(d<0?-d:d); vset(&rl,&rh,i*dstb,dstb,r&dm); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vminmaxv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int isMin,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), r; if(uns) r=isMin?(a<b?a:b):(a>b?a:b); else { int64_t sa=sxv(a,bits), sb=sxv(b,bits); r=isMin?(sa<sb?a:b):(sa>sb?a:b); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vabdv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t rl=0, rh=0, sb=1ull<<(bits-1); for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb); uint64_t x=uns?a:(a^sb), y=uns?b:(b^sb); vset(&rl,&rh,off,eb,x>=y?(x-y):(y-x)); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vcmpintv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int ge,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb); int t; if(uns) t=ge?(a>=b):(a>b); else { int64_t sa=sxv(a,bits), sb=sxv(b,bits); t=ge?(sa>=sb):(sa>sb); } vset(&rl,&rh,off,eb,t?~0ull:0); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfcvtnv(uint64_t al,uint64_t ah,uint64_t dl,uint64_t dh,int hiq,int sat,uint64_t*ol,uint64_t*oh){ (void)sat; int base=hiq?8:0; uint64_t rl=hiq?dl:0, rh=0; for(int j=0;j<2;j++){ uint64_t a=vget(al,ah,j*8,8); float f=(float)u2d(a); uint64_t r=nf(f); vset(&rl,&rh,base+j*4,4,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vmulev(uint64_t al,uint64_t ah,uint64_t el,uint64_t dl,uint64_t dh,int eb,int lanes,int opc,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t m=mn(bits), rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), d=vget(dl,dh,off,eb); uint64_t p=(a*el)&m; uint64_t r=opc==0?p:(opc==1?(d+p):(d-p)); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void pmullv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int srcbits,int lanes,int half,uint64_t*ol,uint64_t*oh){ int srcb=srcbits/8, dstb=srcb*2; int base=half?8:0; uint64_t rl=0, rh=0; for(int k=0;k<lanes;k++){ uint64_t a=vget(al,ah,base+k*srcb,srcb), b=vget(bl,bh,base+k*srcb,srcb); uint64_t pl=0, ph=0; for(int i=0;i<srcbits;i++) if((a>>i)&1){ for(int j=0;j<srcbits;j++) if((b>>j)&1){ int t=i+j; if(t<64) pl^=1ull<<t; else ph^=1ull<<(t-64); } } if(lanes==1){ rl=pl; rh=ph; } else { vset(&rl,&rh,k*dstb,dstb,pl); } } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vfrecpev(uint64_t al,uint64_t ah,int eb,int lanes,int rsq,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), r; if(eb==4){ float fa=u2f(a); float fr=rsq?(float)(1.0/sqrt((double)fa)):1.0f/fa; r=nf(fr); } else { double da=u2d(a); double dr=rsq?1.0/sqrt(da):1.0/da; r=nd(dr); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfrecstepv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int rsq,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), r; if(eb==4){ float fa=u2f(a), fb=u2f(b); float fr = rsq ? (3.0f - fa*fb)/2.0f : (2.0f - fa*fb); r=nf(fr); } else { double da=u2d(a), db=u2d(b); double dr = rsq ? (3.0 - da*db)/2.0 : (2.0 - da*db); r=nd(dr); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfmaxminpv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int isMin,int hiq,uint64_t*ol,uint64_t*oh){ int half=lanes/2; uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int fromA=i<half, j=fromA?i:i-half; uint64_t a=fromA?vget(al,ah,(2*j)*eb,eb):vget(bl,bh,(2*j)*eb,eb); uint64_t b=fromA?vget(al,ah,(2*j+1)*eb,eb):vget(bl,bh,(2*j+1)*eb,eb); uint64_t r; if(eb==4){ float fa=u2f(a), fb=u2f(b); r=nf((float)(isMin?fmind((double)fa,(double)fb):fmaxd((double)fa,(double)fb))); } else { double da=u2d(a), db=u2d(b); r=nd(isMin?fmind(da,db):fmaxd(da,db)); } vset(&rl,&rh,i*eb,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vaddhnv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,uint64_t dl,uint64_t dh,int dstb,int lanes,int rounding,int sub,int hiq,uint64_t*ol,uint64_t*oh){ int dstbits=dstb*8, srcb=dstb*2, srcbits=srcb*8; uint64_t mask=mn(srcbits), rl=hiq?dl:0, rh=0; for(int i=0;i<lanes;i++){ uint64_t a=vget(al,ah,i*srcb,srcb), b=vget(bl,bh,i*srcb,srcb); uint64_t s=sub?(a-b):(a+b); if(rounding) s += 1ull<<(dstbits-1); s &= mask; uint64_t r=s>>dstbits; vset(&rl,&rh,(hiq?8:0)+i*dstb,dstb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vclzv(uint64_t al,uint64_t ah,int eb,int lanes,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb); uint64_t r=clzv(a,eb*8); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfsqrtv(uint64_t al,uint64_t ah,int eb,int lanes,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), r; if(eb==4){ float fa=u2f(a); r=nf((float)sqrt((double)fa)); } else { double da=u2d(a); r=nd(sqrt(da)); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfcvtlv(uint64_t al,uint64_t ah,int hiq,uint64_t*ol,uint64_t*oh){ int base=hiq?8:0; uint64_t rl=0, rh=0; for(int j=0;j<2;j++){ uint64_t a=vget(al,ah,base+j*4,4); double d=(double)u2f(a); uint64_t r=nd(d); vset(&rl,&rh,j*8,8,r); } *ol=rl; *oh=rh; }");
        sb.AppendLine("static void vsha256su0v(uint64_t dl,uint64_t dh,uint64_t nl,uint64_t*ol,uint64_t*oh){ uint32_t w[4]={(uint32_t)dl,(uint32_t)(dl>>32),(uint32_t)dh,(uint32_t)(dh>>32)}; uint32_t t[4]={w[1],w[2],w[3],(uint32_t)nl}; uint32_t r[4]; for(int e=0;e<4;e++){ uint32_t x=t[e]; uint32_t s=((x>>7)|(x<<25))^((x>>18)|(x<<14))^(x>>3); r[e]=w[e]+s; } *ol=(uint64_t)r[0]|((uint64_t)r[1]<<32); *oh=(uint64_t)r[2]|((uint64_t)r[3]<<32); }");
        sb.AppendLine("static uint64_t ror64(uint64_t v,int r){ return (v>>r)|(v<<(64-r)); }");
        sb.AppendLine("static void vsha512su0v(uint64_t dl,uint64_t dh,uint64_t nl,uint64_t*ol,uint64_t*oh){ uint64_t x=nl; uint64_t s0=ror64(dh,1)^ror64(dh,8)^(dh>>7); uint64_t s1=ror64(x,1)^ror64(x,8)^(x>>7); *ol=dl+s0; *oh=dh+s1; }");
        sb.AppendLine("static void vsqshlv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t m=mn(bits), signbit=1ull<<(bits-1), maxs=signbit-1, mins=signbit, rl=0, rh=0; int64_t minS = bits>=64 ? (-9223372036854775807LL-1) : -(int64_t)signbit; int64_t maxS = bits>=64 ? 9223372036854775807LL : (int64_t)(signbit-1); for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb)&m, b=vget(bl,bh,off,eb), r; int64_t s=sxv(b,bits); if(s>=0){ int sh = s>=bits ? bits : (int)s; if(uns){ if(a==0) r=0; else if(sh>=bits) r=m; else { uint64_t w=a<<sh; int ov = bits<64 ? ((w&~m)!=0) : (sh>0 && (w>>sh)!=a); r=ov?m:(w&m); } } else { int64_t sa=sxv(a,bits); if(sa==0) r=0; else if(sh>=bits) r = sa<0 ? mins : maxs; else { int64_t hh=maxS>>sh, ll=minS>>sh; if(sa>hh) r=maxs; else if(sa<ll) r=mins; else r=((uint64_t)(sa<<sh))&m; } } } else { int64_t rsh = s==(-9223372036854775807LL-1) ? bits : -s; int sh2 = rsh>=bits ? bits : (int)rsh; r = uns ? shr_v(a,bits,sh2) : sar_v(a,bits,sh2); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vrshlv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int eb,int lanes,int uns,int hiq,uint64_t*ol,uint64_t*oh){ int bits=eb*8; uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb), b=vget(bl,bh,off,eb), r; int64_t s=sxv(b,bits); if(s>=0){ r = s>=bits ? 0 : shl_v(a,bits,(int)s); } else { int64_t rsh = s==(-9223372036854775807LL-1) ? bits : -s; int sh = rsh>=bits ? bits : (int)rsh; r = uns ? rshr_u(a,bits,sh) : rshr_s(a,bits,sh); } vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static void vfmaxminvv(uint64_t al,uint64_t ah,int isMin,int nm,uint64_t*ol,uint64_t*oh){ (void)nm; float best=u2f(vget(al,ah,0,4)); for(int i=1;i<4;i++){ float f=u2f(vget(al,ah,i*4,4)); best=(float)(isMin?fmind((double)best,(double)f):fmaxd((double)best,(double)f)); } *ol=nf(best); *oh=0; }");
        sb.AppendLine("static void vfscmpv(uint64_t al,uint64_t ah,uint64_t bl,uint64_t bh,int ty,int opc,uint64_t*ol,uint64_t*oh){ int t; if(ty==0){ float fa=u2f(al), fb=u2f(bl); t=opc==0?fa==fb:(opc==1?fa>=fb:fa>fb); *ol=t?0xFFFFFFFFull:0; } else { double da=u2d(al), db=u2d(bl); t=opc==0?da==db:(opc==1?da>=db:da>db); *ol=t?~0ull:0; } *oh=0; }");
        sb.AppendLine("static void vfcvtmev(uint64_t al,uint64_t ah,int eb,int lanes,int uns,int mode,int hiq,uint64_t*ol,uint64_t*oh){ uint64_t rl=0, rh=0; for(int i=0;i<lanes;i++){ int off=i*eb; uint64_t a=vget(al,ah,off,eb); double v= eb==4 ? (double)u2f(a) : u2d(a); uint64_t r=f2i(v,mode,uns,eb==4?32:64); vset(&rl,&rh,off,eb,r); } *ol=rl; *oh=hiq?rh:0; }");
        sb.AppendLine("static uint8_t aesgm(uint8_t a,uint8_t b){ uint8_t p=0; for(int i=0;i<8;i++){ if(b&1) p^=a; uint8_t hi=a&0x80; a=(uint8_t)(a<<1); if(hi) a^=0x1b; b>>=1; } return p; }");
        sb.AppendLine("static uint8_t aessbox(uint8_t x){ if(!x) return 0x63; uint8_t b=x, r=1; int e=254; while(e){ if(e&1) r=aesgm(r,b); b=aesgm(b,b); e>>=1; } uint8_t v=r; return (uint8_t)((v ^ ((v<<1)|(v>>7)) ^ ((v<<2)|(v>>6)) ^ ((v<<3)|(v>>5)) ^ ((v<<4)|(v>>4)) ^ 0x63) & 0xFF); }");
        sb.AppendLine("static uint8_t aesinvsbox(uint8_t x){ for(int i=0;i<256;i++) if(aessbox((uint8_t)i)==x) return (uint8_t)i; return 0; }");
        sb.AppendLine("static void vaesv(uint64_t dl,uint64_t dh,uint64_t nl,uint64_t nh,int opc,uint64_t*ol,uint64_t*oh){ uint8_t st[16], t[16]; uint64_t s0, s1; if(opc<=1){ s0=dl^nl; s1=dh^nh; } else { s0=nl; s1=nh; } for(int i=0;i<8;i++){ st[i]=(uint8_t)(s0>>(8*i)); st[8+i]=(uint8_t)(s1>>(8*i)); } if(opc==0){ for(int i=0;i<16;i++) st[i]=aessbox(st[i]); for(int c=0;c<4;c++) for(int row=0;row<4;row++) t[row+4*c]=st[row+4*((c+row)&3)]; memcpy(st,t,16); } else if(opc==1){ for(int i=0;i<16;i++) st[i]=aesinvsbox(st[i]); for(int c=0;c<4;c++) for(int row=0;row<4;row++) t[row+4*((c+row)&3)]=st[row+4*c]; memcpy(st,t,16); } else { for(int c=0;c<4;c++){ uint8_t a0=st[4*c], a1=st[4*c+1], a2=st[4*c+2], a3=st[4*c+3]; if(opc==2){ t[4*c]=(uint8_t)(aesgm(2,a0)^aesgm(3,a1)^a2^a3); t[4*c+1]=(uint8_t)(a0^aesgm(2,a1)^aesgm(3,a2)^a3); t[4*c+2]=(uint8_t)(a0^a1^aesgm(2,a2)^aesgm(3,a3)); t[4*c+3]=(uint8_t)(aesgm(3,a0)^a1^a2^aesgm(2,a3)); } else { t[4*c]=(uint8_t)(aesgm(0x0e,a0)^aesgm(0x0b,a1)^aesgm(0x0d,a2)^aesgm(0x09,a3)); t[4*c+1]=(uint8_t)(aesgm(0x09,a0)^aesgm(0x0e,a1)^aesgm(0x0b,a2)^aesgm(0x0d,a3)); t[4*c+2]=(uint8_t)(aesgm(0x0d,a0)^aesgm(0x09,a1)^aesgm(0x0e,a2)^aesgm(0x0b,a3)); t[4*c+3]=(uint8_t)(aesgm(0x0b,a0)^aesgm(0x0d,a1)^aesgm(0x09,a2)^aesgm(0x0e,a3)); } } memcpy(st,t,16); } uint64_t lo=0, hi=0; for(int i=0;i<8;i++){ lo|=(uint64_t)st[i]<<(8*i); hi|=(uint64_t)st[8+i]<<(8*i); } *ol=lo; *oh=hi; }");

        if (OutDirMode)
        {
            int chunkIndex = 0, written = 0;
            string prefix = sb.ToString();
            for (int baseIdx = 0; baseIdx < trs.Count; baseIdx += SplitTake)
            {
                int cn = Math.Min(SplitTake, trs.Count - baseIdx);
                if (cn <= 0) break;
                StringBuilder csb = new StringBuilder(prefix);
                for (int i = 0; i < cn; i++) EmitOneFunction(csb, trs[baseIdx + i], i);
                StringBuilder can = new StringBuilder(), cfn = new StringBuilder();
                for (int i = 0; i < cn; i++) { if (i > 0) { can.Append(","); cfn.Append(","); } can.Append(Hex(trs[baseIdx + i].addr)); cfn.Append("f" + i); }
                csb.AppendLine("static const uint64_t arm_addrs[" + cn + "] = {" + can.ToString() + "};");
                csb.AppendLine("static arm_fn_t arm_fns[" + cn + "] = {" + cfn.ToString() + "};");
                csb.AppendLine("__attribute__((constructor)) static void arm_chunk_register(void){ arm_register_batch(arm_addrs, arm_fns, " + cn + "); }");
                string fp = Path.Combine(OutDir, "chunk_" + chunkIndex.ToString("D4") + ".c");
                File.WriteAllText(fp, csb.ToString());
                chunkIndex++; written += cn;
            }
            Console.WriteLine("OUTDIR: " + chunkIndex + " chunks escritos en " + OutDir + " (" + written + " funciones)");
            return;
        }
        for (int idx = 0; idx < trs.Count; idx++)
        {
            Tr tr = trs[idx];
            EmitOneFunction(sb, tr, idx);
            emitted++;
            if (!RealMode)
            {
                Interp ip = new Interp();
                StringBuilder tests = new StringBuilder();
                ulong S = unchecked(((ulong)(idx + 1)) * 0x9E3779B97F4A7C15UL);
                for (int v = 0; v < 4; v++)
                {
                    ulong[] a = new ulong[9];
                    for (int k = 0; k < 9; k++) { unchecked { S = S * 6364136223846793005UL + 1442695040888963407UL; } a[k] = S; }
                    ip.x = new ulong[32]; ip.sp = 0; ip.tp = 0; ip.fl = 0; ip.writes.Clear(); ip.digest = 0; ip.vl = new ulong[32]; ip.vh = new ulong[32];
                    for (int k = 0; k < 9; k++) ip.x[k] = a[k];
                    bool trc = Environment.GetEnvironmentVariable("TRACE_F") == idx.ToString();
                    if (trc && v == 0) { File.WriteAllText(@"C:\Users\Nixer\AppData\Local\Temp\opencode\spike\trace_interp2.txt", ""); Interp.Trace = true; }
                    bool broke; ulong res = ip.Run(tr.ins, out broke);
                    Interp.Trace = false;
                    if (broke) { skippedBroke++; continue; }
                    tests.AppendLine(string.Format("  for(int vi=0;vi<8;vi++){{g_val[vi]=0;g_vah[vi]=0;}} gDigest=0; gWN=0; g_sp=0; g_tp=0; {{ uint64_t r=f{0}({1},{2},{3},{4},{5},{6},{7},{8},{9}); if(r=={10} && gDigest=={11}) OK++; else {{ FAIL++; printf(\"FAIL f{0} v{12}: r=%llx d=%llx\\n\", (unsigned long long)r, (unsigned long long)gDigest); }} }}",
                        idx, Hex(a[0]), Hex(a[1]), Hex(a[2]), Hex(a[3]), Hex(a[4]), Hex(a[5]), Hex(a[6]), Hex(a[7]), Hex(a[8]), Hex(res), Hex(ip.digest), v));
                }
                sb.AppendLine("static void test_f" + idx + "(void){");
                sb.Append(tests.ToString());
                sb.AppendLine("}");
            }
        }
        if (RealMode)
        {
            if (SplitChunkMode)
            {
                if (emitted > 0)
                {
                    StringBuilder can = new StringBuilder(), cfn = new StringBuilder();
                    for (int i = 0; i < emitted; i++) { if (i > 0) { can.Append(","); cfn.Append(","); } can.Append(Hex(trs[i].addr)); cfn.Append("f" + i); }
                    sb.AppendLine("static const uint64_t arm_addrs[" + emitted + "] = {" + can.ToString() + "};");
                    sb.AppendLine("static arm_fn_t arm_fns[" + emitted + "] = {" + cfn.ToString() + "};");
                    sb.AppendLine("__attribute__((constructor)) static void arm_chunk_register(void){ arm_register_batch(arm_addrs, arm_fns, " + emitted + "); }");
                }
            }
            else
            {
            sb.AppendLine("typedef uint64_t (*arm_fn_t)(uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t);");
            if (emitted > 0)
            {
                StringBuilder an = new StringBuilder(), fn = new StringBuilder();
                for (int i = 0; i < emitted; i++) { if (i > 0) { an.Append(","); fn.Append(","); } an.Append(Hex(trs[i].addr)); fn.Append("f" + i); }
                sb.AppendLine("static const uint64_t arm_addrs[" + emitted + "] = {" + an.ToString() + "};");
                sb.AppendLine("static arm_fn_t arm_fns[" + emitted + "] = {" + fn.ToString() + "};");
                sb.AppendLine("static const int arm_count = " + emitted + ";");
            }
            else
            {
                sb.AppendLine("static const uint64_t arm_addrs[1] = {0}; static arm_fn_t arm_fns[1] = {0}; static const int arm_count = 0;");
            }
            sb.AppendLine("static int arm_lookup(uint64_t a){ int lo=0, hi=arm_count-1; while(lo<=hi){ int mid=lo+((hi-lo)>>1); uint64_t v=arm_addrs[mid]; if(v==a) return mid; if(v<a) lo=mid+1; else hi=mid-1; } return -1; }");
            sb.AppendLine("static uint64_t call_arm(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7, uint64_t a8" + VecArgsDecl() + ") {");
            sb.AppendLine("  uint64_t va_l[8]={vl0,vl1,vl2,vl3,vl4,vl5,vl6,vl7}, va_h[8]={vh0,vh1,vh2,vh3,vh4,vh5,vh6,vh7};");
            sb.AppendLine("  for(int i=0;i<8;i++){ g_val[i]=va_l[i]; g_vah[i]=va_h[i]; }");
            sb.AppendLine("  g_r1=g_r2=g_r3=g_r4=g_r5=g_r6=g_r7=0; g_v0l=g_v0h=g_v1l=g_v1h=g_v2l=g_v2h=g_v3l=g_v3h=0;");
            sb.AppendLine("  int ai = arm_lookup(addr);");
            sb.AppendLine("  if (ai >= 0) return arm_fns[ai](a0,a1,a2,a3,a4,a5,a6,a7,a8);");
            sb.AppendLine("  { uint64_t rr[9]={a0,a1,a2,a3,a4,a5,a6,a7,a8}; uint64_t ret=ext_dispatch(addr, rr, va_l, va_h);");
            sb.AppendLine("    g_r1=rr[1]; g_r2=rr[2]; g_r3=rr[3]; g_r4=rr[4]; g_r5=rr[5]; g_r6=rr[6]; g_r7=rr[7];");
            sb.AppendLine("    g_v0l=va_l[0]; g_v0h=va_h[0]; g_v1l=va_l[1]; g_v1h=va_h[1]; g_v2l=va_l[2]; g_v2h=va_h[2]; g_v3l=va_l[3]; g_v3h=va_h[3];");
            sb.AppendLine("    return ret; }");
            sb.AppendLine("}");
            sb.AppendLine("uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7) { return call_arm(addr,a0,a1,a2,a3,a4,a5,a6,a7,0, 0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0); }");
            sb.AppendLine("uint64_t rt_get_sp(void){ return g_sp; }");
            sb.AppendLine("void rt_set_sp(uint64_t v){ g_sp = v; }");
            sb.AppendLine("uint64_t rt_get_tp(void){ return g_tp; }");
            sb.AppendLine("void rt_set_tp(uint64_t v){ g_tp = v; }");
            sb.AppendLine("int main(int argc, char **argv) {");
            sb.AppendLine("  if (argc < 3) { printf(\"uso: exe libUE4.so addr [a0..a7]\\n\"); return 1; }");
            sb.AppendLine("  if (rt_load(argv[1]) != 0) { printf(\"fallo load\\n\"); return 2; }");
            sb.AppendLine("  g_sp = g_memSize & ~15ull;");
            sb.AppendLine("  g_tp = g_tlsBase;");
            sb.AppendLine("  uint64_t addr = strtoull(argv[2], 0, 16), a[8] = {0};");
            sb.AppendLine("  for (int i = 0; i < 8 && i + 3 < argc; i++) a[i] = strtoull(argv[i+3], 0, 16);");
            sb.AppendLine("  uint64_t r = call_arm(addr, a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],0, 0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0);");
            sb.AppendLine("  printf(\"ret=0x%llx\\n\", (unsigned long long)r);");
            sb.AppendLine("  printf(\"sp=0x%llx\\n\", (unsigned long long)g_sp);");
            sb.AppendLine("  printf(\"r1=0x%llx r2=0x%llx r3=0x%llx r4=0x%llx\\n\", (unsigned long long)g_r1, (unsigned long long)g_r2, (unsigned long long)g_r3, (unsigned long long)g_r4);");
            sb.AppendLine("  if (argc > 11) { uint64_t pa = strtoull(argv[11], 0, 16), pv = 0; for (int i = 0; i < 8; i++) pv |= ((uint64_t)rbyte(pa + i)) << (8*i); printf(\"peek=0x%llx\\n\", (unsigned long long)pv); }");
            sb.AppendLine("  return 0;");
            sb.AppendLine("}");
            }
        }
        else
        {
            sb.AppendLine("int main(void){");
            for (int i = 0; i < emitted; i++) sb.AppendLine("  test_f" + i + "();");
            sb.AppendLine("  printf(\"ArmScan6: " + emitted + " funciones traducidas | OK=%d FAIL=%d\\n\", OK, FAIL);");
            sb.AppendLine("  return FAIL ? 1 : 0;");
            sb.AppendLine("}");
        }
        File.WriteAllText(outC, sb.ToString());

        Console.WriteLine("FUNC definidas: " + funcs.Count);
        Console.WriteLine("ACEPTADAS por ArmScan6: " + accepted + " (con llamadas: " + withCalls + ", con ramas: " + withBranches + ")");
        Console.WriteLine("emitidas al C: " + emitted + " (tests omitidos por limite de pasos: " + skippedBroke + ")");
        Console.WriteLine("motivos de rechazo (top):");
        List<KeyValuePair<string, int>> wl = new List<KeyValuePair<string, int>>(why);
        wl.Sort(delegate (KeyValuePair<string, int> x, KeyValuePair<string, int> y) { return y.Value.CompareTo(x.Value); });
        for (int i = 0; i < wl.Count && i < 10; i++) Console.WriteLine("  " + wl[i].Value + "  " + wl[i].Key);
        Console.WriteLine("TOP opcodes no soportados (grupo 12b, ejemplo):");
        List<KeyValuePair<string, int>> ul = new List<KeyValuePair<string, int>>(diagUnsup);
        ul.Sort(delegate (KeyValuePair<string, int> x, KeyValuePair<string, int> y) { return y.Value.CompareTo(x.Value); });
        for (int i = 0; i < ul.Count && i < 45; i++) Console.WriteLine("  " + ul[i].Value + "  g=" + ul[i].Key + "  ex=" + diagUnsupEx[ul[i].Key] + "  ctx=" + (diagUnsupFn.ContainsKey(ul[i].Key) ? diagUnsupFn[ul[i].Key] : "-"));
        Console.WriteLine("TOP lee-no-def (op:reg, ejemplo, ctx):");
        List<KeyValuePair<string, int>> ll = new List<KeyValuePair<string, int>>(diagLee);
        ll.Sort(delegate (KeyValuePair<string, int> x, KeyValuePair<string, int> y) { return y.Value.CompareTo(x.Value); });
        for (int i = 0; i < ll.Count && i < 18; i++) Console.WriteLine("  " + ll[i].Value + "  " + ll[i].Key + "  ex=" + diagLeeEx[ll[i].Key] + "  ctx=" + diagLeeCtx[ll[i].Key]);
        Console.WriteLine("TOP ultimas instr. en no-ret (grupo 12b, ejemplo):");
        List<KeyValuePair<string, int>> nl = new List<KeyValuePair<string, int>>(diagNoRet);
        nl.Sort(delegate (KeyValuePair<string, int> x, KeyValuePair<string, int> y) { return y.Value.CompareTo(x.Value); });
        for (int i = 0; i < nl.Count && i < 12; i++) Console.WriteLine("  " + nl[i].Value + "  g=" + nl[i].Key + "  ex=" + diagNoRetEx[nl[i].Key] + "  ctx=" + (diagNoRetFn.ContainsKey(nl[i].Key) ? diagNoRetFn[nl[i].Key] : "-"));
    }
}
