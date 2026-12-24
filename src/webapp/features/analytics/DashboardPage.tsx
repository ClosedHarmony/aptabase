import { LazyLoad } from "@components/LazyLoad";
import { Page, PageHeading } from "@components/Page";
import { Tooltip, TooltipContent, TooltipProvider, TooltipTrigger } from "@components/Tooltip";
import {
  closestCenter,
  DndContext,
  DragEndEvent,
  MouseSensor,
  TouchSensor,
  useSensor,
  useSensors,
} from "@dnd-kit/core";
import { rectSortingStrategy, SortableContext } from "@dnd-kit/sortable";
import { Application, useApps, useCurrentApp } from "@features/apps";
import { IconShare } from "@tabler/icons-react";
import { useAtomValue, useSetAtom } from "jotai/react";
import { useEffect, useMemo, useRef, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, Navigate, useNavigate } from "react-router-dom";
import { dashboardWidgetsAtom, getDashboardWidgetsForAppAtom, SingleWidgetConfig } from "../../atoms/widgets-atoms";
import { CurrentFilters } from "./CurrentFilters";
import { AppShareInfo } from "./dashboard/AppShareInfo";
import { CountryWidget } from "./dashboard/CountryWidget";
import { CityWidget } from "./dashboard/CityWidget";
import { RouteWidget } from "./dashboard/RouteWidget";
import { DurationWidget } from "./dashboard/DurationWidget";
import { EventWidget } from "./dashboard/EventWidget";
import { OSWidget } from "./dashboard/OSWidget";
import { QueryApiBanner } from "./dashboard/QueryApiBanner";
import { OnboardingDashboard } from "./dashboard/OnboardingDashboard";
import { TeaserDashboardContainer } from "./dashboard/TeaserDashboardContainer";
import { VersionWidget } from "./dashboard/VersionWidget";
import { WidgetContainer } from "./dashboard/WidgetContainer";
import { EventsChartWidget } from "./dashboard/custom-widgets/EventsChartWidget";
import { DateFilterContainer } from "./date-filters/DateFilterContainer";
import { MainChartWidget } from "./key_metrics/MainChartWidget";
import { AppLockedContent } from "./locked/AppLockedContent";
import { BuildModeSelector } from "./mode/BuildModeSelector";
import { DebugModeBanner } from "./mode/DebugModeBanner";
import { dashboardScope, getDashboardPreference, saveDashboardPreference } from "./dashboard-preferences";
Component.displayName = "DashboardPage";

export function Component() {
  const app = useCurrentApp();
  const { buildMode } = useApps();

  // Guards live here, above any hook of the dashboard itself: returning early
  // between hooks changes the hook count when switching between apps.
  if (!app) return <Navigate to="/" />;
  if (app.lockReason) {
    return (
      <TeaserDashboardContainer app={app}>
        <AppLockedContent reason={app.lockReason} showActions isOwner={app.hasOwnership} />
      </TeaserDashboardContainer>
    );
  }

  if (!app.hasEvents) return <OnboardingDashboard app={app} />;

  return <AppDashboard key={`${app.id}:${buildMode}`} app={app} />;
}

function AppDashboard({ app }: { app: Application }) {
  const { buildMode } = useApps();
  const navigate = useNavigate();
  const sensors = useSensors(useSensor(MouseSensor), useSensor(TouchSensor));

  const getWidgetsForApp = useAtomValue(getDashboardWidgetsForAppAtom);
  const scope = { appId: app.id, appName: app.name, buildMode };
  const widgetsConfig = getWidgetsForApp(scope);
  const setWidgetsConfig = useSetAtom(dashboardWidgetsAtom);
  const preferenceScope = dashboardScope(app.id, buildMode);
  const hydratedRevision = useRef<number | undefined>();
  const lastSaved = useRef("");
  const preference = useQuery({
    queryKey: ["dashboard-preferences", preferenceScope],
    queryFn: () => getDashboardPreference(preferenceScope),
    refetchInterval: 10000,
  });
  const [preferenceSaveState, setPreferenceSaveState] = useState<"idle" | "saving" | "saved" | "error">("idle");

  useEffect(() => {
    const saved = preference.data;
    if (!saved || saved.revision === hydratedRevision.current) return;
    try {
      const widgets = JSON.parse(saved.widgets);
      if (Array.isArray(widgets)) {
        setWidgetsConfig({ type: "replace", widgets, ...scope });
        hydratedRevision.current = saved.revision;
        lastSaved.current = saved.widgets;
      }
    } catch { /* keep the current local layout when a preference is malformed */ }
  }, [preference.data, app.id, buildMode, setWidgetsConfig]);

  useEffect(() => {
    if (preference.isLoading) return;
    const serialized = JSON.stringify(widgetsConfig);
    if (serialized === lastSaved.current) return;
    setPreferenceSaveState("saving");
    const timer = window.setTimeout(() => {
      void saveDashboardPreference(preferenceScope, widgetsConfig, preference.data?.revision)
        .then((saved) => {
          lastSaved.current = saved.widgets;
          hydratedRevision.current = saved.revision;
          setPreferenceSaveState("saved");
        })
        .catch(() => setPreferenceSaveState("error"));
    }, 250);
    return () => window.clearTimeout(timer);
  }, [widgetsConfig, preferenceScope, preference.data?.revision, preference.isLoading]);
  const widgetsOrder = useMemo(
    () => widgetsConfig.toSorted((wa, wb) => wa.orderIndex - wb.orderIndex).map((w) => w.id),
    [widgetsConfig]
  );

  const resetFilters = () => navigate(`/${app.id}/`);

  const toggleMinimize = (widgetId: string) => {
    setWidgetsConfig({
      type: "toggle-minimized",
      widgetId,
      ...scope,
    });
  };

  const handleDragEnd = (event: DragEndEvent) => {
    const { active, over } = event;

    if (over && active.id !== over.id) {
      const newOverIndex = widgetsOrder.indexOf(active.id.toString());
      const newActiveIndex = widgetsOrder.indexOf(over.id.toString());

      setWidgetsConfig({
        type: "update-order",
        widgetId: active.id.toString(),
        active: { widgetId: active.id.toString(), newIndex: newActiveIndex },
        over: { widgetId: over.id.toString(), newIndex: newOverIndex },
        ...scope,
      });
    }
  };

  const removeWidget = (widgetId: string) => {
    setWidgetsConfig({
      type: "toggle-is-defined",
      widgetId,
      ...scope,
    });
  };

  const renderWidget = (widgetId: string) => {
    const props = { appId: app.id, appName: app.name };
    const widget = widgetsConfig.find((w: SingleWidgetConfig) => w.id === widgetId)!;

    switch (widget.type) {
      case "custom-events-chart":
        return (
          <WidgetContainer
            key={widgetId}
            widgetConfig={widget}
            widgetName={widget?.title ?? "Custom Chart"}
            className="md:col-span-2"
            onToggleMinimize={() => toggleMinimize(widgetId)}
            onRemove={() => removeWidget(widgetId)}
          >
            <EventsChartWidget {...props} widgetConfig={widget} />
          </WidgetContainer>
        );
      case "events-chart":
        return (
          <WidgetContainer
            key={widgetId}
            widgetConfig={widget}
            widgetName={widget?.title ?? "Events Chart"}
            className="md:col-span-2"
            onToggleMinimize={() => toggleMinimize(widgetId)}
          >
            <MainChartWidget {...props} />
          </WidgetContainer>
        );
      case "countries":
        return (
          <LazyLoad key={widgetId}>
            <WidgetContainer
              widgetConfig={widget}
              widgetName={widget?.title ?? "Countries"}
              onToggleMinimize={() => toggleMinimize(widgetId)}
              className="h-full"
            >
              <CountryWidget {...props} />
            </WidgetContainer>
          </LazyLoad>
        );
      case "cities":
        return (
          <LazyLoad key={widgetId}>
            <WidgetContainer
              widgetConfig={widget}
              widgetName={widget?.title ?? "Cities"}
              onToggleMinimize={() => toggleMinimize(widgetId)}
              className="h-full"
            >
              <CityWidget {...props} />
            </WidgetContainer>
          </LazyLoad>
        );
      case "routes":
        return (
          <LazyLoad key={widgetId}>
            <WidgetContainer
              widgetConfig={widget}
              widgetName={widget?.title ?? "Page routes"}
              onToggleMinimize={() => toggleMinimize(widgetId)}
              className="h-full"
            >
              <RouteWidget {...props} />
            </WidgetContainer>
          </LazyLoad>
        );
      case "session-duration":
        return (
          <LazyLoad key={widgetId}>
            <WidgetContainer
              widgetConfig={widget}
              widgetName={widget?.title ?? "Usage duration"}
              onToggleMinimize={() => toggleMinimize(widgetId)}
              className="h-full"
            >
              <DurationWidget {...props} />
            </WidgetContainer>
          </LazyLoad>
        );
      case "operating-systems":
        return (
          <LazyLoad key={widgetId}>
            <WidgetContainer
              widgetConfig={widget}
              widgetName={widget?.title ?? "Operating Systems"}
              onToggleMinimize={() => toggleMinimize(widgetId)}
              className="h-full"
            >
              <OSWidget {...props} />
            </WidgetContainer>
          </LazyLoad>
        );
      case "events":
        return (
          <LazyLoad key={widgetId}>
            <WidgetContainer
              widgetConfig={widget}
              widgetName={widget?.title ?? "Events"}
              onToggleMinimize={() => toggleMinimize(widgetId)}
              className="h-full"
            >
              <EventWidget {...props} />
            </WidgetContainer>
          </LazyLoad>
        );
      case "app-versions":
        return (
          <LazyLoad key={widgetId}>
            <WidgetContainer
              widgetConfig={widget}
              widgetName={widget?.title ?? "App Versions"}
              onToggleMinimize={() => toggleMinimize(widgetId)}
              className="h-full"
            >
              <VersionWidget {...props} />
            </WidgetContainer>
          </LazyLoad>
        );
      default:
        return null;
    }
  };

  const aside = () => {
    if (app.hasOwnership) return null;
    return (
      <TooltipProvider delayDuration={0}>
        <Tooltip>
          <TooltipTrigger>
            <IconShare className="h-4 w-4 text-muted-foreground" />
          </TooltipTrigger>
          <TooltipContent>
            <LazyLoad key="shared-with-me">
              <AppShareInfo appId={app.id} />
            </LazyLoad>
          </TooltipContent>
        </Tooltip>
      </TooltipProvider>
    );
  };

  return (
    <Page title={app.name}>
      {buildMode === "debug" && <DebugModeBanner />}
      <div className="space-y-4">
        <QueryApiBanner app={app} />
        <div className="flex flex-wrap justify-between items-center gap-2">
          <PageHeading title="Dashboard" aside={aside()} onClick={resetFilters} />
          <div className="flex flex-wrap items-center gap-2">
            <Link className="text-sm font-medium hover:underline" to={`/${app.id}/reports`}>
              Product reports
            </Link>
            {preferenceSaveState !== "idle" && (
              <span
                className="text-xs text-muted-foreground"
                aria-live="polite"
                title={
                  preferenceSaveState === "error"
                    ? "Dashboard layout could not be saved"
                    : undefined
                }
              >
                {preferenceSaveState === "saving" && "Saving layout…"}
                {preferenceSaveState === "saved" && "Layout saved"}
                {preferenceSaveState === "error" && "Layout save failed"}
              </span>
            )}
            <BuildModeSelector />
            <DateFilterContainer />
          </div>
        </div>
        <div className="flex w-full justify-end">
          <CurrentFilters />
        </div>
        <DndContext sensors={sensors} collisionDetection={closestCenter} onDragEnd={handleDragEnd}>
          <SortableContext items={widgetsOrder} strategy={rectSortingStrategy}>
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              {widgetsOrder.map((widgetId: string) => renderWidget(widgetId))}
            </div>
          </SortableContext>
        </DndContext>
      </div>
    </Page>
  );
}
