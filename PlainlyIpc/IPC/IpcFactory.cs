using PlainlyIpc.Converter;
using System.Threading;

namespace PlainlyIpc.IPC;

/// <summary>
/// Factory for IPC handlers.
/// </summary>
public sealed partial class IpcFactory
{
    private readonly IObjectConverter objectConverter;

    /// <summary>
    /// Maximum incoming frame size in bytes for all TCP and named pipe connections. Defaults to 512 MiB.
    /// </summary>
    public static int MaxMessageSize
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value)));
    } = 512 * 1024 * 1024;

    /// <summary>
    /// Creates a new IPC factory.
    /// </summary>
    public IpcFactory()
    {
        this.objectConverter = new JsonObjectConverter();
    }

    /// <summary>
    /// Creates a new IPC factory.
    /// </summary>
    /// <param name="objectConverter">Object converter to be used for serialization and deserialization.</param>
    public IpcFactory(IObjectConverter objectConverter)
    {
        this.objectConverter = objectConverter;
    }

}
