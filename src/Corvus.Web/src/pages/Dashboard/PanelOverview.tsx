import { usePanelHistory } from './usePanelHistory';
import { ResourceCards } from './ResourceCards';
import { useI18n } from '../../i18n';
import { useState, type ReactNode } from 'react';
import { Activity, AlertTriangle, ArrowUpRight, ArrowDown, ArrowUp, Box, Boxes, ChevronRight,
  CircleCheck, Clock3, Database, HardDrive, Layers, Server, ShieldCheck } from 'lucide-react';
import type { ContainerStats, DashboardSummary, DockerContainer, Service, SystemMetric } from '../../types';
import type { DashboardPageProps } from './index';

import { PanelHistory } from './PanelHistory';
import { ratio } from './panelMath';

export interface PanelProps extends DashboardPageProps {
  host: string;
  systemId?: string;
  summary: DashboardSummary | null;
  metrics?: SystemMetric | null;
  services: Service[];
  containers: DockerContainer[];
  stats: Record<string, ContainerStats>;
  warning: string;
  issueCount: number;
  noSignal: boolean;
  children?: ReactNode;
}

type SortKey = 'name' | 'cpu' | 'ram' | 'state';
type Row = {
  id: string;
  name: string;
  state: string;
  detail: string;
  tone: 'ok' | 'warn' | 'bad' | 'unknown';
  cpu?: number;
  ram?: number;
};

export function PanelOverview({ host, systemId, summary, metrics: m, services, containers, stats,
  warning, issueCount, noSignal, onNavigate, children }: PanelProps) {
  const { t, language } = useI18n();
  const [view, setView] = useState<'containers' | 'services'>('containers');
  const [expanded, expand] = useState<string>();
  const [sort, setSort] = useState<{by: SortKey; desc: boolean}>();
  const unavailable = !summary || noSignal;
  const sample = usePanelHistory(unavailable);
  const cpu = !unavailable && m && Number.isFinite(m.cpuPercent) && m.cpuPercent >= 0 ? Math.round(m.cpuPercent) : null;
  const ram = unavailable ? null : ratio(m?.ramUsedMb, m?.ramTotalMb);
  const disk = unavailable ? null : ratio(m?.diskUsedGb, m?.diskTotalGb);
  const num = (n: number) => n.toLocaleString(language, {maximumFractionDigits:1});
  const percent = (v?: number | null) => v == null ? '—' : language === 'tr' ? '%' + num(v) : num(v) + '%';
  const backup = summary?.lastBackup;
  const time = backup && Date.parse(backup.receivedAt);
  const failed = backup?.status === 'failure';
  const gauges = [['CPU',cpu],['RAM',ram],[t('panel.disk'),disk]] as const;
  const high = gauges.find(([, value]) => value != null && value >= 85);
  const missing = gauges.some(([, value]) => value == null);
  const needsAttention = unavailable || issueCount > 0 || !!high || missing || failed;
  const nameOf = (c: DockerContainer) => c.Names?.[0]?.replace(/^\//, '') || c.Id.slice(0, 12);

  function notice() {
    if (unavailable) return [warning || t('panel.incomplete'), '', 'metrics'] as const;
    if (issueCount) {
      const impacted = services.find(s => s.status === 'down') ?? services.find(s => s.status === 'degraded');
      const stopped = containers.find(c => c.State === 'exited' || c.State === 'dead');
      const ssl = services.find(s => s.sslExpiryDays != null && s.sslExpiryDays >= 0 && s.sslExpiryDays <= 14);
      if (impacted) return [impacted.name, issueCount > 1 ? warning : impacted.status === 'down'
        ? t('dashboard.statusDown') : t('panel.degraded'), 'services'] as const;
      if (stopped) return [nameOf(stopped), issueCount > 1 ? warning : t('status.stopped'), 'containers'] as const;
      if (ssl) return [ssl.name, warning, 'services'] as const;
      return [warning, t('nav.uptime'), 'uptime'] as const;
    }
    if (failed) return [t('panel.backup'), t('panel.failed'), 'settings'] as const;
    if (high) return [t('panel.high', { name: high[0] }), percent(high[1]), 'metrics'] as const;
    if (missing) return [t('panel.incomplete'), t('nav.metrics'), 'metrics'] as const;
    return [t('panel.normal'), '', 'services'] as const;
  }
  const [title, detail, action] = notice();

  const docker = view === 'containers';
  const rows: Row[] = docker ? containers.map(c => {
    const stat = stats[c.Id];
    const stopped = ['exited','dead'].includes(c.State);
    const running = c.State === 'running';
    const paused = c.State === 'paused';
    return {
      id:c.Id, name:nameOf(c), detail:c.Image || c.Id.slice(0,12),
      tone: unavailable ? 'unknown' : running ? 'ok' : stopped ? 'bad' : paused ? 'warn' : 'unknown',
      state: unavailable ? '—' : running ? t('status.running') : paused ? t('status.paused') :
        stopped ? t('status.stopped') : t('status.unknown'),
      cpu: !unavailable && Number.isFinite(stat?.cpuPercent) ? stat.cpuPercent : undefined,
      ram: !unavailable && Number.isFinite(stat?.memoryUsageBytes) ? Math.round(stat.memoryUsageBytes/1048576) : undefined,
    };
  }) : services.map(s => ({
    id:s.id, name:s.name, detail:s.checkType?.toUpperCase() || s.source,
    tone:unavailable ? 'unknown' : s.status === 'healthy' ? 'ok' : s.status === 'down' ? 'bad' :
      s.status === 'degraded' ? 'warn' : 'unknown',
    state:unavailable ? '—' : t(`status.${s.status}`),
  }));
  if (sort) {
    const { by, desc } = sort;
    rows.sort((a,b) => {
      const x = a[by], y = b[by];
      if (x == null || y == null) return Number(x == null) - Number(y == null);
      return (desc ? -1 : 1) * (typeof x === 'number' && typeof y === 'number' ? x-y :
        String(x).localeCompare(String(y), language, {numeric:true}));
    });
  }
  function column(key: SortKey, label: string) {
    const active = sort?.by === key;
    return <button type="button" aria-label={t('panel.sort')+' · '+label} aria-pressed={active}
      onClick={() => setSort({ by:key, desc:active ? !sort.desc : key==='cpu'||key==='ram' })}>
      {label}{active && (sort.desc ? <ArrowDown size={12}/> : <ArrowUp size={12}/>)}
    </button>;
  }
  const open = () => onNavigate?.(view);
  const counters = [
    [Layers, 'services', t('nav.services'), summary?.healthyServices, summary?.totalServices],
    [Boxes, 'containers', t('nav.containers'), summary?.runningContainers, summary?.totalContainers],
  ] as const;
  return <section className="panel-home">
    <div className="panel-heading">
      <h1><Server aria-hidden="true"/>{host}</h1>
      <button type="button" className="panel-alert" data-warning={needsAttention} onClick={() => onNavigate?.(action)}>
        {needsAttention ? <AlertTriangle/> : <CircleCheck/>}
        <b>{title}</b>{detail && <span>{detail}</span>}<ChevronRight/>
      </button>
    </div>

    <ResourceCards sample={sample} cpu={cpu} ram={ram} disk={disk} onNavigate={onNavigate}
      running={unavailable ? null : summary.runningContainers}
      total={unavailable ? null : summary.totalContainers} />
    <div className="panel-layout">
      <section className="panel-usage">
        <div className="usage-top">
          <h2>{t('panel.usage')}</h2>
          <span><Clock3 size={14}/>{t('panel.hour')}</span>
          <button type="button" className="panel-all" onClick={() => onNavigate?.('metrics')}>
            {t('nav.metricsShort')}<ArrowUpRight size={16}/>
          </button>
        </div>
        <div className="kz-legend"><span>CPU</span><span>RAM</span></div>
        <PanelHistory sample={sample} key={(systemId || host) + unavailable} unavailable={unavailable}/>
      </section>

      <section className="panel-inventory">
        <div className="inventory-title">
          <div className="du-tabs">
            {(['containers','services'] as const).map(key =>
              <button type="button" key={key} aria-pressed={view===key} className={view===key?'du-tab du-tab-active':'du-tab'}
                onClick={() => { setView(key); setSort(undefined); expand(undefined); }}>
                {key==='containers'?'Docker':t('nav.services')}
                <small>{unavailable?'—':key==='containers'?containers.length:services.length}</small>
              </button>)}
          </div>
          <button type="button" className="panel-all" onClick={open}>{t('panel.all')}<ArrowUpRight size={16}/></button>
        </div>
        {!!rows.length && <div className="inventory-grid" data-view={view}>
          <div className="inventory-columns">
            {column('name',t('panel.name'))}
            {docker ? <>{column('cpu','CPU')}{column('ram','RAM')}</> : <span>{t('panel.check')}</span>}
            {column('state',t('panel.state'))}
          </div>
          <ul>
            {rows.slice(0,12).map(r => <li key={r.id}>
              <button type="button" className="inventory-row" aria-expanded={expanded===r.id}
                onClick={() => expand(expanded===r.id ? undefined : r.id)}>
                <b title={r.name}>{docker?<Box/>:<Activity/>}<span className="truncate">{r.name}</span></b>
                {docker ? <><span>{percent(r.cpu)}</span><span>{r.ram==null?'—':r.ram>=1024?num(r.ram/1024)+' GiB':num(r.ram)+' MiB'}</span></> :
                  <span className="truncate">{r.detail}</span>}
                <span className="row-health" data-tone={r.tone}>{r.state}</span><ChevronRight size={15}/>
              </button>
              {expanded===r.id && <div className="inventory-detail">
                <div><b>{r.name}</b><div>{r.detail}</div>{docker && r.cpu==null && r.ram==null && t('panel.noSample')}</div>
                <button type="button" className="panel-all" onClick={open}>
                  {docker?t('nav.containers'):t('nav.services')}<ArrowUpRight size={15}/>
                </button>
              </div>}
            </li>)}
          </ul>
        </div>}
        {!rows.length && <p>{unavailable ? t('panel.incomplete') : docker ? t('dashboard.noContainersFound') : t('panel.empty')}</p>}
      </section>

      <aside className="panel-side">
        <section className="panel-checks">
          <h2>{t('panel.checks')}</h2>
          {counters.map(([Icon,key,text,good,count]) => <button type="button" key={key} onClick={() => onNavigate?.(key)}>
            <Icon/><span>{text}</span><b data-alert={!unavailable && good!==count}>{unavailable?'—':good+' / '+count}</b><ChevronRight/>
          </button>)}
          <button type="button" onClick={() => onNavigate?.('settings')}>
            <Database/><span>{t('panel.backup')}</span>
            <b data-alert={!unavailable && failed}>{unavailable?'—':failed?t('panel.failed'):
              typeof time==='number' && Number.isFinite(time) ? new Date(time).toLocaleString(language,{
                day:'2-digit',month:'short',hour:'2-digit',minute:'2-digit'}) : '—'}</b><ChevronRight/>
          </button>
          <div className="panel-disk">
            <div><HardDrive/>{t('panel.disk')}<b>{disk==null||!m?'—':num(m.diskUsedGb)+' / '+num(m.diskTotalGb)+' GB'}</b></div>
            <div role="meter" aria-label={t('panel.disk')} aria-valuemin={0} aria-valuemax={100} aria-valuenow={disk??undefined} aria-valuetext={percent(disk)}
              data-high={disk!=null&&disk>=85}><div style={{width:Math.min(disk??0,100)+'%'}}/></div>
          </div>
        </section>
        <div className="panel-access"><ShieldCheck size={18}/>{children}</div>
      </aside>
    </div>
  </section>;
}
