using System;
using System.IO;
using System.Text;
class SymAt {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        ulong target = Convert.ToUInt64(args[1], 16);
        ulong shoff = BitConverter.ToUInt64(b, 40);
        int shent = BitConverter.ToUInt16(b, 58), shnum = BitConverter.ToUInt16(b, 60), shstrndx = BitConverter.ToUInt16(b, 62);
        int stroff = (int)BitConverter.ToUInt64(b, (int)(shoff + (ulong)shstrndx * (ulong)shent) + 24);
        ulong dynsymOff = 0, dynsymSize = 0, dynsymEnt = 24, dynstrOff = 0;
        for (int i = 0; i < shnum; i++) {
            int o = (int)shoff + i * shent; int e = stroff + (int)BitConverter.ToUInt32(b, o); int q = e; while (b[q] != 0) q++;
            string name = Encoding.ASCII.GetString(b, e, q - e);
            if (name == ".dynsym") { dynsymOff = BitConverter.ToUInt64(b, o + 24); dynsymSize = BitConverter.ToUInt64(b, o + 32); dynsymEnt = BitConverter.ToUInt64(b, o + 56); }
            else if (name == ".dynstr") dynstrOff = BitConverter.ToUInt64(b, o + 24);
        }
        int n = (int)(dynsymSize / dynsymEnt);
        for (int i = 0; i < n; i++) {
            int o = (int)dynsymOff + i * (int)dynsymEnt;
            ulong val = BitConverter.ToUInt64(b, o + 8);
            if (val != target) continue;
            int so = (int)dynstrOff + BitConverter.ToInt32(b, o); int e = so; while (b[e] != 0) e++;
            Console.WriteLine("0x" + val.ToString("x") + " sz=" + BitConverter.ToUInt64(b, o + 16) + " " + Encoding.ASCII.GetString(b, so, e - so));
        }
    }
}
