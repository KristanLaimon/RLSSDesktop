#pragma once

#include <algorithm>
#include <array>
#include <cmath>
#include <locale>
#include <sstream>
#include <string>
#include <utility>
#include <vector>

struct LunaMapPoint { float x, z; };
struct LunaMapGoal { float top, height, depth; };
struct LunaMapPlatform { float x, y, width, height; };

struct LunaMap {
  float width{}, height{}, floor{};
  float ball_x{}, ball_y{}, ball_radius{}, car_x{}, car_y{};
  LunaMapGoal left{}, right{};
  std::vector<LunaMapPlatform> platforms;

  float scale() const { return std::min(5120.f / (width - left.depth - right.depth), 2688.f / floor); }
  LunaMapPoint world(float x, float y) const { return {(x - width / 2.f) * scale(), (floor - y) * scale()}; }
  LunaMapPoint local(float x, float y) const { auto p = world(x, y); p.x += 2240.f; return p; }

  std::array<LunaMapPoint, 13> boundary() const {
    const float l = left.depth, r = width - right.depth;
    return {{local(l, floor), local(l, left.top + left.height), local(0, left.top + left.height),
             local(0, left.top), local(l, left.top), local(l, 0), local(r, 0),
             local(r, right.top), local(width, right.top), local(width, right.top + right.height),
             local(r, right.top + right.height), local(r, floor), local(l, floor)}};
  }

  std::array<LunaMapPoint, 4> platform(const LunaMapPlatform &p) const {
    return {{local(p.x, p.y + p.height), local(p.x + p.width, p.y + p.height),
             local(p.x + p.width, p.y), local(p.x, p.y)}};
  }
};

static inline bool luna_map_between(float value, float lo, float hi) {
  return std::isfinite(value) && value >= lo && value <= hi;
}

/* Numbers are supplied by the launcher in a fixed, whitespace-separated order. */
static inline bool luna_parse_map(const char *data, LunaMap &out) {
  if (!data || !*data || std::char_traits<char>::length(data) > 8192) return false;
  std::istringstream in(data);
  in.imbue(std::locale::classic());
  LunaMap map;
  unsigned count;
  if (!(in >> map.width >> map.height >> map.floor >> map.ball_x >> map.ball_y >> map.ball_radius
        >> map.car_x >> map.car_y >> map.left.top >> map.left.height >> map.left.depth
        >> map.right.top >> map.right.height >> map.right.depth >> count) || count > 20) return false;
  if (!luna_map_between(map.width, 600, 2400) || !luna_map_between(map.height, 400, 1400) ||
      std::floor(map.width) != map.width || std::floor(map.height) != map.height ||
      !luna_map_between(map.floor, 250, map.height - 20) ||
      !luna_map_between(map.ball_radius, 12, 80) ||
      !luna_map_between(map.ball_x, map.ball_radius, map.width - map.ball_radius) ||
      !luna_map_between(map.ball_y, map.ball_radius, map.floor - map.ball_radius) ||
      !luna_map_between(map.car_x, 25, map.width - 25) || !luna_map_between(map.car_y, 15, map.floor - 15)) return false;
  for (const auto &goal : {map.left, map.right})
    if (!luna_map_between(goal.top, 0, map.floor - 50) ||
        !luna_map_between(goal.height, 50, map.floor - goal.top) ||
        !luna_map_between(goal.depth, 40, map.width / 4)) return false;
  for (unsigned i = 0; i < count; ++i) {
    LunaMapPlatform p{};
    if (!(in >> p.x >> p.y >> p.width >> p.height) ||
        !luna_map_between(p.x, 0, map.width - 20) || !luna_map_between(p.y, 0, map.floor - 5) ||
        !luna_map_between(p.width, 20, map.width - p.x) || !luna_map_between(p.height, 5, map.floor - p.y)) return false;
    map.platforms.push_back(p);
  }
  in >> std::ws;
  if (!in.eof()) return false;
  out = std::move(map);
  return true;
}
