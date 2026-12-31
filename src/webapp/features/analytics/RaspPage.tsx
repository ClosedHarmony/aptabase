import { trackEvent } from "@aptabase/web";
import { Page, PageHeading } from "@components/Page";
import { useApps, useCurrentApp } from "@features/apps";
import { useEffect } from "react";
import { Navigate } from "react-router-dom";
import { CurrentFilters } from "./CurrentFilters";
import { RaspSessionsWidget } from "./rasp/RaspSessionsWidget";
import { RaspHealthWidget } from "./rasp/RaspHealthWidget";
import { RaspBreakdownWidget } from "./rasp/RaspBreakdownWidget";
import { RaspSummaryWidget } from "./rasp/RaspSummaryWidget";
import { RaspTrendWidget } from "./rasp/RaspTrendWidget";
import { BuildModeSelector } from "./mode/BuildModeSelector";
import { DebugModeBanner } from "./mode/DebugModeBanner";

Component.displayName = "RaspPage";
export function Component() {
  const app = useCurrentApp();
  const { buildMode } = useApps();

  useEffect(() => {
    trackEvent("security_viewed");
  }, []);

  if (!app) return <Navigate to="/" />;

  return (
    <Page title="Security">
      {buildMode === "debug" && <DebugModeBanner />}
      <div className="flex justify-between items-center">
        <PageHeading title="Security" subtitle="Your app reports these findings. The server has not independently verified them." />
        <div className="flex items-center">
          <BuildModeSelector />
        </div>
      </div>
      <div className="mt-4">
        <CurrentFilters />
      </div>
      <RaspHealthWidget appId={app.id} />
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6 mt-4">
        <RaspTrendWidget appId={app.id} />
        <RaspSummaryWidget appId={app.id} />
      </div>
      <RaspBreakdownWidget appId={app.id} />
      <RaspSessionsWidget appId={app.id} />
    </Page>
  );
}
