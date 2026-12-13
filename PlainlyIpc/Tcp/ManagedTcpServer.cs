using System.Net;

namespace PlainlyIpc.Tcp;

/// <summary>
/// TCP server based on the ManagedTcpListener that implements the IDataHandler interface.
/// </summary>
internal sealed class ManagedTcpServer : IDataHandler
{
    private readonly ManagedTcpListener tcpListener;
    private readonly object clientsLock = new();
    private readonly List<ManagedTcpClient> clients = [];
    private bool isDisposed;

    /// <inheritdoc/>
    public event EventHandler<DataReceivedEventArgs>? DataReceived;

    /// <inheritdoc/>
    public event EventHandler<ErrorOccurredEventArgs>? ErrorOccurred;

    /// <summary>
    /// Indicates whether the TCP server is listening for connections.
    /// </summary>
    public bool IsActive => tcpListener.IsListening;

    /// <inheritdoc/>
    public bool IsConnected
    {
        get
        {
            lock (clientsLock) { return clients.Any(x => x.IsConnected); }
        }
    }

    /// <summary>
    /// Creates a new ManagedTcpServer for the given IP endpoint.
    /// </summary>
    /// <param name="ipEndPoint">The IP endpoint.</param>
    public ManagedTcpServer(IPEndPoint ipEndPoint)
    {
        tcpListener = new(ipEndPoint);
        tcpListener.IncomingTcpClient += TcpListener_IncomingTcpClient;
        tcpListener.ErrorOccurred += TcpListener_ErrorOccurred;
    }

    /// <summary>
    /// Starts the TCP server instance.
    /// </summary>
    public Task StartAsync()
    {
        lock (clientsLock)
        {
            if (isDisposed) { throw new ObjectDisposedException(nameof(ManagedTcpServer)); }
            if (IsActive) { return Task.CompletedTask; }
            return tcpListener.StartListenAsync();
        }
    }

    /// <inheritdoc/>
    public async Task SendAsync(byte[] data)
    {
        ManagedTcpClient[] connectedClients;
        lock (clientsLock)
        {
            if (isDisposed) { throw new ObjectDisposedException(nameof(ManagedTcpServer)); }
            connectedClients = clients.Where(x => x.IsConnected).ToArray();
            if (connectedClients.Length == 0) { throw new InvalidOperationException("There are no clients connected to which data can be sent."); }
        }
        await Task.WhenAll(connectedClients.Select(x => x.SendAsync(data))).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ManagedTcpClient[] connectedClients;
        lock (clientsLock)
        {
            if (isDisposed) { return; }
            isDisposed = true;
            connectedClients = clients.ToArray();
            clients.Clear();
        }
        DataReceived = null;
        ErrorOccurred = null;
        tcpListener.IncomingTcpClient -= TcpListener_IncomingTcpClient;
        tcpListener.ErrorOccurred -= TcpListener_ErrorOccurred;
        tcpListener.Dispose();
        foreach (var client in connectedClients)
        {
            DisposeClient(client);
        }
        GC.SuppressFinalize(this);
    }

    private void DisposeClient(ManagedTcpClient client)
    {
        client.DataReceived -= TcpClient_DataReceived;
        client.ErrorOccurred -= TcpClient_ErrorOccurred;
        client.Dispose();
    }

    private void TcpListener_ErrorOccurred(object? sender, ErrorOccurredEventArgs e)
    {
        ErrorOccurred.InvokeSafely(sender, e);
    }

    private void TcpListener_IncomingTcpClient(object? sender, IncomingTcpClientEventArgs e)
    {
        var client = e.TcpClient;
        lock (clientsLock)
        {
            if (!isDisposed)
            {
                client.ErrorOccurred += TcpClient_ErrorOccurred;
                client.DataReceived += TcpClient_DataReceived;
                if (client.IsConnected)
                {
                    clients.Add(client);
                    return;
                }
            }
        }
        DisposeClient(client);
    }

    private void TcpClient_ErrorOccurred(object? sender, ErrorOccurredEventArgs e)
    {
        if (sender is ManagedTcpClient client && e.ErrorCode != ErrorEventCode.EventHandlerError)
        {
            lock (clientsLock)
            {
                if (!clients.Remove(client)) { return; }
            }
            DisposeClient(client);
        }
        ErrorOccurred.InvokeSafely(sender, e);
    }

    private void TcpClient_DataReceived(object? sender, DataReceivedEventArgs e)
    {
        DataReceived?.Invoke(sender, e);
    }
}
