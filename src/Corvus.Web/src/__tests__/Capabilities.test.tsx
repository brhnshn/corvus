import { act, cleanup, render, renderHook, screen, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { accessFor, CapabilityContext, useCapabilities, type Capabilities } from '../hooks/useCapabilities';
import { TargetAccess } from '../components/TargetAccess';
import { ComposeInventory } from '../pages/Containers/ComposeInventory';
import { projectCanOpen, useComposeInventory } from '../pages/Containers/useComposeInventory';
import { translateKey } from '../i18n/context';
import { en } from '../i18n/en';
import { tr } from '../i18n/tr';

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const online: Capabilities = {
  systemId: 'a', status: 'online', docker: true, compose: true, systemd: true, journal: true,
  actions: ['docker.read', 'docker.manage', 'compose.manage', 'compose.files', 'systemd.read', 'systemd.manage', 'journal.read']
};

it('keeps file access independent of CLI availability and journal independent of unit control', () => {
  const { allows } = accessFor({ ...online, compose: false, journal: false }, true);
  expect(allows('compose.files')).toBe(true);
  expect(allows('compose.manage')).toBe(false);
  expect(allows('systemd.manage')).toBe(true);
  expect(allows('journal.read')).toBe(false);
  expect(accessFor({ ...online, actions: [] }, true).allows('docker.manage')).toBe(false);
});

it('never gives viewers management, file or journal access', () => {
  const { allows } = accessFor(online, false);
  expect(allows('docker.read')).toBe(true);
  expect(allows('systemd.read')).toBe(true);
  for (const action of ['docker.manage', 'compose.files', 'compose.manage', 'journal.read', 'systemd.manage'] as const)
    expect(allows(action)).toBe(false);
});

it.each(['offline', 'upgrade_required', 'unavailable'] as const)('explains %s without enabling actions', status => {
  const access = accessFor({ ...online, status }, true);
  render(<CapabilityContext.Provider value={access}><TargetAccess /></CapabilityContext.Provider>);
  expect(screen.getByRole('status')).toHaveTextContent(tr.access[status]);
  expect(translateKey(en, `access.${status}`)).toBe(en.access[status]);
  expect(access.allows('docker.manage')).toBe(false);
});

it('discards a late result from a previous target', async () => {
  let resolve!: (response: Response) => void;
  const pending = new Promise<Response>(done => { resolve = done; });
  const fetcher = vi.fn().mockReturnValueOnce(pending).mockResolvedValueOnce(Response.json({ ...online, systemId: 'b', status: 'offline' }));
  vi.stubGlobal('fetch', fetcher);
  const { result, rerender } = renderHook(id => useCapabilities(id, true, true), { initialProps: 'a' });
  rerender('b');
  await waitFor(() => expect(result.current.status).toBe('offline'));
  expect(fetcher.mock.calls[1][0]).toBe('/api/v1/systems/b/capabilities');
  expect(fetcher.mock.calls[1][1].headers['X-System-Id']).toBe('b');
  await act(async () => resolve(Response.json(online)));
  expect(result.current.status).toBe('offline');
  expect(result.current.allows('docker.manage')).toBe(false);
});

it('avoids private calls when disabled and rejects mismatched targets', async () => {
  const fetcher = vi.fn(async () => Response.json({ ...online, projects: [], detail: '/private/path' }));
  vi.stubGlobal('fetch', fetcher);
  const { result, rerender } = renderHook(enabled => ({
    access: useCapabilities('b', true, enabled),
    inventory: useComposeInventory('b', enabled)
  }), { initialProps: false });
  expect(fetcher).not.toHaveBeenCalled();
  rerender(true);
  await waitFor(() => expect(result.current.access.status).toBe('unavailable'));
  expect(result.current.inventory.projects).toBeNull();
  render(<ComposeInventory projects={result.current.inventory.projects} />);
  expect(screen.queryByText(/private/)).toBeNull();
});

it('only offers recognized projects remotely and preserves the Hub fallback for missing labels', () => {
  const projects = [
    { name: 'alpha', containers: 2, status: 'recognized' as const },
    { name: 'beta', containers: 1, status: 'missing_metadata' as const },
    { name: 'gamma', containers: 1, status: 'external' as const, file: '/private/path' }
  ];
  render(<ComposeInventory projects={projects} />);
  expect(screen.getByText(tr.inventory.external)).toBeInTheDocument();
  expect(screen.queryByText(/private/)).toBeNull();
  expect(projectCanOpen(projects, 'alpha', false)).toBe(true);
  expect(projectCanOpen(projects, 'beta', false)).toBe(false);
  expect(projectCanOpen(projects, 'beta', true)).toBe(true);
  expect(projectCanOpen(projects, 'gamma', true)).toBe(false);
  expect(projectCanOpen(undefined, 'alpha', true)).toBe(false);
  expect(projectCanOpen(null, 'alpha', false)).toBe(false);
});

it('requires fresh permissions and inventory when reopening the same target', async () => {
  const fetcher = vi.fn()
    .mockResolvedValueOnce(Response.json(online))
    .mockResolvedValueOnce(Response.json({ systemId: 'a', projects: [{ name: 'lab', status: 'recognized', containers: 1 }] }))
    .mockImplementation(() => new Promise(() => {}));
  vi.stubGlobal('fetch', fetcher);
  const { result, rerender } = renderHook(enabled => ({
    access: useCapabilities('a', true, enabled),
    inventory: useComposeInventory('a', enabled)
  }), { initialProps: true });
  await waitFor(() => expect(result.current.inventory.projects).toHaveLength(1));
  expect(result.current.access.allows('compose.files')).toBe(true);
  rerender(false);
  rerender(true);
  expect(result.current.access.allows('compose.files')).toBe(false);
  expect(result.current.inventory.projects).toBeUndefined();
});
