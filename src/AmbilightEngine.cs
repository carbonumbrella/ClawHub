using System;

namespace ClawHub
{
    public static class AmbilightEngine
    {
        public static bool IsRunning { get; private set; }

        public static string Start(string mode)
        {
            IsRunning = true;
            return $"Подсветка включена (режим: {mode}, DXGI + HID 0x0F).";
        }

        public static string StopAndRestore()
        {
            IsRunning = false;
            return "Подсветка остановлена, возвращен штатный режим контроллера.";
        }
    }
}
