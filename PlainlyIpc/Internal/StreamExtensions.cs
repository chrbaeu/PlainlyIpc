using System.IO;
using System.Threading;

namespace PlainlyIpc.Internal;

internal static class StreamExtensions
{
#if NETSTANDARD2_0
    public static Task DisposeAsync(this Stream stream)
    {
        stream.Dispose();
        return Task.CompletedTask;
    }

    public static Task WriteAsync(this Stream stream, byte[] data, CancellationToken cancellationToken = default)
    {
        return stream.WriteAsync(data, 0, data.Length, cancellationToken);
    }

    public static async Task ReadExactlyAsync(this Stream stream, byte[] buffer, CancellationToken cancellationToken = default)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer, offset, buffer.Length - offset, cancellationToken).ConfigureAwait(false);
            if (read == 0) { throw new EndOfStreamException(); }
            offset += read;
        }
    }
#endif

    public static async Task WriteFrameAsync(this Stream stream, byte[] data, AsyncLock sendLock, CancellationToken cancellationToken)
    {
        using var disposableLock = await sendLock.GetLockAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var length = BitConverter.GetBytes(data.Length);
            await stream.WriteAsync(length, cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception disposeError)
            {
                System.Diagnostics.Debug.WriteLine(disposeError);
            }
            throw;
        }
    }

    public static async Task<byte[]> ReadFrameAsync(this Stream stream, byte[] lengthBuffer, CancellationToken cancellationToken)
    {
        await stream.ReadExactlyAsync(lengthBuffer, cancellationToken).ConfigureAwait(false);
        int length = BitConverter.ToInt32(lengthBuffer, 0);
        if (length < 0) { throw new InvalidDataException("Negative frame length."); }
        int maxMessageSize = IPC.IpcFactory.MaxMessageSize;
        if (length > maxMessageSize) { throw new InvalidDataException($"Frame exceeds {maxMessageSize} bytes."); }

        byte[] data = new byte[length];
        await stream.ReadExactlyAsync(data, cancellationToken).ConfigureAwait(false);
        return data;
    }
}
