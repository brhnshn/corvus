import React from 'react';
import { ChevronFirst, ChevronLast, ChevronLeft, ChevronRight } from 'lucide-react';
import type { DockerContainer, ContainerStats } from '../../api/client';
import { ContainerRow } from './ContainerRow';
import { useI18n } from '../../i18n';

const PAGE_SIZE = 100;

export interface ContainerListProps {
  items: DockerContainer[];
  statsMap: Record<string, ContainerStats>;
  actionInProgress: { id: string; action: string } | null;
  onAction: (action: 'start' | 'stop' | 'pause' | 'unpause' | 'restart', id: string, name: string) => void;
  onOpenSheet: (container: DockerContainer) => void;
  onInspect?: (container: DockerContainer, defaultTab?: string) => void;
  selectedTag?: string | null;
  onSelectTag?: (tag: string) => void;
  isAdmin?: boolean;
  onOpenImageUpdate?: (container: DockerContainer) => void;
  onDeploy?: (container: DockerContainer) => void;
  onDelete?: (container: DockerContainer) => void;
  updatesMap?: Record<string, boolean>;
}

export const ContainerList: React.FC<ContainerListProps> = ({
  items,
  statsMap,
  actionInProgress,
  onAction,
  onOpenSheet,
  onInspect,
  onSelectTag,
  isAdmin = true,
  onOpenImageUpdate,
  onDeploy,
  onDelete,
  updatesMap = {},
}) => {
  const { t } = useI18n();
  const [requested, setRequested] = React.useState(0);
  const heading = React.useRef<HTMLParagraphElement>(null);
  const moveFocus = React.useRef(false);
  const last = Math.max(0, Math.ceil(items.length / PAGE_SIZE) - 1);
  const page = Math.min(last, requested);
  // A poll can remove the last page. Do not jump back to it when new rows arrive.
  if (requested !== page) setRequested(page);
  const start = page * PAGE_SIZE;
  const end = Math.min(start + PAGE_SIZE, items.length);

  React.useLayoutEffect(() => {
    if (!moveFocus.current) return;
    moveFocus.current = false;
    heading.current?.focus({ preventScroll: true });
    heading.current?.scrollIntoView?.({ block: 'start' });
  }, [page]);

  const go = (index: number) => {
    moveFocus.current = true;
    setRequested(index);
  };
  const controls = last > 0 && (
    <div role="group" aria-label={t('containers.pages')} className="flex flex-wrap items-center gap-1">
      {([
        [0, 'firstPage', ChevronFirst],
        [page - 1, 'previousPage', ChevronLeft],
        [page + 1, 'nextPage', ChevronRight],
        [last, 'lastPage', ChevronLast],
      ] as const).map(([target, label, Icon]) => (
        <button key={label} type="button" className="btn min-h-11 min-w-11"
          aria-label={t(`containers.${label}`)} title={t(`containers.${label}`)}
          disabled={target < 0 || target > last || target === page} onClick={() => go(target)}>
          <Icon size={16} aria-hidden="true" />
        </button>
      ))}
    </div>
  );

  return (
    <div className="space-y-2">
      {last > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p ref={heading} tabIndex={-1} role="status" aria-atomic="true"
            className="scroll-mt-4 text-sm tabular-nums text-[var(--text-secondary)]">
            {t('containers.rowRange', { start: start + 1, end, total: items.length })}
          </p>
          {controls}
        </div>
      )}
      {/* Masaüstü Sütun Başlıkları (Midnight v2 .th şeridi) */}
      <div className="hidden lg:grid grid-cols-[2.1fr_1.5fr_1.8fr_1fr_210px] items-center px-4.5 pb-2 text-[11px] font-mono font-semibold uppercase tracking-[0.8px] text-text-secondary">
        <span>{t('containers.colNameAndQuickActions')}</span>
        <span>{t('containers.colResources')}</span>
        <span>{t('containers.colImageAndPorts')}</span>
        <span>{t('containers.colStatus')}</span>
        <span className="text-right">{t('containers.colAction')}</span>
      </div>

      {/* Konteyner Satırları */}
      <div className="space-y-2">
        {items.slice(start, end).map((container) => (
          <ContainerRow
            key={container.Id}
            container={container}
            stats={statsMap[container.Id]}
            actionInProgress={actionInProgress?.id === container.Id}
            onAction={onAction}
            onOpenSheet={onOpenSheet}
            onInspect={onInspect}
            onSelectTag={onSelectTag}
            isAdmin={isAdmin}
            onOpenImageUpdate={onOpenImageUpdate}
            onDeploy={onDeploy}
            onDelete={onDelete}
            hasUpdate={updatesMap[container.Id]}
          />
        ))}
        {controls}
      </div>
    </div>
  );
};
