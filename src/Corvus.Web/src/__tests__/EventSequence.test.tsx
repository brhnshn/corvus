import { afterEach, expect, it, vi } from 'vitest';
import { act, cleanup, renderHook } from '@testing-library/react';
import { useEventStream } from '../hooks/useEventStream';
import { usePageRefresh } from '../hooks/useLoadEffect';
import { fetchCachedJson, invalidateCache } from '../api/http';

class Source {
  static latest: Source;
  constructor() { Source.latest = this; }
  onmessage?: (event: { data: string; lastEventId: string }) => void;
  onerror?: () => void;
  close() {}
  emit(sequence: number, eventType = 'service_status_changed', epoch = 'a') {
    this.onmessage?.({ data: JSON.stringify({ eventType }), lastEventId: epoch + ':' + sequence });
  }
}

afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.unstubAllGlobals();
  invalidateCache();
});

it('W08 PL09 invalidates first, skips replays and reconciles once after overflow and restart', async () => {
  vi.useFakeTimers();
  vi.stubGlobal('EventSource', Source);
  let actual = 1;
  vi.stubGlobal('fetch', async () => Response.json(actual));
  let displayed = 0;
  const load = async () => { displayed = await fetchCachedJson<number>('/services'); };
  const reconcile = vi.fn(load);
  const onEvent = vi.fn(load);
  window.addEventListener('corvus_event', onEvent);
  try {
    renderHook(() => {
      usePageRefresh(reconcile);
      useEventStream({ isStatusPath: false, authLoading: false, authEnabled: false });
    });
    await load();
    Source.latest.emit(1, 'connected');
    await act(async () => vi.advanceTimersByTimeAsync(101));
    expect(reconcile).toHaveBeenCalledTimes(1);
    reconcile.mockClear();
    actual = 2;
    Source.latest.emit(2);
    await onEvent.mock.results[0].value;
    expect(displayed).toBe(2);
    Source.latest.emit(2);
    expect(onEvent).toHaveBeenCalledTimes(1);
    actual = 252;
    for (let i = 53; i <= 252; i++) Source.latest.emit(i);
    await act(async () => vi.advanceTimersByTimeAsync(101));
    expect(reconcile).toHaveBeenCalledTimes(1);
    expect(displayed).toBe(252);
    Source.latest.onerror?.();
    await act(async () => vi.advanceTimersByTimeAsync(1000));
    Source.latest.emit(252, 'connected');
    for (let i = 203; i <= 252; i++) Source.latest.emit(i);
    await act(async () => vi.advanceTimersByTimeAsync(101));
    expect(onEvent).toHaveBeenCalledTimes(1);
    expect(reconcile).toHaveBeenCalledTimes(1);
    actual = 500;
    Source.latest.emit(500, 'connected');
    await act(async () => vi.advanceTimersByTimeAsync(101));
    expect(displayed).toBe(500);
    actual = 0;
    Source.latest.emit(0, 'connected', 'b');
    await act(async () => vi.advanceTimersByTimeAsync(101));
    expect(displayed).toBe(0);
    expect(reconcile).toHaveBeenCalledTimes(3);
  } finally {
    window.removeEventListener('corvus_event', onEvent);
  }
});
