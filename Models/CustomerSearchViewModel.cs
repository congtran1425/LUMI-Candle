namespace LUMI_Candle.Models;

public sealed record CustomerSearchViewModel(
    string Query,
    IReadOnlyList<CustomerProduct> Products,
    bool HasSearched);
