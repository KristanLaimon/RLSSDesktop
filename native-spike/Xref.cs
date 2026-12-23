using System;
using System.Collections.Generic;
using System.IO;
class Xref {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        ulong target = Convert.ToUInt64(args[1], 16);
        // FDE list
        int hdr = 0x20716b4, cnt = BitConverter.ToInt32(b, hdr + 8);
        var fstarts = new List<ulong>(); var fsz = new Dictionary<ulong, int>();
        for (int i = 0; i < cnt; i++) {
            int p = hdr + 12 + i * 8;
            long fde = hdr + BitConverter.ToInt32(b, p + 4);
            long loc = hdr + BitConverter.ToInt32(b, p);
            uint range = BitConverter.ToUInt32(b, (int)fde + 12);
            fstarts.Add((ulong)loc); fsz[(ulong)loc] = (int)range;
        }
        ulong tpage = target & ~0xfffUL;
        ulong tlo = 0x2d90000, thi = 0x2d90000 + 0x4392568;
        ulong[] regAddr = new ulong[32]; bool[] regPage = new bool[32];
        int shown = 0;
        for (ulong pc = tlo; pc + 4 <= thi; pc += 4) {
            uint w = BitConverter.ToUInt32(b, (int)(pc - 0x1000));
            if ((w & 0x9F000000u) == 0x90000000u) {
                int rd = (int)(w & 31);
                long immlo = (w >> 29) & 3, immhi = (w >> 5) & 0x7FFFF;
                long imm = (immhi << 2) | immlo;
                if ((imm & 0x100000) != 0) imm |= unchecked((long)0xFFFFFFFFFFE00000UL);
                ulong page = (ulong)((long)(pc & ~0xfffUL) + (imm << 12)) & ~0xfffUL;
                regAddr[rd] = page; regPage[rd] = true;
            } else if ((w & 0xFF800000u) == 0x91000000u) {
                int rd = (int)(w & 31), rn = (int)((w >> 5) & 31);
                ulong imm12 = (w >> 10) & 0xFFF;
                if (regPage[rn]) { regAddr[rd] = regAddr[rn] + imm12; regPage[rd] = true; }
                else regPage[rd] = false;
            } else if ((w & 0xFF800000u) == 0xD1000000u) {
                int rd = (int)(w & 31), rn = (int)((w >> 5) & 31);
                ulong imm12 = (w >> 10) & 0xFFF;
                if (regAddr[rn] != 0) { regAddr[rd] = regAddr[rn] - imm12; regPage[rd] = true; }
                else regPage[rd] = false;
            } else if ((w & 0xFF800000u) == 0x91000000u) {
            } else {
                // stores: STRB/STRH/STR W/STR X (unsigned imm) and LDUR/STUR
                int rn = (int)((w >> 5) & 31);
                ulong ea = 0; bool addr = false; string kind = null;
                if ((w & 0xFFC00000u) == 0x39000000u) { ea = regAddr[rn] + ((w >> 10) & 0xFFF); addr = true; kind = "STRB"; }
                else if ((w & 0xFFC00000u) == 0xB9000000u) { ea = regAddr[rn] + (((w >> 10) & 0xFFF) * 4); addr = true; kind = "STRW"; }
                else if ((w & 0xFFC00000u) == 0xF9000000u) { ea = regAddr[rn] + (((w >> 10) & 0xFFF) * 8); addr = true; kind = "STRX"; }
                else if ((w & 0xFFE00C00u) == 0x38000000u) { int imm9 = (int)((w >> 12) & 0x1FF); if ((imm9 & 0x100) != 0) imm9 |= ~0x1FF; ea = regAddr[rn] + (ulong)(long)imm9; addr = true; kind = "STURB"; }
                else if ((w & 0xFFC00000u) == 0x39400000u || (w & 0xFFC00000u) == 0xB9400000u || (w & 0xFFC00000u) == 0xF9400000u) addr = false;
                if (addr && regPage[rn] && ea == target) {
                    int idx = fstarts.BinarySearch(pc); if (idx < 0) idx = ~idx - 1;
                    ulong fs = idx >= 0 ? fstarts[idx] : 0; int sz = idx >= 0 ? fsz[fs] : 0;
                    Console.WriteLine(kind + " @pc=0x" + pc.ToString("x") + " in func 0x" + fs.ToString("x") + " size=" + sz);
                    shown++;
                }
                // invalidate destination regs conservatively for normal non-adrp instructions
                if ((w & 0x9F000000u) != 0x90000000u && (w & 0xFF800000u) != 0x91000000u && (w & 0xFF800000u) != 0xD1000000u) {
                    // keep simple: don't invalidate (false xrefs possible)
                }
            }
        }
        Console.WriteLine("total=" + shown);
    }
}
