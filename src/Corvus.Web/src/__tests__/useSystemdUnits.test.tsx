import { describe, it, expect, vi, beforeEach } from 'vitest';
import { renderHook, act, waitFor } from '@testing-library/react';
import { useSystemdUnits } from '../pages/Services/useSystemdUnits';
import { ACTIVE_SYSTEM_ID_KEY, getActiveSystemId, setActiveSystem } from '../hooks/activeSystemStore';
import { systemdApi } from '../api/systemd';

vi.mock('../api/http', () => ({
  invalidateCache: vi.fn(),
  fetchJson: vi.fn(),
  fetchCachedJson: vi.fn(),
}));

vi.mock('../api/systemd', () => ({
  systemdApi: {
    getUnits: vi.fn().mockResolvedValue([]),
    getLogs: vi.fn(),
    readJournal: vi.fn(),
    controlUnit: vi.fn(),
  },
}));

vi.mock('../api/systems', () => ({
  systemsApi: {
    getSystems: vi.fn().mockResolvedValue([{ id: 'node-1', name: 'Node One' }]),
  },
}));

vi.mock('../i18n', () => ({ useI18n: () => ({ t: (k: string) => k }) }));
vi.mock('../components/ui/ToastContext', () => ({
  useToast: () => ({ success: vi.fn(), error: vi.fn(), info: vi.fn(), warn: vi.fn() }),
}));

describe('useSystemdUnits active system', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
  });

  it('maps the default store system (local-host) to the systemd local id', async () => {
    const { result } = renderHook(() => useSystemdUnits({ isAdmin: true }));
    expect(result.current.activeSystemId).toBe('local');
    await waitFor(() => expect(systemdApi.getUnits).toHaveBeenCalledWith('local'));
  });

  it('follows the central store when the active system changes', async () => {
    const { result } = renderHook(() => useSystemdUnits({ isAdmin: true }));
    act(() => setActiveSystem('node-1', 'Node One'));
    await waitFor(() => expect(result.current.activeSystemId).toBe('node-1'));
    await waitFor(() => expect(systemdApi.getUnits).toHaveBeenCalledWith('node-1'));
  });

  it('writes selection back to the store and maps local to local-host', async () => {
    const { result } = renderHook(() => useSystemdUnits({ isAdmin: true }));
    await waitFor(() => expect(result.current.systems.length).toBe(1));

    act(() => result.current.setActiveSystemId('node-1'));
    expect(localStorage.getItem(ACTIVE_SYSTEM_ID_KEY)).toBe('node-1');

    act(() => result.current.setActiveSystemId('local'));
    expect(getActiveSystemId()).toBe('local-host');
  });
});

describe('journal follow', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    setActiveSystem('node-1', 'Node One');
    vi.mocked(systemdApi.getLogs).mockResolvedValue({ unit: 'lab.service', logs: ['snapshot'] });
  });

  it('polls the selected agent by cursor and ignores late results after stop', async () => {
    const read = vi.mocked(systemdApi.readJournal);
    let resolve!: (page: { unit: string; logs: string[]; cursor: string }) => void;
    read.mockResolvedValueOnce({ unit: 'lab.service', logs: ['same', 'same'], cursor: 's=a' })
      .mockImplementationOnce(() => new Promise(done => { resolve = done; }));
    const { result } = renderHook(() => useSystemdUnits({ isAdmin: true }));
    await act(async () => { await result.current.openLogs('lab.service'); });
    vi.useFakeTimers();
    try {
      await act(async () => { result.current.toggleFollow(); });
      expect(result.current.logs).toEqual(['same', 'same']);
      await act(async () => { await vi.advanceTimersByTimeAsync(2000); });
      expect(read).toHaveBeenLastCalledWith('lab.service', 100, 'node-1', 's=a', expect.anything());
      act(() => result.current.toggleFollow());
      expect(read.mock.calls[1][4].aborted).toBe(true);
      await act(async () => {
        resolve({ unit: 'lab.service', logs: ['late'], cursor: 's=b' });
        await vi.advanceTimersByTimeAsync(4000);
      });
      expect(result.current.logs).toEqual(['same', 'same']);
      expect(read).toHaveBeenCalledTimes(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it('keeps the snapshot when an older agent cannot follow', async () => {
    vi.mocked(systemdApi.readJournal).mockResolvedValueOnce(null);
    const { result } = renderHook(() => useSystemdUnits({ isAdmin: true }));
    await act(async () => { await result.current.openLogs('lab.service'); });
    await act(async () => { result.current.toggleFollow(); });
    expect(result.current.logs).toEqual(['snapshot']);
    expect(result.current.follow).toBe('unsupported');
  });

  it('does not send viewer journal requests', async () => {
    const { result } = renderHook(() => useSystemdUnits({ isAdmin: false }));
    await act(async () => { await result.current.openLogs('lab.service'); });
    act(() => result.current.toggleFollow());
    expect(systemdApi.getLogs).not.toHaveBeenCalled();
    expect(systemdApi.readJournal).not.toHaveBeenCalled();
  });
});
