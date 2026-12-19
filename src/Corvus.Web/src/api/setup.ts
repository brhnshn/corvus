import { fetchJson } from './http';

export const accessKeys = ['docker', 'systemd', 'terminal', 'files'] as const;
export type Policy = Record<(typeof accessKeys)[number], boolean>;
export interface SetupStatus {
  needsClaim: boolean;
  inProgress: boolean;
  step: number;
  revision: number;
  policy: Policy | null;
}
export interface Checks extends Policy {
  database: boolean;
  systemId: string;
  version: string;
  serverTime: string;
}
export interface Claim { username: string; password: string; code: string }

const local = { headers: { 'X-System-Id': 'local-host' }, cache: 'no-store' } as const;
export const setup = {
  async status(signal: AbortSignal): Promise<SetupStatus | null> {
    const response = await fetch('/api/setup/status', { ...local, signal, credentials: 'include' });
    if (response.status === 404) return null;
    if (!response.ok) throw new Error('setup_status');
    const data: SetupStatus = await response.json();
    if (typeof data?.needsClaim !== 'boolean') throw new Error('setup_status');
    return data;
  },
  claim: (claim: Claim) => fetchJson<{ success: boolean }>('/setup/claim',
    { ...local, method: 'POST', body: JSON.stringify(claim) }),
  async checks(signal: AbortSignal) {
    const checks = await fetchJson<Checks>('/setup/checks', { ...local, signal });
    if (checks.systemId !== 'local-host') throw new Error('setup_target');
    return checks;
  },
  update: (revision: number, step: number, policy: Policy) => fetchJson<SetupStatus>('/setup/policy',
    { ...local, method: 'PUT', body: JSON.stringify({ revision, step, policy }) }),
  complete: (revision: number) => fetchJson<SetupStatus>('/setup/complete',
    { ...local, method: 'POST', body: JSON.stringify({ revision }) }),
};
