using System;
using System.Collections.Generic;
using System.IO;
class ScanCalls {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        int hdr = 0x20716b4;
        int cnt = BitConverter.ToInt32(b, hdr + 8);
        var size = new Dictionary<ulong, int>();
        var list = new List<ulong>[5];
        for (int i = 0; i < 5; i++) list[i] = new List<ulong>();
        for (int i = 0; i < cnt; i++) {
            int p = hdr + 12 + i * 8;
            long fde = hdr + BitConverter.ToInt32(b, p + 4);
            long loc = hdr + BitConverter.ToInt32(b, p);
            uint range = BitConverter.ToUInt32(b, (int)fde + 12);
            size[(ulong)loc] = (int)range;
            if (range <= 64) list[0].Add((ulong)loc);
            else if (range <= 96) list[1].Add((ulong)loc);
            else if (range <= 160) list[2].Add((ulong)loc);
            else if (range <= 400) list[3].Add((ulong)loc);
        }
        Console.WriteLine("small counts: " + list[0].Count + "," + list[1].Count + "," + list[2].Count + "," + list[3].Count);
        int shown = 0;
        int[] lim = new int[] { 64, 96, 160, 96 };
        for (int li = 0; li < 4 && shown < 40; li++) {
            foreach (ulong a in list[li]) {
                int sz = size[a];
                for (int off = 0; off + 4 <= sz; off += 4) {
                    uint w = BitConverter.ToUInt32(b, (int)(a - 0x1000) + off);
                    if ((w & 0xFC000000u) == 0x94000000u) {
                        int imm = (int)(w & 0x03FFFFFFu);
                        if ((imm & 0x02000000) != 0) imm |= unchecked((int)0xFC000000);
                        long tgt = (long)a + (long)off + ((long)imm << 2);
                        int tsz;
                        if (tgt != (long)a && size.TryGetValue((ulong)tgt, out tsz) && tsz <= 160) {
                            Console.WriteLine("CALL 0x" + a.ToString("x") + " size=" + sz + " bl@+" + off + " -> 0x" + ((ulong)tgt).ToString("x") + " size=" + tsz);
                            shown++;
                            if (shown >= 40) break;
                        }
                    }
                }
                if (shown >= 40) break;
            }
        }
    }
}
