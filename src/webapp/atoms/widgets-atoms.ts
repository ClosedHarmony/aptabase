import { produce } from "immer";
import { atom, WritableAtom } from "jotai";
import type { BuildMode } from "@features/apps";

export type EventsChartWidgetConfig = {
  selectedEventNames: string[];
};

type WidgetType =
  | "custom-events-chart"
  | "events-chart"
  | "countries"
  | "cities"
  | "routes"
  | "session-duration"
  | "operating-systems"
  | "events"
  | "app-versions";
const userDefinedWidgetTypes: WidgetType[] = ["custom-events-chart"];

export type SingleWidgetConfig<T = any> = {
  id: string;
  title: string;
  type: WidgetType;
  isDefined: boolean;
  isMinimized: boolean;
  orderIndex: number;
  properties?: T;
  supportsRemove?: boolean;
};

export type WidgetsConfig = {
  [key: string]: SingleWidgetConfig[];
};
export const DEFAULT_WIDGETS_CONFIG: SingleWidgetConfig[] = [
  {
    id: "events-chart",
    title: "Custom Chart",
    type: "custom-events-chart",
    isMinimized: false,
    orderIndex: 0,
    isDefined: false,
    properties: {
      selectedEventNames: [],
    },
    supportsRemove: true,
  },
  {
    id: "main-chart",
    title: "Events Chart",
    type: "events-chart",
    isMinimized: false,
    orderIndex: 1,
    isDefined: true,
  },
  {
    id: "country",
    title: "Countries",
    type: "countries",
    isMinimized: false,
    orderIndex: 2,
    isDefined: true,
  },
  {
    id: "os",
    title: "Operating Systems",
    type: "operating-systems",
    isMinimized: false,
    orderIndex: 3,
    isDefined: true,
  },
  {
    id: "city",
    title: "Cities",
    type: "cities",
    isMinimized: false,
    orderIndex: 4,
    isDefined: true,
  },
  {
    id: "routes",
    title: "Page routes",
    type: "routes",
    isMinimized: false,
    orderIndex: 5,
    isDefined: true,
  },
  {
    id: "session-duration",
    title: "Usage duration",
    type: "session-duration",
    isMinimized: false,
    orderIndex: 6,
    isDefined: true,
  },
  {
    id: "event",
    title: "Events",
    type: "events",
    isMinimized: false,
    orderIndex: 7,
    isDefined: true,
  },
  {
    id: "version",
    title: "App Versions",
    type: "app-versions",
    isMinimized: false,
    orderIndex: 8,
    isDefined: true,
  },
];

const EMPTY_CUSTOM_EVENTS_CHART_WIDGET: SingleWidgetConfig<EventsChartWidgetConfig> = {
  id: "events-chart",
  title: "Custom Chart",
  type: "custom-events-chart",
  isMinimized: false,
  orderIndex: 0,
  isDefined: false,
  properties: {
    selectedEventNames: [],
  },
  supportsRemove: true,
};

localStorage.removeItem("dashboard_widgets");

export type DashboardScope = { appId: string; appName: string; buildMode: BuildMode };

function initialLayout({ appName, buildMode }: DashboardScope): SingleWidgetConfig[] {
  if (appName.trim().toLowerCase() !== "luotopia") return DEFAULT_WIDGETS_CONFIG;
  const charts = buildMode === "debug"
    ? [
        ["App lifecycle", "app_open", "session_start", "app_background", "app_foreground"],
        ["Navigation and identity", "screen_view", "login", "logout", "consent_changed"],
      ]
    : [
        ["Course activity", "schedule_view", "course_view", "review_submit"],
      ];
  const presets = charts.map(([title, ...selectedEventNames], index) => ({
    ...EMPTY_CUSTOM_EVENTS_CHART_WIDGET,
    id: `luotopia-${buildMode}-${index}`,
    title,
    isDefined: true,
    properties: { selectedEventNames },
  }));
  const [custom, main, ...rest] = DEFAULT_WIDGETS_CONFIG;
  return orderLuotopiaWidgets([main, ...presets, ...rest, custom]);
}

// Existing browser layouts remain the release layout. Debug gets a separate copy of its defaults.
const layoutKey = ({ appId, buildMode }: DashboardScope) => buildMode === "debug" ? `${appId}:debug` : appId;
const initialWidgetsValue = JSON.parse(localStorage.getItem("dashboard_widgets_map") ?? "null");
const getDashboardWidgetAtom: WritableAtom<WidgetsConfig, WidgetsConfig[], void> = atom(initialWidgetsValue);

export const getDashboardWidgetsForAppAtom = atom((get) => {
  const widgets = get(getDashboardWidgetAtom);
  const getWidgetsForApp = (scope: DashboardScope) => widgets?.[layoutKey(scope)] ?? initialLayout(scope);
  return (scope: DashboardScope) => ensureBuiltInWidgets(getWidgetsForApp(scope), scope);
});

function ensureBuiltInWidgets(widgets: SingleWidgetConfig[], scope: DashboardScope): SingleWidgetConfig[] {
  const migrated = widgets.map((widget) =>
    scope.appName.trim().toLowerCase() === "luotopia" &&
    widget.title === "Friend links" &&
    widget.type === "custom-events-chart"
      ? { ...widget, title: "Page routes", type: "routes" as const, properties: undefined }
      : widget
  );
  const builtIns: SingleWidgetConfig[] = [
    {
      id: "city",
      title: "Cities",
      type: "cities",
      isMinimized: false,
      orderIndex: migrated.length,
      isDefined: true,
    },
    {
      id: "routes",
      title: "Page routes",
      type: "routes",
      isMinimized: false,
      orderIndex: migrated.length + 1,
      isDefined: true,
    },
    {
      id: "session-duration",
      title: "Usage duration",
      type: "session-duration",
      isMinimized: false,
      orderIndex: migrated.length + 2,
      isDefined: true,
    },
  ];
  const result = builtIns.reduce(
    (result, widget) => result.some((item) => item.id === widget.id || item.type === widget.type)
      ? result
      : [...result, widget],
    migrated
  );
  return scope.appName.trim().toLowerCase() === "luotopia" ? orderLuotopiaWidgets(result) : result;
}

function orderLuotopiaWidgets(widgets: SingleWidgetConfig[]): SingleWidgetConfig[] {
  const preferredOrder = [
    "main-chart",
    "events-chart",
    "country",
    "city",
    "routes",
    "session-duration",
    "os",
    "event",
    "version",
  ];
  const rank = (widget: SingleWidgetConfig) => {
    const index = preferredOrder.indexOf(widget.id);
    return index >= 0 ? index : preferredOrder.length;
  };
  return widgets
    .toSorted((a, b) => rank(a) - rank(b) || a.orderIndex - b.orderIndex)
    .map((widget, orderIndex) => ({ ...widget, orderIndex }));
}

export type UpdateDashboardWidgetsAction<T = any> =
  | { type: "replace"; widgets: SingleWidgetConfig[]; }
  | {
      widgetId: string;
      appId: string;
      type: "update-properties";
      properties?: T;
    }
  | {
      widgetId: string;
      appId: string;
      type: "update-order";
      active: { widgetId: string; newIndex: number };
      over: { widgetId: string; newIndex: number };
    }
  | {
      widgetId: string;
      appId: string;
      type: "toggle-minimized";
    }
  | {
      widgetId: string;
      appId: string;
      type: "toggle-is-defined";
    };

export const dashboardWidgetsAtom = atom<null, [UpdateDashboardWidgetsAction & DashboardScope], void>(
  (get) => null,
  (get, set, action) => {
    const widgetsConfig = get(getDashboardWidgetAtom);
    const mapResult = widgetsConfig ?? {};
    const widgetsConfigArray = get(getDashboardWidgetsForAppAtom)(action);

    const result = action.type === "replace" ? ensureBuiltInWidgets(action.widgets, action) : produce(widgetsConfigArray, (draft) => {
      let widgetIndex = draft.findIndex((w) => w.id === action.widgetId);
      if (widgetIndex === -1) {
        draft.push({
          id: action.widgetId,
          title: action.widgetId,
          type: "custom-events-chart",
          isMinimized: false,
          orderIndex: draft.length,
          isDefined: true,
        });
        widgetIndex = draft.length - 1;
      }

      if (action.type === "update-properties") {
        draft[widgetIndex].properties = action.properties;
      } else if (action.type === "update-order") {
        const activeWidget = draft.find((w) => w.id === action.active.widgetId);
        const overWidget = draft.find((w) => w.id === action.over.widgetId);
        if (activeWidget) {
          activeWidget.orderIndex = action.active.newIndex;
        }
        if (overWidget) {
          overWidget.orderIndex = action.over.newIndex;
        }
      } else if (action.type === "toggle-minimized") {
        draft[widgetIndex].isMinimized = !draft[widgetIndex].isMinimized;
      } else if (action.type === "toggle-is-defined") {
        draft[widgetIndex].isDefined = !draft[widgetIndex].isDefined;
        draft[widgetIndex].isMinimized = false;

        if (draft[widgetIndex].isDefined) {
          const areAllUserDefinedWidgetsDefined = draft
            .filter((w) => userDefinedWidgetTypes.includes(w.type))
            .every((w) => w.isDefined);
          if (areAllUserDefinedWidgetsDefined) {
            draft.push(
              produce(EMPTY_CUSTOM_EVENTS_CHART_WIDGET, (customEventsDraft) => {
                customEventsDraft.id = getNextWidgetId(widgetsConfigArray, customEventsDraft.id);
                customEventsDraft.orderIndex = widgetsConfigArray.length;
              })
            );
          }
        } else {
          const widgetsToRemoveIds = draft
            .filter((w) => userDefinedWidgetTypes.includes(w.type) && !w.isDefined && w.id !== action.widgetId)
            .map((w) => w.id);
          const widgetsToRemoveIndexes = widgetsToRemoveIds.map((id) => draft.findIndex((w) => w.id === id));
          widgetsToRemoveIndexes.forEach((toRemoveIndex) => {
            draft.splice(toRemoveIndex, 1);
          });
        }
      }
    });

    const allConfigs = produce(mapResult, (draftResult: any) => {
      draftResult[layoutKey(action)] = result;
    });
    set(getDashboardWidgetAtom, allConfigs);

    localStorage.setItem("dashboard_widgets_map", JSON.stringify(allConfigs));
    window.dispatchEvent(new CustomEvent("aptabase-dashboard-widgets", { detail: { scope: layoutKey(action), widgets: result } }));
  }
);

const getNextWidgetId = (existingWidgets: SingleWidgetConfig[], baseId: string): string => {
  const pattern = new RegExp(`^${baseId}-(\\d+)$`);
  const existingNumbers = existingWidgets
    .map((widget) => {
      const match = widget.id.match(pattern);
      return match ? parseInt(match[1], 10) : null;
    })
    .filter((num): num is number => num !== null);

  const maxNumber = existingNumbers.length > 0 ? Math.max(...existingNumbers) : 0;
  return `${baseId}-${maxNumber + 1}`;
};
