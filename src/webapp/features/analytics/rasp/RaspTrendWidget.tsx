import { Chart, type ChartConfigurationCustomTypesPerDataset } from "@components/Chart";
import { EmptyState } from "@components/EmptyState";
import { ErrorState } from "@components/ErrorState";
import { LoadingState } from "@components/LoadingState";
import { formatPeriod } from "@fns/format-date";
import { formatNumber } from "@fns/format-number";
import { useChartColors } from "@features/theme";
import { useAtomValue } from "jotai";
import { useMemo } from "react";
import { dateFilterValuesAtom } from "../../../atoms/date-atoms";
import { raspTrend } from "../query";
import { TopNTitle } from "../dashboard/TopNTitle";
import { capitalize, SEVERITIES, Severity, trendPoints } from "./format";
import { useRaspQuery } from "./useRaspQuery";

type Props = {
  appId: string;
};

type ChartColors = ReturnType<typeof useChartColors>;

export function severityColor(severity: Severity, colors: ChartColors): string {
  switch (severity) {
    case "critical":
      return colors.destructive;
    case "warning":
      return colors.warning;
    default:
      return colors.series[3] ?? colors.primary;
  }
}

export function RaspTrendWidget(props: Props) {
  const colors = useChartColors();
  const { granularity } = useAtomValue(dateFilterValuesAtom);
  const { data, isLoading, isError, refetch } = useRaspQuery({
    queryName: "rasp-trend",
    appId: props.appId,
    query: raspTrend,
  });
  // The query already bucketed by the selected granularity, so only the label format depends on it.
  const points = useMemo(
    () => trendPoints(data ?? [], (period) => formatPeriod(granularity ?? "day", period)),
    [data, granularity],
  );

  const config = useMemo<ChartConfigurationCustomTypesPerDataset>(
    () => ({
      data: {
        labels: points.map((point) => point.label),
        datasets: SEVERITIES.map((severity) => ({
          type: "bar" as const,
          label: capitalize(severity),
          data: points.map((point) => point.events[severity]),
          backgroundColor: severityColor(severity, colors),
          stack: "events",
          maxBarThickness: 32,
          borderRadius: 2,
        })),
      },
      options: {
        animation: false,
        maintainAspectRatio: false,
        scales: {
          x: {
            stacked: true,
            grid: { display: false },
            ticks: { autoSkip: true, maxRotation: 0, autoSkipPadding: 20, maxTicksLimit: 8 },
            border: { display: false },
          },
          y: {
            stacked: true,
            grid: { tickWidth: 0 },
            beginAtZero: true,
            ticks: { maxTicksLimit: 4, precision: 0 },
            border: { display: false, dash: [4, 4] },
          },
        },
        plugins: {
          legend: {
            position: "top" as const,
            labels: { usePointStyle: true, pointStyle: "circle", boxWidth: 8, boxHeight: 8, padding: 12 },
          },
          tooltip: {
            callbacks: {
              label: (context) => `${context.dataset.label}: ${formatNumber(context.parsed.y)}`,
            },
          },
        },
      },
    }),
    [points, colors],
  );

  return (
    <div className="flex flex-col h-full">
      <div className="flex w-full flex-row justify-between items-end">
        <div>
          <TopNTitle>Detections over time</TopNTitle>
          <div className="text-muted-foreground text-sm font-normal">RASP events by severity</div>
        </div>
      </div>
      <div className="h-60 md:h-80 w-full mt-2">
        {isError ? (
          <ErrorState refetch={refetch} />
        ) : isLoading ? (
          <LoadingState />
        ) : points.length === 0 ? (
          <EmptyState />
        ) : (
          <Chart config={config} />
        )}
      </div>
    </div>
  );
}
