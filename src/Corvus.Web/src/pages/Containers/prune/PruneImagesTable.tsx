import React from 'react';
import { Layers, CheckSquare, Square } from 'lucide-react';
import type { DockerDfImageInfo } from '../../../types';
import { formatBytes } from '../../../utils/format';
import { useI18n } from '../../../i18n';

interface PruneImagesTableProps {
  images: DockerDfImageInfo[];
  selectedIds: Set<string>;
  onToggle: (id: string) => void;
  onToggleAll: () => void;
}

export const PruneImagesTable: React.FC<PruneImagesTableProps> = ({
  images,
  selectedIds,
  onToggle,
  onToggleAll
}) => {
  const { t } = useI18n();
  const allSelected = images.length > 0 && images.every(img => selectedIds.has(img.id));

  if (images.length === 0) {
    return (
      <div className="p-8 text-center surface border border-white/10 rounded-2xl text-xs text-text-secondary">
        <Layers className="w-8 h-8 text-emerald-400 mx-auto mb-2 opacity-60" />
        <p className="font-medium text-text-primary">{t('containers.noPrunableImagesTitle')}</p>
        <p className="mt-1 text-[11px] text-text-secondary/80">
          {t('containers.noPrunableImagesDesc')}
        </p>
      </div>
    );
  }

  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between text-xs text-text-secondary">
        <span className="text-[11px]">
          {images.length} {t('containers.imagesFound')} ({selectedIds.size} {t('containers.selected')})
        </span>
        <button
          type="button"
          onClick={onToggleAll}
          className="flex items-center gap-1.5 px-2.5 py-1 rounded-xl bg-white/[0.04] hover:bg-white/[0.08] border border-white/10 text-xs text-text-primary transition-colors cursor-pointer"
        >
          {allSelected ? (
            <>
              <CheckSquare className="w-3.5 h-3.5 text-cloud-200" />
              <span>{t('containers.deselectAll')}</span>
            </>
          ) : (
            <>
              <Square className="w-3.5 h-3.5 text-text-secondary" />
              <span>{t('containers.selectAll')}</span>
            </>
          )}
        </button>
      </div>

      <div className="border border-white/10 rounded-2xl overflow-hidden surface max-h-60 overflow-y-auto">
        <table className="w-full text-left text-xs">
          <thead className="bg-white/[0.02] text-text-secondary sticky top-0 border-b border-white/10">
            <tr>
              <th className="py-2.5 px-3 w-10"></th>
              <th className="py-2.5 px-3">{t('containers.pruneColImageTag')}</th>
              <th className="py-2.5 px-3">{t('containers.pruneColStatus')}</th>
              <th className="py-2.5 px-3 text-right">{t('containers.pruneColSize')}</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-white/5">
            {images.map((img) => {
              const isChecked = selectedIds.has(img.id);
              const isDangling = !img.repoTags || img.repoTags.length === 0 || img.repoTags.includes('<none>:<none>');
              const tagText = isDangling ? (img.id.replace('sha256:', '').substring(0, 12)) : img.repoTags?.join(', ');

              return (
                <tr
                  key={img.id}
                  onClick={() => onToggle(img.id)}
                  className={`cursor-pointer transition-colors ${
                    isChecked ? 'bg-white/[0.08] hover:bg-white/[0.12]' : 'hover:bg-white/[0.03]'
                  }`}
                >
                  <td className="py-2.5 px-3 text-center">
                    <input
                      type="checkbox"
                      checked={isChecked}
                      onChange={() => onToggle(img.id)}
                      className="rounded border-white/20 bg-white/5 text-text-primary focus:ring-0 focus:ring-offset-0 cursor-pointer"
                    />
                  </td>
                  <td className="py-2.5 px-3 font-mono text-[11px] text-text-primary truncate max-w-[200px]">
                    {tagText}
                  </td>
                  <td className="py-2.5 px-3">
                    {isDangling ? (
                      <span className="inline-block px-2 py-0.5 rounded-full bg-amber-500/10 border border-amber-500/20 text-amber-300 text-[10px] font-medium">
                        {t('containers.danglingBadge')}
                      </span>
                    ) : (
                      <span className="inline-block px-2 py-0.5 rounded-full bg-white/[0.06] border border-white/10 text-text-secondary text-[10px]">
                        {t('containers.unusedBadge')}
                      </span>
                    )}
                  </td>
                  <td className="py-2.5 px-3 text-right font-mono font-medium text-emerald-400">
                    {formatBytes(img.size || 0)}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
};
