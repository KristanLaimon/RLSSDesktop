using System;
using System.Collections.Generic;
using System.IO;
class FindCallers {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        ulong target = Convert.ToUInt64(args[1], 16);
        int hdr = 0x20716b4, cnt = BitConverter.ToInt32(b, hdr + 8);
        var starts = new List<ulong>();
        var sizes = new Dictionary<ulong, int>();
        for (int i = 0; i < cnt; i++) {
            int p = hdr + 12 + i * 8;
            long fde = hdr + BitConverter.ToInt32(b, p + 4);
            long loc = hdr + BitConverter.ToInt32(b, p);
            uint range = BitConverter.ToUInt32(b, (int)fde + 12);
            starts.Add((ulong)loc); sizes[(ulong)loc] = (int)range;
        }
        int shown = 0;
        for (ulong a = 0x2d90000; a < 0x2d90000 + 0x4392568 && shown < 60; a += 4) {
            uint w = BitConverter.ToUInt32(b, (int)(a - 0x1000));
            if ((w & 0xFC000000u) == 0x94000000u) {
                int imm = (int)(w & 0x03FFFFFFu);
                if ((imm & 0x02000000) != 0) imm |= unchecked((int)0xFC000000);
                long tgt = (long)a + ((long)imm << 2);
                if ((ulong)tgt == target) {
                    int idx = starts.BinarySearch(a);
                    int fi = idx;
                    if (idx < 0) fi = ~idx - 1;
                    if (fi < 0) continue;
                    ulong fs = starts[fi];
                    int fsz = sizes[fs];
                    if (a < fs + (ulong)fsz) {
                        Console.WriteLine("caller 0x" + fs.ToString("x") + " size=" + fsz + " bl@+" + (a - fs));
                        shown++;
                    }
                }
            }
        }
    }
}
