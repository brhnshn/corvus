import React, { useState } from 'react';
import { ChevronLeft, ChevronRight, RotateCw, Play, Square, Loader2, FileCode2 } from 'lucide-react';
import type { DockerContainer, ContainerStats } from '../../api/client';
import { api } from '../../api/client';
import { getActiveSystemId } from '../../hooks/activeSystemStore';
import { ConfirmModal } from '../../components/ui/ConfirmModal';
import { useToast } from '../../components/ui/ToastContext';
import { ContainerList } from './ContainerList';
import { GroupSection } from '../../components/GroupSection';
import { useI18n } from '../../i18n';

const GROUPS_PER_PAGE = 10;

export interface ComposeStackGroupProps {
  listScope?: string;
  groups: { name: string; items: DockerContainer[] }[];
  collapsed: Record<string, boolean>;
  onToggleCollapse: (groupName: string) => void;
  onRenameGroup?: (oldName: string, newName: string) => void;
  dragOverGroup?: string | null;
  onDragStart?: (e: React.DragEvent, id: string) => void;
  onDragEnd?: () => void;
  onDragOver?: (e: React.DragEvent, groupName: string) => void;
  onDragLeave?: (groupName: string) => void;
  onDrop?: (e: React.DragEvent, groupName: string) => void;
  draggingId?: string | null;
  statsMap: Record<string, ContainerStats>;
  actionInProgress: { id: string; action: string } | null;
  onStackComplete: () => Promise<void>;
  onAction: (action: 'start' | 'stop' | 'pause' | 'unpause' | 'restart', id: string, name: string) => void;
  onOpenSheet: (container: DockerContainer) => void;
  onInspect?: (container: DockerContainer, defaultTab?: string) => void;
  selectedTag?: string | null;
  onSelectTag?: (tag: string) => void;
  isAdmin?: boolean;
  canOpenProject?: (projectName: string) => boolean;
  onOpenComposeConfig?: (projectName: string) => void;
  onOpenImageUpdate?: (container: DockerContainer) => void;
  onDeploy?: (container: DockerContainer) => void;
  onDelete?: (container: DockerContainer) => void;
  updatesMap?: Record<string, boolean>;
}

export const ComposeStackGroup: React.FC<ComposeStackGroupProps> = ({
  groups,
  listScope,
  collapsed,
  onToggleCollapse,
  onRenameGroup,
  dragOverGroup,
  onDragStart: _onDragStart,
  onDragEnd: _onDragEnd,
  onDragOver,
  onDragLeave,
  onDrop,
  draggingId: _draggingId,
  statsMap,
  actionInProgress,
  onStackComplete,
  onAction,
  onOpenSheet,
  onInspect,
  onSelectTag,
  isAdmin = true,
  canOpenProject,
  onOpenComposeConfig,
  onOpenImageUpdate,
  onDeploy,
  onDelete,
  updatesMap,
}) => {
  const { t } = useI18n();
  const toast = useToast();
  type StackAction = 'start' | 'stop' | 'restart';
  const [pending, setPending] = useState<{ action: StackAction; items: DockerContainer[]; target: string } | null>(null);
  const [stackBusy, setStackBusy] = useState(false);

  // Page only the outer list. Group labels, action targets and drop handlers always use the original group.
  const available = React.useMemo(() => groups.filter(group => group.items.length > 0), [groups]);
  const [position, setPosition] = useState({ scope: listScope, index: 0 });
  const last = Math.max(0, Math.ceil(available.length / GROUPS_PER_PAGE) - 1);
  const page = position.scope === listScope ? Math.min(position.index, last) : 0;
  if (position.scope !== listScope || page !== position.index) setPosition({ scope: listScope, index: page });
  const start = page * GROUPS_PER_PAGE;
  const end = Math.min(start + GROUPS_PER_PAGE, available.length);
  const range = React.useRef<HTMLParagraphElement>(null);
  const changePage = (index: number) => {
    setPosition({ scope: listScope, index });
    range.current?.focus({ preventScroll: true });
    range.current?.scrollIntoView?.({ block: 'start' });
  };
  const paging = last > 0 && (
    <div role="group" aria-label={t('containers.groupPages')} className="flex flex-wrap gap-2">
      <button type="button" className="btn min-h-11 min-w-11" disabled={page === 0 || stackBusy}
        onClick={() => changePage(page - 1)} aria-label={t('containers.previousGroups')}>
        <ChevronLeft size={16} aria-hidden="true" />
      </button>
      <button type="button" className="btn min-h-11 min-w-11" disabled={page === last || stackBusy}
        onClick={() => changePage(page + 1)} aria-label={t('containers.nextGroups')}>
        <ChevronRight size={16} aria-hidden="true" />
      </button>
    </div>
  );

  const executeStack = async () => {
    if (!pending || stackBusy) return;
    const { action, items, target } = pending;
    const run = { start: api.startContainer, stop: api.stopContainer, restart: api.restartContainer }[action];
    let ok = 0;
    setStackBusy(true);
    try {
      // Keep operations sequential so a large group cannot saturate the Docker connection.
      for (const item of items) {
        if (target !== getActiveSystemId()) break;
        try {
          const result = await run(item.Id);
          if (result.success) ok++;
        } catch {
          // A failed container should not interrupt the remaining confirmed actions.
        }
      }
      const message = t('containers.stackCompleted', { ok, total: items.length });
      if (ok === items.length) toast.success(message);
      else toast.error(message);
      if (target === getActiveSystemId()) await onStackComplete();
    } finally {
      setPending(null);
      setStackBusy(false);
    }
  };

  return (
    <div className="space-y-3.5">
      {last > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p ref={range} role="status" aria-atomic="true" tabIndex={-1}
            className="scroll-mt-4 text-sm tabular-nums text-[var(--text-secondary)]">
            {t('containers.groupRange', { start: start + 1, end, total: available.length })}
          </p>
          {paging}
        </div>
      )}
      {available.slice(start, end).map((group) => {

        const isGroupBusy = stackBusy && pending?.items === group.items;
        const label = 'com.docker.compose.project';
        const project = group.items[0].Labels?.[label];
        const sameProject = project && group.items.every(item => item.Labels?.[label] === project);
        const confirm = (action: StackAction) => setPending({ action, items: group.items, target: getActiveSystemId() });

        return (
          <GroupSection
            key={group.name}
            title={group.name}
            count={group.items.length}
            isCollapsed={!!collapsed[group.name]}
            onToggleCollapse={() => onToggleCollapse(group.name)}
            onRenameGroup={onRenameGroup ? (newName) => onRenameGroup(group.name, newName) : undefined}
            isDragOver={dragOverGroup === group.name}
            onDragOver={(e) => onDragOver?.(e, group.name)}
            onDragLeave={() => onDragLeave?.(group.name)}
            onDrop={(e) => onDrop?.(e, group.name)}
            headerActions={
              isAdmin && (
                <div className="flex items-center gap-1.5 opacity-80 group-hover:opacity-100 transition-opacity">
                  {/* Restart Stack */}
                  <button
                    type="button"
                    disabled={stackBusy}
                    onClick={() => confirm('restart')}
                    className="p-1.5 rounded-lg bg-white/[0.04] hover:bg-amber-500/20 text-text-secondary hover:text-amber-300 border border-white/5 hover:border-amber-500/30 transition-all cursor-pointer disabled:opacity-50"
                    title={t('containers.stackRestartTitle', { name: group.name })}
                  >
                    {isGroupBusy ? (
                      <Loader2 className="w-3 h-3 animate-spin text-amber-400" />
                    ) : (
                      <RotateCw className="w-3 h-3" />
                    )}
                  </button>

                  {/* Start Stack */}
                  <button
                    type="button"
                    disabled={stackBusy}
                    onClick={() => confirm('start')}
                    className="p-1.5 rounded-lg bg-white/[0.04] hover:bg-emerald-500/20 text-text-secondary hover:text-emerald-300 border border-white/5 hover:border-emerald-500/30 transition-all cursor-pointer disabled:opacity-50"
                    title={t('containers.stackStartTitle', { name: group.name })}
                  >
                    <Play className="w-3 h-3" />
                  </button>

                  {/* Stack YAML Config Editor */}
                  {onOpenComposeConfig && sameProject && (!canOpenProject || canOpenProject(project)) && (
                    <button
                      type="button"
                      onClick={() => onOpenComposeConfig(project)}
                      className="p-1.5 rounded-lg bg-white/[0.04] hover:bg-cloud-200/20 text-text-secondary hover:text-cloud-200 border border-white/5 hover:border-cloud-200/30 transition-all cursor-pointer"
                      title={t('containers.stackYamlTitle', { name: project })}
                    >
                      <FileCode2 className="w-3 h-3" />
                    </button>
                  )}

                  {/* Stop Stack */}
                  <button
                    type="button"
                    disabled={stackBusy}
                    onClick={() => confirm('stop')}
                    className="p-1.5 rounded-lg bg-white/[0.04] hover:bg-red-500/20 text-text-secondary hover:text-red-300 border border-white/5 hover:border-red-500/30 transition-all cursor-pointer disabled:opacity-50"
                    title={t('containers.stackStopTitle', { name: group.name })}
                  >
                    <Square className="w-3 h-3" />
                  </button>
                </div>
              )
            }
          >
            <ContainerList
              key={listScope}
              items={group.items}
              statsMap={statsMap}
              actionInProgress={actionInProgress}
              onAction={onAction}
              onOpenSheet={onOpenSheet}
              onInspect={onInspect}
              onSelectTag={onSelectTag}
              isAdmin={isAdmin}
              onOpenImageUpdate={onOpenImageUpdate}
              onDeploy={onDeploy}
              onDelete={onDelete}
              updatesMap={updatesMap}
            />
          </GroupSection>
        );
      })}
      {paging}
      {pending && (
        <ConfirmModal
          isOpen
          onClose={() => setPending(null)}
          onConfirm={executeStack}
          loading={stackBusy}
          title={t('containers.stackConfirm')}
          description={pending.target}
          confirmLabel={t(`containers.${pending.action}`)}
          variant="primary"
        >
          <ul className="text-xs font-mono">
            {pending.items.map(c => <li key={c.Id}>{c.Names?.[0] || c.Id}</li>)}
          </ul>
        </ConfirmModal>
      )}
    </div>
  );
};
