import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { FilesPage } from '../pages/Files';
import { CapabilityContext, accessFor } from '../hooks/useCapabilities';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { I18nProvider } from '../i18n';

const page = { systemId: 'node', entries: [{ name: 'notes', size: 1, revision: 'a-1', directory: false }] };
function show(admin = true) {
  render(<I18nProvider initialLanguage="en"><CapabilityContext.Provider value={accessFor(null, admin)}>
    <FilesPage />
  </CapabilityContext.Provider></I18nProvider>);
}
beforeEach(() => setActiveSystem('node'));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); localStorage.clear(); });

it('does not request files as a viewer', () => {
  const fetcher = vi.fn();
  vi.stubGlobal('fetch', fetcher);
  show(false);
  expect(fetcher).not.toHaveBeenCalled();
});

it('saves only against the selected target and revision, retaining unsaved text on conflict', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(page))
    .mockResolvedValueOnce(Response.json({ systemId: 'node', data: btoa('A'), entries: [] }))
    .mockResolvedValueOnce(new Response('', { status: 409 }));
  vi.stubGlobal('fetch', fetcher);
  show();
  fireEvent.click(await screen.findByText('Edit'));
  const input = await screen.findByLabelText('Content');
  fireEvent.change(input, { target: { value: 'B' } });
  fireEvent.click(screen.getByText('Confirm'));
  await screen.findByText(/Operation unconfirmed/);
  expect(input).toHaveValue('B');
  const [url, options] = fetcher.mock.calls[2];
  expect(url).toBe('/api/v1/systems/node/files');
  expect(options.headers['X-System-Id']).toBe('node');
  expect(JSON.parse(options.body)).toEqual({ directory: '', operation: 'save', name: 'notes', revision: 'a-1', data: btoa('B') });
});

it('drops pending deletion on target changes and rejects stale replies', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(page)).mockResolvedValueOnce(Response.json(page));
  vi.stubGlobal('fetch', fetcher);
  show();
  fireEvent.click(await screen.findByLabelText('Delete notes'));
  expect(fetcher).toHaveBeenCalledOnce();
  act(() => setActiveSystem('other'));
  await waitFor(() => expect(screen.queryByText('Confirm')).toBeNull());
  await screen.findByText(/Cannot open/);
  expect(fetcher.mock.calls[0][1].signal.aborted).toBe(true);
});
