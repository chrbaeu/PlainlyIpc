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
    private NamedPipeServerStream? connectedServer;
    private bool isDisposed;

    /// <inheritdoc/>
    public event EventHandler<DataReceivedEventArgs>? DataReceived;

    /// <inheritdoc/>
    public event EventHandler<ErrorOccurredEventArgs>? ErrorOccurred;

    /// <inheritdoc/>
    public bool IsConnected => !Volatile.Read(ref isDisposed) && connectedServer is not null;

    /// <summary>
    /// The name of the named pipe.
    /// </summary>
    public string NamedPipeName { get; }

    /// <summary>
    /// Indicates if the named pipe server listens for incoming data. 
    /// </summary>
    public bool IsActive { get => !Volatile.Read(ref isDisposed) && field; private set; }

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
        var connection = connectedServer;
        if (connection is null) { throw new InvalidOperationException($"{nameof(NamedPipeServer)} must be connected to send data!"); }
        try
        {
            await connection.WriteFrameAsync(data, sendLock, cancellationTokenSource.Token).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.CompareExchange(ref connectedServer, null, connection);
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, true)) { return; }
        IsActive = false;
        connectedServer = null;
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
                try
                {
                    await server.WaitForConnectionAsync(cancellationTokenSource.Token).ConfigureAwait(false);
                    if (isDisposed) { return; }
                    connectedServer = server;
                    await StartReceiveLoopAsync().ConfigureAwait(false);
                }
                catch (IOException e) when (!isDisposed)
                {
                    ErrorOccurred.InvokeSafely(this, new(ErrorEventCode.UnexpectedError, "The named pipe connection failed.", e));
                }
                if (IsActive)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                    server = createServer();
                    if (isDisposed)
                    {
                        await server.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }
            IsActive = false;
        }
        catch (Exception e) when (isDisposed && e is OperationCanceledException or ObjectDisposedException or IOException)
        {
            connectedServer = null;
        }
        catch (Exception e)
        {
            IsActive = false;
            ErrorOccurred.InvokeSafely(this, new(ErrorEventCode.UnexpectedError, "An unexpected error occurred. The named pipe server was stopped.", e));
        }
    }

    private Task StartReceiveLoopAsync()
    {
        return FrameReceiver.ReceiveAsync(server,
            e => DataReceived?.Invoke(this, e),
            e => ErrorOccurred.InvokeSafely(this, e),
            () => connectedServer = null,
            cancellationTokenSource.Token);
    }

}
