namespace Aero.FPTweak.Motion
{
    // Body animator state of the local player.
    internal static class AnimStateReader
    {
        internal const int _Running = -244792566;
        const int BLINDFIRE_A = -1271366218;
        const int BLINDFIRE_B = 1276948056;

        public static int CurrentBodyHash { get; private set; }

        public static bool IsBlindfire => CurrentBodyHash == BLINDFIRE_A || CurrentBodyHash == BLINDFIRE_B;

        public static bool IsRunning => CurrentBodyHash == _Running;

        public static void SetCurrentBodyAnimState(int hash) => CurrentBodyHash = hash;
    }
}
