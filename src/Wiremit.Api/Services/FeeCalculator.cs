namespace Wiremit.Api.Services;

/// <summary>
/// Calculates the transfer fee: 3% of amount, minimum USD 2.00.
/// Always returns a value rounded to 2 decimal places with MidpointRounding.AwayFromZero.
/// </summary>
public static class FeeCalculator
{
    private const decimal FeeRate = 0.03m;
    private const decimal MinimumFee = 2.00m;

    public static decimal Calculate(decimal amount)
    {
        // Use decimal exclusively — never float/double for money.
        var fee = amount * FeeRate;

        if (fee < MinimumFee)
        {
            fee = MinimumFee;
        }

        // Round to 2 decimal places; AwayFromZero matches typical financial rounding.
        return Math.Round(fee, 2, MidpointRounding.AwayFromZero);
    }
}
