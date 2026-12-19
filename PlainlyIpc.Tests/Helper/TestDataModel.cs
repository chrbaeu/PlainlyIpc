namespace PlainlyIpc.Tests.Helper;


[Serializable]
internal sealed record TestDataModel : ITestDataModel
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
}
