namespace PlainlyIpc.ChatDemo.RpcDemo.Services;

[PlainlyIpc.SourceGenerator.GenerateProxy]
internal interface IChatService
{
    public Task SendMessage(string message);
}
