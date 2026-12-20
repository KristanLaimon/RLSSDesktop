#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <stdio.h>

/* Android's libcurl checks priority data alongside read/write readiness. */
enum { ANDROID_IN = 1, ANDROID_PRI = 2, ANDROID_OUT = 4, ANDROID_WRNORM = 0x100 };
static int poll_guest(int fd, uint16_t events, int timeout_ms)
{
  struct { int32_t fd; uint16_t events, revents; } guest = {fd, events, 0};
  struct pollfd host;
  uint16_t requested;
  luna_poll_load_android(&host, &guest, 1, &requested);
  int ready = luna_socket_poll(&host, 1, timeout_ms);
  if (ready < 0) {
    perror("poll");
    return -1;
  }
  luna_poll_store_android(&guest, &host, 1, &requested);
  assert(ready == (guest.revents != 0));
  return guest.revents;
}

static void test_pipe_poll(void)
{
  int pipe_fds[2];
  assert(luna_os_pipe_open(pipe_fds, 1, 1) == 0);
  assert(poll_guest(pipe_fds[0], ANDROID_IN, 0) == 0);
  assert(poll_guest(pipe_fds[1], ANDROID_OUT, 0) == ANDROID_OUT);

  int reader = luna_fd_dup(pipe_fds[0], 0, 1);
  assert(reader >= 0);
  assert(luna_fd_close(pipe_fds[0]) == 0);
  assert(luna_fd_write(pipe_fds[1], "p", 1) == 1);
  assert(poll_guest(reader, ANDROID_IN, 0) == ANDROID_IN);
  char data;
  assert(luna_fd_read(reader, &data, 1) == 1 && data == 'p');
  assert(poll_guest(reader, ANDROID_IN, 0) == 0);
  assert(luna_fd_close(pipe_fds[1]) == 0);
  struct pollfd closed = luna_pollfd_make(reader, POLLIN);
  assert(luna_socket_poll(&closed, 1, 0) == 1 && (closed.revents & POLLHUP));
  assert(luna_fd_close(reader) == 0);
}

int main(void)
{
  WSADATA winsock;
  assert(WSAStartup(MAKEWORD(2, 2), &winsock) == 0);
  int pair[2];
  assert(luna_socket_pair(AF_UNIX, SOCK_STREAM, 0, pair) == 0);
  const int writing = ANDROID_OUT | ANDROID_WRNORM;
  if (poll_guest(pair[0], writing | ANDROID_PRI, 1000) != writing) return 1;
  assert(poll_guest(pair[0], ANDROID_IN | ANDROID_PRI, 0) == 0);
  assert(luna_socket_send(pair[1], "a", 1, 0) == 1);
  assert(poll_guest(pair[0], ANDROID_IN | ANDROID_PRI, 1000) == ANDROID_IN);
  char data;
  assert(luna_socket_recv(pair[0], &data, 1, 0) == 1 && data == 'a');
  assert(luna_socket_send(pair[1], "b", 1, MSG_OOB) == 1);
  assert(poll_guest(pair[0], ANDROID_PRI, 1000) == ANDROID_PRI);
  assert(luna_fd_close(pair[0]) == 0);
  assert(luna_fd_close(pair[1]) == 0);
  test_pipe_poll();
  assert(WSACleanup() == 0);
  puts("Android write, read and priority events passed with Winsock loopback");
}
