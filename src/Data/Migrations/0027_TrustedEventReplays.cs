using FluentMigrator;

namespace Aptabase.Data.Migrations;

[Migration(27)]
public sealed class TrustedEventReplays : Migration
{
    public override void Up()
    {
        Create.Table("trusted_event_replays")
            .WithColumn("id").AsInt64().PrimaryKey().Identity()
            .WithColumn("app_id").AsString(22).NotNullable()
            .WithColumn("source").AsString(32).NotNullable()
            .WithColumn("event_id").AsString(128).NotNullable()
            .WithColumn("payload").AsCustom("jsonb").NotNullable()
            .WithColumn("accepted_at").AsDateTime().NotNullable().WithDefault(SystemMethods.CurrentUTCDateTime)
            .WithColumn("last_replayed_at").AsDateTime().Nullable()
            .WithColumn("replay_count").AsInt32().NotNullable().WithDefaultValue(0);

        Create.Index("uq_trusted_event_replays_app_source_event")
            .OnTable("trusted_event_replays")
            .OnColumn("app_id").Ascending()
            .OnColumn("source").Ascending()
            .OnColumn("event_id").Ascending()
            .WithOptions().Unique();
    }

    public override void Down() => Delete.Table("trusted_event_replays");
}
