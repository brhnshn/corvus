import { useEffect, useState } from 'react';
import { systemsApi } from '../api/systems';
import type { SystemStatus } from '../types/systems';
import {
  readActiveSystem,
  DEFAULT_SYSTEM_ID,
  ACTIVE_SYSTEM_CHANGED_EVENT,
} from './activeSystemStore';

const POLL_INTERVAL_MS = 30000;
const REQUEST_TIMEOUT_MS = 15000;

const readActiveSystemId = (): string => readActiveSystem().id;

/**
 * Seçili düğümün canlı bağlantı durumunu döner (online/offline/...).
 * Durum henüz bilinmiyorsa null döner; arayüz bu durumda nötr gösterim yapmalı.
 */
export function useActiveSystemStatus(): SystemStatus | null {
  const [status, setStatus] = useState<SystemStatus | null>(null);

  useEffect(() => {
    let generation = 0;
    let timeout: ReturnType<typeof setTimeout> | undefined;

    const load = async () => {
      const request = ++generation;
      const activeId = readActiveSystemId();
      clearTimeout(timeout);
      timeout = setTimeout(() => {
        if (request !== generation) return;
        generation++;
        setStatus(null);
      }, REQUEST_TIMEOUT_MS);
      try {
        const systems = await systemsApi.getSystems();
        if (request !== generation || activeId !== readActiveSystemId()) return;
        const found = systems.find((s) => s.id === activeId);
        // Envanter yalnız durum bildirir. İşlem hedefini sadece kullanıcı seçebilir.
        setStatus(found?.status ?? (activeId === DEFAULT_SYSTEM_ID ? null : 'offline'));
      } catch {
        if (request === generation && activeId === readActiveSystemId()) setStatus(null);
      } finally {
        if (request === generation) clearTimeout(timeout);
      }
    };

    load();
    const interval = setInterval(() => {
      if (!document.hidden) load();
    }, POLL_INTERVAL_MS);

    const handleSystemChange = () => {
      setStatus(null);
      load();
    };
    window.addEventListener(ACTIVE_SYSTEM_CHANGED_EVENT, handleSystemChange);

    return () => {
      generation++;
      clearTimeout(timeout);
      clearInterval(interval);
      window.removeEventListener(ACTIVE_SYSTEM_CHANGED_EVENT, handleSystemChange);
    };
  }, []);

  return status;
}

/** Düğüm durumunu StatusDot değerine çevirir. */
export const systemStatusToDot = (status: SystemStatus | null): 'up' | 'warn' | 'down' | 'muted' => {
  if (status === 'online') return 'up';
  if (status === 'degraded') return 'warn';
  if (status === 'offline') return 'down';
  return 'muted';
};
