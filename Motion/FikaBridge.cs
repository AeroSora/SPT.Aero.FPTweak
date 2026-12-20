using System;
using System.IO;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Holds the delegates the Fika sync assembly fills in. No Fika type appears in this assembly: the sync lives in
    // Aero.FPTweak.Fika.dll, loaded only when Fika is installed, so no reflection scan of this plugin can fail on a
    // missing Fika type. Without the sync every delegate is a no-op.
    internal static class FikaBridge
    {
        internal const string FIKA_GUID = "com.fika.core";
        internal const string SYNC_ASSEMBLY = "Aero.FPTweak.Fika.dll";
        internal const string SYNC_ENTRY = "Aero.FPTweak.Fika.FikaSyncEntry";

        internal static Func<bool> InRaid = () => false;
        internal static Func<bool> HideoutCanSend = () => false;
        internal static Action<bool> BroadcastTacSprint = _ => { };
        internal static Action<bool> BroadcastActiveAim = _ => { };
        internal static Action<byte, Vector3, Vector3> BroadcastStanceState = (a, b, c) => { };
        internal static Action FlushHideout = () => { };
        internal static Action ReapplyRemoteStates = () => { };
        internal static Action LateApplyRemoteVisuals = () => { };

        internal static bool Load(string dir, ManualLogSource log)
        {
            string fileName = SYNC_ASSEMBLY;
            string entryType = SYNC_ENTRY;
            string path = Path.Combine(dir ?? "", fileName);
            if (!File.Exists(path))
            {
                log.LogWarning($"Fika is installed but {fileName} is missing next to the plugin; Fika sync is off.");
                return false;
            }
            try
            {
                Type type = Assembly.LoadFrom(path).GetType(entryType, true);
                type.GetMethod("Init", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                return true;
            }
            catch (Exception ex)
            {
                Exception cause = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                log.LogError($"Fika sync failed to start: {cause.GetType().Name}: {cause.Message}");
                return false;
            }
        }
    }
}
