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

shader(GL_VERTEX_SHADER, "#version 310 es\nvoid main(){vec2 c=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(c*2.-1.,0.,1.);}");
shader(GL_FRAGMENT_SHADER, "#version 310 es\nlayout(location=0) out highp vec4 color; void main(){color=vec4(1.,0.,0.,0.5);}");
glLinkProgram(p);
GLint linked;
glGetProgramiv(p, GL_LINK_STATUS, &linked);
assert(linked);
glUseProgram(p);
const char *suffixes[]={"","EXT","OES"};
for (const char* suffix : suffixes) {
  auto proc=[&](const char* name){char symbol[100]; snprintf(symbol,sizeof symbol,"%s%s",name,suffix);return eglGetProcAddress(symbol);};
  auto enable = (void(*)(GLenum,GLuint)) proc("glEnablei");
  auto blend = (void(*)(GLuint,GLenum,GLenum,GLenum,GLenum))proc("glBlendFuncSeparatei");
  auto query = (GLboolean(*)(GLenum,GLuint)) proc("glIsEnabledi");
  assert(enable && blend && query);
  glDisable(GL_BLEND);
  glBlendFunc(GL_ONE, GL_ZERO);
  glClearColor(0,0,1,1);
  glClear(GL_COLOR_BUFFER_BIT);
  assert(glGetError()==GL_NO_ERROR);
  enable(GL_BLEND,0);
  auto err1=glGetError();
  blend(0,GL_SRC_ALPHA,GL_ONE_MINUS_SRC_ALPHA,GL_ZERO,GL_ONE);
  auto err2=glGetError();
  auto state=query(GL_BLEND,0);
  auto err3=glGetError();
  glDrawArrays(GL_TRIANGLES,0,3);
  GLubyte pixel[4]={};
  glReadPixels(1,1,1,1,GL_RGBA,GL_UNSIGNED_BYTE,pixel);
  printf("%s: errors %x %x %x enabled=%d RGBA=%d,%d,%d,%d\n",*suffix?suffix:"core",err1,err2,err3,state,pixel[0],pixel[1],pixel[2],pixel[3]);
  assert(glGetError()==GL_NO_ERROR);
}
}
