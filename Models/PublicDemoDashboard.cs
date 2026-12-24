namespace LUMI_Candle.Models;

public sealed record PublicDemoOrder(string Code, string Product, DateOnly Date, decimal Total, string Status);

public sealed record PublicDemoDashboard(int Days, IReadOnlyList<PublicDemoOrder> Orders);
