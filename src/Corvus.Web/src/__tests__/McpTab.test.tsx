import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { McpTab } from '../pages/Settings/mcp/McpTab';
import { I18nProvider } from '../i18n';
import { initialGrant } from '../utils/mcp';

afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

const connection = { ...initialGrant(), id: 'one', owner: 'alex', name: 'Reader', revision: 7, systemIds: ['node'],
  permissions: [{ operation: 'memory_read', systemId: 'node', approval: false, resourceId: '' }] };

function show(existing = false, language: 'en' | 'tr' = 'en', onEditing?: (value:boolean) => void) {
  const fetcher = vi.fn(async (url: string, options: RequestInit) => {
    if (options.method) return Response.json({ connection, token: 'fake-secret' });
    if (url.endsWith('/catalog')) return Response.json([
      { id: 'memory_read', readOnly: true, targeted: true },
      { id: 'terminal', mandatoryApproval: true, targeted: true, highRisk: true },
      { id: 'container_restart', targeted: true, resourceScoped: true },
      { id: 'users_list', targeted: false },
      { id: 'local_action', targeted: true, localOnly: true },
      { id: 'remote_action', targeted: true, remoteOnly: true },
    ]);
    if (url.endsWith('/systems')) return Response.json([{ id: 'node', name: 'Test' }]);
    if (existing && url.endsWith('/connections')) return Response.json([connection]);
    if (existing && url.endsWith('/approvals')) return Response.json([{ id: 'pending', connectionId: 'one',
      operation: 'container_restart', digest: 'hash', preview: 'web', expiresAt: connection.expiresAt }]);
    return Response.json([]);
  });
  vi.stubGlobal('fetch', fetcher);
  render(<I18nProvider initialLanguage={language}><McpTab onEditing={onEditing} /></I18nProvider>);
  return fetcher;
}

it('starts empty and issues only scoped RAM access with a masked one-time token', async () => {
  const fetcher = show();
  fireEvent.click(await screen.findByText('New connection'));
  expect(screen.getByLabelText(/Full access/)).not.toBeChecked();
  expect(screen.getByLabelText(/Test · node/)).not.toBeChecked();
  expect(screen.getByText('Create token')).toBeDisabled();
  fireEvent.change(screen.getByLabelText('Application name'), { target: { value: 'Reader' } });
  fireEvent.click(screen.getByLabelText(/Test · node/));
  expect(screen.queryByLabelText('users_list')).toBeNull();
  expect(screen.queryByLabelText('local_action')).toBeNull();
  expect(screen.getByLabelText('remote_action')).toBeVisible();
  fireEvent.change(screen.getByLabelText('memory_read'), { target: { value: 'allowed' } });
  fireEvent.click(screen.getByText('Create token'));
  const dialog = within(await screen.findByRole('dialog'));
  const post = fetcher.mock.calls.find(([, init]) => init.method === 'POST')!;
  expect(JSON.parse(String(post[1].body))).toEqual({ ...initialGrant(), expiresAt: expect.any(String),
    name: 'Reader', systemIds: ['node'], permissions: connection.permissions });
  expect(document.body.textContent).not.toContain('fake-secret');
  fireEvent.click(dialog.getByText('Show token'));
  expect(dialog.getByText('fake-secret')).toBeVisible();
  fireEvent.click(dialog.getByText('Close'));
  expect(document.body.textContent).not.toContain('fake-secret');
});

it('separates full access and future targets, enforcing mandatory approval', async () => {
  show();
  fireEvent.click(await screen.findByText('New connection'));
  fireEvent.click(screen.getByLabelText(/Test · node/));
  expect(within(screen.getByLabelText('terminal')).queryByText('Allow')).toBeNull();
  fireEvent.change(screen.getByLabelText('container_restart'), { target: { value: 'ask' } });
  expect(screen.getByLabelText(/Optional full container/)).toBeVisible();
  fireEvent.click(screen.getByLabelText(/Full access/));
  expect(screen.getByLabelText('Include future systems')).not.toBeChecked();
  expect(screen.getByLabelText('Include future actions')).not.toBeChecked();
  expect(screen.getByText(/Shell, file writes/)).toBeVisible();
});

it('submits a revision when rotating credentials', async () => {
  const fetcher = show(true);
  fireEvent.click(await screen.findByText('Edit access'));
  fireEvent.click(screen.getByText('Save'));
  await screen.findByRole('dialog');
  expect(fetcher).toHaveBeenCalledWith('/api/mcp/connections/one',
    expect.objectContaining({ method: 'PUT', body: expect.stringContaining('"revision":7') }));
});

it('reviews a request and confirms revocation', async () => {
  const fetcher = show(true);
  expect(await screen.findByText('web')).toBeVisible();
  fireEvent.click(screen.getByText('Approve once'));
  await waitFor(() => expect(screen.getByText('Revoke')).toBeEnabled());
  expect(fetcher).toHaveBeenCalledWith('/api/mcp/approvals/pending/approve', expect.objectContaining({ method: 'POST' }));
  fireEvent.click(screen.getByText('Revoke'));
  fireEvent.click(within(screen.getByRole('dialog')).getByText('Revoke'));
  expect(fetcher).toHaveBeenCalledWith('/api/mcp/connections/one', expect.objectContaining({ method: 'DELETE' }));
});

it('finds Turkish actions by localized name, ASCII query or operation ID', async () => {
  show(false, 'tr');
  fireEvent.click(await screen.findByText('Yeni bağlantı'));
  fireEvent.click(screen.getByLabelText(/Test · node/));
  const search = screen.getByRole('searchbox');
  for (const value of ['YENİDEN BAŞLAT', 'yeniden baslat', 'container_restart']) {
    fireEvent.change(search, { target: { value } });
    expect(screen.getByText('Konteyneri yeniden başlat')).toBeVisible();
    expect(screen.getByText('container_restart')).toBeVisible();
    expect(screen.queryByText('memory_read')).toBeNull();
  }
  fireEvent.change(search, { target: { value: 'bellek' } });
  expect(screen.getByLabelText(/RAM.*memory_read/)).toBeVisible();
});

it('requires a second confirmation for full access during setup and keeps future targets off', async () => {
  const fetcher = show(false, 'en', vi.fn());
  fireEvent.click(await screen.findByText('Full access'));
  fireEvent.change(screen.getByLabelText('Application name'), { target: { value:'Lab' } });
  expect(screen.getByText('Create token')).toBeDisabled();
  fireEvent.click(screen.getByLabelText(/I confirm full access/));
  fireEvent.click(screen.getByText('Create token'));
  await screen.findByRole('dialog');
  const post = fetcher.mock.calls.find(([url, init]) => url.endsWith('/mcp/connections') && init.method === 'POST')!;
  expect(JSON.parse(String(post[1].body))).toEqual({ ...initialGrant(), expiresAt:expect.any(String),
    name:'Lab', systemIds:['local-host'], fullAccess:true });
});

it('issues only local memory_read with the setup preset and keeps token view protected', async () => {
  const editing = vi.fn();
  const fetcher = show(false, 'en', editing);
  fireEvent.click(await screen.findByText('Memory only'));
  fireEvent.change(screen.getByLabelText('Application name'), { target: { value:'Lab' } });
  fireEvent.click(screen.getByText('Create token'));
  await screen.findByRole('dialog');
  expect(editing).toHaveBeenLastCalledWith(true);
  const post = fetcher.mock.calls.find(([url, init]) => url.endsWith('/mcp/connections') && init.method === 'POST')!;
  expect(JSON.parse(String(post[1].body))).toEqual({ ...initialGrant(), expiresAt:expect.any(String),
    name:'Lab', systemIds:['local-host'], permissions:[{ operation:'memory_read',systemId:'local-host',resourceId:'',approval:false }] });
});
