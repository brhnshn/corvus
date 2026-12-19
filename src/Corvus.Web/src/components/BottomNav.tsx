import { pageVisible, useToolScope } from '../hooks/useToolScope';
import { FolderOpen } from 'lucide-react';
import { Workflow } from 'lucide-react';
import { ArchiveRestore } from 'lucide-react';
import { MonitorCog } from 'lucide-react';
import { SquareTerminal } from 'lucide-react';
import { useRef, useState } from 'react';
import {
  Activity, Boxes, X, ChartNoAxesColumn, Clock, Ellipsis, History,
  LayoutDashboard, LogOut, PanelsTopLeft, RefreshCw, Rocket, Search,
  Server, Settings, UserRound, type LucideIcon,
} from 'lucide-react';
import { useI18n } from '../i18n';
import * as Dialog from '@radix-ui/react-dialog';
import { LanguageSwitch } from './LanguageSwitch';
import type { PageId } from './Sidebar';

interface BottomNavProps {
  currentPage: PageId;
  onSelectPage: (page: PageId) => void;
  onOpenCommandPalette?: () => void;
  onRefresh?: () => void;
  onLogout?: () => void;
  isRefreshing?: boolean;
  systemName?: string;
  panel?: boolean;
  switchLayout?: () => void;
}

interface NavItem {
  id: PageId;
  label: string;
  full?: string;
  icon: LucideIcon;
}

export function BottomNav({
  currentPage, onSelectPage, onOpenCommandPalette, onRefresh, isRefreshing,
  systemName, panel, switchLayout, onLogout,
}: BottomNavProps) {
  const { t } = useI18n();
  const scope = useToolScope();
  const [open, setOpen] = useState(false);
  const pendingSearch = useRef(false);
  const main: NavItem[] = [
    { id: 'dashboard', label: t('panel.overview'), full: t('nav.dashboard'), icon: LayoutDashboard },
    { id: 'systems', label: t('nav.systems'), full: t('nav.fleet'), icon: Server },
    { id: 'containers', label: 'Docker', full: t('nav.containers'), icon: Boxes },
    { id: 'services', label: t('nav.services'), icon: Activity },
  ];
  const more: NavItem[] = [
    { id: 'metrics', label: t('nav.metricsShort'), full: t('nav.metrics'), icon: ChartNoAxesColumn },
    { id: 'uptime', label: t('nav.uptime'), icon: Clock },
    { id: 'deployments', label: t('nav.deployments'), icon: Rocket },
    { id: 'activity', label: t('nav.activityShort'), full: t('nav.activity'), icon: History },
    { id: 'terminal', label: t('nav.terminal'), icon: SquareTerminal },
    { id: 'system', label: t('nav.system'), icon: MonitorCog },
    { id: 'backups', label: t('nav.backups'), icon: ArchiveRestore },
    { id: 'automation', label: t('nav.automation'), icon: Workflow },
    { id: 'files', label: t('nav.files'), icon: FolderOpen },
    { id: 'settings', label: t('nav.settings'), icon: Settings },
  ];
  function item({ id, label, full, icon: Icon }: NavItem, inMenu = false) {
    return (
      <button key={id} type="button" className={inMenu ? 'du-btn du-btn-ghost' : undefined}
        aria-current={currentPage === id ? 'page' : undefined} title={full || label}
        data-nav={id} onClick={() => { setOpen(false); onSelectPage(id); }}>
        <Icon aria-hidden="true"/><span className={inMenu ? undefined : 'du-dock-label'}>{label}</span>
      </button>
    );
  }
  return (
    <Dialog.Root open={open} onOpenChange={setOpen}>
      <nav className="du-dock cv-dock" aria-label={t('nav.navigation')}>
        {main.map(entry => item(entry))}
        <Dialog.Trigger type="button"
          className={currentPage === 'profile' || more.some(entry => entry.id === currentPage)
            ? 'dock-more du-dock-active' : 'dock-more'}>
          <Ellipsis aria-hidden="true"/><span className="du-dock-label">{t('panel.more')}</span>
        </Dialog.Trigger>
      </nav>
      <Dialog.Portal>
        <Dialog.Overlay className="cv-scrim"/>
        <Dialog.Content className="cv-drawer" onCloseAutoFocus={(event) => {
          // Release the drawer's focus trap before focusing the command palette.
          if (pendingSearch.current && onOpenCommandPalette) {
            pendingSearch.current = false;
            event.preventDefault();
            onOpenCommandPalette();
          }
        }}>
          <div className="flex justify-between items-center gap-2 mb-3">
            <div className="min-w-0">
              <Dialog.Title className="font-semibold text-lg">{t('panel.more')}</Dialog.Title>
              <Dialog.Description className="text-xs truncate">{systemName || t('nav.navigation')}</Dialog.Description>
            </div>
            <Dialog.Close className="du-btn du-btn-circle du-btn-ghost" aria-label={t('common.close')}><X/></Dialog.Close>
          </div>
          <div className="dock-grid">
            {more.filter(entry => pageVisible(entry.id, scope)).map(entry => item(entry, true))}
            {item({ id: 'profile', label: t('nav.profileShort'), icon: UserRound }, true)}
          </div>
          <div className="dock-tools">
            {onOpenCommandPalette && <button type="button" onClick={() => { pendingSearch.current = true; setOpen(false); }}>
              <Search />{t('common.search')}</button>}
            {onRefresh && <button type="button" disabled={isRefreshing} onClick={() => { setOpen(false); onRefresh(); }}>
              <RefreshCw />{t('common.refresh')}</button>}
            {switchLayout && <button type="button" onClick={() => { setOpen(false); switchLayout(); }}>
              <PanelsTopLeft />{panel ? t('panel.classic') : t('panel.preview')}</button>}
            <a href="/status" target="_blank" rel="noopener noreferrer">{t('nav.liveStatus')} ↗</a>
            <LanguageSwitch />
            {onLogout && (
              <Dialog.Close type="button" onClick={onLogout}>
                <LogOut aria-hidden="true" />{t('nav.logout')}
              </Dialog.Close>
            )}
          </div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
