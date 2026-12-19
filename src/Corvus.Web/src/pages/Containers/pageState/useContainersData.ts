import { useState, useEffect, useCallback, useRef } from 'react';
import { api, invalidateCache, type DockerContainer, type ContainerStats } from '../../../api/client';
import { useToast } from '../../../components/ui/ToastContext';
import { useI18n } from '../../../i18n';
import { useLoadEffect } from '../../../hooks/useLoadEffect';

export function useContainersData() {
  const toast = useToast();
  const { t } = useI18n();

  const [containers, setContainers] = useState<DockerContainer[]>([]);
  const [statsMap, setStatsMap] = useState<Record<string, ContainerStats>>({});
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const isMountedRef = useRef(true);
  const requests = useRef({ latest: 0, eventTimer: undefined as number | undefined });

  const fetchStatsBackground = useCallback(async (ticket: number) => {
    if (document.hidden) return;
    try {
      const summary = await api.getContainersStatsSummary();
      if (summary && isMountedRef.current && ticket === requests.current.latest) {
        setStatsMap(summary);
      }
    } catch {
      // stats background fallback
    }
  }, []);

  const loadContainers = useCallback(async (isManual = false) => {
    if (document.hidden || !isMountedRef.current) return;
    window.clearTimeout(requests.current.eventTimer);
    const ticket = ++requests.current.latest;
    if (isManual) invalidateCache('/containers');
    if (isManual && isMountedRef.current) setRefreshing(true);
    try {
      const data = await api.getContainers();
      if (!isMountedRef.current || ticket !== requests.current.latest) return;
      const list = Array.isArray(data) ? data : [];
      setContainers(list);

      if (list.some(c => c?.State?.toLowerCase() === 'running')) await fetchStatsBackground(ticket);
      else setStatsMap({});
    } catch (err) {
      if (isMountedRef.current && ticket === requests.current.latest) {
        console.error('Container listesi alınamadı', err);
        toast.error(t('containers.loadContainersError'));
      }
    } finally {
      if (isMountedRef.current && ticket === requests.current.latest) {
        setLoading(false);
        setRefreshing(false);
      }
    }
  }, [fetchStatsBackground, toast, t]);

  useEffect(() => {
    const queue = requests.current;
    isMountedRef.current = true;

    const interval = setInterval(() => {
      if (!document.hidden && isMountedRef.current) loadContainers();
    }, 20000);

    const onVisible = () => {
      if (!document.hidden && isMountedRef.current) loadContainers();
    };

    const handleCorvusEvent = (e: Event) => {
      const detail = (e as CustomEvent).detail;
      const type: string | undefined = detail?.eventType || detail?.type;
      if (type?.includes('container') && isMountedRef.current && !document.hidden) {
        window.clearTimeout(queue.eventTimer);
        queue.eventTimer = window.setTimeout(() => {
          if (!document.hidden) void loadContainers(true);
        }, 350);
      }
    };

    // AppRouter remounts the page on a new system. The old page must not fetch it.
    document.addEventListener('visibilitychange', onVisible);
    window.addEventListener('corvus_event', handleCorvusEvent);

    return () => {
      isMountedRef.current = false;
      clearInterval(interval);
      document.removeEventListener('visibilitychange', onVisible);
      window.removeEventListener('corvus_event', handleCorvusEvent);
      window.clearTimeout(queue.eventTimer);
      ++queue.latest;
    };
  }, [loadContainers]);

  useLoadEffect(loadContainers, true);

  return {
    containers,
    setContainers,
    statsMap,
    loading,
    refreshing,
    loadContainers,
  };
}
