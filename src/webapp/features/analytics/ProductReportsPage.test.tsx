import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import { Component } from "./ProductReportsPage";

vi.mock("@features/apps", () => ({ useCurrentApp: () => ({ id: "a1", name: "App", hasOwnership: true }) }));

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

it("keeps incomplete retention days distinct from zero and exports the selected UTC window", async () => {
  const calls: URL[] = [];
  vi.stubGlobal("fetch", async (input: string) => {
    const url = new URL(input, "https://example.test");
    calls.push(url);
    return Response.json({
      data: [{ group: "all", cohortDate: "2025-01-01", cohortUsers: 4, day1: 0, day7: 1, day30: 0 }],
    });
  });
  render(
    <MemoryRouter>
      <QueryClientProvider client={new QueryClient()}>
        <Component />
      </QueryClientProvider>
    </MemoryRouter>,
  );
  const change = (label: string, value: string) =>
    fireEvent.change(screen.getByLabelText(label), { target: { value } });
  change("From", "2025-01-01");
  change("Through", "2025-01-08");
  change("Count", "session");
  await screen.findByText("1 (25%)");
  expect(screen.getByText("0 (0%)")).toBeTruthy();
  expect(screen.getByText("—")).toBeTruthy();
  const download = new URL((screen.getByText("Download JSON") as HTMLAnchorElement).href);
  expect(download.searchParams.get("download")).toBe("true");
  download.searchParams.delete("download");
  expect(download.search).toEqual(calls.at(-1)?.search);
  expect(download.searchParams.get("to")).toBe("2025-01-09T00:00:00.000Z");
  expect(download.searchParams.get("mode")).toBe("session");
  const before = calls.length;
  change("Through", "2026-01-01");
  expect(screen.queryByText("Download JSON")).toBeNull();
  expect(calls.length).toBe(before);
});

it("creates a scoped audience and reports overflow without claiming the snapshot changed", async () => {
  let saved: any;
  vi.stubGlobal("fetch", async (input: string, init: RequestInit) => {
    if (input.endsWith("/refresh")) return new Response(null, { status: 409 });
    if (input === "/api/_apps/a1/audiences") {
      if (init.method === "POST") {
        saved = JSON.parse(String(init.body));
        return Response.json({ id: "aud1" }, { status: 201 });
      }
      return Response.json(saved ? [{ id: "aud1", ...saved }] : []);
    }
    return Response.json({ data: [] });
  });
  render(
    <MemoryRouter>
      <QueryClientProvider client={new QueryClient()}>
        <Component />
      </QueryClientProvider>
    </MemoryRouter>,
  );
  fireEvent.change(screen.getByLabelText("Group by"), { target: { value: "audience" } });
  fireEvent.click(screen.getByText("New audience"));
  fireEvent.change(screen.getByLabelText("Audience name"), { target: { value: "Readers" } });
  fireEvent.change(screen.getAllByLabelText("Events, separated by commas")[2], { target: { value: "purchase" } });
  fireEvent.click(screen.getByText("Save audience"));
  fireEvent.click(await screen.findByText("Refresh membership"));
  expect(saved.conditions.none).toEqual([{ type: "event", name: "purchase" }]);
  await waitFor(() => expect(screen.getByRole("status").textContent).toContain("unchanged"));
  expect(screen.getByText("Download JSON").getAttribute("href")).toContain("audience_id=aud1");
});
