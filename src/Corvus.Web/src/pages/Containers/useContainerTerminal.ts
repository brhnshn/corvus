import { useEffect, useRef, useState, useCallback } from 'react';
import { Terminal as XTerm } from '@xterm/xterm';
import { FitAddon } from '@xterm/addon-fit';
import { useI18n } from '../../i18n';
import { useLoadEffect } from '../../hooks/useLoadEffect';
import { useAccess } from '../../hooks/useCapabilities';
import { ACTIVE_SYSTEM_CHANGED_EVENT, DEFAULT_SYSTEM_ID, getActiveSystemId } from '../../hooks/activeSystemStore';
import { type TerminalConnectionState, createTerminalOptions, buildTerminalWsUrl } from './terminal/terminal.utils';

export function buildHostTerminalUrl(target: string) {
  const url = new URL('/api/v1/systems/' + encodeURIComponent(target) + '/shell', window.location.origin);
  url.protocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
  url.searchParams.set('systemId', target);
  return url.toString();
}

export function useContainerTerminal(containerId: string, onClose?: () => void, hostShell = false) {
  const { t } = useI18n();
  // A language change must not reopen or interrupt a live session.
  const translate = useRef(t);
  useEffect(() => { translate.current = t; }, [t]);
  const { allows, admin } = useAccess();
  const [target] = useState(getActiveSystemId);
  const remote = target !== DEFAULT_SYSTEM_ID;
  const enabled = hostShell ? admin : allows('docker.terminal') && (!remote || /^[a-f0-9]{64}$/.test(containerId));
  const terminalElementRef = useRef<HTMLDivElement | null>(null);
  const xtermRef = useRef<XTerm | null>(null);
  const fitAddonRef = useRef<FitAddon | null>(null);
  const [connectionState, setConnectionState] = useState<TerminalConnectionState>('connecting');
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [shell, setShell] = useState('auto');
  const [isFullscreen, setIsFullscreen] = useState(false);
  const generation = useRef(0);
  const [attempt, setAttempt] = useState(0);

  const connect = useCallback(() => {
    const element = terminalElementRef.current;
    if (!enabled || !element || target !== getActiveSystemId() || document.hidden) {
      setConnectionState('disconnected');
      return;
    }
    setConnectionState('connecting');
    setErrorMessage(null);
    const term = new XTerm(createTerminalOptions());
    const fitAddon = new FitAddon();
    term.loadAddon(fitAddon);
    element.replaceChildren();
    term.open(element);
    fitAddon.fit();
    term.focus();

    let ws: WebSocket;
    try {
      ws = new WebSocket(hostShell
        ? buildHostTerminalUrl(target)
        : buildTerminalWsUrl(containerId, shell, target));
    } catch {
      term.dispose();
      setConnectionState('error');
      setErrorMessage(translate.current('containers.terminalWsInitError'));
      return;
    }
    ws.binaryType = 'arraybuffer';
    xtermRef.current = term;
    fitAddonRef.current = fitAddon;
    let disposed = false;
    const active = () => generation.current === attempt && !disposed && !document.hidden && target === getActiveSystemId();
    const sendResize = () => {
      if (active() && ws.readyState === WebSocket.OPEN)
        ws.send(JSON.stringify({ type: 'resize', cols: term.cols, rows: term.rows }));
    };
    ws.onopen = () => {
      if (!active()) { ws.close(); return; }
      setConnectionState('connected');
      sendResize();
    };
    ws.onmessage = event => {
      if (active()) term.write(typeof event.data === 'string' ? event.data : new Uint8Array(event.data));
    };
    ws.onerror = () => {
      if (!active()) return;
      setConnectionState('error');
      setErrorMessage(translate.current('containers.terminalError'));
    };
    ws.onclose = () => {
      if (active()) setConnectionState('disconnected');
    };
    let rejected = false;
    const input = term.onData(data => {
      if (!active() || ws.readyState !== WebSocket.OPEN) return;
      if ((remote || hostShell) && new TextEncoder().encode(data).length > 65536) {
        rejected = true;
        setErrorMessage(translate.current('containers.terminalInputLimit'));
        return;
      }
      if (rejected) { rejected = false; setErrorMessage(null); }
      ws.send(data);
    });
    const resize = term.onResize(sendResize);
    const dispose = () => {
      if (disposed) return;
      disposed = true;
      input.dispose();
      resize.dispose();
      ws.onmessage = ws.onopen = ws.onclose = ws.onerror = null;
      ws.close();
      term.dispose();
      xtermRef.current = null;
      fitAddonRef.current = null;
    };
    const disconnect = () => {
      dispose();
      setConnectionState('disconnected');
      setErrorMessage(translate.current('containers.terminalClosed'));
    };
    const visibility = () => { if (document.hidden) disconnect(); };
    window.addEventListener(ACTIVE_SYSTEM_CHANGED_EVENT, disconnect);
    window.addEventListener('pagehide', disconnect);
    document.addEventListener('visibilitychange', visibility);
    return () => {
      window.removeEventListener(ACTIVE_SYSTEM_CHANGED_EVENT, disconnect);
      window.removeEventListener('pagehide', disconnect);
      document.removeEventListener('visibilitychange', visibility);
      dispose();
    };
  }, [attempt, containerId, enabled, hostShell, remote, shell, target]);
  useLoadEffect(connect);

  useEffect(() => {
    const fit = () => fitAddonRef.current?.fit();
    const timer = window.setTimeout(fit, 150);
    window.addEventListener('resize', fit);
    return () => {
      window.clearTimeout(timer);
      window.removeEventListener('resize', fit);
    };
  }, [isFullscreen]);
  useEffect(() => {
    if (!onClose) return;
    const keyDown = (event: KeyboardEvent) => { if (event.key === 'Escape') onClose(); };
    window.addEventListener('keydown', keyDown);
    return () => window.removeEventListener('keydown', keyDown);
  }, [onClose]);

  return {
    terminalElementRef, xtermRef, connectionState, errorMessage, shell, setShell,
    isFullscreen, setIsFullscreen, target,
    handleClear: () => { xtermRef.current?.clear(); xtermRef.current?.focus(); },
    handleReconnect: () => setAttempt(++generation.current),
    focusTerminal: () => xtermRef.current?.focus()
  };
}
