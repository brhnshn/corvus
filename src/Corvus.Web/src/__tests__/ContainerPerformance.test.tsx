import { act, cleanup, fireEvent, render, renderHook, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { ContainerList } from '../pages/Containers/ContainerList';
import { useContainerFilters } from '../pages/Containers/pageState/useContainerFilters';
import { useContainersData } from '../pages/Containers/pageState/useContainersData';
import { api } from '../api/client';
import type { DockerContainer } from '../types';

vi.mock('../pages/Containers/ContainerRow', () => ({
  ContainerRow: ({ container }: { container: DockerContainer }) => <div data-testid="row">{container.Id}</div>
}));
vi.mock('../api/client', () => ({
  api: { getContainers: vi.fn(), getContainersStatsSummary: vi.fn() },
  invalidateCache: vi.fn()
}));
vi.mock('../components/ui/ToastContext', () => {
  const toast = { error: vi.fn() };
  return { useToast: () => toast };
});
vi.mock('../i18n', () => {
  const t = (key: string) => key;
  return { useI18n: () => ({ t }) };
});

afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.restoreAllMocks();
});

it('keeps a bounded page even at the end of a large inventory and focuses its range', () => {
  const items = Array.from({ length: 10007 }, (_, i) => ({ Id: String(i) } as DockerContainer));
  render(<ContainerList items={items} statsMap={{}} actionInProgress={null} onOpenSheet={vi.fn()} onAction={vi.fn()} />);
  expect(screen.getAllByTestId('row')).toHaveLength(100);
  expect(screen.getAllByRole('button', { name: 'containers.previousPage' })[0]).toBeDisabled();
  fireEvent.click(screen.getAllByRole('button', { name: 'containers.nextPage' })[1]);
  expect(screen.getByRole('status')).toHaveFocus();
  expect(screen.getAllByTestId('row')).toHaveLength(100);
  expect(screen.getAllByTestId('row')[0]).toHaveTextContent(/^100$/);
  expect(screen.queryByText('0')).toBeNull();
  fireEvent.click(screen.getAllByRole('button', { name: 'containers.lastPage' })[0]);
  expect(screen.getAllByTestId('row')).toHaveLength(7);
  expect(screen.getByText('10006')).toBeVisible();
  expect(screen.getAllByRole('button', { name: 'containers.nextPage' })[0]).toBeDisabled();
  fireEvent.click(screen.getAllByRole('button', { name: 'containers.firstPage' })[0]);
  expect(screen.getByText('0')).toBeVisible();
});

it('preserves position during polling, clamps shrinkage and resets when the target or filter changes', () => {
  const items = Array.from({ length: 301 }, (_, i) => ({ Id: String(i) } as DockerContainer));
  const list = (count: number, key = 'node') => <ContainerList key={key} items={items.slice(0, count)}
    statsMap={{}} actionInProgress={null} onOpenSheet={vi.fn()} onAction={vi.fn()} />;
  const view = render(list(301));
  fireEvent.click(screen.getAllByRole('button', { name: 'containers.lastPage' })[0]);
  view.rerender(list(301));
  expect(screen.getByText('300')).toBeVisible();
  view.rerender(list(125));
  expect(screen.getAllByTestId('row')).toHaveLength(25);
  view.rerender(list(301));
  expect(screen.getByText('100')).toBeVisible();
  view.rerender(list(301, 'other'));
  expect(screen.getByText('0')).toBeVisible();
  view.rerender(list(100, 'other'));
  expect(screen.queryByRole('group')).toBeNull();
});

it('indexes ports and tags once, preserving case-insensitive matching and stopped states', () => {
  const labels = vi.fn(() => ({ 'corvus.tags': 'Prod' }));
  const items = Array.from({ length: 1000 }, (_, i) => ({
    Id: String(i), State: 'exited', get Labels() { return labels(); },
    Ports: [{ PublicPort: 8000 + i }], Names: ['/container-' + i]
  } as DockerContainer));
  const { result } = renderHook(() => useContainerFilters(items));
  expect(labels).toHaveBeenCalledTimes(1000);
  act(() => result.current.setSearch('8001'));
  act(() => result.current.setSelectedTag('pROd'));
  act(() => result.current.setSelectedState('stopped'));
  expect(result.current.filteredContainers).toEqual([items[1]]);
  act(() => result.current.setSearch('  CONTAINER-999 '));
  expect(result.current.filteredContainers).toEqual([items[999]]);
  expect(labels).toHaveBeenCalledTimes(1000);
});

it('skips hidden polling and coalesces a burst of container events', async () => {
  vi.useFakeTimers();
  const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
  const load = vi.mocked(api.getContainers).mockResolvedValue([]);
  const emit = () => window.dispatchEvent(new CustomEvent('corvus_event', { detail: { type: 'container_started' } }));
  renderHook(() => useContainersData());
  emit();
  await act(async () => { await vi.advanceTimersByTimeAsync(60000); });
  expect(load).not.toHaveBeenCalled();
  hidden.mockReturnValue(false);
  await act(async () => { document.dispatchEvent(new Event('visibilitychange')); });
  expect(load).toHaveBeenCalledTimes(1);
  for (let i = 0; i < 50; i++) emit();
  await act(async () => { await vi.advanceTimersByTimeAsync(400); });
  expect(load).toHaveBeenCalledTimes(2);
  expect(api.getContainersStatsSummary).not.toHaveBeenCalled();
});
