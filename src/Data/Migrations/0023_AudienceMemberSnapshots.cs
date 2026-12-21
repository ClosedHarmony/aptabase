using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(0023)]
public class AudienceMemberSnapshots : Migration
{
    public override void Up()
    {
        Create.Table("product_audience_members")
            .WithNanoIdColumn("audience_id").ForeignKey("product_audiences", "id").PrimaryKey()
            .WithColumn("user_id").AsString(128).PrimaryKey()
            .WithColumn("entered_at").AsDateTime().NotNullable()
            .WithColumn("last_seen").AsDateTime().NotNullable()
            .WithColumn("exited_at").AsDateTime().Nullable()
            .WithColumn("active").AsBoolean().NotNullable().WithDefaultValue(true)
            .WithColumn("events").AsInt64().NotNullable().WithDefaultValue(0)
            .WithColumn("sessions").AsInt64().NotNullable().WithDefaultValue(0)
            .WithColumn("updated_at").AsDateTime().NotNullable().WithDefault(SystemMethods.CurrentUTCDateTime);

        Create.Index("idx_product_audience_members_active")
            .OnTable("product_audience_members")
            .OnColumn("audience_id").Ascending()
            .OnColumn("active").Ascending();
    }

    public override void Down()
    {
        Delete.Index("idx_product_audience_members_active");
        Delete.Table("product_audience_members");
    }
}
