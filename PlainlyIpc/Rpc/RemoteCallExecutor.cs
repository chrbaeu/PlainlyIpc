using System.Reflection;

namespace PlainlyIpc.Rpc;

internal static class RemoteCallExecutor
{
    public static async Task<RemoteMessage> Execute(RemoteCall remoteCall, object instance, IObjectConverter objectConverter)
    {
        if (!remoteCall.InterfaceType.IsAssignableFrom(instance.GetType()))
        {
            return new RemoteError(remoteCall.Uuid, $"The instance is not a valid implementation of the interface '{remoteCall.InterfaceType.FullName}'.");
        }
        MethodInfo? method = instance.GetType().GetRuntimeMethods().FirstOrDefault(x => x.Name.Split('.').Last() == remoteCall.MethodName);
        if (method == null)
        {
            return new RemoteError(remoteCall.Uuid, $"Method '{remoteCall.MethodName}' not found in interface '{instance.GetType().FullName}'.");
        }
        ParameterInfo[] paramInfoList = method.GetParameters();
        if (paramInfoList.Length != remoteCall.Parameters.Length)
        {
            return new RemoteError(remoteCall.Uuid, $"Parameter count mismatch for method '{remoteCall.MethodName}'.");
        }
        Type[] genericArguments = method.GetGenericArguments();
        if (genericArguments.Length != remoteCall.GenericArguments.Length)
        {
            return new RemoteError(remoteCall.Uuid, $"Generic argument count mismatch for method '{remoteCall.MethodName}'.");
        }
        if (paramInfoList.Any(info => info.IsOut || info.ParameterType.IsByRef))
        {
            return new RemoteError(remoteCall.Uuid, $"Method '{remoteCall.MethodName}' is not supported because it has ref or out parameters.");
        }
        try
        {
            object?[] parameters = new object[paramInfoList.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                Type destType = paramInfoList[i].ParameterType;
                if (destType.IsGenericParameter)
                {
                    destType = remoteCall.GenericArguments[destType.GenericParameterPosition];
                }
                byte[] parameterBytes = remoteCall.Parameters[i];
                parameters[i] = objectConverter.Deserialize(parameterBytes, destType);
            }
            if (method.IsGenericMethod)
            {
                method = method.MakeGenericMethod(remoteCall.GenericArguments);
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
