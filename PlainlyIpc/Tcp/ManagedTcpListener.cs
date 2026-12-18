using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace PlainlyIpc.Tcp;

/// <summary>
/// Managed TCP listener class.
/// </summary>
internal sealed class ManagedTcpListener : IDisposable
{
    private readonly TcpListener tcpListener;
    private bool isDisposed;

    /// <summary>
    /// Gets the available IP addresses of the host.
    /// </summary>
    /// <returns>The list of available IP addresses.</returns>
    public static IList<IPAddress> GetHostIpAddresses() => Dns.GetHostEntry(Dns.GetHostName()).AddressList;

    /// <summary>
    /// Indicates if the server is listening for connections.
    /// </summary>
    public bool IsListening { get; private set; }

    /// <summary>
    /// Event called when a client is connecting to the server.
    /// </summary>
    public event EventHandler<IncomingTcpClientEventArgs>? IncomingTcpClient;

    /// <summary>
    /// Event called when an error occurs.
    /// </summary>
    public event EventHandler<ErrorOccurredEventArgs>? ErrorOccurred;

    /// <summary>
    /// Creates a new server socket to listen on a predefined port on any IP.
    /// </summary>
    /// <param name="port">The port to listen on.</param>
    public ManagedTcpListener(ushort port) => tcpListener = new TcpListener(IPAddress.Any, port);

    /// <summary>
    /// Creates a server socket to listen on a predefined IP address and port.
    /// </summary>
    /// <param name="ipAddress">The IP address to listen on.</param>
    /// <param name="port">The port to listen on.</param>
    public ManagedTcpListener(IPAddress ipAddress, ushort port) => tcpListener = new TcpListener(ipAddress, port);

    /// <summary>
    /// Creates a server socket to listen on a predefined network endpoint.
    /// </summary>
    /// <param name="ipEndPoint">The network endpoint to listen on.</param>
    public ManagedTcpListener(IPEndPoint ipEndPoint) => tcpListener = new TcpListener(ipEndPoint);

    /// <summary>
    /// Start asynchronous listening for connections.
    /// </summary>
    public Task StartListenAsync(int? backlog = null)
    {
        if (isDisposed) { throw new ObjectDisposedException(nameof(ManagedTcpListener)); }
        if (IsListening) { return Task.CompletedTask; }
        if (backlog is null) { tcpListener.Start(); } else { tcpListener.Start(backlog.Value); }
        IsListening = true;
        return Task.Run(WaitForClientAsync);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, true)) { return; }
        IsListening = false;
        tcpListener.Stop();
#if NET8_0_OR_GREATER
        tcpListener.Dispose();
#endif
        IncomingTcpClient = null;
        ErrorOccurred = null;
    }

    private async Task WaitForClientAsync()
    {
        try
        {
            while (!isDisposed)
            {
                TcpClient tcpClient = await tcpListener.AcceptTcpClientAsync().ConfigureAwait(false);
                var incomingClient = IncomingTcpClient;
                if (isDisposed || incomingClient is null)
                {
                    tcpClient.Dispose();
                    continue;
                }
                IncomingTcpClientEventArgs eventArgs;
                try
                {
                    eventArgs = new(new(tcpClient));
                }
                catch (Exception e)
                {
                    tcpClient.Dispose();
                    ErrorOccurred.InvokeSafely(this, new(ErrorEventCode.UnexpectedError, "Initializing the incoming TCP client failed.", e));
                    continue;
                }
                _ = Task.Run(() =>
                {
                    try
                    {
                        incomingClient(this, eventArgs);
                    }
                    catch (Exception e)
                    {
                        eventArgs.TcpClient.Dispose();
                        ErrorOccurred.InvokeSafely(this, new(ErrorEventCode.EventHandlerError, "Calling the event handlers has thrown an exception.", e));
                        return;
                    }
                    _ = eventArgs.TcpClient.StartReceiveLoopAsync(replySender: eventArgs.TcpClient);
                });
            }
        }
        catch (Exception) when (isDisposed)
        {
        }
        catch (Exception e)
        {
            ErrorOccurred.InvokeSafely(this, new(ErrorEventCode.UnexpectedError, "Server stopped", e));
        }
        finally
        {
            IsListening = false;
        }
    }

}
