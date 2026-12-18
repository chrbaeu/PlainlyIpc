using PlainlyIpc.Rpc;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Threading;

namespace PlainlyIpc.IPC;

/// <summary>
/// IPC handler class.
/// </summary>
public sealed class IpcHandler : IIpcHandler
{
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<RemoteResult>> tcsDict = [];
    private readonly ConcurrentDictionary<Type, object> serviceDict = [];
    private readonly IIpcMessageSender ipcSender;
    private readonly IIpcReceiver ipcReceiver;
    private readonly IObjectConverter objectConverter;
    private bool isDisposed;

    /// <summary>
    /// Timeout for remote calls.
    /// </summary>
    public TimeSpan RemoteTimeout { get; set; } = new TimeSpan(0, 0, 10);

    /// <inheritdoc/>
    public event EventHandler<ErrorOccurredEventArgs>? ErrorOccurred;

    /// <inheritdoc/>
    public event EventHandler<IpcMessageReceivedEventArgs>? MessageReceived;

    /// <inheritdoc/>
    public bool IsConnected => ipcSender.IsConnected && ipcReceiver.IsConnected;

    /// <summary>
    /// Creates a new IPC handler from a data handler.
    /// </summary>
    /// <param name="dataHandler">The IDataHandler instance.</param>
    /// <param name="objectConverter">The IObjectConverter instance.</param>
    public IpcHandler(IDataHandler dataHandler, IObjectConverter objectConverter)
        : this(dataHandler, dataHandler, objectConverter)
    {
    }

    /// <summary>
    /// Creates a new IPC handler from a data sender and receiver.
    /// </summary>
    /// <param name="dataSender">The IDataSender instance.</param>
    /// <param name="dataReceiver">The IDataReceiver instance.</param>
    /// <param name="objectConverter">The IObjectConverter instance.</param>
    public IpcHandler(IDataSender dataSender, IDataReceiver dataReceiver, IObjectConverter objectConverter)
    {
        this.ipcSender = new IpcSender(dataSender, objectConverter);
        this.ipcReceiver = new IpcReceiver(dataReceiver, objectConverter);
        this.objectConverter = objectConverter;
        ipcReceiver.MessageReceived += Receiver_MessageReceived;
        ipcReceiver.ErrorOccurred += Receiver_ErrorOccurred;
    }

    /// <inheritdoc/>
    public async Task SendAsync(byte[] data)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        await ipcSender.SendAsync(data).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task SendAsync(ReadOnlyMemory<byte> data)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        await ipcSender.SendAsync(data).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task SendStringAsync(string data)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        await ipcSender.SendStringAsync(data).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task SendObjectAsync<T>(T data)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        await ipcSender.SendObjectAsync<T>(data).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void RegisterService(Type type, object service)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (type is null) { throw new ArgumentNullException(nameof(type)); }
        if (service is null) { throw new ArgumentNullException(nameof(service)); }
        if (!serviceDict.TryAdd(type, service))
        {
            throw new ArgumentException($"A service for type '{type.FullName}' is already registered.", nameof(type));
        }
    }

    /// <inheritdoc/>
    public void RegisterService<TIService>(TIService service) where TIService : notnull
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (service is null) { throw new ArgumentNullException(nameof(service)); }
        if (!serviceDict.TryAdd(typeof(TIService), service))
        {
            throw new ArgumentException($"A service for type '{typeof(TIService).FullName}' is already registered.", nameof(service));
        }
    }

    /// <inheritdoc/>
    public async Task<TResult> ExecuteRemote<TIRemoteService, TResult>(Expression<Func<TIRemoteService, Task<TResult>>> func)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (func is null) { throw new ArgumentNullException(nameof(func)); }
        return await ExecuteRemote<TIRemoteService, TResult>((Expression)func).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<TResult> ExecuteRemote<TIRemoteService, TResult>(Expression<Func<TIRemoteService, TResult>> func)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (func is null) { throw new ArgumentNullException(nameof(func)); }
        return await ExecuteRemote<TIRemoteService, TResult>((Expression)func).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task ExecuteRemote<TIRemoteService>(Expression<Action<TIRemoteService>> func)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(IpcHandler)); }
        if (func is null) { throw new ArgumentNullException(nameof(func)); }
        await ExecuteRemote<TIRemoteService, object>((Expression)func).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, true)) { return; }
        foreach (var item in tcsDict)
        {
            if (tcsDict.TryRemove(item.Key, out var resultTcs))
            {
                resultTcs.TrySetException(new ObjectDisposedException(nameof(IpcHandler)));
            }
        }
        ipcSender.Dispose();
        ipcReceiver.MessageReceived -= Receiver_MessageReceived;
        ipcReceiver.ErrorOccurred -= Receiver_ErrorOccurred;
        ipcReceiver.Dispose();
        MessageReceived = null;
        ErrorOccurred = null;
        GC.SuppressFinalize(this);
    }

    private async Task<TResult> ExecuteRemote<TIRemoteService, TResult>(Expression func)
    {
        Debug.WriteLine("#>ExecuteRemote");
        RemoteCall remoteCall = RemoteMessageHelper.FromCall(typeof(TIRemoteService), func, objectConverter);
        TaskCompletionSource<RemoteResult> resultTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!tcsDict.TryAdd(remoteCall.Uuid, resultTcs))
        {
            throw new InvalidOperationException($"A remote call with UUID '{remoteCall.Uuid}' is already pending.");
        }
        try
        {
            Debug.WriteLine("#>ExecuteRemote>SendCall");
            await ipcSender.SendMessageAsync(IpcMessageType.RemoteMessage, remoteCall.AsBytes()).ConfigureAwait(false);
            Debug.WriteLine("#>ExecuteRemote>Call sent");
            Debug.WriteLine("#>ExecuteRemote>Wait for result");
            await resultTcs.Task.WaitAsync(RemoteTimeout).ConfigureAwait(false);
            Debug.WriteLine("#>ExecuteRemote>Got result");
        }
        catch (RemoteException)
        {
            throw;
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new RemoteException("Unexpected error", e);
        }
        finally
        {
            tcsDict.TryRemove(remoteCall.Uuid, out _);
        }

        Debug.WriteLine("#>ExecuteRemote>Deserialize");
        return objectConverter.Deserialize<TResult>(resultTcs.Task.GetAwaiter().GetResult().ResultData)!;
    }

    private async void Receiver_MessageReceived(object? sender, IpcMessageReceivedEventArgs e)
    {
        if (isDisposed) { return; }
        try
        {
            await ProcessMessageAsync(e).ConfigureAwait(false);
        }
        catch (ObjectDisposedException) when (isDisposed)
        {
            return;
        }
        catch (Exception exception)
        {
            var errorCode = e.MsgType == IpcMessageType.RemoteMessage
                ? ErrorEventCode.DataProcessingError
                : ErrorEventCode.EventHandlerError;

            ErrorOccurred.InvokeSafely(this, new ErrorOccurredEventArgs(
                errorCode, "Processing the received message failed.", exception));
        }
    }

    private async Task ProcessMessageAsync(IpcMessageReceivedEventArgs e)
    {
        Debug.WriteLine("#>Receiver_MessageReceived");
        if (e.MsgType != IpcMessageType.RemoteMessage)
        {
            MessageReceived?.Invoke(this, e);
            return;
        }
        var remoteAction = RemoteMessageHelper.FromBytes(((Memory<byte>)e.Value!).ToArray());
        switch (remoteAction)
        {
            case RemoteCall remoteCall:
                if (serviceDict.TryGetValue(remoteCall.InterfaceType, out var serviceInstance))
                {
                    RemoteMessage result = await RemoteCallExecutor.Execute(remoteCall, serviceInstance, objectConverter).ConfigureAwait(false);
                    if (isDisposed) { return; }
                    await ipcSender.SendMessageAsync(IpcMessageType.RemoteMessage, result.AsBytes(), e.ReplySender).ConfigureAwait(false);
                }
                break;
            case RemoteResult remoteResult:
                if (tcsDict.TryRemove(remoteResult.Uuid, out var resultTcs))
                {
                    resultTcs.TrySetResult(remoteResult);
                }
                break;
            case RemoteError remoteError:
                if (tcsDict.TryRemove(remoteError.Uuid, out var errorTcs))
                {
                    errorTcs.TrySetException(new RemoteException(remoteError.ErrorMessage));
                }
                break;
        }
    }

    private void Receiver_ErrorOccurred(object? sender, ErrorOccurredEventArgs e)
    {
        ErrorOccurred.InvokeSafely(this, e);
    }

}
