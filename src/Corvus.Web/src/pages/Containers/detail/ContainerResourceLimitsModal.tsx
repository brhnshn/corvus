import React from 'react';
import { AlertCircle, Loader2, Save, Sliders } from 'lucide-react';
import { Modal } from '../../../components/ui/Modal';
import { useI18n } from '../../../i18n';
import type { DockerContainerInspectInfo } from '../../../types';
import { useContainerResourceLimitsForm } from './useContainerResourceLimitsForm';
import { ResourceLimitsCurrentCard } from './ResourceLimitsCurrentCard';
import { ResourceLimitsCpuMemoryFields } from './ResourceLimitsCpuMemoryFields';
import { ResourceLimitsRestartPolicyField } from './ResourceLimitsRestartPolicyField';

export interface ContainerResourceLimitsModalProps {
  isOpen: boolean;
  containerId: string;
  systemId?: string;
  containerName?: string;
  inspect?: DockerContainerInspectInfo | null;
  onClose: () => void;
  onSuccess?: () => void;
}

export const ContainerResourceLimitsModal: React.FC<ContainerResourceLimitsModalProps> = ({
  isOpen,
  containerId,
  systemId,
  containerName,
  inspect,
  onClose,
  onSuccess,
}) => {
  const { t } = useI18n();

  const {
    activeNanoCpus,
    activeMemoryBytes,
    activePolicy,
    activeRetries,
    cpuCores,
    setCpuCores,
    memoryMb,
    setMemoryMb,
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
  } = useContainerResourceLimitsForm({ isOpen, containerId, systemId, inspect, onClose, onSuccess });

  const displayName = containerName ?? containerId.slice(0, 12);

  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title={
        <div className="flex items-center gap-2">
          <Sliders className="w-4 h-4 text-sky-400" />
          <span>{t('containers.resourceLimitsModalTitle')}</span>
        </div>
      }
      subtitle={
        <span className="font-mono text-xs text-[var(--text-secondary)]">
          {displayName} • {t('containers.resourceLimitsModalSubtitle')}
        </span>
      }
      maxWidth="max-w-2xl"
    >
      <form onSubmit={handleSubmit} noValidate className="space-y-4 pt-1">
        <ResourceLimitsCurrentCard
          activeNanoCpus={activeNanoCpus}
          activeMemoryBytes={activeMemoryBytes}
          activePolicy={activePolicy}
          activeRetries={activeRetries}
        />

        {/* Error Feedback */}
        {errorMessage && (
          <div className="p-3 rounded-xl border border-rose-500/25 bg-rose-500/10 text-rose-400 flex items-center gap-2 text-xs">
            <AlertCircle className="w-4 h-4 shrink-0" />
            <span className="font-medium">{errorMessage}</span>
          </div>
        )}

        <ResourceLimitsCpuMemoryFields
          cpuCores={cpuCores}
          onCpuCoresChange={setCpuCores}
          memoryMb={memoryMb}
          onMemoryMbChange={setMemoryMb}
          saving={saving}
        />

        {needsSwap && (
          <div className="space-y-2 text-xs">
            <label htmlFor="resource-modal-swap" className="font-bold">{t('containers.swapTotal')}</label>
            <input id="resource-modal-swap" type="number" required step="1" min="-1"
              aria-describedby="resource-modal-swap-help" disabled={saving}
              value={memorySwapMb} onChange={event => setMemorySwapMb(event.target.value)}
              className="w-full px-3.5 py-2 font-mono rounded-xl border border-[var(--border-hairline)]" />
            <p id="resource-modal-swap-help" className="text-[var(--text-secondary)]">
              {t('containers.swapHelp', { memory: memoryMb })}
            </p>
          </div>
        )}

        <ResourceLimitsRestartPolicyField
          restartPolicy={restartPolicy}
          onRestartPolicyChange={setRestartPolicy}
          maxRetries={maxRetries}
          onMaxRetriesChange={setMaxRetries}
          saving={saving}
        />

        {/* Footer Actions */}
        <div className="flex items-center justify-end gap-2.5 pt-2 border-t border-[var(--border-hairline)]">
          <button
            type="button"
            disabled={saving}
            onClick={onClose}
            className="px-4 py-2 text-xs font-semibold rounded-xl text-[var(--text-secondary)] hover:text-[var(--text-primary)] hover:bg-white/[0.04] transition-colors cursor-pointer disabled:opacity-50"
          >
            {t('common.cancel')}
          </button>

          <button
            type="submit"
            disabled={saving}
            className="btn btn-cloud"
          >
            {saving ? (
              <>
                <Loader2 className="w-3.5 h-3.5 animate-spin" />
                <span>{t('containers.savingResourceChanges')}</span>
              </>
            ) : (
              <>
                <Save className="w-3.5 h-3.5" />
                <span>{t('containers.saveResourceChanges')}</span>
              </>
            )}
          </button>
        </div>
      </form>
    </Modal>
  );
};
