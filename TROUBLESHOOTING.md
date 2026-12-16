# Troubleshooting

## Custom resolutions cannot be reinstalled after a driver reinstall

Windows gave the MSI Claw's internal display a new device instance path after an Intel driver reinstall. The old EDID snapshot blocked installation because its path pointed to the previous instance. The old backup alone also made the Remove button available.

ClawHub now checks the active display and its actual overrides. New snapshots are tied to the display path, physical EDID, and driver packages. A clean display needs no snapshot. Removal only changes branches that still contain a recognized ClawHub or legacy Resolution Pack override. A temporary registry fixture verified clean install and removal, preservation of unrelated values, restoration of a previous override, and rollback after a write failure.

## VRR controls fail when Intel reports a custom profile

Intel Arc driver 32.0.101.9261 reported an active `CUSTOM` profile at 48–60 Hz on the Claw 8 AI+. ClawHub previously rejected any current profile outside its three selectable presets before calling the Intel setter. Check the driver-reported profile and display refresh rate when the controls appear to accept a click without switching.

ClawHub now displays the actual profile, allows switching from an Intel-defined profile, and restores the custom range and frame-time limits if the change fails. Verified on the device by switching from `CUSTOM` to `EXCELLENT` at 120 Hz and by requesting an unavailable refresh rate to exercise rollback.

## Silent setup waits at --set-autostart

During an upgrade from 0.9.40 the .NET apphost displayed an error dialog in a noninteractive profile before the managed command ran. Setup waited for the dialog. The original runtime error was not recoverable from the dialog.

Setup and uninstall now suppress apphost dialogs for background commands. Setup logs the exit status on failure and retries once. Check the setup log for both --quit and --set-autostart. A silent upgrade with autostart off followed by uninstall completed without reboot in a fresh Windows profile.

## ClawHub exits after an EXE-only update

A self-contained publish can run from its output directory and fail when only the EXE is copied to the installation directory. In this case, the Application log recorded a .NET Runtime error at WPF's `SetWindowLongPtrWndProc` because the installed EXE could not load `PresentationNative_cor3.dll`.

The project embeds native libraries when publishing as a single file. For a local EXE-only update, publish to a fresh directory and verify the copied executable in the installation directory. Check that the settings window opens and that only one ClawHub instance remains running.

## Screen-off timeout in direct hibernation mode

The mode disables the idle sleep timeout in the selected plan and preserves the separate display timeout. Windows can record the beginning of a Modern Standby episode while the system is still in the Screen Off phase. Check the exit payload and SleepStudy before concluding that the machine slept.

On December 14 the MSI Claw 8 AI+ A2VM was plugged in with the standby timeout set to zero and the display timeout set to 600 seconds. SleepStudy recorded Video Idle Timeout at 20:23:52 followed by 28 minutes and 18 seconds in Screen Off. Kernel-Power event 507 at 20:52:10 reported `SleepEntered=false` and `SleepDurationInUs=0`. This establishes that the display can time out without regular sleep under those settings on AC. The mode itself was not applied during this check.
