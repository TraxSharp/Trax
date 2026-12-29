import fs from 'node:fs';
import { createClient } from 'graphql-ws';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { conformanceFile } from '../fixtures';
import { ClientProblemCode } from '../results';

import { turnstile, type TurnstileSpec } from '../machines/turnstile/turnstile';
import { ServerMachineController, type StreamMessage } from '../server/serverController';
import { flushMicrotasks, sequentialRequestIds } from '../server/testing/FakeMachineServer';
import {
  createMachineServer,
  persistedMessageReplacer,
  retryClosedSocket,
  type PersistedSubscriptionSocket,
  type SubscriptionSink,
} from './machineServer';
import type { MachineDocument } from './machines';
import { DEFAULT_MAX_RESPONSE_SIZE, DEFAULT_REQUEST_TIMEOUT } from './transport';

// createMachineServer over a fake fetch and a fake graphql-ws socket: each operation goes by its persisted id with
// its values as variables, and the change stream is subscribed by id with an empty document.

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

const hash = turnstile.schemaHash;

const doc = (operation: string, variables: string): MachineDocument => ({
  id: `trax_machine_turnstile_${operation}_${hash}`,
  machine: 'turnstile',
  operation,
  irHash: hash,
  document: `op(${variables})`,
});

const DOCUMENTS: MachineDocument[] = [
  doc('start', '$requestId: String!'),
  doc('discard', '$id: UUID!, $requestId: String!'),
  doc('coin', '$id: UUID!, $input: CoinInput!, $requestId: String!, $clientResult: String'),
  doc('push', '$id: UUID!, $requestId: String!, $clientResult: String'),
  doc('get', '$id: UUID!'),
  doc('changed', '$id: UUID!'),
];

interface Sent {
  id: string;
  variables: Record<string, unknown>;
}

// A fetch that records each request and answers with the next canned body.
const http = (...bodies: unknown[]) => {
  const sent: Sent[] = [];
  const fetch = (async (_url: string, init: { body: string }) => {
    sent.push(JSON.parse(init.body) as Sent);
    return new Response(JSON.stringify(bodies.shift()), { status: 200, statusText: 'OK' });
  }) as unknown as typeof globalThis.fetch;
  return { sent, fetch };
};

const answer = (field: string, value: unknown) => ({ data: { machines: { turnstile: { [field]: value } } } });

class FakeSocket implements PersistedSubscriptionSocket {
  readonly subscriptions: { payload: { query: string; id: string; variables: Record<string, unknown> }; sink: SubscriptionSink; closed: boolean }[] =
    [];

  subscribe(payload: { query: string; id: string; variables: Record<string, unknown> }, sink: SubscriptionSink) {
    const subscription = { payload, sink, closed: false };
    this.subscriptions.push(subscription);
    return () => {
      subscription.closed = true;
    };
  }

  get last() {
    return this.subscriptions[this.subscriptions.length - 1];
  }

  push(change: Record<string, unknown>) {
    this.last.sink.next({ data: { turnstileChanged: { reload: false, gone: false, problem: null, ...change } } });
  }
}

const serverOver = (
  fetch: typeof globalThis.fetch,
  socket = new FakeSocket(),
  resubscribeDelays?: number[],
  terminalStreamErrors?: string[],
) => ({
  socket,
  server: createMachineServer('/graphql', {
    fetch,
    machine: turnstile,
    documents: DOCUMENTS,
    socket,
    resubscribeDelays,
    terminalStreamErrors,
  }),
});

// An error the way a generated client's stale server errors a stream: a TraxOperationError with a code.
const refusal = (code: string, message: string) => Object.assign(new Error(message), { name: 'TraxOperationError', code });

describe('createMachineServer operations', () => {
  it('starts by the start document, and answers the snapshot beside its revision and due time', async () => {
    const { sent, fetch } = http(
      answer('start', { id: 'i-1', revision: 1, state: 'Locked', context: { paidWith: null }, dueAt: null, dueAtKnown: true, problem: null }),
    );
    const { server } = serverOver(fetch);

    const started = await server.start(undefined, 'rq-start');

    expect(sent).toEqual([{ id: `trax_machine_turnstile_start_${hash}`, variables: { requestId: 'rq-start' } }]);
    expect(started).toEqual({
      kind: 'started',
      id: 'i-1',
      snapshot: { revision: 1, state: 'Locked', context: {}, dueAt: null },
    });
  });

  it('sends an event by its own document, with its input, requestId and client result as variables', async () => {
    const { sent, fetch } = http(
      answer('coin', {
        id: 'i-1',
        revision: 2,
        state: 'Unlocked',
        context: { paidWith: 'quarter' },
        dueAt: '2026-10-12T10:00:00Z',
        dueAtKnown: true,
        problem: null,
      }),
    );
    const { server } = serverOver(fetch);

    const answered = await server.event({
      id: 'i-1',
      trigger: 'Coin',
      input: { coin: 'quarter' },
      requestId: 'rq-1',
      clientResult: '{"state":"Unlocked"}',
    });

    expect(sent).toEqual([
      {
        id: `trax_machine_turnstile_coin_${hash}`,
        variables: { id: 'i-1', input: { coin: 'quarter' }, requestId: 'rq-1', clientResult: '{"state":"Unlocked"}' },
      },
    ]);
    expect(answered).toEqual({
      kind: 'ok',
      snapshot: { revision: 2, state: 'Unlocked', context: { paidWith: 'quarter' }, dueAt: '2026-10-12T10:00:00Z' },
    });
  });

  it('leaves the due time out of a replay that cannot know it, and keeps a null the server sent', async () => {
    const replay = { id: 'i-1', revision: 2, state: 'Unlocked', context: { paidWith: 'quarter' }, problem: null };
    const { fetch } = http(
      answer('coin', { ...replay, dueAt: null, dueAtKnown: false }),
      answer('coin', { ...replay, dueAt: null, dueAtKnown: true }),
    );
    const { server } = serverOver(fetch);
    const request = { id: 'i-1', trigger: 'Coin', input: { coin: 'quarter' }, requestId: 'rq-1' };

    const unknown = await server.event(request);
    const cleared = await server.event(request);

    // Unknown is absent, so the controller keeps what it holds; null is the server saying there is no timer.
    expect(unknown).toEqual({ kind: 'ok', snapshot: { revision: 2, state: 'Unlocked', context: { paidWith: 'quarter' } } });
    expect((unknown as { snapshot: object }).snapshot).not.toHaveProperty('dueAt');
    expect(cleared).toEqual({
      kind: 'ok',
      snapshot: { revision: 2, state: 'Unlocked', context: { paidWith: 'quarter' }, dueAt: null },
    });
  });

  it('answers a refusal as a problem, never a rejection', async () => {
    const { fetch } = http(answer('push', { id: 'i-1', problem: { code: 'FORBIDDEN', message: 'Operator only.' } }));
    const { server } = serverOver(fetch);

    expect(await server.event({ id: 'i-1', trigger: 'Push', requestId: 'rq-1' })).toEqual({
      kind: 'problem',
      code: 'FORBIDDEN',
      message: 'Operator only.',
    });
  });

  it('answers a document of another version as a problem, and rejects any other GraphQL error', async () => {
    const { fetch } = http(
      { errors: [{ message: 'Reload.', extensions: { code: 'CLIENT_OUTDATED' } }] },
      { errors: [{ message: 'Not authorized.' }] },
    );
    const { server } = serverOver(fetch);

    expect(await server.get('i-1')).toEqual({ kind: 'problem', code: 'CLIENT_OUTDATED', message: 'Reload.' });
    await expect(server.get('i-1')).rejects.toThrow('Not authorized.');
  });

  it('answers a get of an instance the server does not hold as not-found', async () => {
    const { sent, fetch } = http(answer('get', null));
    const { server } = serverOver(fetch);

    expect(await server.get('i-9')).toMatchObject({ kind: 'problem', code: 'NOT_FOUND' });
    expect(sent).toEqual([{ id: `trax_machine_turnstile_get_${hash}`, variables: { id: 'i-9' } }]);
  });

  it('discards by the discard document', async () => {
    const { sent, fetch } = http(answer('discard', { id: 'i-1', discarded: true, problem: null }));
    const { server } = serverOver(fetch);

    expect(await server.discard('i-1', 'rq-d')).toEqual({ kind: 'discarded' });
    expect(sent).toEqual([{ id: `trax_machine_turnstile_discard_${hash}`, variables: { id: 'i-1', requestId: 'rq-d' } }]);
  });

  it('reports a discard answered null, or answered not discarded with no problem, as a failure', async () => {
    const { fetch } = http(answer('discard', null), answer('discard', { id: 'i-1', discarded: false, problem: null }));
    const { server } = serverOver(fetch);

    expect(await server.discard('i-1', 'rq-d')).toMatchObject({ kind: 'problem', code: 'TRANSPORT_ERROR' });
    expect(await server.discard('i-1', 'rq-d')).toMatchObject({ kind: 'problem', code: 'TRANSPORT_ERROR' });
  });

  it('answers a discard the transport failed as a TRANSPORT_ERROR, never by throwing', async () => {
    const unavailable = (async () =>
      new Response('{}', { status: 503, statusText: 'Service Unavailable' })) as unknown as typeof globalThis.fetch;
    const unreachable = (async () => {
      throw new TypeError('fetch failed');
    }) as unknown as typeof globalThis.fetch;

    for (const fetch of [unavailable, unreachable])
      expect(await serverOver(fetch).server.discard('i-1', 'rq-d')).toMatchObject({
        kind: 'problem',
        code: 'TRANSPORT_ERROR',
      });
  });

  it('answers a discard rejected with a terminal code with that code, not TRANSPORT_ERROR', async () => {
    // A server made before configureTrax: its headers refuse every request with CONNECTION_CHANGED.
    const { sent, fetch } = http();
    const server = createMachineServer('/graphql', {
      fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket: new FakeSocket(),
      terminalStreamErrors: ['CONNECTION_CHANGED'],
      headers: () => {
        throw refusal('CONNECTION_CHANGED', 'configureTrax was called since this server was made.');
      },
    });

    expect(await server.discard('i-1', 'rq-d')).toEqual({
      kind: 'problem',
      code: 'CONNECTION_CHANGED',
      message: 'configureTrax was called since this server was made.',
    });
    expect(sent).toHaveLength(0);
  });

  it('refuses at creation a document set without the push document', () => {
    expect(() =>
      createMachineServer('/graphql', {
        fetch: http().fetch,
        machine: turnstile,
        documents: DOCUMENTS.filter((d) => d.operation !== 'changed'),
        socket: new FakeSocket(),
      }),
    ).toThrow(/changed/);
  });

  it('refuses a cleartext endpoint on another host unless the caller allows it', () => {
    const build = (allowInsecureTransport?: boolean) => () =>
      createMachineServer('http://api.example.com/graphql', {
        fetch: http().fetch,
        machine: turnstile,
        documents: DOCUMENTS,
        socket: new FakeSocket(),
        allowInsecureTransport,
      });

    expect(build()).toThrow(/not over TLS/);
    expect(build(true)).not.toThrow();
  });
});

describe('createMachineServer change stream', () => {
  // Each resubscribe delay is drawn between half the step and the whole of it; a draw of 0 is the whole step, so the
  // tests below that count milliseconds see the steps as given.
  beforeEach(() => {
    vi.spyOn(Math, 'random').mockReturnValue(0);
  });

  const follow = (resubscribeDelays?: number[], terminalStreamErrors?: string[]) => {
    const { server, socket } = serverOver(http().fetch, new FakeSocket(), resubscribeDelays, terminalStreamErrors);
    const messages: StreamMessage[] = [];
    const close = server.subscribe('i-1', (m) => messages.push(m));
    return { socket, messages, close };
  };

  it('subscribes by the push document id with an empty document', () => {
    const { socket } = follow();

    expect(socket.subscriptions).toHaveLength(1);
    expect(socket.last.payload).toEqual({
      query: '',
      id: `trax_machine_turnstile_changed_${hash}`,
      variables: { id: 'i-1' },
    });
  });

  it('delivers each pushed snapshot with its incarnation and revision', () => {
    const { socket, messages } = follow();

    socket.push({ rowId: 7, revision: 3, state: 'Unlocked', context: { paidWith: 'quarter' }, dueAt: null, dueAtKnown: true });
    socket.push({ rowId: 7, revision: 4, state: 'Locked', context: { paidWith: null } });

    expect(messages).toEqual([
      {
        type: 'snapshot',
        snapshot: { rowId: '7', revision: 3, state: 'Unlocked', context: { paidWith: 'quarter' }, dueAt: null },
      },
      // An event that does not carry the due time leaves it absent, never null, which would say "no timer".
      { type: 'snapshot', snapshot: { rowId: '7', revision: 4, state: 'Locked', context: {}, dueAt: undefined } },
    ]);
    expect((messages[1] as { snapshot: object }).snapshot).toHaveProperty('dueAt', undefined);
  });

  it('ends with gone on gone and on not-found, with client-outdated on client-outdated, and reloads on reload', () => {
    const gone = follow();
    gone.socket.push({ gone: true });
    expect(gone.messages).toEqual([{ type: 'gone', reason: 'completed' }]);

    const missing = follow();
    missing.socket.push({ problem: { code: 'NOT_FOUND', message: 'No instance.' } });
    expect(missing.messages).toEqual([{ type: 'gone', notFound: true, reason: 'completed' }]);

    const outdated = follow();
    outdated.socket.push({ problem: { code: 'CLIENT_OUTDATED', message: 'Reload.' } });
    expect(outdated.messages).toEqual([{ type: 'client-outdated', reason: 'refused' }]);

    const reload = follow();
    reload.socket.push({ reload: true });
    expect(reload.messages).toEqual([{ type: 'reconnected' }]);
  });

  it('subscribes again after a stream that ended without saying why, and never after one that ended', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100, 200]);

    socket.last.sink.complete();
    expect(socket.subscriptions).toHaveLength(1);
    vi.advanceTimersByTime(100);
    expect(socket.subscriptions).toHaveLength(2);

    socket.last.sink.error(new Error('socket closed'));
    vi.advanceTimersByTime(200);
    expect(socket.subscriptions).toHaveLength(3);

    // The first event of the new stream is the instance as it is then; nothing is read again.
    socket.push({ rowId: 7, revision: 5, state: 'Locked', context: {} });
    expect(messages).toEqual([
      { type: 'snapshot', snapshot: { rowId: '7', revision: 5, state: 'Locked', context: {} } },
    ]);

    socket.push({ gone: true });
    socket.last.sink.complete();
    vi.advanceTimersByTime(10_000);
    expect(socket.subscriptions).toHaveLength(3);
  });

  it('backs off further while each new stream ends after its first push, and starts over once one delivers a second', () => {
    vi.useFakeTimers();
    const { socket } = follow([100, 200, 400]);
    const snapshot = (revision: number) => socket.push({ rowId: 7, revision, state: 'Locked', context: {} });

    socket.last.sink.complete();
    vi.advanceTimersByTime(100);
    expect(socket.subscriptions).toHaveLength(2);

    // Every new stream's first push is the instance as it is: it says nothing about whether the stream holds.
    snapshot(1);
    socket.last.sink.complete();
    vi.advanceTimersByTime(199);
    expect(socket.subscriptions).toHaveLength(2);
    vi.advanceTimersByTime(1);
    expect(socket.subscriptions).toHaveLength(3);

    snapshot(1);
    snapshot(2);
    socket.last.sink.complete();
    vi.advanceTimersByTime(100);
    expect(socket.subscriptions).toHaveLength(4);
  });

  it('waits a random share of each step, between half of it and all of it, so clients do not resubscribe together', () => {
    vi.useFakeTimers();
    const draws = [0.5, 0.75, 0.25];
    vi.spyOn(Math, 'random').mockImplementation(() => draws.shift() ?? 0);
    const { socket } = follow([1000, 2000, 4000]);

    const waits: number[] = [];
    for (let i = 0; i < 3; i++) {
      const before = socket.subscriptions.length;
      socket.last.sink.complete();
      let waited = 0;
      while (socket.subscriptions.length === before) {
        vi.advanceTimersByTime(1);
        waited++;
      }
      waits.push(waited);
    }

    // 1000 at 0.5 is 750, 2000 at 0.75 is 1250, 4000 at 0.25 is 3500.
    expect(waits).toEqual([750, 1250, 3500]);
  });

  it('closes the socket subscription and any pending resubscription when closed', () => {
    vi.useFakeTimers();
    const { socket, close } = follow([100]);

    socket.last.sink.complete();
    close();
    vi.advanceTimersByTime(1_000);

    expect(socket.subscriptions).toHaveLength(1);
    expect(socket.last.closed).toBe(true);
  });

  it('subscribes again after a refusal to watch that is not about the instance', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100]);

    socket.push({ problem: { code: 'TOO_MANY_SUBSCRIPTIONS', message: 'Complete one.' } });
    vi.advanceTimersByTime(100);

    expect(messages).toEqual([]);
    expect(socket.subscriptions).toHaveLength(2);
  });

  it('a stream refused as CONNECTION_CHANGED is not subscribed again', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100], ['CONNECTION_CHANGED']);

    socket.last.sink.error(refusal('CONNECTION_CHANGED', 'configureTrax was called since this server was made.'));
    vi.advanceTimersByTime(10_000);

    expect(messages).toEqual([
      { type: 'ended', code: 'CONNECTION_CHANGED', message: 'configureTrax was called since this server was made.', reason: 'refused' },
    ]);
    expect(socket.subscriptions).toHaveLength(1);
  });

  it('a socket the host closed with 4401 or 4403 is not subscribed again, and ends the stream naming the code', () => {
    vi.useFakeTimers();
    const unauthorized = follow([100]);
    unauthorized.socket.last.sink.error({ code: 4401, reason: 'Unauthorized' });
    const forbidden = follow([100]);
    forbidden.socket.last.sink.error({ code: 4403, reason: '' });
    vi.advanceTimersByTime(10_000);

    expect(unauthorized.messages).toEqual([
      { type: 'ended', code: 'UNAUTHENTICATED', message: 'The host refused the socket: 4401 Unauthorized.', reason: 'refused' },
    ]);
    expect(unauthorized.socket.subscriptions).toHaveLength(1);
    expect(forbidden.messages).toEqual([
      { type: 'ended', code: 'FORBIDDEN', message: 'The host refused the socket: 4403.', reason: 'refused' },
    ]);
    expect(forbidden.socket.subscriptions).toHaveLength(1);
  });

  it('subscribes again after a socket closed with any other code', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100]);

    socket.last.sink.error({ code: 1011, reason: 'Going away' });
    vi.advanceTimersByTime(100);
    socket.last.sink.error({ code: 4500, reason: 'Internal error' });
    vi.advanceTimersByTime(100);

    expect(messages).toEqual([]);
    expect(socket.subscriptions).toHaveLength(3);
  });

  it.each([
    ['TRAX_AUTHORIZATION', 'FORBIDDEN'],
    ['AUTH_NOT_AUTHORIZED', 'FORBIDDEN'],
    ['AUTH_NOT_AUTHENTICATED', 'UNAUTHENTICATED'],
  ])('a stream refused with a %s error is not subscribed again, and ends as %s', (refused, code) => {
    vi.useFakeTimers();
    const onNext = follow([100]);
    onNext.socket.last.sink.next({ data: null, errors: [{ message: 'Not authorized.', extensions: { code: refused } }] });
    const onError = follow([100]);
    onError.socket.last.sink.error([{ message: 'Not authorized.', extensions: { code: refused } }]);
    vi.advanceTimersByTime(10_000);

    for (const { socket, messages } of [onNext, onError]) {
      expect(messages).toEqual([{ type: 'ended', code, message: 'The host refused the stream: Not authorized.', reason: 'refused' }]);
      expect(socket.subscriptions).toHaveLength(1);
    }
  });

  it('a stream event whose error has a code marked terminal ends the stream with it', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100], ['CONNECTION_CHANGED']);

    socket.last.sink.next({ data: null, errors: [{ message: 'Changed.', extensions: { code: 'CONNECTION_CHANGED' } }] });
    vi.advanceTimersByTime(10_000);

    expect(messages).toEqual([{ type: 'ended', code: 'CONNECTION_CHANGED', message: 'Changed.', reason: 'refused' }]);
    expect(socket.subscriptions).toHaveLength(1);
  });

  it('an error message coded client-outdated ends the stream as client-outdated, as a stream event does', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100]);

    socket.last.sink.error([{ message: 'Reload the page.', extensions: { code: 'CLIENT_OUTDATED' } }]);
    vi.advanceTimersByTime(10_000);

    expect(messages).toEqual([{ type: 'client-outdated', reason: 'refused' }]);
    expect(socket.subscriptions).toHaveLength(1);
  });

  it('subscribes again after a stream event whose error has any other code', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100]);

    socket.last.sink.next({ data: null, errors: [{ message: 'Oops.', extensions: { code: 'INTERNAL' } }] });
    vi.advanceTimersByTime(100);

    expect(messages).toEqual([]);
    expect(socket.subscriptions).toHaveLength(2);
  });

  it.each(['constructor', 'toString', '__proto__', 'hasOwnProperty'])(
    'subscribes again after a stream error coded %s, which names no refusal',
    (code) => {
      vi.useFakeTimers();
      const { socket, messages } = follow([100]);

      socket.last.sink.next({ data: null, errors: [{ message: 'Odd.', extensions: { code } }] });
      vi.advanceTimersByTime(100);
      socket.last.sink.error([{ message: 'Odd.', extensions: { code } }]);
      vi.advanceTimersByTime(100);

      expect(messages).toEqual([]);
      expect(socket.subscriptions).toHaveLength(3);
    },
  );

  it('subscribes again after an error whose code was not marked terminal', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow([100], ['CONNECTION_CHANGED']);

    socket.last.sink.error(refusal('SOMETHING_ELSE', 'dropped'));
    vi.advanceTimersByTime(100);

    expect(messages).toEqual([]);
    expect(socket.subscriptions).toHaveLength(2);
  });
});

// How a followed stream ends, as the C# and Rust clients end theirs: `completed` when the host finished it, `refused`
// when it turned the caller away, `lost` when the socket kept dropping it past maxResubscribeAttempts, and `failed`
// for anything else that ends it for good.
describe('why a change stream ended', () => {
  const kit = JSON.parse(fs.readFileSync(conformanceFile('client', 'defaults.json'), 'utf8')) as {
    maxResubscribeAttempts: number;
  };

  beforeEach(() => {
    vi.spyOn(Math, 'random').mockReturnValue(0);
  });

  const follow = (options: { maxResubscribeAttempts?: number | null; terminalStreamErrors?: string[] } = {}) => {
    const socket = new FakeSocket();
    const server = createMachineServer('/graphql', {
      fetch: http().fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket,
      resubscribeDelays: [100],
      ...options,
    });
    const messages: StreamMessage[] = [];
    const close = server.subscribe('i-1', (m) => messages.push(m));
    return { socket, messages, close };
  };

  // The socket drops the stream before it delivers anything, and the wait before subscribing again passes.
  const drop = (socket: FakeSocket) => {
    socket.last.sink.error(new Error('socket closed'));
    vi.advanceTimersByTime(100);
  };

  it('ends a stream the socket keeps dropping as lost after the kit\'s most attempts, and subscribes no more', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow();

    for (let i = 0; i < kit.maxResubscribeAttempts; i++) drop(socket);
    expect(messages).toEqual([]);
    expect(socket.subscriptions).toHaveLength(kit.maxResubscribeAttempts + 1);

    drop(socket);
    vi.advanceTimersByTime(10_000);

    expect(messages).toEqual([
      {
        type: 'ended',
        code: 'STREAM_LOST',
        message: `The stream was lost: it could not be subscribed again after ${kit.maxResubscribeAttempts} tries.`,
        reason: 'lost',
      },
    ]);
    expect(socket.subscriptions).toHaveLength(kit.maxResubscribeAttempts + 1);
    expect(socket.last.closed).toBe(true);
  });

  it('counts the attempts again from zero once a stream delivers anything', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow({ maxResubscribeAttempts: 2 });

    drop(socket);
    drop(socket);
    socket.push({ rowId: 7, revision: 1, state: 'Locked', context: {} });
    drop(socket);
    drop(socket);
    expect(messages.map((m) => m.type)).toEqual(['snapshot']);

    drop(socket);
    expect(messages.map((m) => m.type)).toEqual(['snapshot', 'ended']);
    expect(socket.subscriptions).toHaveLength(5);
  });

  it('does not count the attempts again from zero for a stream that ends with errors before it delivers', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow({ maxResubscribeAttempts: 2 });

    // The host took each subscribe and answered it with errors only: nothing was delivered.
    for (let i = 0; i < 2; i++) {
      socket.last.sink.next({ errors: [{ message: 'The host is busy.', extensions: { code: 'UNAVAILABLE' } }] });
      vi.advanceTimersByTime(100);
    }
    expect(messages).toEqual([]);

    socket.last.sink.next({ errors: [{ message: 'The host is busy.' }] });

    expect(messages.map((m) => m.type === 'ended' && m.reason)).toEqual(['lost']);
    expect(socket.subscriptions).toHaveLength(3);
  });

  it('counts the attempts again from zero once a stream delivers gone or a reload', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow({ maxResubscribeAttempts: 1 });

    drop(socket);
    socket.push({ reload: true });
    drop(socket);
    expect(messages.map((m) => m.type)).toEqual(['reconnected']);

    drop(socket);
    expect(messages.map((m) => m.type)).toEqual(['reconnected', 'ended']);
  });

  it.each([null, Infinity])('subscribes again for as long as the stream is wanted with maxResubscribeAttempts %s', (most) => {
    vi.useFakeTimers();
    const { socket, messages } = follow({ maxResubscribeAttempts: most });

    for (let i = 0; i < 50; i++) drop(socket);

    expect(messages).toEqual([]);
    expect(socket.subscriptions).toHaveLength(51);
  });

  it('ends a stream at its first drop with maxResubscribeAttempts 0', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow({ maxResubscribeAttempts: 0 });

    drop(socket);

    expect(messages.map((m) => m.type === 'ended' && m.reason)).toEqual(['lost']);
    expect(socket.subscriptions).toHaveLength(1);
  });

  it.each([
    [4401, 'UNAUTHENTICATED'],
    [4403, 'FORBIDDEN'],
  ])('ends a socket the host closed with %s as refused, with no retry', (close, code) => {
    vi.useFakeTimers();
    const { socket, messages } = follow();

    socket.last.sink.error({ code: close, reason: '' });
    vi.advanceTimersByTime(10_000);

    expect(messages).toEqual([
      { type: 'ended', code, message: `The host refused the socket: ${close}.`, reason: 'refused' },
    ]);
    expect(socket.subscriptions).toHaveLength(1);
  });

  it('ends a stream the host refused with an authorization error, or a code marked terminal, as refused', () => {
    vi.useFakeTimers();
    const authorization = follow();
    authorization.socket.last.sink.error([{ message: 'No.', extensions: { code: 'TRAX_AUTHORIZATION' } }]);
    const terminal = follow({ terminalStreamErrors: ['CONNECTION_CHANGED'] });
    terminal.socket.last.sink.error(refusal('CONNECTION_CHANGED', 'Changed.'));

    expect(authorization.messages).toEqual([
      { type: 'ended', code: 'FORBIDDEN', message: 'The host refused the stream: No.', reason: 'refused' },
    ]);
    expect(terminal.messages).toEqual([
      { type: 'ended', code: 'CONNECTION_CHANGED', message: 'Changed.', reason: 'refused' },
    ]);
  });

  it('ends a stream the host finished with gone as completed, and one for an outdated client as refused', () => {
    const gone = follow();
    gone.socket.push({ gone: true });
    const missing = follow();
    missing.socket.push({ problem: { code: 'NOT_FOUND', message: 'No such instance.' } });
    const outdated = follow();
    outdated.socket.push({ problem: { code: 'CLIENT_OUTDATED', message: 'Reload.' } });

    expect(gone.messages).toEqual([{ type: 'gone', reason: 'completed' }]);
    expect(missing.messages).toEqual([{ type: 'gone', notFound: true, reason: 'completed' }]);
    expect(outdated.messages).toEqual([{ type: 'client-outdated', reason: 'refused' }]);
  });

  it('ends a stream whose socket throws when it is subscribed again as failed', () => {
    vi.useFakeTimers();
    const { socket, messages } = follow();
    socket.subscribe = () => {
      throw new Error('The socket was disposed.');
    };

    socket.last.sink.error(new Error('socket closed'));
    vi.advanceTimersByTime(100);

    expect(messages).toEqual([
      {
        type: 'ended',
        code: 'TRANSPORT_ERROR',
        message: 'The stream could not be subscribed again: the socket\'s subscribe threw: The socket was disposed.',
        reason: 'failed',
      },
    ]);
  });

  it('ends a stream whose socket throws when it is first subscribed as failed, without throwing', () => {
    const socket = new FakeSocket();
    socket.subscribe = () => {
      throw new Error('The socket was disposed.');
    };
    const server = createMachineServer('/graphql', {
      fetch: http().fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket,
      resubscribeDelays: [100],
    });
    const messages: StreamMessage[] = [];

    expect(() => server.subscribe('i-1', (m) => messages.push(m))).not.toThrow();
    expect(messages).toEqual([
      {
        type: 'ended',
        code: 'TRANSPORT_ERROR',
        message: "The stream could not be subscribed: the socket's subscribe threw: The socket was disposed.",
        reason: 'failed',
      },
    ]);
  });

  it('stops the controller on a lost stream with its own code, STREAM_LOST, and its message', async () => {
    vi.useFakeTimers();
    const socket = new FakeSocket();
    const { fetch } = http(answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, dueAt: null, problem: null }));
    const server = createMachineServer('/graphql', {
      fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket,
      resubscribeDelays: [100],
      maxResubscribeAttempts: 1,
    });
    const controller = new ServerMachineController<TurnstileSpec>({ machine: turnstile, server, id: 'i-1' });
    controller.start();
    await vi.advanceTimersByTimeAsync(0);

    drop(socket);
    drop(socket);
    await vi.advanceTimersByTimeAsync(0);

    expect(controller.get().status).toBe('stopped');
    expect(controller.get().error).toEqual({
      code: 'STREAM_LOST',
      message: 'The stream was lost: it could not be subscribed again after 1 tries.',
    });
    expect(controller.get().error?.code).toBe(ClientProblemCode.StreamLost);
    controller.dispose();
  });

  it.each([-1, 1.5, Number.NaN, '5' as unknown as number])('refuses a maxResubscribeAttempts of %s', (most) => {
    expect(() => follow({ maxResubscribeAttempts: most })).toThrow(/maxResubscribeAttempts/);
  });
});

describe('persistedMessageReplacer', () => {
  it('leaves an empty document out of a subscribe message and keeps everything else', () => {
    const message = { type: 'subscribe', payload: { query: '', id: 'doc-1', variables: { id: 'i-1' } } };

    expect(JSON.parse(JSON.stringify(message, persistedMessageReplacer))).toEqual({
      type: 'subscribe',
      payload: { id: 'doc-1', variables: { id: 'i-1' } },
    });
    expect(JSON.stringify({ query: 'q' }, persistedMessageReplacer)).toBe('{"query":"q"}');
  });
});

describe('retryClosedSocket', () => {
  const close = (code: number) => ({ code, reason: '', wasClean: true });

  it('retries a socket closed for any reason but the host turning the caller away', () => {
    for (const code of [1000, 1001, 1006, 1011, 4400, 4429, 4499, 4500])
      expect(retryClosedSocket(close(code))).toBe(true);
    expect(retryClosedSocket(close(4401))).toBe(false);
    expect(retryClosedSocket(close(4403))).toBe(false);
  });

  it('does not retry anything that is not a close event, as graphql-ws by default does not', () => {
    for (const error of [null, undefined, 4403, 'closed', new Error('boom'), { code: 1006 }, { code: '1006', reason: '' }])
      expect(retryClosedSocket(error)).toBe(false);
  });

  it('lets a graphql-ws client retrying forever end a 4403 close, so the stream stops FORBIDDEN', async () => {
    vi.useFakeTimers();
    // A socket the host refuses as soon as it is opened.
    let opened = 0;
    class RefusingSocket {
      static readonly CONNECTING = 0;
      static readonly OPEN = 1;
      static readonly CLOSING = 2;
      static readonly CLOSED = 3;
      readyState = RefusingSocket.CONNECTING;
      onclose: ((event: unknown) => void) | null = null;
      onerror: ((event: unknown) => void) | null = null;
      onopen: (() => void) | null = null;
      onmessage: ((event: unknown) => void) | null = null;
      constructor() {
        opened++;
        setTimeout(() => {
          this.readyState = RefusingSocket.CLOSED;
          this.onclose?.({ code: 4403, reason: 'Forbidden', wasClean: true });
        }, 0);
      }
      send() {}
      close() {}
    }
    const socket = createClient({
      url: 'wss://host/graphql',
      webSocketImpl: RefusingSocket,
      lazy: true,
      retryAttempts: Infinity,
      retryWait: async () => {},
      shouldRetry: retryClosedSocket,
      jsonMessageReplacer: persistedMessageReplacer,
    });
    const { server } = serverOver(http().fetch, socket as unknown as FakeSocket, [100]);
    const messages: StreamMessage[] = [];
    server.subscribe('i-1', (m) => messages.push(m));

    // Every timer the sockets and the stream set runs to the end: what the stream delivers after that is all it ever
    // will, so the count below proves there is no second message or socket, not only none within a window.
    await vi.runAllTimersAsync();

    expect(messages).toEqual([{ type: 'ended', code: 'FORBIDDEN', message: 'The host refused the socket: 4403 Forbidden.', reason: 'refused' }]);
    expect(opened).toBe(1);
    await socket.dispose();
  });
});

// A graphql-ws client built as the generated client builds it (retrying forever, retryClosedSocket), over sockets that
// each close with `code` as soon as they are made, without opening. graphql-ws retries a close it may retry by itself and
// never tells the sink, so only the client's events say the stream keeps failing.
describe('a stream over a graphql-ws client that retries by itself', () => {
  const closingAt = (code: number) => {
    const counter = { opened: 0 };
    class ClosingSocket {
      static readonly CONNECTING = 0;
      static readonly OPEN = 1;
      static readonly CLOSING = 2;
      static readonly CLOSED = 3;
      readyState = ClosingSocket.CONNECTING;
      onclose: ((event: unknown) => void) | null = null;
      onerror: ((event: unknown) => void) | null = null;
      onopen: (() => void) | null = null;
      onmessage: ((event: unknown) => void) | null = null;
      constructor() {
        counter.opened++;
        setTimeout(() => {
          this.readyState = ClosingSocket.CLOSED;
          this.onclose?.({ code, reason: 'Going away', wasClean: false });
        }, 0);
      }
      send() {}
      close() {}
    }
    const socket = createClient({
      url: 'wss://host/graphql',
      webSocketImpl: ClosingSocket,
      lazy: true,
      retryAttempts: Infinity,
      retryWait: async () => {},
      shouldRetry: retryClosedSocket,
      jsonMessageReplacer: persistedMessageReplacer,
    });
    return { socket, counter };
  };

  const followOver = (socket: PersistedSubscriptionSocket, maxResubscribeAttempts: number) => {
    const server = createMachineServer('/graphql', {
      fetch: http().fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket,
      resubscribeDelays: [0],
      maxResubscribeAttempts,
    });
    const messages: StreamMessage[] = [];
    const close = server.subscribe('i-1', (m) => messages.push(m));
    return { messages, close };
  };

  const LOST = (tries: number) => ({
    type: 'ended',
    code: 'STREAM_LOST',
    message: `The stream was lost: it could not be subscribed again after ${tries} tries.`,
    reason: 'lost',
  });

  it('ends as lost once the socket closed past the most attempts in a row, though graphql-ws never told the sink', async () => {
    vi.useFakeTimers();
    // 1006 is a close graphql-ws retries with retryClosedSocket: the sink hears nothing.
    const { socket, counter } = closingAt(1006);
    const { messages } = followOver(socket, 2);

    // Every timer the sockets and the stream set runs to the end: what the stream delivers after that is all it ever
    // will, so the count below proves there is no second message or socket, not only none within a window.
    await vi.runAllTimersAsync();

    expect(messages).toEqual([LOST(2)]);
    // The first socket, then one per attempt; none after the stream was lost.
    expect(counter.opened).toBe(3);
    await socket.dispose();
  });

  it('counts a close graphql-ws hands the sink once, not once as a close and again as an error', async () => {
    vi.useFakeTimers();
    // 4500 is a close graphql-ws does not retry: it hands the sink the close event, and the stream subscribes again.
    const { socket, counter } = closingAt(4500);
    const { messages } = followOver(socket, 2);

    // Every timer the sockets and the stream set runs to the end: what the stream delivers after that is all it ever
    // will, so the count below proves there is no second message or socket, not only none within a window.
    await vi.runAllTimersAsync();

    expect(messages).toEqual([LOST(2)]);
    expect(counter.opened).toBe(3);
    await socket.dispose();
  });

  it('does not count a close the host turned the caller away with: it ends the stream as refused', async () => {
    const { socket, counter } = closingAt(4403);
    const { messages } = followOver(socket, 0);

    await vi.waitFor(() => expect(messages).toHaveLength(1));

    expect(messages).toEqual([
      { type: 'ended', code: 'FORBIDDEN', message: 'The host refused the socket: 4403 Going away.', reason: 'refused' },
    ]);
    expect(counter.opened).toBe(1);
    await socket.dispose();
  });

  it('counts the closes again from zero once a stream delivers', async () => {
    const socket = new FakeSocket();
    const listeners = new Map<string, Set<(value: unknown) => void>>();
    const emit = (event: string) =>
      listeners.get(event)?.forEach((l) => l(event === 'closed' ? { code: 1006, reason: '' } : true));
    const withEvents = Object.assign(socket, {
      on: (event: 'closed' | 'connecting', listener: (value: unknown) => void) => {
        const set = listeners.get(event) ?? new Set();
        set.add(listener);
        listeners.set(event, set);
        return () => set.delete(listener);
      },
    });
    const { messages, close } = followOver(withEvents, 1);

    emit('closed');
    emit('connecting');
    socket.push({ rowId: 7, revision: 1, state: 'Locked', context: {} });
    emit('closed');
    emit('connecting');
    expect(messages.map((m) => m.type)).toEqual(['snapshot']);

    emit('closed');
    expect(messages.map((m) => m.type)).toEqual(['snapshot', 'ended']);
    expect(socket.last.closed).toBe(true);

    close();
    expect([...listeners.values()].every((set) => set.size === 0)).toBe(true);
  });

  it('does not count the 1000 close of a socket the stream let go of to subscribe again, but counts any other 1000', async () => {
    const socket = new FakeSocket();
    const listeners = new Map<string, Set<(value: unknown) => void>>();
    const emit = (event: 'closed' | 'connecting', code = 1000) =>
      listeners.get(event)?.forEach((l) => l(event === 'closed' ? { code, reason: '' } : true));
    const withEvents = Object.assign(socket, {
      on: (event: 'closed' | 'connecting', listener: (value: unknown) => void) => {
        const set = listeners.get(event) ?? new Set();
        set.add(listener);
        listeners.set(event, set);
        return () => set.delete(listener);
      },
    });
    const { messages, close } = followOver(withEvents, 1);

    // The host ends the stream: the stream lets go of its subscription, which is its one try, and subscribes again.
    socket.last.sink.complete();
    expect(socket.last.closed).toBe(true);
    await vi.waitFor(() => expect(socket.subscriptions).toHaveLength(2));

    // graphql-ws closes the socket nothing held with 1000 only now, after the new subscribe went out: the close is the
    // stream's own, and is not a second try.
    emit('closed');
    emit('connecting');
    expect(messages).toEqual([]);

    // A 1000 close the stream did not cause is a drop like any other: past the one try, the stream is lost.
    emit('closed');
    expect(messages).toEqual([LOST(1)]);
    expect(socket.last.closed).toBe(true);

    close();
  });
});

describe('ServerMachineController over createMachineServer', () => {
  it('starts, follows a push and confirms an event, all by persisted id', async () => {
    const { sent, fetch } = http(
      answer('start', { id: 'i-1', revision: 1, state: 'Locked', context: {}, dueAt: null, problem: null }),
      answer('coin', { id: 'i-1', revision: 3, state: 'Unlocked', context: { paidWith: 'dollar' }, problem: null }),
    );
    const { server, socket } = serverOver(fetch);
    const controller = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      newRequestId: sequentialRequestIds(),
    });

    await controller.start();
    expect(controller.get()).toMatchObject({ status: 'ready', id: 'i-1', revision: 1 });

    socket.push({ rowId: 7, revision: 2, state: 'Locked', context: {} });
    expect(controller.get()).toMatchObject({ rowId: '7', revision: 2 });

    const outcome = await controller.send('Coin', { coin: 'dollar' });
    await flushMicrotasks();

    expect(outcome.outcome).toBe('confirmed');
    expect(controller.get().snapshot).toEqual(turnstile.snapshotAt('Unlocked', { paidWith: 'dollar' }));
    expect(controller.get().revision).toBe(3);
    expect(sent.map((s) => s.id)).toEqual([
      `trax_machine_turnstile_start_${hash}`,
      `trax_machine_turnstile_coin_${hash}`,
    ]);
    expect(sent[1].variables.clientResult).toBe(
      turnstile.serialize(turnstile.snapshotAt('Unlocked', { paidWith: 'dollar' })),
    );
    controller.dispose();
    expect(socket.last.closed).toBe(true);
  });

  it('fails a send answered malformed as a transport error and keeps running, and reads again after a malformed push', async () => {
    const deep = Array.from({ length: 70 }).reduce<unknown>((inner) => ({ inner }), 'x');
    const { sent, fetch } = http(
      answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, problem: null }),
      answer('coin', { id: 'i-1', revision: 2, state: null, context: null, problem: null }),
      answer('coin', { id: 'i-1', revision: 2, state: 'Unlocked', context: { paidWith: 'dollar', deep }, problem: null }),
      answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, problem: null }),
    );
    const { server, socket } = serverOver(fetch);
    const controller = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      id: 'i-1',
      newRequestId: sequentialRequestIds(),
    });
    await controller.start();

    for (let i = 0; i < 2; i++)
      expect(await controller.send('Coin', { coin: 'dollar' })).toMatchObject({
        outcome: 'failed',
        problem: { code: 'TRANSPORT_ERROR' },
      });
    expect(controller.get()).toMatchObject({ status: 'ready', error: null, revision: 1 });

    expect(() => socket.push({ rowId: 7, revision: 3, state: 'Locked', context: { deep } })).not.toThrow();
    expect(controller.get()).toMatchObject({ status: 'ready', error: null, revision: 1 });
    await flushMicrotasks();
    expect(sent.map((s) => s.id)).toEqual([
      `trax_machine_turnstile_get_${hash}`,
      `trax_machine_turnstile_coin_${hash}`,
      `trax_machine_turnstile_coin_${hash}`,
      `trax_machine_turnstile_get_${hash}`,
    ]);
  });

  it('stops with the error of a stream refused as CONNECTION_CHANGED, and sends nothing more', async () => {
    vi.useFakeTimers();
    const { sent, fetch } = http(
      answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, dueAt: null, problem: null }),
    );
    const { server, socket } = serverOver(fetch, new FakeSocket(), [100], ['CONNECTION_CHANGED']);
    const controller = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      id: 'i-1',
      newRequestId: sequentialRequestIds(),
    });

    await controller.start();
    socket.last.sink.error(refusal('CONNECTION_CHANGED', 'configureTrax was called since this server was made.'));
    vi.advanceTimersByTime(10_000);

    expect(controller.get()).toMatchObject({
      status: 'stopped',
      error: { code: 'CONNECTION_CHANGED', message: 'configureTrax was called since this server was made.' },
    });
    expect(await controller.send('Coin', { coin: 'dollar' })).toMatchObject({ outcome: 'stopped' });
    expect(socket.subscriptions).toHaveLength(1);
    expect(sent).toHaveLength(1);
  });

  it('stops FORBIDDEN on a stream refused with TRAX_AUTHORIZATION, and subscribes once', async () => {
    vi.useFakeTimers();
    const { sent, fetch } = http(
      answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, dueAt: null, problem: null }),
    );
    const { server, socket } = serverOver(fetch, new FakeSocket(), [100]);
    const controller = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      id: 'i-1',
      newRequestId: sequentialRequestIds(),
    });

    await controller.start();
    socket.last.sink.next({ data: null, errors: [{ message: 'Not authorized.', extensions: { code: 'TRAX_AUTHORIZATION' } }] });
    vi.advanceTimersByTime(10_000);

    expect(controller.get()).toMatchObject({ status: 'stopped', error: { code: 'FORBIDDEN' } });
    expect(await controller.send('Coin', { coin: 'dollar' })).toMatchObject({ outcome: 'stopped' });
    expect(socket.subscriptions).toHaveLength(1);
    expect(sent).toHaveLength(1);
  });

  it('a request refused as CONNECTION_CHANGED stops the controller and retry sends nothing', async () => {
    // A server made before configureTrax: its headers refuse every request, as a generated client's stale server does.
    let stale = true;
    let tries = 0;
    const { sent, fetch } = http(
      answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, dueAt: null, problem: null }),
    );
    const server = createMachineServer('/graphql', {
      fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket: new FakeSocket(),
      terminalStreamErrors: ['CONNECTION_CHANGED'],
      headers: () => {
        tries++;
        if (stale) throw refusal('CONNECTION_CHANGED', 'configureTrax was called since this server was made.');
        return {};
      },
    });

    const starting = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      newRequestId: sequentialRequestIds(),
    });
    await starting.start();
    expect(starting.get()).toMatchObject({
      status: 'stopped',
      id: null,
      error: { code: 'CONNECTION_CHANGED', message: 'configureTrax was called since this server was made.' },
    });
    expect(await starting.retry()).toMatchObject({ outcome: 'stopped', error: { code: 'CONNECTION_CHANGED' } });
    expect(tries).toBe(1);

    // An event on an instance opened before the connection changed stops it the same way.
    stale = false;
    const opened = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      id: 'i-1',
      newRequestId: sequentialRequestIds(),
    });
    await opened.start();
    expect(opened.get().status).toBe('ready');
    stale = true;
    expect(await opened.send('Coin', { coin: 'dollar' })).toMatchObject({
      outcome: 'stopped',
      error: { code: 'CONNECTION_CHANGED' },
    });
    expect(opened.get()).toMatchObject({ status: 'stopped', error: { code: 'CONNECTION_CHANGED' } });
    expect(await opened.retry()).toMatchObject({ outcome: 'stopped' });
    expect(tries).toBe(3);
    expect(sent).toHaveLength(1);
  });

  it('an event whose answer never comes fails as a transport error, and retry resends it under the same requestId', async () => {
    vi.useFakeTimers();
    const sent: Sent[] = [];
    const bodies = [
      answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, dueAt: null, problem: null }),
      null,
      answer('coin', { id: 'i-1', revision: 2, state: 'Unlocked', context: { paidWith: 'dollar' }, problem: null }),
    ];
    const fetch = ((_url: string, init: { body: string }) => {
      sent.push(JSON.parse(init.body) as Sent);
      const body = bodies.shift();
      return body === null
        ? new Promise<Response>(() => {})
        : Promise.resolve(new Response(JSON.stringify(body), { status: 200 }));
    }) as unknown as typeof globalThis.fetch;
    const socket = new FakeSocket();
    const server = createMachineServer('/graphql', {
      fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket,
      requestTimeout: 5000,
    });
    const controller = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      id: 'i-1',
      newRequestId: sequentialRequestIds(),
    });
    await controller.start();

    const sending = controller.send('Coin', { coin: 'dollar' });
    await vi.advanceTimersByTimeAsync(5000);
    expect(await sending).toMatchObject({ outcome: 'failed', problem: { code: 'TRANSPORT_ERROR' } });
    expect(controller.get().pending).toBe(false);

    expect(await controller.retry()).toMatchObject({ outcome: 'confirmed' });
    expect(sent.map((s) => s.variables.requestId)).toEqual([undefined, 'rq-1', 'rq-1']);
  });

  it('a request rejected with a code not marked terminal is still a transport failure', async () => {
    const { fetch } = http();
    const server = createMachineServer('/graphql', {
      fetch,
      machine: turnstile,
      documents: DOCUMENTS,
      socket: new FakeSocket(),
      terminalStreamErrors: ['CONNECTION_CHANGED'],
      headers: () => {
        throw refusal('SOMETHING_ELSE', 'dropped');
      },
    });
    const controller = new ServerMachineController<TurnstileSpec>({
      machine: turnstile,
      server,
      newRequestId: sequentialRequestIds(),
    });

    await controller.start();

    expect(controller.get()).toMatchObject({ status: 'loading', error: null, problem: { kind: 'transport' } });
  });
});

// The defaults every client of the kit shares (conformance/client/defaults.json), held by what the client does; the
// constants themselves are held to the file by defaults.conformance.test.ts.
describe('the time-based defaults', () => {
  const kit = JSON.parse(fs.readFileSync(conformanceFile('client', 'defaults.json'), 'utf8')) as {
    retryDelaysMs: number[];
    resubscribeDelaysMs: number[];
  };

  // A server and a controller built without any of the options, so each default above is the one in force.
  const unconfigured = (fetch: typeof globalThis.fetch, socket = new FakeSocket()) => {
    const server = createMachineServer('/graphql', { fetch, machine: turnstile, documents: DOCUMENTS, socket });
    const controller = new ServerMachineController<TurnstileSpec>({ machine: turnstile, server, id: 'i-1' });
    return { server, controller, socket };
  };

  it('a server built without a request timeout gives up on a request after 30 seconds', async () => {
    vi.useFakeTimers();
    let signal: AbortSignal | undefined;
    const fetch = ((_url: string, init: RequestInit) => {
      signal = init.signal ?? undefined;
      return new Promise<Response>(() => {});
    }) as unknown as typeof globalThis.fetch;
    const { server } = unconfigured(fetch);

    let settled = false;
    const read = server.get('i-1').then(
      () => 'answered',
      () => 'rejected',
    );
    void read.then(() => (settled = true));
    await vi.advanceTimersByTimeAsync(DEFAULT_REQUEST_TIMEOUT - 1);
    expect(settled).toBe(false);
    expect(signal?.aborted).toBe(false);
    await vi.advanceTimersByTimeAsync(1);

    expect(await read).toBe('rejected');
    expect(signal?.aborted).toBe(true);
  });

  it('a server built without a response size reads an answer up to 16 MiB and refuses a larger one', async () => {
    const answerOf = (size: number) => {
      const body = JSON.stringify(
        answer('get', { id: 'i-1', revision: 1, state: 'Locked', context: {}, dueAt: null, problem: null }),
      );
      return body + ' '.repeat(size - body.length);
    };
    const serve = (body: string) =>
      (async () => new Response(body, { status: 200 })) as unknown as typeof globalThis.fetch;

    const within = unconfigured(serve(answerOf(DEFAULT_MAX_RESPONSE_SIZE))).server;
    expect(await within.get('i-1')).toMatchObject({ kind: 'ok', snapshot: { revision: 1, state: 'Locked' } });

    const past = unconfigured(serve(answerOf(DEFAULT_MAX_RESPONSE_SIZE + 1))).server;
    await expect(past.get('i-1')).rejects.toThrow(`larger than ${DEFAULT_MAX_RESPONSE_SIZE} bytes`);
  });

  it('a controller built without retry delays retries SERVER_OUTDATED after each default delay', async () => {
    vi.useFakeTimers();
    const sent: number[] = [];
    const outdated = { data: { machines: { turnstile: { get: { problem: { code: 'SERVER_OUTDATED', message: 'Rolling.' } } } } } };
    const fetch = (async () => {
      sent.push(Date.now());
      return new Response(JSON.stringify(outdated), { status: 200 });
    }) as unknown as typeof globalThis.fetch;
    const { controller } = unconfigured(fetch);
    const begun = Date.now();

    const at = kit.retryDelaysMs.reduce((sum, delay) => [...sum, sum[sum.length - 1] + delay], [0]);
    const started = controller.start();
    await vi.advanceTimersByTimeAsync(at[at.length - 1] + 1000);
    await started;

    expect(sent.map((sentAt) => sentAt - begun)).toEqual(at);
  });

  it('a server built without resubscribe delays subscribes again after each default step, the last repeating', () => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0);
    const { server, socket } = unconfigured(http().fetch);
    server.subscribe('i-1', () => {});

    const waits: number[] = [];
    for (let i = 0; i < kit.resubscribeDelaysMs.length + 1; i++) {
      const before = socket.subscriptions.length;
      socket.last.sink.complete();
      let waited = 0;
      while (socket.subscriptions.length === before) {
        vi.advanceTimersByTime(1);
        waited++;
      }
      waits.push(waited);
    }

    expect(waits).toEqual([...kit.resubscribeDelaysMs, kit.resubscribeDelaysMs[kit.resubscribeDelaysMs.length - 1]]);
  });
});

// A numeric option no limit or timer can honour is refused when the server or controller is built: NaN compares false
// with everything, a negative or infinite delay is not one, and setTimeout fires at once for one past 2^31 - 1 ms.
describe('the numeric options', () => {
  const fetch = (async () => new Response('{}')) as unknown as typeof globalThis.fetch;
  const server = (options: { maxResponseSize?: number; resubscribeDelays?: number[] }) =>
    createMachineServer('/graphql', { fetch, machine: turnstile, documents: DOCUMENTS, socket: new FakeSocket(), ...options });
  const badDelays = [Number.NaN, -1, Infinity, 2 ** 31, '5' as unknown as number];

  it('refuses a maxResponseSize that is not a positive whole number of bytes', () => {
    for (const maxResponseSize of [Number.NaN, 0, -1, 1.5, Infinity, 2 ** 53])
      expect(() => server({ maxResponseSize }), String(maxResponseSize)).toThrow(RangeError);
    expect(() => server({ maxResponseSize: 1 })).not.toThrow();
  });

  it('refuses a resubscribe delay that no timer waits for', () => {
    for (const delay of badDelays) expect(() => server({ resubscribeDelays: [1000, delay] }), String(delay)).toThrow(RangeError);
    expect(() => server({ resubscribeDelays: [0, 2 ** 31 - 1] })).not.toThrow();
  });

  it('refuses a retry delay that no timer waits for', () => {
    const over = server({});
    const controller = (retryDelays: number[]) =>
      new ServerMachineController<TurnstileSpec>({ machine: turnstile, server: over, id: 'i-1', retryDelays });
    for (const delay of badDelays) expect(() => controller([250, delay]), String(delay)).toThrow(RangeError);
    expect(() => controller([0, 2 ** 31 - 1])).not.toThrow();
  });
});
