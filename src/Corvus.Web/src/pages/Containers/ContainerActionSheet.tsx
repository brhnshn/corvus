import React from 'react';
import { Sheet } from '../../components/ui/Sheet';
import { useI18n } from '../../i18n';
import { 
  FileText, 
  Terminal, 
  Tag, 
  Play, 
  Square, 
  RotateCw, 
  Pause,
  Rocket,
  Trash2
} from 'lucide-react';
import type { DockerContainer } from '../../types';

export interface ContainerActionSheetProps {
  container: DockerContainer | null;
  isOpen: boolean;
  onClose: () => void;
  onAction: (action: 'start' | 'stop' | 'pause' | 'unpause' | 'restart', id: string, name: string) => void;
  onOpenLogs: (id: string, name: string) => void;
  onOpenTerminal?: (id: string, name: string) => void;
  onEditTags?: (container: DockerContainer) => void;
  onInspect?: (container: DockerContainer) => void;
  onDeploy?: (container: DockerContainer) => void;
  onOpenWebhookWizard?: (container: DockerContainer) => void;
  onDelete?: (container: DockerContainer) => void;
  isAdmin?: boolean;
}

export const ContainerActionSheet: React.FC<ContainerActionSheetProps> = ({
  container,
  isOpen,
  onClose,
  onAction,
  onOpenLogs,
  onOpenTerminal,
  onEditTags,
  onInspect,
  onDeploy,
  onOpenWebhookWizard,
  onDelete,
  isAdmin = true,
}) => {
  const { t } = useI18n();
  if (!container) return null;

  const rawName = container.Names?.[0] || container.Id.slice(0, 12);
  const cleanName = rawName.replace(/^\//, '');
  const shortId = container.Id.slice(0, 12);
  const state = container.State.toLowerCase();
  const isRunning = state === 'running';
  const isPaused = state === 'paused';

  return (
    <Sheet
      isOpen={isOpen}
      onClose={onClose}
      maxWidth="w-[min(100%,460px)]"
      title={
        <div className="px-1 pt-0.5 pb-0.5">
          <div className="flex items-center gap-2">
            <h3 className="text-[16px] font-semibold text-text-primary truncate">
              {cleanName}
            </h3>
            <span className={`px-2 py-0.5 rounded-full text-[10px] font-semibold uppercase tracking-wider ${
              isRunning ? 'bg-emerald-500/15 text-emerald-400' : isPaused ? 'bg-amber-500/15 text-amber-400' : 'bg-rose-500/15 text-rose-400'
            }`}>
              {isRunning ? t('containers.stateRunning') : isPaused ? t('containers.statePaused') : t('containers.stateStopped')}
            </span>
          </div>
          <small className="block text-[11px] text-text-secondary font-mono font-normal mt-0.5">
            {shortId}
          </small>
        </div>
      }
    >
      <div className="flex flex-col gap-0.5 pt-1">
        {/* Detay & Telemetri Sayfası */}
        {onInspect && (
          <button
            type="button"
            onClick={() => {
              onClose();
              onInspect(container);
            }}
            className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-semibold text-white bg-cloud-200/10 hover:bg-cloud-200/20 active:bg-cloud-200/25 border border-cloud-200/20 transition-colors cursor-pointer text-left mb-1"
          >
            <FileText className="w-[18px] h-[18px] text-cloud-200 shrink-0" />
            <span>{t('containers.detailTitle')}</span>
          </button>
        )}

        {/* Canlı Dağıt (Deploy) */}
        {isAdmin && onDeploy && (
          <button
            type="button"
            onClick={() => {
              onClose();
              onDeploy(container);
            }}
            className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-semibold text-cloud-200 bg-cloud-200/10 hover:bg-cloud-200/20 active:bg-cloud-200/25 border border-cloud-200/30 transition-colors cursor-pointer text-left mb-1"
          >
            <Rocket className="w-[18px] h-[18px] text-cloud-200 shrink-0" />
            <span>{t('deployments.deployActionSheet')}</span>
          </button>
        )}

        {/* CI/CD Webhook Sihirbazı */}
        {isAdmin && onOpenWebhookWizard && (
          <button
            type="button"
            onClick={() => {
              onClose();
              onOpenWebhookWizard(container);
            }}
            className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-text-primary hover:bg-white/[0.08] active:bg-white/[0.12] transition-colors cursor-pointer text-left mb-1"
          >
            <Rocket className="w-[18px] h-[18px] text-text-secondary shrink-0" />
            <span>{t('deployments.webhookWizardActionSheet')}</span>
          </button>
        )}

        {/* Loglar */}
        <button
          type="button"
          onClick={() => {
            onClose();
            onOpenLogs(container.Id, cleanName);
          }}
          className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-text-primary hover:bg-white/[0.08] active:bg-white/[0.12] transition-colors cursor-pointer text-left"
        >
          <FileText className="w-[18px] h-[18px] text-text-secondary shrink-0" />
          <span>{t('containers.viewLogs')}</span>
        </button>

        {onOpenTerminal && (
          <button
            type="button"
            onClick={() => {
              onClose();
              onOpenTerminal?.(container.Id, cleanName);
            }}
            className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-text-primary hover:bg-white/[0.08] active:bg-white/[0.12] transition-colors cursor-pointer text-left"
          >
            <Terminal className="w-[18px] h-[18px] text-text-secondary shrink-0" />
            <span>{t('containers.openTerminal')}</span>
          </button>
        )}
        {/* Etiket ekle */}
        {isAdmin && onEditTags && <button
          type="button"
          onClick={() => {
            onClose();
            onEditTags?.(container);
          }}
          className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-text-primary hover:bg-white/[0.08] active:bg-white/[0.12] transition-colors cursor-pointer text-left"
        >
          <Tag className="w-[18px] h-[18px] text-text-secondary shrink-0" />
          <span>{t('containers.manageTags')}</span>
        </button>}

        {/* Yeniden Başlat */}
        {isAdmin && (
          <button
            type="button"
            onClick={() => {
              onClose();
              onAction('restart', container.Id, cleanName);
            }}
            className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-text-primary hover:bg-white/[0.08] active:bg-white/[0.12] transition-colors cursor-pointer text-left"
          >
            <RotateCw className="w-[18px] h-[18px] text-text-secondary shrink-0" />
            <span>{t('containers.restart')}</span>
          </button>
        )}

        {/* Duraklat / Devam ettir */}
        {isAdmin && (isRunning || isPaused) && (
          <button
            type="button"
            onClick={() => {
              onClose();
              onAction(isPaused ? 'unpause' : 'pause', container.Id, cleanName);
            }}
            className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-text-primary hover:bg-white/[0.08] active:bg-white/[0.12] transition-colors cursor-pointer text-left"
          >
            {isPaused ? (
              <>
                <Play className="w-[18px] h-[18px] text-amber-400 shrink-0" />
                <span>{t('containers.resume')}</span>
              </>
            ) : (
              <>
                <Pause className="w-[18px] h-[18px] text-text-secondary shrink-0" />
                <span>{t('containers.pause')}</span>
              </>
            )}
          </button>
        )}

        {/* Durdur / Başlat (Tehlikeli eylem / Durdurma: kırmızı mi dg) */}
        {isAdmin && (
          isRunning ? (
            <button
              type="button"
              onClick={() => {
                onClose();
                onAction('stop', container.Id, cleanName);
              }}
              className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-status-down hover:bg-rose-500/10 active:bg-rose-500/15 transition-colors cursor-pointer text-left"
            >
              <Square className="w-[18px] h-[18px] text-status-down shrink-0" />
              <span>{t('containers.stop')}</span>
            </button>
          ) : (
            <button
              type="button"
              onClick={() => {
                onClose();
                onAction('start', container.Id, cleanName);
              }}
              className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-emerald-400 hover:bg-emerald-500/10 active:bg-emerald-500/15 transition-colors cursor-pointer text-left"
            >
              <Play className="w-[18px] h-[18px] text-emerald-400 shrink-0" />
              <span>{t('containers.start')}</span>
            </button>
          )
        )}

        {/* Konteyneri Sil */}
        {isAdmin && onDelete && (
          <button
            type="button"
            onClick={() => {
              onClose();
              onDelete(container);
            }}
            className="w-full flex items-center gap-3 px-3 py-3 rounded-[14px] text-[15px] font-medium text-status-down hover:bg-rose-500/10 active:bg-rose-500/15 transition-colors cursor-pointer text-left mt-1 border-t border-white/5 pt-3.5"
          >
            <Trash2 className="w-[18px] h-[18px] text-status-down shrink-0" />
            <span>{t('containers.delete')}</span>
          </button>
        )}
      </div>
    </Sheet>
  );
};
