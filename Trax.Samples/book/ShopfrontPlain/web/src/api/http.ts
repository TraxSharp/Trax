import type { Problem, ProblemCode } from "./types";

// Where the hub is and who is calling, set once by signIn.
export type ApiConnection = { baseUrl: string; token: string; user: string };

let connection: ApiConnection | null = null;

export function configureApi(next: ApiConnection): void {
  connection = next;
}

export function apiConnection(): ApiConnection {
  if (connection === null) throw new Error("Not signed in: call signIn first.");
  return connection;
}

// A refusal from the hub, with the code to branch on and the message to show.
export class ApiError extends Error {
  readonly code: ProblemCode;

  constructor(code: ProblemCode, message: string) {
    super(message);
    this.name = "ApiError";
    this.code = code;
  }
}

export function toProblem(error: unknown): Problem {
  return error instanceof ApiError
    ? { code: error.code, message: error.message }
    : { code: "UNEXPECTED", message: "Something went wrong." };
}

// Sends one request with the caller's token. Resolves to the answer's body; a refusal throws an ApiError.
export async function call<T>(method: "GET" | "POST", path: string, body?: unknown): Promise<T> {
  const { baseUrl, token } = apiConnection();
  const headers: Record<string, string> = { Authorization: `Bearer ${token}` };
  if (body !== undefined) headers["Content-Type"] = "application/json";

  const response = await fetch(`${baseUrl}${path}`, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const json: unknown = await response.json().catch(() => null);
  if (response.ok) return json as T;
  if (isProblem(json)) throw new ApiError(json.code, json.message);
  throw new ApiError("UNEXPECTED", `${response.status} ${response.statusText}`);
}

function isProblem(body: unknown): body is Problem {
  return (
    typeof body === "object" &&
    body !== null &&
    typeof (body as Problem).code === "string" &&
    typeof (body as Problem).message === "string"
  );
}
