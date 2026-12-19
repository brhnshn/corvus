import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, renderHook } from '@testing-library/react';
import { I18nProvider } from '../i18n';
import { useSetupGate } from '../hooks/useSetupGate';
import SetupWizard from '../pages/Setup';

afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

const policy = { docker: false, files: false, terminal: false, systemd: false };
const initial = { needsClaim:false, inProgress:true, revision:1, step:2, policy };
const checks = { ...policy, docker:true, database:true, systemId:'local-host', version:'2.0', serverTime:'2026-12-19T12:00:00Z' };
const owner = { authEnabled:true, isAuthenticated:true, username:'owner', hasUsers:true, registrationEnabled:false, role:'admin' };

function show(state = initial) {
  const refresh = vi.fn();
  const fetcher = vi.fn(async (url: string, init: RequestInit) => {
    if (url.endsWith('/checks')) return Response.json(checks);
    if (url.endsWith('/claim') || url.endsWith('/login')) return Response.json({ success:true });
    if (url.endsWith('/policy')) {
      const body = JSON.parse(String(init.body));
      return Response.json({ ...state, ...body, revision:body.revision + 1 });
    }
    return Response.json([]);
  });
  vi.stubGlobal('fetch', fetcher);
  render(<I18nProvider initialLanguage="en"><SetupWizard initial={state} close={vi.fn()} refresh={refresh} /></I18nProvider>);
  return { refresh, fetcher };
}

it('consumes the code only in the claim and signs in before re-reading auth state', async () => {
  const { refresh, fetcher } = show({ ...initial, needsClaim:true, step:1 });
  expect(fetcher).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name:'Start setup' }));
  fireEvent.change(await screen.findByLabelText(/Administrator name/), { target:{ value:'owner' } });
  fireEvent.change(screen.getByLabelText(/Password/), { target:{ value:'example-test' } });
  fireEvent.change(screen.getByLabelText(/One-time code/), { target:{ value:'fixture' } });
  fireEvent.click(screen.getByText('Create account'));
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(fetcher.mock.calls.map(([url]) => url)).toEqual(['/api/setup/claim','/api/auth/login']);
  expect(JSON.parse(String(fetcher.mock.calls[1][1].body))).not.toHaveProperty('code');
});

it('persists each step with a revision and skips MCP without issuing any grant', async () => {
  const { fetcher } = show();
  await screen.findByText(/local-host/);
  fireEvent.click(screen.getByText('Continue'));
  expect(await screen.findByRole('checkbox', { name:'Host terminal' })).toBeDisabled();
  expect(screen.getByRole('checkbox', { name:'Docker management' })).not.toBeChecked();
  fireEvent.click(screen.getByText('Apply and continue'));
  await screen.findByText(/Start with memory_read/);
  fireEvent.click(screen.getByRole('button', { name:'Review setup' }));
  await screen.findByText('Open dashboard');
  const writes = fetcher.mock.calls.filter(([, opts]) => opts.method === 'POST' || opts.method === 'PUT');
  expect(writes.map(([url,opts]) => [url, JSON.parse(String(opts.body))])).toEqual(
    [3,4,5].map(step => ['/api/setup/policy', { revision:step-2, step, policy }]));
});

it('requires confirmation before disabling management on a configured Hub', async () => {
  show({ ...initial, inProgress:false, policy:{ ...policy, docker:true } });
  await screen.findByText(/local-host/);
  fireEvent.click(screen.getByText('Continue'));
  fireEvent.click(await screen.findByRole('checkbox', { name:'Docker management' }));
  expect(screen.getByText('Apply and continue')).toBeDisabled();
  fireEvent.click(screen.getByLabelText(/revokes all MCP connections/));
  expect(screen.getByText('Apply and continue')).toBeEnabled();
});

it('keeps legacy accounts out of setup and does not probe public pages', async () => {
  const request = vi.fn(async () => new Response(null, { status:404 }));
  vi.stubGlobal('fetch', request);
  const { result, rerender } = renderHook(page => useSetupGate(owner, page), { initialProps:true });
  expect(request).not.toHaveBeenCalled();
  rerender(false);
  await waitFor(() => expect(result.current.loading).toBe(false));
  expect(result.current.wizard).toBeNull();
  expect(result.current.revisit).toBeNull();
});

it('keeps draft permissions when returning to checks and never enables unavailable permissions', async () => {
  show();
  await screen.findByText(/local-host/);
  fireEvent.click(screen.getByText('Continue'));
  fireEvent.click(await screen.findByRole('checkbox', { name:'Docker management' }));
  fireEvent.click(screen.getByText('Back'));
  await screen.findByText('Continue');
  await waitFor(() => expect(screen.getByText('Continue')).toBeEnabled());
  fireEvent.click(screen.getByText('Continue'));
  expect(await screen.findByRole('checkbox', { name:'Docker management' })).toBeChecked();
  expect(screen.getByRole('checkbox', { name:'Host terminal' })).toBeDisabled();
});

it('shows saved permissions even if the service is unavailable on resume', async () => {
  show({ ...initial, step:5, revision:4, policy:{ ...policy, terminal:true } });
  await screen.findByText(/local-host/);
  expect(screen.getByText('Host terminal').closest('.setup-item')).toHaveTextContent('Enabled');
  expect(screen.getByText('Host terminal').closest('.setup-item')).toHaveTextContent('Unavailable');
  expect(screen.queryByText('Start setup')).not.toBeInTheDocument();
});
