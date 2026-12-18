namespace PlainlyIpc.Interfaces;

/// <summary>
/// Extends <see cref="IIpcSender"/> with support for sending pre-encoded IPC payloads.
/// </summary>
public interface IIpcMessageSender : IIpcSender
{
    /// <summary>
    /// Prepends the message type byte to the payload and sends the resulting IPC message.
    /// </summary>
    /// <param name="messageType">The IPC message type.</param>
    /// <param name="data">The payload encoded for <paramref name="messageType"/>, excluding the type byte.</param>
    /// <param name="target">
    /// The transport to use, such as <see cref="IpcMessageReceivedEventArgs.ReplySender"/> for a direct reply.
    /// If <see langword="null"/>, the default transport is used.
    /// </param>
    /// <returns>A task that completes when the send operation finishes.</returns>
    /// <exception cref="IpcException">The message could not be sent.</exception>
    Task SendMessageAsync(IpcMessageType messageType, ReadOnlyMemory<byte> data, IDataSender? target = null);
}
