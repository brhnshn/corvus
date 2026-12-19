import { fetchJson } from './http';
import type { SystemdUnitDto, SystemdLogsDto } from '../types';

export const systemdApi = {
  getUnits: (systemId?: string): Promise<SystemdUnitDto[]> => {
    const url = systemId && systemId !== 'local'
      ? `/v1/systems/${encodeURIComponent(systemId)}/systemd`
      : '/v1/systems/systemd';
    return fetchJson<SystemdUnitDto[]>(url);
  },

  controlUnit: (
    unitName: string,
    action: 'start' | 'stop' | 'restart',
    systemId?: string
  ): Promise<{ success: boolean; message?: string }> => {
    const url = systemId && systemId !== 'local'
      ? `/v1/systems/${encodeURIComponent(systemId)}/systemd/${encodeURIComponent(unitName)}/action`
      : `/v1/systems/systemd/${encodeURIComponent(unitName)}/action`;
    return fetchJson<{ success: boolean; message?: string }>(url, {
      method: 'POST',
      body: JSON.stringify({ action })
    });
  },

  readJournal: async (unit: string, lines: number, systemId: string, cursor: string | undefined,
    signal: AbortSignal): Promise<(SystemdLogsDto & { cursor?: string }) | null> => {
    const query = new URLSearchParams({ lines: String(lines) });
    if (cursor) query.set('cursor', cursor);
    const url = `/api/v1/systems/${encodeURIComponent(systemId)}/systemd/${encodeURIComponent(unit)}/logs/live?${query}`;
    const res = await fetch(url, { credentials: 'include', cache: 'no-store', signal,
      headers: { 'X-System-Id': systemId === 'local' ? 'local-host' : systemId } });
    if (res.status === 501) return null;
    if (res.status === 401) window.dispatchEvent(new CustomEvent('corvus_unauthorized'));
    if (!res.ok) throw new Error(`Journal HTTP ${res.status}`);
    const page = await res.json();
    if (page.unit !== unit || !Array.isArray(page.logs) || page.logs.length > lines ||
        !page.logs.every((line: unknown) => typeof line === 'string') ||
        (page.logs.length
          ? typeof page.cursor !== 'string' || !page.cursor || page.cursor === cursor
          : (page.cursor ?? undefined) !== cursor)) throw new Error('Invalid journal page');
    return page;
  },

  getLogs: (
    unitName: string,
    lines: number = 100,
    systemId?: string
  ): Promise<SystemdLogsDto> => {
    const url = systemId && systemId !== 'local'
      ? `/v1/systems/${encodeURIComponent(systemId)}/systemd/${encodeURIComponent(unitName)}/logs?lines=${lines}`
      : `/v1/systems/systemd/${encodeURIComponent(unitName)}/logs?lines=${lines}`;
    return fetchJson<SystemdLogsDto>(url);
  }
};
