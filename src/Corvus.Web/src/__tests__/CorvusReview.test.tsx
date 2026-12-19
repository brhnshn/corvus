import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react';
import { useSettingsPage } from '../pages/Settings/useSettingsPage';
import { ContainersPage } from '../pages/Containers';
import { useActiveSystem } from '../hooks/useActiveSystem';
import { setActiveSystem, ACTIVE_SYSTEM_ID_KEY, ACTIVE_SYSTEM_NAME_KEY } from '../hooks/activeSystemStore';
import { api, invalidateCache } from '../api/client';

vi.mock('@xterm/xterm', () => ({ Terminal: class {} }));
vi.mock('../i18n', () => {
  const t = (s: string) => s;
  return { useI18n: () => ({ t, language: 'tr' }) };
});
vi.mock('../components/ui/ToastContext', () => {
  const toast = { success: vi.fn(), error: vi.fn(), info: vi.fn() };
  return { useToast: () => toast };
});

let settings: Record<string, string>;
const requests: { url: string; system: string | null }[] = [];
beforeEach(() => {
  localStorage.clear();
  invalidateCache();
  settings = { registration_enabled: 'true', retention_days: '30' };
  requests.length = 0;
  vi.stubGlobal('fetch', async (url: string, init: RequestInit = {}) => {
    requests.push({ url, system: new Headers(init.headers).get('X-System-Id') });
    const body = JSON.parse(String(init.body ?? '{}'));
    if (url === '/api/auth/toggle-registration' && init.method === 'POST') {
      settings.registration_enabled = String(body.enabled);
    } else if (url === '/api/settings') {
      if (init.method === 'PUT') Object.assign(settings, body);
      else return Response.json(settings);
    } else if (url === '/api/containers/system-df') {
      return Response.json({ containers: [], images: [], volumes: [], buildCache: [] });
    } else if (url === '/api/containers' || url.includes('alert')) {
      return Response.json([]);
    }
    return Response.json({ success: true });
  });
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  invalidateCache();
  localStorage.clear();
});

for (const id of ['local-host', 'node-b']) {
  it('W01 Temizlik önizlemesi yalnız yerelde açılmalı · ' + id, async () => {
    setActiveSystem(id, id);
    render(<ContainersPage role="admin" isAdmin />);
    expect(screen.getByText(id)).toBeInTheDocument();
    const button = screen.queryByText('containers.systemPrune');
    if (button) await act(async () => { fireEvent.click(button); });
    const previews = requests.filter(r => r.url === '/api/containers/system-df');
    expect(previews.map(r => r.system)).toEqual(id === 'local-host' ? [id] : []);
  });
}

it('W02 Saklama süresini kaydetmek kapatılan kaydı yeniden açmamalı', async () => {
  const first = renderHook(useSettingsPage);
  await waitFor(() => expect(first.result.current.settings.registration_enabled).toBe('true'));
  await act(async () => { await first.result.current.handleToggleRegistration(); });
  expect(settings.registration_enabled).toBe('false');
  first.unmount();
  const second = renderHook(useSettingsPage);
  await waitFor(() => expect(second.result.current.settings.retention_days).toBe('30'));
  act(() => second.result.current.setSettings(s => ({ ...s, retention_days: '90' })));
  await act(async () => { await second.result.current.handleSave(); });
  expect(settings.retention_days).toBe('90');
  expect(settings.registration_enabled).toBe('false');
});

it('W03 Başka sekmedeki seçimden sonra görünüm ve istek aynı hedefi taşımalı', async () => {
  setActiveSystem('node-a', 'A');
  const view = renderHook(useActiveSystem);
  expect(view.result.current.systemId).toBe('node-a');
  act(() => {
    for (const [key, newValue] of [[ACTIVE_SYSTEM_ID_KEY, 'node-b'], [ACTIVE_SYSTEM_NAME_KEY, 'B']]) {
      const oldValue = localStorage.getItem(key);
      localStorage.setItem(key, newValue);
      window.dispatchEvent(new StorageEvent('storage', { key, oldValue, newValue, storageArea: localStorage }));
    }
  });
  await api.getContainers();
  const request = requests.find(r => r.url === '/api/containers');
  expect(request?.system).toBe(view.result.current.systemId);
});
