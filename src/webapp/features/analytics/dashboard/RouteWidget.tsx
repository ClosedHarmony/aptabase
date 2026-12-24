import { useApps } from "@features/apps";
import { useQuery } from "@tanstack/react-query";
import { useAtomValue } from "jotai";
import { useSearchParams } from "react-router-dom";
import { dateFilterValuesAtom } from "../../../atoms/date-atoms";
import { topEventProps } from "../query";
import { TopNChart } from "./TopNChart";

type Props = {
  appId: string;
};

export function RouteWidget(props: Props) {
  const { buildMode } = useApps();
  const [searchParams] = useSearchParams();
  const { startDateIso, endDateIso, granularity } = useAtomValue(dateFilterValuesAtom);
  const countryCode = searchParams.get("countryCode") || "";
  const appVersion = searchParams.get("appVersion") || "";
  const osName = searchParams.get("osName") || "";

  const query = useQuery({
    queryKey: ["page-routes", buildMode, props.appId, startDateIso, endDateIso, countryCode, appVersion, osName],
    queryFn: () => topEventProps({
      buildMode,
      appId: props.appId,
      startDate: startDateIso,
      endDate: endDateIso,
      granularity,
      countryCode,
      appVersion,
      osName,
      eventName: "screen_view",
    }),
    staleTime: 10000,
    enabled: !!startDateIso && !!endDateIso && !!granularity,
  });

  const items = (query.data || [])
    .filter((row) => row.stringKey === "screen_name")
    .map((row) => ({ name: row.stringValue, value: row.events }))
    .sort((a, b) => b.value - a.value);

  return (
    <TopNChart
      id="page-routes"
      title="Page routes"
      items={items}
      defaultFormat="absolute"
      valueLabel="Views"
      isLoading={query.isLoading}
      isError={query.isError}
      refetch={query.refetch}
    />
  );
}
