/* Linux host implementation of the temporary Epic browser return. */
#define _GNU_SOURCE
#include "luna_epic_browser.h"
#include <errno.h>
#include <fcntl.h>
#include <poll.h>
#include <signal.h>
#include <spawn.h>
#include <stdlib.h>
#include <sys/wait.h>
#include <unistd.h>

extern char **environ;
static pid_t helper = -1;
static int input = -1;
static char protocol[37];
static char response[LUNA_EPIC_URI_MAX];
static size_t response_size;
static bool cleanup_registered;
static pid_t browser_opener = -1;

bool luna_os_open_https(const char *url)
{
  if (!url || strncasecmp(url, "https://", 8)) return false;
  if (browser_opener > 0 && waitpid(browser_opener, NULL, WNOHANG) == browser_opener)
    browser_opener = -1;
  if (browser_opener > 0) return false;
  char *const args[] = {"xdg-open", (char *)url, NULL};
  posix_spawn_file_actions_t actions;
  if (posix_spawn_file_actions_init(&actions)) return false;
  int error = posix_spawn_file_actions_addopen(&actions, STDOUT_FILENO, "/dev/null", O_WRONLY, 0);
  if (!error) error = posix_spawn_file_actions_addopen(&actions, STDERR_FILENO, "/dev/null", O_WRONLY, 0);
  if (!error) error = posix_spawn_file_actions_addclosefrom_np(&actions, 3);
  if (!error) error = posix_spawnp(&browser_opener, "xdg-open", &actions, NULL, args, environ);
  posix_spawn_file_actions_destroy(&actions);
  if (error) browser_opener = -1;
  return !error;
}

void luna_epic_return_end(void)
{
  if (input >= 0) close(input);
  input = -1;
  if (helper > 0) {
    kill(helper, SIGTERM);
    while (waitpid(helper, NULL, 0) < 0 && errno == EINTR) {}
  }
  helper = -1;
  protocol[0] = 0;
  memset(response, 0, sizeof response);
  response_size = 0;
}

bool luna_epic_return_begin(const char *scheme)
{
  if (!luna_epic_scheme_valid(scheme)) return false;
  if (helper > 0) return !strcmp(protocol, scheme);
  const char *script = getenv("LUNARIA_EPIC_HELPER");
  if (!script || !*script || access(script, R_OK)) return false;
  if (!cleanup_registered) {
    if (atexit(luna_epic_return_end)) return false;
    cleanup_registered = true;
  }
  int pipefd[2];
  if (pipe2(pipefd, O_CLOEXEC)) return false;
  posix_spawn_file_actions_t actions;
  if (posix_spawn_file_actions_init(&actions)) { close(pipefd[0]); close(pipefd[1]); return false; }
  int error = posix_spawn_file_actions_adddup2(&actions, pipefd[1], STDOUT_FILENO);
  if (!error) error = posix_spawn_file_actions_addclosefrom_np(&actions, 3);
  char *const args[] = {"python3", (char *)script, "server", (char *)scheme, NULL};
  if (!error) error = posix_spawnp(&helper, "python3", &actions, NULL, args, environ);
  posix_spawn_file_actions_destroy(&actions);
  close(pipefd[1]);
  if (error) { close(pipefd[0]); helper = -1; return false; }
  input = pipefd[0];
  struct pollfd pfd = {input, POLLIN, 0};
  char ready[6];
  if (poll(&pfd, 1, 35000) <= 0 || read(input, ready, sizeof ready) != sizeof ready ||
      memcmp(ready, "READY\n", sizeof ready)) {
    luna_epic_return_end();
    return false;
  }
  int flags = fcntl(input, F_GETFL);
  if (flags < 0 || fcntl(input, F_SETFL, flags | O_NONBLOCK)) { luna_epic_return_end(); return false; }
  memcpy(protocol, scheme, sizeof protocol);
  return true;
}

bool luna_epic_return_take(char *uri)
{
  if (browser_opener > 0 && waitpid(browser_opener, NULL, WNOHANG) == browser_opener)
    browser_opener = -1;
  if (input < 0 || !uri) return false;
  ssize_t n = read(input, response + response_size, sizeof response - 1 - response_size);
  if (n <= 0) {
    if (!n || (errno != EAGAIN && errno != EINTR)) luna_epic_return_end();
    return false;
  }
  response_size += (size_t)n;
  if (response[response_size - 1] != '\n') {
    if (response_size == sizeof response - 1) luna_epic_return_end();
    return false;
  }
  response[--response_size] = 0;
  bool valid = luna_epic_return_valid(protocol, response);
  if (valid) memcpy(uri, response, response_size + 1);
  luna_epic_return_end();
  return valid;
}
