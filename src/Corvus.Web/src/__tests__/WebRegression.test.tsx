import { ToolScopeContext, pageVisible } from '../hooks/useToolScope';
import { useState } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, renderHook, screen, waitFor, within } from '@testing-library/react';
import { SystemdUnitsToolbar } from '../pages/Services/SystemdUnitsToolbar';
import { useSystemdUnits } from '../pages/Services/useSystemdUnits';
import { useContainerDetailData } from '../pages/ContainerDetail/useContainerDetailData';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { fetchCachedJson, invalidateCache } from '../api/http';
import { Modal } from '../components/ui/Modal';
import { BottomNav } from '../components/BottomNav';
import { Header } from '../components/layout/Header';
import { useAuthStatus } from '../hooks/useAuthStatus';
import { useDeploymentsPageState } from '../pages/Deployments/useDeploymentsPageState';
import { refreshVisibleData } from '../hooks/useLoadEffect';
import { ContainerLogsModal } from '../pages/Containers/ContainerLogsModal';

vi.mock('../i18n', () => {
  const t = (key: string) => key;
  return { useI18n: () => ({ t }) };
});
vi.mock('../components/ui/ToastContext', () => {
  const toast = { error: vi.fn(), success: vi.fn() };
  return { useToast: () => toast };
});

const unit = (name: string) => ({ name, activeState: 'active', subState: 'running' });
const request = vi.fn();
beforeEach(() => {
  localStorage.clear();
  invalidateCache();
  request.mockReset();
  vi.stubGlobal('fetch', request);
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

it('W04 late units from a previous system cannot replace current rows', async () => {
  const early = Promise.withResolvers<Response>();
  request.mockImplementation((url: string) => {
    if (url.endsWith('/systems/systemd')) return early.promise;
    return Promise.resolve(Response.json(url.endsWith('/systemd') ? [unit('b')] : []));
  });
  const view = renderHook(() => useSystemdUnits({ isAdmin: true }));
  act(() => setActiveSystem('B'));
  await waitFor(() => expect(view.result.current.units[0]?.name).toBe('b'));
  await act(async () => early.resolve(Response.json([unit('a')])));
  expect(view.result.current.units.map(u => u.name)).toEqual(['b']);
});

it('W04 failed system switch clears rows and rejects actions on old units', async () => {
  vi.spyOn(console, 'error').mockImplementation(() => {});
  request.mockImplementation((url: string) => Promise.resolve(
    url.endsWith('/B/systemd') ? Response.json({}, { status: 503 }) :
      Response.json(url.endsWith('/systemd') ? [unit('a')] : [])
  ));
  const view = renderHook(() => useSystemdUnits({ isAdmin: true }));
  await waitFor(() => expect(view.result.current.units.length).toBe(1));
  act(() => setActiveSystem('B'));
  await waitFor(() => expect(view.result.current.loading).toBe(false));
  expect(view.result.current.units).toEqual([]);
  await act(() => view.result.current.handleUnitAction('a', 'stop'));
  expect(request.mock.calls.some(([url]) => url.endsWith('/action'))).toBe(false);
});

it('W05 remote details load without local inspection', async () => {
  setActiveSystem('remote');
  request.mockImplementation((url: string) => Promise.resolve(Response.json(
    url.endsWith('/containers') ? [{ Id: 'remote1' }] : { cpuPercent: 12, memoryPercent: 8 }
  )));
  const view = renderHook(() => useContainerDetailData('remote1', vi.fn()));
  await waitFor(() => expect(view.result.current.container?.Id).toBe('remote1'));
  expect(view.result.current.stats?.cpuPercent).toBe(12);
  expect(request.mock.calls.some(([url]) => url.endsWith('/inspect'))).toBe(false);
});

it('W09 expired cache propagates failures and accepts recovery', async () => {
  vi.useFakeTimers();
  request.mockResolvedValueOnce(Response.json(1)).mockRejectedValueOnce(new Error('offline'))
    .mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(Response.json(2));
  const read = () => fetchCachedJson('/values', undefined, 50);
  expect(await read()).toBe(1);
  vi.advanceTimersByTime(51);
  await expect(read()).rejects.toThrow('offline');
  await expect(read()).rejects.toThrow('offline');
  expect(await read()).toBe(2);
});

it('W09 invalidated requests cannot resurrect a cached value', async () => {
  const old = Promise.withResolvers<Response>();
  request.mockReturnValueOnce(old.promise).mockResolvedValueOnce(Response.json(2));
  const first = fetchCachedJson('/settings');
  invalidateCache('/settings');
  expect(await fetchCachedJson('/settings')).toBe(2);
  old.resolve(Response.json(1));
  await first;
  expect(await fetchCachedJson('/settings')).toBe(2);
});

it('W10 remote log snapshots keep equal lines and stop on failure', async () => {
  setActiveSystem('node-a');
  const source = vi.fn();
  vi.stubGlobal('EventSource', source);
  const scroll = HTMLElement.prototype.scrollIntoView;
  HTMLElement.prototype.scrollIntoView = vi.fn();
  try {
    request.mockResolvedValueOnce(Response.json({ lines: ['same','same'] })).mockRejectedValueOnce(new Error('offline'));
    render(<ContainerLogsModal containerId="abc" containerName="name" onClose={vi.fn()} />);
    await waitFor(() => expect(screen.getAllByText('same')).toHaveLength(2));
    expect(source).not.toHaveBeenCalled();
    expect(request).toHaveBeenCalledWith('/api/containers/abc/logs?tail=100',
      expect.objectContaining({ headers: expect.objectContaining({ 'X-System-Id': 'node-a' }) }));
    fireEvent.click(screen.getByTitle('logsModal.refreshTooltip'));
    await screen.findByText('common.error');
    expect(screen.queryByText('containers.logTail')).toBeNull();
  } finally {
    HTMLElement.prototype.scrollIntoView = scroll;
  }
});

it('W11 auth failure remains unknown and a retry recovers', async () => {
  vi.spyOn(console, 'error').mockImplementation(() => {});
  request.mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(Response.json({ authEnabled: true }));
  const view = renderHook(() => useAuthStatus(false));
  await waitFor(() => expect(view.result.current.authLoading).toBe(false));
  expect(view.result.current.authStatus).toBeNull();
  await act(() => view.result.current.checkAuth());
  expect(view.result.current.authStatus?.authEnabled).toBe(true);
});

it('W13 cycles focus in a named dialog and restores the opener', () => {
  const opener = document.createElement('button');
  document.body.append(opener);
  opener.focus();
  const view = render(<Modal isOpen onClose={vi.fn()} title="Dialog" showCloseButton={false}>
    <button>first</button><button>last</button>
  </Modal>);
  expect(screen.getByRole('dialog', { name: 'Dialog' })).toBeVisible();
  expect(screen.getByText('first')).toHaveFocus();
  fireEvent.keyDown(window, { key: 'Tab', shiftKey: true });
  expect(screen.getByText('last')).toHaveFocus();
  fireEvent.keyDown(window, { key: 'Tab' });
  expect(screen.getByText('first')).toHaveFocus();
  view.unmount();
  expect(opener).toHaveFocus();
  opener.remove();
});

it('W14 no unrelated navigation item is current on Profile', () => {
  const view = render(<BottomNav currentPage="profile" onSelectPage={vi.fn()} />);
  expect(view.container.querySelector('[aria-current]')).toBeNull();
  view.rerender(<BottomNav currentPage="systems" onSelectPage={vi.fn()} />);
  expect(view.container.querySelectorAll('[aria-current]')).toHaveLength(1);
});

it('W08 W15 refreshes visible history without preload of containers, overlap or hidden polling', async () => {
  vi.useFakeTimers();
  const pending = Promise.withResolvers<Response>();
  request.mockReturnValueOnce(pending.promise).mockResolvedValueOnce(Response.json([]));
  renderHook(useDeploymentsPageState);
  await act(async () => vi.advanceTimersByTime(20000));
  expect(request).toHaveBeenCalledTimes(1);
  await act(async () => pending.resolve(Response.json([])));
  await act(refreshVisibleData);
  expect(request).toHaveBeenCalledTimes(2);
  vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
  await act(async () => vi.advanceTimersByTime(20000));
  expect(request).toHaveBeenCalledTimes(2);
});

it('V11 public status has no invented percentage when no samples exist', async () => {
  const { PublicStatusServiceCard } = await import('../pages/PublicStatus/PublicStatusServiceCard');
  render(<PublicStatusServiceCard service={{ name: 'test', status: 'healthy', uptimePercentage: null, recentChecks: [] }} />);
  expect(screen.getByText('—')).toBeVisible();
  expect(screen.queryByText('publicStatus.uptimeRate')).toBeNull();
});

it('V11 uptime uses totals, not sampled check history', async () => {
  const { UptimeStatsCards } = await import('../pages/Uptime/UptimeStatsCards');
  render(<UptimeStatsCards selectedService={{ name: 'test', status: 'down' }}
    checks={[{ status: 'down' }]} totalCount={100} upCount={99} rangeLabel="7d" />);
  expect(screen.getByText('%99')).toBeVisible();
  expect(screen.getByText('(99/100)')).toBeVisible();
});

it('W06 W07 uses the Compose label, confirms visible members and waits for the last response', async () => {
  const { ComposeStackGroup } = await import('../pages/Containers/ComposeStackGroup');
  const onOpen = vi.fn();
  const refresh = vi.fn().mockResolvedValue(undefined);
  const items = ['alpha', 'beta'].map(Id => ({
    Id, Names: [Id], State: 'running', Labels: { 'com.docker.compose.project': 'project-id' }
  }));
  const props = {
    collapsed: { renamed: true }, onToggleCollapse: vi.fn(), statsMap: {}, actionInProgress: null,
    onAction: vi.fn(), onOpenSheet: vi.fn(), onOpenComposeConfig: onOpen, onStackComplete: refresh
  };
  const view = render(<ComposeStackGroup {...props} groups={[{ name: 'renamed', items }]} />);
  fireEvent.click(screen.getByTitle('containers.stackYamlTitle'));
  expect(onOpen).toHaveBeenCalledWith('project-id');
  const late = Promise.withResolvers<Response>();
  request.mockReturnValueOnce(late.promise).mockResolvedValueOnce(Response.json({}, { status: 500 }));
  fireEvent.click(screen.getByTitle('containers.stackStopTitle'));
  expect(screen.getByText('alpha')).toBeVisible();
  expect(screen.getByText('beta')).toBeVisible();
  expect(request).not.toHaveBeenCalled();
  fireEvent.click(screen.getByText('containers.stop'));
  expect(request).toHaveBeenCalledTimes(1);
  expect(screen.getByTitle('containers.stackStopTitle')).toBeDisabled();
  await act(async () => late.resolve(Response.json({ success: true })));
  await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1));
  expect(request.mock.calls.map(([url]) => url)).toEqual(['/api/containers/alpha/stop', '/api/containers/beta/stop']);
  view.rerender(<ComposeStackGroup {...props} groups={[{ name: 'renamed', items: [items[0], { ...items[1], Labels: {} }] }]} />);
  expect(screen.queryByTitle('containers.stackYamlTitle')).toBeNull();
});

it('W12 an older activity response cannot overwrite the current scope', async () => {
  const { ActivityTimelinePage } = await import('../pages/ActivityTimeline');
  const initial = Promise.withResolvers<Response>();
  const page = (actorUsername: string) => Response.json({
    items: [{ id: actorUsername, category: 'service', actionType: 'read', targetResource: 'target', actorUsername }],
    totalPages: 1, totalCount: 1
  });
  request.mockReturnValueOnce(initial.promise).mockResolvedValueOnce(page('newest'));
  render(<ActivityTimelinePage />);
  await waitFor(() => expect(request).toHaveBeenCalledTimes(1));
  fireEvent.click(screen.getByText('activity.allFleet'));
  await screen.findByText('newest');
  expect(request.mock.calls[0][1].signal.aborted).toBe(true);
  await act(async () => initial.resolve(page('stale')));
  expect(screen.queryByText('stale')).toBeNull();
});

it('W04 keeps the remote target selected in the systemd picker when inventory is empty', () => {
  const onSystemChange = vi.fn();
  render(<SystemdUnitsToolbar search="" onSearchChange={vi.fn()} systems={[]} activeSystemId="node-a"
    onSystemChange={onSystemChange} filter="all" onFilterChange={vi.fn()} totalCount={0}
    activeCount={0} failedCount={0} inactiveCount={0} refreshing={false} onRefresh={vi.fn()} />);
  const picker = screen.getByRole('combobox') as HTMLSelectElement;
  expect(picker.value).toBe('node-a');
  expect(onSystemChange).not.toHaveBeenCalled();
  fireEvent.change(picker, { target: { value: 'local' } });
  expect(onSystemChange).toHaveBeenCalledWith('local');
});

it.each(['error', 'closed'])('W10 local Docker follows a single stream and stops on %s', reason => {
  const scroll = HTMLElement.prototype.scrollIntoView;
  HTMLElement.prototype.scrollIntoView = vi.fn();
  const streams: LogSource[] = [];
  class LogSource extends EventTarget {
    url: string;
    constructor(url: string) {
      super();
      this.url = url;
      streams.push(this);
    }
    onmessage?: (event: MessageEvent<string>) => void;
    onerror?: () => void;
    close = vi.fn();
    send(data: string) { this.onmessage?.(new MessageEvent('message', { data })); }
  }
  vi.stubGlobal('EventSource', LogSource);
  try {
    const view = render(<ContainerLogsModal containerId="abc" containerName="name" onClose={vi.fn()} />);
    expect(streams).toHaveLength(1);
    const initial = streams[0];
    expect(initial.url).toBe('/api/containers/abc/logs/stream?tail=100&systemId=local-host');
    expect(screen.queryByText('logsModal.liveBadge')).toBeNull();
    act(() => {
      initial.dispatchEvent(new Event('ready'));
      initial.send('same');
      initial.send('same');
    });
    expect(screen.getAllByText('same')).toHaveLength(2);
    expect(screen.getByText('logsModal.liveBadge')).toBeTruthy();
    act(() => {
      if (reason === 'error') initial.onerror?.();
      else initial.dispatchEvent(new MessageEvent('closed', { data: 'eof' }));
      initial.send('late');
    });
    expect(initial.close).toHaveBeenCalledTimes(1);
    expect(screen.queryByText('logsModal.liveBadge')).toBeNull();
    expect(screen.queryByText('late')).toBeNull();
    expect(streams).toHaveLength(1);
    fireEvent.click(screen.getByText('containers.terminalDisconnected'));
    expect(streams).toHaveLength(2);
    act(() => {
      streams[1].dispatchEvent(new Event('ready'));
      streams[1].send('fresh');
    });
    expect(screen.queryAllByText('same')).toHaveLength(0);
    expect(screen.getByText('fresh')).toBeTruthy();
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '50' } });
    expect(streams[1].close).toHaveBeenCalledTimes(1);
    expect(streams).toHaveLength(3);
    expect(streams[2].url).toContain('?tail=50&systemId=local-host');
    act(() => {
      streams[2].dispatchEvent(new Event('ready'));
      for (let i = 0; i < 51; i++) streams[2].send('repeated');
    });
    expect(screen.getAllByText('repeated')).toHaveLength(50);
    act(() => { streams[2].dispatchEvent(new Event('closed')); });
    fireEvent.change(screen.getByRole('combobox'), {target: {value: '0'}});
    expect(streams[3].url).toContain('?tail=0&systemId=local-host');
    act(() => {
      streams[3].dispatchEvent(new Event('ready'));
      streams[3].send('new-only');
    });
    expect(screen.getByText('new-only')).toBeTruthy();
    expect(request).not.toHaveBeenCalled();
    view.unmount();
    expect(streams[2].close).toHaveBeenCalledTimes(1);
    expect(streams[3].close).toHaveBeenCalledTimes(1);
  } finally {
    HTMLElement.prototype.scrollIntoView = scroll;
  }
});

it('opens secondary navigation from the bottom and keeps profile in the More group', () => {
  const select = vi.fn();
  const view = render(<ToolScopeContext.Provider value="local-admin"><BottomNav currentPage="profile" onSelectPage={select} /></ToolScopeContext.Provider>);
  const more = screen.getByText('panel.more').closest('button')!;
  expect(more.classList.contains('du-dock-active')).toBe(true);
  expect(view.container.querySelectorAll('.cv-dock [data-nav]')).toHaveLength(4);
  fireEvent.click(more);
  const dialog = screen.getByRole('dialog');
  for (const id of ['metrics','uptime','deployments','activity','settings','profile','terminal','backups','files','system','automation']) {
    expect(dialog.querySelector('[data-nav="' + id + '"]')).toBeTruthy();
  }
  fireEvent.click(dialog.querySelector('[data-nav="settings"]')!);
  expect(select).toHaveBeenCalledWith('settings');
  expect(more.getAttribute('aria-expanded')).toBe('false');
});

it('switches layout from More without changing the current page', () => {
  const select = vi.fn(), change = vi.fn();
  render(<BottomNav currentPage="dashboard" onSelectPage={select} switchLayout={change} />);
  fireEvent.click(screen.getByText('panel.more'));
  fireEvent.click(screen.getByText('panel.preview'));
  expect(change).toHaveBeenCalledTimes(1);
  expect(select).not.toHaveBeenCalled();
});

it('offers logout only for authenticated sessions in the header and the mobile More dialog', () => {
  const onLogout = vi.fn();
  const onSelectPage = vi.fn();
  const props = { currentPage: 'dashboard' as const, onSelectPage };
  const view = render(<><Header {...props} /><BottomNav {...props} /></>);
  fireEvent.click(screen.getByText('panel.more'));
  expect(screen.queryByRole('button', { name: 'nav.logout' })).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'common.close' }));
  expect(screen.queryByRole('button', { name: 'nav.logout' })).toBeNull();

  view.rerender(<><Header {...props} onLogout={onLogout} /><BottomNav {...props} onLogout={onLogout} /></>);
  fireEvent.click(screen.getByRole('button', { name: 'nav.logout' }));
  expect(onLogout).toHaveBeenCalledOnce();
  fireEvent.click(screen.getByText('panel.more'));
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'nav.logout' }));
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(onLogout).toHaveBeenCalledTimes(2);
  expect(onSelectPage).not.toHaveBeenCalled();
});

it('preserves keyboard focus when mobile More opens search', async () => {
  function Navigation() {
    const [search, setSearch] = useState(false);
    return <>
      <BottomNav currentPage="dashboard" onSelectPage={vi.fn()} onOpenCommandPalette={() => setSearch(true)} />
      {search && <div role="dialog" aria-label="Search"><input aria-label="Query" autoFocus /></div>}
    </>;
  }
  render(<Navigation />);
  fireEvent.click(screen.getByText('panel.more'));
  fireEvent.click(screen.getByText('common.search'));
  // Radix schedules focus restoration after unmount.
  await act(async () => { await new Promise(resolve => setTimeout(resolve, 0)); });
  expect(screen.getByLabelText('Query')).toHaveFocus();
});

it('restricts management links to the current administrator scope', () => {
  for (const id of ['system','terminal','files','automation','backups']) {
    expect(pageVisible(id, 'viewer')).toBe(false);
    expect(pageVisible(id, 'remote-admin')).toBe(id !== 'backups');
  }
  expect(pageVisible('systems', 'viewer')).toBe(true);
});
