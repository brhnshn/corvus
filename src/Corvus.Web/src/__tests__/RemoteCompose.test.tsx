import { act, renderHook, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { useComposeConfig } from '../pages/Containers/useComposeConfig';

vi.mock('../i18n', () => {
  const t = (key: string) => key;
  return { useI18n: () => ({ t }) };
});
vi.mock('../components/ui/ToastContext', () => ({
  useToast: () => ({ info: vi.fn(), success: vi.fn(), error: vi.fn() })
}));

afterEach(() => {
  vi.unstubAllGlobals();
  localStorage.clear();
});

it('binds the editor and revision to A and stops before deploy when the active target changes', async () => {
  setActiveSystem('a');
  const fetcher = vi.fn(async (_path: string, options: RequestInit) => {
    if (options.method === 'PUT') {
      setActiveSystem('b');
      return Response.json({ success: true, revision: 'a:new' });
    }
    return Response.json({ projectName: 'lab', exists: true, content: 'services: {}', revision: 'a:old' });
  });
  vi.stubGlobal('fetch', fetcher);
  const { result } = renderHook(() => useComposeConfig({
    projectName: 'lab', systemId: 'a', isAdmin: true, isOpen: true
  }));
  await waitFor(() => expect(result.current.composeData?.revision).toBe('a:old'));
  await act(async () => { await result.current.handleDeploy(); });
  expect(fetcher).toHaveBeenCalledTimes(2);
  for (const [path, options] of fetcher.mock.calls) {
    expect(path).toBe('/api/compose/lab/file');
    expect(options.headers).toMatchObject({ 'X-System-Id': 'a' });
  }
  expect(JSON.parse(fetcher.mock.calls[1][1].body as string).expectedRevision).toBe('a:old');
});
