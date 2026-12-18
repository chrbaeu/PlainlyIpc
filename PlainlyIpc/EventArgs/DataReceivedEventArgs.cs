using System.Diagnostics.CodeAnalysis;

namespace PlainlyIpc.EventArgs;

/// <summary>
/// Event class for received data.
/// </summary>
public sealed class DataReceivedEventArgs : System.EventArgs
{
    /// <summary>
    /// The received data.
    /// </summary>
    [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "For performance reasons.")]
    public byte[] Data { get; }

    /// <summary>
    /// Transport for replies to the origin of this message, if available.
    /// Owned by the transport; event subscribers must not dispose it.
    /// </summary>
    public IDataSender? ReplySender { get; }

    /// <summary>
    /// Creates a new event for received data.
    /// </summary>
    /// <param name="data">The received data.</param>
    public DataReceivedEventArgs(byte[] data) : this(data, null)
    {
    }

    /// <summary>Creates an event with an optional transport for direct replies.</summary>
    public DataReceivedEventArgs(byte[] data, IDataSender? replySender)
    {
        Data = data;
        ReplySender = replySender;
    }

}
