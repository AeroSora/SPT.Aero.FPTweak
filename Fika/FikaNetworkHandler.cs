using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.Animations;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;

namespace Aero.FPTweak.Fika
{
    // Fika network handler for Aero.FPTweak. It broadcasts the local player's tactical sprint and active aim flags
    // and the stance offset stream to peers, and applies received state to the remote players. Subscribe hooks the
    // Fika lifecycle events (network manager created, peer connected, network manager destroyed). A tactical sprint
    // flip sets WEAPON_SIZE_MODIFIER to 2 on the remote BodyAnimatorCommon, the same animator parameter the local
    // StanceManager tactical sprint path uses. The active aim flag itself is not used on remote players, because the
    // offset stream already contains the active aim pose.
    public static class FikaNetworkHandler
    {
        internal static AeroFPTweakPacket    OwnPacket;
        internal static IFikaNetworkManager NetworkManager;

        // Per-peer opt-in: packets go only to peers that have sent an Aero.FPTweak packet.
        private static readonly FikaPeerGate<NetPeer> Gate =
            new FikaPeerGate<NetPeer>(p => p.Id, p => p.ConnectionState == ConnectionState.Connected);
        private static bool _heldLogged;

        // Server side: the last packet per peer, replayed to late joiners.
        internal static readonly Dictionary<int, AeroFPTweakPacket> LastPacketByPeer =
            new Dictionary<int, AeroFPTweakPacket>();

        // Host: sends a packet to every connected peer that has the mod, except skipPeerId. Returns how many got it.
        internal static int SendToSupportingPeers(ref AeroFPTweakPacket packet, int skipPeerId)
        {
            int count = 0;
            foreach (var peer in Gate.Targets(skipPeerId))
            {
                NetworkManager.SendDataToPeer(ref packet, DeliveryMethod.ReliableUnordered, peer);
                count++;
            }
            foreach (int id in Gate.PrunedIds) LastPacketByPeer.Remove(id);
            return count;
        }

        // Host: a packet arrived from this peer; the first one is its hello.
        internal static void OnServerReceived(NetPeer peer)
        {
            if (peer != null && Gate.NoteHostReceived(peer))
            {
                EnsureOwnId();
                AeroFPTweakPacket own = OwnPacket;
                NetworkManager.SendDataToPeer(ref own, DeliveryMethod.ReliableUnordered, peer);
                foreach (KeyValuePair<int, AeroFPTweakPacket> pair in LastPacketByPeer)
                {
                    if (pair.Key == peer.Id) continue;
                    AeroFPTweakPacket relay = pair.Value;
                    NetworkManager.SendDataToPeer(ref relay, DeliveryMethod.ReliableUnordered, peer);
                }
                if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                    $"[Aero.FPTweak.Fika] peer {peer.Id} has Aero.FPTweak; added to stance sync");
            }
        }

        // Client: the host's first packet arrived; answer with the local state.
        internal static void OnClientReceived()
        {
            if (Gate.NoteClientReceived())
            {
                if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                    "[Aero.FPTweak.Fika] host has Aero.FPTweak; stance sync on");
                if (EnsureOwnId())
                {
                    AeroFPTweakPacket packet = OwnPacket;
                    NetworkManager.SendData(ref packet, DeliveryMethod.ReliableUnordered, false);
                }
            }
        }

        // Remote tactical sprint states, keyed by profile id. A single SetFloat on packet receive is overwritten by
        // per-frame animator writes on the observed player (Fika state replication and the game's own weapon-size
        // updates), so the state is re-applied every frame. While an entry is true, ReapplyRemoteStates (called every
        // frame from FPTweakPlugin) rewrites WEAPON_SIZE_MODIFIER to 2. On false it restores the natural cell size
        // once and drops the entry so the game resumes control.
        private static readonly Dictionary<string, bool> _remoteTacStates =
            new Dictionary<string, bool>();

        // Offset stream: the sender broadcasts the live output of its first-person stance and braced layers
        // (rate-capped, on change). The receiver eases it per observed player in the ProcessEffectors postfix and
        // binds it to that player's hands springs. Patrol uses the game's own SetPatrol animator bool, because the full-body animation beats a
        // weapon-only rotation, and the stream is zeroed on the receiver while patrol is set so the two channels do
        // not double up.
        private class RemoteTarget
        {
            public byte Stance;
            public UnityEngine.Vector3 Rot, Pos;
            public bool Tac, Aim; // last-logged flags (receive log gating)
        }
        private static readonly Dictionary<string, RemoteTarget> _remoteTargets =
            new Dictionary<string, RemoteTarget>();

        private class RemoteStanceFx
        {
            // Eased offsets bridge the 15 Hz packet cadence to per-frame motion. They are eased in the
            // ProcessEffectors postfix and added to the observed hands springs' Spring.Get result in
            // ObservedSpringGetPatch, the same route the sender uses.
            public UnityEngine.Vector3 PoseEased;
            public UnityEngine.Vector3 PosEased;
            public bool PatrolSet;
            public bool Retired; // tracking ended; drop its PWA binding
            public bool WasAiming; // last observed aim state, for the log
        }
        private static readonly Dictionary<string, RemoteStanceFx> _remoteStanceFx =
            new Dictionary<string, RemoteStanceFx>();
        private static readonly HashSet<string> _spikeLogged = new HashSet<string>();

        // ProceduralWeaponAnimation to its owning player, for the ProcessEffectors postfix gate. The field refs are
        // cached so there is no per-call reflection.
        private static readonly HarmonyLib.AccessTools.FieldRef<ProceduralWeaponAnimation, EFT.Player.FirearmController> _pwaFcRef =
            HarmonyLib.AccessTools.FieldRefAccess<ProceduralWeaponAnimation, EFT.Player.FirearmController>("_firearmController");
        private static readonly HarmonyLib.AccessTools.FieldRef<EFT.Player.FirearmController, EFT.Player> _fcPlayerRef =
            HarmonyLib.AccessTools.FieldRefAccess<EFT.Player.FirearmController, EFT.Player>("_player");

        // Postfix body for ObservedStanceOffsetPatch. Eases the streamed stance offset for a remote player once per
        // call and binds it to that player's hands springs; ObservedSpringGetPatch adds it in Spring.Get. Patrol
        // uses the native SetPatrol and gets no offset. The local player (IsYourPlayer) uses the first-person path
        // and is skipped.
        public static void ApplyObservedStanceOffset(ProceduralWeaponAnimation pwa, float deltaTime)
        {
            if (pwa == null || _remoteTargets.Count == 0) return;

            var fc = _pwaFcRef(pwa);
            if (fc == null) return;
            var player = _fcPlayerRef(fc);
            if (player == null || player.IsYourPlayer) return;
            if (!_remoteTargets.TryGetValue(player.ProfileId, out var tgt)) return;

            bool patrol = tgt.Stance == 3 || tgt.Stance == 4;
            UnityEngine.Vector3 rotTarget = patrol ? UnityEngine.Vector3.zero : tgt.Rot;
            UnityEngine.Vector3 posTarget = patrol ? UnityEngine.Vector3.zero : tgt.Pos;

            if (!_remoteStanceFx.TryGetValue(player.ProfileId, out var fx))
            {
                fx = new RemoteStanceFx();
                _remoteStanceFx[player.ProfileId] = fx;
            }

            float k = 1f - UnityEngine.Mathf.Exp(-12f * UnityEngine.Mathf.Max(deltaTime, 0f));
            fx.PoseEased = UnityEngine.Vector3.Lerp(fx.PoseEased, rotTarget, k);
            fx.PosEased  = UnityEngine.Vector3.Lerp(fx.PosEased,  posTarget, k);
            var hands = pwa.HandsContainer;
            if (hands == null) return;
            if (BindSpring(hands.HandsRotation, fx, true) | BindSpring(hands.HandsPosition, fx, false))
                if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                    $"[Aero.FPTweak.Fika] observed stance offset bound to the hands springs of {player.ProfileId} (added to Spring.Get, 1:1 with the sender)");
        }

        // Observed hands spring to its player's eased stance offset, read by ObservedSpringGetPatch.
        private struct SpringFx { public RemoteStanceFx Fx; public bool Rotation; }
        private static readonly Dictionary<Spring, SpringFx> _fxBySpring = new Dictionary<Spring, SpringFx>();

        private static bool BindSpring(Spring spring, RemoteStanceFx fx, bool rotation)
        {
            if (spring == null) return false;
            if (_fxBySpring.TryGetValue(spring, out var had) && had.Fx == fx) return false;
            _fxBySpring[spring] = new SpringFx { Fx = fx, Rotation = rotation };
            return true;
        }

        // Adds a remote player's eased stance offset to its hands spring's Spring.Get result, the same place the
        // sender's SpringGetPatch adds it, so the observer shows the sender's offset 1:1. Adding it to Spring.Zero
        // instead would double it: Spring.FixedUpdate pulls Current toward Zero (Velocity -= (Current - Zero) *
        // ReturnSpeed) and Get returns Zero + Current, so at rest the observer would show twice the offset, with the
        // spring's overshoot on every change.
        public static void ApplyObservedSpringGet(Spring spring, ref UnityEngine.Vector3 result)
        {
            if (_fxBySpring.Count == 0 || !_fxBySpring.TryGetValue(spring, out var entry)) return;
            if (entry.Fx.Retired) { _fxBySpring.Remove(spring); return; } // remote state was cleaned up
            result += entry.Rotation ? entry.Fx.PoseEased : entry.Fx.PosEased;
        }

        // Wires the Fika lifecycle events. Call once from FPTweakPlugin.Awake after detecting Fika.
        public static void Subscribe()
        {
            FikaEventDispatcher.SubscribeEvent<PeerConnectedEvent>(PeerConnectedEventHandler);
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(FikaNetworkManagerCreatedEventHandler);
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(FikaNetworkManagerDestroyedEventHandler);
        }

        private static void PeerConnectedEventHandler(PeerConnectedEvent e)
        {
            EnsureOwnId(); // fill from MainPlayer if the creation-time seed was empty
            AeroFPTweakPacket packet = OwnPacket;
            if (FikaBackendUtils.IsServer)
            {
                Gate.ForgetPeer(e.Peer.Id);
                LastPacketByPeer.Remove(e.Peer.Id);
                if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                    $"[Aero.FPTweak.Fika] peer {e.Peer.Id} connected; waiting for its hello");
            }
            else
            {
                e.NetworkManager.SendData(ref packet, DeliveryMethod.ReliableUnordered, false);
            }
        }

        private static void FikaNetworkManagerCreatedEventHandler(FikaNetworkManagerCreatedEvent e)
        {
            Gate.Reset();
            _heldLogged = false;
            NetworkManager = e.Manager;
            e.Manager.RegisterPacket<AeroFPTweakPacket, NetPeer>(AeroFPTweakPacket.OnReceived);

            // Headless: no local player profile; the packet is still registered so relays parse.
            if (FikaBackendUtils.IsHeadless)
            {
                OwnPacket = new AeroFPTweakPacket(false);
                return;
            }

            // This event fires during matchmaking, before GameWorld and MainPlayer exist, so MainPlayer?.ProfileId
            // would always be empty, and ApplyRemoteState drops empty-id packets on every receiver. The id is seeded
            // from FikaBackendUtils.Profile, which is available before the raid, and EnsureOwnId re-checks it against
            // the in-raid MainPlayer at every broadcast. That also corrects the scav case, since
            // FikaBackendUtils.Profile defaults to the PMC profile.
            string ownId = "";
            try { ownId = FikaBackendUtils.Profile?.ProfileId ?? ""; }
            catch (System.Exception ex)
            {
                Aero.FPTweak.Motion.PluginLog.Logger?.LogWarning(
                    $"[Aero.FPTweak.Fika] own profile id not readable before the raid ({ex.Message}); filled from MainPlayer at the first send");
            }
            OwnPacket = new AeroFPTweakPacket(ownId, false, false);
        }

        // Guarantees OwnPacket.id matches the in-raid player before a send. Returns false (skip the send) when no id
        // is resolvable yet, because every receiver would drop an empty id.
        private static bool EnsureOwnId()
        {
            var mp = Comfort.Common.Singleton<EFT.GameWorld>.Instance?.MainPlayer;
            if (mp != null && !string.IsNullOrEmpty(mp.ProfileId) && OwnPacket.id != mp.ProfileId)
                OwnPacket.id = mp.ProfileId;
            return !string.IsNullOrEmpty(OwnPacket.id);
        }

        private static void FikaNetworkManagerDestroyedEventHandler(FikaNetworkManagerDestroyedEvent e)
        {
            Gate.Reset();
            _heldLogged = false;
            NetworkManager = default;
            OwnPacket = default;
            LastPacketByPeer.Clear();
            _remoteTacStates.Clear();
            _remoteTargets.Clear();
            _remoteStanceFx.Clear();
            _fxBySpring.Clear();
            _spikeLogged.Clear();
        }

        // In the hideout there is no Fika network. The Broadcast methods only mark the packet changed, and
        // FlushHideout sends the whole current packet at most 15 times a second. A flag or stance byte change is
        // therefore never lost to the relay's 20 frames/s cap: a throttled change stays dirty and goes out with the
        // next flush.
        private const float HIDEOUT_SEND_INTERVAL = 1f / 15f;
        private static bool _hideoutDirty;
        private static float _nextHideoutSend;

        private static bool InHideout => NetworkManager == null && HideoutStanceRelay.CanSend;

        // Returns what happened to the packet, for the log, or null when it was held back.
        private static string SendOwn()
        {
            if (NetworkManager == null) { _hideoutDirty = true; return "TX queued for the hideout"; }
            AeroFPTweakPacket packet = OwnPacket;
            if (FikaBackendUtils.IsServer) return $"TX to {SendToSupportingPeers(ref packet, -1)} peer(s)";
            if (!Gate.ClientMaySend && !_heldLogged)
            {
                _heldLogged = true;
                if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                    "[Aero.FPTweak.Fika] stream held until the host answers");
            }
            if (!Gate.ClientMaySend) return null;
            // To the host only. With broadcast on, Fika forwards the packet to every other client, also to those without
            // the mod; the host relays it to the peers that have it (SendToSupportingPeers).
            NetworkManager.SendData(ref packet, DeliveryMethod.ReliableUnordered, false);
            return "TX to the host";
        }

        // Called once per frame from FPTweakPlugin after the Broadcast calls.
        public static void FlushHideout()
        {
            if (NetworkManager != null) return;
            if (!HideoutStanceRelay.CanSend) { _hideoutDirty = false; return; }
            // A new presence generation (entry, reconnect, re-announce) gets one snapshot of the current state even
            // when nothing changed, because the relay dropped the stored stance when this player left or
            // disconnected.
            int generation = HideoutStanceRelay.Generation;
            bool snapshot = generation != _hideoutSentGeneration;
            if (!_hideoutDirty && !snapshot) return;
            if (UnityEngine.Time.time < _nextHideoutSend) return;
            if (!EnsureOwnId()) return;
            if (!HideoutStanceRelay.Send(OwnPacket)) return;
            _hideoutDirty = false;
            _hideoutSentGeneration = generation;
            _nextHideoutSend = UnityEngine.Time.time + HIDEOUT_SEND_INTERVAL;
            if (snapshot && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog)
                Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo($"[Aero.FPTweak.Hideout] stance snapshot sent for presence generation {generation} " +
                                                    $"(stance={OwnPacket.stance} aim={OwnPacket.isActiveAim} tac={OwnPacket.isTacSprint})");
        }

        private static int _hideoutSentGeneration = -1;

        // Drops one remote player's stance state, the same retirement LateApplyRemoteVisuals performs when a player
        // goes idle, for a hideout avatar that left or was removed.
        public static void RetireRemote(string id, string why)
        {
            if (string.IsNullOrEmpty(id)) return;
            bool had = _remoteTargets.Remove(id);
            if (_remoteStanceFx.TryGetValue(id, out var fx))
            {
                fx.Retired = true;
                _remoteStanceFx.Remove(id);
                had = true;
            }
            var stale = new List<Spring>();
            foreach (var pair in _fxBySpring)
                if (pair.Value.Fx == fx || pair.Value.Fx.Retired) stale.Add(pair.Key);
            foreach (var spring in stale) _fxBySpring.Remove(spring);
            _remoteTacStates.Remove(id);
            _spikeLogged.Remove(id);
            if (had && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo($"[Aero.FPTweak.Fika] remote state retired for {id} ({why})");
        }

        public static void BroadcastTacSprint(bool isTacSprint)
        {
            if (NetworkManager == null && !InHideout) return;
            if (OwnPacket.isTacSprint == isTacSprint) return;
            if (!EnsureOwnId()) return; // no id yet: receivers would drop it anyway
            OwnPacket.isTacSprint = isTacSprint;
            string sent = SendOwn();
            // Rare (state flips only); logged while routine logging is on so sync issues show in the log.
            if (sent != null && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo($"[Aero.FPTweak.Fika] {sent}: tac={isTacSprint} id={OwnPacket.id}");
        }

        public static void BroadcastActiveAim(bool isActiveAim)
        {
            if (NetworkManager == null && !InHideout) return;
            if (OwnPacket.isActiveAim == isActiveAim) return;
            if (!EnsureOwnId()) return; // no id yet: receivers would drop it anyway
            OwnPacket.isActiveAim = isActiveAim;
            string sent = SendOwn();
            if (sent != null && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo($"[Aero.FPTweak.Fika] {sent}: aim={isActiveAim} id={OwnPacket.id}");
        }

        // Offset stream throttling.
        private const float OFFSET_SEND_INTERVAL = 1f / 15f;
        private const float OFFSET_ROT_EPS_SQR = 0.0625f; // 0.25 degree step
        private const float OFFSET_POS_EPS_SQR = 2.5e-7f; // 0.5 mm step
        private static float _nextOffsetSend;

        // Broadcasts the stance byte (patrol channel) and the live stance and braced layer offset. A byte change
        // sends immediately. Offset-only changes are rate-capped to 15 Hz and sent only when the value moved past a
        // small epsilon, so idle costs no packets. Pending changes persist until sent because the comparison is
        // against the last sent value.
        public static void BroadcastStanceState(byte stance, UnityEngine.Vector3 rot, UnityEngine.Vector3 pos)
        {
            if (NetworkManager == null && !InHideout) return;

            bool byteChanged = OwnPacket.stance != stance;
            bool offsetChanged =
                (rot - OwnPacket.stanceRot).sqrMagnitude > OFFSET_ROT_EPS_SQR ||
                (pos - OwnPacket.stancePos).sqrMagnitude > OFFSET_POS_EPS_SQR;
            if (!byteChanged && !offsetChanged) return;
            if (!byteChanged && UnityEngine.Time.time < _nextOffsetSend) return;
            if (!EnsureOwnId()) return; // no id yet: receivers would drop it anyway

            OwnPacket.stance = stance;
            OwnPacket.stanceRot = rot;
            OwnPacket.stancePos = pos;
            string sent = SendOwn();
            _nextOffsetSend = UnityEngine.Time.time + OFFSET_SEND_INTERVAL;
            if (sent != null && byteChanged && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog)
                Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo($"[Aero.FPTweak.Fika] {sent}: stance={stance} id={OwnPacket.id}");
        }

        // Records a received packet's state; the per-frame re-apply does the animator writes (see the
        // _remoteTacStates note).
        public static void ApplyRemoteState(AeroFPTweakPacket packet)
        {
            if (string.IsNullOrEmpty(packet.id)) return;

            // Store the target; the per-frame apply eases toward it and drops it once it is back at zero. Log only
            // when a flag changes, because offset packets stream.
            bool logRx = true;
            if (!_remoteTargets.TryGetValue(packet.id, out var tgt))
            {
                tgt = new RemoteTarget();
                _remoteTargets[packet.id] = tgt;
            }
            else
            {
                logRx = tgt.Stance != packet.stance || tgt.Tac != packet.isTacSprint
                     || tgt.Aim != packet.isActiveAim;
            }
            tgt.Stance = packet.stance;
            tgt.Rot = packet.stanceRot;
            tgt.Pos = packet.stancePos;
            tgt.Tac = packet.isTacSprint;
            tgt.Aim = packet.isActiveAim;

            if (logRx && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog)
                Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                    $"[Aero.FPTweak.Fika] RX tac={packet.isTacSprint} aim={packet.isActiveAim} stance={packet.stance} id={packet.id}");

            if (packet.isTacSprint)
                _remoteTacStates[packet.id] = true;
            else if (_remoteTacStates.ContainsKey(packet.id))
                _remoteTacStates[packet.id] = false; // restore once, then the entry is dropped

            // packet.isActiveAim is not used on remote players: the offset stream already contains the active
            // aim pose.
        }

        // Called every frame from FPTweakPlugin (Fika-gated). Re-asserts the tactical sprint WEAPON_SIZE_MODIFIER on
        // remote players so per-frame animator writes on the observed player cannot overwrite it. False entries
        // restore the natural cell size once and are removed so the game resumes control.
        public static void ReapplyRemoteStates()
        {
            if (_remoteTacStates.Count == 0) return;
            var gw = Comfort.Common.Singleton<EFT.GameWorld>.Instance;
            var list = gw?.AllAlivePlayersList;
            if (list == null) return;

            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p == null || p.IsYourPlayer || p.BodyAnimatorCommon == null) continue;
                if (!_remoteTacStates.TryGetValue(p.ProfileId, out bool tac)) continue;

                if (tac)
                {
                    p.BodyAnimatorCommon.SetFloat(
                        EFT.PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH, 2f);
                }
                else
                {
                    float natural = (p.HandsController is EFT.Player.FirearmController fc && fc.Item != null)
                        ? fc.Item.CalculateCellSize().X : 1f;
                    p.BodyAnimatorCommon.SetFloat(
                        EFT.PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH, natural);
                    _remoteTacStates.Remove(p.ProfileId);
                }
            }
        }

        // Per-frame (LateUpdate) remote stance side channels: the native patrol animation (SetPatrol bool), the
        // remote aim diagnostic log and target cleanup. The streamed offset itself is not here; it is eased in the
        // ProcessEffectors postfix (ApplyObservedStanceOffset) and added in Spring.Get. Everything here is an animator parameter or bookkeeping, so LateUpdate timing is fine.
        public static void LateApplyRemoteVisuals()
        {
            if (_remoteTargets.Count == 0) return;
            var gw = Comfort.Common.Singleton<EFT.GameWorld>.Instance;
            var list = gw?.AllAlivePlayersList;
            if (list == null) return;

            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p == null || p.IsYourPlayer) continue;
                if (!_remoteTargets.TryGetValue(p.ProfileId, out var tgt)) continue;

                if (!_remoteStanceFx.TryGetValue(p.ProfileId, out var fx))
                {
                    fx = new RemoteStanceFx();
                    _remoteStanceFx[p.ProfileId] = fx;
                }

                // Native patrol carry (full-body animation through the animator bool).
                bool patrol = tgt.Stance == 3 || tgt.Stance == 4;
                if (patrol != fx.PatrolSet && p.MovementContext != null)
                {
                    p.MovementContext.SetPatrol(patrol);
                    fx.PatrolSet = patrol;
                }

                if (tgt.Stance != 0 && _spikeLogged.Add(p.ProfileId) && Aero.FPTweak.Motion.DeveloperHooks.RoutineLog)
                    Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                        $"[Aero.FPTweak.Fika] remote stance fx: stance={tgt.Stance} on {p.ProfileId} (patrol={patrol})");

                // Remote aim diagnostic: log when the observed player's aim state changes.
                bool pwaAim = p.ProceduralWeaponAnimation?.IsAiming ?? false;
                bool fcAim  = (p.HandsController as EFT.Player.FirearmController)?.IsAiming ?? false;
                bool aiming = pwaAim || fcAim;
                if (aiming != fx.WasAiming)
                {
                    fx.WasAiming = aiming;
                    if (Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) Aero.FPTweak.Motion.PluginLog.Logger?.LogInfo(
                        $"[Aero.FPTweak.Fika] REMOTE ADS state: {p.ProfileId} pwa={pwaAim} fc={fcAim}");
                }

                // Cleanup: when fully idle (byte 0 and streamed offset near 0) and the postfix has eased its applied
                // offset to near 0, drop tracking. ProcessEffectors then renders pure vanilla, with no restore needed
                // because the offset is only ever added.
                bool targetIdle = tgt.Stance == 0
                    && tgt.Rot.sqrMagnitude < 0.01f && tgt.Pos.sqrMagnitude < 1e-6f;
                bool fxSettled = fx.PoseEased.sqrMagnitude < 0.01f && fx.PosEased.sqrMagnitude < 1e-6f;
                if (targetIdle && !fx.PatrolSet && fxSettled)
                {
                    fx.Retired = true;
                    _remoteStanceFx.Remove(p.ProfileId);
                    _remoteTargets.Remove(p.ProfileId);
                    _spikeLogged.Remove(p.ProfileId);
                }
            }
        }
    }
}
