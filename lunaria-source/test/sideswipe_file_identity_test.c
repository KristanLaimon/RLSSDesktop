#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <stdio.h>

int main(void)
{
  char dir[] = "sideswipe-identity-XXXXXX";
  char file[128], link[128], other[128];
  assert(luna_file_mkdtemp(dir));
  snprintf(file, sizeof file, "%s/file", dir);
  snprintf(link, sizeof link, "%s/link", dir);
  snprintf(other, sizeof other, "%s/other", dir);
  FILE *f = fopen(file, "wb");
  assert(f && fclose(f) == 0);
  f = fopen(other, "wb");
  assert(f && fclose(f) == 0);
  assert(luna_file_link(file, link) == 0);

  luna_file_info first, alias, second, directory;
  assert(luna_host_infoat(LUNA_AT_FDCWD, file, &first, 0) == 0);
  assert(luna_host_infoat(LUNA_AT_FDCWD, link, &alias, 0) == 0);
  assert(luna_host_infoat(LUNA_AT_FDCWD, other, &second, 0) == 0);
  assert(luna_host_infoat(LUNA_AT_FDCWD, dir, &directory, 0) == 0);
  assert(first.device == alias.device && first.inode == alias.inode);
  assert(first.device != second.device || first.inode != second.inode);
  assert(first.device != directory.device || first.inode != directory.inode);

  assert(remove(link) == 0);
  assert(remove(file) == 0);
  assert(remove(other) == 0);
  assert(luna_file_unlinkat(LUNA_AT_FDCWD, dir, LUNA_AT_REMOVEDIR) == 0);
  puts("file identities distinguish the APK, directories, and hard links");
  return 0;
}
