import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { fetchJson } from '../api/http';
import { useLoadEffect } from './useLoadEffect';

export type Feature = 'docker' | 'compose' | 'systemd' | 'journal';
type Action = 'docker.read' | 'docker.manage' | 'docker.terminal' | 'docker.resources' | 'docker.assets' | 'compose.files' | 'compose.manage'
  | 'systemd.read' | 'systemd.manage' | 'journal.read';
export interface Capabilities extends Record<Feature, boolean> {
  systemId: string;
  status: 'online' | 'offline' | 'upgrade_required' | 'unavailable';
  actions: string[];
}

interface Access {
  status: Capabilities['status'] | 'loading';
  allows: (action: Action) => boolean;
  admin: boolean;
}

export function accessFor(data: Capabilities | null, admin: boolean): Access {
  const status = data?.status ?? 'loading';
  const allows = (action: Action) => {
    if (status !== 'online' || !Array.isArray(data?.actions) || !data.actions.includes(action)) return false;
    if (!admin && action !== 'docker.read' && action !== 'systemd.read') return false;
    if ((action === 'docker.terminal' || action === 'docker.resources' || action === 'docker.assets') &&
      (!data.actions.includes('docker.manage') || !data.actions.includes('docker.read'))) return false;
    const feature = action === 'compose.files' ? 'docker' : action.split('.')[0] as Feature;
    return data[feature] === true;
  };
  return { status, allows, admin };
}

export const CapabilityContext = createContext(accessFor(null, false));
export const useAccess = () => useContext(CapabilityContext);

export function useCapabilities(systemId: string, admin: boolean, enabled: boolean) {
  // Scope by identity so switching A → B → A never reactivates earlier privileges.
  const key = useMemo(() => ({ systemId, admin, enabled }), [systemId, admin, enabled]);
  const [snapshot, setSnapshot] = useState<{ key: typeof key; data: Capabilities }>();
  const pending = useRef<AbortController | null>(null);
  const load = useCallback(async () => {
    if (!enabled || document.hidden) return;
    pending.current?.abort();
    const controller = new AbortController();
    pending.current = controller;
    const timer = window.setTimeout(() => controller.abort(), 15000);
    try {
      const data = await fetchJson<Capabilities>(
        `/v1/systems/${encodeURIComponent(systemId)}/capabilities`,
        { signal: controller.signal, cache: 'no-store', headers: { 'X-System-Id': systemId } }
      );
      if (data.systemId !== systemId || !['online', 'offline', 'upgrade_required', 'unavailable'].includes(data.status))
        throw new Error('Invalid capabilities');
      if (pending.current === controller) setSnapshot({ key, data });
    } catch {
      if (pending.current === controller) setSnapshot({ key, data: {
        systemId, status: 'unavailable', actions: [], docker: false, compose: false, systemd: false, journal: false
      } });
    } finally {
      window.clearTimeout(timer);
    }
  }, [key, systemId, enabled]);

  useLoadEffect(load, enabled);
  useEffect(() => {
    if (!enabled) return;
    const refresh = () => { if (!document.hidden) void load(); };
    const interval = window.setInterval(refresh, 30000);
    document.addEventListener('visibilitychange', refresh);
    return () => {
      window.clearInterval(interval);
      document.removeEventListener('visibilitychange', refresh);
      pending.current?.abort();
      pending.current = null;
    };
  }, [enabled, load]);

  return useMemo(() => accessFor(snapshot?.key === key ? snapshot.data : null, admin), [snapshot, key, admin]);
}
