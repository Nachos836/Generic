namespace Unity.Collections.LowLevel.Unsafe;

internal static class UnsafeUtility
{
    public static TTo As<TFrom, TTo>(ref TFrom value) where TFrom : unmanaged where TTo : unmanaged => default;

    public static unsafe ref T ArrayElementAsRef<T>(void* pointer, int index) where T : unmanaged
        => throw new System.NotImplementedException();
}
