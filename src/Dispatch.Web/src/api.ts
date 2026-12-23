export class ApiError extends Error {
  constructor(
    message: string,
    public status: number,
  ) {
    super(message);
  }
}
export async function api<T>(
  path: string,
  method = "GET",
  body?: unknown,
): Promise<T> {
  const response = await fetch(path, {
    method,
    credentials: "same-origin",
    headers: {
      ...(body === undefined ? {} : { "Content-Type": "application/json" }),
      "X-Dispatch-UI": "1",
    },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  });
  const text = await response.text();
  let data: unknown;
  try {
    data = text ? JSON.parse(text) : undefined;
  } catch {
    throw new ApiError(
      "DISPATCH returned an unexpected response. Check that the local app is running.",
      response.status,
    );
  }
  if (!response.ok)
    throw new ApiError(
      typeof data === "object" && data && "error" in data
        ? String(data.error)
        : `Request failed (${response.status}).`,
      response.status,
    );
  return data as T;
}
export const action = <T>(
  mailboxId: string | undefined,
  operation: string,
  input: unknown = {},
) => api<T>("/api/action", "POST", { mailboxId, operation, input });
let pairing: Promise<unknown> | undefined;
export function pairBrowser() {
  if(location.protocol==="https:") return Promise.resolve();
  if (!pairing) {
    const token = new URLSearchParams(window.location.hash.slice(1)).get(
      "pair",
    );
    if (token)
      window.history.replaceState(
        null,
        "",
        window.location.pathname + window.location.search,
      );
    pairing = token ? api("/session", "POST", { token }) : Promise.resolve();
  }
  return pairing;
}
