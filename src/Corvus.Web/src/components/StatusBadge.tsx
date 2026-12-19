import React from 'react';
import { useI18n } from '../i18n';

interface StatusBadgeProps {
  status: 'healthy' | 'degraded' | 'down' | 'unknown' | string;
  className?: string;
}

export const StatusBadge: React.FC<StatusBadgeProps> = ({ status, className = '' }) => {
  const { t } = useI18n();

  const config = {
    healthy: {
      label: t('status.healthy'),
      color: 'bg-status-up',
      text: 'text-status-up',
      border: 'border-status-up/30',
      bg: 'bg-status-up/10'
    },
    degraded: {
      label: t('status.degraded'),
      color: 'bg-status-warn',
      text: 'text-status-warn',
      border: 'border-status-warn/30',
      bg: 'bg-status-warn/10'
    },
    down: {
      label: t('status.down'),
      color: 'bg-status-down',
      text: 'text-status-down',
      border: 'border-status-down/30',
      bg: 'bg-status-down/10'
    },
    unknown: {
      label: t('status.unknown'),
      color: 'bg-text-muted',
      text: 'text-text-muted',
      border: 'border-text-muted/30',
      bg: 'bg-text-muted/10'
    }
  }[status.toLowerCase()] || {
    label: status,
    color: 'bg-text-muted',
    text: 'text-text-muted',
    border: 'border-text-muted/30',
    bg: 'bg-text-muted/10'
  };

  return (
    <span
      className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-medium border ${config.bg} ${config.border} ${config.text} ${className}`}
    >
      <span className={`w-1.5 h-1.5 rounded-full ${config.color}`} />
      {config.label}
    </span>
  );
};
