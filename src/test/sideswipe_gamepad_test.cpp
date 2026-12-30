#define GLFW_INCLUDE_NONE
#include <GLFW/glfw3.h>
#include "luna_gamepad.h"
#ifdef LUNARIA_SDL_GAMEPADS
#include "luna_sdl_gamepad.h"
#endif
#include <cassert>
#include <cstdio>

int main()
{
  LunaMenuNavigation menu;
  assert(menu.move(-1, 6) && menu.selection == 4);
  assert(!menu.move(-1, 6) && menu.selection == 4);
  assert(!menu.move(0, 6));
  assert(menu.move(1, 6) && menu.selection == 5);
  assert(menu.accept(true, 5) && menu.selection == 5);
  assert(!menu.accept(true, 5));
  assert(!menu.accept(false, 5));
  assert(menu.move(0, 6) == false);
  assert(menu.move(1, 6) && menu.selection == 0);
  assert(menu.move_vertical(-1) && menu.selection == 6);
  assert(!menu.move_vertical(-1));
  assert(menu.move(0, 6) == false);
  assert(menu.move(-1, 6) && menu.selection == 10);
  assert(!menu.move_vertical(0));
  assert(menu.move_vertical(1) && menu.selection == 5);
  menu.reset();
  assert(menu.accept(true, 5) && menu.selection == 5);
  const std::vector<LunaMenuPoint> positions{{0, 0}, {100, 0}, {0, 100}, {100, 100}};
  assert(luna_menu_next(positions, -1, 1, 0) == 0);
  assert(luna_menu_next(positions, 0, 1, 0) == 1);
  assert(luna_menu_next(positions, 0, 0, 1) == 2);
  assert(luna_menu_next(positions, 3, 1, 0) == -1);
  LunaMenuNavigation garage;
  assert(garage.move(-1, 5, 4) && garage.selection == 3);
  assert(garage.move_vertical(-1, 5, 4) && garage.selection == 7);
  assert(!garage.move(0, 5, 4));
  assert(garage.move(1, 5, 4) && garage.selection == 8);

  const auto matching_device = [](int slot) { return slot == GLFW_JOYSTICK_3; };
  assert(luna_find_gamepad(GLFW_JOYSTICK_3, true, matching_device) == GLFW_JOYSTICK_3);
  assert(luna_find_gamepad(GLFW_JOYSTICK_1, true, matching_device) == GLFW_JOYSTICK_3);
  assert(luna_find_gamepad(GLFW_JOYSTICK_1, false, matching_device) == -1);
  assert(luna_find_gamepad(-1, true, matching_device) == GLFW_JOYSTICK_3);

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
  LunaLiveGamepadSettings live;
  assert(live.update("RLSSPAD1\n0\nguid-a\nFirst controller\nA=B\nEND\n"));
  assert(live.slot == 0 && live.guid == "guid-a" && live.name == "First controller");
  GLFWgamepadstate held{};
  held.buttons[GLFW_GAMEPAD_BUTTON_B] = GLFW_PRESS;
  assert(live.mapping.apply(held).buttons[GLFW_GAMEPAD_BUTTON_A] == GLFW_PRESS);
  assert(!live.update("RLSSPAD1\n1\nguid-b\nSecond controller\nA=X\nEN"));
  assert(!live.update("RLSSPAD1\n1\nguid-b\nSecond controller\nA=INVALID\nEND\n"));
  assert(live.slot == 0 && live.mapping.apply(held).buttons[GLFW_GAMEPAD_BUTTON_A] == GLFW_PRESS);
  assert(live.update("RLSSPAD1\n1\nguid-b\nSecond controller\nA=X\nEND\n"));
  assert(live.slot == 1 && live.guid == "guid-b" && live.name == "Second controller");
  assert(live.mapping.apply(held).buttons[GLFW_GAMEPAD_BUTTON_A] == GLFW_RELEASE);
  held.buttons[GLFW_GAMEPAD_BUTTON_X] = GLFW_PRESS;
  assert(live.mapping.apply(held).buttons[GLFW_GAMEPAD_BUTTON_A] == GLFW_PRESS);
  assert(live.update("RLSSPAD1\n\n\n\n\nEND\n"));
  assert(live.slot == -1 && live.guid.empty() && live.name.empty());
  assert(live.mapping.apply(held).buttons[GLFW_GAMEPAD_BUTTON_A] == GLFW_RELEASE);
  assert(!live.update("RLSSPAD1\n16\nguid\nname\n\nEND\n"));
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

  LunaKeyboardGamepad keyboard;
  assert(!keyboard.key(GLFW_KEY_F9, GLFW_PRESS));
  assert(keyboard.key(GLFW_KEY_L, GLFW_PRESS));
  auto keyboard_trigger = LunaPadState{};
  keyboard.merge(keyboard_trigger);
  assert(keyboard_trigger.buttons[LunaPadState::left_trigger]);
  assert(keyboard_trigger.axes[17] == 1.f && keyboard_trigger.axes[23] == 1.f);
  assert(keyboard.key(GLFW_KEY_L, GLFW_RELEASE));
  assert(keyboard.key(GLFW_KEY_K, GLFW_PRESS));
  assert(keyboard.key(GLFW_KEY_UP, GLFW_PRESS));
  auto hybrid = LunaPadState::read(state);
  keyboard.merge(hybrid);
  assert(hybrid.buttons[GLFW_GAMEPAD_BUTTON_A] && hybrid.buttons[GLFW_GAMEPAD_BUTTON_B]);
  assert(hybrid.axes[0] == -.5f && hybrid.axes[1] == -1.f);
  assert(keyboard.key(GLFW_KEY_K, GLFW_RELEASE));
  assert(keyboard.key(GLFW_KEY_J, GLFW_PRESS));
  assert(keyboard.key(GLFW_KEY_SPACE, GLFW_PRESS));
  auto keyboard_only = LunaPadState{};
  keyboard.merge(keyboard_only);
  assert(keyboard_only.buttons[GLFW_GAMEPAD_BUTTON_A] && keyboard_only.buttons[GLFW_GAMEPAD_BUTTON_B]);
  assert(keyboard.key(GLFW_KEY_J, GLFW_RELEASE));
  auto physical_boost = LunaPadState::read(state);
  physical_boost.buttons[GLFW_GAMEPAD_BUTTON_B] = true;
  hybrid = physical_boost;
  keyboard.merge(hybrid);
  assert(hybrid.buttons[GLFW_GAMEPAD_BUTTON_A] && hybrid.buttons[GLFW_GAMEPAD_BUTTON_B]);
  keyboard.clear();
  hybrid = physical_boost;
  keyboard.merge(hybrid);
  assert(hybrid.buttons == physical_boost.buttons && hybrid.axes == physical_boost.axes);

  assert(keyboard.configure("340;90;67;265;264;263;262,68"));
  assert(!keyboard.configure("74;32;75;87;83;65;68,"));
  assert(!keyboard.key(GLFW_KEY_J, GLFW_PRESS));
  assert(keyboard.key(GLFW_KEY_LEFT_SHIFT, GLFW_PRESS));
  assert(keyboard.key(GLFW_KEY_Z, GLFW_PRESS));
  assert(keyboard.key(GLFW_KEY_D, GLFW_PRESS));
  hybrid = LunaPadState::read(state);
  keyboard.merge(hybrid);
  assert(hybrid.buttons[GLFW_GAMEPAD_BUTTON_A] && hybrid.buttons[GLFW_GAMEPAD_BUTTON_B]);
  assert(hybrid.axes[0] == 1.f && hybrid.axes[1] == .75f);

  assert(keyboard.configure("75;74;;87,265;83,264;65,263;68,262"));
  assert(keyboard.key(GLFW_KEY_K, GLFW_PRESS));
  auto remapped_keyboard = LunaPadState{};
  keyboard.merge(remapped_keyboard);
  assert(remapped_keyboard.buttons[GLFW_GAMEPAD_BUTTON_B] && !remapped_keyboard.buttons[GLFW_GAMEPAD_BUTTON_A]);
  assert(keyboard.key(GLFW_KEY_K, GLFW_RELEASE));
  assert(keyboard.key(GLFW_KEY_J, GLFW_PRESS));
  remapped_keyboard = {};
  keyboard.merge(remapped_keyboard);
  assert(remapped_keyboard.buttons[GLFW_GAMEPAD_BUTTON_A] && !remapped_keyboard.buttons[GLFW_GAMEPAD_BUTTON_B]);

  assert(keyboard.configure("74;32;75;87;83;65;68;72"));
  assert(!keyboard.key(GLFW_KEY_L, GLFW_PRESS));
  assert(mapping.configure("A=X;B=X;LT=RT;Y=LT"));
  GLFWgamepadstate physical{};
  physical.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] = -1.f;
  physical.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = -.5f;
  const auto mapped_physical = LunaPadState::read(mapping.apply(physical));
  assert(keyboard.key(GLFW_KEY_H, GLFW_PRESS));
  assert(keyboard.key(GLFW_KEY_K, GLFW_PRESS));
  hybrid = mapped_physical;
  keyboard.merge(hybrid);
  assert(hybrid.buttons[GLFW_GAMEPAD_BUTTON_A] && hybrid.buttons[GLFW_GAMEPAD_BUTTON_B]);
  assert(hybrid.buttons[LunaPadState::left_trigger] && !hybrid.buttons[GLFW_GAMEPAD_BUTTON_Y]);
  assert(hybrid.axes[17] == 1.f && hybrid.axes[23] == 1.f && hybrid.axes[18] == .25f);
  assert(keyboard.key(GLFW_KEY_H, GLFW_RELEASE));
  assert(keyboard.key(GLFW_KEY_K, GLFW_RELEASE));
  hybrid = mapped_physical;
  keyboard.merge(hybrid);
  assert(!hybrid.buttons[LunaPadState::left_trigger]);
  assert(hybrid.axes[17] == .25f && hybrid.axes[23] == .25f);
  physical.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] = .5f;
  hybrid = LunaPadState::read(mapping.apply(physical));
  keyboard.merge(hybrid);
  assert(hybrid.buttons[LunaPadState::left_trigger] && hybrid.axes[17] == .75f);

  const float raw_axes[] = {-.5f, .75f, .5f, -.75f, -1.f, .5f};
  unsigned char raw_buttons[12]{};
  const unsigned char raw_hats[] = {GLFW_HAT_LEFT_UP};
  assert(!luna_read_generic_gamepad(raw_axes, 3, raw_buttons, 12, raw_hats, 1, state));
  assert(!luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 9, raw_hats, 1, state));
  assert(!luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 12, nullptr, 0, state));
  assert(luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 12, raw_hats, 1, state));
  assert(state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] == -1.f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] == -1.f);
  raw_buttons[0] = raw_buttons[7] = raw_buttons[9] = GLFW_PRESS;
  assert(luna_read_generic_gamepad(raw_axes, 4, raw_buttons, 12, raw_hats, 1, state));
  const auto generic = LunaPadState::read(state);
  assert(generic.buttons[GLFW_GAMEPAD_BUTTON_A] && generic.buttons[GLFW_GAMEPAD_BUTTON_START]);
  assert(generic.axes[0] == -.5f && generic.axes[1] == .75f);
  assert(generic.axes[11] == .5f && generic.axes[14] == -.75f);
  assert(generic.axes[15] == -1 && generic.axes[16] == -1);
  assert(!generic.buttons[LunaPadState::left_trigger] && generic.buttons[LunaPadState::right_trigger]);
  assert(luna_read_generic_gamepad(raw_axes, 6, raw_buttons, 10, raw_hats, 1, state));
  assert(state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] == -1.f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] == .5f);
  const float shared_trigger_axes[] = {0.f, 0.f, -.5f, .25f, -.75f};
  assert(luna_read_generic_gamepad(shared_trigger_axes, 5, raw_buttons, 10, raw_hats, 1, state));
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_X] == .25f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_Y] == -.75f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_LEFT_TRIGGER] == -1.f);
  assert(state.axes[GLFW_GAMEPAD_AXIS_RIGHT_TRIGGER] == 0.f);
  puts("Gamepad mappings, generic joystick input, sticks and triggers passed");

#ifdef LUNARIA_SDL_GAMEPADS
  LunaSdlGamepads gamepads;
  assert(gamepads.initialize());
  SDL_VirtualJoystickDesc desc;
  SDL_INIT_INTERFACE(&desc);
  desc.name = "Lunaria virtual gamepad test";
  desc.type = SDL_JOYSTICK_TYPE_GAMEPAD;
  desc.naxes = SDL_GAMEPAD_AXIS_COUNT;
  desc.nbuttons = SDL_GAMEPAD_BUTTON_DPAD_RIGHT + 1;
  const SDL_JoystickID id = SDL_AttachVirtualJoystick(&desc);
  assert(id);
  gamepads.refresh();
  int slot = luna_find_gamepad(-1, true, [&](int candidate) {
    return gamepads.present(candidate) && std::string_view(gamepads.name(candidate)) == desc.name;
  });
  assert(slot >= 0 && gamepads.mapped(slot) && !gamepads.guid(slot).empty());
  assert(gamepads.read(slot, state));
  SDL_Joystick *joystick = SDL_OpenJoystick(id);
  assert(joystick);
  assert(SDL_SetJoystickVirtualAxis(joystick, SDL_GAMEPAD_AXIS_LEFTX, -32768));
  assert(SDL_SetJoystickVirtualAxis(joystick, SDL_GAMEPAD_AXIS_LEFT_TRIGGER, -32768));
  assert(SDL_SetJoystickVirtualAxis(joystick, SDL_GAMEPAD_AXIS_RIGHT_TRIGGER, 32767));
  assert(SDL_SetJoystickVirtualButton(joystick, SDL_GAMEPAD_BUTTON_SOUTH, true));
  assert(SDL_SetJoystickVirtualButton(joystick, SDL_GAMEPAD_BUTTON_DPAD_RIGHT, true));
  gamepads.update();
  assert(gamepads.read(slot, state));
  const auto virtual_pad = LunaPadState::read(state);
  assert(virtual_pad.axes[0] == -1.f && virtual_pad.axes[15] == 1.f);
  assert(virtual_pad.buttons[GLFW_GAMEPAD_BUTTON_A]);
  assert(!virtual_pad.buttons[LunaPadState::left_trigger] && virtual_pad.buttons[LunaPadState::right_trigger]);

  // This is the canonical mapping saved by the launcher for LB <-> RB.
  assert(mapping.configure("LEFT_SHOULDER=RIGHT_SHOULDER;RIGHT_SHOULDER=LEFT_SHOULDER"));
  constexpr int lb = GLFW_GAMEPAD_BUTTON_LEFT_BUMPER;
  constexpr int rb = GLFW_GAMEPAD_BUTTON_RIGHT_BUMPER;
  assert(LunaPadState::keys[lb] == 102 && LunaPadState::keys[rb] == 103);
  const auto set_shoulders = [&](bool left, bool right) {
    assert(SDL_SetJoystickVirtualButton(joystick, SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, left));
    assert(SDL_SetJoystickVirtualButton(joystick, SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, right));
    gamepads.update();
    assert(gamepads.read(slot, state));
    assert(state.buttons[lb] == left && state.buttons[rb] == right);
  };
  for (const auto &[left, right] : {std::pair{false, false}, {true, false}, {true, true},
                                  {false, true}, {false, false}, {false, true}, {false, false}}) {
    set_shoulders(left, right);
    auto expected = virtual_pad;
    expected.buttons[lb] = right;
    expected.buttons[rb] = left;
    const auto remapped = LunaPadState::read(mapping.apply(state));
    assert(remapped.buttons == expected.buttons && remapped.axes == expected.axes);
  }
  assert(!mapping.configure("LEFT_SHOULDER=RIGHT_SHOULDER;RIGHT_SHOULDER=UNKNOWN"));
  set_shoulders(true, false);
  auto shoulders = LunaPadState::read(mapping.apply(state));
  assert(!shoulders.buttons[lb] && shoulders.buttons[rb]);
  assert(mapping.configure(""));
  shoulders = LunaPadState::read(mapping.apply(state));
  assert(shoulders.buttons[lb] && !shoulders.buttons[rb]);

  assert(live.update("RLSSPAD1\n0\nguid\ncontroller\nRIGHT_SHOULDER=LEFT_SHOULDER\nEND\n"));
  auto live_shoulders = LunaPadState::read(live.mapping.apply(state));
  assert(live_shoulders.buttons[lb] && live_shoulders.buttons[rb]);
  assert(live.update("RLSSPAD1\n0\nguid\ncontroller\n\nEND\n"));
  live_shoulders = LunaPadState::read(live.mapping.apply(state));
  assert(live_shoulders.buttons[lb] && !live_shoulders.buttons[rb]);

  assert(SDL_DetachVirtualJoystick(id));
  gamepads.update();
  assert(!gamepads.read(slot, state));
  SDL_CloseJoystick(joystick);
  puts("SDL virtual gamepad input and disconnect passed");
#endif
}
