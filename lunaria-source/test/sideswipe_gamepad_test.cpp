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
  LunaPadMapping mapping;
  assert(mapping.configure("A=X;X=A;B=Y,RT;LT=RT,Y;RT=LT;DPAD_RIGHT=Y"));
  state.buttons[GLFW_GAMEPAD_BUTTON_X] = GLFW_PRESS;
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = .25f;
  auto mapped = LunaPadState::read(mapping.apply(state));
  assert(mapped.buttons[GLFW_GAMEPAD_BUTTON_A] && !mapped.buttons[GLFW_GAMEPAD_BUTTON_X]);
  assert(mapped.buttons[GLFW_GAMEPAD_BUTTON_B]);
  assert(mapped.axes[17] == .625f && mapped.axes[18] == 1.f);
  assert(mapped.axes[0] == pad.axes[0] && mapped.axes[1] == pad.axes[1]);
  state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = -1.f;
  assert(!LunaPadState::read(mapping.apply(state)).buttons[GLFW_GAMEPAD_BUTTON_B]);
  state.buttons[GLFW_GAMEPAD_BUTTON_Y] = GLFW_PRESS;
  mapped = LunaPadState::read(mapping.apply(state));
  assert(mapped.buttons[GLFW_GAMEPAD_BUTTON_B] && mapped.buttons[GLFW_GAMEPAD_BUTTON_Y]);
  assert(mapped.axes[15] == 0.f && mapped.axes[17] == 1.f);
  assert(!mapping.configure("A=Y;B=UNKNOWN"));
  assert(!mapping.configure("A=Y,"));
  assert(LunaPadState::read(mapping.apply(state)).buttons == mapped.buttons);
  assert(mapping.configure(""));
  assert(LunaPadState::read(mapping.apply(state)).buttons == LunaPadState::read(state).buttons);

  const float raw_axes[] = {-.5f, .75f, .5f, -.75f, -1.f, .5f};
  unsigned char raw_buttons[16]{};
  const unsigned char raw_hats[] = {GLFW_HAT_LEFT_UP};
  assert(!luna_read_generic_gamepad(raw_axes, 3, raw_buttons, 16, raw_hats, 1, state));
  assert(!luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 13, raw_hats, 1, state));
  assert(!luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 16, nullptr, 0, state));
  assert(luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 16, raw_hats, 1, state));
  assert(state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] == -1.f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] == -1.f);
  raw_buttons[0] = raw_buttons[7] = raw_buttons[9] = GLFW_PRESS;
  assert(luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 16, raw_hats, 1, state));
  const auto generic = LunaPadState::read(state);
  assert(generic.buttons[GLFW_GAMEPAD_BUTTON_A] && generic.buttons[GLFW_GAMEPAD_BUTTON_START]);
  assert(generic.axes[0] == -.5f && generic.axes[1] == .75f);
  assert(generic.axes[11] == .5f && generic.axes[14] == -.75f);
  assert(generic.axes[15] == -1 && generic.axes[16] == -1);
  assert(!generic.buttons[LunaPadState::left_trigger] && generic.buttons[LunaPadState::right_trigger]);
  assert(luna_read_generic_gamepad(raw_axes, 6, raw_buttons, 14, raw_hats, 1, state));
  assert(state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] == -1.f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] == .5f);
  const float shared_trigger_axes[] = {0.f, 0.f, -.5f, .25f, -.75f};
  assert(luna_read_generic_gamepad(shared_trigger_axes, 5, raw_buttons, 14, raw_hats, 1, state));
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_X] == .25f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_Y] == -.75f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] == -1.f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] == 0.f);
  puts("Gamepad mappings, generic joystick input, sticks and triggers passed");
}
