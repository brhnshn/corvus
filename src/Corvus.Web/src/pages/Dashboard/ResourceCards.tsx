import { Sparkline } from './Sparkline';
import type { HistorySample } from './usePanelHistory';
import { Boxes, Cpu, HardDrive, MemoryStick } from 'lucide-react';
import { useI18n } from '../../i18n';
import type { DashboardPageProps } from './index';
import { ratio } from './panelMath';

interface ResourceCardsProps extends DashboardPageProps {
  sample?: HistorySample;
  cpu: number | null;
  ram: number | null;
  disk: number | null;
  running?: number | null;
  total?: number | null;
}

export function ResourceCards({ sample, cpu, ram, disk, running, total, onNavigate }: ResourceCardsProps) {
  const { t, language } = useI18n();
  const format = new Intl.NumberFormat(language, { style: 'percent', maximumFractionDigits: 1 });
  const available = running != null && total != null;
  const items = [
    { label: 'CPU', icon: Cpu, value: cpu },
    { label: 'RAM', icon: MemoryStick, value: ram },
    { label: t('panel.disk'), icon: HardDrive, value: disk },
    { label: t('nav.containers'), icon: Boxes, value: available ? ratio(running, total) : null },
  ];
  return <div className="kz-stats">
    {items.map(({ label, icon: Icon, value }) => {
      const containers = Icon === Boxes;
      const series = Icon === Cpu ? 'cpu' : Icon === MemoryStick ? 'ram' : undefined;
      const high = containers ? available && running < total : value != null && value >= 85;
      const display = containers ? (available ? running + ' / ' + total : '—')
        : value == null ? '—' : format.format(value / 100);
      return <button className="card kz-stat" key={label} type="button" data-high={high}
        onClick={() => onNavigate?.(containers ? 'containers' : 'metrics')}>
        <span><Icon size={15} aria-hidden="true" />{label}</span>
        <strong>{display}</strong>
        {series && sample && sample.points.length > 1
          ? <Sparkline sample={sample} series={series} />
          : <span className="kz-stat-track" aria-hidden="true">
          {value != null && <i style={{ width: Math.min(100, value) + '%' }} />}
        </span>}
      </button>;
    })}
  </div>;
}
