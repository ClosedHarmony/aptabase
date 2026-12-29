import { Badge } from "@components/Badge";
import { useMemo } from "react";
import { raspSummary } from "../query";
import { TopNChart } from "../dashboard/TopNChart";
import { formatThreat, severityOf, Severity, summaryKey } from "./format";
import { useRaspQuery } from "./useRaspQuery";

type Props = {
  appId: string;
};

export function severityVariant(severity: Severity): "destructive" | "secondary" | "outline" {
  switch (severity) {
    case "critical":
      return "destructive";
    case "warning":
      return "secondary";
    default:
      return "outline";
  }
}

/**
 * Every (threat, reason, severity) combination seen in the selected range.
 * Clicking a row filters the whole page to that threat via `?eventName=`,
 * the same drill-down the dashboard's event list uses.
 */
export function RaspSummaryWidget(props: Props) {
  const { data, isLoading, isError, refetch } = useRaspQuery({
    queryName: "rasp-summary",
    appId: props.appId,
    query: raspSummary,
  });

  const rows = data ?? [];
  const rowsByKey = useMemo(() => new Map(rows.map((row) => [summaryKey(row), row])), [rows]);
  // `name` is what TopNChart writes into the URL, so it must be the bare event name.
  const items = rows.map((row) => ({ name: row.eventName, value: row.events, key: summaryKey(row) }));

  return (
    <TopNChart
      id="rasp-summary"
      title="Detections"
      keyLabel="Threat · reason"
      items={items}
      searchParamKey="eventName"
      renderRow={(item) => {
        const row = item.key ? rowsByKey.get(item.key) : undefined;
        if (!row) return <>{item.name}</>;
        const severity = severityOf(row.severity);
        return (
          <span className="flex items-center gap-2 min-w-0">
            <Badge variant={severityVariant(severity)} className="px-1.5 py-0 text-[10px] uppercase">
              {severity}
            </Badge>
            <span className="truncate">{formatThreat(row.eventName)}</span>
            <span className="text-muted-foreground truncate">· {row.reason}</span>
          </span>
        );
      }}
      defaultFormat="absolute"
      valueLabel="Events"
      isLoading={isLoading}
      isError={isError}
      refetch={refetch}
    />
  );
}
