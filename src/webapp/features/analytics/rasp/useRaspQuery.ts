import { useApps } from "@features/apps";
import { useQuery } from "@tanstack/react-query";
import { useAtomValue } from "jotai";
import { useSearchParams } from "react-router-dom";
import { dateFilterValuesAtom } from "../../../atoms/date-atoms";
import { QueryParams } from "../query";

type Props<T> = {
  queryName: string;
  health?: boolean;
  appId: string;
  query: (params: QueryParams) => Promise<T[]>;
};

/**
 * Same filter plumbing as the dashboard widgets: the selected date range plus the
 * country / version / OS / event filters carried in the URL, so every RASP widget on
 * the page responds to the same drill-down. Nothing is fetched until the date range
 * resolves.
 */
export function useRaspQuery<T>(props: Props<T>) {
  const { buildMode } = useApps();
  const [searchParams] = useSearchParams();
  const { startDateIso, endDateIso, granularity } = useAtomValue(dateFilterValuesAtom);

  const countryCode = searchParams.get("countryCode") || "";
  const appVersion = searchParams.get("appVersion") || "";
  const eventName = props.health ? undefined : searchParams.get("eventName") || undefined;
  const severity = props.health ? undefined : searchParams.get("severity") || undefined;
  const osName = searchParams.get("osName") || "";
  const deviceModel = searchParams.get("deviceModel") || "";

  return useQuery({
    queryKey: [
      props.queryName,
      buildMode,
      props.appId,
      startDateIso,
      endDateIso,
      granularity,
      countryCode,
      appVersion,
      eventName,
      severity,
      osName,
      deviceModel,
    ],
    queryFn: () =>
      props.query({
        buildMode,
        appId: props.appId,
        startDate: startDateIso,
        endDate: endDateIso,
        granularity,
        countryCode,
        appVersion,
        eventName,
        severity,
        osName,
        deviceModel,
      }),
    staleTime: 10000,
    enabled: !!startDateIso && !!endDateIso && !!granularity,
  });
}
