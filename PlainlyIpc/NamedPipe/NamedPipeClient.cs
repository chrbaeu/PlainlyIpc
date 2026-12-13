using System.IO;
using System.IO.Pipes;
using System.Threading;

namespace PlainlyIpc.NamedPipe;

/// <summary>
/// Named pipe client implementing IDataHandler.
/// </summary>
internal sealed class NamedPipeClient : IDataHandler, IDisposable
{
    private readonly CancellationTokenSource cancellationTokenSource = new();
    private readonly AsyncLock sendLock = new();
    private readonly NamedPipeClientStream client;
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
    /// Creates a named pipe client for the given named pipe name.
    /// </summary>
    /// <param name="namedPipeName">Name of the named pipe.</param>
    public NamedPipeClient(string namedPipeName)
    {
        NamedPipeName = namedPipeName;
        client = new(".", namedPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
    }

    /// <summary>
    /// Connects to the named pipe.
    /// </summary>
    /// <param name="connectionTimeout">Timeout in ms.</param>
    /// <returns>Task to await the connection to be established.</returns>
    /// <exception cref="IOException"></exception>
    public async Task ConnectAsync(int connectionTimeout = 5000)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(NamedPipeClient)); }
        if (IsConnected) { return; }
        if (connectionTimeout <= 0)
        {
            await client.ConnectAsync().ConfigureAwait(false);
        }
        else
        {
            await client.ConnectAsync(connectionTimeout).ConfigureAwait(false);
        }
        if (!client.IsConnected)
        {
            throw new IOException($"Connecting to named pipe '{NamedPipeName}' failed!");
        }
        IsConnected = true;
        _ = StartReceiveLoopAsync();
    }

    /// <inheritdoc/>
    public async Task SendAsync(byte[] data)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(NamedPipeClient)); }
        if (data is null) { throw new ArgumentNullException(nameof(data)); }
        if (!IsConnected) { throw new InvalidOperationException($"{nameof(NamedPipeClient)} must be connected to send data!"); }
        try
        {
            await client.WriteFrameAsync(data, sendLock, cancellationTokenSource.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            IsConnected = false;
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, true)) { return; }
        IsConnected = false;
        cancellationTokenSource.Cancel();
        sendLock.Dispose();
        client.Dispose();
        cancellationTokenSource.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task StartReceiveLoopAsync()
    {
        try
        {
            byte[] lengthBuffer = new byte[sizeof(int)];
            while (IsConnected && !cancellationTokenSource.Token.IsCancellationRequested)
            {
                var data = await client.ReadFrameAsync(lengthBuffer, cancellationTokenSource.Token).ConfigureAwait(false);
                DataReceivedEventArgs eventArgs = new(data);
                _ = Task.Run(() => DataReceived?.Invoke(this, eventArgs)).ContinueWith(x =>
                {
                    if (x.IsFaulted)
                    {
                        ErrorOccurred?.Invoke(this, new(ErrorEventCode.EventHandlerError, "Calling the event handlers has thrown an exception.", x.Exception));
                    }
                }, TaskScheduler.Default);
            }
        }
        catch (EndOfStreamException e)
        {
            IsConnected = false;
            ErrorOccurred?.Invoke(this, new(ErrorEventCode.ConnectionLost, "The connection was lost.", e));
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
