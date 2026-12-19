import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { AutomationsPage } from '../pages/Automations';
import { CapabilityContext, accessFor } from '../hooks/useCapabilities';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { I18nProvider } from '../i18n';

const container = 'a'.repeat(64);
const task = { id: 'abc', enabled: false, revision: 3, owner: 'me',
  spec: { containerId: container, action: 'restart', intervalMinutes: 60, dailyMinute: -1 } };
const data = { systemId: 'node', online: true, targets: [{ id: container, name: 'app' }], tasks: [task], runs: [] };

function show(admin = true) {
  render(<I18nProvider initialLanguage="en"><CapabilityContext.Provider value={accessFor(null, admin)}>
    <AutomationsPage />
  </CapabilityContext.Provider></I18nProvider>);
}

beforeEach(() => setActiveSystem('node'));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); localStorage.clear(); });

it('does not load automations for viewers', () => {
  const fetcher = vi.fn();
  vi.stubGlobal('fetch', fetcher);
  show(false);
  expect(fetcher).not.toHaveBeenCalled();
});

it('requires confirmation for an immediate run and sends revision plus selected target', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(data)).mockResolvedValueOnce(Response.json({ outcome: 'success' }))
    .mockResolvedValueOnce(Response.json(data));
  vi.stubGlobal('fetch', fetcher);
  show();
  fireEvent.click(await screen.findByText('Run now'));
  expect(fetcher).toHaveBeenCalledOnce();
  fireEvent.click(screen.getByText('Confirm'));
  await screen.findByText('Succeeded');
  const [url, options] = fetcher.mock.calls[1];
  expect(url).toBe('/api/v1/systems/node/automations/abc/run');
  expect(options.headers['X-System-Id']).toBe('node');
  expect(JSON.parse(options.body)).toEqual({ revision: 3, confirmation: 'run abc' });
});

it('creates a disabled daily UTC task with a fixed target', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json({ ...data, tasks: [] }))
    .mockResolvedValueOnce(Response.json({ success: true })).mockResolvedValueOnce(Response.json(data));
  vi.stubGlobal('fetch', fetcher);
  show();
  await screen.findByText('Save disabled');
  const selects = screen.getAllByRole('combobox');
  fireEvent.change(selects[0], { target: { value: container } });
  fireEvent.change(selects[2], { target: { value: 'daily' } });
  fireEvent.click(screen.getByText('Save disabled'));
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(3));
  expect(JSON.parse(fetcher.mock.calls[1][1].body)).toEqual({
    containerId: container, action: 'start', intervalMinutes: 0, dailyMinute: 180,
  });
});

it('removes pending confirmation after target switch and disables offline launches', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(data))
    .mockResolvedValueOnce(Response.json({ ...data, systemId: 'other', online: false, targets: [] }));
  vi.stubGlobal('fetch', fetcher);
  show();
  fireEvent.click(await screen.findByText('Enable'));
  act(() => setActiveSystem('other'));
  await screen.findByText(/Target unavailable/);
  expect(screen.queryByText('Confirm')).toBeNull();
  expect(screen.getByText('Run now')).toBeDisabled();
  expect(screen.getByText('Enable')).toBeDisabled();
  expect(screen.getByText('Delete')).toBeEnabled();
});
