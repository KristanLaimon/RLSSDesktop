#include "luna_goal_badge.h"
#include "luna_goal_speed.h"
#include <cassert>
#include <cstring>
#include <cstdio>

int main() {
  assert(luna_goal_speed_enabled(nullptr));
  assert(luna_goal_speed_enabled("true"));
  assert(!luna_goal_speed_enabled("false"));
  LunaGoalSpeed goal_speed;
  unsigned displayed_speed = 999;
  assert(!goal_speed.value(1, 100, false, displayed_speed));
  goal_speed.sample(1, 3.f, 4.f, 100);
  assert(goal_speed.value(1, 101, false, displayed_speed) && displayed_speed == 18);
  assert(goal_speed.value(1, 101, true, displayed_speed) && displayed_speed == 11);
  goal_speed.scored(1, 10.f, 0.f, 200);
  goal_speed.sample(1, 0.f, 0.f, 300);
  assert(goal_speed.value(1, 301, false, displayed_speed) && displayed_speed == 36);
  assert(!goal_speed.value(1, 9000000300ull, false, displayed_speed));
  goal_speed.sample(2, 1.f, 0.f, 400);
  assert(!goal_speed.value(1, 401, false, displayed_speed));
  assert(goal_speed.value(2, 401, false, displayed_speed) && displayed_speed == 4);
  goal_speed.sample(2, NAN, 0.f, 500);
  assert(goal_speed.value(2, 501, false, displayed_speed) && displayed_speed == 4);
  goal_speed.sample(2, 0.f, 0.f, 600);
  assert(goal_speed.value(2, 601, false, displayed_speed) && displayed_speed == 4);
  char goal_badge[640];
  luna_goal_badge_format(goal_badge, sizeof goal_badge, 72, false, false);
  assert(std::strstr(goal_badge, "GOAL SPEED 72 km/h"));
  assert(std::strstr(goal_badge, "pointer-events:none"));
  luna_goal_badge_format(goal_badge, sizeof goal_badge, 45, true, true);
  assert(std::strstr(goal_badge, "VELOCIDAD DEL GOL 45 mph"));
  puts("Goal speed measurement, units, sample expiry and badge formatting passed");
}
