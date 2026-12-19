#define GLFW_INCLUDE_NONE
#include <GLFW/glfw3.h>
#include "luna_gamepad.h"
#include <cassert>
#include <cstdio>

int main()
{
  GLFWgamepadstate state{};
  state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] = -1;
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = -1;
  state.axes[GLFW_GAMEPAD_AXIS_LEFT_X] = .05f;
  const LunaPadState neutral;
  assert(LunaPadState::read(state).axes == neutral.axes);
  for (int i = 0; i <= GLFW_GAMEPAD_BUTTON_LAST; ++i) {
    state.buttons[i] = GLFW_PRESS;
    auto pad = LunaPadState::read(state);
    assert(pad.buttons[i]);
    state.buttons[i] = GLFW_RELEASE;
    assert(LunaPadState::read(state).buttons == neutral.buttons);
  }
  assert(LunaPadState::keys[GLFW_GAMEPAD_BUTTON_A] == 96);
  assert(LunaPadState::keys[GLFW_GAMEPAD_BUTTON_START] == 108);
  state.buttons[GLFW_GAMEPAD_BUTTON_DPAD_UP] = GLFW_PRESS;
  state.buttons[GLFW_GAMEPAD_BUTTON_DPAD_LEFT] = GLFW_PRESS;
  state.axes[GLFW_GAMEPAD_AXIS_LEFT_X] = -.5f;
  state.axes[GLFW_GAMEPAD_AXIS_LEFT_Y] = .75f;
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_X] = .5f;
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_Y] = -.75f;
  state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] = 1.f;
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = 0.f;
  auto pad = LunaPadState::read(state);
  assert(pad.axes[0] == -.5f && pad.axes[1] == .75f);
  assert(pad.axes[11] == .5f && pad.axes[14] == -.75f);
  assert(pad.axes[15] == -1 && pad.axes[16] == -1);
  assert(pad.axes[17] == 1 && pad.axes[18] == .5f);
  assert(pad.axes[23] == 1 && pad.axes[22] == .5f);
  assert(pad.buttons[LunaPadState::left_trigger] && pad.buttons[LunaPadState::right_trigger]);
  assert(LunaPadState::keys[LunaPadState::left_trigger] == 104);
  assert(LunaPadState::keys[LunaPadState::right_trigger] == 105);
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = -.5f;
  assert(!LunaPadState::read(state).buttons[LunaPadState::right_trigger]);
  assert(LunaPadState::read(state, true, true).buttons[LunaPadState::right_trigger]);
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = -.8f;
  assert(!LunaPadState::read(state, true, true).buttons[LunaPadState::right_trigger]);
  puts("Gamepad buttons, D-pad, sticks, dead zone and triggers passed");
}
