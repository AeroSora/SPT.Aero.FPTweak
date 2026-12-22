using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;

namespace Aero.FPTweak.Fika
{
    // One player's broadcast state: id is the profile id, isTacSprint is the tactical sprint flag (drives
    // WEAPON_SIZE_MODIFIER on the remote BodyAnimator) and isActiveAim is the active aim flag (not used on remote
    // players: the offset stream already contains the active aim pose). The sender sends on change only, never per frame. The server keeps each peer's last packet
    // (FikaNetworkHandler.LastPacketByPeer) for late joiners. Packets go only to peers that have sent one themselves
    // (FikaPeerGate).
    public struct AeroFPTweakPacket : INetSerializable
    {
        public string id;
        public bool   isTacSprint;
        public bool   isActiveAim;
        // Stance: 0 idle, 1 high ready, 2 low ready, 3 patrol, 4 patrol pistol variant. All players run the same DLL,
        // so there is no version field.
        public byte   stance;
        // The sender's live stance and braced layer output (euler degrees, meters), carrying the full curve and
        // keyframe detail. Receivers ease it per observed player and add it in Spring.Get. Sent on change, capped at about 15 Hz
        // while animating.
        public UnityEngine.Vector3 stanceRot;
        public UnityEngine.Vector3 stancePos;

        public AeroFPTweakPacket(string id, bool isTacSprint, bool isActiveAim)
        {
            this.id = id;
            this.isTacSprint = isTacSprint;
            this.isActiveAim = isActiveAim;
            this.stance = 0;
            this.stanceRot = UnityEngine.Vector3.zero;
            this.stancePos = UnityEngine.Vector3.zero;
        }

        // Parameterless constructor: Fika's NetPacketProcessor requires the new() constraint.
        public AeroFPTweakPacket(bool _ = false)
        {
            id = "";
            isTacSprint = false;
            isActiveAim = false;
            stance = 0;
            stanceRot = UnityEngine.Vector3.zero;
            stancePos = UnityEngine.Vector3.zero;
        }

        public void Serialize(NetDataWriter writer)
        {
            writer.Put(id ?? "");
            writer.Put(isTacSprint);
            writer.Put(isActiveAim);
            writer.Put(stance);
            writer.Put(stanceRot.x); writer.Put(stanceRot.y); writer.Put(stanceRot.z);
            writer.Put(stancePos.x); writer.Put(stancePos.y); writer.Put(stancePos.z);
        }

        public void Deserialize(NetDataReader reader)
        {
            reader.Get(out id);
            reader.Get(out isTacSprint);
            reader.Get(out isActiveAim);
            reader.Get(out stance);
            stanceRot = new UnityEngine.Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
            stancePos = new UnityEngine.Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
        }

        public static void OnReceived(AeroFPTweakPacket packet, NetPeer peer)
        {
            // Server relay: clients send to the server only, without Fika's own forwarding, which would also reach
            // players who do not have the mod. The server passes each received packet on to the other peers that have
            // it (FikaPeerGate), skipping the origin peer. A headless server has no player body of its own, so relaying
            // is all it does with client packets.
            if (FikaBackendUtils.IsServer)
            {
                // Log only when a flag changes: offset packets stream at about 15 Hz while a stance animates and
                // would flood the log.
                bool logRelay = true;
                if (peer != null)
                {
                    if (FikaNetworkHandler.LastPacketByPeer.TryGetValue(peer.Id, out var prev))
                        logRelay = prev.isTacSprint != packet.isTacSprint
                                || prev.isActiveAim != packet.isActiveAim
                                || prev.stance != packet.stance;
                    FikaNetworkHandler.LastPacketByPeer[peer.Id] = packet; // late-joiner cache
                }
                FikaNetworkHandler.OnServerReceived(peer);
                AeroFPTweakPacket relay = packet;
                FikaNetworkHandler.SendToSupportingPeers(ref relay, peer?.Id ?? -1);
                if (logRelay && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog)
                    Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                        $"[Aero.FPTweak.Fika] SERVER relay tac={packet.isTacSprint} aim={packet.isActiveAim} stance={packet.stance} id={packet.id}");
            }
            else
            {
                FikaNetworkHandler.OnClientReceived();
            }

            FikaNetworkHandler.ApplyRemoteState(packet);
        }
    }
}
