#pragma once

#include <SDL3/SDL_gamepad.h>
#include <SDL3/SDL_hints.h>
#include <SDL3/SDL_init.h>
#include <string>
#include "luna_gamepad.h"

class LunaSdlGamepads {
 public:
  ~LunaSdlGamepads() {
    close();
    if (initialized_) SDL_QuitSubSystem(SDL_INIT_GAMEPAD);
  }

  bool initialize() {
    if (initialized_) return true;
    // GLFW owns the window and Lunaria already gates game input on its focus.
    SDL_SetHintWithPriority(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1", SDL_HINT_OVERRIDE);
    SDL_SetHintWithPriority(SDL_HINT_JOYSTICK_WGI, "1", SDL_HINT_DEFAULT);
    SDL_SetHintWithPriority(SDL_HINT_JOYSTICK_GAMEINPUT, "1", SDL_HINT_DEFAULT);
    initialized_ = SDL_InitSubSystem(SDL_INIT_GAMEPAD);
    if (initialized_) {
      SDL_SetJoystickEventsEnabled(false);
      SDL_SetGamepadEventsEnabled(false);
    }
    return initialized_;
  }

  void refresh() {
    if (!initialized_) return;
    SDL_UpdateJoysticks();
    int count = 0;
    SDL_JoystickID *ids = SDL_GetJoysticks(&count);
    slots_.fill(0);
    if (ids) {
      std::copy_n(ids, std::min(count, int(slots_.size())), slots_.begin());
      SDL_free(ids);
    }
  }

  void update() {
    if (initialized_) SDL_UpdateJoysticks();
  }

  bool present(int slot) const { return slots_[slot] != 0; }
  bool mapped(int slot) const { return SDL_IsGamepad(slots_[slot]); }

  std::string guid(int slot) const {
    if (!present(slot)) return {};
    char text[33]{};
    SDL_GUIDToString(SDL_GetJoystickGUIDForID(slots_[slot]), text, sizeof(text));
    return text;
  }

  const char* name(int slot) const { return SDL_GetJoystickNameForID(slots_[slot]); }

  bool read(int slot, GLFWgamepadstate& state) {
    const SDL_JoystickID id = slots_[slot];
    if (!id) return false;
    if (open_id_ != id) {
      close();
      if (mapped(slot)) {
        gamepad_ = SDL_OpenGamepad(id);
        if (gamepad_) joystick_ = SDL_GetGamepadJoystick(gamepad_);
      } else {
        joystick_ = SDL_OpenJoystick(id);
      }
      if (!joystick_) { close(); return false; }
      open_id_ = id;
    }
    if (!SDL_JoystickConnected(joystick_)) { close(); return false; }
    if (!gamepad_) {
      const int axes_count = SDL_GetNumJoystickAxes(joystick_);
      const int buttons_count = SDL_GetNumJoystickButtons(joystick_);
      const int hats_count = SDL_GetNumJoystickHats(joystick_);
      if (axes_count < 4 || axes_count > 6 || buttons_count < 10 || hats_count != 1) return false;
      float axes[6]{};
      unsigned char buttons[12]{};
      for (int axis = 0; axis < axes_count; ++axis)
        axes[axis] = stick(SDL_GetJoystickAxis(joystick_, axis));
      for (int button = 0; button < std::min(buttons_count, int(sizeof(buttons))); ++button)
        buttons[button] = SDL_GetJoystickButton(joystick_, button);
      const unsigned char hat = SDL_GetJoystickHat(joystick_, 0);
      return luna_read_generic_gamepad(axes, axes_count, buttons, buttons_count, &hat, hats_count, state);
    }
    static constexpr SDL_GamepadButton buttons[] = {
      SDL_GAMEPAD_BUTTON_SOUTH, SDL_GAMEPAD_BUTTON_EAST, SDL_GAMEPAD_BUTTON_WEST,
      SDL_GAMEPAD_BUTTON_NORTH, SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER,
      SDL_GAMEPAD_BUTTON_BACK, SDL_GAMEPAD_BUTTON_START, SDL_GAMEPAD_BUTTON_GUIDE,
      SDL_GAMEPAD_BUTTON_LEFT_STICK, SDL_GAMEPAD_BUTTON_RIGHT_STICK,
      SDL_GAMEPAD_BUTTON_DPAD_UP, SDL_GAMEPAD_BUTTON_DPAD_RIGHT,
      SDL_GAMEPAD_BUTTON_DPAD_DOWN, SDL_GAMEPAD_BUTTON_DPAD_LEFT
    };
    static constexpr SDL_GamepadAxis axes[] = {
      SDL_GAMEPAD_AXIS_LEFTX, SDL_GAMEPAD_AXIS_LEFTY, SDL_GAMEPAD_AXIS_RIGHTX,
      SDL_GAMEPAD_AXIS_RIGHTY, SDL_GAMEPAD_AXIS_LEFT_TRIGGER, SDL_GAMEPAD_AXIS_RIGHT_TRIGGER
    };
    static_assert(std::size(buttons) == GLFW_GAMEPAD_BUTTON_LAST + 1);
    static_assert(std::size(axes) == GLFW_GAMEPAD_AXIS_LAST + 1);
    for (size_t i = 0; i < std::size(buttons); ++i)
      state.buttons[i] = SDL_GetGamepadButton(gamepad_, buttons[i]);
    for (size_t i = 0; i < std::size(axes); ++i) {
      const Sint16 value = SDL_GetGamepadAxis(gamepad_, axes[i]);
      state.axes[i] = i < GLFW_GAMEPAD_AXIS_LEFT_TRIGGER ? stick(value) : value * (2.f / 32767.f) - 1.f;
    }
    return true;
  }

 private:
  bool initialized_ = false;
  std::array<SDL_JoystickID, GLFW_JOYSTICK_LAST + 1> slots_{};
  SDL_JoystickID open_id_ = 0;
  SDL_Gamepad *gamepad_ = nullptr;
  SDL_Joystick *joystick_ = nullptr;

  static float stick(Sint16 value) { return value / (value < 0 ? 32768.f : 32767.f); }

  void close() {
    if (gamepad_) SDL_CloseGamepad(gamepad_);
    else if (joystick_) SDL_CloseJoystick(joystick_);
    gamepad_ = nullptr;
    joystick_ = nullptr;
    open_id_ = 0;
  }
};
