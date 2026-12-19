#include <EGL/egl.h>
#include <GLES3/gl31.h>
#include <cassert>
#include <cstdio>
int main()
{
  EGLDisplay display = eglGetDisplay(EGL_DEFAULT_DISPLAY);
  EGLint major, minor;
  assert(display != EGL_NO_DISPLAY && eglInitialize(display, &major, &minor));
  assert(eglBindAPI(EGL_OPENGL_ES_API));
  const EGLint config_attrs[] = {EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_RENDERABLE_TYPE,
                                 EGL_OPENGL_ES3_BIT, EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8,
                                 EGL_BLUE_SIZE, 8, EGL_ALPHA_SIZE, 8, EGL_NONE};
  EGLConfig config;
  EGLint count;
  assert(eglChooseConfig(display, config_attrs, &config, 1, &count) && count == 1);
  const EGLint surface_attrs[] = {EGL_WIDTH, 4, EGL_HEIGHT, 4, EGL_NONE};
  EGLSurface surface = eglCreatePbufferSurface(display, config, surface_attrs);
  const EGLint context_attrs[] = {EGL_CONTEXT_CLIENT_VERSION, 3, EGL_CONTEXT_MINOR_VERSION, 1, EGL_NONE};
  EGLContext context = eglCreateContext(display, config, EGL_NO_CONTEXT, context_attrs);
  assert(surface != EGL_NO_SURFACE && context != EGL_NO_CONTEXT);
  assert(eglMakeCurrent(display, surface, surface, context));
  std::printf("GLES renderer: %s\n", (const char *)glGetString(GL_RENDERER));

GLuint p=glCreateProgram();
auto shader=[&](GLenum type,const char* s){
  GLuint id=glCreateShader(type);
  glShaderSource(id,1,&s,nullptr);
  glCompileShader(id);
  char msg[1024]={}; glGetShaderInfoLog(id,1024,nullptr,msg); puts(msg);
  glAttachShader(p,id);
};

shader(GL_COMPUTE_SHADER,"#version 310 es\n#extension GL_EXT_texture_buffer : require\nlayout(rgba8,binding=0) writeonly uniform highp imageBuffer b;layout(local_size_x=1) in;void main(){imageStore(b,0,vec4(1));}");
glLinkProgram(p);
GLint linked;glGetProgramiv(p,GL_LINK_STATUS,&linked);char log[2048]={};glGetProgramInfoLog(p,2048,nullptr,log);puts(log);fflush(stdout);if(!linked)return 1;
glUseProgram(p);
GLuint t; glGenTextures(1,&t);glBindTexture(0x8c2a,t);
GLuint buf; glGenBuffers(1,&buf);glBindBuffer(0x8c2a,buf);glBufferData(0x8c2a,16,nullptr,GL_STATIC_DRAW);auto attach=(void(*)(GLenum,GLenum,GLuint,GLintptr,GLsizeiptr))eglGetProcAddress("glTexBufferRangeEXT");attach(0x8c2a,GL_RGBA8,buf,0,16);glBindImageTexture(0,t,0,GL_FALSE,0,GL_WRITE_ONLY,GL_RGBA8);printf("before draw %x\n",glGetError());fflush(stdout);
glDispatchCompute(1,1,1);glFinish();
glMemoryBarrier(GL_BUFFER_UPDATE_BARRIER_BIT);auto pixel=(unsigned char*)glMapBufferRange(0x8c2a,0,4,GL_MAP_READ_BIT);assert(pixel);for(int i=0;i<4;i++)assert(pixel[i]==255);assert(glUnmapBuffer(0x8c2a));assert(glGetError()==GL_NO_ERROR);puts("RGBA verified");
}
