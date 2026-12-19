import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { BackupsPage } from '../pages/Backups';
import { CapabilityContext, accessFor } from '../hooks/useCapabilities';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { I18nProvider } from '../i18n';

const ui = (admin: boolean) => <I18nProvider initialLanguage="en">
  <CapabilityContext.Provider value={accessFor(null, admin)}><BackupsPage /></CapabilityContext.Provider>
</I18nProvider>;

afterEach(() => { cleanup(); vi.unstubAllGlobals(); localStorage.clear(); });

it('never loads backup data for remote targets or viewers', () => {
  const fetcher = vi.fn();
  vi.stubGlobal('fetch', fetcher);
  setActiveSystem('node');
  render(ui(true));
  cleanup();
  setActiveSystem('local-host');
  render(ui(false));
  expect(fetcher).not.toHaveBeenCalled();
});

it('requires explicit confirmation and loss acknowledgement before scheduling restore', async () => {
  setActiveSystem('local-host');
  const item = { id: 'b-test', createdUtc: new Date().toISOString(), sha256: 'abc', bytes: 1024 };
  const data = { enabled: true, policy: { intervalHours: 0, keep: 7 }, items: [item] };
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(data)).mockResolvedValueOnce(Response.json({ ...data, pending: item.id }));
  vi.stubGlobal('fetch', fetcher);
  render(ui(true));
  fireEvent.click(await screen.findByRole('button', { name: 'Restore' }));
  const stage = screen.getByRole('button', { name: 'Restore at next restart' });
  expect(stage).toBeDisabled();
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'RESTORE b-test' } });
  expect(stage).toBeDisabled();
  fireEvent.click(screen.getByRole('checkbox'));
  fireEvent.click(stage);
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2));
  expect(fetcher.mock.calls[1][0]).toBe('/api/v1/backups/b-test/restore');
  expect(fetcher.mock.calls[1][1].headers['X-System-Id']).toBe('local-host');
  expect(await screen.findByText(/Restore queued/)).toBeInTheDocument();
});
