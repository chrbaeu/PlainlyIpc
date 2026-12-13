using System.Diagnostics;

namespace PlainlyIpc.Internal;

internal static class EventHandlerExtensions
{
    public static void InvokeSafely(this EventHandler<ErrorOccurredEventArgs>? handler, object? sender, ErrorOccurredEventArgs args)
    {
        if (handler is null) { return; }

        foreach (EventHandler<ErrorOccurredEventArgs> subscriber in handler.GetInvocationList())
        {
            try
            {
                subscriber(sender, args);
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
            }
        }
    }
}
