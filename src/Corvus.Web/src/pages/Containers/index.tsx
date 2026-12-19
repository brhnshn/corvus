import { DEFAULT_SYSTEM_ID } from "../../hooks/activeSystemStore";
import { DockerInventory } from './DockerInventory';
import { ComposeInventory } from './ComposeInventory';
import { projectCanOpen, useComposeInventory } from './useComposeInventory';
import { TargetAccess } from '../../components/TargetAccess';
import { useAccess } from '../../hooks/useCapabilities';
import React from 'react';
import type { DockerContainer } from '../../api/client';
import { ContainerList } from './ContainerList';
import { ComposeStackGroup } from './ComposeStackGroup';
import { ContainersHeader } from './ContainersHeader';
import { ContainersStats } from './ContainersStats';
import { ContainersModals } from './ContainersModals';
import { ContainersToolbar } from './ContainersToolbar';
import { ContainersFilterChips } from './ContainersFilterChips';
import { ContainersEmptyStates } from './ContainersEmptyStates';
import { PageStage, MotionItem } from '../../components/ui/MotionStage';
import { useEntityGrouping, deriveSmartGroup } from '../../utils/grouping';
import { useContainersPageState } from './useContainersPageState';
import { useActiveSystem } from '../../hooks';

const emptyContainers: DockerContainer[] = [];
const containerId = (c: DockerContainer) => c.Id;
const containerName = (c: DockerContainer) => (c.Names?.[0] || c.Id || 'unknown').replace(/^\//, '');
const containerCategory = (c: DockerContainer) =>
  deriveSmartGroup(containerName(c), c.Labels?.['com.docker.compose.project']);

export interface ContainersPageProps {
  isAdmin?: boolean;
  role?: string | null;
  onNavigateToDetail?: (id: string, defaultTab?: string) => void;
  initialAction?: string | null;
}

export const ContainersPage: React.FC<ContainersPageProps> = ({ 
  isAdmin = true,
  role,
  onNavigateToDetail,
  initialAction
}) => {
  const isViewer = role === 'viewer';
  const effectiveIsAdmin = isAdmin && !isViewer;

  const { systemId, systemName: activeSystemName } = useActiveSystem();

  const local = systemId === DEFAULT_SYSTEM_ID;
  const pageState = useContainersPageState({ initialAction });
  const {
    containers,
    statsMap,
    loading,
    refreshing,
    search,
    setSearch,
    actionInProgress,
    setSelectedInspectContainer,
    setImageUpdateContainer,
    setSheetContainer,
    setComposeConfigProject,
    selectedTag,
    setSelectedTag,
    selectedState,
    setSelectedState,
    setShowPruneModal,
    viewMode,
    setViewMode,
    setDeletingContainer,
    setDeleteForce,
    setDeleteVolumes,
    loadContainers,
    handleAction,
    tagsWithCounts,
    filteredContainers,
    handleTriggerDeploy
  } = pageState;

  const { allows, status, admin } = useAccess();
  const listScope = JSON.stringify([systemId, search, selectedTag, selectedState]);
  const showInventory = viewMode === 'compose' && admin && !isViewer && allows('docker.read');
  const { projects, refreshInventory } = useComposeInventory(systemId, showInventory);
  const canOpenProject = (name: string) => allows('compose.files') && projectCanOpen(projects, name, local);
  const refresh = () => {
    void loadContainers(true);
    void refreshInventory();
  };

  // Ortak Gruplandırma & Compose Stack Motoru
  const {
    groups,
    collapsed,
    toggleCollapse,
    renameGroup,
    dragOverGroup,
    handleDragStart,
    handleDragEnd,
    handleDragOver,
    handleDragLeave,
    handleDrop,
  } = useEntityGrouping<DockerContainer>({
    items: viewMode === 'compose' ? filteredContainers : emptyContainers,
    getId: containerId,
    getName: containerName,
    getCategory: containerCategory,
    storageKey: 'corvus_container_groups',
  });

  const handleInspect = (c: DockerContainer, defaultTab?: string) => {
    if (defaultTab === 'terminal' && !local) {
      if (effectiveIsAdmin && allows('docker.terminal') && c.State === 'running')
        pageState.setSelectedTerminalContainer({ id: c.Id, name: c.Names?.[0] ?? c.Id.slice(0, 12) });
      return;
    }
    if (onNavigateToDetail) {
      onNavigateToDetail(c.Id, defaultTab);
    } else {
      setSelectedInspectContainer(c);
    }
  };

  const handleOpenImageUpdate = (c: DockerContainer) => {
    setImageUpdateContainer({
      id: c.Id,
      name: c.Names?.[0]?.replace(/^\//, '') || c.Id.slice(0, 12),
      image: c.Image
    });
  };

  const handleRequestDelete = (c: DockerContainer) => {
    setDeleteForce(false);
    setDeleteVolumes(false);
    setDeletingContainer(c);
  };

  return (
    <PageStage className="space-y-4">
      {/* 1. Başlık & Hızlı İşlemler */}
      <MotionItem staggerIndex={0}>
        <ContainersHeader
          isAdmin={effectiveIsAdmin}
          systemName={activeSystemName}
          canPrune={local}
          onPruneClick={() => setShowPruneModal(true)}
          onRefreshClick={refresh}
          refreshing={refreshing}
        />
      </MotionItem>

      {(viewMode === 'compose' || status === 'upgrade_required' || (status === 'online' && !effectiveIsAdmin)) &&
        <TargetAccess features={['docker', 'compose']} />}

      {/* 2. KPI İstatistik Şeridi */}
      <MotionItem staggerIndex={1}>
        <ContainersStats
          containers={containers}
          selectedState={selectedState}
          onFilterState={(st) => setSelectedState((prev) => (prev === st ? null : st))}
        />
      </MotionItem>

      {admin && !isViewer && allows('docker.read') && <DockerInventory containers={containers} key={systemId} systemId={systemId} />}

      {/* 3. Arama Çubuğu & Görünüm Segmenti */}
      <MotionItem staggerIndex={2}>
        <ContainersToolbar
          search={search}
          onSearchChange={setSearch}
          viewMode={viewMode}
          onViewModeChange={setViewMode}
        />
      </MotionItem>

      {/* 4. Filtre Çipleri (Etiketler + Tümü) */}
      {(tagsWithCounts.length > 0 || selectedTag || selectedState) && (
        <MotionItem staggerIndex={2}>
          <ContainersFilterChips
            totalCount={containers.length}
            selectedTag={selectedTag}
            selectedState={selectedState}
            tagsWithCounts={tagsWithCounts}
            onSelectTag={setSelectedTag}
            onSelectState={setSelectedState}
          />
        </MotionItem>
      )}

      {showInventory && <ComposeInventory projects={projects} />}

      {/* Yükleniyor / Boş Durumlar */}
      <ContainersEmptyStates
        loading={loading}
        total={containers.length}
        filteredCount={filteredContainers.length}
        onRefresh={refresh}
        onClearFilters={() => {
          setSearch('');
          setSelectedTag(null);
          setSelectedState(null);
        }}
      />

      {/* 5. Konteyner Listesi: Düz Liste vs Gruplanmış Görünüm */}
      <MotionItem staggerIndex={3}>
        {filteredContainers.length > 0 && viewMode === 'flat' && (
          <ContainerList
            key={listScope}
            items={filteredContainers}
            statsMap={statsMap}
            actionInProgress={actionInProgress}
            onAction={handleAction}
            onOpenSheet={(c) => setSheetContainer(c)}
            onInspect={handleInspect}
            selectedTag={selectedTag}
            onSelectTag={setSelectedTag}
            isAdmin={effectiveIsAdmin}
            onOpenImageUpdate={local && effectiveIsAdmin ? handleOpenImageUpdate : undefined}
            onDeploy={local ? handleTriggerDeploy : undefined}
            onDelete={handleRequestDelete}
          />
        )}

        {filteredContainers.length > 0 && viewMode === 'compose' && (
          <ComposeStackGroup
            listScope={listScope}
            groups={groups}
            collapsed={collapsed}
            onToggleCollapse={toggleCollapse}
            onRenameGroup={renameGroup}
            dragOverGroup={dragOverGroup}
            onDragStart={handleDragStart}
            onDragEnd={handleDragEnd}
            onDragOver={handleDragOver}
            onDragLeave={handleDragLeave}
            onDrop={handleDrop}
            statsMap={statsMap}
            actionInProgress={actionInProgress}
            onAction={handleAction}
            onOpenSheet={(c) => setSheetContainer(c)}
            onInspect={handleInspect}
            selectedTag={selectedTag}
            onSelectTag={setSelectedTag}
            isAdmin={effectiveIsAdmin}
            canOpenProject={canOpenProject}
            onOpenComposeConfig={effectiveIsAdmin && allows('compose.files') ? project => setComposeConfigProject({ project, target: systemId }) : undefined}
            onStackComplete={() => loadContainers(true)}
            onOpenImageUpdate={local && effectiveIsAdmin ? handleOpenImageUpdate : undefined}
            onDeploy={local ? handleTriggerDeploy : undefined}
            onDelete={handleRequestDelete}
          />
        )}
      </MotionItem>

      {/* Modallar ve İşlem Pencereleri (Ayrı Modüler Bileşen) */}
      <ContainersModals
        canOpenProject={canOpenProject}
        effectiveIsAdmin={effectiveIsAdmin}
        handleInspect={handleInspect}
        pageState={pageState}
      />
    </PageStage>
  );
};

export default ContainersPage;
