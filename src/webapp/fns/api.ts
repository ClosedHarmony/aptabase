import { toast } from "sonner";

async function handleError(status: number, response: Response): Promise<void> {
  if (status >= 200 && status < 300) return;

  const message = await responseErrorMessage(response, status);
  toast.error(message);
  throw new Error(message);
}

async function responseErrorMessage(response: Response, status: number): Promise<string> {
  const fallback =
    status >= 500
      ? "The server could not complete the request."
      : status === 401
        ? "Your session has expired. Sign in again."
        : status === 403
          ? "You do not have permission to perform this action."
          : status === 404
            ? "The requested resource was not found."
            : "The request could not be completed.";

  try {
    const contentType = response.headers.get("content-type") || "";
    const body = contentType.includes("json") ? await response.json() : await response.text();
    if (typeof body === "string" && body.trim()) return body.trim();
    if (body && typeof body.message === "string" && body.message.trim()) return body.message;
    if (body?.errors && typeof body.errors === "object") {
      const messages = Object.values(body.errors as Record<string, string[]>).flat().filter(Boolean);
      if (messages.length) return messages.join("\n");
    }
  } catch {
    // Keep the status-specific message when the response body is unavailable.
  }

  return fallback;
}

const commonHeaders: RequestInit = {
  credentials: "include",
  redirect: "manual",
};

const mutatingHeaders: RequestInit = {
  ...commonHeaders,
  headers: {
    Accept: "application/json",
    "Content-Type": "application/json",
  },
};

async function _fetch(method: string, path: string, body?: any): Promise<[number, Response]> {
  const response = await window.fetch(`/api${path}`, {
    ...(method === "GET" ? commonHeaders : mutatingHeaders),
    method,
    body: body ? JSON.stringify(body) : undefined,
  });

  return [response.status, response];
}

async function get<T>(path: string, params?: Record<string, any>): Promise<T> {
  const paramsStr = params ? new URLSearchParams(params).toString() : "";
  const pathWithParams = paramsStr ? `${path}?${paramsStr}` : path;

  const [status, response] = await _fetch("GET", pathWithParams);

  await handleError(status, response);
  return await response?.json();
}

async function post<T>(path: string, body?: any): Promise<T> {
  const [status, response] = await _fetch("POST", path, body);

  await handleError(status, response);
  return response.json() as Promise<T>;
}

async function put<T>(path: string, body?: any): Promise<T> {
  const [status, response] = await _fetch("PUT", path, body);

  await handleError(status, response);
  return response.json() as Promise<T>;
}

async function _delete<T>(path: string): Promise<T> {
  const [status, response] = await _fetch("DELETE", path);

  await handleError(status, response);
  return response.json() as Promise<T>;
}

async function getEmpty<T>(path: string, params?: Record<string, any>): Promise<T | null> {
  const paramsStr = params ? new URLSearchParams(params).toString() : "";
  const pathWithParams = paramsStr ? `${path}?${paramsStr}` : path;

  const [status, response] = await _fetch("GET", pathWithParams);

  await handleError(status, response);
  return response.status === 204 ? null : ((await response?.json()) as Promise<T>);
}

export const api = {
  fetch: _fetch,
  post,
  put,
  delete: _delete,
  get,
  handleError,
  getEmpty,
};
