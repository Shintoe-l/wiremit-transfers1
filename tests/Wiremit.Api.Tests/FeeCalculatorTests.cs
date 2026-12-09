using Wiremit.Api.Services;
using Xunit;

namespace Wiremit.Api.Tests;

public class FeeCalculatorTests
{
    [Theory]
    [InlineData(10.00, 2.00)]   // minimum applies
    [InlineData(50.00, 2.00)]   // 1.50 → minimum 2.00
    [InlineData(66.66, 2.00)]   // 1.9998 → still under 2.00
    [InlineData(66.67, 2.00)]   // 2.0001 → rounds to 2.00, but min already satisfied
    [InlineData(100.00, 3.00)]  // exact 3%
    [InlineData(1000.00, 30.00)]
    [InlineData(123.45, 3.70)]  // 3.7035 → rounds to 3.70
    public void Calculate_ReturnsExpectedFee(decimal amount, decimal expectedFee)
    {
        var actual = FeeCalculator.Calculate(amount);
        Assert.Equal(expectedFee, actual);
    }

    [Fact]
    public void Calculate_AlwaysReturnsTwoDecimalPlaces()
    {
        // Even when the raw product has more decimals, result is scaled to 2 places.
        var fee = FeeCalculator.Calculate(33.33m); // 0.9999 → min 2.00
        Assert.Equal(2.00m, fee);
        Assert.Equal(2, BitConverter.GetBytes(decimal.GetBits(fee)[3])[2]); // scale == 2
    }
}
