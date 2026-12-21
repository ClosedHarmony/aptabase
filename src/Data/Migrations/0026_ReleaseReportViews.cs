using Dapper;
using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(26)]
public sealed class ReleaseReportViews : Migration
{
    private static readonly string[] Tables = ["product_conversions", "product_funnels", "product_audiences"];

    public override void Up()
    {
        // Existing foreign keys follow the table rename. Legacy images use the
        // original names, including for INSERT, DELETE and SELECT FOR UPDATE.
        foreach (var table in Tables)
            Execute.Sql($"""
                ALTER TABLE {table} RENAME TO {table}_by_mode;
                CREATE VIEW {table} AS SELECT * FROM {table}_by_mode
                    WHERE NOT is_debug WITH CASCADED CHECK OPTION;
                """);

        Execute.WithConnection((db, tx) =>
        {
            var apps = db.Query<string>("SELECT id FROM apps WHERE lower(trim(name)) = 'luotopia' AND deleted_at IS NULL", transaction: tx);
            foreach (var appId in apps)
                db.Execute(LuotopiaReports.Insert, LuotopiaReports.Parameters(appId), tx);
        });
    }

    public override void Down()
    {
        foreach (var table in Tables)
            Execute.Sql($"DROP VIEW {table}; ALTER TABLE {table}_by_mode RENAME TO {table}");
    }
}
