using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(0021)]
public class ProductAudiences : Migration
{
    public override void Up()
    {
        Create.Table("product_audiences")
            .WithNanoIdColumn("id").PrimaryKey()
            .WithNanoIdColumn("app_id").ForeignKey("apps", "id")
            .WithColumn("name").AsString(80).NotNullable()
            .WithColumn("description").AsString(500).NotNullable()
            .WithColumn("conditions").AsString(12000).NotNullable()
            .WithColumn("window_days").AsInt32().NotNullable()
            .WithTimestamps();

        Create.Index("idx_product_audiences_app")
            .OnTable("product_audiences")
            .OnColumn("app_id").Ascending();
    }

    public override void Down()
    {
        Delete.Index("idx_product_audiences_app");
        Delete.Table("product_audiences");
    }
}
