using Dapper;
using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(25)]
public sealed class ProductReportModes : Migration
{
    private static readonly string[] Tables = ["product_conversions", "product_funnels", "product_audiences"];

    public override void Up()
    {
        foreach (var table in Tables)
            Alter.Table(table).AddColumn("is_debug").AsBoolean().NotNullable().WithDefaultValue(false);

        Execute.WithConnection((db, tx) =>
        {
            var apps = db.Query<string>("SELECT id FROM apps WHERE lower(trim(name)) = 'luotopia' AND deleted_at IS NULL", transaction: tx);
            foreach (var appId in apps)
                db.Execute(LuotopiaReports.Insert, LuotopiaReports.Parameters(appId), tx);
        });
    }

    public override void Down()
    {
        // Never silently reclassify debug definitions or snapshots as release.
        Execute.Sql("DELETE FROM product_audience_members WHERE audience_id IN (SELECT id FROM product_audiences WHERE is_debug)");
        foreach (var table in Tables)
        {
            Execute.Sql($"DELETE FROM {table} WHERE is_debug");
            Delete.Column("is_debug").FromTable(table);
        }
    }
}
