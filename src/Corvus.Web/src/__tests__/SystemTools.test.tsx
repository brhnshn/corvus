import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SystemTools } from '../pages/SystemTools';
import { CapabilityContext, accessFor } from '../hooks/useCapabilities';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { I18nProvider } from '../i18n';

const data = {
  systemId: 'node', partial: false, disks: [], jobs: [],
  processes: [{ name: 'worker', user: 'app', pid: 42, cpu: 12, ram: 4096, identity: 'boot-42' }],
};

function show(admin = true) {
  render(<I18nProvider initialLanguage="en"><CapabilityContext.Provider value={accessFor(null, admin)}>
    <SystemTools />
  </CapabilityContext.Provider></I18nProvider>);
}

beforeEach(() => setActiveSystem('node'));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); localStorage.clear(); });

it('avoids requests without admin access', () => {
  const fetcher = vi.fn();
  vi.stubGlobal('fetch', fetcher);
  show(false);
  expect(fetcher).not.toHaveBeenCalled();
});

it('filters and submits only after explicit confirmation to the selected system', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(data))
    .mockResolvedValueOnce(Response.json({ success: true })).mockResolvedValueOnce(Response.json(data));
  vi.stubGlobal('fetch', fetcher);
  show();
  await screen.findByText('worker');
  expect(fetcher.mock.calls[0][0]).toBe('/api/v1/systems/node/tools/processes');
  fireEvent.change(screen.getByLabelText('Search'), { target: { value: 'missing' } });
  expect(screen.queryByText('worker')).toBeNull();
  fireEvent.change(screen.getByLabelText('Search'), { target: { value: 'app' } });
  fireEvent.click(screen.getByText('TERM'));
  expect(screen.getByText('Confirm')).toBeDisabled();
  fireEvent.change(screen.getByLabelText('To confirm, type'), { target: { value: 'TERM 42' } });
  fireEvent.click(screen.getByText('Confirm'));
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(3));
  const [url, options] = fetcher.mock.calls[1];
  expect(url).toBe('/api/v1/systems/node/tools/control');
  expect(options.headers['X-System-Id']).toBe('node');
  expect(JSON.parse(options.body)).toEqual({ action: 'TERM', target: '42', identity: 'boot-42', confirmation: 'TERM 42' });
});

it('drops confirmation and rejects stale inventory when the target changes', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(data)).mockResolvedValueOnce(Response.json(data));
  vi.stubGlobal('fetch', fetcher);
  show();
  fireEvent.click(await screen.findByText('TERM'));
  act(() => setActiveSystem('other'));
  await screen.findByText(/Could not read this system/);
  expect(screen.queryByText('Confirm')).toBeNull();
  expect(screen.queryByText('worker')).toBeNull();
  expect(fetcher.mock.calls[0][1].signal.aborted).toBe(true);
});
