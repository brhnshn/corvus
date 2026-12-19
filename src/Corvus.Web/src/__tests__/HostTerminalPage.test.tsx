import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { HostTerminalPage } from '../pages/HostTerminal';
import { I18nProvider } from '../i18n';

const state = vi.hoisted(() => ({ id: 'a', admin: true, load: vi.fn(), connect: vi.fn() }));
vi.mock('../hooks/useActiveSystem', () => ({ useActiveSystem: () => ({ systemId: state.id, systemName: 'Node A' }) }));
vi.mock('../hooks/useCapabilities', () => ({ useAccess: () => ({ admin: state.admin }) }));
vi.mock('../api/http', () => ({ fetchJson: state.load }));
vi.mock('../pages/Containers/useContainerTerminal', () => ({ useContainerTerminal: state.connect }));
afterEach(() => { cleanup(); vi.resetAllMocks(); state.admin = true; state.id = 'a'; });
function show() {
  render(<I18nProvider initialLanguage="tr"><HostTerminalPage/></I18nProvider>);
}
it('does not probe the host profile as viewer', () => {
  state.admin = false;
  show();
  expect(state.load).not.toHaveBeenCalled();
  expect(state.connect).not.toHaveBeenCalled();
});
it('binds the SSH target and opens a session only on explicit user action', async () => {
  state.load.mockResolvedValue({ enabled: true });
  state.connect.mockReturnValue({ connectionState: 'connected' });
  show();
  const button = await screen.findByText('Bağlan');
  expect(state.load).toHaveBeenCalledWith('/v1/systems/a/shell/status', expect.objectContaining({
    headers: { 'X-System-Id': 'a' },
  }));
  expect(state.connect).not.toHaveBeenCalled();
  fireEvent.click(button);
  expect(state.connect).toHaveBeenCalledWith('', undefined, true);
  fireEvent.click(screen.getByText('Bağlantıyı kes'));
  expect(screen.getByText('Bağlan')).toBeTruthy();
});

it('requires a fresh click when returning to a previous system', async () => {
  state.load.mockResolvedValue({ enabled: true });
  state.connect.mockReturnValue({ connectionState: 'connected' });
  const page = () => <I18nProvider initialLanguage="tr"><HostTerminalPage/></I18nProvider>;
  const view = render(page());
  fireEvent.click(await screen.findByText('Bağlan'));
  state.connect.mockClear();
  for (const id of ['b', 'a']) {
    state.id = id;
    view.rerender(page());
    await screen.findByText('Bağlan');
  }
  expect(state.connect).not.toHaveBeenCalled();
});
