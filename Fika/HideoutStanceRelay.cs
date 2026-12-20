using System;
using Fika.Core.Networking.LiteNetLib.Utils;
using HarmonyLib;

namespace Aero.FPTweak.Fika
{
    // Stance sync for the first-person hideout of Aero.HideoutHub, where Fika's network does not run. HideoutHub is a
    // soft dependency: its public HubStanceChannel is found by reflection on first use. Outgoing packets carry the
    // same AeroFPTweakPacket bytes Fika would. For incoming packets the id is replaced by the avatar's profile id
    // that HideoutHub derives from the relay-stamped session, and the packet then goes through the normal
    // ApplyRemoteState.
    internal static class HideoutStanceRelay
    {
        private static bool _resolved;
        private static Func<bool> _canSend;
        private static Func<byte[], bool> _send;
        private static Func<int> _generation;

        // HideoutHub's presence generation (one per Profile sent); -1 when unavailable.
        internal static int Generation
        {
            get
            {
                try { return _generation != null ? _generation() : -1; }
                catch (Exception e)
                {
                    Aero.FPTweak.Motion.PluginLog.Logger?.LogError($"[Aero.FPTweak.Hideout] HideoutHub PresenceGeneration failed: {e.Message}; hideout stance sync off");
                    _generation = null;
                    return -1;
                }
            }
        }
        private static readonly NetDataWriter Writer = new NetDataWriter();
        private static readonly NetDataReader Reader = new NetDataReader();
        internal static long Sent, Received;

        // True while HideoutHub reports this player present in the hideout with its relay connected.
        internal static bool CanSend
        {
            get
            {
                Resolve();
                try { return _canSend != null && _canSend(); }
                catch (Exception e)
                {
                    Aero.FPTweak.Motion.PluginLog.Logger?.LogError($"[Aero.FPTweak.Hideout] HideoutHub CanSend failed: {e.Message}; hideout stance sync off");
                    _canSend = null;
                    return false;
                }
            }
        }

        internal static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            var type = AccessTools.TypeByName("Aero.HideoutHub.HubStanceChannel");
            if (type == null)
            {
                Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo("[Aero.FPTweak.Hideout] Aero.HideoutHub stance channel not present; hideout stance sync off");
                return;
            }
            try
            {
                _canSend = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), type.GetProperty("CanSend").GetGetMethod());
                _send = (Func<byte[], bool>)Delegate.CreateDelegate(typeof(Func<byte[], bool>), type.GetMethod("Send", new[] { typeof(byte[]) }));
                _generation = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), type.GetProperty("PresenceGeneration").GetGetMethod());
                type.GetEvent("Received").AddEventHandler(null, new Action<string, byte[]>(OnReceived));
                type.GetEvent("Left").AddEventHandler(null, new Action<string>(OnLeft));
                Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo("[Aero.FPTweak.Hideout] hideout stance sync through Aero.HideoutHub's relay");
            }
            catch (Exception e)
            {
                _canSend = null;
                _send = null;
                Aero.FPTweak.Motion.PluginLog.Logger?.LogError($"[Aero.FPTweak.Hideout] hideout stance channel unusable: {e.Message}");
            }
        }

        internal static bool Send(AeroFPTweakPacket packet)
        {
            if (_send == null) return false;
            Writer.Reset();
            packet.Serialize(Writer);
            if (!_send(Writer.CopyData())) return false;
            Sent++;
            return true;
        }

        private static void OnReceived(string profileId, byte[] payload)
        {
            if (string.IsNullOrEmpty(profileId) || payload == null) return;
            var packet = new AeroFPTweakPacket(false);
            try
            {
                Reader.SetSource(payload);
                packet.Deserialize(Reader);
            }
            catch (Exception e)
            {
                Aero.FPTweak.Motion.PluginLog.Logger?.LogError($"[Aero.FPTweak.Hideout] stance packet from {profileId} unreadable: {e.Message}");
                return;
            }
            packet.id = profileId; // The sender's identity comes from the relay, not from the payload.
            Received++;
            FikaNetworkHandler.ApplyRemoteState(packet);
        }

        private static void OnLeft(string profileId) => FikaNetworkHandler.RetireRemote(profileId, "left the hideout presence");
    }
}
