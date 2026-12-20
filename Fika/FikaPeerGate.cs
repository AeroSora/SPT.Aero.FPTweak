using System;
using System.Collections.Generic;

namespace Aero.FPTweak.Fika
{
    // Send gate for Aero.FPTweak packets: the host sends only to peers that have sent a packet itself (said hello),
    // and a client sends only after the host has. It uses no Fika or Unity types, so it is testable alone.
    public sealed class FikaPeerGate<TPeer> where TPeer : class
    {
        private readonly Func<TPeer, int> _idOf;
        private readonly Func<TPeer, bool> _isConnected;
        private readonly Dictionary<int, TPeer> _peers = new Dictionary<int, TPeer>();
        private readonly List<TPeer> _targets = new List<TPeer>();
        private bool _clientMaySend;

        // Ids removed from the host set by the last Targets call because the peer disconnected.
        public readonly List<int> PrunedIds = new List<int>();

        public FikaPeerGate(Func<TPeer, int> idOf, Func<TPeer, bool> isConnected)
        {
            _idOf = idOf;
            _isConnected = isConnected;
        }

        // Host side: a packet arrived from this peer. Returns false when the same connected peer reference is already
        // known.
        public bool NoteHostReceived(TPeer peer)
        {
            int id = _idOf(peer);
            if (_peers.TryGetValue(id, out var known) && ReferenceEquals(known, peer) && _isConnected(peer))
                return false;
            _peers[id] = peer;
            return true;
        }

        // Host side: the connected peers that have said hello, except skipId. Disconnected peers are dropped and
        // listed in PrunedIds.
        public List<TPeer> Targets(int skipId)
        {
            _targets.Clear();
            PrunedIds.Clear();
            foreach (var pair in _peers)
            {
                if (pair.Key == skipId) continue;
                if (!_isConnected(pair.Value)) { PrunedIds.Add(pair.Key); continue; }
                _targets.Add(pair.Value);
            }
            for (int i = 0; i < PrunedIds.Count; i++) _peers.Remove(PrunedIds[i]);
            return _targets;
        }

        public void ForgetPeer(int id) { _peers.Remove(id); }

        // Client side: the host's first packet arrived. Returns true only the first time since construction or Reset.
        public bool NoteClientReceived()
        {
            if (_clientMaySend) return false;
            _clientMaySend = true;
            return true;
        }

        public bool ClientMaySend { get { return _clientMaySend; } }

        public void Reset()
        {
            _peers.Clear();
            _targets.Clear();
            PrunedIds.Clear();
            _clientMaySend = false;
        }
    }
}
