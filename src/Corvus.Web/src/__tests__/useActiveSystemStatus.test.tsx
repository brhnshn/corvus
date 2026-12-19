import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, renderHook, waitFor } from '@testing-library/react';
import { useActiveSystemStatus, systemStatusToDot } from '../hooks/useActiveSystemStatus';
import { systemsApi } from '../api/systems';
import {
  ACTIVE_SYSTEM_ID_KEY,
  ACTIVE_SYSTEM_NAME_KEY,
  setActiveSystem,
} from '../hooks/activeSystemStore';

vi.mock('../api/systems', () => ({
  systemsApi: {
    getSystems: vi.fn(),
  },
}));

vi.mock('../api/http', () => ({
  invalidateCache: vi.fn(),
  fetchJson: vi.fn(),
  fetchCachedJson: vi.fn(),
}));

describe('useActiveSystemStatus', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
  });

  it.each([true, false])('keeps a missing remote target offline (empty inventory = %s)', async (empty) => {
    setActiveSystem('node-a', 'Node A');
    vi.mocked(systemsApi.getSystems).mockResolvedValue(empty ? [] : [
      { id: 'local-host', name: 'Host', status: 'online' } as any,
    ]);

    const { result } = renderHook(() => useActiveSystemStatus());

    await waitFor(() => expect(result.current).toBe('offline'));
    expect(localStorage.getItem(ACTIVE_SYSTEM_ID_KEY)).toBe('node-a');
    expect(localStorage.getItem(ACTIVE_SYSTEM_NAME_KEY)).toBe('Node A');
    expect(systemsApi.getSystems).toHaveBeenCalledTimes(1);
  });

  it('discards a late inventory after an explicit switch, even when returning to the original target', async () => {
    setActiveSystem('node-a', 'Node A');
    let resolveOld!: (value: []) => void;
    const old = new Promise<[]>((resolve) => { resolveOld = resolve; });
    vi.mocked(systemsApi.getSystems).mockReturnValueOnce(old).mockResolvedValue([
      { id: 'node-a', name: 'Node A', status: 'online' } as any,
    ]);

    const { result } = renderHook(() => useActiveSystemStatus());
    act(() => setActiveSystem('node-b', 'Node B'));
    await waitFor(() => expect(result.current).toBe('offline'));
    act(() => setActiveSystem('node-a', 'Node A'));
    expect(result.current).toBeNull();
    await waitFor(() => expect(result.current).toBe('online'));
    await act(async () => { resolveOld([]); await old; });
    expect(result.current).toBe('online');
    expect(localStorage.getItem(ACTIVE_SYSTEM_ID_KEY)).toBe('node-a');
  });

  it('clears a stale online badge after a failed poll without changing the target', async () => {
    localStorage.setItem(ACTIVE_SYSTEM_ID_KEY, 'node-a');
    vi.mocked(systemsApi.getSystems)
      .mockResolvedValueOnce([{ id: 'node-a', name: 'Demo', status: 'online' } as any])
      .mockRejectedValueOnce(new Error('unavailable'));
    vi.useFakeTimers();
    try {
      const view = renderHook(() => useActiveSystemStatus());
      await act(async () => { await vi.advanceTimersByTimeAsync(1); });
      expect(view.result.current).toBe('online');
      await act(async () => { await vi.advanceTimersByTimeAsync(30000); });
      expect(view.result.current).toBeNull();
      expect(localStorage.getItem(ACTIVE_SYSTEM_ID_KEY)).toBe('node-a');
      view.unmount();
    } finally { vi.useRealTimers(); }
  });

  it('keeps online during a poll, clears it on timeout and ignores a late response', async () => {
    setActiveSystem('node-a', 'Node A');
    const online = [{ id: 'node-a', name: 'Node A', status: 'online' } as any];
    const pending = Promise.withResolvers<typeof online>();
    vi.mocked(systemsApi.getSystems)
      .mockResolvedValueOnce(online)
      .mockReturnValueOnce(pending.promise)
      .mockResolvedValueOnce(online)
      .mockReturnValueOnce(new Promise<never>(() => {}));
    vi.useFakeTimers();
    const view = renderHook(() => useActiveSystemStatus());
    const advance = async (ms: number) => {
      await act(async () => { await vi.advanceTimersByTimeAsync(ms); });
    };
    try {
      await advance(30000);
      expect(systemsApi.getSystems).toHaveBeenCalledTimes(2);
      expect(view.result.current).toBe('online');
      await advance(14999);
      expect(view.result.current).toBe('online');
      await advance(1);
      expect(view.result.current).toBeNull();
      await act(async () => { pending.resolve(online); await pending.promise; });
      expect(view.result.current).toBeNull();
      await advance(15000);
      expect(view.result.current).toBe('online');
      await advance(45000);
      expect(systemsApi.getSystems).toHaveBeenCalledTimes(4);
      expect(view.result.current).toBeNull();
      expect(localStorage.getItem(ACTIVE_SYSTEM_ID_KEY)).toBe('node-a');
    } finally {
      view.unmount();
      vi.useRealTimers();
    }
  });

  it('does NOT reset storage when systemsApi.getSystems rejects with a network error', async () => {
    localStorage.setItem(ACTIVE_SYSTEM_ID_KEY, 'custom-node');
    localStorage.setItem(ACTIVE_SYSTEM_NAME_KEY, 'Custom Node');

    vi.mocked(systemsApi.getSystems).mockRejectedValue(new Error('Network error'));

    renderHook(() => useActiveSystemStatus());

    // Wait a tick to ensure error handling executed
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(localStorage.getItem(ACTIVE_SYSTEM_ID_KEY)).toBe('custom-node');
    expect(localStorage.getItem(ACTIVE_SYSTEM_NAME_KEY)).toBe('Custom Node');
  });

  it('does not attempt to write storage when a node is missing', async () => {
    localStorage.setItem(ACTIVE_SYSTEM_ID_KEY, 'deleted-node-123');
    const setItemSpy = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('QuotaExceededError');
    });

    vi.mocked(systemsApi.getSystems).mockResolvedValue([
      { id: 'local-host', name: 'Host', status: 'online' } as any,
    ]);

    const { result } = renderHook(() => useActiveSystemStatus());
    await waitFor(() => expect(result.current).toBe('offline'));
    expect(setItemSpy).not.toHaveBeenCalled();
    expect(systemsApi.getSystems).toHaveBeenCalledTimes(1);
    setItemSpy.mockRestore();
  });

  it('returns correct systemStatusToDot values', () => {
    expect(systemStatusToDot('online')).toBe('up');
    expect(systemStatusToDot('degraded')).toBe('warn');
    expect(systemStatusToDot('offline')).toBe('down');
    expect(systemStatusToDot('paused')).toBe('muted');
    expect(systemStatusToDot(null)).toBe('muted');
  });
});
