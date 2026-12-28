using System;
using System.Threading;

namespace GrabbySlappy;

// Loading can outlast the wait for background work. Whoever comes second gives the dll back.
internal sealed class EarsDll(Action<nint> free) {
    private const nint Closed = -1;
    private nint handle;   // (zero until all the functions are ready)

    internal bool Loaded => Volatile.Read(ref handle) is not (0 or Closed);

    internal void Ready(nint from) {
        if(Interlocked.CompareExchange(ref handle, from, 0) != 0) free(from);
    }

    internal void Unload() {
        var from = Interlocked.Exchange(ref handle, Closed);
        if(from is not (0 or Closed)) free(from);
    }
}
