import { render } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { expect, it } from "vitest";
import { OS, osLabel } from "./OS";
import { TopNChart } from "./TopNChart";

it.each(["OpenHarmony", "HarmonyOS", "OHOS", "openharmony"])("keeps the original %s filter behind HarmonyOS", (name) => {
  const view = render(
    <MemoryRouter>
      <TopNChart id="osnames" title="Operating Systems" items={[{ name, value: 8 }]} defaultFormat="percentage"
        searchParamKey="osName" renderRow={(item) => <OS name={item.name} />} />
    </MemoryRouter>
  );
  const link = view.getByText("HarmonyOS").closest("a")!;
  expect(new URL(link.href).searchParams.get("osName")).toBe(name);
  expect(link.querySelector("img")?.src).toContain("harmonyos.svg");
  view.unmount();
});

it("shortens HarmonyOS firmware strings without changing unrelated versions", () => {
  const version = "HED-AL00 7.0.0.109(C00E24R8P3log)";
  expect(osLabel("OpenHarmony", version)).toBe("HarmonyOS 7.0.0.109");
  expect(osLabel("ohos", "6.1.1")).toBe("HarmonyOS 6.1.1");
  expect(osLabel("OHOS", "preview")).toBe("HarmonyOS preview");
  expect(osLabel("Android", version)).toBe(`Android ${version}`);
  expect(osLabel("")).toBe("Unknown");
});
