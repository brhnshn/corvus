import React from 'react';

export type StatusType = 'ok' | 'warn' | 'err' | 'neutral' | 'info';

export interface PillProps {
  status: StatusType;
  label: string;
  sublabel?: string;
  showDot?: boolean;
  className?: string;
}

export const Pill: React.FC<PillProps> = ({
  status,
  label,
  sublabel,
  showDot = true,
  className = '',
}) => {
  const statusStyles = {
    ok: 'bg-status-up/16 text-status-up border-status-up/30',
    warn: 'bg-status-warn/16 text-status-warn border-status-warn/30',
    err: 'bg-status-down/16 text-status-down border-status-down/30',
    info: 'bg-cloud-200/16 text-cloud-200 border-cloud-200/30',
    neutral: 'bg-white/10 text-text-secondary border-white/15',
  }[status];

  const dotBg = {
    ok: 'bg-status-up',
    warn: 'bg-status-warn',
    err: 'bg-status-down',
    info: 'bg-cloud-200',
    neutral: 'bg-text-secondary',
  }[status];

  return (
    <span
      className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-[12px] text-[11px] font-semibold border ${statusStyles} select-none ${className}`}
    >
      {showDot && (
        <span
          className={`w-1.5 h-1.5 rounded-full shrink-0 ${dotBg} ${
            status === 'ok' ? 'animate-dot-pulse' : ''
          }`}
        />
      )}
      <span>{label}</span>
      {sublabel && <span className="opacity-70 font-mono text-[10px] ml-0.5">({sublabel})</span>}
    </span>
  );
};
