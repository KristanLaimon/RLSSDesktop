#pragma once

#include <cmath>
#include <cstdint>
#include <cstring>

inline bool luna_goal_speed_enabled(const char *setting) {
  return !setting || std::strcmp(setting, "false") != 0;
}

struct LunaGoalSpeed {
  static constexpr uint64_t sample_lifetime_ns = 1000000000ull;
  static constexpr uint64_t scored_lifetime_ns = 8000000000ull;
  uint64_t ball = 0, sampled_at = 0, scored_at = 0;
  uint64_t moving_at = 0;
  double sampled_mps = 0, scored_mps = 0, moving_mps = 0;

  void sample(uint64_t id, float x, float y, uint64_t now) {
    const double speed = std::hypot((double)x, (double)y);
    if (!id || !std::isfinite(speed) || speed > 100.) return;
    if (id != ball) scored_at = moving_at = 0;
    ball = id;
    sampled_mps = speed;
    sampled_at = now;
    if (speed >= 0.1) {
      moving_at = now;
      moving_mps = speed;
    }
  }

  void scored(uint64_t id, float x, float y, uint64_t now) {
    sample(id, x, y, now);
    if (ball == id && sampled_at == now) {
      scored_mps = sampled_mps;
      scored_at = now;
    }
  }

  bool value(uint64_t id, uint64_t now, bool miles, unsigned &speed) const {
    if (!id || id != ball) return false;
    double mps;
    if (scored_at && now >= scored_at && now - scored_at <= scored_lifetime_ns)
      mps = scored_mps;
    else if (sampled_at && now >= sampled_at && now - sampled_at <= sample_lifetime_ns) {
      mps = sampled_mps;
      if (mps < 0.1 && moving_at && now >= moving_at && now - moving_at <= sample_lifetime_ns)
        mps = moving_mps;
    }
    else return false;
    speed = (unsigned)std::lround(mps * (miles ? 2.2369362920544 : 3.6));
    return true;
  }
};
