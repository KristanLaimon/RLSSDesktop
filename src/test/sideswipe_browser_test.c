#include "luna_epic_browser.h"
#include <assert.h>
#include <stdio.h>

int main(void)
{
  const char *game = "com.Psyonix.RL2D";
  const char *login = "https://www.epicgames.com/activate?lang=es&foo=1%202";
  assert(luna_epic_browser_allowed(game, login));
  assert(luna_epic_browser_allowed(game, "HTTPS://EpicGames.com/activate"));
  assert(luna_epic_browser_allowed(game, "https://accounts.epicgames.com/login"));
  assert(!luna_epic_browser_allowed("different.app", login));
  assert(!luna_epic_browser_allowed(NULL, login));
  assert(!luna_epic_browser_allowed(game, NULL));
  const char *invalid[] = {
    "http://epicgames.com/activate", "file:///C:/Windows/", "javascript:void(0)",
    "https://epicgames.com.example.org/", "https://epicgames.com@example.org/",
    "https://epicgames.com:8000/", "https://epicgames.com\\@example.org/",
    "https://epicgames.com/\n", "https://epicgames.com/\"argument\""
  };
  for (size_t i = 0; i < sizeof invalid / sizeof invalid[0]; ++i)
    assert(!luna_epic_browser_allowed(game, invalid[i]));
  const char *scheme = "eos.0123456789abcdef0123456789abcdef";
  assert(luna_epic_return_valid(scheme, "eos.0123456789abcdef0123456789abcdef://test/?x=1&y=2"));
  assert(!luna_epic_return_valid(scheme, "eos.0123456789abcdef0123456789abcdee://test/"));
  assert(!luna_epic_return_valid(scheme, "eos.0123456789abcdef0123456789abcdef:"));
  assert(!luna_epic_return_valid(scheme, "eos.0123456789abcdef0123456789abcdef://test/\""));
  assert(!luna_epic_return_valid(scheme, "eos.0123456789abcdef0123456789abcdef://test/\n"));
  assert(!luna_epic_return_valid(scheme, login));
  assert(!luna_epic_scheme_valid("eos.fake"));
  assert(!luna_epic_scheme_valid("eos.0123456789abcdef0123456789abcde\\"));
  assert(!luna_epic_scheme_valid("https"));
  puts("Epic browser URLs and package boundaries passed");
}
