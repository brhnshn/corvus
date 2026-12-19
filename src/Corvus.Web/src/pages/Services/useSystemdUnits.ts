import { useState, useEffect, useCallback, useMemo, useRef } from 'react';
import { systemdApi } from '../../api/systemd';
import { systemsApi } from '../../api/systems';
import type { SystemdUnitDto, SystemSummaryDto } from '../../types';
import { useI18n } from '../../i18n';
import { useToast } from '../../components/ui/ToastContext';
import { useLoadEffect } from '../../hooks/useLoadEffect';
import { useActiveSystem } from '../../hooks/useActiveSystem';
import { DEFAULT_SYSTEM_ID, getActiveSystemId } from '../../hooks/activeSystemStore';
import { filterSystemdUnits, countUnitsByState, type SystemdUnitFilter } from './systemdUnits.utils';

interface UseSystemdUnitsOptions {
  isAdmin: boolean;
  canRead?: boolean;
  canReadLogs?: boolean;
}

/** Systemd API'sinde yerel host 'local' ile temsil edilir; merkezi store ise 'local-host' kullanır. */
const SYSTEMD_LOCAL_ID = 'local';

/** Systemd birimlerinin yüklenmesi, journalctl logları ve birim kontrol aksiyonlarını yönetir. */
export const useSystemdUnits = ({ isAdmin, canRead = true, canReadLogs = isAdmin }: UseSystemdUnitsOptions) => {
  const { t } = useI18n();
  const toast = useToast();
  const reportLoadError = useRef(() => {});
  useEffect(() => {
    reportLoadError.current = () => toast.error(t("services.systemdActionFailed"));
  }, [toast, t]);

  const [snapshot, setSnapshot] = useState<{ id: string; units: SystemdUnitDto[] }>();
  const sequence = useRef({ units: 0, generation: 0, logs: 0 });
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<SystemdUnitFilter>('all');

  // Multi-node selection support
  const [systems, setSystems] = useState<SystemSummaryDto[]>([]);
  const { systemId: storeSystemId, setActiveSystem } = useActiveSystem();
  const activeSystemId = storeSystemId === DEFAULT_SYSTEM_ID ? SYSTEMD_LOCAL_ID : storeSystemId;
  const units = useMemo(() => snapshot?.id === activeSystemId ? snapshot.units : [], [snapshot, activeSystemId]);
  const setActiveSystemId = useCallback((id: string) => {
    if (id === SYSTEMD_LOCAL_ID) {
      setActiveSystem(DEFAULT_SYSTEM_ID);
      return;
    }
    const name = systems.find((s) => s.id === id)?.name;
    setActiveSystem(id, name);
  }, [setActiveSystem, systems]);

  // Logs modal state
  const [logsModalUnit, setLogsModalUnit] = useState<string | null>(null);
  const [logs, setLogs] = useState<string[]>([]);
  const [loadingLogs, setLoadingLogs] = useState(false);
  const [logLines, setLogLines] = useState<number>(100);
  const [logsCopied, setLogsCopied] = useState(false);

  const [follow, setFollow] = useState<'off' | 'live' | 'unsupported' | 'failed'>('off');
  const controller = useRef<AbortController | null>(null);
  const poll = useRef<number | undefined>(undefined);
  const cancelJournal = useCallback(() => {
    controller.current?.abort();
    controller.current = null;
    window.clearTimeout(poll.current);
    ++sequence.current.logs;
  }, []);

  const closeLogs = () => {
    cancelJournal();
    setLogsModalUnit(null);
    setFollow('off');
    setLogs([]);
    setLoadingLogs(false);
  };

  const toggleFollow = () => {
    cancelJournal();
    if (follow === 'live' || !logsModalUnit || !canReadLogs || getActiveSystemId() !== storeSystemId) {
      setFollow('off');
      return;
    }
    const unit = logsModalUnit;
    const abort = new AbortController();
    controller.current = abort;
    setFollow('live');
    let cursor: string | undefined;
    const read = async () => {
      if (abort.signal.aborted || getActiveSystemId() !== storeSystemId) return;
      try {
        const page = await systemdApi.readJournal(unit, logLines, activeSystemId, cursor, abort.signal);
        if (abort.signal.aborted || getActiveSystemId() !== storeSystemId) return;
        if (!page) {
          setFollow('unsupported');
          return;
        }
        const initial = !cursor;
        if (initial || page.logs.length) {
          setLogs(previous => {
            const next = initial ? page.logs : [...previous, ...page.logs].slice(-logLines);
            let chars = 0;
            for (let i = next.length - 1; i >= 0; i--) {
              chars += next[i].length;
              if (chars > 256 * 1024) return next.slice(i + 1);
            }
            return next;
          });
        }
        cursor = page.cursor;
        poll.current = window.setTimeout(read, 2000);
      } catch {
        if (!abort.signal.aborted) setFollow('failed');
      }
    };
    void read();
  };

  // Action loading states
  const [actionLoading, setActionLoading] = useState<Record<string, boolean>>({});

  // Confirmation modal
  const [confirmModal, setConfirmModal] = useState<{
    unitName: string;
    action: 'restart' | 'stop';
  } | null>(null);

  // Load systems for multi-node dropdown
  useEffect(() => {
    systemsApi.getSystems()
      .then((data) => {
        if (Array.isArray(data)) setSystems(data);
      })
      .catch(() => {});
  }, []);

  // The tab remounts on system changes. Reject old completions as well.
  useEffect(() => {
    const counters = sequence.current;
    return () => {
      ++counters.generation;
      ++counters.units;
      cancelJournal();
    };
  }, [activeSystemId, cancelJournal, isAdmin]);

  const loadUnits = useCallback(async (isManual = false) => {
    if (!canRead || getActiveSystemId() !== storeSystemId) return;
    const ticket = ++sequence.current.units;
    if (isManual) setRefreshing(true);
    else setLoading(true);
    try {
      const data = await systemdApi.getUnits(activeSystemId);
      if (ticket === sequence.current.units) setSnapshot({id: activeSystemId, units: Array.isArray(data) ? data : []});
    } catch (err: unknown) {
      if (ticket !== sequence.current.units) return;
      console.error('Failed to load systemd units', err);
      reportLoadError.current();
    } finally {
      if (ticket === sequence.current.units) {
        setLoading(false);
        setRefreshing(false);
      }
    }
  }, [activeSystemId, storeSystemId, canRead]);

  useLoadEffect(loadUnits, true);

  // Open Logs Modal
  const openLogs = async (unitName: string) => {
    if (!canReadLogs || getActiveSystemId() !== storeSystemId) return;
    cancelJournal();
    setFollow('off');
    setLogsModalUnit(unitName);
    const ticket = ++sequence.current.logs;
    setLoadingLogs(true);
    setLogs([]);
    setLogsCopied(false);
    try {
      const res = await systemdApi.getLogs(unitName, logLines, activeSystemId);
      if (ticket === sequence.current.logs) setLogs(res.logs || []);
    } catch (err: unknown) {
      if (ticket !== sequence.current.logs) return;
      console.error('Failed to fetch journalctl logs', err);
      toast.error(t('services.systemdActionFailed'));
    } finally {
      if (ticket === sequence.current.logs) setLoadingLogs(false);
    }
  };

  const reloadLogs = async (lines: number) => {
    if (!logsModalUnit || !canReadLogs || getActiveSystemId() !== storeSystemId) return;
    cancelJournal();
    setFollow('off');
    setLogLines(lines);
    const ticket = ++sequence.current.logs;
    setLoadingLogs(true);
    try {
      const res = await systemdApi.getLogs(logsModalUnit, lines, activeSystemId);
      if (ticket === sequence.current.logs) setLogs(res.logs || []);
    } catch {
      if (ticket !== sequence.current.logs) return;
      toast.error(t('services.systemdActionFailed'));
    } finally {
      if (ticket === sequence.current.logs) setLoadingLogs(false);
    }
  };

  const copyLogsToClipboard = () => {
    if (!canReadLogs || !logs.length || getActiveSystemId() !== storeSystemId) return;
    navigator.clipboard.writeText(logs.join('\n'));
    setLogsCopied(true);
    toast.success(t('services.systemdLogsCopied'));
    setTimeout(() => setLogsCopied(false), 2000);
  };

  // Unit control action
  const handleUnitAction = async (unitName: string, action: 'start' | 'stop' | 'restart') => {
    if (!isAdmin || getActiveSystemId() !== storeSystemId || !units.some(u => u.name === unitName)) return;
    const epoch = sequence.current.generation;
    setActionLoading((prev) => ({ ...prev, [unitName]: true }));
    try {
      const res = await systemdApi.controlUnit(unitName, action, activeSystemId);
      if (epoch !== sequence.current.generation) return;
      if (res.success) {
        toast.success(res.message || t('services.systemdActionSuccess'));
        await loadUnits(false);
      } else {
        toast.error(res.message || t('services.systemdActionFailed'));
      }
    } catch (err: unknown) {
      if (epoch !== sequence.current.generation) return;
      console.error(`Failed to execute ${action} on ${unitName}`, err);
      toast.error(t('services.systemdActionFailed'));
    } finally {
      if (epoch === sequence.current.generation) {
        setActionLoading((prev) => ({ ...prev, [unitName]: false }));
        setConfirmModal(null);
      }
    }
  };

  // Filtered units
  const filteredUnits = useMemo(() => filterSystemdUnits(units, search, filter), [units, search, filter]);

  const activeCount = useMemo(() => countUnitsByState(units, 'active'), [units]);
  const failedCount = useMemo(() => countUnitsByState(units, 'failed'), [units]);
  const inactiveCount = useMemo(() => countUnitsByState(units, 'inactive'), [units]);

  return {
    units,
    loading,
    refreshing,
    search,
    setSearch,
    filter,
    setFilter,
    systems,
    activeSystemId,
    setActiveSystemId,
    logsModalUnit: canReadLogs ? logsModalUnit : null,
    closeLogs,
    follow,
    toggleFollow,
    logs: canReadLogs ? logs : [],
    loadingLogs,
    logLines,
    logsCopied,
    actionLoading,
    confirmModal,
    setConfirmModal,
    loadUnits,
    openLogs,
    reloadLogs,
    copyLogsToClipboard,
    handleUnitAction,
    filteredUnits,
    activeCount,
    failedCount,
    inactiveCount
  };
};
