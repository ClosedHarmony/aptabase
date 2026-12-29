import type { RaspSummaryItem, RaspTrendRow } from "../query";

export type Severity = "critical" | "warning" | "info";

/** Display order, worst first. */
export const SEVERITIES: Severity[] = ["critical", "warning", "info"];

/**
 * `rasp_suspiciousApp` → `Suspicious App`, `rasp_debug` → `Debug`.
 * Anything that is not a RASP event name is returned unchanged.
 */
export function formatThreat(eventName: string): string {
  if (!eventName.startsWith("rasp_")) return eventName;
  const words = eventName.substring(5).replace(/([a-z0-9])([A-Z])/g, "$1 $2");
  return words.charAt(0).toUpperCase() + words.slice(1);
}

/** Unknown severities are treated as informational rather than dropped. */
export function severityOf(value: string): Severity {
  return (SEVERITIES as string[]).includes(value) ? (value as Severity) : "info";
}

export function capitalize(value: string): string {
  return value.charAt(0).toUpperCase() + value.slice(1);
}

/** Stable identity of a summary row; also the React key of its chart row. */
export function summaryKey(row: Pick<RaspSummaryItem, "eventName" | "reason" | "severity">): string {
  return `${row.eventName}|${row.reason}|${row.severity}`;
}

export type TrendPoint = {
  label: string;
  events: Record<Severity, number>;
  sessions: Record<Severity, number>;
};

const emptyCounts = (): Record<Severity, number> => ({ critical: 0, warning: 0, info: 0 });

/**
 * Pivots the (period, severity) rows of the trend query into one point per period,
 * oldest first. Periods come back as ISO strings, so lexical order is chronological.
 */
export function trendPoints(rows: RaspTrendRow[], formatLabel: (period: string) => string): TrendPoint[] {
  const byPeriod = new Map<string, TrendPoint>();
  for (const row of rows) {
    const severity = severityOf(row.severity);
    let point = byPeriod.get(row.period);
    if (!point) {
      point = { label: formatLabel(row.period), events: emptyCounts(), sessions: emptyCounts() };
      byPeriod.set(row.period, point);
    }
    point.events[severity] += row.events;
    point.sessions[severity] += row.sessions;
  }
  return [...byPeriod.entries()].sort(([a], [b]) => a.localeCompare(b)).map(([, point]) => point);
}

/** Session ids are UUIDs; the first block is enough to recognise one on screen. */
export function shortSessionId(id: string): string {
  return id.substring(0, 8);
}
