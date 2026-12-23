using System;
using System.IO;
class FindX1 {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        int hdr = 0x20716b4;
        int cnt = BitConverter.ToInt32(b, hdr + 8);
        int shown = 0;
        for (int i = 0; i < cnt && shown < 12; i++) {
            int p = hdr + 12 + i * 8;
            long fde = hdr + BitConverter.ToInt32(b, p + 4);
            long loc = hdr + BitConverter.ToInt32(b, p);
            uint range = BitConverter.ToUInt32(b, (int)fde + 12);
            if (range < 8 || range > 32 || (range & 3) != 0) continue;
            int off = (int)(loc - 0x1000);
            bool writesX1 = false, hasRet = false, hasCall = false;
            for (int k = 0; k + 4 <= range; k += 4) {
                uint w = BitConverter.ToUInt32(b, off + k);
                if ((w & 0xFC000000u) == 0x94000000u || (w & 0xFC000000u) == 0x14000000u) hasCall = true;
                if (w == 0xD65F03C0u || w == 0xD65F0BFFu) hasRet = true;
                if ((w & 31) == 1) {
                    uint top = w & 0xFF000000u;
                    // ADD/SUB imm, MOVZ/MOVN/MOVK, ORR reg (mov), LDR immediate
                    if (top == 0x91000000u || top == 0xD1000000u || top == 0x11000000u || top == 0x51000000u ||
                        top == 0xD2800000u || top == 0x92800000u || top == 0xF2800000u || top == 0x52800000u || top == 0x12800000u ||
                        (w & 0x7FE00000u) == 0x2A000000u || (w & 0x7FE00000u) == 0x0A000000u)
                        writesX1 = true;
                }
            }
            if (writesX1 && hasRet && !hasCall) {
                Console.WriteLine("0x" + loc.ToString("x") + " size=" + range);
                shown++;
            }
        }
    }
}
