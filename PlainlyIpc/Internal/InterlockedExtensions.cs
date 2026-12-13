#if NETSTANDARD2_0
using System.Threading;

namespace PlainlyIpc.Internal;

internal static class InterlockedExtensions
{
    private static readonly object syncRoot = new();

    extension(Interlocked)
    {
        public static bool Exchange(ref bool location, bool value)
        {
            lock (syncRoot)
            {
                bool previous = location;
                location = value;
                return previous;
            }
        }
    }
}
#endif
