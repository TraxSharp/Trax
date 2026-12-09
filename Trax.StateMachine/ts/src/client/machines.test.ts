import { afterEach, describe, expect, it, vi } from 'vitest';

import { checkout } from '../machines/checkout/checkout';
import { createDraftSession, startDraft } from './draftSession';
import { createMachineExecutor, eventField, machineField } from './machines';
import { createSnapshotClient } from './transport';

const answer = (field: string, value: unknown) => ({ data: { machines: { checkout: { [field]: value } } } });

// A fetch that records each request body and answers with the next canned body.
const recording = (...bodies: unknown[]) => {
  const sent: Record<string, unknown>[] = [];
  const fetch = (async (_url: string, init: { body: string }) => {
    sent.push(JSON.parse(init.body) as Record<string, unknown>);
    return new Response(JSON.stringify(bodies.shift()), { status: 200, statusText: 'OK' });
  }) as unknown as typeof globalThis.fetch;
  return { sent, fetch };
};

const document = (operation: string, text: string, irHash = checkout.schemaHash) => ({
  id: `trax_machine_checkout_${operation}_${irHash}0123456789abcdef`,
  machine: 'checkout',
  operation,
  irHash,
  document: text,
});

const documents = [
  document('start', 'mutation CheckoutStart($requestId: String!) { machines { checkout { start(requestId: $requestId) { id } } } }'),
  document(
    'addItem',
    'mutation CheckoutAddItem($id: UUID!, $input: CheckoutAddItemInput!, $requestId: String!, $clientResult: String) { x }',
  ),
  document('next', 'mutation CheckoutNext($id: UUID!, $requestId: String!, $clientResult: String) { x }'),
  document('pay', 'mutation CheckoutPay($id: UUID!, $requestId: String!) { x }'),
  document('get', 'query CheckoutGet($id: UUID!) { machines { checkout { get(id: $id) { id } } } }'),
  document('discard', 'mutation CheckoutDiscard($id: UUID!, $requestId: String!) { x }'),
];

const persisted = (fetch: typeof globalThis.fetch, given = documents) =>
  createMachineExecutor('/graphql', { fetch, machines: [{ machine: checkout, documents: given, effectEvent: 'Pay' }] });

describe('names', () => {
  it('names a machine field and an event field as the server does', () => {
    expect(machineField('topic-map')).toBe('topicMap');
    expect(machineField('map-2d')).toBe('map2d');
    expect(eventField('CancelBuild')).toBe('cancelBuild');
    expect(eventField('ID')).toBe('id');
    expect(eventField('URLPath')).toBe('urlPath');
  });
});

describe('createMachineExecutor', () => {
  it('refuses a cleartext endpoint on a host that is not loopback, naming the host but not the query', () => {
    const { fetch } = recording();
    const build = (endpoint: string, allowInsecureTransport?: boolean) => () =>
      createMachineExecutor(endpoint, { fetch, allowInsecureTransport, machines: [{ machine: checkout, documents }] });

    expect(build('http://api.example.com/graphql?access_token=SECRET')).toThrow(/http:\/\/api\.example\.com is not over TLS/);
    expect(build('http://api.example.com/graphql?access_token=SECRET')).not.toThrow(/SECRET/);
    expect(build('http://10.0.0.5/graphql')).toThrow(/not over TLS/);
    expect(build('ws://api.example.com/graphql')).toThrow(/not over TLS/);
  });

  it('accepts TLS, a loopback host, a relative endpoint, or cleartext the caller allowed', () => {
    const { fetch } = recording();
    const build = (endpoint: string, allowInsecureTransport?: boolean) => () =>
      createMachineExecutor(endpoint, { fetch, allowInsecureTransport, machines: [{ machine: checkout, documents }] });

    for (const endpoint of [
      'https://api.example.com/graphql',
      'http://localhost:5000/graphql',
      'http://127.0.0.1:5000/graphql',
      'http://127.8.9.10/graphql',
      'http://[::1]:5000/graphql',
      '/graphql',
    ])
      expect(build(endpoint)).not.toThrow();
    expect(build('http://api.example.com/graphql', true)).not.toThrow();
  });

  it('accepts only the plain spelling of a loopback host over cleartext', () => {
    const { fetch } = recording();
    const build = (endpoint: string) => () => createMachineExecutor(endpoint, { fetch, machines: [{ machine: checkout, documents }] });

    for (const endpoint of ['HTTPS://api.example.com/graphql', 'HTTP://LOCALHOST:5000/graphql', 'http://localhost', 'http://localhost?x=1', 'http://127.255.200.1/graphql', ' https://api.example.com'])
      expect(build(endpoint)).not.toThrow();
    for (const endpoint of [
      'HTTP://api.example.com/graphql',
      '\thttp://api.example.com/graphql',
      'http://localhost@api.example.com/graphql',
      'http://localhost\\@api.example.com/graphql',
      'http://localhost.api.example.com/graphql',
      'http://127.0.0.1.api.example.com/graphql',
      'http://127.1/graphql',
      'http://127.300.0.1/graphql',
      'http://127.0.0.256/graphql',
      'http://127.0.0.01/graphql',
      'http://localhost./graphql',
      'http://%6cocalhost/graphql',
      'http:localhost/graphql',
      'http://exa mple.com/graphql',
      'ftp://localhost/graphql',
    ])
      expect(build(endpoint), endpoint).toThrow(/not over TLS/);
  });

  it('names the host of a refused endpoint without its user or password', () => {
    const { fetch } = recording();

    expect(() =>
      createMachineExecutor('http://user:SECRET@api.example.com:8080/graphql', { fetch, machines: [{ machine: checkout, documents }] }),
    ).toThrow(/^The endpoint http:\/\/api\.example\.com:8080 is not over TLS/);
  });

  // React Native's URL builds, but every getter for a part of the address throws.
  describe('where URL cannot read an address', () => {
    afterEach(() => vi.unstubAllGlobals());

    it('still accepts TLS and refuses cleartext to another host', () => {
      class ReactNativeUrl {
        constructor(readonly href: string) {}
        get protocol(): string {
          throw new Error('URL.protocol is not implemented');
        }
        get hostname(): string {
          throw new Error('URL.hostname is not implemented');
        }
        get host(): string {
          throw new Error('URL.host is not implemented');
        }
      }
      vi.stubGlobal('URL', ReactNativeUrl);
      const { fetch } = recording();
      const build = (endpoint: string) => () => createMachineExecutor(endpoint, { fetch, machines: [{ machine: checkout, documents }] });

      expect(build('https://api.example.com/graphql')).not.toThrow();
      expect(build('http://localhost:5000/graphql')).not.toThrow();
      expect(build('/graphql')).not.toThrow();
      expect(build('http://api.example.com/graphql')).toThrow(/http:\/\/api\.example\.com is not over TLS/);
    });
  });

  // A URL parser is the oracle: the check may refuse an address the parser reads as loopback, but never accepts one
  // the parser reads as cleartext to another host.
  it('never accepts an address a URL parser reads as cleartext to another host', () => {
    const { fetch } = recording();
    const hosts = ['localhost', 'LOCALHOST', '127.0.0.1', '127.1', '0x7f.1', '[::1]', '[0:0:0:0:0:0:0:1]', 'api.example.com', '%6cocalhost'];
    const between = ['', ':5000', ':5000@evil.example', '@evil.example', '\\@evil.example', '.evil.example', '%2f@evil.example', '#@evil.example', '?@evil.example', '/'];
    const fronts = ['http://', 'HTTP://', 'http:', 'http:\\\\', 'http:/\\', ' http://', '\u0001http://', 'h\tttp://', 'http://user@', 'http://localhost@', 'https://'];
    for (const front of fronts)
      for (const host of hosts)
        for (const rest of between) {
          const endpoint = `${front}${host}${rest}/graphql`;
          let accepted = true;
          try {
            createMachineExecutor(endpoint, { fetch, machines: [{ machine: checkout, documents }] });
          } catch {
            accepted = false;
          }
          if (!accepted || !URL.canParse(endpoint)) continue;
          const url = new URL(endpoint);
          const loopback = url.hostname === 'localhost' || url.hostname === '[::1]' || /^127\./.test(url.hostname);
          expect(url.protocol === 'https:' || loopback, endpoint).toBe(true);
        }
  });

  it('refuses a scheme-relative endpoint, which names another host, unless the caller allowed it', () => {
    const { fetch } = recording();
    const build = (endpoint: string, allowInsecureTransport?: boolean) => () =>
      createMachineExecutor(endpoint, { fetch, allowInsecureTransport, machines: [{ machine: checkout, documents }] });

    for (const endpoint of [
      '//api.example.com/graphql',
      '\\\\api.example.com\\graphql',
      '/\\api.example.com/graphql',
      '\\/api.example.com/graphql',
      ' //api.example.com/graphql',
      '/\t/api.example.com/graphql',
    ]) {
      expect(build(endpoint)).toThrow(/another host/);
      expect(build(endpoint, true)).not.toThrow();
    }
  });

  it('refuses a machine with no documents, naming the manifest', () => {
    const { fetch } = recording();

    expect(() =>
      createMachineExecutor('/graphql', { fetch, machines: [{ machine: checkout, documents: [] }] }),
    ).toThrow(/no persisted documents.*client manifest/);
  });

  it('starts by its document and rebuilds the snapshot without null fields', async () => {
    const { fetch } = recording(
      answer('start', {
        id: 'draft-1',
        revision: 1,
        state: 'Cart',
        context: { items: [], receipt: null, total: 0 },
        created: true,
        problem: null,
      }),
    );

    const started = await startDraft({ executor: persisted(fetch), machine: checkout, requestId: 'req-1' });

    expect(started).toEqual({
      ok: true,
      id: 'draft-1',
      created: true,
      revision: 1,
      snapshot: JSON.stringify({
        machine: 'checkout',
        version: checkout.version,
        state: 'Cart',
        context: { items: [], total: 0 },
      }),
    });
  });

  // A start replayed by its request id answers the instance the first one created, unchanged: the page resumes it.
  it('passes on a start that answers the instance an earlier start created', async () => {
    const cart = { id: 'draft-1', revision: 3, state: 'Cart', context: { items: [], total: 0 }, problem: null };
    const replayed = recording(answer('start', { ...cart, created: false }));

    const resumed = await startDraft({ executor: persisted(replayed.fetch), machine: checkout, requestId: 'req-1' });

    expect(resumed).toMatchObject({ ok: true, id: 'draft-1', created: false });
  });

  it('leaves created out when the answer does not say, rather than reading it as new', async () => {
    const cart = { id: 'draft-1', revision: 1, state: 'Cart', context: { items: [], total: 0 }, problem: null };
    const silent = recording(answer('start', cart));

    const started = await startDraft({ executor: persisted(silent.fetch), machine: checkout, requestId: 'req-1' });

    expect(started.ok).toBe(true);
    expect(started).not.toHaveProperty('created');
  });

  // The host answers under the machine's own field. One whose first field is another (a gateway that adds a field,
  // a host that orders them otherwise) is read by name, as the C# and Rust clients read it.
  it('reads the answer under the machine field, whatever field comes first', async () => {
    const cart = { id: 'draft-1', revision: 1, state: 'Cart', context: { items: [], total: 0 }, problem: null };
    const { fetch } = recording(
      { data: { machines: { other: { start: { ...cart, state: 'Paid' } }, checkout: { start: cart } } } },
      { data: { machines: { other: { start: cart } } } },
    );
    const executor = persisted(fetch);

    expect(await startDraft({ executor, machine: checkout, requestId: 'req-1' })).toMatchObject({
      ok: true,
      snapshot: JSON.stringify({ machine: 'checkout', version: checkout.version, state: 'Cart', context: { items: [], total: 0 } }),
    });
    expect(await startDraft({ executor, machine: checkout, requestId: 'req-2' })).toMatchObject({ ok: false });
  });

  it('sends the effect through its bound event, with no input', async () => {
    const { sent, fetch } = recording(
      answer('pay', { id: 'draft-1', revision: 3, state: 'Paid', context: { receipt: 'r-1' }, problem: null }),
    );

    await createSnapshotClient(persisted(fetch)).send('checkout', 'draft-1', 'pay-1');

    expect(sent[0]).toEqual({ id: documents[3].id, variables: { id: 'draft-1', requestId: 'pay-1' } });
  });

  it('reads with get, and answers a missing instance as not-found, which a session reads as no draft', async () => {
    const { sent, fetch } = recording({ data: { machines: { checkout: { get: null } } } });
    const session = createDraftSession({ executor: persisted(fetch), machine: checkout, id: 'draft-1' });

    expect(await session.load()).toEqual({ ok: true, snapshot: null });
    expect(sent[0]).toEqual({ id: documents[4].id, variables: { id: 'draft-1' } });
  });

  it('answers a refusal as the problem, and refuses a save without asking the server', async () => {
    const { sent, fetch } = recording(
      answer('next', {
        id: 'draft-1',
        revision: null,
        state: null,
        context: null,
        problem: { code: 'GUARD_FAILED', message: 'Add an item.' },
      }),
    );
    const client = createSnapshotClient(persisted(fetch));

    expect((await client.advance('checkout', 'draft-1', 'Next')).problem).toEqual({
      code: 'GUARD_FAILED',
      message: 'Add an item.',
    });
    expect((await client.save('checkout', 'draft-1', '{}')).problem?.code).toBe('SAVE_NOT_ALLOWED');
    expect(sent).toHaveLength(1);
  });

  it('discards by its document', async () => {
    const { sent, fetch } = recording(answer('discard', { id: 'draft-1', discarded: true, problem: null }));

    const discarded = await createSnapshotClient(persisted(fetch)).discard('checkout', 'draft-1', 'req-3');

    expect(discarded.discarded).toBe(true);
    expect(sent[0]).toEqual({ id: documents[5].id, variables: { id: 'draft-1', requestId: 'req-3' } });
  });

  it('refuses a trigger the machine does not declare as an event, and never sends it as another operation', async () => {
    const { sent, fetch } = recording();
    const client = createSnapshotClient(persisted(fetch));

    for (const trigger of ['Start', 'Get', 'Discard', 'Changed', 'Nope'])
      expect((await client.advance('checkout', 'draft-1', trigger)).problem?.code).toBe('NO_TRANSITION');
    expect(sent).toEqual([]);
  });

  it('refuses an operation name as an event even without the machine definition, and an effect named like one', async () => {
    const { sent, fetch } = recording();
    const bare = createSnapshotClient(
      createMachineExecutor('/graphql', {
        fetch,
        machines: [{ machine: { id: 'checkout', version: 1 }, documents, effectEvent: 'Discard' }],
      }),
    );

    for (const trigger of ['Start', 'Get', 'Discard', 'Changed'])
      expect((await bare.advance('checkout', 'draft-1', trigger)).problem?.code).toBe('NO_TRANSITION');
    expect((await bare.send('checkout', 'draft-1')).problem?.code).toBe('NO_TRANSITION');
    expect(sent).toEqual([]);
  });

  it('throws on a GraphQL error, which a session reports as a transport error', async () => {
    const { fetch } = recording({ errors: [{ message: 'The current user is not authorized.' }] });
    const session = createDraftSession({ executor: persisted(fetch), machine: checkout, id: 'draft-1' });

    expect((await session.advance('Next')).ok).toBe(false);
  });
});

describe('createMachineExecutor with persisted documents', () => {
  it('sends each operation by its id, with only the variables its document declares, and no document', async () => {
    const { sent, fetch } = recording(
      answer('start', { id: 'draft-1', revision: 1, state: 'Cart', context: { items: [] }, problem: null }),
      answer('addItem', { id: 'draft-1', revision: 2, state: 'Cart', context: { items: ['book'] }, problem: null }),
    );
    // A machine given by its id alone, whose events the executor takes from the documents.
    const client = createSnapshotClient(
      createMachineExecutor('/graphql', { fetch, machines: [{ machine: { id: 'checkout', version: 1 }, documents }] }),
    );

    await client.start('checkout', 'req-1');
    await client.advance('checkout', 'draft-1', 'AddItem', {
      input: '{"item":"book"}',
      requestId: 'req-2',
      clientResult: '{"state":"Cart"}',
    });

    expect(sent[0]).toEqual({ id: documents[0].id, variables: { requestId: 'req-1' } });
    expect(sent[1]).toEqual({
      id: documents[1].id,
      variables: { id: 'draft-1', input: { item: 'book' }, requestId: 'req-2', clientResult: '{"state":"Cart"}' },
    });
    expect(sent.every((body) => !('query' in body))).toBe(true);
  });

  it('answers client-outdated and server-outdated as problems, which a session reports with their codes', async () => {
    const { fetch } = recording(
      { errors: [{ message: 'Reload.', extensions: { code: 'CLIENT_OUTDATED' } }] },
      { errors: [{ message: 'Retry.', extensions: { code: 'SERVER_OUTDATED' } }] },
    );
    const session = createDraftSession({ executor: persisted(fetch), machine: checkout, id: 'draft-1' });

    expect(await session.load()).toEqual({ ok: false, code: 'CLIENT_OUTDATED', message: 'Reload.' });
    expect(await session.load()).toEqual({ ok: false, code: 'SERVER_OUTDATED', message: 'Retry.' });
  });

  it('throws on a status that is not 2xx, whatever answer its body carries', async () => {
    const body = answer('get', { id: 'draft-1', revision: 2, state: 'Cart', context: { items: [] }, problem: null });
    const fetch = (async () =>
      new Response(JSON.stringify(body), { status: 500, statusText: 'Internal Server Error' })) as typeof globalThis.fetch;
    const session = createDraftSession({ executor: persisted(fetch), machine: checkout, id: 'draft-1' });

    const loaded = await session.load();

    expect(loaded.ok).toBe(false);
  });

  it('answers client-outdated on any status, as the host may choose one', async () => {
    const fetch = (async () =>
      new Response(JSON.stringify({ errors: [{ message: 'Reload.', extensions: { code: 'CLIENT_OUTDATED' } }] }), {
        status: 409,
        statusText: 'Conflict',
      })) as typeof globalThis.fetch;
    const session = createDraftSession({ executor: persisted(fetch), machine: checkout, id: 'draft-1' });

    expect(await session.load()).toEqual({ ok: false, code: 'CLIENT_OUTDATED', message: 'Reload.' });
  });

  it('answers an operation it has no document for as client-outdated, without asking the server', async () => {
    const { sent, fetch } = recording();

    const discarded = await createSnapshotClient(persisted(fetch, documents.slice(0, 2))).discard(
      'checkout',
      'draft-1',
      'req-3',
    );

    expect(discarded.problem?.code).toBe('CLIENT_OUTDATED');
    expect(sent).toHaveLength(0);
  });

  it('refuses documents of another machine, or of another IR than the twin', () => {
    const { fetch } = recording();
    expect(() => persisted(fetch, [{ ...documents[0], machine: 'other' }])).toThrow(/machine 'other'/);
    expect(() => persisted(fetch, [document('start', 'x', 'f'.repeat(64))])).toThrow(/another version/);
  });
});

describe('createMachineExecutor and a host that does not answer', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  const load = (fetch: typeof globalThis.fetch, requestTimeout?: number) =>
    createDraftSession({
      executor: createMachineExecutor('/graphql', { fetch, requestTimeout, machines: [{ machine: checkout, documents }] }),
      machine: checkout,
      id: 'draft-1',
    }).load();

  it('fails a request whose answer never comes after 30 seconds, and aborts it', async () => {
    vi.useFakeTimers();
    let signal: AbortSignal | undefined;
    const fetch = ((_url: string, init: RequestInit) => {
      signal = init.signal ?? undefined;
      return new Promise<Response>(() => {});
    }) as unknown as typeof globalThis.fetch;

    const loaded = load(fetch);
    await vi.advanceTimersByTimeAsync(29_999);
    expect(signal?.aborted).toBe(false);
    await vi.advanceTimersByTimeAsync(1);

    expect(await loaded).toMatchObject({ ok: false, code: 'TRANSPORT_ERROR' });
    expect(signal?.aborted).toBe(true);
  });

  it('refuses a request timeout that is not from 1 ms to 2^31 - 1 ms when it is built', () => {
    const fetch = (async () => new Response('{}')) as unknown as typeof globalThis.fetch;
    const executor = (requestTimeout: number) =>
      createMachineExecutor('/graphql', { fetch, requestTimeout, machines: [{ machine: checkout, documents }] });
    for (const requestTimeout of [Number.NaN, 0, -1, -Infinity, 2 ** 31])
      expect(() => executor(requestTimeout), String(requestTimeout)).toThrow(RangeError);
    for (const requestTimeout of [1, 2 ** 31 - 1, Infinity])
      expect(() => executor(requestTimeout), String(requestTimeout)).not.toThrow();
  });

  // Every comparison with NaN is false, so a NaN limit would read an answer of any size.
  it('refuses a response size that is not a positive whole number of bytes when it is built', () => {
    const fetch = (async () => new Response('{}')) as unknown as typeof globalThis.fetch;
    for (const maxResponseSize of [Number.NaN, 0, -1, 1.5, Infinity, 2 ** 53, '1024' as unknown as number])
      expect(
        () => createMachineExecutor('/graphql', { fetch, maxResponseSize, machines: [{ machine: checkout, documents }] }),
        String(maxResponseSize),
      ).toThrow(RangeError);
  });

  it('waits as long as the host takes on an infinite request timeout', async () => {
    vi.useFakeTimers();
    let signal: AbortSignal | undefined;
    const fetch = ((_url: string, init: RequestInit) => {
      signal = init.signal ?? undefined;
      return new Promise<Response>(() => {});
    }) as unknown as typeof globalThis.fetch;

    void load(fetch, Infinity);
    await vi.advanceTimersByTimeAsync(1);

    expect(signal?.aborted).toBe(false);
    expect(vi.getTimerCount()).toBe(0);
  });

  it('fails a request whose body never ends within the timeout given', async () => {
    vi.useFakeTimers();
    const fetch = (async () =>
      new Response(new ReadableStream<Uint8Array>({ pull: () => new Promise(() => {}) }), {
        status: 200,
      })) as unknown as typeof globalThis.fetch;

    const loaded = load(fetch, 1000);
    await vi.advanceTimersByTimeAsync(1000);

    expect(await loaded).toMatchObject({ ok: false, code: 'TRANSPORT_ERROR' });
  });
});
