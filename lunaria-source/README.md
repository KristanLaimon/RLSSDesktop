# Lunaria for RLSSDesk

This fork of [Lunaria](https://github.com/yui0/lunaria) runs the Android ARM64
version of Rocket League Sideswipe on Windows x64. RLSSDesk supplies the
desktop interface and passes the user's APK and settings to Lunaria.

Use the parent project's Build-Portable.ps1 to build the Windows executable.
The runtime exposes --list-gamepads for controller discovery and
--check-apk <path> for validating a Sideswipe APK before launch.

Lunaria is licensed under [MPL 2.0](LICENSE). Bundled dependencies retain their
own licenses and notices.
