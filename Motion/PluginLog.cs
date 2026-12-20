using BepInEx.Logging;

namespace Aero.FPTweak.Motion
{
    public static class PluginLog
    {
        public static ManualLogSource Logger;

        public static void LogError(string toPrint) => Logger?.LogError(toPrint);

        public static void LogWarning(string toPrint) => Logger?.LogWarning(toPrint);

        public static void LogInfo(string toPrint) => Logger?.LogInfo(toPrint);
    }
}
