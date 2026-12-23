#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>

#ifdef _WIN32
static DWORD WINAPI release_shader_cache(LPVOID handle)
{
  Sleep(50);
  assert(CloseHandle(handle));
  return 0;
}

static void test_shader_cache_rename(const char *dir)
{
  char cache[128], scan[128];
  assert(snprintf(cache, sizeof cache, "%s/ProgramBinaryCache", dir) < (int)sizeof cache);
  assert(snprintf(scan, sizeof scan, "%s/ProgramBinaryCache.scan", dir) < (int)sizeof scan);
  FILE *stream = luna_file_fopen(cache, "wb");
  assert(stream && fputs("cache", stream) >= 0 && luna_file_fclose(stream) == 0);

  HANDLE reader = CreateFileA(cache, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                              NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
  assert(reader != INVALID_HANDLE_VALUE);
  assert(!MoveFileExA(cache, scan, MOVEFILE_REPLACE_EXISTING));
  assert(GetLastError() == ERROR_SHARING_VIOLATION);
  HANDLE release = CreateThread(NULL, 0, release_shader_cache, reader, 0, NULL);
  assert(release);
  assert(luna_file_rename(cache, scan) == 0);
  assert(WaitForSingleObject(release, INFINITE) == WAIT_OBJECT_0);
  assert(CloseHandle(release));

  assert(luna_file_rename(scan, cache) == 0);
  stream = luna_file_fopen(cache, "rb");
  char contents[6];
  assert(stream && fgets(contents, sizeof contents, stream) && luna_file_fclose(stream) == 0);
  assert(strcmp(contents, "cache") == 0);
  assert(luna_file_unlink(cache) == 0);
}

static void test_long_save_path(const char *dir)
{
  char root[1024], parent[1024], storage[1024], scratch[1024], save[1024];
  char component[129];
  memset(component, 'a', sizeof component - 1);
  component[sizeof component - 1] = '\0';
  assert(luna_file_realpath(dir, root, sizeof root));
  assert(snprintf(parent, sizeof parent, "%s/%s", root, component) < (int)sizeof parent);
  assert(snprintf(storage, sizeof storage, "%s/%s", parent, component) < (int)sizeof storage);
  assert(snprintf(scratch, sizeof scratch, "%s/EosSaveData.tmp", storage) < (int)sizeof scratch);
  assert(snprintf(save, sizeof save, "%s/EosSaveData", storage) < (int)sizeof save);
  assert(strlen(save) > 260);
  assert(luna_file_mkdir(parent, 0700) == 0);
  assert(luna_file_mkdir(storage, 0700) == 0);

  FILE *f = luna_file_fopen(save, "wb");
  assert(f && fputs("old", f) >= 0 && fclose(f) == 0);
  f = luna_file_fopen(scratch, "wb");
  assert(f && fputs("new", f) >= 0 && fclose(f) == 0);
  assert(luna_file_rename(scratch, save) == 0);
  f = luna_file_fopen(save, "rb");
  char contents[4];
  assert(f && fgets(contents, sizeof contents, f) && fclose(f) == 0);
  assert(strcmp(contents, "new") == 0);

  assert(luna_file_unlink(save) == 0);
  assert(luna_file_unlinkat(LUNA_AT_FDCWD, storage, LUNA_AT_REMOVEDIR) == 0);
  assert(luna_file_unlinkat(LUNA_AT_FDCWD, parent, LUNA_AT_REMOVEDIR) == 0);
}
#endif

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

#ifdef _WIN32
  test_long_save_path(dir);
  test_shader_cache_rename(dir);
#endif

  assert(remove(link) == 0);
  assert(remove(file) == 0);
  assert(remove(other) == 0);
  assert(luna_file_unlinkat(LUNA_AT_FDCWD, dir, LUNA_AT_REMOVEDIR) == 0);
  puts("file identities distinguish the APK, directories, and hard links");
  return 0;
}
