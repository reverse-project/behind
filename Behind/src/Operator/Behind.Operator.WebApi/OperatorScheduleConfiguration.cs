namespace Behind.Operator.WebApi;

public sealed record OperatorScheduleConfiguration
{
    public string ServiceUserId { get; init; } = "";
    public int GraphOptionPageSize { get; init; } = 100;
}
