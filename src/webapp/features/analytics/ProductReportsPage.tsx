import { Button } from "@components/Button";
import { Page, PageHeading } from "@components/Page";
import { useCurrentApp } from "@features/apps";
import { api } from "@fns/api";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { Link, Navigate } from "react-router-dom";

type Definition = { id: string; name: string; eventName?: string; steps?: string[]; windowDays?: number };
type Row = {
  group: string;
  users: number;
  total: number;
  rate: number;
  dropOffRate: number;
  step: number;
  eventName: string;
  cohortDate: string;
  cohortUsers: number;
  day1: number;
  day7: number;
  day30: number;
};
const field = "block mt-1 h-10 max-w-full rounded-md border bg-background px-3 text-sm";
const day = 86400000;
const date = (ms: number) => new Date(ms).toISOString().slice(0, 10);
const percent = (value: number) => value.toLocaleString(undefined, { style: "percent", maximumFractionDigits: 1 });

async function request<T>(path: string, body?: object): Promise<T> {
  const [status, response] = await api.fetch(body ? "POST" : "GET", path, body);
  if (status === 409) throw new Error("More than 1,000 members matched. The previous audience is unchanged.");
  if (status === 403) throw new Error("You don’t have permission for this action.");
  if (status === 400)
    throw new Error(
      path.endsWith("/audiences")
        ? "Check the event names and user property filters. Sensitive properties aren’t allowed."
        : "Check the event names and date range.",
    );
  if (!response.ok) throw new Error("Couldn’t load product data. Try again.");
  return response.json();
}

export function Component() {
  const app = useCurrentApp();
  if (!app || app.lockReason) return <Navigate to={app ? `/${app.id}` : "/"} replace />;
  return (
    <Page title={`Product reports · ${app.name}`}>
      <Link className="text-sm hover:underline" to={`/${app.id}`}>
        ← Dashboard
      </Link>
      <PageHeading title="Product reports" subtitle={`${app.name} · Release events · UTC`} />
      <Reports key={app.id} base={`/_apps/${app.id}`} owner={app.hasOwnership} />
    </Page>
  );
}

function Reports({ base, owner }: { base: string; owner: boolean }) {
  const [kind, setKind] = useState("retention");
  const [selected, setSelected] = useState("");
  const [start, setStart] = useState(() => date(Date.now() - 59 * day));
  const [end, setEnd] = useState(() => date(Date.now()));
  const [mode, setMode] = useState("user");
  const [group, setGroup] = useState("all");
  const [audience, setAudience] = useState("");
  const path = `${base}/${kind}`;
  const definitions = useQuery({
    queryKey: [path],
    queryFn: () => request<Definition[]>(path),
    enabled: kind !== "retention",
  });
  const audiences = useQuery({
    queryKey: [`${base}/audiences`],
    queryFn: () => request<Definition[]>(`${base}/audiences`),
    enabled: group === "audience",
  });
  const item = definitions.data?.find((d) => d.id === selected) ?? definitions.data?.[0];
  const audienceId = audience || audiences.data?.[0]?.id;
  const until = Date.parse(end) + day;
  const valid = start && end && end >= start && end <= date(Date.now()) && until - Date.parse(start) <= 365 * day;
  const params = new URLSearchParams({
    from: `${start}T00:00:00Z`,
    to: valid ? new Date(until).toISOString() : "",
    mode,
    group_by: group,
  });
  if (group === "audience" && audienceId) params.set("audience_id", audienceId);
  const url = `${path}${kind === "retention" ? "" : `/${item?.id}/report`}?${params}`;
  const enabled = !!valid && (kind === "retention" || !!item) && (group !== "audience" || !!audienceId);
  const report = useQuery({
    queryKey: ["product-report", base, url],
    enabled,
    retry: false,
    queryFn: () => request<{ data?: Row[]; steps?: Row[] }>(url),
  });
  const rows = report.data?.data ?? report.data?.steps ?? [];
  return (
    <div className="mt-4 space-y-5 text-sm">
      <div className="flex flex-wrap gap-2">
        {Object.entries({ retention: "Retention", conversions: "Conversions", funnels: "Funnels" }).map(
          ([id, label]) => (
            <Button
              key={id}
              variant={kind === id ? "default" : "outline"}
              aria-pressed={kind === id}
              onClick={() => {
                setKind(id);
                setSelected("");
              }}
            >
              {label}
            </Button>
          ),
        )}
      </div>
      <div className="flex flex-wrap items-end gap-3">
        {kind !== "retention" && item && (
          <label>
            Definition
            <select className={field} value={item.id} onChange={(e) => setSelected(e.target.value)}>
              {definitions.data?.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name}
                </option>
              ))}
            </select>
          </label>
        )}
        <label>
          From
          <input className={field} type="date" value={start} max={end} onChange={(e) => setStart(e.target.value)} />
        </label>
        <label>
          Through
          <input
            className={field}
            type="date"
            value={end}
            min={start}
            max={date(Date.now())}
            onChange={(e) => setEnd(e.target.value)}
          />
        </label>
        <label>
          Count
          <select className={field} value={mode} onChange={(e) => setMode(e.target.value)}>
            <option value="user">Users</option>
            <option value="session">Sessions</option>
          </select>
        </label>
        <label>
          Group by
          <select className={field} value={group} onChange={(e) => setGroup(e.target.value)}>
            {Object.entries({
              all: "None",
              platform: "Platform",
              app_version: "App version",
              country: "Country",
              channel: "Channel",
              audience: "Current audience",
            }).map(([id, label]) => (
              <option key={id} value={id}>
                {label}
              </option>
            ))}
          </select>
        </label>
        {group === "audience" && audienceId && (
          <label>
            Audience
            <select className={field} value={audienceId} onChange={(e) => setAudience(e.target.value)}>
              {audiences.data?.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name} · {d.windowDays} days
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
      {owner && kind !== "retention" && (
        <CreateDefinition key={path} path={path} funnel={kind === "funnels"} select={setSelected} />
      )}
      {group === "audience" && owner && <CreateAudience base={base} select={setAudience} />}
      {group === "audience" && owner && audienceId && <RefreshAudience key={audienceId} base={base} id={audienceId} />}
      {!valid ? (
        <p role="alert">Choose up to 365 days ending today or earlier.</p>
      ) : definitions.isError || (group === "audience" && audiences.isError) ? (
        <p role="alert">Couldn’t load definitions. Reload the page.</p>
      ) : definitions.isLoading || (group === "audience" && audiences.isLoading) ? (
        <p>Loading definitions…</p>
      ) : group === "audience" && !audienceId ? (
        <p>No audiences yet. Choose another grouping.</p>
      ) : !enabled ? (
        <p>No saved {kind} for this app.</p>
      ) : report.isError ? (
        <div role="alert">
          {report.error.message}{" "}
          <Button variant="outline" onClick={() => report.refetch()}>
            Retry
          </Button>
        </div>
      ) : report.isLoading ? (
        <p>Loading report…</p>
      ) : (
        <>
          <div className="flex flex-wrap justify-between gap-2 text-muted-foreground">
            <span>
              {kind === "retention"
                ? "Cohorts start on the first active day in this range. A dash means the full day hasn’t been observed."
                : kind === "funnels"
                  ? "Rates compare each step with the previous step."
                  : item?.eventName}
            </span>
            <a className="underline" href={`/api${url}&download=true`}>
              Download JSON
            </a>
          </div>
          {rows.length ? (
            <ReportTable kind={kind} rows={rows} until={until} />
          ) : (
            <p>No matching activity in this period.</p>
          )}
          {rows.length === 100 && <p>Showing the first 100 rows. Narrow the date range or change the grouping.</p>}
        </>
      )}
    </div>
  );
}

function ReportTable({ kind, rows, until }: { kind: string; rows: Row[]; until: number }) {
  const retention = kind === "retention";
  const funnel = kind === "funnels";
  const headers = retention
    ? ["Cohort", "Size", "Day 1", "Day 7", "Day 30"]
    : funnel
      ? ["Step", "Reached", "Conversion", "Drop-off"]
      : ["Total", "Converted", "Conversion"];
  return (
    <div className="overflow-x-auto rounded-lg border">
      <table className="w-full whitespace-nowrap text-right tabular-nums">
        <thead className="bg-muted">
          <tr>
            {["Group", ...headers].map((h) => (
              <th key={h} className="p-3 first:text-left">
                {h}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((r, i) => {
            const retained = (n: number, count: number) =>
              Date.parse(r.cohortDate.slice(0, 10)) + (n + 1) * day > Math.min(until, Date.now())
                ? "—"
                : `${count} (${percent(count / r.cohortUsers)})`;
            const cells = retention
              ? [
                  r.cohortDate.slice(0, 10),
                  r.cohortUsers,
                  retained(1, r.day1),
                  retained(7, r.day7),
                  retained(30, r.day30),
                ]
              : funnel
                ? [
                    `${r.step}. ${r.eventName}`,
                    r.users,
                    r.total ? percent(r.rate) : "—",
                    r.step > 1 && r.total ? percent(r.dropOffRate) : "—",
                  ]
                : [r.total, r.users, percent(r.rate)];
            return (
              <tr key={i} className="border-t hover:bg-muted/50">
                <td className="p-3 text-left">{r.group || "Unknown"}</td>
                {cells.map((cell, index) => (
                  <td key={index} className="p-3">
                    {cell}
                  </td>
                ))}
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function CreateDefinition({ path, funnel, select }: { path: string; funnel: boolean; select: (id: string) => void }) {
  const cache = useQueryClient();
  const create = useMutation({
    mutationFn: (form: FormData) => {
      const events = String(form.get("events"))
        .split(",")
        .map((s) => s.trim());
      if (
        events.length > (funnel ? 10 : 1) ||
        (funnel && events.length < 2) ||
        events.some((e) => !/^[A-Za-z][A-Za-z0-9_.-]{0,59}$/.test(e))
      ) {
        throw new Error(funnel ? "Enter 2–10 valid event names separated by commas." : "Enter one valid event name.");
      }
      return request<{ id: string }>(path, {
        name: String(form.get("name")).trim(),
        ...(funnel ? { steps: events } : { eventName: events[0] }),
      });
    },
    onSuccess: async (result) => {
      await cache.invalidateQueries({ queryKey: [path] });
      select(result.id);
    },
  });
  return (
    <details>
      <summary className="cursor-pointer font-medium">{funnel ? "New funnel" : "New conversion"}</summary>
      <form
        className="mt-3 flex flex-wrap items-end gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          const form = e.currentTarget;
          create.mutate(new FormData(form), {
            onSuccess: () => {
              form.reset();
              form.closest("details")?.removeAttribute("open");
            },
          });
        }}
      >
        <label>
          Name
          <input name="name" className={field} required maxLength={80} pattern=".*\S.*" />
        </label>
        <label>
          {funnel ? "Events in order, separated by commas" : "Event name"}
          <input name="events" required className={field} placeholder={funnel ? "search, course_view" : "sign_up"} />
        </label>
        <Button disabled={create.isPending}>Save</Button>
        {create.isError && <p role="alert">{create.error.message}</p>}
      </form>
    </details>
  );
}

function CreateAudience({ base, select }: { base: string; select: (id: string) => void }) {
  const cache = useQueryClient();
  const path = `${base}/audiences`;
  const groups = { all: "Match all", any: "Match at least one", none: "Exclude any match" };
  const create = useMutation({
    mutationFn: (form: FormData) => {
      const read = (name: string) => String(form.get(name) ?? "").trim();
      let count = 0;
      const conditions = Object.fromEntries(
        Object.keys(groups).map((group) => {
          const events = read(group)
            .split(",")
            .map((e) => e.trim())
            .filter(Boolean);
          const key = read(`${group}-key`);
          const value = read(`${group}-value`);
          if (!!key !== !!value) throw new Error("Enter both the property name and its value.");
          const leaves = [
            ...events.map((name) => ({ type: "event", name })),
            ...(key ? [{ type: "user_property", key, value }] : []),
          ];
          if (leaves.length > 10) throw new Error("Use up to 10 conditions in each group.");
          count += leaves.length;
          return [group, leaves];
        }),
      );
      if (!count) throw new Error("Add an event or a user property.");
      return request<{ id: string }>(path, { name: read("name"), windowDays: Number(read("days")), conditions });
    },
    onSuccess: async (result) => {
      await cache.invalidateQueries({ queryKey: [path] });
      select(result.id);
    },
  });
  return (
    <details>
      <summary className="cursor-pointer font-medium">New audience</summary>
      <form
        className="mt-3 space-y-3 rounded-lg border p-4"
        onSubmit={(e) => {
          e.preventDefault();
          const form = e.currentTarget;
          create.mutate(new FormData(form), {
            onSuccess: () => {
              form.reset();
              form.closest("details")?.removeAttribute("open");
            },
          });
        }}
      >
        <div className="flex flex-wrap gap-3">
          <label>
            Audience name
            <input name="name" className={field} required maxLength={80} pattern=".*\S.*" />
          </label>
          <label>
            Lookback days
            <input name="days" className={field} type="number" required min={1} max={365} defaultValue={30} />
          </label>
        </div>
        {Object.entries(groups).map(([group, title]) => (
          <fieldset key={group} className="flex flex-wrap gap-3 border-t pt-2">
            <legend className="font-medium">{title}</legend>
            <label>
              Events, separated by commas
              <input name={group} className={field} placeholder="search, course_view" />
            </label>
            <label>
              User property
              <input name={`${group}-key`} className={field} maxLength={40} placeholder="plan" />
            </label>
            <label>
              Equals
              <input name={`${group}-value`} className={field} maxLength={180} placeholder="free" />
            </label>
          </fieldset>
        ))}
        <p>Refresh membership after saving to calculate this audience.</p>
        <Button disabled={create.isPending}>Save audience</Button>
        {create.isError && <p role="alert">{create.error.message}</p>}
      </form>
    </details>
  );
}

function RefreshAudience({ base, id }: { base: string; id: string }) {
  const cache = useQueryClient();
  const refresh = useMutation({
    mutationFn: () => request<{ refreshed: number }>(`${base}/audiences/${id}/refresh`, {}),
    onSuccess: () => cache.invalidateQueries({ queryKey: ["product-report", base] }),
  });
  return (
    <div className="flex items-center gap-3">
      <Button variant="outline" disabled={refresh.isPending} onClick={() => refresh.mutate()}>
        Refresh membership
      </Button>
      <span role="status">
        {refresh.isError ? refresh.error.message : refresh.data && `${refresh.data.refreshed} active members`}
      </span>
    </div>
  );
}
