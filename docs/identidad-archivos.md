## Progress: file identity on Windows

Device and inode comparison with `stat` confused directories with `base.apk` on Windows. The fix in `src` uses the native file identity and avoids entering the symlink resolver from the inverse mapping. A test with the real Windows file code verified that it distinguishes two files and a directory, and that it recognizes a hard link to the same file.

The executable rebuilt with the fix confirmed that the game's paths map to `/data/data/com.Psyonix.RL2D/files` and `/storage/emulated/0/Android/data/com.Psyonix.RL2D/files`. The `0xC0000005` close continues with `LUNARIA_GUEST_LIBC=0` and `LUNARIA_A64_FASTMEM=0`; it is not yet a playable configuration. In an earlier test with a temporary diagnostic modification, UE4 reached TaskGraph thread creation before the close. The fixed build and test were recorded in `lunaria-build.log` and `sideswipe-corrected.log`.

Under GDB the process got further: it mounted `pakchunk0-Android_ASTC.pak`, initialized OpenGL ES and showed the **Unsupported Texture Format** dialog: ASTC content, advertised ETC2/DXT support. The `sideswipe-gdb.log` log documents the dialog. The graphics bridge will have to provide real ASTC support for this APK; advertising the extension without decoding the textures is not enough. The cause of the close observed outside GDB remains unidentified.
