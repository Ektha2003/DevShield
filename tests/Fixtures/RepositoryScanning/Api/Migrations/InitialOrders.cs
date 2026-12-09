namespace Fixture.Shop.Migrations;

public class InitialOrders
{
    protected void Up(MigrationBuilder builder)
    {
        builder.CreateTable(name: "orders");
    }
}
