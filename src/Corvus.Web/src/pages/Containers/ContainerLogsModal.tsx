import React, { useEffect, useRef, useState } from 'react';
import { 
  X, 
  Terminal, 
  Search, 
  ArrowDown, 
  Trash2, 
  RefreshCw, 
  Radio
} from 'lucide-react';
import { DEFAULT_SYSTEM_ID, getActiveSystemId } from '../../hooks/activeSystemStore';
import { api } from '../../api/client';
import { useI18n } from '../../i18n';

interface ContainerLogsModalProps {
  containerId: string;
  containerName: string;
  onClose: () => void;
}

export const ContainerLogsModal: React.FC<ContainerLogsModalProps> = ({
  containerId,
  containerName,
  onClose
}) => {
  const { t } = useI18n();
  const [logs, setLogs] = useState<string[]>([]);
  const [loading, setLoading] = useState(true);
  const [search, setSearch] = useState('');
  const [autoScroll, setAutoScroll] = useState(true);
  const [tailCount, setTailCount] = useState<number>(100);
  const bufferLimit = tailCount || 100;
  const [systemId] = useState(getActiveSystemId);
  const local = systemId === DEFAULT_SYSTEM_ID;

  const logsEndRef = useRef<HTMLDivElement | null>(null);
  const scrollContainerRef = useRef<HTMLDivElement | null>(null);

  const [refresh, setRefresh] = useState(0);
  const [failed, setFailed] = useState(false);
  const [paused, setPaused] = useState(false);
  const restart = () => {
    if (local) setLogs([]);
    setFailed(false);
    setLoading(true);
    setPaused(false);
    setRefresh(n => n + 1);
  };

  useEffect(() => {
    if (paused || getActiveSystemId() !== systemId) return;
    let disposed = false;
    const current = () => !disposed && getActiveSystemId() === systemId;
    const disconnected = () => {
      if (!current()) return;
      setLoading(false);
      setFailed(true);
      setPaused(true);
    };

    if (local) {
      // Tek akış önce seçilen geçmişi, sonra yeni kayıtları taşır.
      let stream: EventSource;
      try {
        stream = new EventSource(`/api/containers/${encodeURIComponent(containerId)}/logs/stream?tail=${tailCount}&systemId=${DEFAULT_SYSTEM_ID}`);
      } catch {
        disconnected();
        return;
      }
      const close = () => {
        if (disposed) return;
        disposed = true;
        stream.close();
      };
      const stop = () => {
        disconnected();
        close(); // Tarayıcının otomatik yeniden bağlanmasını da durdur.
      };
      stream.addEventListener('ready', () => {
        if (current()) setLoading(false);
      });
      stream.onmessage = event => {
        if (current()) setLogs(lines => [...lines, event.data as string].slice(-bufferLimit));
      };
      stream.addEventListener('closed', stop);
      stream.onerror = stop;
      return close;
    }

    // Uzak düğümler yalnız hedef başlıklı anlık görüntüyü destekliyor.
    let timer: ReturnType<typeof setTimeout>;
    const poll = async () => {
      if (!current()) return;
      try {
        const data = await api.getContainerLogs(containerId, tailCount);
        if (!current()) return;
        setLogs(data.lines ?? []);
        setLoading(false);
        timer = setTimeout(poll, 2000);
      } catch {
        disconnected();
      }
    };
    poll();
    return () => { disposed = true; clearTimeout(timer); };
  }, [containerId, tailCount, bufferLimit, refresh, local, systemId, paused]);

  const badge = loading ? t('common.loading')
    : failed ? t(local ? 'containers.terminalDisconnected' : 'common.error')
    : paused ? t('logsModal.pausedBadge')
    : local ? t('logsModal.liveBadge') : t('containers.logTail', { count: tailCount });

  // Otomatik aşağı kaydırma
  useEffect(() => {
    if (autoScroll && logsEndRef.current) {
      logsEndRef.current.scrollIntoView({ behavior: 'smooth' });
    }
  }, [logs, autoScroll]);

  // Filtreleme
  const filteredLogs = search.trim()
    ? logs.filter((line) => line.toLowerCase().includes(search.toLowerCase()))
    : logs;

  const formatLogLine = (line: string) => {
    const isError = /error|fatal|fail|panic|exception/i.test(line);
    const isWarn = /warn|warning/i.test(line);

    let textColor = 'text-cloud-200';
    if (isError) textColor = 'text-status-down font-semibold';
    else if (isWarn) textColor = 'text-status-warn';

    return <span className={textColor}>{line}</span>;
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-2 sm:p-4 bg-black/75 backdrop-blur-xs select-none">
      <div className="sheet-glass border border-white/10 rounded-[28px] w-full max-w-5xl h-[88vh] flex flex-col shadow-[0_25px_60px_rgba(0,0,0,.7),inset_0_1px_0_rgba(255,255,255,.15)] overflow-hidden animate-in fade-in duration-200">
        
        {/* Terminal Header */}
        <div className="h-16 px-5 sm:px-6 border-b border-white/10 flex items-center justify-between shrink-0 bg-white/[0.02]">
          <div className="flex items-center gap-3">
            <div className="w-9 h-9 rounded-xl bg-white/[0.06] border border-white/10 flex items-center justify-center text-cloud-200">
              <Terminal className="w-4 h-4" />
            </div>
            <div>
              <div className="flex items-center gap-2.5 flex-wrap">
                <span className="font-bold text-sm sm:text-base text-text-primary truncate max-w-[200px] sm:max-w-md">
                  {containerName}
                </span>
                <span className="text-[11px] font-mono text-text-secondary">
                  ({containerId.slice(0, 12)})
                </span>
                <button
                  type="button"
                  onClick={paused ? restart : () => { setLoading(false); setPaused(true); }}
                  className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full border text-[11px] font-mono cursor-pointer transition-colors ${
                    !paused && !loading
                      ? 'bg-emerald-500/15 text-emerald-400 border-emerald-500/30 animate-pulse' 
                      : 'bg-white/[0.06] text-text-secondary border-white/10'
                  }`}
                  title={paused ? t('containers.terminalReconnect') : t('logsModal.pausedBadge')}
                >
                  <Radio className="w-2.5 h-2.5" />
                  {badge}
                </button>
              </div>
            </div>
          </div>

          <button
            onClick={onClose}
            className="text-text-secondary hover:text-text-primary p-2 rounded-full hover:bg-white/10 transition-colors cursor-pointer"
            title={t('common.close')}
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        {/* Toolbar */}
        <div className="px-4 py-3 border-b border-white/10 flex flex-wrap items-center justify-between gap-3 text-xs bg-white/[0.01]">
          {/* Arama */}
          <div className="relative flex-1 min-w-[200px] max-w-md">
            <Search className="w-3.5 h-3.5 text-text-secondary absolute left-3.5 top-1/2 -translate-y-1/2 pointer-events-none" />
            <input
              type="text"
              placeholder={t('logsModal.searchPlaceholder')}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              className="w-full bg-white/[0.04] border border-white/10 hover:border-white/20 rounded-xl pl-9 pr-3.5 py-1.5 text-xs text-text-primary placeholder-text-secondary focus:outline-none focus:border-cloud-200 transition-colors"
            />
          </div>

          {/* Kontroller */}
          <div className="flex items-center gap-2 flex-wrap">
            {/* Satır Sayısı Seçici */}
            <select
              value={tailCount}
              onChange={(e) => { setTailCount(Number(e.target.value)); restart(); }}
              className="bg-white/[0.04] border border-white/10 hover:border-white/20 rounded-xl px-3 py-1.5 text-xs text-text-primary focus:outline-none focus:border-cloud-200 cursor-pointer transition-colors"
            >
              {local && <option value={0} className="bg-bg-card text-text-primary">{t('logsModal.fromNow')}</option>}
              <option value={50} className="bg-bg-card text-text-primary">{t('logsModal.lines50')}</option>
              <option value={100} className="bg-bg-card text-text-primary">{t('logsModal.lines100')}</option>
              <option value={250} className="bg-bg-card text-text-primary">{t('logsModal.lines250')}</option>
              <option value={500} className="bg-bg-card text-text-primary">{t('logsModal.lines500')}</option>
            </select>

            {/* Otomatik Kaydırma */}
            <button
              onClick={() => setAutoScroll(!autoScroll)}
              className={`flex items-center gap-1.5 px-3 py-1.5 rounded-xl border text-xs font-medium transition-colors cursor-pointer ${
                autoScroll
                  ? 'bg-cloud-200 text-[var(--on-action)] font-semibold border-white'
                  : 'bg-white/[0.04] border-white/10 text-text-secondary hover:text-text-primary hover:bg-white/[0.08]'
              }`}
            >
              <ArrowDown className="w-3.5 h-3.5" />
              <span>{t('logsModal.autoScroll')}</span>
            </button>

            {/* Temizle */}
            <button
              onClick={() => { setFailed(false); setPaused(true); setLoading(false); setLogs([]); }}
              className="flex items-center gap-1 p-2 rounded-xl border border-white/10 bg-white/[0.04] text-text-secondary hover:text-rose-400 hover:bg-rose-500/10 transition-colors cursor-pointer"
              title={t('logsModal.clearTooltip')}
            >
              <Trash2 className="w-3.5 h-3.5" />
            </button>

            {/* Yenile */}
            <button
              onClick={restart}
              className="flex items-center gap-1 p-2 rounded-xl border border-white/10 bg-white/[0.04] text-text-secondary hover:text-text-primary hover:bg-white/[0.08] transition-colors cursor-pointer"
              title={t('logsModal.refreshTooltip')}
            >
              <RefreshCw className={`w-3.5 h-3.5 ${loading ? 'animate-spin' : ''}`} />
            </button>
          </div>
        </div>

        {/* Terminal Body */}
        <div 
          ref={scrollContainerRef}
          className="flex-1 p-4 sm:p-5 overflow-y-auto bg-bg-canvas/95 font-mono text-xs leading-relaxed space-y-1 select-text"
        >
          {loading && logs.length === 0 && (
            <div className="flex items-center justify-center h-48 text-text-secondary">
              <RefreshCw className="w-5 h-5 animate-spin mr-2" />
              {t('logsModal.loading')}
            </div>
          )}

          {!loading && filteredLogs.length === 0 && (
            <div className="flex flex-col items-center justify-center h-48 text-text-secondary/60">
              <Terminal className="w-8 h-8 mb-2 opacity-40" />
              <span>{t('logsModal.noLogs')}</span>
            </div>
          )}

          {filteredLogs.map((line, idx) => (
            <div key={idx} className="hover:bg-white/[0.04] py-0.5 px-1.5 rounded-md break-all whitespace-pre-wrap transition-colors">
              {formatLogLine(line)}
            </div>
          ))}

          <div ref={logsEndRef} />
        </div>

        {/* Footer */}
        <div className="h-9 px-5 border-t border-white/10 flex items-center justify-between text-[11px] text-text-secondary font-mono bg-white/[0.02]">
          <span>{t('logsModal.showingLines', { count: filteredLogs.length })}</span>
          <span>{t('logsModal.bufferStatus', { current: logs.length, max: bufferLimit })}</span>
        </div>
      </div>
    </div>
  );
};
