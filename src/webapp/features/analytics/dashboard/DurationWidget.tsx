import { useApps } from "@features/apps";
import { useQuery } from "@tanstack/react-query";
import { useAtomValue } from "jotai";
import { useSearchParams } from "react-router-dom";
import { dateFilterValuesAtom } from "../../../atoms/date-atoms";
import { keyMetrics } from "../query";
import { Metric } from "../key_metrics/Metric";

type Props = {
  appId: string;
};

export function DurationWidget(props: Props) {
  const { buildMode } = useApps();
  const [searchParams] = useSearchParams();
  const { startDateIso, endDateIso, granularity } = useAtomValue(dateFilterValuesAtom);
  const countryCode = searchParams.get("countryCode") || "";
  const appVersion = searchParams.get("appVersion") || "";
  const eventName = searchParams.get("eventName") || "";
  const osName = searchParams.get("osName") || "";

  const query = useQuery({
    queryKey: ["usage-duration", buildMode, props.appId, startDateIso, endDateIso, countryCode, appVersion, eventName, osName],
    queryFn: () => keyMetrics({
      buildMode,
      appId: props.appId,
      startDate: startDateIso,
      endDate: endDateIso,
      granularity,
      countryCode,
      appVersion,
      eventName,
      osName,
    }),
    staleTime: 10000,
    enabled: !!startDateIso && !!endDateIso && !!granularity,
  });

  if (query.isLoading) return <div className="h-24 animate-pulse rounded bg-muted" />;
  if (query.isError) return <div className="p-4 text-sm text-destructive">Couldn’t load usage duration.</div>;

  return (
    <div className="flex flex-wrap items-center justify-center gap-6 py-3">
      <Metric label="Median session" current={query.data?.current.durationSeconds ?? 0} format="duration" />
      <Metric label="Sessions" current={query.data?.current.sessions ?? 0} format="number" />
    </div>
  );
}
