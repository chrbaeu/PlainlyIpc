using System.IO;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace PlainlyIpc.NamedPipe;

/// <summary>
/// Named pipe server implementing IDataHandler.
/// </summary>
internal sealed class NamedPipeServer : IDataHandler, IDisposable
{
    private readonly CancellationTokenSource cancellationTokenSource = new();
    private readonly AsyncLock sendLock = new();
    private readonly Func<NamedPipeServerStream> createServer;
    private NamedPipeServerStream server;
    private bool isDisposed;

    /// <inheritdoc/>
    public event EventHandler<DataReceivedEventArgs>? DataReceived;

    /// <inheritdoc/>
    public event EventHandler<ErrorOccurredEventArgs>? ErrorOccurred;

    /// <inheritdoc/>
    public bool IsConnected { get; private set; }

    /// <summary>
    /// The name of the named pipe.
    /// </summary>
    public string NamedPipeName { get; }

    /// <summary>
    /// Indicates if the named pipe server listens for incoming data. 
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// Creates a named pipe server for the given named pipe name.
    /// </summary>
    /// <param name="namedPipeName">Name of the named pipe.</param>
    public NamedPipeServer(string namedPipeName)
    {
        NamedPipeName = namedPipeName;
        createServer = () => new(namedPipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        server = createServer();
    }

#if NET8_0_OR_GREATER
    /// <summary>
    /// Creates a named pipe server for the given named pipe name.
    /// </summary>
    /// <param name="namedPipeName">Name of the named pipe.</param>
    /// <param name="pipeSecurity">The security settings for the named pipe. If null, read and write access for the current user are applied.</param>
    [SupportedOSPlatform("windows")]
    public NamedPipeServer(string namedPipeName, PipeSecurity? pipeSecurity)
    {
        NamedPipeName = namedPipeName;
        var security = new PipeSecurity();
        if (pipeSecurity is null)
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            if (identity.User is null)
            {
                throw new InvalidOperationException("Could not get the current user's identity for setting up the named pipe security.");
            }
            security.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        }
        else
        {
            security.SetSecurityDescriptorBinaryForm(pipeSecurity.GetSecurityDescriptorBinaryForm());
        }
        createServer = () => NamedPipeServerStreamAcl.Create(namedPipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        server = createServer();
    }
#endif

    /// <summary>
    /// Starts the named pipe server instance.
    /// </summary>
    public Task StartAsync()
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(NamedPipeServer)); }
        if (IsActive) { return Task.CompletedTask; }
        IsActive = true;
        return Task.Run(WaitForClient);
    }

    /// <inheritdoc/>
    public async Task SendAsync(byte[] data)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(NamedPipeServer)); }
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        var connection = server;
        if (!IsConnected) { throw new InvalidOperationException($"{nameof(NamedPipeServer)} must be connected to send data!"); }
        try
        {
            await connection.WriteFrameAsync(data, sendLock, cancellationTokenSource.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (ReferenceEquals(connection, server)) { IsConnected = false; }
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, true)) { return; }
        IsActive = false;
        IsConnected = false;
        cancellationTokenSource.Cancel();
        sendLock.Dispose();
        server.Dispose();
        cancellationTokenSource.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task WaitForClient()
    {
        try
        {
            while (IsActive && !cancellationTokenSource.Token.IsCancellationRequested)
            {
                await server.WaitForConnectionAsync(cancellationTokenSource.Token).ConfigureAwait(false);
                IsConnected = true;
                await AcceptIncomingData().ConfigureAwait(false);
                if (IsActive)
                {
#if NETSTANDARD2_0
                    server.Dispose();
#else
                    await server.DisposeAsync().ConfigureAwait(false);
#endif
                    server = createServer();
                    if (isDisposed)
                    {
#if NETSTANDARD2_0
                        server.Dispose();
#else
                        await server.DisposeAsync().ConfigureAwait(false);
#endif
                    }
                }
            }
            IsActive = false;
        }
        catch (OperationCanceledException)
        {
            IsActive = false;
        }
        catch (Exception e)
        {
            IsActive = false;
            ErrorOccurred?.Invoke(this, new(0, "A connection based error has occurred. The named pipe server is stopped.", e));
        }
    }

    private async Task AcceptIncomingData()
    {
        try
        {
            byte[] lenArray = new byte[4];
            while (IsConnected && !cancellationTokenSource.Token.IsCancellationRequested)
            {
                try
                {
                    await server.ReadExactly(lenArray, 4, cancellationTokenSource.Token).ConfigureAwait(false);
                }
                catch (EndOfStreamException e)
                {
                    IsConnected = false;
                    ErrorOccurred?.Invoke(this, new(ErrorEventCode.ConnectionLost, "The connection was lost.", e));
                    break;
                }
                int dataLen = BitConverter.ToInt32(lenArray, 0);
                byte[] dataArray = new byte[dataLen];
                await server.ReadExactly(dataArray, dataLen, cancellationTokenSource.Token).ConfigureAwait(false);
                DataReceivedEventArgs eventArgs = new(dataArray);
                _ = Task.Run(() => DataReceived?.Invoke(this, eventArgs)).ContinueWith(x =>
                {
                    if (x.IsFaulted)
                    {
                        ErrorOccurred?.Invoke(this, new(ErrorEventCode.EventHandlerError, "Calling the event handlers has thrown an exception.", x.Exception));
                    }
                }, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException)
        {
            IsConnected = false;
        }
        catch (Exception e)
        {
            IsConnected = false;
            ErrorOccurred?.Invoke(this, new(ErrorEventCode.UnexpectedError, "An error occurred while receiving data. The connection was lost.", e));
        }
    }

}
