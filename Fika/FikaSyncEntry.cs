using Aero.FPTweak.Motion;

namespace Aero.FPTweak.Fika
{
    // Entry point the main plugin calls by reflection once Fika is known to be installed.
    public static class FikaSyncEntry
    {
        public static void Init()
        {
            FikaNetworkHandler.Subscribe();
            PatchRegistration.Register("FikaObserved", PatchRegistration.NoRequirements,
                new ObservedStanceOffsetPatch(), new ObservedSpringGetPatch());

            FikaBridge.InRaid = () => FikaNetworkHandler.NetworkManager != null;
            FikaBridge.HideoutCanSend = () => HideoutStanceRelay.CanSend;
            FikaBridge.BroadcastTacSprint = FikaNetworkHandler.BroadcastTacSprint;
            FikaBridge.BroadcastActiveAim = FikaNetworkHandler.BroadcastActiveAim;
            FikaBridge.BroadcastStanceState = FikaNetworkHandler.BroadcastStanceState;
            FikaBridge.FlushHideout = FikaNetworkHandler.FlushHideout;
            FikaBridge.ReapplyRemoteStates = FikaNetworkHandler.ReapplyRemoteStates;
            FikaBridge.LateApplyRemoteVisuals = FikaNetworkHandler.LateApplyRemoteVisuals;
        }
    }
}
