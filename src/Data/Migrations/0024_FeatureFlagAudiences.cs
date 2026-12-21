using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(0024)]
public class FeatureFlagAudiences : Migration
{
    public override void Up()
    {
        // Deleting an audience deletes its overrides, so a value meant for a few
        // never falls back to everyone.
        Create.Column("audience_id").OnTable("feature_flags")
            .AsString(22).Nullable()
            .ForeignKey("product_audiences", "id").OnDelete(System.Data.Rule.Cascade);
    }

    public override void Down()
    {
        Delete.ForeignKey("FK_feature_flags_audience_id_product_audiences_id").OnTable("feature_flags");
        Delete.Column("audience_id").FromTable("feature_flags");
    }
}
