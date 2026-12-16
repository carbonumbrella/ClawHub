# ClawHub

Unified Windows 11 control hub for MSI Claw handhelds (designed for MSI Claw 8 AI+, Lunar Lake). Combines display tuning, hibernation controls, screen-reactive Ambilight, and gamepad/haptic input helpers into a single lightweight WPF tray application.

[Русская версия](README_RU.md)

## Features

### 1. Display & VRR
- **Intel Arc Sync (VRR) & LFC**: instant switching between `Full 48..120 Hz`, `Stock 60..120 Hz`, `Off (120 Hz)`, and `Off (60 Hz)` via Intel ControlLib + D3D11 verification, with optional logon restore.
- **Custom 16:10 Resolutions**: installs/removes `1600x1000` and `1536x960` EDID overrides for the active internal display.
- **6500K Color Profile**: installs/removes calibrated `6500K` `.icm` profile.
- **Auto-Rotate**: native WinRT `SimpleOrientationSensor` rotation respecting Windows rotation lock.

### 2. Sleep & Power
- **Direct Hibernation**: after confirmation, configures the power buttons and Windows power menu for hibernation and turns off idle sleep in the active power plan.
- **Idle Timers (AC / Battery)**: independent timers for turning off the display and hibernating directly. The hibernation timer runs while ClawHub is active.
- **Restore Power Settings**: restores the settings saved when enabling direct hibernation or resets the active plan's supported power settings to Windows defaults.

### 3. Ambilight
- **DXGI Desktop Duplication + HID `0x0F`**: real-time 9-LED controller lighting (`Ambient`, `Vibrant`, `Static`, `Buttons ABXY`), `15 / 30 / 60 FPS`, display-synced or manual brightness, saturation, smoothness, battery policy (`Normal / Eco 10 FPS / Off on battery`), and live LED preview.

### 4. Input & System
- **Touch Keyboard Haptics**: `WH_KEYBOARD_LL` + `IFrameworkInputPane` short XInput pulse (`Soft 20% / Medium 35% / Strong 60%`).
- **Explorer Gamepad Navigation**: `A` (Enter), `B` (Back), `Y` (Alt+Up), `X` (Context menu) in File Explorer (`CabinetWClass`).
- **Desktop Cursor Navigation**: independent toggle for Desktop (`Progman` / `WorkerW`) with D-Pad arrow keys + repeat, and `A/B/X/Y` actions.
- **Tray & Autostart**: minimal 2-item tray (`Settings` / `Exit`), `--tray`, `--quit`, `--set-autostart on|off`, Auto/Dark/Light theme, and Auto/RU/EN localization.

## Requirements

- Windows 11 (x64)
- [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) (downloaded automatically by the installer if missing)

## Build

Requires `.NET 10 SDK` and optionally `Inno Setup 6` for packaging:

```cmd
build.cmd
```

Outputs:
- `publish\ClawHub.exe`
- `publish\installer\ClawHub-Setup-<version>.exe`
