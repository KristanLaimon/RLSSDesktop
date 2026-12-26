#include "luna_rlssmap.h"
#include <cassert>
#include <cmath>

static bool near(float a, float b) { return std::fabs(a - b) < .02f; }

int main() {
  LunaMap map;
  const char *highline = "1200 700 620 600 330 32 350 585 250 190 90 170 190 90 1 480 465 240 22";
  assert(luna_parse_map(highline, map));
  assert(map.platforms.size() == 1);
  assert(near(map.world(map.ball_x, map.ball_y).x, 0));
  assert(near(map.world(map.ball_x, map.ball_y).z, 1257.2903f));
  const auto boundary = map.boundary();
  assert(near(boundary[0].x, 28.9032f));
  assert(near(boundary[1].z, 780.3871f));
  assert(near(boundary[4].z, 1604.129f));
  assert(near(boundary[7].z, 1950.9678f));
  assert(near(boundary[9].z, 1127.2258f));
  assert(near(boundary[0].x, boundary[12].x) && near(boundary[0].z, boundary[12].z));
  const auto platform = map.platform(map.platforms[0]);
  assert(near(platform[0].z, 576.6194f) && near(platform[2].z, 672.f));
  assert(platform[0].x < platform[1].x);
  assert(!luna_parse_map("1200 700 620 600 330 32 350 585 250 190 90 170 190 90 21", map));
  assert(!luna_parse_map("1200 700 620 600 330 32 350 585 250 900 90 170 190 90 0", map));
  assert(!luna_parse_map("1200 700 620 600 330 32 350 585 250 190 90 170 190 90 0 extra", map));
  assert(!luna_parse_map("1200 700 620 nan 330 32 350 585 250 190 90 170 190 90 0", map));
  assert(luna_parse_map(highline, map));
}
