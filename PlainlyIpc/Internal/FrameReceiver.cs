using System.IO;
using System.Threading;
using System.Threading.Channels;

namespace PlainlyIpc.Internal;

internal static class FrameReceiver
{
    public static async Task ReceiveAsync(Stream stream, Action<DataReceivedEventArgs> onData,
        Action<ErrorOccurredEventArgs> onError, Action onDisconnected, CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(100)
        {
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.Wait
        });
        var processing = ProcessFramesAsync(channel.Reader, onData, onError, cancellationToken);
        ErrorOccurredEventArgs? error = null;
        try
        {
            byte[] lengthBuffer = new byte[sizeof(int)];
            while (!cancellationToken.IsCancellationRequested)
            {
                var data = await stream.ReadFrameAsync(lengthBuffer, cancellationToken).ConfigureAwait(false);
                await channel.Writer.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Local disposal interrupts pending reads and writes.
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            error = new(ErrorEventCode.ConnectionLost, "The connection was lost.", e);
        }
        catch (Exception e)
        {
            error = new(ErrorEventCode.UnexpectedError, "An error occurred while receiving data. The connection was lost.", e);
        }
        finally
        {
            onDisconnected();
            channel.Writer.TryComplete();
            // The server removes the client's event handlers when it receives ConnectionLost.
            await processing.ConfigureAwait(false);
        }
        if (error is not null && !cancellationToken.IsCancellationRequested) { onError(error); }
    }

    private static async Task ProcessFramesAsync(ChannelReader<byte[]> reader, Action<DataReceivedEventArgs> onData,
        Action<ErrorOccurredEventArgs> onError, CancellationToken cancellationToken)
    {
        while (await reader.WaitToReadAsync(CancellationToken.None).ConfigureAwait(false))
        {
            while (reader.TryRead(out var data))
            {
                if (cancellationToken.IsCancellationRequested) { return; }
                try
                {
                    onData(new(data));
                }
                catch (Exception e)
                {
                    try
                    {
                        onError(new(ErrorEventCode.EventHandlerError, "Calling the event handlers has thrown an exception.", e));
                    }
                    catch (Exception subscriberError)
                    {
                        // A failing error subscriber must not leave the writer waiting on a full channel.
                        System.Diagnostics.Debug.WriteLine(subscriberError);
                    }
                }
            }
        }
    }
}
