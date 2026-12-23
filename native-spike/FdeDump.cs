using System;
using System.IO;
class FdeDump {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        int hdr = 0x20716b4;
        int cnt = BitConverter.ToInt32(b, hdr + 8);
        long textLo = 0x2d90000, textHi = 0x2d90000 + 0x4392568;
        int badFde = 0, outText = 0, zero = 0, pcMismatch = 0, dup = 0;
        long min = long.MaxValue, max = 0, sum = 0, maxSize = 0;
        ulong prev = 0; bool sorted = true;
        int[] hist = new int[10];
        for (int i = 0; i < cnt; i++) {
            int p = hdr + 12 + i * 8;
            long locRel = BitConverter.ToInt32(b, p);
            long fdeRel = BitConverter.ToInt32(b, p + 4);
            long loc = hdr + locRel;
            long fde = hdr + fdeRel;
            if (fde < 0 || fde + 16 > b.Length) { badFde++; continue; }
            uint range = BitConverter.ToUInt32(b, (int)fde + 12);
            int pcField = (int)fde + 8;
            long pcBeg = pcField + BitConverter.ToInt32(b, pcField);
            if (pcBeg != loc) pcMismatch++;
            if (loc < textLo || loc >= textHi) outText++;
            if (range == 0) zero++;
            if (i > 0 && loc < (long)prev) sorted = false;
            if (i > 0 && loc == (long)prev) dup++;
            prev = (ulong)loc;
            if (loc < min) min = loc;
            if (loc > max) max = loc;
            sum += range; if (range > maxSize) maxSize = range;
            if (range < 16) hist[0]++; else if (range < 32) hist[1]++; else if (range < 64) hist[2]++; else if (range < 128) hist[3]++;
            else if (range < 256) hist[4]++; else if (range < 512) hist[5]++; else if (range < 1024) hist[6]++; else if (range < 4096) hist[7]++;
            else if (range < 16384) hist[8]++; else hist[9]++;
        }
        Console.WriteLine("fde_count=" + cnt);
        Console.WriteLine("badFde=" + badFde + " outOfText=" + outText + " zeroRange=" + zero + " pcMismatch=" + pcMismatch + " dup=" + dup + " sorted=" + sorted);
        Console.WriteLine("min=0x" + min.ToString("x") + " max=0x" + max.ToString("x") + " sum=0x" + sum.ToString("x") + " maxSize=0x" + maxSize.ToString("x"));
        Console.WriteLine("hist <16,<32,<64,<128,<256,<512,<1K,<4K,<16K,>=16K: " + string.Join(",", hist));
    }
}
