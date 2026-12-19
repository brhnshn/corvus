import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { fetchJson } from '../../api/http';
import { useLoadEffect } from '../../hooks/useLoadEffect';

const codes = ['recognized', 'external', 'multiple_files', 'inconsistent', 'unavailable', 'missing_metadata', 'unsupported'] as const;
export interface Project {
  name: string;
  containers: number;
  status: typeof codes[number];
}

export function projectCanOpen(projects: Project[] | null | undefined, name: string, local: boolean) {
  const status = projects?.find(project => project.name === name)?.status;
  return status === 'recognized' || (local && status === 'missing_metadata');
}

export function useComposeInventory(systemId: string, enabled: boolean) {
  // A re-opened view must verify the same target again before displaying files.
  const scope = useMemo(() => ({ systemId, enabled }), [systemId, enabled]);
  const [snapshot, setSnapshot] = useState<{ scope: typeof scope; projects: Project[] | null }>();
  const request = useRef<AbortController | null>(null);
  const load = useCallback(async () => {
    if (!enabled) return;
    request.current?.abort();
    const controller = new AbortController();
    request.current = controller;
    const timer = window.setTimeout(() => controller.abort(), 25000);
    try {
      const data = await fetchJson<{ systemId: string; projects: Project[] }>(
        `/v1/compose/projects/inventory?systemId=${encodeURIComponent(systemId)}`,
        { signal: controller.signal, cache: 'no-store', headers: { 'X-System-Id': systemId } }
      );
      if (data.systemId !== systemId || !Array.isArray(data.projects) ||
        data.projects.some(p => typeof p.name !== 'string' || !Number.isInteger(p.containers) || p.containers < 1 || !codes.includes(p.status)))
        throw new Error('Invalid inventory');
      if (request.current === controller) setSnapshot({ scope, projects: data.projects });
    } catch {
      if (request.current === controller) setSnapshot({ scope, projects: null });
    } finally {
      window.clearTimeout(timer);
    }
  }, [systemId, enabled, scope]);
  useLoadEffect(load, enabled);
  useEffect(() => {
    return () => {
      request.current?.abort();
      request.current = null;
    };
  }, [load]);
  return { projects: enabled && snapshot?.scope === scope ? snapshot.projects : undefined, refreshInventory: load };
}
