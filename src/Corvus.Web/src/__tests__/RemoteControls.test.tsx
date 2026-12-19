import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { CapabilityContext, accessFor, type Capabilities } from '../hooks/useCapabilities';
import { setActiveSystem } from '../hooks/activeSystemStore';
import { RemoteResourceLimits } from '../pages/ContainerDetail/RemoteResourceLimits';
import { useContainerTerminal } from '../pages/Containers/useContainerTerminal';
import { I18nProvider } from '../i18n';

const terminal = vi.hoisted(() => ({ write: vi.fn(), input: (_data: string) => {} }));
vi.mock('@xterm/xterm', () => ({
  Terminal: class {
    loadAddon() {}
    open() {}
    focus() {}
    dispose() {}
    write = terminal.write;
    onData(input: (data: string) => void) { terminal.input = input; return { dispose() {} }; }
    onResize() { return { dispose() {} }; }
  }
}));
vi.mock('@xterm/addon-fit', () => ({ FitAddon: class { fit() {} } }));

const id = 'a'.repeat(64);
const capabilities: Capabilities = {
  systemId: 'remote', docker: true, compose: false, systemd: false, journal: false, status: 'online',
  actions: ['docker.read', 'docker.manage', 'docker.terminal', 'docker.resources']
};
const sockets: Socket[] = [];
class Socket {
  static OPEN = 1;
  readyState = 1;
  url: string;
  send = vi.fn();
  close = vi.fn();
  onmessage?: (event: { data: ArrayBuffer }) => void;
  constructor(url: string) {
    this.url = url;
    sockets.push(this);
  }
}

function Terminal({ container = id }: { container?: string }) {
  const { terminalElementRef, handleReconnect } = useContainerTerminal(container);
  return <><div ref={terminalElementRef} /><button onClick={handleReconnect}>Retry</button></>;
}

function view(admin = true, data = capabilities, container = id) {
  return <I18nProvider><CapabilityContext.Provider value={accessFor(data, admin)}>
    <Terminal container={container} />
  </CapabilityContext.Provider></I18nProvider>;
}

beforeEach(() => {
  setActiveSystem('remote');
  sockets.length = 0;
  vi.stubGlobal('WebSocket', Socket);
});
afterEach(() => {
  cleanup();
  localStorage.clear();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

it('requires a full ID, explicit permissions, admin and an online agent', () => {
  const ui = render(view(false));
  ui.rerender(view(true, { ...capabilities, status: 'offline' }));
  ui.rerender(view(true, { ...capabilities, status: 'upgrade_required' }));
  ui.rerender(view(true, { ...capabilities, actions: ['docker.read', 'docker.manage'] }));
  ui.rerender(view(true, capabilities, id.slice(0, 12)));
  expect(sockets).toHaveLength(0);
  expect(accessFor(capabilities, false).allows('docker.resources')).toBe(false);
  expect(accessFor({ ...capabilities, actions: ['docker.resources'] }, true).allows('docker.resources')).toBe(false);
});

it('pins traffic to one target, preserves binary frames and closes on target change', () => {
  render(view());
  expect(sockets).toHaveLength(1);
  const ws = sockets[0];
  expect(ws.url).toContain('/api/containers/' + id + '/terminal?shell=auto&systemId=remote');
  const late = ws.onmessage;
  terminal.write.mockClear();
  late?.({ data: new Uint8Array([1, 2]).buffer });
  expect(terminal.write).toHaveBeenCalledWith(new Uint8Array([1, 2]));
  act(() => terminal.input('ç'.repeat(32769)));
  expect(ws.send).not.toHaveBeenCalled();
  act(() => terminal.input('ok'));
  expect(ws.send).toHaveBeenCalledWith('ok');
  act(() => setActiveSystem('new'));
  expect(ws.close).toHaveBeenCalledTimes(1);
  late?.({ data: new ArrayBuffer(1) });
  terminal.input('ignored');
  fireEvent.click(screen.getByText('Retry'));
  expect(terminal.write).toHaveBeenCalledTimes(1);
  expect(ws.send).toHaveBeenCalledTimes(1);
  expect(sockets).toHaveLength(1);
});

it('closes when hidden and requires an explicit reconnect before resuming', () => {
  const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(false);
  const ui = render(view());
  hidden.mockReturnValue(true);
  fireEvent(document, new Event('visibilitychange'));
  expect(sockets[0].close).toHaveBeenCalledOnce();
  hidden.mockReturnValue(false);
  fireEvent(document, new Event('visibilitychange'));
  expect(sockets).toHaveLength(1);
  fireEvent.click(screen.getByText('Retry'));
  expect(sockets).toHaveLength(2);
  ui.rerender(view(false));
  expect(sockets[1].close).toHaveBeenCalledOnce();
});

const limits = { cpuCores: 1.5, memoryMb: 512, memorySwapMb: 1024, restartPolicy: 'on-failure', maximumRetryCount: 3 };
function limitsView() {
  return <I18nProvider><CapabilityContext.Provider value={accessFor(capabilities, true)}>
    <RemoteResourceLimits systemId="remote" containerId={id} containerName="app" onSuccess={vi.fn()} onClose={vi.fn()} />
  </CapabilityContext.Provider></I18nProvider>;
}

it('loads the selected agent limits and patches only changed settings on the same target', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(limits)).mockResolvedValueOnce(Response.json({ success: true }));
  vi.stubGlobal('fetch', fetcher);
  render(limitsView());
  const cpu = await screen.findByLabelText(/CPU Allocation/i);
  expect(cpu).toHaveValue(1.5);
  fireEvent.change(cpu, { target: { value: '2' } });
  fireEvent.click(screen.getByRole('button', { name: /Apply Changes/i }));
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2));
  for (const [url, options] of fetcher.mock.calls) {
    expect(url).toBe('/api/containers/' + id + '/resources?systemId=remote');
    expect(options.headers['X-System-Id']).toBe('remote');
  }
  expect(fetcher.mock.calls[1][1].method).toBe('PATCH');
  expect(JSON.parse(fetcher.mock.calls[1][1].body)).toEqual({ cpuCores: 2 });
});

it('refuses a retargeted resource submit', async () => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json(limits));
  vi.stubGlobal('fetch', fetcher);
  render(limitsView());
  fireEvent.change(await screen.findByLabelText(/Memory Limit/i), { target: { value: '1024' } });
  act(() => setActiveSystem('other'));
  fireEvent.click(screen.getByRole('button', { name: /Apply Changes/i }));
  expect(fetcher).toHaveBeenCalledOnce();
});

it('keeps the form closed when the agent returns incomplete limits', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(Response.json({ cpuCores: 2, error: '/secret' })));
  render(limitsView());
  expect(await screen.findByText(/Could not verify resource limits/i)).toBeInTheDocument();
  expect(screen.queryByText(/secret|Apply Changes/)).toBeNull();
});

it.each([[0, 0, '128'], [32, 48, '-1']] as const)('requires an explicit swap total when changing memory from %i with total %i', async (memoryMb, memorySwapMb, choice) => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json({ ...limits, memoryMb, memorySwapMb }))
    .mockResolvedValueOnce(Response.json({ success: true }));
  vi.stubGlobal('fetch', fetcher);
  render(limitsView());
  fireEvent.change(await screen.findByLabelText(/Memory Limit/i), { target: { value: '64' } });
  fireEvent.change(screen.getByLabelText(/CPU Allocation/i), { target: { value: '0.5' } });
  const total = screen.getByLabelText(/Memory and swap total/i);
  const submit = screen.getByRole('button', { name: /Apply Changes/i });
  expect(total).toBeRequired();
  expect(total).toHaveValue(null);
  fireEvent.click(submit);
  fireEvent.change(total, { target: { value: '63' } });
  fireEvent.click(submit);
  expect(fetcher).toHaveBeenCalledOnce();
  fireEvent.change(total, { target: { value: choice } });
  fireEvent.click(submit);
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2));
  expect(JSON.parse(fetcher.mock.calls[1][1].body)).toEqual({ cpuCores: 0.5, memoryMb: 64, memorySwapMb: Number(choice) });
});

it.each([-1, 1024, 2048])('preserves the existing swap total %i when it permits the new memory limit', async memorySwapMb => {
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json({ ...limits, memorySwapMb }))
    .mockResolvedValueOnce(Response.json({ success: true }));
  vi.stubGlobal('fetch', fetcher);
  render(limitsView());
  fireEvent.change(await screen.findByLabelText(/Memory Limit/i), { target: { value: '1024' } });
  expect(screen.queryByLabelText(/Memory and swap total/i)).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: /Apply Changes/i }));
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2));
  expect(JSON.parse(fetcher.mock.calls[1][1].body)).toEqual({ memoryMb: 1024 });
});
