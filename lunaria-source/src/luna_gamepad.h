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
#include <cmath>

struct LunaPadState {
  // GLFW A/B/X/Y, bumpers, back/start/guide, thumbs and D-pad.
  static constexpr int keys[] = {96,97,99,100,102,103,109,108,110,106,107,19,22,20,21};
  std::array<bool, 15> buttons{};
  std::array<float, 24> axes{};

  static LunaPadState read(const GLFWgamepadstate& input) {
    LunaPadState pad;
    for (size_t i = 0; i < pad.buttons.size(); ++i)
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
    pad.axes[17] = pad.axes[23] = (input.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] + 1.f) * .5f;
    pad.axes[18] = pad.axes[22] = (input.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] + 1.f) * .5f;
    return pad;
  }
};
#else
void dvm_set_gamepad(bool connected);
#endif
