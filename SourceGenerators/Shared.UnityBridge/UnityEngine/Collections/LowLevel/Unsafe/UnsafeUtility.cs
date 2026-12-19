using System;
using System.Runtime.CompilerServices;

namespace UnityEngine.Collections.LowLevel.Unsafe;

internal static class UnsafeUtility
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ref T ArrayElementAsRef<T>(void* ptr, int index) where T : struct
    {
        throw new NotImplementedException();
    }
}
