import { render } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";

let currentApp: unknown;

vi.mock("@aptabase/web", () => ({ trackEvent: vi.fn() }));
vi.mock("@features/apps", () => ({
  useApps: () => ({ buildMode: "release" }),
  useCurrentApp: () => currentApp,
}));
vi.mock("@components/Page", () => ({
  Page: ({ children }: { children: unknown }) => <>{children}</>,
  PageHeading: (props: { title: string }) => <h1>{props.title}</h1>,
}));
vi.mock("./CurrentFilters", () => ({ CurrentFilters: () => null }));
vi.mock("./mode/BuildModeSelector", () => ({ BuildModeSelector: () => null }));
vi.mock("./mode/DebugModeBanner", () => ({ DebugModeBanner: () => null }));
vi.mock("./rasp/RaspBreakdownWidget", () => ({
  RaspBreakdownWidget: (props: { appId: string }) => <p>breakdown:{props.appId}</p>,
}));
vi.mock("./rasp/RaspHealthWidget", () => ({
  RaspHealthWidget: (props: { appId: string }) => <p>health:{props.appId}</p>,
}));
vi.mock("./rasp/RaspSessionsWidget", () => ({
  RaspSessionsWidget: (props: { appId: string }) => <p>sessions:{props.appId}</p>,
}));
vi.mock("./rasp/RaspSummaryWidget", () => ({
  RaspSummaryWidget: (props: { appId: string }) => <p>summary:{props.appId}</p>,
}));
vi.mock("./rasp/RaspTrendWidget", () => ({
  RaspTrendWidget: (props: { appId: string }) => <p>trend:{props.appId}</p>,
}));

import { Component as RaspPage } from "./RaspPage";

const app = {
  id: "a1",
  name: "App",
  appKey: "A-1",
  iconPath: "",
  hasEvents: true,
  hasOwnership: true,
  lockReason: undefined,
};

const renderPage = () =>
  render(
    <MemoryRouter>
      <RaspPage />
    </MemoryRouter>,
  );

describe("RaspPage", () => {
  it("renders nothing until an app is selected", () => {
    currentApp = undefined;
    const view = renderPage();
    expect(view.queryByText("Security")).toBeNull();
    expect(view.queryByText("trend:a1")).toBeNull();
  });

  it("shows the heading and every widget scoped to the current app", () => {
    currentApp = app;
    const view = renderPage();
    expect(view.getByText("Security")).toBeTruthy();
    expect(view.getByText("health:a1")).toBeTruthy();
    expect(view.getByText("breakdown:a1")).toBeTruthy();
    expect(view.getByText("trend:a1")).toBeTruthy();
    expect(view.getByText("summary:a1")).toBeTruthy();
    expect(view.getByText("sessions:a1")).toBeTruthy();
  });

  it("survives switching between an app and no app", () => {
    // Regression guard, same as DashboardPage: hooks must stay above the early return.
    const errors = vi.spyOn(console, "error").mockImplementation(() => {});
    currentApp = app;
    const view = renderPage();

    currentApp = undefined;
    expect(() =>
      view.rerender(
        <MemoryRouter>
          <RaspPage />
        </MemoryRouter>,
      ),
    ).not.toThrow();

    currentApp = app;
    expect(() =>
      view.rerender(
        <MemoryRouter>
          <RaspPage />
        </MemoryRouter>,
      ),
    ).not.toThrow();
    errors.mockRestore();
  });
});
