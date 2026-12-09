using Checkout;
using Xunit;

public sealed class CheckoutTests
{
    [Theory]
    [InlineData(100, 25, 75)]
    [InlineData(100, 0, 100)]
    [InlineData(100, 100, 0)]
    public void AppliesTheSelectedDiscount(int subtotal, int discount, int expected)
    {
        var checkout = new CheckoutController();
        Assert.Equal(expected, checkout.Checkout(new CheckoutRequest(subtotal, discount)).Total);
    }
}
