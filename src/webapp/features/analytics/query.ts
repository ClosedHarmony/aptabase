import { api } from "@fns/api";
import { QueryObserverResult, RefetchOptions } from "@tanstack/react-query";

export type TopNItem = {
  name: string;
  value: number;
};

export type QueryParams = {
  buildMode: "release" | "debug";
  appId: string;
  sessionId?: string;
  deviceModel?: string;
  severity?: string;
  startDate?: string;
  endDate?: string;
  granularity?: Granularity;
  countryCode?: string;
  osName?: string;
  eventName?: string;
  appVersion?: string;
};

export type TopNQueryChildrenProps = {
  isLoading: boolean;
  isError: boolean;
  items: TopNItem[];
  refetch?: (options?: RefetchOptions | undefined) => Promise<QueryObserverResult<TopNItem[], Error>>;
};

export function topCountries(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-countries`, params);
}

export function topRegions(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-regions`, params);
}

export function topCities(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-cities`, params);
}

export function topOperatingSystem(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-operatingsystems`, params);
}

export function topOSVersions(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-osversions`, params);
}

export function topEvents(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-events`, params);
}

export function topAppVersions(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-appversions`, params);
}

export function topAppBuildNumbers(params: QueryParams): Promise<TopNItem[]> {
  return api.get<TopNItem[]>(`/_stats/top-appbuildnumbers`, params);
}

export type KeyMetrics = {
  current: {
    dailyUsers: number;
    sessions: number;
    events: number;
    durationSeconds: number;
  };
  previous?: {
    dailyUsers: number;
    sessions: number;
    events: number;
    durationSeconds: number;
  };
};

export function keyMetrics(params: QueryParams): Promise<KeyMetrics> {
  return api.get<KeyMetrics>(`/_stats/metrics`, params);
}

export type Granularity = "hour" | "day" | "month";

export type PeriodicStats = Array<{
  period: string;
  users: number;
  sessions: number;
  events: number;
}>;

export function periodicStats(params: QueryParams): Promise<PeriodicStats> {
  return api.get<PeriodicStats>(`/_stats/periodic`, params);
}

type EventPropsItem = {
  stringKey: string;
  stringValue: string;
  numericKey: string;
  events: number;
  median: number;
  min: number;
  max: number;
  sum: number;
};

export function topEventProps(params: QueryParams): Promise<EventPropsItem[]> {
  return api.get<EventPropsItem[]>(`/_stats/top-props`, params);
}

export type RaspSummaryItem = {
  eventName: string;
  reason: string;
  severity: string;
  events: number;
  sessions: number;
};

export type RaspTrendRow = {
  period: string;
  severity: string;
  events: number;
  sessions: number;
};

export type RaspSession = {
  reasons: string[];
  id: string;
  firstSeen: string;
  lastSeen: string;
  threatCount: number;
  threats: string[];
  critical: number;
  warning: number;
  eventsCount: number;
  appVersion: string;
  countryCode: string;
  osName: string;
  osVersion: string;
  deviceModel: string;
};

// Runtime-protection (`rasp_*`) events, see the Security page.

export type RaspHealth = {
  proofAccepted: number;
  proofRejected: number;
  sessions: number;
  reporting: number;
  completed: number;
  failed: number;
  degraded: number;
  unsupported: number;
};

export function raspHealth(params: QueryParams): Promise<RaspHealth[]> {
  return api.get<RaspHealth[]>(`/_stats/rasp/health`, params);
}

type RaspBreakdown = { dimension: string; name: string; sessions: number; critical: number };
export function raspBreakdown(params: QueryParams): Promise<RaspBreakdown[]> {
  return api.get<RaspBreakdown[]>(`/_stats/rasp/breakdown`, params);
}

export function raspSummary(params: QueryParams): Promise<RaspSummaryItem[]> {
  return api.get<RaspSummaryItem[]>(`/_stats/rasp/summary`, params);
}

export function raspTrend(params: QueryParams): Promise<RaspTrendRow[]> {
  return api.get<RaspTrendRow[]>(`/_stats/rasp/trend`, params);
}

export function raspSessions(params: QueryParams): Promise<RaspSession[]> {
  return api.get<RaspSession[]>(`/_stats/rasp/sessions`, params);
}

type LiveGeoDataPoint = {
  countryCode: string;
  regionName: string;
  latitude: number;
  longitude: number;
  users: number;
};

export function liveGeoDataPoints(params: QueryParams): Promise<LiveGeoDataPoint[]> {
  return api.get<LiveGeoDataPoint[]>(`/_stats/live-geo`, params);
}

export type LiveRecentSession = {
  id: string;
  eventsCount: number;
  startedAt: string;
  duration: number;
  appVersion: string;
  countryCode: string;
  regionName: string;
  osName: string;
  osVersion: string;
};

export function liveRecentSessions(params: QueryParams): Promise<LiveRecentSession[]> {
  return api.get<LiveRecentSession[]>(`/_stats/live-sessions`, params);
}

export function historicalSessions(params: QueryParams): Promise<LiveRecentSession[]> {
  return api.get<LiveRecentSession[]>(`/_stats/historical-sessions`, params);
}

export type SessionTimeline = {
  eventsName: string[];
  eventsTimestamp: string[];
  eventsStringProps: string[];
  eventsNumericProps: string[];
};

export function liveSessionDetails(params: QueryParams): Promise<LiveRecentSession & SessionTimeline> {
  return api.get<LiveRecentSession & SessionTimeline>(`/_stats/live-session-details`, params);
}
