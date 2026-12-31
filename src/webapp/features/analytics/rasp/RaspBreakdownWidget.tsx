import { ErrorState } from "@components/ErrorState";
import { LoadingState } from "@components/LoadingState";
import { TopNChart } from "../dashboard/TopNChart";
import { raspBreakdown } from "../query";
import { useRaspQuery } from "./useRaspQuery";

const labels = { osName: "Platforms", appVersion: "App versions", deviceModel: "Device models" };

export function RaspBreakdownWidget({ appId }: { appId: string }) {
  const { data, isLoading, isError, refetch } = useRaspQuery({ appId, queryName: "rasp-breakdown", query: raspBreakdown });
  if (isLoading) return <LoadingState />;
  if (isError) return <ErrorState refetch={refetch} />;
  if (!data?.length) return null;
  return (
    <div className="mt-6 grid grid-cols-1 gap-6 lg:grid-cols-3">
      {Object.entries(labels).map(([dimension, title]) => {
        const rows = data.filter((row) => row.dimension === dimension);
        return (
          <TopNChart key={dimension} id={`rasp-${dimension}`} title={title} keyLabel="Top 10" valueLabel="Affected sessions"
            searchParamKey={dimension} defaultFormat="absolute"
            items={rows.map((row) => ({ name: row.name, value: row.sessions }))}
            renderRow={({ name }) => {
              const critical = rows.find((row) => row.name === name)?.critical;
              return <>{name}{!!critical && <span className="ml-2 text-xs text-destructive">{critical} critical events</span>}</>;
            }}
          />
        );
      })}
    </div>
  );
}
