using System.IO;
using System.Threading;

namespace PlainlyIpc.IPC;

/// <summary>
/// IPC Receiver class.
/// </summary>
public sealed class IpcReceiver : IIpcReceiver, IDisposable
{
    private readonly IDataReceiver dataReceiver;
    private readonly IObjectConverter objectConverter;
    private bool isDisposed;

    /// <inheritdoc/>
    public event EventHandler<ErrorOccurredEventArgs>? ErrorOccurred;
    /// <inheritdoc/>
    public event EventHandler<IpcMessageReceivedEventArgs>? MessageReceived;

    /// <inheritdoc/>
    public bool IsConnected => dataReceiver.IsConnected;

    /// <summary>
    /// Creates a new IPC receiver based on the given data receiver and object converter.
    /// </summary>
    /// <param name="dataReceiver">The data receiver.</param>
    /// <param name="objectConverter">The object converter.</param>
    public IpcReceiver(IDataReceiver dataReceiver, IObjectConverter objectConverter)
    {
        this.dataReceiver = dataReceiver;
        this.objectConverter = objectConverter;
        this.dataReceiver.DataReceived += DataReceiver_MessageReceived;
        this.dataReceiver.ErrorOccurred += DataReceiver_ErrorOccurred;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, true)) { return; }
        dataReceiver.DataReceived -= DataReceiver_MessageReceived;
        dataReceiver.ErrorOccurred -= DataReceiver_ErrorOccurred;
        dataReceiver.Dispose();
        MessageReceived = null;
        ErrorOccurred = null;
        GC.SuppressFinalize(this);
    }

    private void DataReceiver_MessageReceived(object? sender, DataReceivedEventArgs args)
    {
        IpcMessageType msgType;
        Type type;
        object? data;
        try
        {
            msgType = (IpcMessageType)args.Data[0];
            if (msgType == IpcMessageType.StringData)
            {
                if (args.Data.Length < 2 || args.Data[args.Data.Length - 1] != 0)
                {
                    throw new InvalidDataException("Missing string terminator.");
                }
                type = typeof(string);
                data = Encoding.UTF8.GetString(args.Data, 1, args.Data.Length - 2);
            }
            else if (msgType == IpcMessageType.ObjectData)
            {
                using MemoryStream memoryStream = new(args.Data, 1, args.Data.Length - 1);
                type = TypeExtensions.GetTypeFromTypeString(memoryStream.ReadUtf8String());
                data = objectConverter.Deserialize(memoryStream.ReadArray(), type);
            }
            else if (msgType is IpcMessageType.RawData or IpcMessageType.RemoteMessage)
            {
                type = typeof(Memory<byte>);
                data = new Memory<byte>(args.Data, 1, args.Data.Length - 1);
            }
            else
            {
                throw new InvalidDataException($"Unknown IPC message type: {msgType}.");
            }
        }
        catch (Exception e)
        {
            ErrorOccurred.InvokeSafely(this, new ErrorOccurredEventArgs(ErrorEventCode.DataProcessingError, "Processing of received data failed.", e));
            return;
        }
        MessageReceived?.Invoke(this, new IpcMessageReceivedEventArgs(msgType, data, type, args.ReplySender));
    }

    private void DataReceiver_ErrorOccurred(object? sender, ErrorOccurredEventArgs e)
    {
        ErrorOccurred.InvokeSafely(this, e);
    }

}
