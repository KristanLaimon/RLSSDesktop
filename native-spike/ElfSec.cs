using System;
using System.IO;
using System.Text;
class ElfSec {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        ulong shoff = BitConverter.ToUInt64(b, 40);
        int shent = BitConverter.ToUInt16(b, 58), shnum = BitConverter.ToUInt16(b, 60), shstrndx = BitConverter.ToUInt16(b, 62);
        ulong stroff = BitConverter.ToUInt64(b, (int)(shoff + (ulong)shstrndx * (ulong)shent) + 24);
        for (int i = 0; i < shnum; i++) {
            int o = (int)shoff + i * shent;
            string name = "";
            for (int k = (int)stroff + BitConverter.ToInt32(b, o); b[k] != 0; k++) name += (char)b[k];
            if (name == ".plt" || name == ".plt.sec" || name == ".plt.got" || name == ".got" || name == ".got.plt" || name == ".text") {
                Console.WriteLine(name + " addr=0x" + BitConverter.ToUInt64(b, o + 16).ToString("x") + " off=0x" + BitConverter.ToUInt64(b, o + 24).ToString("x") + " size=0x" + BitConverter.ToUInt64(b, o + 32).ToString("x") + " entsize=" + BitConverter.ToUInt64(b, o + 56));
            }
        }
    }
}
