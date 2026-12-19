namespace PlainlyIpc.Tests.Helper;

internal enum Transport { Tcp, NamedPipe }

internal sealed class TestEndpoint
{
    public Func<Task<IIpcHandler>> CreateServer { get; }
    public Func<Task<IIpcHandler>> CreateClient { get; }

    public TestEndpoint(Transport transport, IpcFactory? factory = null)
    {
        factory ??= new IpcFactory();
        if (transport == Transport.Tcp)
        {
            var address = ConnectionAddressFactory.GetIpEndPoint();
            CreateServer = () => factory.CreateTcpIpcServer(address);
            CreateClient = () => factory.CreateTcpIpcClient(address);
        }
        else
        {
            var name = ConnectionAddressFactory.GetNamedPipeName();
            CreateServer = () => factory.CreateNamedPipeIpcServer(name);
            CreateClient = () => factory.CreateNamedPipeIpcClient(name);
        }
    }
}
