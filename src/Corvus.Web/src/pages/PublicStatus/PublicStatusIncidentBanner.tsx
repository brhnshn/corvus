import React from 'react';
import { AlertOctagon, AlertTriangle, Info, Wrench, Pin, CheckCircle2, Clock } from 'lucide-react';
import type { ServiceIncident } from '../../types';
import { useI18n } from '../../i18n';

interface PublicStatusIncidentBannerProps {
  incidents?: ServiceIncident[];
}

export const PublicStatusIncidentBanner: React.FC<PublicStatusIncidentBannerProps> = ({ incidents }) => {
  const { t } = useI18n();

  if (!incidents || incidents.length === 0) {
    return null;
  }

  const getSeverityStyle = (severity: string) => {
    switch (severity) {
      case 'critical':
        return {
          container: 'surface border-status-down/40 text-text-primary',
          badge: 'bg-status-down/20 text-status-down border-status-down/40',
          icon: <AlertOctagon className="w-5 h-5 text-status-down shrink-0 mt-0.5" />
        };
      case 'maintenance':
        return {
          container: 'surface border-cloud-200/40 text-text-primary',
          badge: 'bg-cloud-200/20 text-cloud-200 border-cloud-200/40',
          icon: <Wrench className="w-5 h-5 text-cloud-200 shrink-0 mt-0.5" />
        };
      case 'warning':
        return {
          container: 'surface border-status-warn/40 text-text-primary',
          badge: 'bg-status-warn/20 text-status-warn border-status-warn/40',
          icon: <AlertTriangle className="w-5 h-5 text-status-warn shrink-0 mt-0.5" />
        };
      case 'info':
      default:
        return {
          container: 'surface border-white/20 text-text-primary',
          badge: 'bg-white/10 text-cloud-200 border-white/20',
          icon: <Info className="w-5 h-5 text-cloud-200 shrink-0 mt-0.5" />
        };
    }
  };

  const getStatusText = (status: string) => {
    switch (status) {
      case 'investigating':
        return t('incidents.statuses.investigating');
      case 'identified':
        return t('incidents.statuses.identified');
      case 'monitoring':
        return t('incidents.statuses.monitoring');
      case 'resolved':
        return t('incidents.statuses.resolved');
      default:
        return status;
    }
  };

  return (
    <div className="space-y-3">
      {incidents.map((incident) => {
        const style = getSeverityStyle(incident.severity);
        const isResolved = incident.status === 'resolved';

        return (
          <div
            key={incident.id}
            className={`p-4 sm:p-5 rounded-[20px] border shadow-lg transition-all ${style.container} ${
              isResolved ? 'opacity-80' : ''
            }`}
          >
            <div className="flex items-start gap-3.5">
              {style.icon}
              <div className="flex-1 min-w-0">
                <div className="flex flex-wrap items-center gap-2 mb-1">
                  {incident.isPinned && (
                    <span className="inline-flex items-center gap-1 text-[11px] px-2 py-0.5 rounded-[8px] bg-white/[0.08] text-cloud-200 font-medium border border-white/15">
                      <Pin className="w-3 h-3" />
                      <span>{t('incidents.pinnedBadge')}</span>
                    </span>
                  )}
                  <span
                    className={`text-[11px] px-2.5 py-0.5 rounded-[8px] border font-semibold font-mono uppercase tracking-wider ${style.badge}`}
                  >
                    {incident.severity}
                  </span>
                  <span
                    className={`inline-flex items-center gap-1 text-[11px] px-2.5 py-0.5 rounded-[8px] border font-medium ${
                      isResolved
                        ? 'bg-status-up/15 text-status-up border-status-up/30'
                        : 'bg-white/[0.06] text-text-secondary border-white/10'
                    }`}
                  >
                    {isResolved ? <CheckCircle2 className="w-3 h-3" /> : <Clock className="w-3 h-3" />}
                    <span>{getStatusText(incident.status)}</span>
                  </span>
                </div>

                <h3 className="text-sm sm:text-base font-bold text-text-primary mt-1">{incident.title}</h3>

                {incident.message && (
                  <p className="text-xs sm:text-sm text-text-secondary mt-1.5 whitespace-pre-wrap leading-relaxed">
                    {incident.message}
                  </p>
                )}

                <div className="flex flex-wrap items-center gap-4 text-[11px] text-text-secondary font-mono mt-3 pt-2.5 border-t border-white/10">
                  <span>
                    {t('incidents.startedAt')}: {new Date(incident.createdAt).toLocaleString()}
                  </span>
                  {incident.resolvedAt && (
                    <span className="text-status-up">
                      {t('incidents.statuses.resolved')}: {new Date(incident.resolvedAt).toLocaleString()}
                    </span>
                  )}
                </div>
              </div>
            </div>
          </div>
        );
      })}
    </div>
  );
};
