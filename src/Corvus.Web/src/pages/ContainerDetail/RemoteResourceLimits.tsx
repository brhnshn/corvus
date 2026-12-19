import { useEffect, useState } from 'react';
import { containersApi } from '../../api/containers';
import { getActiveSystemId } from '../../hooks/activeSystemStore';
import { useAccess } from '../../hooks/useCapabilities';
import { useI18n } from '../../i18n';
import { Modal } from '../../components/ui/Modal';
import { ContainerResourceLimitsModal } from '../Containers/detail/ContainerResourceLimitsModal';
import type { DockerContainerInspectInfo } from '../../types';

interface Props {
  systemId: string;
  containerId: string;
  containerName: string;
  onClose: () => void;
  onSuccess: () => void;
}

export function RemoteResourceLimits({ systemId, containerId, containerName, onClose, onSuccess }: Props) {
  const { t } = useI18n();
  const { allows } = useAccess();
  const enabled = allows('docker.resources') && /^[a-f0-9]{64}$/.test(containerId);
  const [inspect, setInspect] = useState<DockerContainerInspectInfo | null>();
  useEffect(() => {
    if (!enabled || getActiveSystemId() !== systemId) return;
    const controller = new AbortController();
    const timeout = window.setTimeout(() => controller.abort(), 20000);
    let disposed = false;
    containersApi.getRemoteResources(containerId, systemId, controller.signal).then(data => {
      if (disposed || getActiveSystemId() !== systemId) return;
      const { cpuCores, memoryMb, memorySwapMb, restartPolicy, maximumRetryCount } = data;
      if (typeof cpuCores !== 'number' || !Number.isFinite(cpuCores) || cpuCores < 0 ||
          typeof memoryMb !== 'number' || !Number.isSafeInteger(memoryMb) || memoryMb < 0 ||
          typeof memorySwapMb !== 'number' || !Number.isSafeInteger(memorySwapMb) || memorySwapMb < -1 ||
          typeof maximumRetryCount !== 'number' || !Number.isSafeInteger(maximumRetryCount) || maximumRetryCount < 0 ||
          !restartPolicy || !['no', 'on-failure', 'always', 'unless-stopped'].includes(restartPolicy))
        throw new Error('Invalid resource limits');
      setInspect({ id: containerId, hostConfig: {
        nanoCpus: Math.round(cpuCores * 1e9), memory: memoryMb * 1048576,
        memorySwap: memorySwapMb === -1 ? -1 : memorySwapMb * 1048576,
        restartPolicy: { name: restartPolicy, maximumRetryCount }
      } });
    }).catch(() => {
      if (!disposed) setInspect(null);
    }).finally(() => window.clearTimeout(timeout));
    return () => {
      disposed = true;
      controller.abort();
      window.clearTimeout(timeout);
    };
  }, [containerId, systemId, enabled]);

  if (!enabled || getActiveSystemId() !== systemId) return null;
  const title = systemId + ' / ' + containerName;
  if (!inspect) return (
    <Modal isOpen onClose={onClose} title={title}>
      <p role="status">{t(inspect === null ? 'containers.remoteLimitsError' : 'common.loading')}</p>
    </Modal>
  );
  return <ContainerResourceLimitsModal isOpen containerId={containerId} containerName={title}
    systemId={systemId} inspect={inspect} onClose={onClose} onSuccess={onSuccess} />;
}
