namespace LUMI_Candle.Services;

internal static class DatabaseMoney
{
    internal const decimal Maximum = 999_999_999_999_999_999m;

    internal static bool IsWholeVnd(decimal amount) =>
        amount >= 0 && amount <= Maximum && decimal.Truncate(amount) == amount;
}
