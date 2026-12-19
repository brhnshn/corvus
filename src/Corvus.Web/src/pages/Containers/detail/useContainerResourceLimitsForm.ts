import { getActiveSystemId, DEFAULT_SYSTEM_ID } from '../../../hooks/activeSystemStore';
import { useAccess } from '../../../hooks/useCapabilities';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useI18n } from '../../../i18n';
import { useToast } from '../../../components/ui/ToastContext';
import { containersApi } from '../../../api/containers';
import type { DockerContainerInspectInfo } from '../../../types';
import { getInspectHostConfig } from './inspectHelpers';
import { validateResourceLimitsForm, buildResourceUpdateRequest } from './containerResourceLimits.utils';

interface UseContainerResourceLimitsFormArgs {
  isOpen: boolean;
  containerId: string;
  systemId?: string;
  inspect?: DockerContainerInspectInfo | null;
  onClose: () => void;
  onSuccess?: () => void;
}

/** Kaynak limitleri modalının form durumu, senkronizasyonu ve kaydetme akışı. */
export function useContainerResourceLimitsForm({
  isOpen,
  containerId,
  systemId,
  inspect,
  onClose,
  onSuccess,
}: UseContainerResourceLimitsFormArgs) {
  const { t } = useI18n();
  const toast = useToast();
  const { allows } = useAccess();
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; };
  }, []);

  const hostConfig = inspect ? getInspectHostConfig(inspect) : null;

  // Active Inspect Values
  const activeNanoCpus = hostConfig?.nanoCpus ?? 0;
  const activeCores = activeNanoCpus > 0 ? (activeNanoCpus / 1_000_000_000).toString() : '0';

  const activeMemoryBytes = hostConfig?.memory ?? 0;
  const activeMemoryMb = activeMemoryBytes > 0 ? Math.round(activeMemoryBytes / (1024 * 1024)).toString() : '0';

  const activePolicy = hostConfig?.restartPolicy?.name ?? 'no';
  const activeRetries = hostConfig?.restartPolicy?.maximumRetryCount?.toString() ?? '0';

  // Form State
  const [cpuCores, setCpuCores] = useState<string>(activeCores);
  const [memoryMb, setMemoryMb] = useState<string>(activeMemoryMb);
  const [memorySwapMb, setMemorySwapMb] = useState('');
  const swapBytes = hostConfig?.memorySwap;
  const needsSwap = !!systemId && Number(memoryMb) !== Number(activeMemoryMb) && Number(memoryMb) > 0 &&
    swapBytes != null && swapBytes >= 0 && Number(memoryMb) * 1048576 > swapBytes;
  const [restartPolicy, setRestartPolicy] = useState<string>(activePolicy);
  const [maxRetries, setMaxRetries] = useState<string>(activeRetries);

  const [saving, setSaving] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  // Sync state whenever modal opens or inspect changes
  const [prevSync, setPrevSync] = useState({ isOpen, activeCores, activeMemoryMb, activePolicy, activeRetries });
  if (
    prevSync.isOpen !== isOpen ||
    prevSync.activeCores !== activeCores ||
    prevSync.activeMemoryMb !== activeMemoryMb ||
    prevSync.activePolicy !== activePolicy ||
    prevSync.activeRetries !== activeRetries
  ) {
    setPrevSync({ isOpen, activeCores, activeMemoryMb, activePolicy, activeRetries });
    if (isOpen) {
      setCpuCores(activeCores);
      setMemoryMb(activeMemoryMb);
      setMemorySwapMb('');
      setRestartPolicy(activePolicy);
      setMaxRetries(activeRetries);
      setErrorMessage(null);
    }
  }

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setErrorMessage(null);

    const target = systemId ?? DEFAULT_SYSTEM_ID;
    if (saving || getActiveSystemId() !== target) return;
    if (systemId) {
      if (!allows('docker.resources') || !inspect || inspect.id !== containerId) return;
      if (needsSwap && memorySwapMb !== '-1' && (!/^\d+$/.test(memorySwapMb) ||
          Number(memorySwapMb) < Number(memoryMb) || Number(memorySwapMb) > 2 ** 43 - 1)) {
        setErrorMessage(t('containers.swapInvalid', { memory: memoryMb }));
        return;
      }
      if (!cpuCores.trim() || !Number.isFinite(Number(cpuCores)) || !/^\d+$/.test(memoryMb) ||
          !Number.isSafeInteger(Number(memoryMb)) ||
          (restartPolicy === 'on-failure' && (!/^\d+$/.test(maxRetries) || !Number.isSafeInteger(Number(maxRetries))))) {
        setErrorMessage(t('containers.remoteLimitsInvalid'));
        return;
      }
    }
    const values = { cpuCores, memoryMb, restartPolicy, maxRetries };
    const validationError = validateResourceLimitsForm(values, t);
    if (validationError) {
      setErrorMessage(validationError);
      return;
    }

    setSaving(true);
    try {
      const request = buildResourceUpdateRequest(values);

      if (systemId) {
        if (needsSwap) request.memorySwapMb = Number(memorySwapMb);
        if (request.cpuCores === Number(activeCores)) delete request.cpuCores;
        if (request.memoryMb === Number(activeMemoryMb)) delete request.memoryMb;
        if (restartPolicy === activePolicy && (restartPolicy !== 'on-failure' || request.maximumRetryCount === Number(activeRetries))) {
          delete request.restartPolicy;
          delete request.maximumRetryCount;
        }
        if (!Object.keys(request).length) {
          setErrorMessage(t('containers.remoteLimitsSame'));
          return;
        }
      }
      const res = systemId
        ? await containersApi.updateContainerResources(containerId, request, systemId)
        : await containersApi.updateContainerResources(containerId, request);
      if (!mounted.current || target !== getActiveSystemId()) return;
      if (res.success) {
        toast.success(t('containers.resourceLimitsUpdatedSuccess'));
        onSuccess?.();
        onClose();
      } else {
        const err = (systemId ? undefined : res.message) ?? t('containers.resourceLimitsUpdatedError');
        setErrorMessage(err);
        toast.error(err);
      }
    } catch (err: unknown) {
      if (!mounted.current || target !== getActiveSystemId()) return;
      const msg = !systemId && err instanceof Error ? err.message : t('containers.resourceLimitsUpdatedError');
      setErrorMessage(msg);
      toast.error(msg);
    } finally {
      setSaving(false);
    }
  };

  return {
    activeNanoCpus,
    activeMemoryBytes,
    activePolicy,
    activeRetries,
    cpuCores,
    setCpuCores,
    memoryMb,
    setMemoryMb: (value: string) => {
      setMemoryMb(value);
      setMemorySwapMb('');
    },
    needsSwap,
    memorySwapMb,
    setMemorySwapMb,
    restartPolicy,
    setRestartPolicy,
    maxRetries,
    setMaxRetries,
    saving,
    errorMessage,
    handleSubmit,
  };
}
