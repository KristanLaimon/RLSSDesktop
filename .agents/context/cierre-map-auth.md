## Crash after loading Map_Auth

Windows logged the same invalid access at `libGLESv2.dll+0x30c022` in two runs with Direct3D 11. In `rl-dx.log`, GDB located the failure in `GL_DispatchCompute`. A test with ANGLE and GLES 3.1 reproduced the same null access when using `glTexBuffer` from GLES 3.2. The symbol exists, but the call returns `GL_INVALID_OPERATION` and leaves the texture without a buffer. The `glTexBufferEXT` and `glTexBufferRangeEXT` variants completed the computation and the RGBA pixel read. The bridge now chooses the function based on the current context's version and extensions.
