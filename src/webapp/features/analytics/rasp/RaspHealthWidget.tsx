import { ErrorState } from "@components/ErrorState";
import { LoadingState } from "@components/LoadingState";
import { formatNumber } from "@fns/format-number";
import { raspHealth } from "../query";
import { useRaspQuery } from "./useRaspQuery";

export function RaspHealthWidget({ appId }: { appId: string }) {
  const { data, isLoading, isError, refetch } = useRaspQuery({ appId, queryName: "rasp-health", query: raspHealth, health: true });
  if (isError) return <ErrorState refetch={refetch} />;
  const row = data?.[0];
  if (isLoading) return <LoadingState />;
  if (!row?.sessions) return <p className="mt-4 text-muted-foreground">No sessions in this period.</p>;
  const metrics = [
    ["Scan coverage", row.completed, row.sessions],
    ["Reported failures", row.failed, row.reporting],
    ["Limited checks", row.degraded, row.reporting],
    ["Unsupported", row.unsupported, row.reporting],
    ["No health report", row.sessions - row.reporting, row.sessions],
  ] as const;
  return (
    <section aria-label="Engine health" className="mt-5 border-y py-4">
      <dl className="grid grid-cols-2 gap-4 md:grid-cols-5">
        {metrics.map(([label, count, total]) => (
          <div key={label}>
            <dt className="text-sm text-muted-foreground">{label}</dt>
            <dd className="text-xl font-medium tabular-nums">
              {total ? `${((100 * count) / total).toFixed(1)}%` : "—"}
              {total > 0 && <span className="block text-xs text-muted-foreground">{formatNumber(count)} of {formatNumber(total)} sessions</span>}
            </dd>
          </div>
        ))}
      </dl>
      <p className="mt-3 text-xs text-muted-foreground">Coverage counts sessions with a completed scan across all threats. A session can report several states. Missing reports give no assurance.</p>
    </section>
  );
}
