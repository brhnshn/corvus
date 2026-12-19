import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { DockerInventory } from '../pages/Containers/DockerInventory';
import { CapabilityContext, accessFor, type Capabilities } from '../hooks/useCapabilities';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { I18nProvider } from '../i18n';

const caps: Capabilities = { systemId: 'node', docker: true, systemd: false, compose: false, journal: false,
  actions: ['docker.read'], status: 'online' };

function inventory(admin = true, data = caps) {
  return <I18nProvider initialLanguage="en"><CapabilityContext.Provider value={accessFor(data, admin)}>
    <DockerInventory systemId="node" />
  </CapabilityContext.Provider></I18nProvider>;
}

beforeEach(() => setActiveSystem('node'));
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  localStorage.clear();
});

it('stays closed and makes no requests without the required role and access', () => {
  const fetcher = vi.fn();
  vi.stubGlobal('fetch', fetcher);
  const ui = render(inventory(false));
  expect(screen.queryByText(/Docker inventory/)).toBeNull();
  ui.rerender(inventory(true, { ...caps, actions: [] }));
  expect(screen.queryByText(/Docker inventory/)).toBeNull();
  ui.rerender(inventory());
  expect(screen.getByText(/Docker inventory/)).toBeInTheDocument();
  expect(fetcher).not.toHaveBeenCalled();
});

it('requests one type on demand, limits the initial rows and never renders metadata', async () => {
  const items = Array.from({ length: 105 }, (_, i) => ({
    name: 'image-' + i, id: String(i), sizeBytes: 1048576, labels: ['secret'], mountpoint: '/private/path'
  }));
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json({ systemId: 'node', kind: 'images', items }))
    .mockResolvedValueOnce(Response.json({ systemId: 'node', kind: 'images', items: [] }));
  vi.stubGlobal('fetch', fetcher);
  render(inventory());
  fireEvent.click(screen.getByText(/Docker inventory/));
  await screen.findByText('image-99');
  expect(screen.getAllByRole('listitem')).toHaveLength(100);
  expect(screen.queryByText(/secret|private/)).toBeNull();
  expect(fetcher).toHaveBeenCalledTimes(1);
  expect(fetcher.mock.calls[0][0]).toBe('/api/v1/systems/node/docker/inventory/images');
  expect(fetcher.mock.calls[0][1].headers['X-System-Id']).toBe('node');
  fireEvent.click(screen.getByText(/Show more/));
  expect(screen.getAllByRole('listitem')).toHaveLength(105);
  fireEvent.click(screen.getByText('Refresh'));
  await screen.findByText(/No items found/);
  expect(fetcher).toHaveBeenCalledTimes(2);
});

it('ignores late responses and treats a wrong target as an error, not an empty list', async () => {
  let resolve!: (response: Response) => void;
  const fetcher = vi.fn().mockReturnValueOnce(new Promise<Response>(done => { resolve = done; }))
    .mockResolvedValueOnce(Response.json({ systemId: 'node', kind: 'volumes', items: [{ id: 'v', name: 'db', driver: 'local' }] }))
    .mockResolvedValueOnce(Response.json({ systemId: 'other', kind: 'networks', items: [] }));
  vi.stubGlobal('fetch', fetcher);
  render(inventory());
  fireEvent.click(screen.getByText(/Docker inventory/));
  await waitFor(() => expect(fetcher).toHaveBeenCalledOnce());
  fireEvent.click(screen.getByRole('tab', { name: 'Volumes' }));
  await screen.findByText('db');
  expect(fetcher.mock.calls[0][1].signal.aborted).toBe(true);
  await act(async () => resolve(Response.json({ systemId: 'node', kind: 'images', items: [{ id: 'x', name: 'old' }] })));
  expect(screen.queryByText('old')).toBeNull();
  expect(screen.getByText('db')).toBeInTheDocument();
  fireEvent.click(screen.getByRole('tab', { name: 'Networks' }));
  await screen.findByText(/Could not verify the inventory/);
  expect(screen.queryByText(/No items found/)).toBeNull();
});

const writable = { ...caps, actions: ['docker.read', 'docker.manage', 'docker.assets'] };

it('requires exact volume name and separate loss acknowledgement, then refreshes the same target', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json({ systemId: 'node', kind: 'images', items: [] }))
    .mockResolvedValueOnce(Response.json({ systemId: 'node', kind: 'volumes', items: [{ id: 'db', name: 'db', driver: 'local' }] }))
    .mockResolvedValueOnce(new Response(null, { status: 204 }))
    .mockResolvedValueOnce(Response.json({ systemId: 'node', kind: 'volumes', items: [] }));
  vi.stubGlobal('fetch', fetcher);
  render(inventory(true, writable));
  fireEvent.click(screen.getByText(/Docker inventory/));
  await screen.findByText('Pull image');
  fireEvent.click(screen.getByRole('tab', { name: 'Volumes' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Remove' }));
  const remove = screen.getByRole('button', { name: 'Remove' });
  const input = screen.getByRole('textbox');
  fireEvent.change(input, { target: { value: 'DB' } });
  expect(remove).toBeDisabled();
  fireEvent.change(input, { target: { value: 'db' } });
  expect(remove).toBeDisabled();
  fireEvent.click(screen.getByRole('checkbox'));
  fireEvent.click(remove);
  await screen.findByText('Docker confirmed the change.');
  const [url, options] = fetcher.mock.calls[2];
  expect(url).toBe('/api/v1/systems/node/docker/inventory/volumes');
  expect(options.headers['X-System-Id']).toBe('node');
  expect(JSON.parse(options.body)).toEqual({ kind: 'volumes', operation: 'delete', target: 'db', confirmation: 'db', acceptDataLoss: true });
  expect(fetcher.mock.calls[3][0]).toBe(url);
});

it('will not submit a form after switching systems', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json({ systemId: 'node', kind: 'images', items: [] }));
  vi.stubGlobal('fetch', fetcher);
  render(inventory(true, writable));
  fireEvent.click(screen.getByText(/Docker inventory/));
  fireEvent.click(await screen.findByText('Pull image'));
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'nginx:alpine' } });
  setActiveSystem('other');
  fireEvent.click(screen.getByRole('button', { name: 'Pull image' }));
  expect(fetcher).toHaveBeenCalledOnce();
});
