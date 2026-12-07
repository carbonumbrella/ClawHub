using System;

namespace ClawHub
{
    public static class InputEngine
    {
        public static bool IsHapticsEnabled { get; private set; }
        public static bool IsAutoRotateEnabled { get; private set; }

        public static string EnableAll()
        {
            IsHapticsEnabled = true;
            IsAutoRotateEnabled = true;
            return "Виброотклик клавиатуры (XInput) и автоповорот экрана (WinRT) включены.";
        }

        public static string DisableAll()
        {
            IsHapticsEnabled = false;
            IsAutoRotateEnabled = false;
            return "Виброотклик и перехват автоповорота отключены.";
        }
    }
}
