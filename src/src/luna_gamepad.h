#pragma once

/* One stable Android device for the active GLFW gamepad. */
enum {
  LUNA_PAD_ID = 1,
  LUNA_PAD_KEYS = 0x401,
  LUNA_PAD_STICK = 0x01000010,
  LUNA_PAD_SOURCES = LUNA_PAD_KEYS | LUNA_PAD_STICK | 0x201
};
#ifdef __cplusplus
extern "C" void dvm_set_gamepad(bool connected);

#include <array>
#include <algorithm>
#include <charconv>
#include <cmath>
#include <cstdint>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

struct LunaMenuNavigation {
  int selection = -1;
  int direction = 0;
  int vertical_direction = 0;
  bool accepting = false;

  void reset() { *this = {}; }
  bool move(int next_direction, int count, int top_count = 5) {
    const bool pressed = next_direction && next_direction != direction;
    direction = next_direction;
    if (!pressed) return false;
    const int first = selection >= count ? count : 0;
    const int length = first ? top_count : count;
    selection = selection < 0 ? (next_direction < 0 ? count - 2 : 0)
                               : first + (selection - first + next_direction + length) % length;
    return true;
  }
  bool move_vertical(int next_direction, int bottom_count = 6, int top_count = 5) {
    const bool pressed = next_direction && next_direction != vertical_direction;
    vertical_direction = next_direction;
    if (!pressed) return false;
    if (selection < 0) selection = bottom_count - 1;
    if (next_direction < 0 && selection < bottom_count) {
      selection = bottom_count + selection * (top_count - 1) / (bottom_count - 1);
      return true;
    }
    if (next_direction > 0 && selection >= bottom_count) {
      selection = (selection - bottom_count) * (bottom_count - 1) / (top_count - 1);
      return true;
    }
    return false;
  }
  bool accept(bool pressed, int default_selection) {
    const bool activated = pressed && !accepting;
    accepting = pressed;
    if (activated && selection < 0) selection = default_selection;
    return activated;
  }
};

struct LunaMenuPoint { float x, y; };

inline int luna_menu_next(const std::vector<LunaMenuPoint> &points, int selected, int dx, int dy) {
  if (points.empty() || (!dx && !dy)) return -1;
  if (selected < 0 || selected >= (int)points.size()) return 0;
  int best = -1;
  float best_score = 0;
  for (size_t i = 0; i < points.size(); ++i) {
    if ((int)i == selected) continue;
    const float x = points[i].x - points[selected].x, y = points[i].y - points[selected].y;
    const float along = x * dx + y * dy, across = x * dy - y * dx;
    if (along <= 1.f) continue;
    const float score = along * along + 4.f * across * across;
    if (best < 0 || score < best_score) { best = (int)i; best_score = score; }
  }
  return best;
}

template<typename Read>
int luna_find_gamepad(int preferred_slot, bool allow_other_slots, Read read) {
  if (preferred_slot >= 0 && read(preferred_slot)) return preferred_slot;
  if (allow_other_slots) {
    for (int id = GLFW_JOYSTICK_1; id <= GLFW_JOYSTICK_LAST; ++id)
      if (id != preferred_slot && read(id)) return id;
  }
  return -1;
}

struct LunaPadState {
  // GLFW A/B/X/Y, bumpers, back/start/guide, thumbs and D-pad.
  static constexpr int keys[] = {96,97,99,100,102,103,109,108,110,106,107,19,22,20,21,104,105};
  static constexpr size_t left_trigger = GLFW_GAMEPAD_BUTTON_LAST + 1;
  static constexpr size_t right_trigger = left_trigger + 1;
  static constexpr size_t axis_left_trigger = 17;
  static constexpr size_t axis_brake = 23;
  std::array<bool, right_trigger + 1> buttons{};
  std::array<float, 24> axes{};

  static LunaPadState read(const GLFWgamepadstate& input, bool left_held = false,
                           bool right_held = false) {
    LunaPadState pad;
    for (size_t i = 0; i <= GLFW_GAMEPAD_BUTTON_LAST; ++i)
      pad.buttons[i] = input.buttons[i] == GLFW_PRESS;
    auto stick = [](float v) {
      return std::fabs(v) < 0.12f ? 0.f : v;
    };
    pad.axes[0] = stick(input.axes[GLFW_GAMEPAD_AXIS_LEFT_X]);
    pad.axes[1] = stick(input.axes[GLFW_GAMEPAD_AXIS_LEFT_Y]);
    pad.axes[11] = stick(input.axes[GLFW_GAMEPAD_AXIS_RIGHT_X]);
    pad.axes[14] = stick(input.axes[GLFW_GAMEPAD_AXIS_RIGHT_Y]);
    pad.axes[15] = pad.buttons[12] - pad.buttons[14];
    pad.axes[16] = pad.buttons[13] - pad.buttons[11];
    pad.axes[axis_left_trigger] = pad.axes[axis_brake] =
        (input.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] + 1.f) * .5f;
    pad.axes[18] = pad.axes[22] = (input.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] + 1.f) * .5f;
    pad.buttons[left_trigger] = pad.axes[axis_left_trigger] >= (left_held ? .20f : .30f);
    pad.buttons[right_trigger] = pad.axes[18] >= (right_held ? .20f : .30f);
    return pad;
  }
};

class LunaKeyboardGamepad {
 public:
  bool configure(std::string_view value) {
    decltype(bindings_) bindings;
    for (size_t action = 0; action < bindings.size(); ++action) {
      const auto separator = value.find(';');
      auto sources = value.substr(0, separator);
      while (!sources.empty()) {
        const auto comma = sources.find(',');
        const auto code = sources.substr(0, comma);
        if (code.empty()) return false;
        int key;
        const auto result = std::from_chars(code.data(), code.data() + code.size(), key);
        if (result.ec != std::errc{} || result.ptr != code.data() + code.size() ||
            key < GLFW_KEY_SPACE || key > GLFW_KEY_LAST) return false;
        bindings[action].push_back(key);
        if (comma == std::string_view::npos) break;
        sources.remove_prefix(comma + 1);
        if (sources.empty()) return false;
      }
      if (action + 1 == bindings.size()) {
        if (separator != std::string_view::npos) return false;
      } else if (separator == std::string_view::npos) {
        if (action == right) break; // Older launchers sent no trigger binding.
        return false;
      }
      if (separator != std::string_view::npos) value.remove_prefix(separator + 1);
    }
    bindings_ = std::move(bindings);
    clear();
    return true;
  }

  bool key(int key, int action) {
    const bool bound = std::any_of(bindings_.begin(), bindings_.end(), [key](const auto &keys) {
      return std::find(keys.begin(), keys.end(), key) != keys.end();
    });
    if (!bound) return false;
    if (action == GLFW_PRESS || action == GLFW_RELEASE)
      held_[key] = action == GLFW_PRESS;
    return true;
  }

  void clear() { held_.fill(false); }

  void merge(LunaPadState& pad) const {
    const bool combo = held(boost_jump);
    pad.buttons[GLFW_GAMEPAD_BUTTON_A] |= held(jump) || combo;
    pad.buttons[GLFW_GAMEPAD_BUTTON_B] |= held(boost) || combo;
    if (held(half_turn)) {
      pad.buttons[LunaPadState::left_trigger] = true;
      pad.axes[LunaPadState::axis_left_trigger] = pad.axes[LunaPadState::axis_brake] = 1.f;
    }
    const int x = held(right) - held(left);
    const int y = held(down) - held(up);
    if (x) pad.axes[0] = x;
    if (y) pad.axes[1] = y;
  }

 private:
  // The launcher sends the GLFW key codes in this action order.
  enum Action { boost, jump, boost_jump, up, down, left, right, half_turn, action_count };
  std::array<std::vector<int>, action_count> bindings_{{
    {GLFW_KEY_J}, {GLFW_KEY_SPACE}, {GLFW_KEY_K}, {GLFW_KEY_W, GLFW_KEY_UP},
    {GLFW_KEY_S, GLFW_KEY_DOWN}, {GLFW_KEY_A, GLFW_KEY_LEFT}, {GLFW_KEY_D, GLFW_KEY_RIGHT},
    {GLFW_KEY_L}
  }};
  std::array<bool, GLFW_KEY_LAST + 1> held_{};

  bool held(Action action) const {
    const auto &keys = bindings_[action];
    return std::any_of(keys.begin(), keys.end(), [this](int key) { return held_[key]; });
  }
};

class LunaPadMapping {
 public:
  bool configure(std::string_view assignments) {
    auto inputs = decltype(inputs_){};
    while (!assignments.empty()) {
      const auto separator = assignments.find(';');
      const auto assignment = assignments.substr(0, separator);
      const auto equals = assignment.find('=');
      if (equals == std::string_view::npos) return false;
      const int output = control_index(assignment.substr(0, equals));
      if (output < 0 || inputs[output]) return false;
      auto sources = assignment.substr(equals + 1);
      for (;;) {
        const auto comma = sources.find(',');
        const int source = control_index(sources.substr(0, comma));
        if (source < 0) return false;
        inputs[output] |= uint32_t{1} << source;
        if (comma == std::string_view::npos) break;
        sources.remove_prefix(comma + 1);
      }
      if (separator == std::string_view::npos) break;
      assignments.remove_prefix(separator + 1);
      if (assignments.empty()) return false;
    }
    inputs_ = inputs;
    return true;
  }

  GLFWgamepadstate apply(const GLFWgamepadstate& physical) const {
    auto logical = physical;
    for (size_t output = 0; output < inputs_.size(); ++output) {
      if (!inputs_[output]) continue;
      float level = 0.f;
      for (size_t source = 0; source < inputs_.size(); ++source) {
        if (!(inputs_[output] & (uint32_t{1} << source))) continue;
        const float source_level = source >= LunaPadState::left_trigger
            ? (physical.axes[trigger_axis(source)] + 1.f) * .5f
            : (physical.buttons[source] == GLFW_PRESS ? 1.f : 0.f);
        level = std::max(level, source_level);
      }
      if (output >= LunaPadState::left_trigger)
        logical.axes[trigger_axis(output)] = level * 2.f - 1.f;
      else
        logical.buttons[output] = level >= .30f ? GLFW_PRESS : GLFW_RELEASE;
    }
    return logical;
  }

 private:
  std::array<uint32_t, LunaPadState::right_trigger + 1> inputs_{};

  static int trigger_axis(size_t control) {
    return control == LunaPadState::left_trigger
        ? GLFW_GAMEPAD_AXIS_LEFT_TRIGGER : GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER;
  }

  static int control_index(std::string_view name) {
    // GLFW button order, followed by the two analog trigger sources.
    static constexpr std::array<std::string_view, LunaPadState::right_trigger + 1> names = {
      "A", "B", "X", "Y", "LEFT_SHOULDER", "RIGHT_SHOULDER", "BACK", "START", "",
      "LEFT_THUMB", "RIGHT_THUMB", "DPAD_UP", "DPAD_RIGHT", "DPAD_DOWN", "DPAD_LEFT",
      "LT", "RT"
    };
    if (!name.empty()) {
      for (size_t i = 0; i < names.size(); ++i)
        if (names[i] == name) return (int)i;
    }
    return -1;
  }
};

struct LunaLiveGamepadSettings {
  int slot = -1;
  std::string guid, name;
  LunaPadMapping mapping;

  bool update(std::string_view data) {
    constexpr std::string_view header = "RLSSPAD1\n", end = "END\n";
    if (data.size() > 4096 || !data.starts_with(header) || !data.ends_with(end)) return false;
    data.remove_prefix(header.size());
    std::array<std::string_view, 4> fields;
    for (auto& field : fields) {
      const auto newline = data.find('\n');
      if (newline == std::string_view::npos) return false;
      field = data.substr(0, newline);
      data.remove_prefix(newline + 1);
      if (field.find('\r') != std::string_view::npos) return false;
    }
    if (data != end) return false;
    int next_slot = -1;
    if (!fields[0].empty()) {
      const auto result = std::from_chars(fields[0].data(), fields[0].data() + fields[0].size(), next_slot);
      if (result.ec != std::errc{} || result.ptr != fields[0].data() + fields[0].size() ||
          next_slot < GLFW_JOYSTICK_1 || next_slot > GLFW_JOYSTICK_LAST) return false;
    }
    LunaPadMapping next_mapping;
    if (!next_mapping.configure(fields[3])) return false;
    slot = next_slot;
    guid = fields[1];
    name = fields[2];
    mapping = next_mapping;
    return true;
  }
};

inline bool luna_read_generic_gamepad(const float* axes, int axis_count,
                                      const unsigned char* buttons, int button_count,
                                      const unsigned char* hats, int hat_count,
                                      GLFWgamepadstate& state) {
  if (!axes || !buttons || !hats || axis_count < 4 || axis_count > 6 ||
      hat_count != 1 || button_count < 10) return false;
  const bool digital_triggers = button_count >= 12;
  state = {};
  for (int i = 0; i <= GLFW_GAMEPAD_BUTTON_RIGHT_BUMPER; ++i)
    state.buttons[i] = buttons[i];
  const int back = digital_triggers ? 8 : 6;
  state.buttons[GLFW_GAMEPAD_BUTTON_BACK] = buttons[back];
  state.buttons[GLFW_GAMEPAD_BUTTON_START] = buttons[back + 1];
  state.buttons[GLFW_GAMEPAD_BUTTON_LEFT_THUMB] = buttons[back + 2];
  state.buttons[GLFW_GAMEPAD_BUTTON_RIGHT_THUMB] = buttons[back + 3];
  state.buttons[GLFW_GAMEPAD_BUTTON_DPAD_UP] = !!(hats[0] & GLFW_HAT_UP);
  state.buttons[GLFW_GAMEPAD_BUTTON_DPAD_RIGHT] = !!(hats[0] & GLFW_HAT_RIGHT);
  state.buttons[GLFW_GAMEPAD_BUTTON_DPAD_DOWN] = !!(hats[0] & GLFW_HAT_DOWN);
  state.buttons[GLFW_GAMEPAD_BUTTON_DPAD_LEFT] = !!(hats[0] & GLFW_HAT_LEFT);
  std::copy_n(axes, 4, state.axes);
  float left = -1.f;
  float right = -1.f;
  if (digital_triggers) {
    left = buttons[6] == GLFW_PRESS ? 1.f : -1.f;
    right = buttons[7] == GLFW_PRESS ? 1.f : -1.f;
  } else if (axis_count == 5) {
    // DirectInput can expose both triggers on a centered Z axis.
    state.axes[GLFW_GAMEPAD_AXIS_RIGHT_X] = axes[3];
    state.axes[GLFW_GAMEPAD_AXIS_RIGHT_Y] = axes[4];
    left = std::max(axes[2], 0.f) * 2.f - 1.f;
    right = std::max(-axes[2], 0.f) * 2.f - 1.f;
  } else if (axis_count == 6) {
    left = axes[4];
    right = axes[5];
  }
  state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] = left;
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = right;
  return true;
}
#else
void dvm_set_gamepad(bool connected);
#endif
