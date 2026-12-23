using System;
using System.Collections.Generic;
using System.IO;
class FindChain {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        int hdr = 0x20716b4;
        int cnt = BitConverter.ToInt32(b, hdr + 8);
        var bs = new List<ulong>();
        var bsSize = new Dictionary<ulong, int>();
        int shown = 0;
        for (int i = 0; i < cnt && shown < 5; i++) {
            int p = hdr + 12 + i * 8;
            long fde = hdr + BitConverter.ToInt32(b, p + 4);
            long loc = hdr + BitConverter.ToInt32(b, p);
            uint range = BitConverter.ToUInt32(b, (int)fde + 12);
            if (range < 8 || range > 64 || (range & 3) != 0) continue;
            int off = (int)(loc - 0x1000);
            bool setX1 = false, hasRet = false, hasCall = false;
            ulong immv = 0;
            for (int k = 0; k + 4 <= range; k += 4) {
                uint w = BitConverter.ToUInt32(b, off + k);
                if ((w & 0xFC000000u) == 0x94000000u) hasCall = true;
                if (w == 0xD65F03C0u) hasRet = true;
                // movz x1, #imm  (sf=1, hw=0, imm!=0)
                if ((w & 0xFFE0001Fu) == 0xD2800001u && ((w >> 5) & 0xFFFF) != 0 && ((w >> 21) & 3) == 0) { setX1 = true; immv = (w >> 5) & 0xFFFF; }
                // movz w1, #imm
                if ((w & 0xFFE0001Fu) == 0x52800001u && ((w >> 5) & 0xFFFF) != 0 && ((w >> 21) & 3) == 0) { setX1 = true; immv = (w >> 5) & 0xFFFF; }
            }
            if (setX1 && hasRet && !hasCall) {
                Console.WriteLine("B 0x" + loc.ToString("x") + " size=" + range + " x1imm=0x" + immv.ToString("x"));
                bs.Add((ulong)loc); bsSize[(ulong)loc] = (int)range;
                shown++;
            }
        }
        // ahora buscar callers pequenos que hagan bl a alguna B
        int cshown = 0;
        for (int i = 0; i < cnt && cshown < 8; i++) {
            int p = hdr + 12 + i * 8;
            long fde = hdr + BitConverter.ToInt32(b, p + 4);
            long loc = hdr + BitConverter.ToInt32(b, p);
            uint range = BitConverter.ToUInt32(b, (int)fde + 12);
            if (range < 8 || range > 48 || (range & 3) != 0) continue;
            int off = (int)(loc - 0x1000);
            for (int k = 0; k + 4 <= range; k += 4) {
                uint w = BitConverter.ToUInt32(b, off + k);
                if ((w & 0xFC000000u) == 0x94000000u) {
                    int imm = (int)(w & 0x03FFFFFFu);
                    if ((imm & 0x02000000) != 0) imm |= unchecked((int)0xFC000000);
                    long tgt = (long)loc + k + ((long)imm << 2);
                    if (bs.Contains((ulong)tgt)) {
                        Console.WriteLine("C 0x" + loc.ToString("x") + " size=" + range + " bl@+" + k + " -> 0x" + tgt.ToString("x"));
                        cshown++;
                        break;
                    }
                }
            }
        }
    }
}
