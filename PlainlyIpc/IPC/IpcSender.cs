using System.Diagnostics;
using System.IO;

namespace PlainlyIpc.IPC;

/// <summary>
/// IPC sender class.
/// </summary>
public sealed class IpcSender : IIpcSender
{
    private readonly AsyncLock sendLock = new();
    private readonly IDataSender dataSender;
    private readonly IObjectConverter objectConverter;

    /// <inheritdoc/>
    public bool IsConnected => dataSender.IsConnected;

    /// <summary>
    /// Creates a new IPC sender with the given data sender and object converter.
    /// </summary>
    /// <param name="dataSender">The data sender.</param>
    /// <param name="objectConverter">The object converter.</param>
    public IpcSender(IDataSender dataSender, IObjectConverter objectConverter)
    {
        this.dataSender = dataSender;
        this.objectConverter = objectConverter;
    }

    /// <inheritdoc/>
    public async Task SendAsync(byte[] data)
    {
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        using var disposableLock = await sendLock.GetLockAsync().ConfigureAwait(false);
        try
        {
            byte[] buffer = new byte[data.Length + 1];
            buffer[0] = (byte)IpcMessageType.RawData;
            data.CopyTo(buffer, 1);
            await dataSender.SendAsync(buffer).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            throw new IpcException("An error occurred while sending data.", e);
        }
    }

    /// <inheritdoc/>
    public async Task SendAsync(ReadOnlyMemory<byte> data)
    {
        using var disposableLock = await sendLock.GetLockAsync().ConfigureAwait(false);
        try
        {
            byte[] buffer = new byte[data.Length + 1];
            buffer[0] = (byte)IpcMessageType.RawData;
            data.Span.CopyTo(buffer.AsSpan(1));
            await dataSender.SendAsync(buffer).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            throw new IpcException("An error occurred while sending data.", e);
        }
    }

    /// <inheritdoc/>
    public async Task SendStringAsync(string data)
    {
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        using var disposableLock = await sendLock.GetLockAsync().ConfigureAwait(false);
        try
        {
            // The final byte stays zero as the string terminator.
            byte[] buffer = new byte[Encoding.UTF8.GetByteCount(data) + 2];
            buffer[0] = (byte)IpcMessageType.StringData;
            Encoding.UTF8.GetBytes(data, 0, data.Length, buffer, 1);
            await dataSender.SendAsync(buffer).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            throw new IpcException("An error occurred while sending data.", e);
        }
    }

    /// <inheritdoc/>
    public async Task SendObjectAsync<T>(T data)
    {
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        using var disposableLock = await sendLock.GetLockAsync().ConfigureAwait(false);
        try
        {
            using MemoryStream memoryStream = new();
            memoryStream.WriteByte((byte)IpcMessageType.ObjectData);
            memoryStream.WriteUtf8String(typeof(T).GetTypeString());
            memoryStream.WriteArray(objectConverter.Serialize(data));
            await dataSender.SendAsync(memoryStream.ToArray()).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            throw new IpcException("An error occurred while sending data.", e);
        }
    }

    /// <summary>
    /// Sends a remote message.
    /// </summary>
    /// <param name="data">The byte data of the remote message to send.</param>
    /// <returns>Task to await the sending operation.</returns>
    /// <exception cref="IpcException"></exception>
    public async Task SendRemoteMessageAsync(byte[] data)
    {
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        Debug.WriteLine("#>SendRemoteMessageAsync Get lock");
        using var disposableLock = await sendLock.GetLockAsync().ConfigureAwait(false);
        try
        {
            Debug.WriteLine("#>SendRemoteMessageAsync send");
            using MemoryStream memoryStream = new();
            memoryStream.WriteByte((byte)IpcMessageType.RemoteMessage);
            memoryStream.Write(data);
            await dataSender.SendAsync(memoryStream.ToArray()).ConfigureAwait(false);
            Debug.WriteLine("#>SendRemoteMessageAsync sent");
        }
        catch (Exception e)
        {
            throw new IpcException("An error occurred while sending data.", e);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        sendLock.Dispose();
        dataSender.Dispose();
        GC.SuppressFinalize(this);
    }

}
