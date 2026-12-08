using EntityTracker.Application.Dependencies;

namespace EntityTracker.Application.Tests.Dependencies;

public sealed class EntityNameMatchingTests
{
    [Theory]
    [InlineData("customer_order", "CustomerOrder")]
    [InlineData("customerOrder", "Customer Order")]
    [InlineData("CUSTOMER-ORDER", "customer.order")]
    [InlineData("HTTPServer", "http_server")]
    [InlineData("invoice2024Line", "Invoice 2024 line")]
    [InlineData("  Order ", "order")]
    public void DifferentSpellings_AreTheSameEntity(string left, string right) =>
        Assert.True(EntityNameMatching.SameEntity(left, right));

    [Theory]
    [InlineData("Customer", "Customers")]
    [InlineData("Order", "Order line")]
    [InlineData("cust_pref", "customer_preference")]
    public void DifferentNames_AreNot(string left, string right) =>
        Assert.False(EntityNameMatching.SameEntity(left, right));
}
