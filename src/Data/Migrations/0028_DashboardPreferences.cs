using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(28)]
public sealed class DashboardPreferences : Migration
{
    public override void Up()
    {
        Create.Table("dashboard_preferences")
            .WithNanoIdColumn("user_id").ForeignKey("users", "id").PrimaryKey()
            .WithColumn("scope").AsString(140).PrimaryKey()
            .WithColumn("widgets").AsString(100000).NotNullable()
            .WithColumn("revision").AsInt64().NotNullable().WithDefaultValue(1)
            .WithColumn("modified_at").AsDateTime().NotNullable();
    }

    public override void Down() => Delete.Table("dashboard_preferences");
}
