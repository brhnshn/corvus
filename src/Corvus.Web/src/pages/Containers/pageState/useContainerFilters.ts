import { useState, useMemo } from 'react';
import type { DockerContainer } from '../../../api/client';
import { extractContainerTags } from '../utils/containerTags';

export function useContainerFilters(containers: DockerContainer[]) {
  const [search, setSearch] = useState('');
  const [selectedTag, setSelectedTag] = useState<string | null>(null);
  const [selectedState, setSelectedState] = useState<string | null>(null);
  const [viewMode, setViewMode] = useState<'flat' | 'compose'>('flat');

  // Normalize labels, names and ports once per inventory, not once per keystroke.
  const { index, tagsWithCounts } = useMemo(() => {
    const counts = new Map<string, number>();
    const index = (Array.isArray(containers) ? containers : []).filter(Boolean).map(container => {
      const tags = container.tags?.length ? container.tags : extractContainerTags(container.Labels);
      for (const tag of tags) {
        if (tag) counts.set(tag, (counts.get(tag) ?? 0) + 1);
      }
      return {
        container,
        name: (container.Names?.[0] || container.Id || 'unknown').replace(/^\//, '').toLowerCase(),
        image: (container.Image || '').toLowerCase(),
        state: (container.State || 'unknown').toLowerCase(),
        ports: container.Ports?.flatMap(p => [String(p?.PrivatePort ?? ''), String(p?.PublicPort ?? '')]),
        tags: tags.map(tag => (tag || '').toLowerCase())
      };
    });
    const tagsWithCounts = [...counts].map(([tag, count]) => ({ tag, count }))
      .sort((a, b) => b.count - a.count || a.tag.localeCompare(b.tag));
    return { index, tagsWithCounts };
  }, [containers]);

  const filteredContainers = useMemo(() => {
    const q = search.trim().toLowerCase();
    const tag = selectedTag?.toLowerCase();
    const result: DockerContainer[] = [];
    for (const row of index) {
      if (selectedState && (selectedState === 'stopped'
        ? !['exited', 'dead', 'created'].includes(row.state)
        : selectedState !== row.state)) continue;
      if (tag && !row.tags.includes(tag)) continue;
      if (q && !row.name.includes(q) && !row.image.includes(q) && !row.ports?.some(port => port.includes(q))) continue;
      result.push(row.container);
    }
    return result;
  }, [index, search, selectedTag, selectedState]);

  return {
    search,
    setSearch,
    selectedTag,
    setSelectedTag,
    selectedState,
    setSelectedState,
    viewMode,
    setViewMode,
    tagsWithCounts,
    filteredContainers,
  };
}
