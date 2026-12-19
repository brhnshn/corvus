import { useAccess } from '../../hooks/useCapabilities';
import { TargetAccess } from '../TargetAccess';
import React from 'react';
import type { PageId } from '../Sidebar';

const HostTerminalPage = React.lazy(() => import('../../pages/HostTerminal').then(m => ({ default: m.HostTerminalPage })));

const SystemTools = React.lazy(() => import('../../pages/SystemTools').then(m => ({ default: m.SystemTools })));

const BackupsPage = React.lazy(() => import('../../pages/Backups').then(m => ({ default: m.BackupsPage })));

const AutomationsPage = React.lazy(() => import('../../pages/Automations').then(m => ({ default: m.AutomationsPage })));

const FilesPage = React.lazy(() => import('../../pages/Files').then(m => ({ default: m.FilesPage })));

// Lazy loaded page components passed down from App or imported directly
interface AppRouterProps {
  currentPage: PageId;
  selectedContainerId: string | null;
  initialAction?: string | null;
  isAdmin: boolean;
  username?: string | null;
  role?: string | null;
  onNavigate: (page: PageId, containerId?: string | null, tab?: string | null) => void;
  DashboardPage: React.ComponentType<{ onNavigate: (page: PageId, containerId?: string | null, tab?: string | null) => void }>;
  ServicesPage: React.ComponentType<{ isAdmin?: boolean; role?: string | null }>;
  ContainersPage: React.ComponentType<{ isAdmin: boolean; role?: string | null; initialAction?: string | null; onNavigateToDetail: (id: string, tab?: string) => void }>;
  ContainerDetailPage: React.ComponentType<{ containerId: string; onBack: () => void; isAdmin: boolean; role?: string | null }>;
  DeploymentsPage: React.ComponentType<{ isAdmin: boolean }>;
  SystemsPage: React.ComponentType<{ isAdmin: boolean; username?: string | null; role?: string | null; onNavigate?: (page: PageId, containerId?: string | null, tab?: string | null) => void }>;
  SystemMetricsPage: React.ComponentType<{}>;
  UptimePage: React.ComponentType<{}>;
  ActivityTimelinePage: React.ComponentType<{}>;
  SettingsPage: React.ComponentType<{ isAdmin?: boolean; username?: string | null; role?: string | null }>;
  ProfilePage: React.ComponentType<{ username?: string; role?: string; onNavigate?: (page: PageId) => void }>;
}

export const AppRouter: React.FC<AppRouterProps> = ({
  currentPage,
  selectedContainerId,
  initialAction,
  isAdmin,
  username,
  role,
  onNavigate,
  DashboardPage,
  ServicesPage,
  ContainersPage,
  ContainerDetailPage,
  DeploymentsPage,
  SystemsPage,
  SystemMetricsPage,
  UptimePage,
  ActivityTimelinePage,
  SettingsPage,
  ProfilePage,
}) => {
  const { allows, status } = useAccess();
  const canManage = isAdmin && allows('docker.manage');
  switch (currentPage) {
    case 'terminal':
      return <HostTerminalPage />;
    case 'system':
      return <SystemTools />;
    case 'backups':
      return <BackupsPage />;
    case 'automation':
      return <AutomationsPage />;
    case 'files':
      return <FilesPage />;
    case 'dashboard':
      return <DashboardPage onNavigate={onNavigate} />;
    case 'services':
      return <ServicesPage isAdmin={isAdmin} role={role} />;
    case 'containers':
      if (!allows('docker.read') && status !== 'upgrade_required') return <TargetAccess features={['docker', 'compose']} />;
      if (selectedContainerId) {
        return (
          <ContainerDetailPage
            containerId={selectedContainerId}
            onBack={() => onNavigate('containers')}
            key={String(canManage)}
            isAdmin={canManage}
            role={role}
          />
        );
      }
      return (
        <ContainersPage
          key={String(canManage)}
          isAdmin={canManage}
          role={role}
          initialAction={initialAction}
          onNavigateToDetail={(id, tab) => onNavigate('containers', id, tab)}
        />
      );
    case 'deployments':
      return <DeploymentsPage isAdmin={canManage} />;
    case 'systems':
      return <SystemsPage isAdmin={isAdmin} username={username} role={role} onNavigate={onNavigate} />;
    case 'metrics':
      return <SystemMetricsPage />;
    case 'uptime':
      return <UptimePage />;
    case 'activity':
      return <ActivityTimelinePage />;
    case 'settings':
      return <SettingsPage isAdmin={isAdmin} username={username} role={role} />;
    case 'profile':
      return <ProfilePage username={username ?? undefined} role={role ?? undefined} onNavigate={onNavigate} />;
    default:
      return <DashboardPage onNavigate={onNavigate} />;
  }
};
