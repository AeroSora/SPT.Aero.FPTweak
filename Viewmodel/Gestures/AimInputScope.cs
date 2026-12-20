using System;

namespace Aero.FPTweak.Gestures
{
    // The player's aim key is being translated; only these ADS-off requests are held back by the tap-ADS sustain.
    // Entered around EFT.FirearmHandsInputTranslator.TranslateCommand: the aim commands (ToggleAlternativeShooting,
    // EndAlternativeShooting) mark the scope as the player's aim input, and any other command leaves it unmarked.
    public static class AimInputScope
    {
        private static int _depth;
        private static bool _aimCommand;

        public static void Enter(bool isAimCommand)
        {
            _depth++;
            if (_depth == 1) _aimCommand = isAimCommand;
        }

        public static void Exit()
        {
            if (_depth > 0) _depth--;
            if (_depth == 0) _aimCommand = false;
        }

        public static bool IsPlayerAimInput => _depth > 0 && _aimCommand;

        public static void Reset()
        {
            _depth = 0;
            _aimCommand = false;
        }
    }
}
