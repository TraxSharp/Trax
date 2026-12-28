import { createClient } from 'graphql-ws';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { checkout } from '../machines/checkout/checkout';
import type { SubscriptionSink } from './machineServer';
import { createRunProgress } from './runProgress';
import {
  createTraxClient,
  requireSecureSocket,
  TraxOperationError,
  type MachineDocuments,
  type TraxSocket,
  type TraxSocketFactory,
  type TraxSocketOptions,
} from './traxClient';

// The runtime a generated client binds to: its transport's refusals, the shared socket, and what configureTrax does to
// a server and a stream made before it.

interface FakeSocket extends TraxSocket {
  options: TraxSocketOptions;
  subscriptions: { payload: { id: string; variables: Record<string, unknown> }; sink: SubscriptionSink; closed: boolean }[];
  disposed: boolean;
}

const sockets: FakeSocket[] = [];
const factory: TraxSocketFactory = (options) => {
  const socket: FakeSocket = {
    options,
    subscriptions: [],
    disposed: false,
    subscribe(payload, sink) {
      const subscription = { payload, sink, closed: false };
      socket.subscriptions.push(subscription);
      return () => {
        subscription.closed = true;
      };
    },
    dispose() {
      socket.disposed = true;
    },
  };
  sockets.push(socket);
  return socket;
};

const requests: { url: string; init: RequestInit }[] = [];
const answering = (response: () => Response) =>
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    requests.push({ url, init });
    return response();
  });
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });

const secure = { url: 'https://host/graphql', socketUrl: 'wss://host/graphql' };

afterEach(() => {
  vi.unstubAllGlobals();
  sockets.length = 0;
  requests.length = 0;
});

describe('requireSecureSocket', () => {
  it.each(['wss://host/graphql', 'ws://localhost:5000/graphql', 'ws://127.0.0.1/graphql', 'ws://[::1]/graphql'])(
    'accepts %s',
    (url) => {
      expect(() => requireSecureSocket(url, false)).not.toThrow();
    },
  );

  it('refuses a ws: socket to another host unless the network is trusted', () => {
    expect(() => requireSecureSocket('ws://api:8080/graphql', false)).toThrow(/socket ws:\/\/api:8080 is not over TLS/);
    expect(() => requireSecureSocket('ws://user:secret@api/graphql', false)).toThrow(/socket ws:\/\/api is not/);
    expect(() => requireSecureSocket('ws://api:8080/graphql', true)).not.toThrow();
  });

  it('refuses what is not an absolute ws: or wss: URL, trusted or not', () => {
    expect(() => requireSecureSocket('/graphql', true)).toThrow(/not an absolute ws:\/\/ or wss:\/\/ URL/);
    expect(() => requireSecureSocket('https://host/graphql', true)).toThrow(/not a ws:\/\/ or wss:\/\/ URL/);
  });

  it('refuses a loopback spelled any other way', () => {
    expect(() => requireSecureSocket('ws://127.1/graphql', false)).toThrow(/not over TLS/);
    expect(() => requireSecureSocket('ws://localhost.evil.example/graphql', false)).toThrow(/not over TLS/);
  });
});

describe('createTraxClient', () => {
  it('takes graphql-ws createClient as its socket factory', () => {
    expect(() => createTraxClient(createClient)).not.toThrow();
  });

  it('refuses to send before configureTrax', async () => {
    const trax = createTraxClient(factory);
    await expect(trax.sendDocument('id', {}, [])).rejects.toThrow(/Call configureTrax/);
  });

  it('refuses a request timeout or answer limit no request can keep', () => {
    const trax = createTraxClient(factory);
    expect(() => trax.configureTrax({ ...secure, requestTimeout: 0 })).toThrow(RangeError);
    expect(() => trax.configureTrax({ ...secure, requestTimeout: 2 ** 31 })).toThrow(RangeError);
    expect(() => trax.configureTrax({ ...secure, maxResponseBytes: Number.NaN })).toThrow(RangeError);
    expect(() => trax.configureTrax({ ...secure, maxResponseBytes: 1.5 })).toThrow(RangeError);
    expect(trax.traxGeneration()).toBe(0);
  });
});

describe('configureTrax with the hub', () => {
  it('derives the endpoint and the socket from the hub, over TLS when the hub is', () => {
    const trax = createTraxClient(factory);
    trax.configureTrax({ hub: 'https://shop.example.com/' });
    expect(trax.traxConnection()).toMatchObject({
      url: 'https://shop.example.com/trax/graphql',
      socketUrl: 'wss://shop.example.com/trax/graphql',
    });
    trax.configureTrax({ hub: 'http://localhost:5080' });
    expect(trax.traxConnection()).toMatchObject({
      url: 'http://localhost:5080/trax/graphql',
      socketUrl: 'ws://localhost:5080/trax/graphql',
    });
  });

  it('cuts every trailing slash, and a long run of them is cut as fast as one', () => {
    const trax = createTraxClient(factory);
    trax.configureTrax({ hub: 'https://shop.example.com/base///' });
    expect(trax.traxConnection()).toMatchObject({ url: 'https://shop.example.com/base/trax/graphql' });
    const started = performance.now();
    expect(() => trax.configureTrax({ hub: `https://shop.example.com${'/'.repeat(100_000)}x?` })).toThrow(
      'The hub is not an absolute',
    );
    expect(performance.now() - started).toBeLessThan(1000);
  });

  it('keeps the cleartext checks: an http: hub that is not loopback is refused unless the network is trusted', async () => {
    answering(() => json({ data: {} }));
    const trax = createTraxClient(factory);
    trax.configureTrax({ hub: 'http://shop.example.com', token: 't' });
    await expect(trax.sendDocument('doc', {}, [])).rejects.toThrow(/not over TLS/);
    expect(() => trax.traxSocket()).toThrow(/socket ws:\/\/shop.example.com is not over TLS/);
    expect(requests).toHaveLength(0);
    expect(sockets).toHaveLength(0);

    trax.configureTrax({ hub: 'http://shop.example.com', allowInsecureTransport: true });
    await expect(trax.sendDocument('doc', {}, [])).resolves.toEqual({});
  });

  it('refuses a hub that is not an absolute http: or https: address, and one given with a url', () => {
    const trax = createTraxClient(factory);
    for (const hub of ['/api', 'shop.example.com', 'ws://shop.example.com', 'https://', 'https://shop?x=1', 'https://shop#top'])
      expect(() => trax.configureTrax({ hub })).toThrow(/not an absolute http/);
    expect(() => trax.configureTrax({ hub: 'https://shop', url: 'https://other/graphql' })).toThrow(/not both/);
    expect(() => trax.configureTrax({ url: 'https://shop/graphql' })).toThrow(/both url and socketUrl/);
    expect(trax.traxGeneration()).toBe(0);
  });

  it('sends the token as a bearer on each request and as authToken on the socket, read each time', async () => {
    answering(() => json({ data: {} }));
    const trax = createTraxClient(factory);
    let token = 'one';
    trax.configureTrax({ hub: 'https://shop', token: () => token, headers: () => ({ 'X-Tenant': 'a' }) });

    await trax.sendDocument('doc', {}, []);
    token = 'two';
    await trax.sendDocument('doc', {}, []);
    trax.traxSocket();

    expect(requests.map((r) => r.init.headers)).toEqual([
      { 'Content-Type': 'application/json', 'X-Tenant': 'a', Authorization: 'Bearer one' },
      { 'Content-Type': 'application/json', 'X-Tenant': 'a', Authorization: 'Bearer two' },
    ]);
    await expect(sockets[0].options.connectionParams?.()).resolves.toEqual({ authToken: 'two' });
  });
});

describe('sendDocument', () => {
  it('sends the id and the defined variables, never a document, with the headers, and follows no redirect', async () => {
    answering(() => json({ data: { place: { order: 'o-1' } } }));
    const trax = createTraxClient(factory);
    trax.configureTrax({ ...secure, headers: () => ({ 'X-Api-Key': 'k' }) });

    await expect(trax.sendDocument('doc-1', { a: 1, b: undefined }, ['place', 'order'])).resolves.toBe('o-1');

    const [{ url, init }] = requests;
    expect(url).toBe(secure.url);
    expect(JSON.parse(init.body as string)).toEqual({ id: 'doc-1', variables: { a: 1 } });
    expect(init.redirect).toBe('error');
    expect((init.headers as Record<string, string>)['X-Api-Key']).toBe('k');
  });

  it('refuses a cleartext url to another host before sending, unless the connection allows it', async () => {
    answering(() => json({ data: {} }));
    const trax = createTraxClient(factory);
    trax.configureTrax({ url: 'http://api:8080/graphql', socketUrl: 'wss://api/graphql' });
    await expect(trax.sendDocument('doc', {}, [])).rejects.toThrow(/not over TLS/);
    expect(requests).toHaveLength(0);

    trax.configureTrax({ url: 'http://api:8080/graphql', socketUrl: 'wss://api/graphql', allowInsecureTransport: true });
    await expect(trax.sendDocument('doc', {}, [])).resolves.toEqual({});
  });

  it('refuses an answer a fetch followed a redirect to', async () => {
    answering(() => {
      const response = json({ data: { secret: 1 } });
      Object.defineProperty(response, 'redirected', { value: true });
      return response;
    });
    const trax = createTraxClient(factory);
    trax.configureTrax(secure);
    await expect(trax.sendDocument('doc', {}, ['secret'])).rejects.toThrow(/redirect/);
  });

  it('refuses an answer over the limit without reading past it, whatever its status', async () => {
    const trax = createTraxClient(factory);
    trax.configureTrax({ ...secure, maxResponseBytes: 64 });
    answering(() => json({ data: { x: 'x'.repeat(128) } }));
    await expect(trax.sendDocument('doc', {}, ['x'])).rejects.toThrow(/more than 64 bytes/);
    answering(() => new Response('x'.repeat(128), { status: 500 }));
    await expect(trax.sendDocument('doc', {}, [])).rejects.toBeInstanceOf(RangeError);
  });

  it("answers the host's refusal, a failed status and an answer with no data as TraxOperationError", async () => {
    const trax = createTraxClient(factory);
    trax.configureTrax(secure);

    answering(() => json({ errors: [{ message: 'no', extensions: { code: 'TRAX_AUTHORIZATION' } }] }, 403));
    await expect(trax.sendDocument('doc', {}, [])).rejects.toMatchObject({
      name: 'TraxOperationError',
      code: 'TRAX_AUTHORIZATION',
      message: 'no',
    });
    answering(() => new Response('<html>', { status: 502, statusText: 'Bad Gateway' }));
    await expect(trax.sendDocument('doc', {}, [])).rejects.toThrow('The host answered 502 Bad Gateway.');
    answering(() => json({ data: null }));
    await expect(trax.sendDocument('doc', {}, [])).rejects.toThrow('The host answered 200 with no GraphQL answer.');
  });

  it('fails a request past the timeout as a TraxOperationError', async () => {
    vi.stubGlobal('fetch', (_url: string, init: RequestInit) => new Promise((_, reject) => init.signal?.addEventListener('abort', () => reject(new Error('aborted')))));
    const trax = createTraxClient(factory);
    trax.configureTrax({ ...secure, requestTimeout: 10 });
    await expect(trax.sendDocument('doc', {}, [])).rejects.toMatchObject({
      name: 'TraxOperationError',
      message: 'The server did not answer within 10 ms.',
    });
  });
});

describe('the socket', () => {
  it('is checked before it is made, and made once per connection', () => {
    const trax = createTraxClient(factory);
    trax.configureTrax({ url: secure.url, socketUrl: 'ws://api:8080/graphql' });
    expect(() => trax.traxSocket()).toThrow(/not over TLS/);
    expect(sockets).toHaveLength(0);

    trax.configureTrax({ ...secure, connectionParams: () => ({ apiKey: 'A' }) });
    const first = trax.traxSocket();
    expect(trax.traxSocket()).toBe(first);
    expect(sockets[0].options).toMatchObject({ url: secure.socketUrl, lazy: true, retryAttempts: Infinity });
    // graphql-ws retries a 4403 by default; the stream must see the host turn the caller away.
    expect(sockets[0].options.shouldRetry({ code: 4403, reason: 'Forbidden' })).toBe(false);
    expect(sockets[0].options.jsonMessageReplacer('query', '')).toBeUndefined();

    trax.configureTrax(secure);
    expect(sockets[0].disposed).toBe(true);
    expect(trax.traxSocket()).not.toBe(first);
  });

  it('follows a document and ends it with CONNECTION_CHANGED when configureTrax closes its socket', () => {
    const trax = createTraxClient(factory);
    trax.configureTrax(secure);
    const values: unknown[] = [];
    const ends: unknown[] = [];
    trax.followDocument('push', { runId: 'r' }, 'runProgress', (v) => values.push(v), (e) => ends.push(e), 'following this run: follow it again');
    const [{ payload, sink }] = sockets[0].subscriptions;
    expect(payload).toEqual({ query: '', id: 'push', variables: { runId: 'r' } });

    sink.next({ data: { runProgress: { sequence: 1 } } });
    trax.configureTrax(secure);
    sink.complete();

    expect(values).toEqual([{ sequence: 1 }]);
    expect(ends).toHaveLength(1);
    expect(ends[0]).toBeInstanceOf(TraxOperationError);
    expect(ends[0]).toMatchObject({ code: 'CONNECTION_CHANGED', message: 'configureTrax was called while following this run: follow it again.' });
  });

  it('ends a followed document at a refusal or an empty frame, and says nothing after', () => {
    const trax = createTraxClient(factory);
    trax.configureTrax(secure);
    const ends: unknown[] = [];
    trax.followDocument('push', {}, 'f', () => {}, (e) => ends.push(e), 'x');
    const subscription = sockets[0].subscriptions[0];
    subscription.sink.next({ errors: [{ message: 'no', extensions: { code: 'FORBIDDEN' } }] });
    subscription.sink.complete();
    expect(subscription.closed).toBe(true);
    expect(ends).toEqual([expect.objectContaining({ code: 'FORBIDDEN' })]);

    trax.followDocument('push', {}, 'f', () => {}, (e) => ends.push(e), 'x');
    sockets[0].subscriptions[1].sink.next({});
    expect(ends[1]).toMatchObject({ message: 'The host sent a frame with neither data nor an error.' });
  });
});

describe('machineServer', () => {
  const documents: MachineDocuments = {
    machine: 'checkout',
    irHash: checkout.schemaHash,
    documents: [
      { operation: 'changed', id: `trax_machine_checkout_changed_${checkout.schemaHash}0123456789abcdef`, variables: ['id'] },
      { operation: 'get', id: `trax_machine_checkout_get_${checkout.schemaHash}0123456789abcdef`, variables: ['id'] },
    ],
  };

  it('is the same server until configureTrax, and one made before refuses to send', async () => {
    answering(() => json({ data: {} }));
    const trax = createTraxClient(factory);
    const server = trax.machineServer(checkout, documents);
    trax.configureTrax(secure);
    const first = server();
    expect(server()).toBe(first);

    trax.configureTrax(secure);
    expect(server()).not.toBe(first);
    await expect(first.get('i-1')).rejects.toMatchObject({ name: 'TraxOperationError', code: 'CONNECTION_CHANGED' });
    expect(requests).toHaveLength(0);
  });

  it('sends only the variables a document declares', async () => {
    answering(() => json({ data: { machines: { checkout: { get: { id: 'i-1', state: 'Cart', context: {}, revision: 1 } } } } }));
    const trax = createTraxClient(factory);
    trax.configureTrax(secure);
    await trax.machineServer(checkout, documents)().get('i-1');
    const sent = JSON.parse(requests[0].init.body as string) as { id: string; variables: Record<string, unknown> };
    expect(sent.id).toBe(documents.documents[1].id);
    expect(Object.keys(sent.variables)).toEqual(['id']);
    expect(sent).not.toHaveProperty('query');
  });

  it('refuses documents of another machine', () => {
    const trax = createTraxClient(factory);
    expect(() => trax.machineServer(checkout, { ...documents, machine: 'turnstile' })).toThrow(/not of the machine 'checkout'/);
  });

  it('refuses a cleartext url to another host unless the connection allows it', () => {
    const trax = createTraxClient(factory);
    const server = trax.machineServer(checkout, documents);
    trax.configureTrax({ url: 'http://api:8080/graphql', socketUrl: 'wss://api/graphql' });
    expect(() => server()).toThrow(/not over TLS/);
    trax.configureTrax({ url: 'http://api:8080/graphql', socketUrl: 'wss://api/graphql', allowInsecureTransport: true });
    expect(() => server()).not.toThrow();
  });
});

describe('createRunProgress', () => {
  it('reads a run by the query id and follows it by the subscription id', async () => {
    answering(() => json({ data: { runProgress: { runId: 'r', steps: [] } } }));
    const trax = createTraxClient(factory);
    trax.configureTrax(secure);
    const progress = createRunProgress(trax, 'query-id', 'stream-id');

    await expect(progress.readRunProgress('r')).resolves.toEqual({ runId: 'r', steps: [] });
    expect(JSON.parse(requests[0].init.body as string)).toEqual({ id: 'query-id', variables: { runId: 'r' } });
    progress.followRunProgress('r', () => {});
    expect(sockets[0].subscriptions[0].payload).toEqual({ query: '', id: 'stream-id', variables: { runId: 'r' } });
  });
});
