using System.Reflection;

namespace PlainlyIpc.Rpc;

internal static class RemoteCallExecutor
{
    private static IEnumerable<MethodInfo> GetServiceMethods(Type serviceType)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var methods = serviceType.GetMethods(flags);
        if (!serviceType.IsInterface) { return methods; }

        return methods.Concat(serviceType.GetInterfaces().SelectMany(type => type.GetMethods(flags)));
    }

    public static async Task<RemoteMessage> Execute(RemoteCall remoteCall, object instance, IObjectConverter objectConverter)
    {
        if (!remoteCall.InterfaceType.IsAssignableFrom(instance.GetType()))
        {
            return new RemoteError(remoteCall.Uuid, $"The instance is not a valid implementation of the interface '{remoteCall.InterfaceType.FullName}'.");
        }
        try
        {
            MethodInfo? method = null;
            foreach (var candidate in GetServiceMethods(remoteCall.InterfaceType))
            {
                if (candidate.Name != remoteCall.MethodName ||
                    candidate.GetGenericArguments().Length != remoteCall.GenericArguments.Length ||
                    candidate.GetParameters().Length != remoteCall.Parameters.Length) { continue; }

                if (method is not null)
                {
                    return new RemoteError(remoteCall.Uuid, $"Ambiguous RPC method '{remoteCall.MethodName}' on '{remoteCall.InterfaceType.FullName}'.");
                }
                method = candidate;
            }
            if (method is null)
            {
                return new RemoteError(remoteCall.Uuid, $"No matching method '{remoteCall.MethodName}' on '{remoteCall.InterfaceType.FullName}'.");
            }
            if (method.IsGenericMethod)
            {
                method = method.MakeGenericMethod(remoteCall.GenericArguments);
            }
            ParameterInfo[] paramInfoList = method.GetParameters();
            if (paramInfoList.Any(info => info.IsOut || info.ParameterType.IsByRef))
            {
                return new RemoteError(remoteCall.Uuid, $"Method '{remoteCall.MethodName}' is not supported because it has ref or out parameters.");
            }
            object?[] parameters = new object[paramInfoList.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                parameters[i] = objectConverter.Deserialize(remoteCall.Parameters[i], paramInfoList[i].ParameterType);
            }
            var genericReturnType = method.ReturnType.IsGenericType ? method.ReturnType.GetGenericTypeDefinition() : null;
            if (method.ReturnType == typeof(ValueTask) || genericReturnType == typeof(ValueTask<>))
            {
                return new RemoteError(remoteCall.Uuid, $"Method '{method.Name}' returns an unsupported ValueTask. Use Task or Task<T> instead.");
            }
            object? resultOrTask = method.Invoke(instance, parameters);
            object? result = null;
            if (resultOrTask is Task task)
            {
                await task.ConfigureAwait(false);
                if (genericReturnType == typeof(Task<>))
                {
                    var resultProperty = resultOrTask.GetType().GetProperty("Result");
                    result = resultProperty?.GetValue(resultOrTask);
                }
            }
            else if (resultOrTask is IAsyncResult)
            {
                throw new InvalidOperationException("Return values of type IAsyncResult are not supported.");
            }
            else
            {
                result = resultOrTask;
            }
            return new RemoteResult(remoteCall.Uuid, objectConverter.Serialize(result));
        }
        catch (Exception exception)
        {
            return new RemoteError(remoteCall.Uuid, exception.ToString());
        }
    }

}
