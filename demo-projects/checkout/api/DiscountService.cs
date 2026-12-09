namespace Checkout;

public static class DiscountService
{
    public static decimal Total(decimal subtotal, decimal discountPercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(subtotal);
        ArgumentOutOfRangeException.ThrowIfNegative(discountPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(discountPercent, 100m);
        return decimal.Round(subtotal * (1 - discountPercent / 100), 2, MidpointRounding.AwayFromZero);
    }
}
