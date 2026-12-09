# Troubleshooting

## ClawHub exits after an EXE-only update

A self-contained publish can run from its output directory and fail when only the EXE is copied to the installation directory. In this case, the Application log recorded a .NET Runtime error at WPF's `SetWindowLongPtrWndProc` because the installed EXE could not load `PresentationNative_cor3.dll`.

The project embeds native libraries when publishing as a single file. For a local EXE-only update, publish to a fresh directory and verify the copied executable in the installation directory. Check that the settings window opens and that only one ClawHub instance remains running.
