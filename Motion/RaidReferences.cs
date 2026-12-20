namespace Aero.FPTweak.Motion
{
    // The raid-end point for Motion: drops the game objects the last raid left in statics. Driven from
    // FPTweakPlugin.Update on the edge where the local player disappears.
    internal static class RaidReferences
    {
        static bool _held;

        internal static void Track(EFT.Player mainPlayer)
        {
            if (mainPlayer != null) { _held = true; return; }
            if (!_held) return;
            _held = false;
            Release();
        }

        internal static void Release()
        {
            LookSway.ReleaseRaidReferences();
            Parallax.ReleaseRaidReferences();
            SharedTransitionWeights.ReleaseRaidReferences();
            WeaponNoiseController.ReleaseRaidReferences();
            StanceState.SetPlayer(null);
            Patch_SprintBodyCoupling.LocalMovementContext = null;
            WeaponStatsUpdatePatch.ReleaseRaidReferences();
            Patch_VanillaHeadbobScale.ReleaseRaidReferences();
            Patch_WeaponSizeOverride.ReleaseRaidReferences();
            ShoulderPivotBob.ReleaseRaidReferences();
            SpringTickBlend.ReleaseRaidReferences();
            if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo("[RaidReferences] local player gone: released the last raid's game references");
        }
    }
}
