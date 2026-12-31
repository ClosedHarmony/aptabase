import { render } from "@testing-library/react";
import { expect, it, vi } from "vitest";
import { RaspHealthWidget } from "./RaspHealthWidget";

const defaults = { sessions: 8, completed: 3, reporting: 4, degraded: 0, failed: 1, unsupported: 0, proofAccepted: 0, proofRejected: 0 };
let sample = defaults;
vi.mock("./useRaspQuery", () => ({ useRaspQuery: () => ({ data: [sample] }) }));
vi.mock("../query", () => ({ raspHealth: vi.fn() }));

it("uses all sessions for coverage and reporting sessions for failure rate", () => {
  sample = defaults;
  const view = render(<RaspHealthWidget appId="app" />);
  expect(view.getByText("37.5%")).toBeTruthy();
  expect(view.getByText("25.0%")).toBeTruthy();
  expect(view.getByText("50.0%")).toBeTruthy();
  view.unmount();
});

it("does not display zero failure rates when the denominator is missing", () => {
  sample = { ...defaults, completed: 0, reporting: 0, failed: 0 };
  const view = render(<RaspHealthWidget appId="app" />);
  expect(view.getAllByText("—")).toHaveLength(3);
  expect(view.getByText("100.0%")).toBeTruthy();
  view.unmount();
});

it("shows server reports without inventing scan coverage", () => {
  sample = { ...defaults, sessions: 0, completed: 0, reporting: 0, failed: 0, proofAccepted: 3, proofRejected: 1 };
  const view = render(<RaspHealthWidget appId="app" />);
  expect(view.getByText(/accepted proofs 3 .*rejected proofs 1/)).toBeTruthy();
  expect(view.queryByText(/%/)).toBeNull();
  view.unmount();
});
