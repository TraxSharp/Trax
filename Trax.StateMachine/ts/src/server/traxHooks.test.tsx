// @vitest-environment jsdom
import { act, cleanup, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import type { SubscriptionSink } from '../client/machineServer';
import { createTraxClient, TraxOperationError, type TraxSocket } from '../client/traxClient';
import { createViewHook } from './traxHooks';

// The hook a generated client gives a pushed view: the latest push, why the host ended it, and a new stream over the
// new connection after configureTrax.

interface Subscription {
  id: string;
  sink: SubscriptionSink;
  closed: boolean;
}

const subscriptions: Subscription[] = [];
const trax = createTraxClient(() => {
  const socket: TraxSocket = {
    subscribe(payload, sink) {
      const subscription = { id: payload.id, sink, closed: false };
      subscriptions.push(subscription);
      return () => {
        subscription.closed = true;
      };
    },
    dispose() {
      for (const s of subscriptions) if (!s.closed) s.sink.complete();
    },
  };
  return socket;
});

type Returns = { orderReturn: { id: string }[] };
const watchReturnsView = (onView: (view: Returns) => void, onEnd?: (error?: unknown) => void) =>
  trax.followDocument('returns-push', {}, 'returnsViewChanged', onView, onEnd, 'watching this view: watch it again');
const useReturnsView = createViewHook(trax, watchReturnsView);

const push = (s: Subscription, ids: string[]) =>
  act(() => s.sink.next({ data: { returnsViewChanged: { orderReturn: ids.map((id) => ({ id })) } } }));

afterEach(() => {
  cleanup();
  subscriptions.length = 0;
});

describe('createViewHook', () => {
  it('watches nothing before configureTrax', () => {
    const { result } = renderHook(() => useReturnsView());
    expect(result.current).toEqual({ view: null, error: null });
    expect(subscriptions).toHaveLength(0);
  });

  it('shows the latest push, and stops watching when unmounted', async () => {
    trax.configureTrax({ hub: 'https://shop', token: 'a' });
    const { result, unmount } = renderHook(() => useReturnsView());
    expect(result.current.view).toBeNull();

    await push(subscriptions[0], ['r-1']);
    await push(subscriptions[0], ['r-1', 'r-2']);
    expect(result.current.view?.orderReturn.map((r) => r.id)).toEqual(['r-1', 'r-2']);

    unmount();
    expect(subscriptions[0].closed).toBe(true);
  });

  it('starts from nothing over the new connection after configureTrax', async () => {
    trax.configureTrax({ hub: 'https://shop', token: 'a' });
    const { result } = renderHook(() => useReturnsView());
    await push(subscriptions[0], ['r-1']);

    await act(async () => trax.configureTrax({ hub: 'https://shop', token: 'b' }));

    expect(result.current).toEqual({ view: null, error: null });
    const open = subscriptions.filter((s) => !s.closed);
    expect(open).toHaveLength(1);
    await push(open[0], ['r-9']);
    expect(result.current.view?.orderReturn.map((r) => r.id)).toEqual(['r-9']);
  });

  it('says why the host ended the stream, keeping the last view', async () => {
    trax.configureTrax({ hub: 'https://shop', token: 'a' });
    const { result } = renderHook(() => useReturnsView());
    await push(subscriptions[0], ['r-1']);

    await act(() => subscriptions[0].sink.next({ errors: [{ message: 'no', extensions: { code: 'FORBIDDEN' } }] }));

    expect(result.current.view?.orderReturn).toHaveLength(1);
    expect(result.current.error).toBeInstanceOf(TraxOperationError);
    expect(result.current.error).toMatchObject({ code: 'FORBIDDEN' });
  });
});
