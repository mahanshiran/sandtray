using System;

namespace Sandplay.Core
{
    // Times are elapsed seconds. A fetched replacement only extends the call
    // after the SDK confirms it. The same rules apply to test and relay calls.
    public sealed class AgoraTokenLease
    {
        private enum Operation { Idle, Fetching, Applying }
        private Operation _operation;
        private int _version;
        private double _deadline, _proposedExpiry, _next;
        public double ExpiresAt { get; private set; }

        public void Clear()
        {
            _version++;
            _operation = Operation.Idle;
            _next = ExpiresAt = 0;
        }

        public void Accept(double expiry, double now)
        {
            _operation = Operation.Idle;
            ExpiresAt = expiry;
            _next = expiry - Math.Min(50, Math.Max(0, expiry - now) / 2);
        }

        public void RequestSoon(double now)
        {
            if (_operation == Operation.Idle) _next = Math.Min(_next, now);
        }

        public bool Begin(double now, out int request)
        {
            if (_operation == Operation.Fetching && now >= _deadline) Retry(now);
            request = _version;
            if (_operation != Operation.Idle || now < _next) return false;
            request = ++_version;
            _deadline = now + 35;
            _operation = Operation.Fetching;
            return true;
        }

        public bool IsFetching(int request) => request == _version && _operation == Operation.Fetching;

        public void Applying(double expiry)
        {
            _proposedExpiry = expiry;
            _operation = Operation.Applying;
        }

        public void Result(bool accepted, double now)
        {
            if (_operation != Operation.Applying) return;
            if (accepted) Accept(_proposedExpiry, now);
            else Retry(now);
        }

        public void Retry(double now)
        {
            _operation = Operation.Idle;
            _version++;
            _next = now + 3;
        }
    }
}
