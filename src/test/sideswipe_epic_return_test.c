#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "luna_epic_browser.h"

static int failures;

static void check(bool ok, const char *message)
{
  if (!ok) {
    fprintf(stderr, "FAIL: %s\n", message);
    ++failures;
  }
}

static bool association_exists(const wchar_t *name)
{
  wchar_t path[96];
  swprintf(path, 96, L"Software\\Classes\\%ls", name);
  HKEY key;
  if (RegOpenKeyExW(HKEY_CURRENT_USER, path, 0, KEY_READ, &key) != ERROR_SUCCESS) return false;
  RegCloseKey(key);
  return true;
}

static bool remove_association(const wchar_t *name)
{
  wchar_t path[96];
  if (swprintf(path, 96, L"Software\\Classes\\%ls", name) < 0) return false;
  return RegDeleteTreeW(HKEY_CURRENT_USER, path) == ERROR_SUCCESS;
}

static bool write_association(const wchar_t *name, const wchar_t *title, const wchar_t *command)
{
  wchar_t path[96], sub[160];
  HKEY key;
  if (swprintf(path, 96, L"Software\\Classes\\%ls", name) < 0) return false;
  if (RegCreateKeyExW(HKEY_CURRENT_USER, path, 0, NULL, 0, KEY_READ | KEY_WRITE, NULL, &key, NULL) != ERROR_SUCCESS)
    return false;
  LSTATUS status = RegSetValueExW(key, NULL, 0, REG_SZ, (const BYTE *)title,
                                  (DWORD)((wcslen(title) + 1) * sizeof(wchar_t)));
  RegCloseKey(key);
  if (status != ERROR_SUCCESS) return false;
  if (swprintf(sub, 160, L"%ls\\shell\\open\\command", path) < 0) return false;
  if (RegCreateKeyExW(HKEY_CURRENT_USER, sub, 0, NULL, 0, KEY_READ | KEY_WRITE, NULL, &key, NULL) != ERROR_SUCCESS)
    return false;
  status = RegSetValueExW(key, NULL, 0, REG_SZ, (const BYTE *)command,
                          (DWORD)((wcslen(command) + 1) * sizeof(wchar_t)));
  RegCloseKey(key);
  return status == ERROR_SUCCESS;
}

int main(void)
{
  wchar_t module[MAX_PATH], helper[MAX_PATH], scheme_wide[64];
  char scheme[64];
  if (!GetModuleFileNameW(NULL, module, MAX_PATH)) return 2;
  wchar_t *slash = wcsrchr(module, L'\\');
  if (!slash || swprintf(helper, MAX_PATH, L"%.*ls\\lunaria-epic-return.exe",
                         (int)(slash - module), module) < 0) return 2;
  HANDLE file = CreateFileW(helper, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
  if (file == INVALID_HANDLE_VALUE) return 2;
  CloseHandle(file);
  snprintf(scheme, sizeof scheme, "eos.%08lx%08lx%08lx%08lx",
           (unsigned long)GetCurrentProcessId(), (unsigned long)GetCurrentThreadId(),
           (unsigned long)GetTickCount(), (unsigned long)(ULONG_PTR)&failures);
  if (strlen(scheme) != 36 || !luna_epic_scheme_valid(scheme)) return 2;
  if (!MultiByteToWideChar(CP_UTF8, 0, scheme, -1, scheme_wide, 64)) return 2;

  remove_association(scheme_wide);
  check(write_association(scheme_wide, L"URL:RL Sideswipe (Lunaria)",
                          L"\"C:\\Old\\Runtime\\lunaria-epic-return.exe\" 4242 \"%1\""),
        "write stale association");
  check(association_exists(scheme_wide), "stale association created");
  check(luna_epic_return_begin(scheme), "begin reclaims stale association");
  check(association_exists(scheme_wide), "association registered after reclaim");
  luna_epic_return_end();
  check(!association_exists(scheme_wide), "association removed after end");

  check(write_association(scheme_wide, L"URL:Other App", L"\"C:\\Other\\other.exe\" \"%1\""),
        "write foreign association");
  check(!luna_epic_return_begin(scheme), "foreign association is not replaced");
  check(association_exists(scheme_wide), "foreign association kept");
  luna_epic_return_end();
  check(association_exists(scheme_wide), "foreign association survives end");
  remove_association(scheme_wide);

  check(luna_epic_return_begin(scheme), "begin registers association");
  check(association_exists(scheme_wide), "association exists after begin");
  luna_epic_return_end();
  check(!association_exists(scheme_wide), "association removed after end");

  DeleteFileW(helper);
  if (failures) return 1;
  puts("Epic protocol registration recovers stale associations and keeps foreign ones");
  return 0;
}
