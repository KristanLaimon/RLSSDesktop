#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
#include <string.h>

int main(void)
{
  unsigned char first[64], second[64];
  int fd = luna_win_random_fd_open(O_RDONLY);
  assert(fd >= 0);
  luna_file_info first_info, second_info;
  assert(luna_file_fd_info(fd, &first_info) == 0);
  assert(luna_file_fd_info(fd, &second_info) == 0);
  assert((first_info.mode & 0170000) == 0020000);
  assert(first_info.device == second_info.device && first_info.inode == second_info.inode &&
         first_info.mode == second_info.mode && first_info.rdevice == second_info.rdevice);
  int copy = luna_fd_dup(fd, 0, 1);
  assert(copy >= 0 && copy != fd);
  assert((luna_fd_get_status(fd) & (O_WRONLY | O_RDWR)) == O_RDONLY);
  assert(luna_fd_nonblock(copy, 1) == 0);
  assert(luna_fd_get_status(fd) & LUNA_FILE_NONBLOCK);
  struct pollfd watched = { .fd = copy, .events = POLLIN };
  assert(luna_socket_poll(&watched, 1, 0) == 1 && (watched.revents & POLLIN));
  assert(luna_fd_read(fd, first, 0) == 0);
  assert(luna_fd_read(fd, first, sizeof first) == sizeof first);
  assert(luna_fd_close(fd) == 0);
  fd = luna_win_random_fd_open(O_RDWR);
  assert(fd >= 0);
  assert((luna_fd_get_status(fd) & (O_WRONLY | O_RDWR)) == O_RDWR);
  assert(luna_fd_write(fd, first, sizeof first) == sizeof first);
  assert(luna_fd_write(fd, NULL, 1) == -1 && errno == EFAULT);
  assert(luna_fd_write(fd, NULL, 0) == 0);
  assert(luna_fd_read(fd, second, sizeof second) == sizeof second);
  assert(luna_fd_read(fd, NULL, 1) == -1 && errno == EFAULT);
  assert(luna_fd_close(fd) == 0);
  assert(luna_fd_read(copy, second, sizeof second) == sizeof second);
  assert(memcmp(first, second, sizeof first) != 0);
  assert(luna_fd_write(copy, first, sizeof first) == -1 && errno == EBADF);
  assert(luna_fd_close(copy) == 0);
  fd = luna_win_random_fd_open(O_WRONLY);
  assert(fd >= 0);
  assert((luna_fd_get_status(fd) & (O_WRONLY | O_RDWR)) == O_WRONLY);
  assert(luna_fd_read(fd, first, sizeof first) == -1 && errno == EBADF);
  assert(luna_fd_write(fd, first, sizeof first) == sizeof first);
  assert(luna_fd_close(fd) == 0);
  puts("Windows random device reads and duplicated descriptors passed");
}
