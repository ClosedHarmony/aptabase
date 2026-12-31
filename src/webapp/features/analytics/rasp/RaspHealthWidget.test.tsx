import { render } from "@testing-library/react";
import { expect, it, vi } from "vitest";
import { RaspHealthWidget } from "./RaspHealthWidget";

const sample = { sessions: 8, completed: 3, reporting: 4, degraded: 0, failed: 1, unsupported: 0 };
vi.mock("./useRaspQuery", () => ({ useRaspQuery: () => ({ data: [sample] }) }));
vi.mock("../query", () => ({ raspHealth: vi.fn() }));

it("uses all sessions for coverage and reporting sessions for failure rate", () => {
  const view = render(<RaspHealthWidget appId="app" />);
  expect(view.getByText("37.5%")).toBeTruthy();
  expect(view.getByText("25.0%")).toBeTruthy();
  expect(view.getByText("50.0%")).toBeTruthy();
  view.unmount();
});

it("does not display zero failure rates when the denominator is missing", () => {
  Object.assign(sample, { completed: 0, reporting: 0, failed: 0 });
  const view = render(<RaspHealthWidget appId="app" />);
  expect(view.getAllByText("—")).toHaveLength(3);
  expect(view.getByText("100.0%")).toBeTruthy();
});
