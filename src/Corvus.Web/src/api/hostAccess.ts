import { fetchJson } from './http';
import type { Capabilities } from '../hooks/useCapabilities';

export async function checkLocalHost(signal: AbortSignal) {
  const systemId = 'local-host';
  const base = '/v1/systems/' + systemId;
  const options = { headers: { 'X-System-Id': systemId }, signal, cache: 'no-store' } as const;
  const [shell, caps, files] = await Promise.allSettled([
    fetchJson<{ enabled: boolean }>(base + '/shell/status', options),
    fetchJson<Capabilities>(base + '/capabilities', options),
    fetchJson<{ systemId: string; entries: unknown[] }>(base + '/files', {
      ...options, method: 'POST', body: JSON.stringify({ directory: '', operation: 'list' }),
    }),
  ]);
  return {
    shell: shell.status === 'fulfilled' && shell.value?.enabled === true,
    systemd: caps.status === 'fulfilled' && caps.value?.systemId === systemId && caps.value.systemd === true,
    files: files.status === 'fulfilled' && files.value?.systemId === systemId && Array.isArray(files.value.entries),
  };
}
