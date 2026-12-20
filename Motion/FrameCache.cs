using System;

namespace Aero.FPTweak.Motion
{
    // Holds one value per frame number: Get reads on the first call for a frame and returns the stored value after
    // that. A read that throws stores nothing, so the next call for the same frame reads again.
    internal sealed class FrameCache<T>
    {
        readonly Func<T> _read;
        T _value;
        int _frame;
        bool _has;

        public FrameCache(Func<T> read) { _read = read; }

        public T Get(int frame)
        {
            if (_has && _frame == frame) return _value;
            T v = _read();
            _value = v;
            _frame = frame;
            _has = true;
            return v;
        }

        public void Clear() { _has = false; _value = default; }
    }
}
