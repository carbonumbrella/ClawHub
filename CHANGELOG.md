# Changelog

## 0.9.60

- Added an opt-in direct hibernation mode. After confirmation, it sets the power and sleep buttons to Hibernate, shows Hibernate in the Windows power menu, and disables idle sleep in the active plan. The display timeout is preserved.
- Added a separate restore action for the values changed by hibernation mode. Existing settings remain in effect after upgrading until the user explicitly applies the new mode.
- The power page presents direct hibernation as the single setup flow. It recognizes an already configured Windows plan without writing settings or creating a backup.
- Removed the ordinary-sleep panel, SleepStudy UI, wake-source controls, experimental button interception, and automatic sleep-policy reapplication. Historical reports remain available as files.
- Added a confirmed reset of display, sleep, hibernation, and button settings to the Windows defaults for the active plan's personality. No power schemes are removed or recreated.
- Added independent display-off and direct idle-hibernation timers for battery and AC. Selecting a value applies only that timer and power source. Idle hibernation is off by default and uses the Windows hibernation command while ClawHub is running.
- Fixed VRR switching when Intel reports an existing custom profile. If switching fails, ClawHub restores the custom range and frame-time limits.
- Fixed reinstallation of custom resolutions after a driver reinstall. Rollback data is scoped to the current display and driver, and resolution errors are localized.
- Ambilight releases screen capture and the lighting device when the screen turns off. Static lighting also releases screen capture.
