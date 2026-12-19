import React from 'react';
import { AlertTriangle, AlertCircle, X } from 'lucide-react';
import { useI18n } from '../../i18n';

export interface AlertStripProps {
  type?: 'warn' | 'danger';
  message: React.ReactNode;
  icon?: React.ReactNode;
  action?: React.ReactNode;
  onClose?: () => void;
  className?: string;
}

/**
 * ObsidianUI low-key warning/danger alert strip.
 * Appears only when user intervention is required, avoiding aggressive neon glows.
 */
export const AlertStrip: React.FC<AlertStripProps> = ({
  type = 'warn',
  message,
  icon,
  action,
  onClose,
  className = '',
}) => {
  const { t } = useI18n();
  const isDanger = type === 'danger';
  const DefaultIcon = isDanger ? AlertCircle : AlertTriangle;

  return (
    <div
      className={`alert-strip ${
        isDanger
          ? '!bg-[var(--status-down-bg)] !border-[rgba(229,83,75,0.25)] text-[var(--status-down)]'
          : 'text-[var(--status-warn)]'
      } ${className}`}
      role="alert"
    >
      <div className="flex items-center gap-2.5 min-w-0">
        <span className="shrink-0 text-current">
          {icon || <DefaultIcon className="w-4 h-4" />}
        </span>
        <div className="break-words min-w-0 text-xs sm:text-sm">{message}</div>
      </div>

      <div className="flex items-center gap-2 shrink-0">
        {action}
        {onClose && (
          <button
            type="button"
            onClick={onClose}
            className="dialog-close p-1 rounded hover:bg-[var(--bg-hover)] transition-colors cursor-pointer"
            aria-label={t('common.close')}
          >
            <X className="w-3.5 h-3.5" />
          </button>
        )}
      </div>
    </div>
  );
};
