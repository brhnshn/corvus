import { render, screen, cleanup } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { I18nProvider } from '../i18n';
import { HostAccess } from '../pages/Settings/mcp/HostAccess';

afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it('checks the selected local target independently and does not grant access', async () => {
  const fetcher = vi.fn(async (url: string, options: RequestInit) => {
    expect(new Headers(options.headers).get('X-System-Id')).toBe('local-host');
    if (url.endsWith('/shell/status')) return Response.json({ enabled: true });
    if (url.endsWith('/capabilities')) return Response.json({ systemId: 'other', systemd: true });
    return Response.json({ systemId: 'local-host', entries: [] });
  });
  vi.stubGlobal('fetch', fetcher);
  render(<I18nProvider initialLanguage="en"><HostAccess /></I18nProvider>);
  expect(await screen.findByText('Profile configured')).toBeInTheDocument();
  expect(screen.getByText('Not verified')).toBeInTheDocument();
  expect(screen.getByText('Available')).toBeInTheDocument();
  expect(fetcher).toHaveBeenCalledTimes(3);
  expect(fetcher.mock.calls.filter(([, o]) => o.method === 'POST').map(([, o]) => JSON.parse(String(o.body))))
    .toEqual([{ operation: 'list', directory: '' }]);
});
