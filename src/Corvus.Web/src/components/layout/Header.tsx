import React from 'react';
import { LogOut, PanelsTopLeft, RefreshCw, User as UserIcon } from 'lucide-react';
import { StatusDot } from '../ui/StatusDot';
import { LanguageSwitch } from '../LanguageSwitch';
import { useI18n } from '../../i18n';
import { getPageTitle } from '../../utils/pageTitle';
import type { PageId } from '../Sidebar';
import type { SystemStatus } from '../../types/systems';
import { systemStatusToDot } from '../../hooks/useActiveSystemStatus';

export interface HeaderProps {
  currentPage: PageId;
  panel?: boolean;
  switchLayout?: () => void;
  onSelectPage: (page: PageId) => void;
  activeSystemName?: string | null;
  activeSystemIp?: string | null;
  activeSystemStatus?: SystemStatus | null;
  onRefresh?: () => void;
  isRefreshing?: boolean;
  username?: string | null;
  role?: string | null;
  onLogout?: () => void;
}

export const Header: React.FC<HeaderProps> = ({
  currentPage, panel, switchLayout,
  onSelectPage,
  activeSystemName,
  activeSystemIp,
  activeSystemStatus = null,
  onRefresh,
  isRefreshing = false,
  username,
  onLogout,
}) => {
  const { t } = useI18n();
  const currentTitle = getPageTitle(currentPage, t) || 'Corvus';
  const displayHost = activeSystemName || 'Host';
  const displayContext = activeSystemIp ? `${displayHost} (${activeSystemIp})` : displayHost;

  return (
    <header className="header">
      {/* Left: Page Title + Context */}
      <div className="header-left min-w-0">
        <h1 className="page-title truncate">{currentTitle}</h1>
        {currentPage !== 'systems' && (
          <>
            <span style={{ color: 'var(--border-strong)' }}>/</span>
            <div className="header-context truncate">
              <StatusDot status={systemStatusToDot(activeSystemStatus)} size={6} />
              <span className="truncate">{displayContext}</span>
            </div>
          </>
        )}
      </div>

      {/* Right: Refresh, Language, Profile */}
      <div className="header-actions">
        {switchLayout && (
          <button type="button" className="btn btn-sm" onClick={switchLayout}>
            <PanelsTopLeft size={15}/>{panel ? t('panel.classic') : t('panel.preview')}
          </button>
        )}
        {/* Refresh button */}
        {onRefresh && (
          <button
            type="button"
            onClick={onRefresh}
            disabled={isRefreshing}
            className="btn btn-sm"
            aria-label={t('common.refresh')} title={t('common.refresh')}
          >
            <RefreshCw className={`w-3.5 h-3.5 ${isRefreshing ? 'animate-spin' : ''}`} />
            <span className="hidden xl:inline">{t('common.refresh')}</span>
          </button>
        )}

        {/* Language switch */}
        <div className="hidden sm:block">
          <LanguageSwitch />
        </div>

        {/* Profile button */}
        <button
          type="button"
          onClick={() => onSelectPage('profile')}
          className={`btn btn-sm ${currentPage === 'profile' ? 'btn-cloud' : ''}`}
          aria-label={t('nav.userProfile')} title={t('nav.userProfile')}
        >
          <UserIcon className="w-3.5 h-3.5" />
          <span className="hidden xl:inline-block max-w-28 truncate font-mono">{username || t('common.user')}</span>
        </button>
        {onLogout && (
          <button type="button" className="btn btn-sm" onClick={onLogout}
            aria-label={t('nav.logout')} title={t('nav.logout')}>
            <LogOut size={16} aria-hidden="true" />
          </button>
        )}
      </div>
    </header>
  );
};
