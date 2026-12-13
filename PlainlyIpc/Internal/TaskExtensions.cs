namespace PlainlyIpc.Internal;

internal static class TaskExtensions
{
#if NETSTANDARD
    public static async Task WaitAsync(this Task task, TimeSpan timeout)
    {
        var delayTask = Task.Delay(timeout);
        if (await Task.WhenAny(task, delayTask).ConfigureAwait(false) != task) { throw new TimeoutException(); }
        await task.ConfigureAwait(false);
    }
    public static async Task<T> WaitAsync<T>(this Task<T> task, TimeSpan timeout)
    {
        await WaitAsync((Task)task, timeout).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }
#endif
}
