import { api } from "../../fns/api";
import type { WidgetsConfig } from "../../atoms/widgets-atoms";

export type DashboardPreference = {
  scope: string;
  widgets: string;
  revision: number;
  modifiedAt: string;
};

export function dashboardScope(appId: string, buildMode: "debug" | "release") {
  return buildMode === "debug" ? `${appId}:debug` : appId;
}

export async function getDashboardPreference(scope: string) {
  const [status, response] = await api.fetch("GET", `/_dashboard/preferences?scope=${encodeURIComponent(scope)}`);
  if (status === 204) return null;
  await api.handleError(status, response);
  return (await response.json()) as DashboardPreference;
}

export async function saveDashboardPreference(scope: string, widgets: WidgetsConfig[string], revision?: number) {
  return api.put<DashboardPreference>("/_dashboard/preferences", {
    scope,
    widgets: JSON.stringify(widgets),
    revision,
  });
}
