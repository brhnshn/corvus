import React from 'react';
import { ShieldCheck, ShieldAlert, ShieldX } from 'lucide-react';
import { useI18n } from '../../i18n';

export interface SslBadgeProps {
  daysRemaining?: number | null;
  isValid?: boolean;
  className?: string;
}

export const SslBadge: React.FC<SslBadgeProps> = ({
  daysRemaining,
  isValid = true,
  className = '',
}) => {
  const { t } = useI18n();

  if (daysRemaining === undefined || daysRemaining === null) {
    return null;
  }

  const status = !isValid || daysRemaining < 7 ? 'err' : daysRemaining <= 30 ? 'warn' : 'ok';

  const badgeStyles = {
    ok: 'text-status-up bg-status-up/12 border-status-up/30',
    warn: 'text-status-warn bg-status-warn/12 border-status-warn/30',
    err: 'text-status-down bg-status-down/12 border-status-down/30',
  }[status];

  const Icon = status === 'ok' ? ShieldCheck : status === 'warn' ? ShieldAlert : ShieldX;

  return (
    <span
      className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-[10px] border font-mono text-[11px] font-medium select-none ${badgeStyles} ${className}`}
    >
      <Icon className="w-3.5 h-3.5 shrink-0" />
      <span>
        {daysRemaining <= 0
          ? t('ssl.expired')
          : t('ssl.daysRemaining', { days: daysRemaining })}
      </span>
    </span>
  );
};
