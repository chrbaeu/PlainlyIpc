namespace PlainlyIpc.SourceGenerator;

internal sealed class RemoteProxyClassBuilder
{
    private readonly string fullNamespace;
    private readonly string className;
    private readonly string interfaceType;
    private readonly bool isPartial;
    private readonly string accessibility;
    private readonly List<string> usings = [];
    private readonly List<string> methods = [];

    public RemoteProxyClassBuilder(string fullNamespace, string interfaceNamespace, string interfaceType, string className, bool isPartial, string accessibility)
    {
        this.fullNamespace = fullNamespace;
        this.className = className;
        this.interfaceType = interfaceType;
        this.isPartial = isPartial;
        this.accessibility = accessibility;
        usings.Add("System");
        usings.Add("System.Threading.Tasks");
        usings.Add("PlainlyIpc.Interfaces");
        if (!string.IsNullOrWhiteSpace(interfaceNamespace))
        {
            usings.Add(interfaceNamespace);
        }
    }

    public static bool IsValueTask(string returnType) =>
        returnType == "System.Threading.Tasks.ValueTask" ||
        returnType.StartsWith("System.Threading.Tasks.ValueTask<", StringComparison.Ordinal);

    public void AddRemoteCall(string methodName, string returnType, IReadOnlyList<string> generics, IReadOnlyList<(string Type, string Name, bool IsParams)> parameters)
    {
        if (IsValueTask(returnType))
        {
            throw new NotSupportedException($"Method '{methodName}' returns an unsupported ValueTask. Use Task or Task<T> instead.");
        }
        const string fullTaskName = "System.Threading.Tasks.Task";
        if (returnType == "System.Void") { returnType = "void"; }
        string unpackedReturnType = returnType;
        bool isAsync = returnType == fullTaskName || returnType.StartsWith(fullTaskName + "<", StringComparison.Ordinal);
        if (isAsync)
        {
            int start = fullTaskName.Length + 1;
            unpackedReturnType = returnType == fullTaskName ? "void" : returnType.Substring(start, returnType.Length - start - 1);
        }
        else
        {
            returnType = returnType == "void" ? fullTaskName : $"{fullTaskName}<{returnType}>";
        }
        returnType = TrimNamespace(returnType);
        unpackedReturnType = TrimNamespace(unpackedReturnType);
        bool hasReturnValue = unpackedReturnType != "void";
        string paramDefs = string.Join(", ", parameters.Select(x => $"{(x.IsParams ? "params " : "")}{TrimNamespace(x.Type)} {x.Name}"));
        string paramVals = string.Join(", ", parameters.Select(x => x.Name));
        string genericsStatement = generics.Count > 0 ? $"<{string.Join(", ", generics.Select(TrimNamespace))}>" : "";
        if (isAsync)
        {
            methods.Add($$"""
                    public async {{returnType}} {{methodName}}{{genericsStatement}}({{paramDefs}})
                    {
                        {{(hasReturnValue ? "return " : "")}}await ipcHandler.ExecuteRemote<{{interfaceType}}{{(hasReturnValue ? $", {unpackedReturnType}" : "")}}>(
                            plainlyRpcService => plainlyRpcService.{{methodName}}{{genericsStatement}}({{paramVals}})).ConfigureAwait(false);
                    }
            """);
        }
        else
        {
            methods.Add($$"""
                    [Obsolete("Remote calls are asynchronous. Use the asynchronous version instead.")]
                    public {{unpackedReturnType}} {{methodName}}{{genericsStatement}}({{paramDefs}})
                    {
                        {{(hasReturnValue ? "return " : "")}}Task.Run(() => {{methodName}}Async{{genericsStatement}}({{paramVals}})).GetAwaiter().GetResult();
                    }
            """);
            methods.Add($$"""
                    public async {{returnType}} {{methodName}}Async{{genericsStatement}}({{paramDefs}})
                    {
                        {{(hasReturnValue ? "return " : "")}}await ipcHandler.ExecuteRemote<{{interfaceType}}{{(hasReturnValue ? $", {unpackedReturnType}" : "")}}>(
                            plainlyRpcService => plainlyRpcService.{{methodName}}{{genericsStatement}}({{paramVals}})).ConfigureAwait(false);
                    }
            """);
        }
    }

    public override string ToString()
    {
        return $$"""
            {{string.Join("\n", usings.Select(x => $"using {x};"))}}

            {{(string.IsNullOrWhiteSpace(fullNamespace) ? string.Empty : $"namespace {fullNamespace} {{")}}

                {{accessibility}} {{(isPartial ? "partial" : "sealed")}} class {{className}}{{(interfaceType is null ? "" : $" : {interfaceType}")}}
                {

                    private readonly IIpcHandler ipcHandler;
                
                    public {{className}}(IIpcHandler ipcHandler)
                    {
                        this.ipcHandler = ipcHandler;
                    }

            {{string.Join("\n" + "\n", methods)}}

                }

            {{(string.IsNullOrWhiteSpace(fullNamespace) ? string.Empty : "}")}}
            """;
    }


    private static string TrimNamespace(string typeDefinition)
    {
        if (typeDefinition.StartsWith("System.Threading.Tasks.", StringComparison.Ordinal))
        {
            return typeDefinition.Substring("System.Threading.Tasks.".Length);
        }
        if (typeDefinition.StartsWith("System.", StringComparison.Ordinal) && typeDefinition.Count(x => x == '.') == 1)
        {
            return typeDefinition.Substring("System.".Length);
        }
        return typeDefinition;
    }

}
