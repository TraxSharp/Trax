import { afterEach, describe, expect, test, vi } from "vitest";
import {
  httpTransport,
  persistedOperationsDocument,
  serverVersionDocument,
  TraxTransportError,
} from "../trax/index.g";
import { client } from "./graphql";

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const answer = (data: unknown) =>
  new Response(JSON.stringify({ data }), { headers: { "Content-Type": "application/json" } });

// What each request's body was.
function bodies(fetchSpy: { mock: { calls: unknown[][] } }) {
  return fetchSpy.mock.calls.map(([, init]) => JSON.parse((init as RequestInit).body as string));
}

describe("the console's client", () => {
  // Trax refuses GraphQL over GET unless the host opts in, so a query sent as GET fails against
  // every real host.
  test("sends queries as POST", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValue(answer({ operations: null }));

    await client.query(serverVersionDocument, {});

    expect(fetchSpy).toHaveBeenCalled();
    expect((fetchSpy.mock.calls[0][1] as RequestInit).method).toBe("POST");
  });

  // The test page names no document ids, as a host without persisted operations does.
  test("sends every document as text when the host named no ids", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValue(answer({ operations: null }));

    await client.query(serverVersionDocument, {});

    expect(bodies(fetchSpy)[0]).toEqual({ query: serverVersionDocument.text, operationName: "ServerVersion", variables: {} });
  });
});

describe("the generated transport", () => {
  const transport = (byId?: Parameters<typeof httpTransport>[0]["byId"]) =>
    httpTransport({ url: "/trax/graphql", socketUrl: "ws://localhost/trax/graphql", byId });

  test("sends a document the host registered by its id, without its text", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValue(answer({ operations: null }));

    await transport().execute({ document: serverVersionDocument, variables: { a: 1 } });

    expect(bodies(fetchSpy)[0]).toEqual({ id: serverVersionDocument.id, operationName: "ServerVersion", variables: { a: 1 } });
  });

  test("sends a document the host did not register as text", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValue(answer({ operations: null }));

    await transport(() => false).execute({ document: serverVersionDocument, variables: {} });

    expect(bodies(fetchSpy)[0].query).toBe(serverVersionDocument.text);
    expect(bodies(fetchSpy)[0].id).toBeUndefined();
  });

  test("sends persisted-operation management as text, since no host registers it", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValue(answer({ persistedOperations: null }));

    await transport().execute({ document: persistedOperationsDocument, variables: { skip: 0, take: 25 } });

    expect(persistedOperationsDocument.id).toBeNull();
    expect(bodies(fetchSpy)[0].query).toBe(persistedOperationsDocument.text);
  });

  test("a body that is not a GraphQL answer is a transport error naming the status", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(new Response("<html>", { status: 502 }));

    await expect(transport().execute({ document: serverVersionDocument, variables: {} })).rejects.toThrow(
      "The host answered 502 with no GraphQL answer.",
    );
  });
});

describe("the generated transport's checks", () => {
  const options = { url: "/trax/graphql", socketUrl: "wss://ops.example.com/trax/graphql" };

  test.each(["/trax/graphql", "https://ops.example.com/trax/graphql", "http://localhost:5310/trax/graphql", "http://127.0.0.1/g"])(
    "accepts the url %s",
    (url) => expect(() => httpTransport({ ...options, url })).not.toThrow(),
  );

  // fetch resolves these against the page, keeping its scheme and taking the host they name.
  test.each(["//ops.example.com/trax/graphql", "\\\\ops.example.com\\trax", "/\\ops.example.com/g", " //ops.example.com/g", "/\t/ops.example.com/g"])(
    "refuses the url %j, which names a host but no scheme",
    (url) => expect(() => httpTransport({ ...options, url })).toThrow("names a host but no scheme"),
  );

  test("allowInsecureTransport accepts a url that names a host but no scheme", () =>
    expect(() => httpTransport({ ...options, url: "//ops.lan/trax/graphql", allowInsecureTransport: true })).not.toThrow());

  test("refuses a cleartext url to another host", () =>
    expect(() => httpTransport({ ...options, url: "http://ops.example.com/trax/graphql" })).toThrow("is not over TLS"));

  test.each(["wss://ops.example.com/trax/graphql", "ws://localhost:5310/trax/graphql", "ws://127.0.0.1/g", "ws://[::1]/g"])(
    "accepts the socket %s",
    (socketUrl) => expect(() => httpTransport({ ...options, socketUrl })).not.toThrow(),
  );

  test("refuses a cleartext socket to another host", () =>
    expect(() => httpTransport({ ...options, socketUrl: "ws://ops.example.com/trax/graphql" })).toThrow("is not over TLS"));

  test.each(["/trax/graphql", "https://ops.example.com/trax/graphql"])("refuses the socket %s, which is not ws or wss", (socketUrl) =>
    expect(() => httpTransport({ ...options, socketUrl })).toThrow(/not (an absolute )?(a )?ws:\/\/ or wss:\/\/ URL/),
  );

  test("accepts a cleartext socket to the origin of a page served over http", () => {
    vi.stubGlobal("location", { protocol: "http:", host: "ops.lan:8080" });

    expect(() => httpTransport({ ...options, socketUrl: "ws://ops.lan:8080/trax/graphql" })).not.toThrow();
    expect(() => httpTransport({ ...options, socketUrl: "ws://other.lan:8080/trax/graphql" })).toThrow("is not over TLS");
  });

  test.each([
    "ws://ops.lan:8080@evil.example/trax/graphql",
    "ws://ops.lan:8080\\@evil.example/trax/graphql",
    "ws://ops.lan:8080.evil.example/trax/graphql",
    "ws://ops.lan:80800/trax/graphql",
    "ws://ops.lan/trax/graphql",
    "ws://x@ops.lan:8080/trax/graphql",
  ])("refuses the socket %j, which is not the page's origin as written", (socketUrl) => {
    vi.stubGlobal("location", { protocol: "http:", host: "ops.lan:8080" });

    expect(() => httpTransport({ ...options, socketUrl })).toThrow("is not over TLS");
  });

  test("matches the page's origin whatever its case", () => {
    vi.stubGlobal("location", { protocol: "http:", host: "ops.lan:8080" });

    expect(() => httpTransport({ ...options, socketUrl: "WS://OPS.LAN:8080/trax/graphql" })).not.toThrow();
  });

  test("refuses a cleartext socket to the page's host when the page itself is https", () => {
    vi.stubGlobal("location", { protocol: "https:", host: "ops.lan:8080" });

    expect(() => httpTransport({ ...options, socketUrl: "ws://ops.lan:8080/trax/graphql" })).toThrow("is not over TLS");
  });

  // A URL parser is the oracle: the generated checks may refuse what it reads as loopback or the page's origin, but
  // never accept what it reads as cleartext to another host.
  describe.each([undefined, { protocol: "http:", host: "ops.lan:8080" }])("against a URL parser, page %j", (page) => {
    const hosts = ["localhost", "LOCALHOST", "127.0.0.1", "127.1", "127.300.0.1", "0x7f.1", "[::1]", "[0:0:0:0:0:0:0:1]", "ops.lan:8080", "ops.lan", "ops.example.com", "%6cocalhost"];
    const between = ["", ":5000", ":5000@evil.example", "@evil.example", "\\@evil.example", ".evil.example", "%2f@evil.example", "#@evil.example", "?@evil.example", "/"];
    const sweep = (fronts: string[], secure: string, field: "url" | "socketUrl") => {
      for (const front of fronts)
        for (const host of hosts)
          for (const rest of between) {
            const value = `${front}${host}${rest}/trax/graphql`;
            let accepted = true;
            try {
              httpTransport({ ...options, [field]: value });
            } catch {
              accepted = false;
            }
            if (!accepted || !URL.canParse(value)) continue;
            const url = new URL(value);
            const loopback = url.hostname === "localhost" || url.hostname === "[::1]" || /^127\./.test(url.hostname);
            const origin = field === "socketUrl" && page !== undefined && url.host === page.host;
            expect(url.protocol === secure || loopback || origin, value).toBe(true);
          }
    };

    test("url", () => {
      if (page) vi.stubGlobal("location", page);
      sweep(["http://", "HTTP://", "http:", "http:\\\\", "http:/\\", " http://", "\u0001http://", "h\tttp://", "http://user@", "http://localhost@", "https://"], "https:", "url");
    });

    test("socketUrl", () => {
      if (page) vi.stubGlobal("location", page);
      sweep(["ws://", "WS://", "ws:", "ws:\\\\", "ws:/\\", " ws://", "\u0001ws://", "w\ts://", "ws://user@", "ws://ops.lan:8080@", "wss://"], "wss:", "socketUrl");
    });
  });

  test.each([
    ["url", "http://localhost@ops.example.com/trax/graphql"],
    ["url", "http://127.1/trax/graphql"],
    ["url", "http://127.300.0.1/trax/graphql"],
    ["socketUrl", "ws://127.0.0.256/trax/graphql"],
    ["url", "HTTP://ops.example.com/trax/graphql"],
    ["socketUrl", "ws://localhost@ops.example.com/trax/graphql"],
    ["socketUrl", "ws://localhost\\@ops.example.com/trax/graphql"],
    ["socketUrl", "\tws://ops.example.com/trax/graphql"],
  ])("refuses the %s %j, which is cleartext to a host that is not loopback as written", (field, value) =>
    expect(() => httpTransport({ ...options, [field]: value })).toThrow("is not over TLS"),
  );

  test("names the host of a refused url without its user or password", () =>
    expect(() => httpTransport({ ...options, url: "http://ops:SECRET@ops.example.com/trax/graphql" })).toThrow(
      /^The endpoint http:\/\/ops\.example\.com is not over TLS/,
    ));

  test.each([
    ["url", "//ops:SECRET@ops.example.com/trax/graphql?access_token=TOKEN"],
    ["socketUrl", "//ops:SECRET@ops.example.com/trax/graphql?access_token=TOKEN"],
    ["socketUrl", "http://ops:SECRET@ops.example.com/trax/graphql?access_token=TOKEN"],
    ["socketUrl", "ws://ops:SECRET@ops.example.com/trax/graphql?access_token=TOKEN"],
  ])("refuses the %s %j without repeating its password or query", (field, value) => {
    let message = "";
    try {
      httpTransport({ ...options, [field]: value });
    } catch (error) {
      message = (error as Error).message;
    }
    expect(message).not.toBe("");
    expect(message).not.toMatch(/SECRET|TOKEN/);
  });

  // React Native's URL builds, but every getter for a part of the address throws.
  test("checks the url and socket where URL cannot read an address", () => {
    vi.stubGlobal(
      "URL",
      class {
        get protocol(): string {
          throw new Error("URL.protocol is not implemented");
        }
        get hostname(): string {
          throw new Error("URL.hostname is not implemented");
        }
        get host(): string {
          throw new Error("URL.host is not implemented");
        }
      },
    );

    expect(() => httpTransport({ url: "https://ops.example.com/trax/graphql", socketUrl: "wss://ops.example.com/trax/graphql" })).not.toThrow();
    expect(() => httpTransport({ url: "http://localhost:5310/trax/graphql", socketUrl: "ws://localhost:5310/trax/graphql" })).not.toThrow();
    expect(() => httpTransport({ ...options, url: "http://ops.example.com/trax/graphql" })).toThrow("is not over TLS");
    expect(() => httpTransport({ ...options, socketUrl: "ws://ops.example.com/trax/graphql" })).toThrow("is not over TLS");
  });

  test("allowInsecureTransport lifts both refusals", () =>
    expect(() =>
      httpTransport({
        url: "http://ops.lan/trax/graphql",
        socketUrl: "ws://ops.lan/trax/graphql",
        allowInsecureTransport: true,
      }),
    ).not.toThrow());

  test("follows no redirect", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch").mockResolvedValue(answer({ operations: null }));

    await httpTransport(options).execute({ document: serverVersionDocument, variables: {} });

    expect((fetchSpy.mock.calls[0][1] as RequestInit).redirect).toBe("error");
  });

  // redirect: "error" is a request, not a promise: a polyfill or a stand-in fetch may follow anyway.
  test("an answer a fetch followed a redirect to is a transport error, not read", async () => {
    const followed = answer({ operations: { serverVersion: "elsewhere" } });
    Object.defineProperty(followed, "redirected", { value: true });
    vi.spyOn(globalThis, "fetch").mockResolvedValue(followed);

    const sent = httpTransport(options).execute({ document: serverVersionDocument, variables: {} });

    await expect(sent).rejects.toBeInstanceOf(TraxTransportError);
    await expect(sent).rejects.toThrow("redirect");
  });

  test("a redirect handed back as it is, is a transport error", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(new Response(null, { status: 302, headers: { Location: "https://x" } }));

    await expect(httpTransport(options).execute({ document: serverVersionDocument, variables: {} })).rejects.toThrow(
      "redirect (302)",
    );
  });

  test("an answer that is not 2xx and names no GraphQL error is a transport error, whatever data it holds", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(
      new Response(JSON.stringify({ data: { operations: null } }), { status: 500 }),
    );

    const sent = httpTransport(options).execute({ document: serverVersionDocument, variables: {} });

    await expect(sent).rejects.toBeInstanceOf(TraxTransportError);
    await expect(sent).rejects.toThrow("The host answered 500 with no GraphQL error.");
  });

  test("an answer that is not 2xx with a GraphQL error is the host's answer", async () => {
    const errors = [{ message: "Not authorized.", extensions: { code: "AUTH_NOT_AUTHORIZED" } }];
    vi.spyOn(globalThis, "fetch").mockResolvedValue(new Response(JSON.stringify({ errors }), { status: 401 }));

    await expect(httpTransport(options).execute({ document: serverVersionDocument, variables: {} })).resolves.toEqual({
      errors,
    });
  });

  test("an answer longer than maxResponseBytes is a transport error, read no further", async () => {
    const body = JSON.stringify({ data: { operations: { serverVersion: "x".repeat(2048) } } });
    vi.spyOn(globalThis, "fetch").mockResolvedValue(new Response(body, { status: 200 }));

    await expect(
      httpTransport({ ...options, maxResponseBytes: 1024 }).execute({ document: serverVersionDocument, variables: {} }),
    ).rejects.toThrow("more than 1024 bytes");
  });

  test("an answer whose Content-Length is over the limit is refused before it is read", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(
      new Response("{}", { status: 200, headers: { "Content-Length": String(32 * 1024 * 1024) } }),
    );

    await expect(httpTransport(options).execute({ document: serverVersionDocument, variables: {} })).rejects.toThrow(
      `more than ${16 * 1024 * 1024} bytes`,
    );
  });

  test("an answer within the limit is read", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(answer({ operations: null }));

    await expect(
      httpTransport({ ...options, maxResponseBytes: 64 }).execute({ document: serverVersionDocument, variables: {} }),
    ).resolves.toEqual({ data: { operations: null } });
  });
});

// The limits are checked when the transport is built, so a bad one fails there rather than on every request.
describe("the generated transport's limits", () => {
  const options = { url: "/trax/graphql", socketUrl: "wss://ops.example.com/trax/graphql" };

  test.each([0, -1, 1024.5, Number.NaN, Number.POSITIVE_INFINITY])(
    "refuses a maxResponseBytes of %s",
    (maxResponseBytes) => expect(() => httpTransport({ ...options, maxResponseBytes })).toThrow(RangeError),
  );

  test.each([0, -1, Number.NaN])("refuses a requestTimeout of %s", (requestTimeout) =>
    expect(() => httpTransport({ ...options, requestTimeout })).toThrow(RangeError),
  );

  test("accepts an Infinity requestTimeout", () =>
    expect(() => httpTransport({ ...options, requestTimeout: Number.POSITIVE_INFINITY })).not.toThrow());
});

// A fetch other than the platform's (node-fetch, an XHR polyfill) hands back a body the machine server reads too, and
// both hold it to the same limit.
describe("the generated transport's reading of a body that is not a web stream", () => {
  const options = { url: "/trax/graphql", socketUrl: "wss://ops.example.com/trax/graphql" };
  const text = JSON.stringify({ data: { operations: null } });
  const response = (body: unknown, headers: Record<string, string> = {}) =>
    ({
      ok: true,
      status: 200,
      statusText: "OK",
      redirected: false,
      type: "basic",
      headers: new Headers(headers),
      body,
      text: async () => text,
    }) as unknown as Response;
  const chunks = (...parts: string[]) =>
    (async function* () {
      for (const part of parts) yield new TextEncoder().encode(part);
    })();
  const send = (answer: Response, maxResponseBytes?: number) =>
    httpTransport({ ...options, maxResponseBytes, fetch: async () => answer }).execute({
      document: serverVersionDocument,
      variables: {},
    });

  test("reads a Node stream by async iteration", async () =>
    await expect(send(response(chunks(text.slice(0, 10), text.slice(10))))).resolves.toEqual({
      data: { operations: null },
    }));

  test("refuses a Node stream past the limit", async () =>
    await expect(send(response(chunks(text, " ".repeat(64))), 64)).rejects.toThrow("more than 64 bytes"));

  test("reads a body with no stream when it says a length within the limit", async () =>
    await expect(send(response(null, { "Content-Length": String(text.length) }))).resolves.toEqual({
      data: { operations: null },
    }));

  test("refuses a body with no stream and no length, which it cannot read bounded", async () => {
    const sent = send(response(null));

    await expect(sent).rejects.toBeInstanceOf(TraxTransportError);
    await expect(sent).rejects.toMatchObject({
      cause: expect.objectContaining({ message: expect.stringContaining("without a length") }),
    });
  });
});
