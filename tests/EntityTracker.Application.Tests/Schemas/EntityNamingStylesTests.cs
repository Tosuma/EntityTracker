using EntityTracker.Application.Schemas;
using EntityTracker.Domain;

namespace EntityTracker.Application.Tests.Schemas;

public sealed class EntityNamingStylesTests
{
    [Theory]
    [InlineData("Order line", EntityNamingStyle.AsWritten, "Order line")]
    [InlineData("  Order line ", EntityNamingStyle.AsWritten, "Order line")]
    [InlineData("order line", EntityNamingStyle.PascalCase, "OrderLine")]
    [InlineData("order_line", EntityNamingStyle.CamelCase, "orderLine")]
    [InlineData("OrderLine", EntityNamingStyle.SnakeCase, "order_line")]
    [InlineData("orderLine", EntityNamingStyle.ScreamingSnakeCase, "ORDER_LINE")]
    [InlineData("Order Line", EntityNamingStyle.KebabCase, "order-line")]
    [InlineData("HTTPServerConfig", EntityNamingStyle.SnakeCase, "http_server_config")]
    [InlineData("HTTPServerConfig", EntityNamingStyle.PascalCase, "HttpServerConfig")]
    [InlineData("invoice2024Line", EntityNamingStyle.SnakeCase, "invoice_2024_line")]
    [InlineData("invoice_2024_line", EntityNamingStyle.CamelCase, "invoice2024Line")]
    [InlineData("customer.preference-v2", EntityNamingStyle.PascalCase, "CustomerPreferenceV2")]
    [InlineData("__", EntityNamingStyle.SnakeCase, "__")]
    public void Apply_SpellsTheNamesWordsInTheStyle(string name, EntityNamingStyle style, string expected) =>
        Assert.Equal(expected, EntityNamingStyles.Apply(name, style));

    [Fact]
    public void Apply_IsStableForANameAlreadyInTheStyle()
    {
        foreach (EntityNamingStyle style in Enum.GetValues<EntityNamingStyle>())
        {
            string once = EntityNamingStyles.Apply("Sales order line 2", style);
            Assert.Equal(once, EntityNamingStyles.Apply(once, style));
        }
    }

    [Fact]
    public void EveryStyle_HasADisplayName() =>
        Assert.Equal(["As written", "PascalCase", "camelCase", "snake_case", "SCREAMING_SNAKE_CASE", "kebab-case"],
            Enum.GetValues<EntityNamingStyle>().Select(EntityNamingStyles.DisplayName));
}
