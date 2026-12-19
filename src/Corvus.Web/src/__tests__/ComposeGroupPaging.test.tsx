import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { ComposeStackGroup } from '../pages/Containers/ComposeStackGroup';
import type { DockerContainer } from '../types';
import { api } from '../api/client';

vi.mock('../pages/Containers/ContainerRow', () => ({
  ContainerRow: ({ container }: { container: DockerContainer }) => <div data-testid="row">{container.Id}</div>
}));
vi.mock('../api/client', () => ({ api: { stopContainer: vi.fn() } }));
vi.mock('../i18n', () => ({ useI18n: () => ({ t: (key: string) => key }) }));
vi.mock('../components/ui/ToastContext', () => ({ useToast: () => ({ success: vi.fn(), error: vi.fn() }) }));

afterEach(() => { cleanup(); vi.clearAllMocks(); });

const group = (name: string, count = 1) => ({
  name, items: Array.from({ length: count }, (_, i) => ({
    Id: name + '-' + i, Names: [name + '-' + i], Labels: { 'com.docker.compose.project': name }
  } as DockerContainer))
});
const defaults = {
  statsMap: {}, actionInProgress: null, onAction: vi.fn(), onOpenSheet: vi.fn(), collapsed: {},
  onToggleCollapse: vi.fn(), onStackComplete: vi.fn().mockResolvedValue(undefined),
};

it('bounds group count, skips empty groups, preserves drop names and resets after a filter change', () => {
  const groups = [group('empty', 0), ...Array.from({ length: 501 }, (_, i) => group('g' + i))];
  const drop = vi.fn();
  const props = { ...defaults, groups, onDrop: drop };
  const view = render(<ComposeStackGroup {...props} listScope="node" />);
  expect(screen.getAllByTestId('row')).toHaveLength(10);
  expect(screen.queryByText('g10')).toBeNull();
  fireEvent.click(screen.getAllByRole('button', { name: 'containers.nextGroups' })[1]);
  expect(screen.getByRole('status')).toHaveFocus();
  expect(screen.queryByText('g0')).toBeNull();
  fireEvent.drop(screen.getByText('g10'));
  expect(drop).toHaveBeenCalledWith(expect.anything(), 'g10');
  view.rerender(<ComposeStackGroup {...props} listScope="node" />);
  expect(screen.getByText('g10')).toBeVisible();
  view.rerender(<ComposeStackGroup {...props} listScope="filtered" />);
  expect(screen.getByText('g0')).toBeVisible();
});

it('confirms and executes the complete original stack on a later group page', async () => {
  const stack = group('db', 103);
  const groups = [...Array.from({ length: 10 }, (_, i) => group('other' + i)), stack];
  vi.mocked(api.stopContainer).mockResolvedValue({ success: true });
  render(<ComposeStackGroup {...defaults} groups={groups} />);
  fireEvent.click(screen.getAllByRole('button', { name: 'containers.nextGroups' })[0]);
  expect(screen.getAllByTestId('row')).toHaveLength(100);
  fireEvent.click(screen.getByTitle('containers.stackStopTitle'));
  const confirm = within(screen.getByRole('dialog'));
  expect(confirm.getAllByRole('listitem')).toHaveLength(103);
  expect(api.stopContainer).not.toHaveBeenCalled();
  fireEvent.click(confirm.getByText('containers.stop'));
  await waitFor(() => expect(defaults.onStackComplete).toHaveBeenCalledOnce());
  expect(vi.mocked(api.stopContainer).mock.calls.map(([id]) => id)).toEqual(stack.items.map(item => item.Id));
});
