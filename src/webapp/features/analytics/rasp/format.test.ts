import { describe, expect, it } from "vitest";
import { formatThreat, severityOf, summaryKey, trendPoints } from "./format";

describe("formatThreat", () => {
  it("turns RASP event names into readable labels", () => {
    expect(formatThreat("rasp_debug")).toBe("Debug");
    expect(formatThreat("rasp_suspiciousApp")).toBe("Suspicious App");
    expect(formatThreat("rasp_privilegedAccess")).toBe("Privileged Access");
  });

  it("leaves other names alone", () => {
    expect(formatThreat("screen_view")).toBe("screen_view");
    expect(formatThreat("")).toBe("");
  });
});

describe("severityOf", () => {
  it("accepts the known severities and falls back to info", () => {
    expect(severityOf("critical")).toBe("critical");
    expect(severityOf("warning")).toBe("warning");
    expect(severityOf("info")).toBe("info");
    expect(severityOf("")).toBe("info");
  });
});

describe("summaryKey", () => {
  it("distinguishes rows that share a threat but differ in reason", () => {
    const a = summaryKey({ eventName: "rasp_debug", reason: "tracer_pid", severity: "critical" });
    const b = summaryKey({ eventName: "rasp_debug", reason: "frida_port_open", severity: "critical" });
    expect(a).not.toBe(b);
  });
});

describe("trendPoints", () => {
  const identity = (period: string) => period;

  it("pivots one row per (period, severity) into one point per period", () => {
    const points = trendPoints(
      [
        { period: "2026-12-30T10:00:00", severity: "critical", events: 3, sessions: 2 },
        { period: "2026-12-30T10:00:00", severity: "warning", events: 1, sessions: 1 },
        { period: "2026-12-30T11:00:00", severity: "info", events: 7, sessions: 5 },
      ],
      identity,
    );

    expect(points.map((p) => p.label)).toEqual(["2026-12-30T10:00:00", "2026-12-30T11:00:00"]);
    expect(points[0].events).toEqual({ critical: 3, warning: 1, info: 0 });
    expect(points[1].events).toEqual({ critical: 0, warning: 0, info: 7 });
    expect(points[1].sessions).toEqual({ critical: 0, warning: 0, info: 5 });
  });

  it("orders periods chronologically whatever order the rows arrive in", () => {
    const points = trendPoints(
      [
        { period: "2026-12-31T00:00:00", severity: "info", events: 1, sessions: 1 },
        { period: "2026-12-29T00:00:00", severity: "info", events: 1, sessions: 1 },
        { period: "2026-12-30T00:00:00", severity: "info", events: 1, sessions: 1 },
      ],
      identity,
    );
    expect(points.map((p) => p.label)).toEqual([
      "2026-12-29T00:00:00",
      "2026-12-30T00:00:00",
      "2026-12-31T00:00:00",
    ]);
  });

  it("sums rows that share a period and severity", () => {
    const points = trendPoints(
      [
        { period: "2026-12-30T10:00:00", severity: "warning", events: 2, sessions: 2 },
        { period: "2026-12-30T10:00:00", severity: "warning", events: 5, sessions: 4 },
      ],
      identity,
    );
    expect(points).toHaveLength(1);
    expect(points[0].events.warning).toBe(7);
  });

  it("labels points with the given formatter and returns nothing for no rows", () => {
    expect(trendPoints([], identity)).toEqual([]);
    expect(trendPoints([{ period: "2026-12-30", severity: "info", events: 1, sessions: 1 }], () => "Dec 30")[0].label).toBe(
      "Dec 30",
    );
  });
});
