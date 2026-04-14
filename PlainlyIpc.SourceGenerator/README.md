# PlainlyIpc.SourceGenerator

`Chriffizient.PlainlyIpc.SourceGenerator` generates RPC proxy classes for `PlainlyIpc`.

## Usage

Add the package to a project that already references `Chriffizient.PlainlyIpc`, then annotate a remote interface or partial class with `GenerateProxy`.

```csharp
using PlainlyIpc.SourceGenerator;

[GenerateProxy]
public interface IChatService
{
    Task SendMessage(string message);
}
```

This generates a proxy class such as `ChatServiceRemoteProxy` that can be constructed with an `IIpcHandler`.

```csharp
var proxy = new ChatServiceRemoteProxy(ipcHandler);
await proxy.SendMessage("Hello");
```
