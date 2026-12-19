import React from 'react';
import { Server, Plus } from 'lucide-react';
import { useI18n } from '../../i18n';

interface SystemsEmptyStateProps {
  onAddClick: () => void;
  isAdmin: boolean;
}

export const SystemsEmptyState: React.FC<SystemsEmptyStateProps> = ({ onAddClick, isAdmin }) => {
  const { t } = useI18n();

  return (
    <div className="flex flex-col items-center justify-center py-20 px-4 text-center rounded-3xl bg-bg-active/30 border border-white/5">
      <div className="w-16 h-16 rounded-3xl bg-white/5 flex items-center justify-center text-cloud-200 mb-4">
        <Server className="w-8 h-8" />
      </div>

      <h3 className="text-lg font-semibold text-text-primary mb-2">
        {t('systems.emptyState.title')}
      </h3>

      <p className="text-sm text-text-secondary max-w-md mb-6 leading-relaxed">
        {t('systems.emptyState.description')}
      </p>

      {isAdmin && (
        <button
          onClick={onAddClick}
          className="flex items-center gap-2 px-5 py-2.5 rounded-full bg-cloud-200 text-bg-canvas font-medium text-sm hover:bg-white transition-colors"
        >
          <Plus className="w-4 h-4" />
          <span>{t('systems.emptyState.ctaButton')}</span>
        </button>
      )}
    </div>
  );
};
