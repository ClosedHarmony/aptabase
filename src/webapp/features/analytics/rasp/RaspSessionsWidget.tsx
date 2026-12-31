import { Badge } from "@components/Badge";
import { EmptyState } from "@components/EmptyState";
import { ErrorState } from "@components/ErrorState";
import { LoadingState } from "@components/LoadingState";
import { formatDate } from "@fns/format-date";
import { formatNumber } from "@fns/format-number";
import { Link, useSearchParams } from "react-router-dom";
import { Country } from "../dashboard/Country";
import { OS } from "../dashboard/OS";
import { TopNTitle } from "../dashboard/TopNTitle";
import { RaspSession, raspSessions } from "../query";
import { formatThreat, shortSessionId } from "./format";
import { useRaspQuery } from "./useRaspQuery";

type Props = {
  appId: string;
};

const MAX_THREAT_BADGES = 3;

function HeaderCell(props: { children: React.ReactNode; align?: "right" }) {
  return (
    <th className={`py-2 font-medium text-muted-foreground ${props.align === "right" ? "text-right" : "text-left"}`}>
      {props.children}
    </th>
  );
}

function SessionRow(props: { row: RaspSession; appId: string }) {
  const { row } = props;
  const [params, setParams] = useSearchParams();
  function filter(key: string, value: string) {
    const next = new URLSearchParams(params);
    next.set(key, value);
    setParams(next, { preventScrollReset: true });
  }

  return (
    <tr className="border-b last:border-b-0 hover:bg-accent/50">
      <td className="py-2 align-top">
        <Link to={`/${props.appId}/live/${row.id}`} className="font-medium tabular-nums hover:underline" preventScrollReset={true}>
          {shortSessionId(row.id)}
        </Link>
        <div className="text-muted-foreground text-xs">{row.deviceModel} {row.appVersion && (
          <button className="hover:underline" onClick={() => filter("appVersion", row.appVersion)}>v{row.appVersion}</button>
        )}</div>
      </td>
      <td className="py-2 align-top">
        <div className="flex flex-wrap items-center gap-1">
          <button onClick={() => filter("osName", row.osName)} aria-label={`Filter by ${row.osName}`}><OS name={row.osName} /></button>
          <span className="text-muted-foreground text-xs">{row.osVersion}</span>
          {row.countryCode && <Country countryCode={row.countryCode} />}
        </div>
      </td>
      <td className="py-2 align-top">
        <div className="flex flex-wrap gap-1">
          {row.threats.slice(0, MAX_THREAT_BADGES).map((threat) => (
            <Badge key={threat} variant="outline" className="font-normal">
              {formatThreat(threat)}
            </Badge>
          ))}
          {row.threatCount > MAX_THREAT_BADGES && (
            <span className="text-muted-foreground text-xs leading-5">+{row.threatCount - MAX_THREAT_BADGES}</span>
          )}
        </div>
        {!!row.reasons?.length && <details className="mt-1 text-xs">
          <summary className="cursor-pointer text-muted-foreground">Finding details</summary>
          <ul>{row.reasons.map(reason => <li className="break-all" key={reason}>{reason}</li>)}</ul>
        </details>}
      </td>
      <td className="py-2 align-top text-right tabular-nums">
        {row.critical > 0 ? <Badge variant="destructive">{formatNumber(row.critical)}</Badge> : 0}
      </td>
      <td className="py-2 align-top text-right tabular-nums">
        {row.warning > 0 ? <Badge variant="secondary">{formatNumber(row.warning)}</Badge> : 0}
      </td>
      <td className="py-2 align-top text-right tabular-nums">{formatNumber(row.eventsCount)}</td>
      <td className="py-2 align-top text-muted-foreground whitespace-nowrap">{formatDate(row.lastSeen)}</td>
    </tr>
  );
}

/** The most recent sessions in which something was detected. */
export function RaspSessionsWidget(props: Props) {
  const { data, isLoading, isError, refetch } = useRaspQuery({
    queryName: "rasp-sessions",
    appId: props.appId,
    query: raspSessions,
  });
  const rows = data ?? [];

  return (
    <div className="mt-6">
      <div className="flex w-full flex-row justify-between items-end">
        <div>
          <TopNTitle>Sessions with detections</TopNTitle>
          <div className="text-muted-foreground text-sm font-normal">Most recent 25</div>
        </div>
      </div>
      <div className="mt-2">
        {isError ? (
          <ErrorState refetch={refetch} />
        ) : isLoading ? (
          <LoadingState />
        ) : rows.length === 0 ? (
          <EmptyState />
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="border-b">
                <tr>
                  <HeaderCell>Session</HeaderCell>
                  <HeaderCell>Platform</HeaderCell>
                  <HeaderCell>Threats</HeaderCell>
                  <HeaderCell align="right">Critical</HeaderCell>
                  <HeaderCell align="right">Warning</HeaderCell>
                  <HeaderCell align="right">Events</HeaderCell>
                  <HeaderCell align="right">Last seen</HeaderCell>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <SessionRow key={row.id} row={row} appId={props.appId} />
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
