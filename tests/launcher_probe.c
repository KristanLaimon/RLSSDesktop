#include <stdio.h>
#include <stdlib.h>
#include <direct.h>

int main(int argc, char **argv)
{
  char cwd[4096];
  if (argc != 2 || !_getcwd(cwd, sizeof cwd)) return 2;
  const char *names[] = {"SSL_CERT_FILE", "LUNARIA_GUEST_LIBC", "LUNARIA_GL_BATCH", "LUNARIA_A64_FASTMEM",
                         "LUNARIA_SIDESWIPE_ASTC", "LUNARIA_COMPOSITOR", "LUNARIA_RESIZE_MODE", "LUNARIA_LOCALE",
                         "LUNARIA_TIMEZONE", "LUNARIA_SHOW_FPS", "LUNARIA_EPIC_BROWSER",
                         "LUNARIA_EPIC_RETURN", "LUNARIA_TIMER_1MS"};
  printf("cwd=%s\napk=%s\n", cwd, argv[1]);
  for (unsigned i = 0; i < sizeof names / sizeof names[0]; ++i) {
    const char *value = getenv(names[i]);
    if (!value) return 3;
    printf("%s=%s\n", names[i], value);
  }
  return 37;
}
