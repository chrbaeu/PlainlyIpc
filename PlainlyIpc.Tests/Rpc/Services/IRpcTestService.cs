namespace PlainlyIpc.Tests.Rpc.Services;

internal interface IAdditionService
{
    public int Add(int a, int b);
}

[PlainlyIpc.SourceGenerator.GenerateProxy]
internal interface IRpcTestService : IAdditionService
{
    public void NoResultOp(int x);
    public Task<int> Sum(IEnumerable<int> values);
    public IEnumerable<int> Convert(params int[] values);
    public T Generic<T>(T value);
    public Task<T?> Echo<T>(T? value, bool discard = false) where T : class;
    public Task GetTask();
#pragma warning disable CA1716 // Exercise keyword escaping in generated proxies.
    public Task<int> @return(int @event, int @await);
#pragma warning restore CA1716
    public int ThrowError(string test);
    public Task<ITestDataModel> Roundtrip(ITestDataModel dataModel);
}
