import { ToolScopeContext, pageVisible, type ToolScope } from './hooks/useToolScope';
import { CapabilityContext, useCapabilities } from './hooks/useCapabilities';
import React, { useEffect, useState, Suspense } from 'react';
import { refreshVisibleData } from './hooks/useLoadEffect';
import { invalidateCache } from './api/client';
import { AppLayout } from './components/layout/AppLayout';
import { RegistrationPromptModal } from './components/RegistrationPromptModal';
import { useI18n } from './i18n';
import { 
  useCommandPalette, 
  CommandPaletteModal, 
  fetchCommandItems, 
  type CommandItem 
} from './components/common/CommandPalette';
import { PageTransition } from './components/common/PageTransition';
import { useToast } from './components/ui/ToastContext';
import { ChunkErrorBoundary } from './components/common/ChunkErrorBoundary';
import { PageLoader } from './components/common/PageLoader';
import { useActiveSystem } from './hooks/useActiveSystem';
import { useAppNavigation } from './hooks/useAppNavigation';
import { useSetupGate, RevisitSetup } from './hooks/useSetupGate';
import { useAuthStatus } from './hooks/useAuthStatus';
import { useEventStream } from './hooks/useEventStream';
import { useDocumentTitle } from './hooks/useDocumentTitle';
import { AppRouter } from './components/layout/AppRouter';
import {
  DashboardPage,
  ServicesPage,
  ContainersPage,
  DeploymentsPage,
  SystemsPage,
  SystemMetricsPage,
  UptimePage,
  SettingsPage,
  ProfilePage,
  ContainerDetailPage,
  ActivityTimelinePage,
  AuthPage,
  PublicStatus,
} from './lazyPages';

const SetupWizard = React.lazy(() => import('./pages/Setup'));

export const App: React.FC = () => {
  const { t } = useI18n();
  const toast = useToast();
  const isStatusPath = window.location.pathname === '/status' || window.location.pathname.startsWith('/status');

  const {
    authStatus,
    authLoading,
    checkAuth,
    showRegPrompt,
    setShowRegPrompt,
    handleAuthSuccess,
    handleLogout,
    handleRegistrationDisabled,
  } = useAuthStatus(isStatusPath);

  const gate = useSetupGate(authStatus, isStatusPath);
  const { systemId } = useActiveSystem();
  const { currentPage, selectedContainerId, initialAction, navigateTo } = useAppNavigation();
  const { isOpen: isCmdOpen, open: openCmd, close: closeCmd } = useCommandPalette();
  const [refreshing, setRefreshing] = useState(false);
  const refreshPage = React.useCallback(async () => {
    setRefreshing(true);
    invalidateCache();
    try {
      await refreshVisibleData();
    } catch {
      toast.error(t('common.error'));
    } finally {
      setRefreshing(false);
    }
  }, [t, toast]);
  const authenticated = !gate.wizard && !gate.loading && !gate.failed && !isStatusPath && !authLoading && !!authStatus &&
    (authStatus.authEnabled === false || authStatus.isAuthenticated === true);
  const access = useCapabilities(systemId, authStatus?.authEnabled === false || authStatus?.role === 'admin', authenticated);
  const canManageDocker = access.allows('docker.manage');
  const canPrune = systemId === 'local-host' && canManageDocker;
  const canReadDocker = access.allows('docker.read');
  const toolScope: ToolScope = authStatus?.authEnabled && authStatus.role === 'admin'
    ? (systemId === 'local-host' ? 'local-admin' : 'remote-admin') : 'viewer';
  const commandScope = React.useMemo(() => ({
    systemId, isCmdOpen, authenticated, role: authStatus?.role, username: authStatus?.username,
    canReadDocker, canManageDocker, canPrune, toolScope,
  }), [systemId, isCmdOpen, authenticated, authStatus?.role, authStatus?.username, canReadDocker, canManageDocker, canPrune, toolScope]);
  const [commands, setCommands] = useState<{ scope: typeof commandScope; items: CommandItem[] }>();

  useEventStream({
    isStatusPath,
    authLoading: Boolean(authLoading || gate.loading || gate.wizard || gate.failed),
    authEnabled: authStatus?.authEnabled,
    isAuthenticated: authStatus?.isAuthenticated,
  });

  useDocumentTitle({
    currentPage,
    selectedContainerId,
    isStatusPath,
    authStatus,
  });

  // Komut paleti açıldığında taze öğeleri yükle (Tüm hook'lar erken return'lerden ÖNCE olmalıdır)
  useEffect(() => {
    if (commandScope.isCmdOpen && commandScope.authenticated) {
      const { canReadDocker, canManageDocker, canPrune } = commandScope;
      let cancelled = false;
      fetchCommandItems({
        t,
        onNavigate: navigateTo,
        onRefreshData: refreshPage,
        canReadDocker,
        canManageDocker,
        toast,
      }).then(items => {
        if (!cancelled) setCommands({
          scope: commandScope,
          items: items.filter(item =>
            (!item.id.startsWith('page-') || pageVisible(item.id.slice(5), commandScope.toolScope)) &&
            (item.id !== 'action-prune' || canPrune) && (!item.id.startsWith('container-') || canReadDocker)
          ),
        });
      });
      return () => { cancelled = true; };
    }
  }, [commandScope, t, navigateTo, toast, refreshPage]);

  // Roadmap 1.6: Halka Açık Şifresiz Durum Sayfası
  if (isStatusPath) {
    return (
      <ChunkErrorBoundary>
        <Suspense fallback={<PageLoader />}>
          <PublicStatus />
        </Suspense>
      </ChunkErrorBoundary>
    );
  }

  if (authLoading || gate.loading) {
    return (
      <div className="min-h-screen bg-black flex items-center justify-center">
        <div className="flex flex-col items-center gap-3">
          <div className="w-8 h-8 border-2 border-white/20 border-t-white rounded-full animate-spin" />
          <span className="text-xs text-white/50 font-mono tracking-wider">{t('common.loading')}</span>
        </div>
      </div>
    );
  }

  if (gate.failed || !authStatus || typeof authStatus.authEnabled !== 'boolean') {
    return (
      <main role="alert" className="min-h-screen flex flex-col items-center justify-center gap-4">
        <p>{t('common.authUnavailable')}</p>
        <button type="button" className="btn btn-cloud" onClick={() => checkAuth()}>{t('common.retry')}</button>
      </main>
    );
  }

  if (gate.wizard) {
    return <ChunkErrorBoundary>
      <Suspense fallback={<PageLoader />}>
        <SetupWizard key={gate.wizard.needsClaim ? 'claim' : 'setup'} initial={gate.wizard}
          refresh={checkAuth} close={() => { gate.close(); void checkAuth(); }} />
      </Suspense>
    </ChunkErrorBoundary>;
  }

  // Auth aktif ve kullanıcı giriş yapmamış ise Login/Register sayfasını göster
  if (authStatus && authStatus.authEnabled && !authStatus.isAuthenticated) {
    return (
      <Suspense fallback={<PageLoader />}>
        <AuthPage authStatus={authStatus} onAuthSuccess={handleAuthSuccess} />
      </Suspense>
    );
  }

  const isAdmin = !authStatus?.authEnabled || authStatus?.role === 'admin';

  return (
    <ToolScopeContext.Provider value={toolScope}>
    <RevisitSetup.Provider value={gate.revisit}>
    <AppLayout
      currentPage={currentPage}
      onSelectPage={navigateTo}
      username={authStatus?.username}
      role={authStatus?.role}
      onLogout={authStatus?.authEnabled ? handleLogout : undefined}
      onOpenCommandPalette={openCmd}
      isRefreshing={refreshing}
      onRefresh={currentPage === 'settings' || currentPage === 'profile' ? undefined : refreshPage}
    >
      <ChunkErrorBoundary>
        <Suspense fallback={<PageLoader />}>
          <CapabilityContext.Provider value={access}>
          <PageTransition pageKey={`${currentPage}-${selectedContainerId || 'root'}`}>
            <AppRouter
              key={currentPage === 'services' ? 'services' : systemId}
              currentPage={currentPage}
              selectedContainerId={selectedContainerId}
              initialAction={initialAction}
              isAdmin={isAdmin}
              username={authStatus?.username}
              role={authStatus?.role}
              onNavigate={navigateTo}
              DashboardPage={DashboardPage}
              ServicesPage={ServicesPage}
              ContainersPage={ContainersPage}
              ContainerDetailPage={ContainerDetailPage}
              DeploymentsPage={DeploymentsPage}
              SystemsPage={SystemsPage}
              SystemMetricsPage={SystemMetricsPage}
              UptimePage={UptimePage}
              ActivityTimelinePage={ActivityTimelinePage}
              SettingsPage={SettingsPage}
              ProfilePage={ProfilePage}
            />
          </PageTransition>
          </CapabilityContext.Provider>
        </Suspense>
      </ChunkErrorBoundary>

      {/* Komut Paleti Modal */}
      <CommandPaletteModal
        isOpen={isCmdOpen}
        onClose={closeCmd}
        items={commands?.scope === commandScope ? commands.items : []}
      />

      {/* Kayıtları kapatma öneri modalı */}
      <RegistrationPromptModal
        isOpen={showRegPrompt}
        onClose={() => setShowRegPrompt(false)}
        onDisabled={handleRegistrationDisabled}
      />
    </AppLayout>
    </RevisitSetup.Provider>
    </ToolScopeContext.Provider>
  );
};

export default App;
