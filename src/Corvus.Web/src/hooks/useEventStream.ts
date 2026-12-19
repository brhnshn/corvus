import { useEffect } from 'react';
import { refreshVisibleData } from './useLoadEffect';
import { invalidateCache } from '../api/client';

export interface UseEventStreamProps {
  isStatusPath: boolean;
  authLoading: boolean;
  authEnabled?: boolean;
  isAuthenticated?: boolean;
}

// Server-Sent Events (SSE) — Canlı Veri Yayını Bağlantısı (Yüksek Dayanıklılık Mimarisi)
// Ağ kopsa bile asla pes etmez; backoff ile dener, internet geri geldiğinde veya
export function useEventStream({
  isStatusPath,
  authLoading,
  authEnabled,
  isAuthenticated,
}: UseEventStreamProps) {
  useEffect(() => {
    if (isStatusPath) return;
    if (authLoading) return;
    if (authEnabled === undefined || (authEnabled && !isAuthenticated)) return;

    let eventSource: EventSource | null = null;
    let retryCount = 0;
    let retryTimer: ReturnType<typeof setTimeout> | null = null;
    let isDisposed = false;

    let cursor: { epoch: string; sequence: number } | undefined;
    let resync: ReturnType<typeof setTimeout> | undefined;
    const reconcile = () => {
      if (resync !== undefined) return;
      // A slow reader may receive a burst after missing data. Fetch once,
      // after the queued events, instead of reloading for every replay.
      resync = setTimeout(() => {
        resync = undefined;
        invalidateCache();
        void refreshVisibleData().catch(err => console.warn('Event stream refresh failed', err));
      }, 100);
    };

    const connect = () => {
      if (isDisposed) return;
      if (eventSource) {
        eventSource.close();
        eventSource = null;
      }

      try {
        const source = new EventSource('/api/stream/events');
        eventSource = source;

        eventSource.onopen = () => {
          retryCount = 0; // Bağlantı başarılıysa sayacı sıfırla
        };

        eventSource.onmessage = (event) => {
          if (isDisposed || source !== eventSource) return;
          try {
            const parsed = JSON.parse(event.data);
            const eventType: string | undefined = parsed.eventType || parsed.type;
            const match = /^([^:]+):(\d+)$/.exec(event.lastEventId || '');
            if (match) {
              const epoch = match[1];
              const sequence = Number(match[2]);
              if (eventType === 'connected') {
                // The greeting is a high-water mark for the replay that follows.
                if (cursor ? epoch !== cursor.epoch || sequence !== cursor.sequence : sequence > 0) reconcile();
                cursor = { epoch, sequence };
                return;
              }
              if (cursor && epoch === cursor.epoch && sequence <= cursor.sequence) return;
              if (cursor && (epoch !== cursor.epoch || sequence > cursor.sequence + 1)) reconcile();
              cursor = { epoch, sequence };
              if (resync !== undefined) return;
            }
            if (eventType?.includes('container')) {
              invalidateCache('/containers');
              invalidateCache('/dashboard');
              const containerId = parsed.containerId || parsed.id || parsed.ContainerId;
              if (containerId) {
                invalidateCache(`/containers/${containerId}/inspect`);
              }
            } else if (eventType?.includes('service')) {
              invalidateCache('/services');
              invalidateCache('/dashboard');
            } else if (eventType?.includes('push') || eventType?.includes('snitch')) {
              invalidateCache('/push-monitors');
              invalidateCache('/dashboard');
            }
            window.dispatchEvent(new CustomEvent('corvus_event', { detail: parsed }));
          } catch {
            // keepalive/ping mesajları JSON olmayabilir
          }
        };

        eventSource.onerror = () => {
          if (isDisposed || eventSource !== source) return;
          eventSource?.close();
          eventSource = null;

          // Üstel geri çekilme (exponential backoff): 1s, 2s, 4s, 8s, 16s ... max 20s aralıkla yeniden bağlan
          const delay = Math.min(1000 * 2 ** Math.min(retryCount, 4), 20000);
          retryCount++;
          if (retryTimer) clearTimeout(retryTimer);
          retryTimer = setTimeout(connect, delay);
        };
      } catch (e) {
        console.warn('[SSE] EventSource oluşturulamadı:', e);
      }
    };

    const handleOnline = () => {
      if (isDisposed) return;
      if (retryTimer) clearTimeout(retryTimer);
      retryCount = 0;
      invalidateCache(); // İnternet geri geldiğinde bayat önbelleği temizle
      connect();
    };

    const handleVisibility = () => {
      if (isDisposed) return;
      if (document.visibilityState === 'visible') {
        // Sekme tekrar öne geldiğinde bağlantı kopuksa hemen canlandır
        if (!eventSource || eventSource.readyState === EventSource.CLOSED) {
          if (retryTimer) clearTimeout(retryTimer);
          retryCount = 0;
          invalidateCache();
          connect();
        }
      }
    };

    connect();
    window.addEventListener('online', handleOnline);
    document.addEventListener('visibilitychange', handleVisibility);

    return () => {
      isDisposed = true;
      clearTimeout(resync);
      if (retryTimer) clearTimeout(retryTimer);
      window.removeEventListener('online', handleOnline);
      document.removeEventListener('visibilitychange', handleVisibility);
      eventSource?.close();
    };
  }, [isStatusPath, authLoading, isAuthenticated, authEnabled]);
}
