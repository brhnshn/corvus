import React, { useEffect, useRef, useState } from 'react';
import { PanelMode, readLayout } from './layoutMode';
import { StatusDot } from '../ui/StatusDot';
import { systemStatusToDot } from '../../hooks/useActiveSystemStatus';
import { useI18n } from '../../i18n';
import { Sidebar, type PageId } from '../Sidebar';
import { BottomNav } from '../BottomNav';
import { ToastProvider } from '../ui/Toast';
import { Header } from './Header';
import { useActiveSystemStatus, useActiveSystem } from '../../hooks';

export interface AppLayoutProps {
  children: React.ReactNode;
  currentPage: PageId;
  onSelectPage: (page: PageId) => void;
  username?: string | null;
  role?: string | null;
  onLogout?: () => void;
  onOpenCommandPalette?: () => void;
  onRefresh?: () => void;
  isRefreshing?: boolean;
}

export const AppLayout: React.FC<AppLayoutProps> = ({
  children,
  currentPage,
  onSelectPage,
  username,
  role,
  onLogout,
  onOpenCommandPalette,
  onRefresh,
  isRefreshing = false,
}) => {
  const { systemName: activeSystemName } = useActiveSystem();

  const { t } = useI18n();
  const [panel, setPanel] = useState(readLayout);
  function switchLayout() {
    try { localStorage.setItem('corvus_layout', panel ? 'classic' : 'panel'); }
    catch { /* Still allow a temporary preview if storage is disabled. */ }
    setPanel(!panel);
  }
  const activeSystemStatus = useActiveSystemStatus();

  // Sayfa değişince yeni sayfa önceki sayfanın kaydırma konumunda açılmasın
  const pageBodyRef = useRef<HTMLElement>(null);
  useEffect(() => {
    pageBodyRef.current?.scrollTo?.({ top: 0 });
  }, [currentPage, panel]);

  return (
    <ToastProvider>
      <div data-layout="kuzgun" className="shell selection:bg-[var(--cloud-300)] selection:text-[var(--bg-canvas)]">
        {/* Desktop & Collapsible Sidebar - Permanently Visible */}
        <Sidebar
          currentPage={currentPage}
          onSelectPage={onSelectPage}
          onOpenCommandPalette={onOpenCommandPalette}
          activeSystemName={activeSystemName}
          activeSystemStatus={activeSystemStatus}
        />

        {/* Main Workspace Area (Header + Scrollable Page Body) */}
        <div className="workspace">
          <Header
            panel={panel}
            switchLayout={currentPage === 'dashboard' ? switchLayout : undefined}
            currentPage={currentPage}
            onSelectPage={onSelectPage}
            activeSystemName={activeSystemName}
            activeSystemStatus={activeSystemStatus}
            onRefresh={onRefresh}
            isRefreshing={isRefreshing}
            username={username}
            role={role}
            onLogout={onLogout}
          />

          <main ref={pageBodyRef} className="page-body" data-page={currentPage}>
            <div key={currentPage} className={`w-full mx-auto pb-6 lg:pb-12 ${currentPage === 'systems' ? 'max-w-[1440px]' : currentPage === 'settings' ? 'max-w-5xl' : 'max-w-[1440px]'}`}>
              <PanelMode.Provider value={panel}>{children}</PanelMode.Provider>
            </div>
          </main>
          <div className="cv-context">
            <span><StatusDot status={systemStatusToDot(activeSystemStatus)} size={7} />
              <b>{activeSystemName}</b></span>
            <span>{currentPage === 'systems' ? t('nav.fleet') : t('nav.activeNode')}</span>
          </div>
          <BottomNav currentPage={currentPage} onSelectPage={onSelectPage} panel={panel}
            systemName={activeSystemName} switchLayout={currentPage === 'dashboard' ? switchLayout : undefined} onLogout={onLogout}
            onRefresh={onRefresh} isRefreshing={isRefreshing} onOpenCommandPalette={onOpenCommandPalette} />
        </div>
      </div>
    </ToastProvider>
  );
};
