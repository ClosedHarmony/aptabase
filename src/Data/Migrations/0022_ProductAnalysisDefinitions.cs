using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(0022)]
public class ProductAnalysisDefinitions : Migration
{
    public override void Up()
    {
        Create.Table("product_conversions")
            .WithNanoIdColumn("id").PrimaryKey()
            .WithNanoIdColumn("app_id").ForeignKey("apps", "id")
            .WithColumn("name").AsString(80).NotNullable()
            .WithColumn("event_name").AsString(60).NotNullable()
            .WithTimestamps();
        Create.Index("idx_product_conversions_app").OnTable("product_conversions").OnColumn("app_id").Ascending();

        Create.Table("product_funnels")
            .WithNanoIdColumn("id").PrimaryKey()
            .WithNanoIdColumn("app_id").ForeignKey("apps", "id")
            .WithColumn("name").AsString(80).NotNullable()
            .WithColumn("steps").AsString(4000).NotNullable()
            .WithTimestamps();
        Create.Index("idx_product_funnels_app").OnTable("product_funnels").OnColumn("app_id").Ascending();
    }

    public override void Down()
    {
        Delete.Index("idx_product_funnels_app");
        Delete.Table("product_funnels");
        Delete.Index("idx_product_conversions_app");
        Delete.Table("product_conversions");
    }
}
